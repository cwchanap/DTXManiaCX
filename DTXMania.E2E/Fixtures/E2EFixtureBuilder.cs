using System.Text;
using System.Text.Json;
using DTXMania.E2E.Support;
using DTXMania.Game.Lib.Config;

namespace DTXMania.E2E.Fixtures;

public static class E2EFixtureBuilder
{
    public const string ApiKey = "e2e-autoplay-smoke-key";
    public const string SongTitle = "E2E AutoPlay Smoke";
    public const string AudioFileName = "autoplay-tone.wav";

    // Render-audio marker fixture (HPA-1019 Task 2): three narrowband tones that
    // the render smoke distinguishes with a Goertzel detector. The BGM marker is
    // authored at chart time zero, the first chip at a known nonzero chart offset.
    public const string RenderBgmFileName = "bgm.wav";
    public const string RenderChipFileName = "chip.wav";
    public const string RenderPreviewFileName = "preview.wav";
    public const double RenderBgmFrequencyHz = 440.0;
    public const double RenderChipFrequencyHz = 1320.0;
    public const double RenderPreviewFrequencyHz = 660.0;
    /// <summary>First chip marker: bar 2 at 120 BPM = 4000 ms.</summary>
    public const int RenderChipChartOffsetMs = 4000;
    public const string ArtifactRootEnvironmentVariable = "DTXMANIA_E2E_ARTIFACT_ROOT";

    // Committed rawvideo fixture shared with ChartBackgroundVideoSmokeTests; staged only
    // when a caller opts into background video so the strip-over-BGA layering is visible
    // in performance screenshots.
    public const string BackgroundVideoFileName = "tiny-raw-bgr24.avi";

    // Committed BGA-presence probe clip for the mixed-case render smoke: 64x48
    // rawvideo, 10 fps, 3 s, alternating full-frame saturated red/blue frames.
    // The near-static tiny-raw fixture (frame MAD 0-2) cannot distinguish working
    // playback from a frozen frame; this clip's alternating primaries churn the
    // in-bounds background region by tens of levels while playing and vanish at
    // EOF, so BGA-vs-control margin comparison proves playback. Rawvideo keeps
    // every frame exact (no codec smoothing); 3 s x 90 KiB/s stays small.
    public const string BgaPresenceVideoFileName = "tiny-bga-flash.avi";

    // HPA-736 typography baseline library: three songs under one song root.
    // The primary chart reproduces the CX-export metadata shape — real U+00A0
    // title separators, U+00B7, a literal '*', supported Latin-1 and
    // punctuation — with an ASCII artist so artist-face selection cannot mask
    // the profile/title coverage defect. The second carries Japanese/mixed
    // title and artist metadata for the CJK fallback view; the third isolates
    // literal-star text. None ships a jacket, so the missing-jacket fallback
    // stays visible, and fresh app-data keeps Recent and Bookmarks empty.
    public const string TypographySongDirectoryName = "NeonTypography";
    public const string TypographyChartFileName = "neon-typography.dtx";
    public const string TypographySongTitle =
        "CX\u00A0export\u00A0spike \u00B7 *mix* \u00E9\u00FC\u00DF\u2014\u2019\u201C\u201D\u2022\u2026";
    public const string TypographySongArtist = "Neon ASCII Artist";
    public const string JapaneseSongDirectoryName = "JapaneseMix";
    public const string JapaneseChartFileName = "japanese-mix.dtx";
    public const string JapaneseSongTitle = "夜勤病棟のテーマ Night Shift";
    public const string JapaneseSongArtist = "深夜のオーケストラ";
    public const string LiteralStarSongDirectoryName = "LiteralStar";
    public const string LiteralStarChartFileName = "literal-star.dtx";
    public const string LiteralStarSongTitle = "* literal * star *";
    public const string LiteralStarSongArtist = "Punctuation Artist";

    // HPA-1121 rank smoke: one song whose chart is 77 AutoPlay BD chips
    // (channel 0x13 -> lane 5) followed by 23 manual SN chips (channel 0x12 ->
    // lane 3), so the assisted run lands on exactly 77.00% Playing Skill.
    public const string RankSongDirectoryName = "RankSmoke";
    public const string RankChartFileName = "rank-smoke.dtx";
    public const string RankSongTitle = "E2E Rank Smoke";

    // HPA-1107 neon song select smoke: one BOX and two songs. Every chart has its own drum
    // note count, so Result's TotalNotes names the chart that was played.
    public const string NeonBoxTitle = "E2E Neon Box";
    public const string NeonMultiSongTitle = "E2E Neon Multi";
    public const string NeonSoloSongTitle = "E2E Neon Solo";
    public const string NeonAuthor = "E2E Author";
    private const string NeonBoxedSongTitle = "E2E Neon Boxed";

    // DTXCX-96 delete smoke: two plain song folders, no BOX and no set.def, so the
    // whole folder of the first song goes. The target sorts before the keeper, so
    // the cursor rule's "next row" after the delete is the keeper. The target's
    // chart declares a preview sound long enough to still be playing when the
    // confirmed delete stops it and removes its file.
    public const string DeleteTargetDirectoryName = "DeleteMe";
    public const string DeleteTargetChartFileName = "delete-me.dtx";
    public const string DeleteTargetSongTitle = "AAA Delete Me";
    public const string DeleteKeeperDirectoryName = "KeepMe";
    public const string DeleteKeeperChartFileName = "keep-me.dtx";
    public const string DeleteKeeperSongTitle = "BBB Keep Me";
    public const string DeletePreviewFileName = "preview.wav";

    /// <summary>Drum notes of the multi-chart song, by difficulty slot.</summary>
    public static readonly IReadOnlyList<int> NeonMultiNoteCounts = new[] { 3, 5, 7 };

    // AutoPlay lane sets for SeedConfigDatabase: every lane for the standard
    // smokes, none for manual play, and only the BD lane (5) for the rank run.
    private static readonly int[] AllAutoPlayLanes = Enumerable.Range(0, 10).ToArray();
    private static readonly int[] BdAutoPlayLane = { 5 };

    // Minimal valid 8x32 white PNG shipped into the sandbox skin so it mirrors the
    // bundled System skin, which ships this same file at System/Graphics/hit_fx.png
    // (kept in sync by DTXMania.Test/Resources/DefaultSkinAssetsTests). Mirrors
    // TexturePath.HitFx ("Graphics/hit_fx.png").
    private const string HitEffectPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAgCAYAAAAv8DnQAAAAFklEQVR42mP4TwAwjCoYVTCqYKQqAAA/aPwuqUTQyAAAAABJRU5ErkJggg==";

    public static E2EFixture Build(
        string runRoot,
        string repoRoot,
        int apiPort,
        int playSpeedPercent = PlaySpeedRange.Default,
        int pitchSemitones = PitchRange.Default,
        bool enableAutoPlayLanes = true,
        DrumsNoteDisplayStyle noteDisplayStyle = DrumsNoteDisplayStyle.Lanes,
        bool includeBackgroundVideo = false,
        bool useBundledDefaultSkin = false,
        int extraChartBars = 0,
        int drumNoteTailBars = 0,
        bool includeTempoTail = false,
        bool renderAudioMarkers = false,
        bool noFail = true,
        string libraryUrl = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var paths = CreateRunPaths(runRoot, repoRoot);

        Directory.CreateDirectory(paths.AppDataRoot);
        // HPA-798: the clean-first-run shape has no fixture skin at all and selects
        // the bundled "Default" token, so the sandbox exercises the real bundled root.
        if (!useBundledDefaultSkin)
        {
            Directory.CreateDirectory(paths.SkinRoot);
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Graphics"));
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Sounds"));
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Script"));
        }
        Directory.CreateDirectory(paths.SongDirectory);
        Directory.CreateDirectory(paths.ArtifactRoot);

        // Seed the authoritative config.db directly with canonical v1 rows
        // through the shared store. SqliteConfigStore.Save is transactional
        // and pooling-free, so the writer's handle is released before launch.
        SeedConfigDatabase(
            paths.ConfigDatabasePath,
            paths.DtxRoot,
            useBundledDefaultSkin ? ConfigManager.DefaultSkinPathToken : paths.SkinRoot,
            useBundledDefaultSkin ? Path.Combine(paths.AppDataRoot, "System") : paths.SkinRoot,
            apiPort,
            PlaySpeedRange.SnapAndClamp(playSpeedPercent),
            PitchRange.SnapAndClamp(pitchSemitones),
            enableAutoPlayLanes ? AllAutoPlayLanes : Array.Empty<int>(),
            noteDisplayStyle,
            noFail,
            libraryUrl);
        File.WriteAllText(
            paths.ChartPath,
            renderAudioMarkers
                ? BuildRenderChart(includeBackgroundVideo)
                : BuildChart(includeBackgroundVideo, extraChartBars, drumNoteTailBars, includeTempoTail),
            Encoding.UTF8);
        var audioPath = Path.Combine(
            paths.SongDirectory,
            renderAudioMarkers ? RenderChipFileName : AudioFileName);
        if (renderAudioMarkers)
        {
            WriteToneWave(
                Path.Combine(paths.SongDirectory, RenderBgmFileName),
                RenderBgmFrequencyHz,
                durationSeconds: 12.0,
                toneSeconds: 0.2);
            WriteToneWave(
                audioPath,
                RenderChipFrequencyHz,
                durationSeconds: 0.5,
                toneSeconds: 0.1);
            WriteToneWave(
                Path.Combine(paths.SongDirectory, RenderPreviewFileName),
                RenderPreviewFrequencyHz,
                durationSeconds: 2.0,
                toneSeconds: 2.0);
        }
        else
        {
            WriteDeterministicWave(audioPath);
        }
        if (includeBackgroundVideo)
        {
            File.Copy(
                Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video", BackgroundVideoFileName),
                Path.Combine(paths.SongDirectory, BackgroundVideoFileName),
                overwrite: true);
        }
        // Ship hit_fx.png so the sandbox skin matches the bundled System skin.
        if (!useBundledDefaultSkin)
        {
            File.WriteAllBytes(
                Path.Combine(paths.SkinRoot, "Graphics", "hit_fx.png"),
                Convert.FromBase64String(HitEffectPngBase64));
        }

        // The fixture seeds the complete authoritative config.db pre-launch;
        // the game loads it directly and never sees a bootstrap INI.
        return new E2EFixture(
            paths.RunRoot,
            paths.AppDataRoot,
            paths.SkinRoot,
            paths.DtxRoot,
            paths.SongDirectory,
            paths.ConfigDatabasePath,
            paths.ChartPath,
            audioPath,
            paths.ArtifactRoot,
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// Builds the HPA-736 typography baseline library: three short autoplay
    /// songs under one song root — the CX-export-style typography chart (real
    /// U+00A0 title separators, U+00B7, literal '*', supported Latin-1 and
    /// punctuation, ASCII artist), a Japanese/mixed title+artist chart, and a
    /// literal-star title — none with a jacket so the missing-jacket fallback
    /// stays visible. Fresh app-data keeps Recent and Bookmarks empty. The
    /// returned fixture points at the typography song; the other song paths
    /// derive from <see cref="E2EFixture.DtxRoot"/> plus the directory/file
    /// name constants. Defaults to the bundled CX Neon skin because the
    /// defect reproductions require it; pass useBundledDefaultSkin: false for
    /// the minimal sandbox skin. playSpeedPercent/pitchSemitones seed the
    /// playback profile: post-parity upstream hides the "PLAY …x · PITCH … st"
    /// caption at default speed/pitch, so a visual recapture that needs the
    /// caption visible must seed a non-default value (e.g. pitchSemitones: 2).
    /// </summary>
    public static E2EFixture BuildTypographyFixture(
        string runRoot,
        string repoRoot,
        int apiPort,
        int playSpeedPercent = PlaySpeedRange.Default,
        int pitchSemitones = PitchRange.Default,
        DrumsNoteDisplayStyle noteDisplayStyle = DrumsNoteDisplayStyle.Lanes,
        bool useBundledDefaultSkin = true,
        int extraChartBars = 0,
        int drumNoteTailBars = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var paths = CreateRunPaths(
            runRoot,
            repoRoot,
            TypographySongDirectoryName,
            TypographyChartFileName);

        // The baseline contract requires empty Recent/Bookmarks, which only a
        // fresh app-data root guarantees. Refuse to reuse a root that already
        // holds game databases instead of deleting anything user-owned.
        var existingDatabase = new[]
            {
                Path.Combine(paths.AppDataRoot, "songs.db"),
                paths.ConfigDatabasePath,
            }
            .FirstOrDefault(File.Exists);
        if (existingDatabase != null)
        {
            throw new InvalidOperationException(
                $"Typography fixture requires a fresh run root, but '{existingDatabase}' already exists. " +
                "Choose a new runRoot; the fixture never deletes existing data.");
        }

        Directory.CreateDirectory(paths.AppDataRoot);
        if (!useBundledDefaultSkin)
        {
            Directory.CreateDirectory(paths.SkinRoot);
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Graphics"));
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Sounds"));
            Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Script"));
        }
        Directory.CreateDirectory(paths.DtxRoot);
        Directory.CreateDirectory(paths.ArtifactRoot);

        SeedConfigDatabase(
            paths.ConfigDatabasePath,
            paths.DtxRoot,
            useBundledDefaultSkin ? ConfigManager.DefaultSkinPathToken : paths.SkinRoot,
            useBundledDefaultSkin ? Path.Combine(paths.AppDataRoot, "System") : paths.SkinRoot,
            apiPort,
            PlaySpeedRange.SnapAndClamp(playSpeedPercent),
            PitchRange.SnapAndClamp(pitchSemitones),
            AllAutoPlayLanes,
            noteDisplayStyle);

        // Chart tails apply only to the primary song so its mid-song capture
        // window stays long; the metadata-only songs keep the minimal chart.
        var songs = new[]
        {
            (TypographySongDirectoryName, TypographyChartFileName, TypographySongTitle, TypographySongArtist, extraChartBars, drumNoteTailBars),
            (JapaneseSongDirectoryName, JapaneseChartFileName, JapaneseSongTitle, JapaneseSongArtist, 0, 0),
            (LiteralStarSongDirectoryName, LiteralStarChartFileName, LiteralStarSongTitle, LiteralStarSongArtist, 0, 0),
        };
        foreach (var (directoryName, chartFileName, title, artist, chartBars, tailBars) in songs)
        {
            var songDirectory = Path.Combine(paths.DtxRoot, directoryName);
            Directory.CreateDirectory(songDirectory);
            File.WriteAllText(
                Path.Combine(songDirectory, chartFileName),
                BuildChart(
                    extraChartBars: chartBars,
                    drumNoteTailBars: tailBars,
                    title: title,
                    artist: artist),
                Encoding.UTF8);
            WriteDeterministicWave(Path.Combine(songDirectory, AudioFileName));
        }

        // Ship hit_fx.png so the sandbox skin matches the bundled System skin.
        if (!useBundledDefaultSkin)
        {
            File.WriteAllBytes(
                Path.Combine(paths.SkinRoot, "Graphics", "hit_fx.png"),
                Convert.FromBase64String(HitEffectPngBase64));
        }

        return new E2EFixture(
            paths.RunRoot,
            paths.AppDataRoot,
            paths.SkinRoot,
            paths.DtxRoot,
            paths.SongDirectory,
            paths.ConfigDatabasePath,
            paths.ChartPath,
            Path.Combine(paths.SongDirectory, AudioFileName),
            paths.ArtifactRoot,
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// Builds the HPA-1121 rank smoke fixture: the bundled CX Neon skin so the
    /// Result badge and song-select rank icons are the real 8_rank*.png art,
    /// AutoPlay on the BD lane only (the run is assisted and never saved), and
    /// a fresh app-data root. Like the typography fixture it refuses a run
    /// root that already holds game databases instead of deleting anything
    /// user-owned.
    /// </summary>
    public static E2EFixture BuildRankFixture(string runRoot, string repoRoot, int apiPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var paths = CreateRunPaths(runRoot, repoRoot, RankSongDirectoryName, RankChartFileName);

        var existingDatabase = new[]
            {
                Path.Combine(paths.AppDataRoot, "songs.db"),
                paths.ConfigDatabasePath,
            }
            .FirstOrDefault(File.Exists);
        if (existingDatabase != null)
        {
            throw new InvalidOperationException(
                $"Rank fixture requires a fresh run root, but '{existingDatabase}' already exists. " +
                "Choose a new runRoot; the fixture never deletes existing data.");
        }

        Directory.CreateDirectory(paths.AppDataRoot);
        // Bundled default skin: no sandbox skin directories are created and the
        // seeded SkinPath is the "Default" token, exactly like a clean install.
        Directory.CreateDirectory(paths.SongDirectory);
        Directory.CreateDirectory(paths.ArtifactRoot);

        SeedConfigDatabase(
            paths.ConfigDatabasePath,
            paths.DtxRoot,
            ConfigManager.DefaultSkinPathToken,
            Path.Combine(paths.AppDataRoot, "System"),
            apiPort,
            PlaySpeedRange.SnapAndClamp(PlaySpeedRange.Default),
            PitchRange.SnapAndClamp(PitchRange.Default),
            BdAutoPlayLane,
            DrumsNoteDisplayStyle.Lanes);

        File.WriteAllText(paths.ChartPath, BuildRankChart(), Encoding.UTF8);
        WriteDeterministicWave(Path.Combine(paths.SongDirectory, AudioFileName));

        return new E2EFixture(
            paths.RunRoot,
            paths.AppDataRoot,
            paths.SkinRoot,
            paths.DtxRoot,
            paths.SongDirectory,
            paths.ConfigDatabasePath,
            paths.ChartPath,
            Path.Combine(paths.SongDirectory, AudioFileName),
            paths.ArtifactRoot,
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// Builds the HPA-1107 neon song select fixture, all lanes on AutoPlay: a BOX holding one
    /// song, a SET.def song with one chart per entry of <see cref="NeonMultiNoteCounts"/>, and
    /// a single-chart song. It runs on the bundled CX Neon skin, or with
    /// <paramref name="useBundledDefaultSkin"/> false on a generated skin that has a background
    /// and no Theme.ini, so it gets the classic layout.
    /// </summary>
    public static E2EFixture BuildNeonSongSelectFixture(
        string runRoot,
        string repoRoot,
        int apiPort,
        bool useBundledDefaultSkin,
        string libraryUrl = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var paths = CreateRunPaths(runRoot, repoRoot, "NeonMulti", "basic.dtx");

        Directory.CreateDirectory(paths.AppDataRoot);
        Directory.CreateDirectory(paths.SongDirectory);
        Directory.CreateDirectory(paths.ArtifactRoot);
        if (!useBundledDefaultSkin)
        {
            // Without this file the skin does not validate and the game silently uses CX Neon.
            // shortcut: PNG content under a .jpg name (StbImageSharp decodes by content); a
            // real JPEG encoder is the upgrade if decoding ever keys on the extension.
            TestPngWriter.WritePng(
                Path.Combine(paths.SkinRoot, "Graphics", "1_background.jpg"), 1280, 720, 0x10, 0x18, 0x20);
        }

        SeedConfigDatabase(
            paths.ConfigDatabasePath,
            paths.DtxRoot,
            useBundledDefaultSkin ? ConfigManager.DefaultSkinPathToken : paths.SkinRoot,
            useBundledDefaultSkin ? Path.Combine(paths.AppDataRoot, "System") : paths.SkinRoot,
            apiPort,
            PlaySpeedRange.Default,
            PitchRange.Default,
            AllAutoPlayLanes,
            DrumsNoteDisplayStyle.Lanes,
            libraryUrl: libraryUrl);

        var boxDirectory = Path.Combine(paths.DtxRoot, "NeonBox");
        WriteNoteCountChart(Path.Combine(boxDirectory, "Boxed"), "boxed.dtx", NeonBoxedSongTitle, 30, 11);
        File.WriteAllText(Path.Combine(boxDirectory, "box.def"), $"#TITLE: {NeonBoxTitle}\n", Encoding.UTF8);

        WriteNoteCountChart(paths.SongDirectory, "basic.dtx", NeonMultiSongTitle, 10, NeonMultiNoteCounts[0]);
        WriteNoteCountChart(paths.SongDirectory, "advanced.dtx", NeonMultiSongTitle, 40, NeonMultiNoteCounts[1]);
        WriteNoteCountChart(paths.SongDirectory, "extreme.dtx", NeonMultiSongTitle, 70, NeonMultiNoteCounts[2]);
        File.WriteAllText(
            Path.Combine(paths.SongDirectory, "set.def"),
            string.Join(
                '\n',
                $"#TITLE {NeonMultiSongTitle}",
                "#L1LABEL BASIC",
                "#L1FILE basic.dtx",
                "#L2LABEL ADVANCED",
                "#L2FILE advanced.dtx",
                "#L3LABEL EXTREME",
                "#L3FILE extreme.dtx",
                string.Empty),
            Encoding.UTF8);

        var soloDirectory = Path.Combine(paths.DtxRoot, "NeonSolo");
        WriteNoteCountChart(soloDirectory, "solo.dtx", NeonSoloSongTitle, 50, 9);
        File.WriteAllText(
            Path.Combine(paths.AppDataRoot, "authors.json"),
            JsonSerializer.Serialize(new
            {
                songs = new Dictionary<string, string> { [Path.Combine(soloDirectory, "solo.dtx")] = NeonAuthor },
                folders = new Dictionary<string, string>()
            }));

        return new E2EFixture(
            paths.RunRoot,
            paths.AppDataRoot,
            paths.SkinRoot,
            paths.DtxRoot,
            paths.SongDirectory,
            paths.ConfigDatabasePath,
            paths.ChartPath,
            Path.Combine(paths.SongDirectory, AudioFileName),
            paths.ArtifactRoot,
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// Builds the DTXCX-96 delete fixture: two plain song folders under one song
    /// root, no BOX and no set.def, so deleting the first song removes its whole
    /// folder. The target's chart declares a long preview sound so the confirmed
    /// delete lands while the prepared preview is still playing. The sandbox skin
    /// is minimal, like <see cref="Build"/>; the keeper is never started.
    /// </summary>
    public static E2EFixture BuildSongDeleteFixture(
        string runRoot,
        string repoRoot,
        int apiPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var paths = CreateRunPaths(
            runRoot,
            repoRoot,
            DeleteTargetDirectoryName,
            DeleteTargetChartFileName);

        Directory.CreateDirectory(paths.AppDataRoot);
        Directory.CreateDirectory(paths.SkinRoot);
        Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Graphics"));
        Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Sounds"));
        Directory.CreateDirectory(Path.Combine(paths.SkinRoot, "Script"));
        Directory.CreateDirectory(paths.SongDirectory);
        Directory.CreateDirectory(paths.ArtifactRoot);

        SeedConfigDatabase(
            paths.ConfigDatabasePath,
            paths.DtxRoot,
            paths.SkinRoot,
            paths.SkinRoot,
            apiPort,
            PlaySpeedRange.Default,
            PitchRange.Default,
            AllAutoPlayLanes,
            DrumsNoteDisplayStyle.Lanes);

        WriteNoteCountChart(
            paths.SongDirectory,
            DeleteTargetChartFileName,
            DeleteTargetSongTitle,
            drumLevel: 30,
            noteCount: 4,
            previewFileName: DeletePreviewFileName);
        // One pass of a 660 Hz tone, long enough for the preview to still be playing
        // when the test presses Delete after the two-second elapsed wait.
        WriteToneWave(
            Path.Combine(paths.SongDirectory, DeletePreviewFileName),
            RenderPreviewFrequencyHz,
            durationSeconds: 15.0,
            toneSeconds: 15.0);
        WriteNoteCountChart(
            Path.Combine(paths.DtxRoot, DeleteKeeperDirectoryName),
            DeleteKeeperChartFileName,
            DeleteKeeperSongTitle,
            drumLevel: 40,
            noteCount: 6);

        // Ship hit_fx.png so the sandbox skin matches the bundled System skin.
        File.WriteAllBytes(
            Path.Combine(paths.SkinRoot, "Graphics", "hit_fx.png"),
            Convert.FromBase64String(HitEffectPngBase64));

        return new E2EFixture(
            paths.RunRoot,
            paths.AppDataRoot,
            paths.SkinRoot,
            paths.DtxRoot,
            paths.SongDirectory,
            paths.ConfigDatabasePath,
            paths.ChartPath,
            Path.Combine(paths.SongDirectory, AudioFileName),
            paths.ArtifactRoot,
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// A chart of <paramref name="noteCount"/> snare 16ths, with its own audio. A BGM event
    /// in bar 8 keeps the song playing well over 10 s without adding a drum note.
    /// </summary>
    private static void WriteNoteCountChart(
        string directory,
        string chartFileName,
        string title,
        int drumLevel,
        int noteCount,
        string? previewFileName = null)
    {
        Directory.CreateDirectory(directory);
        var lines = new List<string>
        {
            $"#TITLE: {title}",
            "#ARTIST: CI",
            "#BPM: 120",
            $"#DLEVEL: {drumLevel}",
            $"#WAV01: {AudioFileName}",
        };
        if (previewFileName is not null)
            lines.Add($"#PREVIEW: {previewFileName}");
        lines.AddRange(new[]
        {
            string.Empty,
            $"#00012: {BuildChipRow(0, noteCount)}",
            "#00801: 01",
            string.Empty,
        });
        File.WriteAllText(
            Path.Combine(directory, chartFileName),
            string.Join('\n', lines),
            Encoding.UTF8);
        WriteDeterministicWave(Path.Combine(directory, AudioFileName));
    }

    private static E2ERunPaths CreateRunPaths(
        string runRoot,
        string repoRoot,
        string songDirectoryName = "AutoPlaySmoke",
        string chartFileName = "autoplay-smoke.dtx")
    {
        var normalizedRunRoot = Path.GetFullPath(runRoot);
        var normalizedRepoRoot = Path.GetFullPath(repoRoot);
        var appDataRoot = Path.Combine(normalizedRunRoot, "appdata");
        var skinRoot = Path.Combine(normalizedRunRoot, "System");
        var dtxRoot = Path.Combine(normalizedRunRoot, "DTXFiles");
        var songDirectory = Path.Combine(dtxRoot, songDirectoryName);
        var artifactRoot = Environment.GetEnvironmentVariable(ArtifactRootEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(artifactRoot))
        {
            artifactRoot = Path.Combine(normalizedRunRoot, "TestResults", "e2e");
        }
        else if (!Path.IsPathRooted(artifactRoot))
        {
            artifactRoot = Path.Combine(normalizedRepoRoot, artifactRoot);
        }

        return new E2ERunPaths(
            normalizedRunRoot,
            appDataRoot,
            skinRoot,
            dtxRoot,
            songDirectory,
            Path.Combine(appDataRoot, "config.db"),
            Path.Combine(songDirectory, chartFileName),
            Path.GetFullPath(artifactRoot));
    }

    /// <summary>
    /// Writes the fixture's complete canonical v1 snapshot in one transaction.
    /// Sparse per-lane AutoPlay rows are generated from the lane set: the full
    /// smokes pass every lane 0..9, a manual-play fixture passes an empty set,
    /// and the rank fixture passes only the BD lane. Scalar bools use the
    /// game's canonical bool.ToString() form and the sparse rows the lowercase
    /// form, mirroring a game-written snapshot.
    /// </summary>
    private static void SeedConfigDatabase(
        string configDatabasePath,
        string dtxRoot,
        string skinPath,
        string systemSkinRoot,
        int apiPort,
        int playSpeedPercent,
        int pitchSemitones,
        IReadOnlyCollection<int> autoPlayLanes,
        DrumsNoteDisplayStyle noteDisplayStyle,
        bool noFail = true,
        string libraryUrl = "")
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SkinPath"] = skinPath,
            ["SongRoot.0"] = dtxRoot,
            ["UseBoxDefSkin"] = "False",
            ["SystemSkinRoot"] = systemSkinRoot,
            ["ScreenWidth"] = "1280",
            ["ScreenHeight"] = "720",
            ["FullScreen"] = "False",
            ["VSyncWait"] = "False",
            ["ScrollSpeed"] = "100",
            ["PlaySpeedPercent"] = playSpeedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PitchSemitones"] = pitchSemitones.ToString(System.Globalization.CultureInfo.InvariantCulture),
            // Canonical enum name: the game reads this key by name, case-insensitively.
            ["NoteDisplayStyle"] = noteDisplayStyle.ToString(),
            ["NoFail"] = noFail.ToString(),
            ["InputAdjustMs"] = "0",
            ["EnableGameApi"] = "True",
            ["GameApiPort"] = apiPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["GameApiKey"] = ApiKey,
            // DTXCX-85: fixtures make no online library requests unless a test passes one.
            ["LibraryUrl"] = libraryUrl,
        };

        foreach (var lane in autoPlayLanes)
            rows[$"AutoPlay.{lane}"] = "true";

        new SqliteConfigStore(configDatabasePath).Save(rows);
    }

    private static string BuildChart(
        bool includeBackgroundVideo = false,
        int extraChartBars = 0,
        int drumNoteTailBars = 0,
        bool includeTempoTail = false,
        string? title = null,
        string? artist = null)
    {
        var lines = new List<string>
        {
            $"#TITLE: {title ?? SongTitle}",
            $"#ARTIST: {artist ?? "CI"}",
            "#BPM: 120",
            "#DLEVEL: 10",
            $"#WAV01: {AudioFileName}",
            $"#PREVIEW: {AudioFileName}",
        };
        if (includeTempoTail)
        {
            lines.Add("#BPM01: 240");
        }
        if (includeBackgroundVideo)
        {
            lines.Add($"#AVI01: {BackgroundVideoFileName}");
        }
        lines.AddRange(new[]
        {
            string.Empty,
            "; Short deterministic AutoPlay pattern with generated local audio.",
            "#00001: 0100000000000000",
            "#00011: 0100000000000000",
            "#00012: 0001000000000000",
            "#00013: 0000010000000000",
            "#00111: 0100000000000000",
            "#00112: 0001000000000000",
            "#00113: 0000010000000000",
        });
        if (includeBackgroundVideo)
        {
            // Channel 54 = #AVI trigger: start at bar 0 and retrigger twice per bar
            // from bar 1 onward so the one-second video stays active across every
            // two-second (120 BPM) bar. The tempo tail changes this premise for its
            // tail bars: the video player spawns a fresh ffmpeg on every trigger,
            // so with 240 BPM tail bars the second "01" would restart the clip
            // every 500 ms (375 ms in bar 3) — before any frame can decode — and
            // those bars emit a single bar-start trigger instead (see the drum
            // tail below); at 120 BPM the twice-per-bar retrigger stays correct.
            lines.Add("#00054: 01");
            lines.Add("#00154: 0101");
        }
        if (includeTempoTail)
        {
            // Tempo tail (HPA-773 E2E sampling): bars 0–1 stay 120 BPM (2000 ms
            // each, bar-1 video retrigger at 2000 ms unchanged). Channel 08 pair
            // ticks are pairIndex/pairCount * 192, so the 01 of "0001" lands at
            // bar 2 tick 96 = 5000 ms. Bar 2 then ends at 5500 ms, the 0.75
            // measure length shortens bar 3 to 750 ms (5500–6250 ms), and the
            // restored 1.0 carries forward so bar k >= 4 starts at
            // 6250 + (k-4) * 1000 ms at 240 BPM. With a 12-bar drum tail the
            // last note (bar 13 tick 48) lands at 15500 ms; 14 real measures.
            lines.Add("#00208: 0001");
            lines.Add("#00302: 0.75");
            lines.Add("#00402: 1.0");
        }
        // Drum-note tail bars keep unjudged notes on the staff well past the
        // bar-1 boundary, so a mid-song capture predicate cannot run out of
        // notes while a slow screenshot round-trip is in flight. With the tempo
        // tail enabled bar 2 lasts 1500 ms (1000 ms at 120 BPM up to the tick-96
        // change plus 500 ms at 240 BPM), bar 3 is 0.75 × 1000 ms = 750 ms, and
        // the later tail bars last 1000 ms each at 240 BPM.
        for (var bar = 2; bar < 2 + drumNoteTailBars; bar++)
        {
            lines.Add($"#{bar:D3}11: 0100000000000000");
            lines.Add($"#{bar:D3}12: 0001000000000000");
            lines.Add($"#{bar:D3}13: 0000010000000000");
            if (includeBackgroundVideo)
            {
                // Tempo-tail tail bars last at most 1000 ms (750 ms in bar 3), so
                // one bar-start trigger plays the one-second clip across the whole
                // bar and a decoded frame shows after ffmpeg startup; "0101" would
                // restart the player before its first frame.
                lines.Add(includeTempoTail ? $"#{bar:D3}54: 01" : $"#{bar:D3}54: 0101");
            }
        }
        // Each extra bar is two seconds at 120 BPM — one second when the tempo
        // tail holds 240 BPM from bar 2 tick 96 onward — appended after any
        // drum-note tail bars so the two extensions add up rather than overlap.
        // Used by tests that need a Performance window wide enough for
        // completion waits.
        for (var bar = 2 + drumNoteTailBars; bar < 2 + drumNoteTailBars + extraChartBars; bar++)
        {
            lines.Add($"#{bar:D3}01: 0100000000000000");
        }
        lines.Add(string.Empty);
        return string.Join('\n', lines);
    }

    /// <summary>
    /// HPA-1121 rank-smoke chart at 120 BPM: 77 BD chips (channel 0x13, lane 5
    /// — the seeded AutoPlay lane) packed as 16ths across bars 0–4, then 23 SN
    /// chips (channel 0x12, lane 3) filling the rest of bar 4 and bars 5–6.
    /// Every SN chip lands after the last BD chip, so the run judges 77
    /// Perfect with a max combo of 77 and 23 Miss: Playing Skill is
    /// 77·0.85 + 77·0.15 = 77.00, which NX's rank table grades A. The last
    /// chip sits at 12.375 s and the chart ends ~12.9 s later.
    /// </summary>
    private static string BuildRankChart()
    {
        var lines = new List<string>
        {
            $"#TITLE: {RankSongTitle}",
            "#ARTIST: CI",
            "#BPM: 120",
            "#DLEVEL: 10",
            $"#WAV01: {AudioFileName}",
            $"#PREVIEW: {AudioFileName}",
            string.Empty,
            "; 77 AutoPlay BD 16ths then 23 manual SN 16ths: exactly 77.00% skill.",
        };
        for (var bar = 0; bar <= 3; bar++)
        {
            lines.Add($"#{bar:D3}13: {BuildChipRow(0, 16)}");
        }
        lines.Add($"#00413: {BuildChipRow(0, 13)}");
        lines.Add($"#00412: {BuildChipRow(13, 3)}");
        lines.Add($"#00512: {BuildChipRow(0, 16)}");
        lines.Add($"#00612: {BuildChipRow(0, 4)}");
        lines.Add(string.Empty);
        return string.Join('\n', lines);
    }

    /// <summary>
    /// One 16-cell measure row: each cell is a two-character
    /// DTX pair, so 16 cells per row make every cell a 16th note at 120 BPM.
    /// Cells [<paramref name="firstCell"/>, +<paramref name="cellCount"/>) carry
    /// a chip ("01"); the rest stay blank ("00").
    /// </summary>
    private static string BuildChipRow(int firstCell, int cellCount)
    {
        var row = new StringBuilder(32);
        for (var cell = 0; cell < 16; cell++)
        {
            row.Append(cell >= firstCell && cell < firstCell + cellCount ? "01" : "00");
        }
        return row.ToString();
    }

    // Mixed-case render fixture (HPA-1020 §2d): the library half of the CLI
    // smoke proves exact-first fallback end to end. The chart reference stays
    // name-exact (backslash separators only) because prepared-chart lookup
    // matches the persisted library path ordinally; the case drift lives in
    // the discovered SET.def name and the chip/BGM/preview/AVI/jacket media
    // the fallback must resolve to real files.
    public const string MixedCaseSetFileName = "SET.DEF";
    public const string MixedCaseChartsDirName = "Charts";
    public const string MixedCaseChartFileName = "Song.DTX";
    public const string MixedCaseChipFileName = "Chip.WAV";
    public const string MixedCaseBgmFileName = "BGM.Wav";
    public const string MixedCasePreviewFileName = "Preview.WAV";
    public const string MixedCaseAviFileName = "Tiny-Bga-Flash.AVI";
    public const string MixedCaseJacketFileName = "JACKET.PNG";
    public const string MixedCasePreviewReference = "preview.wav";

    /// <summary>
    /// Builds the mixed-case render library: an enclosing song root holding
    /// one band folder with an uppercase <c>SET.DEF</c> referencing a nested
    /// backslash-separated chart, plus case-drifted chip/BGM/preview/AVI and
    /// jacket media. With <paramref name="includePreviewAudio"/> false the
    /// chart references a missing preview, which prepared-chart validation
    /// rejects after launch (the failure smoke). With
    /// <paramref name="includeBackgroundVideo"/> false the chart carries no
    /// #AVI01 or channel-54 triggers and the AVI is not staged (the BGA
    /// control render: same scene without any background video).
    /// </summary>
    public static E2EFixture BuildMixedCaseRenderFixture(
        string runRoot,
        string repoRoot,
        int apiPort,
        bool includePreviewAudio = true,
        bool includeBackgroundVideo = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var normalizedRunRoot = Path.GetFullPath(runRoot);
        var normalizedRepoRoot = Path.GetFullPath(repoRoot);
        var appDataRoot = Path.Combine(normalizedRunRoot, "appdata");
        var skinRoot = Path.Combine(normalizedRunRoot, "System");
        var songRoot = Path.Combine(normalizedRunRoot, "MixedLibrary");
        var bandDirectory = Path.Combine(songRoot, "MixedBand");
        var songDirectory = Path.Combine(bandDirectory, MixedCaseChartsDirName);
        var artifactRoot = Environment.GetEnvironmentVariable(ArtifactRootEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(artifactRoot))
        {
            artifactRoot = Path.Combine(normalizedRunRoot, "TestResults", "e2e");
        }
        else if (!Path.IsPathRooted(artifactRoot))
        {
            artifactRoot = Path.Combine(normalizedRepoRoot, artifactRoot);
        }

        Directory.CreateDirectory(appDataRoot);
        Directory.CreateDirectory(Path.Combine(skinRoot, "Graphics"));
        Directory.CreateDirectory(Path.Combine(skinRoot, "Sounds"));
        Directory.CreateDirectory(Path.Combine(skinRoot, "Script"));
        Directory.CreateDirectory(songDirectory);
        Directory.CreateDirectory(Path.GetFullPath(artifactRoot));

        SeedConfigDatabase(
            Path.Combine(appDataRoot, "config.db"),
            songRoot,
            skinRoot,
            skinRoot,
            apiPort,
            PlaySpeedRange.SnapAndClamp(PlaySpeedRange.Default),
            PitchRange.SnapAndClamp(PitchRange.Default),
            AllAutoPlayLanes,
            DrumsNoteDisplayStyle.Lanes);

        var previewReference = includePreviewAudio
            ? MixedCasePreviewReference
            : "absent-preview.wav";
        var chartPath = Path.Combine(songDirectory, MixedCaseChartFileName);
        File.WriteAllText(chartPath, BuildMixedCaseRenderChart(previewReference, includeBackgroundVideo), Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(bandDirectory, MixedCaseSetFileName),
            "#TITLE Mixed Band Render\n#L1LABEL Basic\n#L1FILE Charts\\Song.DTX\n",
            Encoding.UTF8);
        WriteToneWave(
            Path.Combine(songDirectory, MixedCaseChipFileName),
            RenderChipFrequencyHz,
            durationSeconds: 0.5,
            toneSeconds: 0.1);
        WriteToneWave(
            Path.Combine(songDirectory, MixedCaseBgmFileName),
            RenderBgmFrequencyHz,
            durationSeconds: 12.0,
            toneSeconds: 0.2);
        if (includePreviewAudio)
        {
            WriteToneWave(
                Path.Combine(songDirectory, MixedCasePreviewFileName),
                RenderPreviewFrequencyHz,
                durationSeconds: 2.0,
                toneSeconds: 2.0);
        }
        if (includeBackgroundVideo)
        {
            File.Copy(
                Path.Combine(normalizedRepoRoot, "DTXMania.Test", "TestData", "Video", BgaPresenceVideoFileName),
                Path.Combine(songDirectory, MixedCaseAviFileName),
                overwrite: true);
        }
        File.WriteAllBytes(
            Path.Combine(songDirectory, MixedCaseJacketFileName),
            Convert.FromBase64String(HitEffectPngBase64));
        File.WriteAllBytes(
            Path.Combine(skinRoot, "Graphics", "hit_fx.png"),
            Convert.FromBase64String(HitEffectPngBase64));

        return new E2EFixture(
            normalizedRunRoot,
            appDataRoot,
            skinRoot,
            songRoot,
            songDirectory,
            Path.Combine(appDataRoot, "config.db"),
            chartPath,
            Path.Combine(songDirectory, MixedCaseChipFileName),
            Path.GetFullPath(artifactRoot),
            apiPort,
            ApiKey);
    }

    /// <summary>
    /// Mixed-case render chart: the six-note render marker shape with
    /// case-drifted media references (the on-disk files carry different
    /// casing) and, unless <paramref name="includeBackgroundVideo"/> is
    /// false, a single #AVI01 plus one channel-54 trigger at bar 1 (chart
    /// 2000 ms) so the offline render exercises BGA playback. The trigger
    /// fires once and is never retriggered: every retrigger cancels the
    /// decode generation before it can publish, and the clip (3 s) covers
    /// chart 2000-5000 ms, so samples at chart 3000/3500 ms are in-clip
    /// with 1 s margins on a calibrated ~15 s preview-to-performance offset.
    /// </summary>
    private static string BuildMixedCaseRenderChart(string previewReference, bool includeBackgroundVideo = true)
    {
        var lines = new List<string>
        {
            $"#TITLE: {SongTitle} Mixed Case",
            "#ARTIST: CI",
            "#BPM: 120",
            "#DLEVEL: 10",
            "#WAV01: chip.wav",
            "#WAV02: bgm.wav",
            $"#PREVIEW: {previewReference}",
            "#PREIMAGE: jacket.png",
        };
        if (includeBackgroundVideo)
        {
            lines.Add($"#AVI01: {BgaPresenceVideoFileName}");
        }
        lines.AddRange(new[]
        {
            string.Empty,
            "; Render-audio markers: BGM 440 Hz at time zero, chip 1320 Hz from bar 2.",
            "#00211: 0100000000000000",
            "#00212: 0001000000000000",
            "#00213: 0000010000000000",
            "#00311: 0100000000000000",
            "#00312: 0001000000000000",
            "#00313: 0000010000000000",
            string.Empty,
        });
        if (includeBackgroundVideo)
        {
            lines.Add("#00154: 01");
        }
        lines.Add(string.Empty);
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Render-audio marker chart: the BGM marker is the main background file at
    /// chart time zero, and the first chip lands on bar 2 (4000 ms at 120 BPM).
    /// Six notes keep the existing cleared-Result assertions. With background
    /// video requested, emits #AVI01 and channel 54 triggers (reusing the
    /// existing fixture pattern) so the offline render actually exercises BGA
    /// playback instead of merely staging the AVI.
    /// </summary>
    private static string BuildRenderChart(bool includeBackgroundVideo = false)
    {
        var lines = new List<string>
        {
            $"#TITLE: {SongTitle}",
            "#ARTIST: CI",
            "#BPM: 120",
            "#DLEVEL: 10",
            $"#WAV01: {RenderChipFileName}",
            $"#WAV02: {RenderBgmFileName}",
            $"#PREVIEW: {RenderPreviewFileName}",
        };
        if (includeBackgroundVideo)
        {
            lines.Add($"#AVI01: {BackgroundVideoFileName}");
        }

        lines.AddRange(new[]
        {
            string.Empty,
            "; Render-audio markers: BGM 440 Hz at time zero, chip 1320 Hz from bar 2.",
            "#00211: 0100000000000000",
            "#00212: 0001000000000000",
            "#00213: 0000010000000000",
            "#00311: 0100000000000000",
            "#00312: 0001000000000000",
            "#00313: 0000010000000000",
            string.Empty,
        });
        if (includeBackgroundVideo)
        {
            // Bars 2-3 last 2000 ms each at 120 BPM; retrigger the one-second
            // clip at each bar start and mid-bar 3 so BGA stays active across
            // the chart (same twice-per-bar pattern as the base chart).
            lines.Add("#00254: 01");
            lines.Add("#00354: 0101");
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Mono 16-bit 48 kHz tone fixture: a bounded tone followed by silence (or a
    /// continuous tone when <paramref name="toneSeconds"/> covers the file).
    /// The normalizer upmixes it to the capture's stereo grid.
    /// </summary>
    private static void WriteToneWave(
        string path,
        double frequencyHz,
        double durationSeconds,
        double toneSeconds,
        double amplitude = 0.2)
    {
        const int sampleRate = 48_000;
        const short channelCount = 1;
        const short bitsPerSample = 16;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var toneSamples = (int)(sampleRate * toneSeconds);
        var bytesPerSample = bitsPerSample / 8;
        var dataLength = sampleCount * channelCount * bytesPerSample;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * bytesPerSample);
        writer.Write((short)(channelCount * bytesPerSample));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);

        for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            var sample = sampleIndex < toneSamples
                ? (short)Math.Round(
                    Math.Sin(2.0 * Math.PI * frequencyHz * sampleIndex / sampleRate)
                    * short.MaxValue * amplitude)
                : (short)0;
            writer.Write(sample);
        }
    }

    private static void WriteDeterministicWave(string path)
    {
        const int sampleRate = 44_100;
        const short channelCount = 1;
        const short bitsPerSample = 16;
        const double frequencyHz = 440.0;
        const double durationSeconds = 1.0;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var bytesPerSample = bitsPerSample / 8;
        var dataLength = sampleCount * channelCount * bytesPerSample;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * bytesPerSample);
        writer.Write((short)(channelCount * bytesPerSample));
        writer.Write(bitsPerSample);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);

        for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
        {
            var phase = 2.0 * Math.PI * frequencyHz * sampleIndex / sampleRate;
            var sample = (short)Math.Round(Math.Sin(phase) * short.MaxValue * 0.20);
            writer.Write(sample);
        }
    }
}
