using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using DTXMania.Automation.Support;
using DTXMania.E2E.Fixtures;
using DTXMania.E2E.Support;
using static DTXMania.E2E.Support.E2EStageHelpers;

namespace DTXMania.E2E;

/// <summary>
/// HPA-1118 black-box proof of the real Windows keep-awake chain: while the
/// game window is foreground, <c>SetThreadExecutionState</c> shows up in
/// <c>powercfg /requests</c> under both DISPLAY and SYSTEM, and no request is
/// left after the game exits. Needs an elevated Windows session (the
/// gameplay-e2e-windows CI runner is elevated); everywhere else it skips.
/// </summary>
[Trait("Category", "E2E")]
public sealed class DisplayKeepAwakeSmokeTests
{
    private const string GameExecutableName = "DTXMania.Game.Windows.exe";

    [ElevatedWindowsFact(Timeout = 180_000)]
    public async Task ActiveGameWindow_ShouldHoldDisplayAndSystemRequest_AndLeaveNoneAfterExit()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var repoRoot = E2EGameLaunch.ResolveRepoRoot();
        var runRoot = Path.Combine(
            Path.GetTempPath(),
            "dtxmaniacx-e2e-keepawake-" + Guid.NewGuid().ToString("N"));
        var apiPort = E2EGameLaunch.ResolveApiPort();
        var fixture = E2EFixtureBuilder.Build(runRoot, repoRoot, apiPort);
        fixture = fixture with
        {
            ArtifactRoot = Path.Combine(fixture.ArtifactRoot, "keep-awake")
        };
        await using var bundle = E2EGameLaunch.CreateClientBundle(fixture);
        var process = bundle.Process;
        var client = bundle.Client;
        var samples = new List<KeepAwakeSample>();

        try
        {
            var startOptions = E2EGameLaunch.CreateOptions(fixture);
            // powercfg /requests carries no PID: another copy of the game that
            // already holds a request would make this test pass for the wrong process.
            var existingGameProcesses = Process.GetProcessesByName(
                Path.GetFileNameWithoutExtension(GameExecutableName));
            try
            {
                Assert.Empty(existingGameProcesses);
            }
            finally
            {
                foreach (var existingGameProcess in existingGameProcesses)
                    existingGameProcess.Dispose();
            }
            process.Start(startOptions);
            await process.WaitForStartupAsync(
                client.GetHealthAsync,
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(500),
                cancellation.Token);

            await WaitForStageAsync(client, "Title", TimeSpan.FromSeconds(45), cancellation.Token);

            // E2E launches the project through `dotnet run`, so the driver's
            // PID belongs to the launcher, which has no window. The game
            // reports its own PID on /health; the foreground reads and
            // CloseMainWindow below must target that process.
            var health = await client.GetHealthAsync(cancellation.Token);
            Assert.NotNull(health);
            Assert.Equal(startOptions.LaunchToken, health.LaunchToken);
            Assert.True(
                health.ProcessId.HasValue,
                "The game health endpoint did not report its process id.");
            using var game = Process.GetProcessById(health.ProcessId.Value);

            var probe = new KeepAwakeProbe(
                game.Id,
                GetForegroundProcessId,
                RunPowerRequestsAsync,
                prepareWindow: () =>
                {
                    game.Refresh();
                    // Best effort: nudge the window forward so the
                    // foreground reads can observe it. The result is
                    // ignored on purpose — Windows may refuse the steal.
                    _ = SetForegroundWindow(game.MainWindowHandle);
                },
                samples: samples);

            try
            {
                await Eventually.UntilAsync(
                    probe.SampleOnceAsync,
                    IsHeldWhileForeground,
                    TimeSpan.FromSeconds(30),
                    TimeSpan.FromMilliseconds(500),
                    "display and system keep-awake requests while the game window is foreground",
                    cancellation.Token);
            }
            catch (TimeoutException ex)
            {
                Assert.Fail(
                    $"{DescribeMissingEvidence(samples, probe.ForegroundReads, probe.LastProbeError)}\n{ex.Message}");
            }

            Assert.True(game.CloseMainWindow(), "CloseMainWindow was refused by the game process.");
            await game.WaitForExitAsync(cancellation.Token)
                .WaitAsync(TimeSpan.FromSeconds(30), cancellation.Token);
            Assert.Equal(0, game.ExitCode);
            var launcherExitCode = await process.WaitForExitAsync(TimeSpan.FromSeconds(30), cancellation.Token);
            Assert.Equal(0, launcherExitCode);

            var (afterOutput, afterExitCode) = await RunPowerRequestsAsync(cancellation.Token);
            var afterExitRequests = ParsePowerRequests(afterOutput, afterExitCode);
            Assert.False(
                ListsGameExecutable(afterExitRequests, "DISPLAY"),
                $"{GameExecutableName} is still listed under DISPLAY: after the game exited.");
            Assert.False(
                ListsGameExecutable(afterExitRequests, "SYSTEM"),
                $"{GameExecutableName} is still listed under SYSTEM: after the game exited.");
        }
        catch (Exception ex)
        {
            await E2EArtifactWriter.WriteTextAsync(fixture, "failure.txt", ex.ToString());
            await E2EArtifactWriter.WriteTextAsync(
                fixture,
                "keep-awake-samples.txt",
                string.Join(
                    '\n',
                    samples.Select(sample =>
                        $"foreground={sample.Foreground} display={sample.InDisplay} system={sample.InSystem}")));
            try
            {
                var failureState = await client.GetGameStateAsync(CancellationToken.None);
                await E2EArtifactWriter.WriteJsonAsync(fixture, "failure-state.json", failureState);
            }
            catch
            {
            }
            throw;
        }
        finally
        {
            E2EArtifactWriter.CopyFixtureFiles(fixture);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stdout.log", process.StandardOutput);
            await E2EArtifactWriter.WriteTextAsync(fixture, "game-stderr.log", process.StandardError);
        }
    }

    /// <summary>
    /// True only when both foreground reads saw the game PID and the exe was
    /// listed under both sections. A background sample never satisfies the
    /// wait, whatever the request listing shows.
    /// </summary>
    internal static bool IsHeldWhileForeground(KeepAwakeSample sample) =>
        sample.Foreground && sample.InDisplay && sample.InSystem;

    /// <summary>
    /// Maps each known <c>powercfg /requests</c> section header
    /// (<c>DISPLAY:</c>, <c>SYSTEM:</c>, <c>AWAYMODE:</c>,
    /// <c>EXECUTION:</c>, <c>PERFBOOST:</c>, <c>ACTIVELOCKSCREEN:</c>) to the
    /// non-<c>None.</c> lines that follow it. Any other line is ordinary
    /// section text — Windows reason strings are arbitrary, so a
    /// bracket-prefixed line that is not a well-formed caller entry (even
    /// one ending in ':') never opens a fake section and never counts as an
    /// entry. Throws <see cref="InvalidDataException"/> on a non-zero exit,
    /// a missing DISPLAY/SYSTEM header, or a required section with neither
    /// a <c>None.</c> marker nor a well-formed caller entry
    /// (<c>[PROCESS]</c>/<c>[SERVICE]</c>/<c>[DRIVER]</c> plus detail) —
    /// malformed output must never read as "no request held". The parser is
    /// intentionally limited to en-US <c>powercfg</c> output, which is what
    /// the GitHub-hosted Windows runner provides; localized empty-section
    /// markers are rejected as unproven output instead of being guessed.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> ParsePowerRequests(
        string output,
        int exitCode)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (exitCode != 0)
        {
            throw new InvalidDataException(
                $"powercfg /requests exited with code {exitCode}; its output is not a request listing.");
        }

        var sections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var explicitNone = new HashSet<string>(StringComparer.Ordinal);
        string? currentSection = null;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            // Only the known powercfg request-type headers open a section;
            // an arbitrary line ending in ':' (for example a bracketed
            // reason string) is section text, not a header.
            if (line is "DISPLAY:" or "SYSTEM:" or "AWAYMODE:" or "EXECUTION:" or "PERFBOOST:"
                or "ACTIVELOCKSCREEN:")
            {
                currentSection = line[..^1];
                if (!sections.TryGetValue(currentSection, out var sectionEntries))
                {
                    sectionEntries = new List<string>();
                    sections[currentSection] = sectionEntries;
                }
                continue;
            }

            if (currentSection is null)
                continue;

            if (string.Equals(line, "None.", StringComparison.Ordinal))
            {
                explicitNone.Add(currentSection);
                continue;
            }

            sections[currentSection].Add(line);
        }

        foreach (var requiredSection in new[] { "DISPLAY", "SYSTEM" })
        {
            if (!sections.TryGetValue(requiredSection, out var requiredEntries))
            {
                throw new InvalidDataException(
                    $"powercfg /requests output has no '{requiredSection}:' section; "
                    + "the listing is incomplete and cannot prove a request is absent.");
            }

            if (!explicitNone.Contains(requiredSection) && !requiredEntries.Any(IsRequestEntry))
            {
                throw new InvalidDataException(
                    $"powercfg /requests '{requiredSection}:' section has neither a 'None.' marker "
                    + "nor request entries; the listing is malformed or localized (this parser expects "
                    + "en-US powercfg output) and cannot prove a request is absent.");
            }
        }

        return sections.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value,
            StringComparer.Ordinal);
    }

    /// <summary>
    /// True for lines shaped like a powercfg request entry: an opening
    /// bracket, a whitelisted caller tag (<c>PROCESS</c>, <c>SERVICE</c>, or
    /// <c>DRIVER</c> — the only tags <c>powercfg /requests</c> emits),
    /// <c>] </c>, then a nonempty detail. Lines failing this shape —
    /// including bracket-prefixed reason strings, since Windows reason
    /// text is arbitrary — are ordinary section text: they cannot satisfy
    /// a required section's entry check, but they do not invalidate a
    /// section that already has a <c>None.</c> marker or a valid entry.
    /// </summary>
    private static bool IsRequestEntry(string line)
    {
        if (!line.StartsWith('['))
            return false;

        var closeBracket = line.IndexOf(']');
        if (closeBracket <= 1
            || closeBracket + 1 >= line.Length
            || line[closeBracket + 1] != ' ')
            return false;

        var tag = line[1..closeBracket];
        return tag is "PROCESS" or "SERVICE" or "DRIVER"
            && closeBracket + 2 < line.Length;
    }

    /// <summary>
    /// Turns a polling timeout into the diagnosis the evidence supports:
    /// foreground with a usable listing but no request (feature), any
    /// individual foreground read without a confirmed-foreground usable
    /// listing (focus or powercfg — a retained probe error says which), or
    /// never foreground at all (environment). A retained probe error is
    /// appended whenever one exists, since Eventually clears its own
    /// lastException after any later successful probe.
    /// </summary>
    internal static string DescribeMissingEvidence(
        IReadOnlyList<KeepAwakeSample> samples,
        int foregroundReads,
        Exception? probeError)
    {
        string diagnosis;
        var lastForeground = samples.LastOrDefault(sample => sample.Foreground);
        if (lastForeground is not null)
        {
            diagnosis = "The game window was foreground, but the keep-awake request was missing "
                + $"(DISPLAY={lastForeground.InDisplay}, SYSTEM={lastForeground.InSystem}).";
        }
        else if (foregroundReads > 0)
        {
            diagnosis = "The game window was seen on foreground reads, but was never confirmed "
                + "foreground on both reads around a usable powercfg /requests listing.";
        }
        else
        {
            diagnosis = "The game window never became foreground on this runner, "
                + "so the keep-awake request could not be observed.";
        }

        return probeError is null
            ? diagnosis
            : $"{diagnosis}\nLast probe error: {probeError.GetType().Name}: {probeError.Message}";
    }

    /// <summary>
    /// True only when the section holds a well-formed caller entry whose
    /// executable file name is exactly the game executable. Reason/ordinary
    /// text lines are ignored even when they mention the exe — Windows reason
    /// strings are arbitrary, so only a <c>[PROCESS]</c>/<c>[SERVICE]</c>/<c>[DRIVER]</c>
    /// entry is evidence the game holds a request.
    /// </summary>
    internal static bool ListsGameExecutable(
        IReadOnlyDictionary<string, IReadOnlyList<string>> requests,
        string section)
    {
        return requests.TryGetValue(section, out var entries)
            && entries.Any(entry => IsRequestEntry(entry)
                && string.Equals(
                    GetRequestEntryFileName(entry),
                    GameExecutableName,
                    StringComparison.OrdinalIgnoreCase));
    }

    private static string GetRequestEntryFileName(string entry)
    {
        var detail = entry[(entry.IndexOf(']') + 2)..].Trim();
        var separatorIndex = Math.Max(detail.LastIndexOf('\\'), detail.LastIndexOf('/'));
        return separatorIndex >= 0 ? detail[(separatorIndex + 1)..] : detail;
    }

    /// <summary>
    /// Bookkeeping for one keep-awake poll: counts every individual
    /// foreground read that saw the game PID (a single matching read is
    /// timeout evidence even when its paired read did not), retains the last
    /// powercfg/parse failure outside <c>Eventually</c> (which clears its
    /// own lastException after any later successful probe), and collects
    /// samples. Window preparation and both OS probes are injected so
    /// support tests drive the real control flow with fakes.
    /// </summary>
    internal sealed class KeepAwakeProbe
    {
        private readonly int _gameProcessId;
        private readonly Func<int> _readForegroundPid;
        private readonly Func<CancellationToken, Task<(string Output, int ExitCode)>>
            _runPowerRequests;
        private readonly Action? _prepareWindow;

        public KeepAwakeProbe(
            int gameProcessId,
            Func<int> readForegroundPid,
            Func<CancellationToken, Task<(string Output, int ExitCode)>> runPowerRequests,
            Action? prepareWindow = null,
            List<KeepAwakeSample>? samples = null)
        {
            _gameProcessId = gameProcessId;
            _readForegroundPid = readForegroundPid;
            _runPowerRequests = runPowerRequests;
            _prepareWindow = prepareWindow;
            Samples = samples ?? new List<KeepAwakeSample>();
        }

        public List<KeepAwakeSample> Samples { get; }

        /// <summary>Individual foreground reads that returned the game PID.</summary>
        public int ForegroundReads { get; private set; }

        /// <summary>Last powercfg/parse failure; survives later good probes.</summary>
        public Exception? LastProbeError { get; private set; }

        public async Task<KeepAwakeSample> SampleOnceAsync(CancellationToken token)
        {
            _prepareWindow?.Invoke();
            var foregroundBefore = ReadForegroundPid();

            IReadOnlyDictionary<string, IReadOnlyList<string>> requests;
            try
            {
                var (output, exitCode) = await _runPowerRequests(token);
                requests = ParsePowerRequests(output, exitCode);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Retain the underlying error for the timeout diagnosis —
                // Eventually clears its own lastException after any later
                // successful probe — still take this probe's second
                // foreground read so a single matching read counts as
                // evidence, then rethrow with the original stack intact.
                LastProbeError = ex;
                ReadForegroundPid();
                throw;
            }

            var foregroundAfter = ReadForegroundPid();
            var sample = new KeepAwakeSample(
                foregroundBefore == _gameProcessId && foregroundAfter == _gameProcessId,
                ListsGameExecutable(requests, "DISPLAY"),
                ListsGameExecutable(requests, "SYSTEM"));
            Samples.Add(sample);
            return sample;
        }

        private int ReadForegroundPid()
        {
            var pid = _readForegroundPid();
            if (pid == _gameProcessId)
                ForegroundReads++;
            return pid;
        }
    }

    /// <summary>
    /// Runs <c>powercfg /requests</c> and returns its combined output and exit
    /// code. Callers must parse through <see cref="ParsePowerRequests"/>,
    /// which rejects failed or incomplete listings.
    /// </summary>
    private static async Task<(string Output, int ExitCode)> RunPowerRequestsAsync(
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powercfg",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("/requests");

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Unable to start powercfg /requests.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await Task.WhenAll(
                    standardOutput,
                    standardError,
                    process.WaitForExitAsync(cancellationToken))
                .WaitAsync(cancellationToken);
        }
        catch
        {
            MediaProbe.TryKill(process);
            throw;
        }

        return ((await standardOutput) + (await standardError), process.ExitCode);
    }

    private static int GetForegroundProcessId()
    {
        var foregroundWindow = GetForegroundWindow();
        if (foregroundWindow == IntPtr.Zero)
            return 0;

        _ = GetWindowThreadProcessId(foregroundWindow, out var processId);
        return (int)processId;
    }

    /// <summary>
    /// Runs the test only on an elevated Windows session:
    /// <c>powercfg /requests</c> needs administrator privileges. The
    /// gameplay-e2e-windows CI runner is elevated; everywhere else this
    /// reports Skipped instead of failing inside the test body.
    /// </summary>
    public sealed class ElevatedWindowsFactAttribute : FactAttribute
    {
        public ElevatedWindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()
                || !new WindowsPrincipal(WindowsIdentity.GetCurrent())
                    .IsInRole(WindowsBuiltInRole.Administrator))
            {
                Skip = "powercfg /requests needs an elevated Windows session.";
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

/// <summary>
/// One foreground/power-request observation from the keep-awake poll.
/// </summary>
internal sealed record KeepAwakeSample(bool Foreground, bool InDisplay, bool InSystem);

/// <summary>
/// Fast E2E-Support coverage for the keep-awake poll helpers: the parser must
/// reject failed, incomplete, or malformed powercfg listings (a non-elevated
/// run would otherwise read as "no request held"), a background sample must
/// never satisfy the wait, the probe must retain single-read foreground
/// evidence and the last probe error through later successful probes, and
/// the timeout message must separate "never became foreground" from
/// "foreground but the request was missing".
/// </summary>
[Trait("Category", "E2E-Support")]
public sealed class DisplayKeepAwakeSmokeTestsSupport
{
    private const string GoodPowerRequestsListing = """
        DISPLAY:
        [PROCESS] \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe
            Kept awake while the game window is active
        SYSTEM:
        [PROCESS] \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe
        [DRIVER] \Device\HarddiskVolume3\Windows\System32\drivers\example.sys
        [SERVICE] Example KeepAwake Service
        AWAYMODE:
        None.
        EXECUTION:
        None.
        ACTIVELOCKSCREEN:
        None.
        PERFBOOST:
        None.

        ActivePowerScheme: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
        """;

    private const string MissingSystemListing = """
        DISPLAY:
        [PROCESS] \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe
        AWAYMODE:
        None.
        EXECUTION:
        None.
        PERFBOOST:
        None.
        """;

    [Fact]
    public void ParsePowerRequests_GoodListing_ShouldMapEachSectionToItsEntries()
    {
        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(
            GoodPowerRequestsListing,
            exitCode: 0);

        var sectionsListingGame = requests
            .Where(pair => pair.Value.Any(MentionsGameExecutable))
            .Select(pair => pair.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[] { "DISPLAY", "SYSTEM" }, sectionsListingGame);
        // Two DISPLAY lines: the [PROCESS] entry plus the non-bracket reason
        // string real powercfg output can emit after an entry.
        Assert.Equal(2, requests["DISPLAY"].Count);
        Assert.Equal(3, requests["SYSTEM"].Count);
        Assert.Empty(requests["AWAYMODE"]);
        Assert.Empty(requests["EXECUTION"]);
        Assert.Empty(requests["ACTIVELOCKSCREEN"]);
    }

    [Fact]
    public void ParsePowerRequests_AdminPrivilegesError_ShouldThrow()
    {
        Assert.Throws<InvalidDataException>(() =>
            DisplayKeepAwakeSmokeTests.ParsePowerRequests(
                "This command requires administrator privileges and must be executed from an elevated command prompt.",
                exitCode: 1));
    }

    [Fact]
    public void ParsePowerRequests_MissingSystemSection_ShouldThrow()
    {
        Assert.Throws<InvalidDataException>(() =>
            DisplayKeepAwakeSmokeTests.ParsePowerRequests(
                MissingSystemListing,
                exitCode: 0));
    }

    [Theory]
    [InlineData("DISPLAY:\nSYSTEM:\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\nthis is not a request entry\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\n[] bogus\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\n[UNKNOWN] detail\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\n[PROCESS]\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\n[PROCESS]no-space-detail\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    [InlineData("DISPLAY:\n[] bogus\n[UNKNOWN] detail\n[PROCESS]\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n")]
    public void ParsePowerRequests_RequiredSectionWithoutNoneOrRequestEntries_ShouldThrow(string output)
    {
        Assert.Throws<InvalidDataException>(() =>
            DisplayKeepAwakeSmokeTests.ParsePowerRequests(output, exitCode: 0));
    }

    [Fact]
    public void ParsePowerRequests_ValidEntryFollowedByBracketedReason_ShouldKeepRealSections()
    {
        // Windows reason strings are arbitrary text: a bracket-prefixed
        // line that is not a well-formed caller entry — including one
        // ending in ':' — is ordinary section text once the section has
        // positive evidence, and must not open a fake section that
        // swallows the entries after it.
        const string output = """
            DISPLAY:
            [PROCESS] \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe
            [] bogus reason
            [] bogus reason ending in a colon:
            [SERVICE] Display KeepAwake Service
            SYSTEM:
            [PROCESS] \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe
            AWAYMODE:
            None.
            EXECUTION:
            None.
            PERFBOOST:
            None.
            """;

        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(output, exitCode: 0);

        Assert.Equal(4, requests["DISPLAY"].Count);
        Assert.Contains(
            requests["DISPLAY"],
            entry => entry.Contains("Display KeepAwake Service", StringComparison.Ordinal));
        Assert.Single(requests["SYSTEM"]);
        Assert.Contains(requests["SYSTEM"], MentionsGameExecutable);
        Assert.DoesNotContain(
            requests.Keys,
            key => key.Contains("bogus", StringComparison.Ordinal));
    }

    [Fact]
    public void ParsePowerRequests_ExplicitNoneAlongsideBracketedReason_ShouldParse()
    {
        // An explicit 'None.' is positive evidence on its own; bracketed
        // reason text next to it is retained as ordinary section content.
        const string output = """
            DISPLAY:
            None.
            [] bogus reason ending in a colon:
            SYSTEM:
            None.
            AWAYMODE:
            None.
            EXECUTION:
            None.
            PERFBOOST:
            None.
            """;

        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(output, exitCode: 0);

        var displayEntry = Assert.Single(requests["DISPLAY"]);
        Assert.Contains("bogus reason", displayEntry, StringComparison.Ordinal);
        Assert.Empty(requests["SYSTEM"]);
    }

    [Fact]
    public void ListsGameExecutable_ReasonTextMentioningExe_ShouldNotCount()
    {
        // Reason strings are arbitrary text: lines mentioning the exe —
        // bracketed or not — are not evidence the game holds a request.
        // Only a well-formed caller entry counts.
        const string output = """
            DISPLAY:
            [PROCESS] \Device\HarddiskVolume3\ci\other-app.exe
                Kept awake while \Device\HarddiskVolume3\ci\DTXMania.Game.Windows.exe is active
            [] DTXMania.Game.Windows.exe bogus reason:
            SYSTEM:
            [DRIVER] \Device\HarddiskVolume3\Windows\System32\drivers\other.sys
                Reason text naming DTXMania.Game.Windows.exe
            AWAYMODE:
            None.
            EXECUTION:
            None.
            PERFBOOST:
            None.
            """;

        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(output, exitCode: 0);

        Assert.False(DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "DISPLAY"));
        Assert.False(DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "SYSTEM"));
    }

    [Fact]
    public void ListsGameExecutable_ValidCallerEntryMentioningExe_ShouldCount()
    {
        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(
            GoodPowerRequestsListing,
            exitCode: 0);

        Assert.True(DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "DISPLAY"));
        Assert.True(DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "SYSTEM"));
        Assert.False(DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "AWAYMODE"));
    }

    [Theory]
    [InlineData("DTXMania.Game.Windows.exe", true)]
    [InlineData("dtxmania.game.windows.exe", true)]
    [InlineData("OtherDTXMania.Game.Windows.exe", false)]
    [InlineData("DTXMania.Game.Windows.exe.helper.exe", false)]
    public void ListsGameExecutable_CallerEntryFileName_ShouldMatchExactly(
        string fileName,
        bool expected)
    {
        var output =
            "DISPLAY:\n"
            + "[PROCESS] \\Device\\HarddiskVolume3\\ci\\" + fileName + "\n"
            + "SYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n";
        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(output, exitCode: 0);

        Assert.Equal(expected, DisplayKeepAwakeSmokeTests.ListsGameExecutable(requests, "DISPLAY"));
    }

    [Fact]
    public void ParsePowerRequests_RequiredSectionsWithOnlyNone_ShouldReturnEmptyEntries()
    {
        var requests = DisplayKeepAwakeSmokeTests.ParsePowerRequests(
            "DISPLAY:\nNone.\nSYSTEM:\nNone.\nAWAYMODE:\nNone.\nEXECUTION:\nNone.\nPERFBOOST:\nNone.\n",
            exitCode: 0);

        Assert.Empty(requests["DISPLAY"]);
        Assert.Empty(requests["SYSTEM"]);
    }

    [Fact]
    public void IsHeldWhileForeground_BackgroundThenActive_ShouldOnlyPassTheForegroundSample()
    {
        var results = new[]
        {
            new KeepAwakeSample(Foreground: false, InDisplay: true, InSystem: true),
            new KeepAwakeSample(Foreground: false, InDisplay: false, InSystem: false),
            new KeepAwakeSample(Foreground: true, InDisplay: true, InSystem: true),
        }.Select(DisplayKeepAwakeSmokeTests.IsHeldWhileForeground).ToArray();

        Assert.Equal(new[] { false, false, true }, results);
    }

    [Fact]
    public async Task KeepAwakeProbe_FailedProbeWithSingleMatchingRead_ShouldRetainReadAndError()
    {
        const int gamePid = 4321;
        var foregroundPids = new Queue<int>(new[] { gamePid, 9999 });
        var probeError = new InvalidDataException("powercfg /requests was denied");
        var probe = new DisplayKeepAwakeSmokeTests.KeepAwakeProbe(
            gamePid,
            () => foregroundPids.Dequeue(),
            _ => Task.FromException<(string Output, int ExitCode)>(probeError));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => probe.SampleOnceAsync(CancellationToken.None));

        // Only the pre-listing read saw the game, yet it still counts as
        // foreground evidence, and the powercfg failure is retained.
        Assert.Equal(1, probe.ForegroundReads);
        Assert.Same(probeError, probe.LastProbeError);
        Assert.Empty(probe.Samples);

        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            probe.Samples, probe.ForegroundReads, probe.LastProbeError);
        Assert.Contains("seen on foreground reads", message, StringComparison.Ordinal);
        Assert.Contains("powercfg /requests was denied", message, StringComparison.Ordinal);
        Assert.DoesNotContain("never became foreground", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeepAwakeProbe_FailedProbeThenBackgroundProbe_ShouldKeepEvidence()
    {
        const int gamePid = 4321;
        var foregroundPids = new Queue<int>(new[] { gamePid, 9999, 9999, 9999 });
        var probeError = new InvalidDataException("powercfg /requests exited with code 1");
        var powercfgCalls = 0;
        var probe = new DisplayKeepAwakeSmokeTests.KeepAwakeProbe(
            gamePid,
            () => foregroundPids.Dequeue(),
            _ =>
            {
                powercfgCalls++;
                return powercfgCalls == 1
                    ? Task.FromException<(string Output, int ExitCode)>(probeError)
                    : Task.FromResult<(string Output, int ExitCode)>((GoodPowerRequestsListing, 0));
            });

        await Assert.ThrowsAsync<InvalidDataException>(
            () => probe.SampleOnceAsync(CancellationToken.None));
        var backgroundSample = await probe.SampleOnceAsync(CancellationToken.None);

        // The later successful probe produces a normal background sample —
        // it must not satisfy the wait nor erase the earlier evidence.
        Assert.False(backgroundSample.Foreground);
        Assert.False(DisplayKeepAwakeSmokeTests.IsHeldWhileForeground(backgroundSample));
        Assert.Single(probe.Samples);
        Assert.Equal(1, probe.ForegroundReads);
        Assert.Same(probeError, probe.LastProbeError);

        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            probe.Samples, probe.ForegroundReads, probe.LastProbeError);
        Assert.Contains("seen on foreground reads", message, StringComparison.Ordinal);
        Assert.Contains("exited with code 1", message, StringComparison.Ordinal);
        Assert.DoesNotContain("never became foreground", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeMissingEvidence_BackgroundOnly_ShouldReportNeverForeground()
    {
        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            new[]
            {
                new KeepAwakeSample(Foreground: false, InDisplay: false, InSystem: false),
                new KeepAwakeSample(Foreground: false, InDisplay: true, InSystem: true),
            },
            foregroundReads: 0,
            probeError: null);

        Assert.Contains("never became foreground", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeMissingEvidence_ForegroundWithoutRequest_ShouldReportSectionFlags()
    {
        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            new[]
            {
                new KeepAwakeSample(Foreground: false, InDisplay: false, InSystem: false),
                new KeepAwakeSample(Foreground: true, InDisplay: true, InSystem: false),
            },
            // Read evidence alone never overrides a usable foreground
            // sample: the request-missing diagnosis still wins when one
            // exists.
            foregroundReads: 3,
            probeError: null);

        Assert.Contains("DISPLAY=True, SYSTEM=False", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeMissingEvidence_SingleReadSightingWithUnusableListing_ShouldNotReportNeverForeground()
    {
        // One probe's first read saw the game but its listing failed: a
        // single foreground read is still evidence, so the timeout must not
        // claim the window never became foreground.
        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            Array.Empty<KeepAwakeSample>(),
            foregroundReads: 1,
            probeError: new InvalidDataException(
                "powercfg /requests output has no 'SYSTEM:' section"));

        Assert.Contains("seen on foreground reads", message, StringComparison.Ordinal);
        Assert.Contains("no 'SYSTEM:' section", message, StringComparison.Ordinal);
        Assert.DoesNotContain("never became foreground", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeMissingEvidence_RetainedErrorSurvivesLaterBackgroundSample_ShouldKeepProbeError()
    {
        // Sequence: a probe fails (one read saw the game, error retained),
        // then a later probe succeeds with a background sample — Eventually
        // clears its own lastException, but the test-local error must still
        // reach the timeout message.
        var message = DisplayKeepAwakeSmokeTests.DescribeMissingEvidence(
            new[] { new KeepAwakeSample(Foreground: false, InDisplay: false, InSystem: false) },
            foregroundReads: 1,
            probeError: new InvalidDataException("powercfg /requests exited with code 1"));

        Assert.Contains("seen on foreground reads", message, StringComparison.Ordinal);
        Assert.Contains("exited with code 1", message, StringComparison.Ordinal);
        Assert.DoesNotContain("never became foreground", message, StringComparison.Ordinal);
    }

    private static bool MentionsGameExecutable(string entry) =>
        entry.Contains("DTXMania.Game.Windows.exe", StringComparison.OrdinalIgnoreCase);
}
