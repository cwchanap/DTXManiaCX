using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using DTXMania.VideoRecorder.Config;
using DTXMania.VideoRecorder.Configuration;

namespace DTXMania.VideoRecorder.Sandbox;

internal sealed class RecordingSandbox
{
    private const string NormalizationHint = "Open CX once and exit normally, then retry dtx-video.";
    private const string SandboxDirectoryName = "DTXManiaCX-video";

    private static readonly IReadOnlyDictionary<string, string> OwnedConfigValues =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnableGameApi"] = "True",
            ["NoFail"] = "True",
            ["ScreenWidth"] = "1280",
            ["ScreenHeight"] = "720",
            ["FullScreen"] = "False",
            // DTXCX-85: recordings make no online library requests.
            ["LibraryUrl"] = ""
        };

    private RecordingSandbox(
        string runRoot,
        string appDataRoot,
        string configDatabasePath,
        string? rawCaptureDirectory,
        int apiPort,
        string apiKey)
    {
        RunRoot = runRoot;
        AppDataRoot = appDataRoot;
        ConfigDatabasePath = configDatabasePath;
        RawCaptureDirectory = rawCaptureDirectory;
        ApiPort = apiPort;
        ApiKey = apiKey;
    }

    public string RunRoot { get; }

    public string AppDataRoot { get; }

    /// <summary>
    /// The sandbox's own seeded config.db (never a copy of the source): the
    /// sandbox game loads it directly as its authoritative store.
    /// </summary>
    public string ConfigDatabasePath { get; }

    /// <summary>
    /// Run-owned raw capture directory for render runs. The game writes its
    /// offline output under this directory; publication copies out of it.
    /// Null for record sandboxes, which use the OBS output directory instead.
    /// </summary>
    public string? RawCaptureDirectory { get; }

    public int ApiPort { get; }

    public string ApiKey { get; }

    public static RecordingSandbox Create(string sourceAppDataRoot)
        => CreateCore(sourceAppDataRoot, afterRunRootCreated: null);

    internal static RecordingSandbox CreateForTests(
        string sourceAppDataRoot,
        Action<string> afterRunRootCreated)
    {
        ArgumentNullException.ThrowIfNull(afterRunRootCreated);
        return CreateCore(sourceAppDataRoot, afterRunRootCreated);
    }

    private static RecordingSandbox CreateCore(
        string sourceAppDataRoot,
        Action<string>? afterRunRootCreated)
    {
        var sourceRoot = NormalizeSourceRoot(sourceAppDataRoot);
        var sourceValues = LoadValidatedSourceValues(sourceRoot);

        var runRoot = Path.Combine(
            Path.GetTempPath(),
            SandboxDirectoryName,
            Guid.NewGuid().ToString("N"));
        var appDataRoot = Path.Combine(runRoot, "appdata");
        var configDatabasePath = Path.Combine(appDataRoot, SourceConfigDatabase.DatabaseFileName);

        Directory.CreateDirectory(appDataRoot);
        afterRunRootCreated?.Invoke(runRoot);

        var apiPort = FindEphemeralApiPort();
        var apiKey = GenerateApiKey();
        var patchedValues = PatchOwnedConfigValues(sourceValues, apiPort, apiKey);
        // Seed the sandbox config.db from the read-only source rows plus the
        // recorder-owned overrides in one transactional snapshot. The shared
        // store disables pooling, so disposing the writer here releases the
        // file handle before the game launches. The recorder does not write,
        // copy, or move the source database; SQLite read-only access may update
        // -shm or create an empty -wal (see SourceConfigDatabase).
        new SqliteConfigStore(configDatabasePath).Save(patchedValues);

        return new RecordingSandbox(runRoot, appDataRoot, configDatabasePath, rawCaptureDirectory: null, apiPort, apiKey);
    }

    /// <summary>
    /// Creates an isolated render sandbox from a canonical empty seed: no
    /// reading or inheriting of the source config or
    /// DTXMANIA_APPDATA_ROOT. Seeds the Default skin token (or the explicit
    /// absolute <paramref name="skinPath"/>), a run-local SystemSkinRoot, the
    /// selected SongRoot.0, windowed 1280x720, full AutoPlay/NoFail/API
    /// overrides and a fixed prepared-run profile (PlaySpeedPercent=100,
    /// PitchSemitones=0, Metronome=false, ColorCodeLeftBass=true, plus ScrollSpeed only when
    /// <paramref name="scrollSpeedPercent"/> is given) with fresh API
    /// credentials.
    /// </summary>
    public static RecordingSandbox CreateForRender(
        string songRoot,
        string? skinPath = null,
        int? scrollSpeedPercent = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(songRoot);
        var normalizedSongRoot = Path.GetFullPath(songRoot);
        if (skinPath is not null && !Path.IsPathFullyQualified(skinPath))
        {
            throw new InvalidOperationException(
                $"Render skin '{skinPath}' must be an absolute path.");
        }
        if (scrollSpeedPercent is { } requestedPercent && !RenderScrollSpeed.IsValid(requestedPercent))
        {
            throw new InvalidOperationException(
                RenderScrollSpeed.DescribeInvalid(
                    requestedPercent.ToString(CultureInfo.InvariantCulture)));
        }

        if (!Directory.Exists(normalizedSongRoot))
        {
            throw new InvalidOperationException(
                $"Render song root '{normalizedSongRoot}' does not exist or is not a directory.");
        }

        var runRoot = Path.Combine(
            Path.GetTempPath(),
            SandboxDirectoryName,
            Guid.NewGuid().ToString("N"));
        var appDataRoot = Path.Combine(runRoot, "appdata");
        var configDatabasePath = Path.Combine(appDataRoot, SourceConfigDatabase.DatabaseFileName);
        var rawCaptureDirectory = Path.Combine(runRoot, "raw");

        Directory.CreateDirectory(appDataRoot);
        Directory.CreateDirectory(rawCaptureDirectory);

        var apiPort = FindEphemeralApiPort();
        var apiKey = GenerateApiKey();
        var seed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Without --skin this mirrors ConfigManager.DefaultSkinPathToken
            // so a render run resolves the bundled default skin, never a
            // stale custom selection; the recorder keeps no game reference.
            ["SkinPath"] = skinPath ?? "Default",
            ["SystemSkinRoot"] = Path.Combine(appDataRoot, "System"),
            ["SongRoot.0"] = normalizedSongRoot,
            ["UseBoxDefSkin"] = "False",
            ["VSyncWait"] = "False",
            ["PlaySpeedPercent"] = "100",
            ["PitchSemitones"] = "0",
            ["Metronome"] = "False",
            // Renders draw left bass chips apart from LP chips (NX LBDGraphics type B),
            // whatever the player uses.
            ["ColorCodeLeftBass"] = "True",
        };
        if (scrollSpeedPercent is { } percent)
            seed["ScrollSpeed"] = percent.ToString(CultureInfo.InvariantCulture);
        var patchedValues = PatchOwnedConfigValues(seed, apiPort, apiKey);
        new SqliteConfigStore(configDatabasePath).Save(patchedValues);

        return new RecordingSandbox(runRoot, appDataRoot, configDatabasePath, rawCaptureDirectory, apiPort, apiKey);
    }

    /// <summary>
    /// Validates the source configuration database without creating a run
    /// directory. The recorder calls this gate before it owns any per-run
    /// resources.
    /// </summary>
    public static void ValidateSourceConfig(string sourceAppDataRoot)
    {
        var sourceRoot = NormalizeSourceRoot(sourceAppDataRoot);
        _ = LoadValidatedSourceValues(sourceRoot);
    }

    public Task DeleteOnSuccessAsync()
    {
        TryDeleteRunRoot(RunRoot);
        return Task.CompletedTask;
    }

    internal static bool IsDefaultSkin(string value) =>
        value.Trim().Equals("Default", StringComparison.OrdinalIgnoreCase);

    internal static void RequireAbsolute(string key, string value)
    {
        if (!Path.IsPathFullyQualified(value))
        {
            throw new InvalidOperationException(
                $"Source config database key '{key}' is not normalized. " +
                NormalizationHint);
        }
    }

    /// <summary>
    /// Loads the source database rows (read-only, v1 + ConfigEntries
    /// required) and validates the path-bearing logical values the sandbox
    /// game must resolve: absolute SongRoot.N entries (at least one),
    /// absolute SystemSkinRoot, and SkinPath as either the Default token or
    /// an absolute path.
    /// </summary>
    private static IReadOnlyDictionary<string, string> LoadValidatedSourceValues(string sourceRoot)
    {
        var sourceDatabasePath = SourceConfigDatabase.GetDatabasePath(sourceRoot);
        if (!File.Exists(sourceDatabasePath))
        {
            throw new InvalidOperationException(
                $"Source config database was not found at '{sourceDatabasePath}'. " +
                NormalizationHint);
        }

        var sourceValues = SourceConfigDatabase.Load(sourceDatabasePath);

        var hasSongRoot = false;
        foreach (var pair in sourceValues)
        {
            if (!IsIndexedSongRootKey(pair.Key))
                continue;

            hasSongRoot = true;
            RequireAbsolute(pair.Key, pair.Value);
        }

        if (!hasSongRoot)
        {
            throw new InvalidOperationException(
                "Source config database must contain at least one SongRoot.N entry. " +
                NormalizationHint);
        }

        RequireAbsolute(
            "SystemSkinRoot",
            sourceValues.TryGetValue("SystemSkinRoot", out var systemSkinRoot)
                ? systemSkinRoot
                : string.Empty);

        if (!sourceValues.TryGetValue("SkinPath", out var skinPath) ||
            string.IsNullOrWhiteSpace(skinPath))
        {
            throw new InvalidOperationException(
                "Source config database key 'SkinPath' is not normalized. " +
                NormalizationHint);
        }

        if (!IsDefaultSkin(skinPath))
            RequireAbsolute("SkinPath", skinPath);

        return sourceValues;
    }

    /// <summary>
    /// Patches the recorder-owned rows in memory; the source database is
    /// never modified.
    /// </summary>
    private static IReadOnlyDictionary<string, string> PatchOwnedConfigValues(
        IReadOnlyDictionary<string, string> sourceValues,
        int apiPort,
        string apiKey)
    {
        var patched = new Dictionary<string, string>(sourceValues, StringComparer.Ordinal);
        foreach (var pair in OwnedConfigValues)
            patched[pair.Key] = pair.Value;
        // Recording runs automate every drum lane. The AutoPlay.{lane} keys are
        // generated from the lane index — no textual lane codes, no Game
        // project dependency — matching the game's sparse per-lane rows.
        // Only the ten owned lanes 0..9 are overwritten; the bare legacy alias
        // is removed explicitly because the game no longer recognizes it.
        // Every OTHER AutoPlay.* row (AutoPlay.99, AutoPlay.foo, ...) is a key
        // the game does not recognize either, and passes through verbatim as
        // an opaque row like any other unknown setting.
        patched.Remove("AutoPlay");
        for (var lane = 0; lane < 10; lane++)
            patched[$"AutoPlay.{lane}"] = "True";
        patched["GameApiPort"] = apiPort.ToString(CultureInfo.InvariantCulture);
        patched["GameApiKey"] = apiKey;
        return patched;
    }

    private static string NormalizeSourceRoot(string sourceAppDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceAppDataRoot);
        return Path.GetFullPath(sourceAppDataRoot);
    }

    private static bool IsIndexedSongRootKey(string key)
    {
        const string prefix = "SongRoot.";
        return key.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(
                key[prefix.Length..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var index) &&
            index >= 0;
    }

    private static int FindEphemeralApiPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, port: 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static string GenerateApiKey() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private static void TryDeleteRunRoot(string runRoot)
    {
        try
        {
            if (Directory.Exists(runRoot))
                Directory.Delete(runRoot, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Cleanup is intentionally idempotent.
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort: a file still locked briefly after the game exits
            // (log, DB WAL, Defender scanning the raw capture) must not fail
            // the run or destroy the already-published artifact. The temp
            // run root is simply left behind.
            Console.Error.WriteLine(
                $"Warning: recorder sandbox cleanup could not delete '{runRoot}': {exception.Message}");
        }
    }
}
