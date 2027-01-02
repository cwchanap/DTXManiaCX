using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Song;
using Microsoft.Data.Sqlite;

namespace DTXMania.E2E.Fixtures;

[Trait("Category", "E2E-Support")]
[Collection("E2EFixture")]
public sealed class E2EFixtureBuilderTests
{
    [Fact]
    public async Task Build_ShouldWriteConfigAndGeneratedChart()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Directory.GetCurrentDirectory();

        try
        {
            var fixture = E2EFixtureBuilder.Build(root, repoRoot, apiPort: 18080);

            Assert.Equal(Path.GetFullPath(root), fixture.RunRoot);
            Assert.Equal(Path.Combine(fixture.RunRoot, "appdata"), fixture.AppDataRoot);
            Assert.Equal(Path.Combine(fixture.RunRoot, "System"), fixture.SkinRoot);
            Assert.Equal(Path.Combine(fixture.RunRoot, "DTXFiles"), fixture.DtxRoot);
            Assert.Equal(Path.Combine(fixture.DtxRoot, "AutoPlaySmoke"), fixture.SongDirectory);
            Assert.Equal(
                Path.Combine(fixture.AppDataRoot, "config.db"),
                fixture.ConfigDatabasePath);
            Assert.Equal(Path.Combine(fixture.SongDirectory, "autoplay-smoke.dtx"), fixture.ChartPath);
            Assert.Equal(Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.AudioFileName), fixture.AudioPath);
            Assert.Equal(Path.Combine(fixture.RunRoot, "TestResults", "e2e"), fixture.ArtifactRoot);
            Assert.Equal(new Uri("http://127.0.0.1:18080/"), fixture.ApiBaseUri);
            Assert.Equal(new Uri("http://127.0.0.1:18080/jsonrpc"), fixture.JsonRpcUri);

            Assert.True(Directory.Exists(fixture.AppDataRoot));
            Assert.True(Directory.Exists(fixture.SkinRoot));
            Assert.True(Directory.Exists(Path.Combine(fixture.SkinRoot, "Graphics")));
            Assert.True(Directory.Exists(Path.Combine(fixture.SkinRoot, "Sounds")));
            Assert.True(Directory.Exists(Path.Combine(fixture.SkinRoot, "Script")));
            Assert.True(Directory.Exists(fixture.DtxRoot));
            Assert.True(Directory.Exists(fixture.SongDirectory));
            Assert.True(Directory.Exists(fixture.ArtifactRoot));
            Assert.True(File.Exists(fixture.ConfigDatabasePath));
            Assert.False(File.Exists(Path.Combine(fixture.AppDataRoot, "Config.ini")));
            Assert.True(File.Exists(fixture.ChartPath));
            Assert.True(File.Exists(fixture.AudioPath));

            // The sandbox skin must ship a valid hit_fx.png so it mirrors the bundled
            // System skin (validated by DefaultSkinAssetsTests).
            var hitEffectPath = Path.Combine(fixture.SkinRoot, "Graphics", "hit_fx.png");
            Assert.True(File.Exists(hitEffectPath));
            var hitEffectBytes = File.ReadAllBytes(hitEffectPath);
            Assert.Equal(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                hitEffectBytes.Take(8).ToArray());

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal("True", seededRows["EnableGameApi"]);
            Assert.Equal("e2e-autoplay-smoke-key", seededRows["GameApiKey"]);
            Assert.Equal("18080", seededRows["GameApiPort"]);
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.Equal("true", seededRows[$"AutoPlay.{lane}"]);
            }
            Assert.False(seededRows.ContainsKey("AutoPlay"));
            Assert.Equal("True", seededRows["NoFail"]);
            Assert.Equal("100", seededRows["PlaySpeedPercent"]);
            Assert.Equal("0", seededRows["PitchSemitones"]);
            Assert.Equal("1280", seededRows["ScreenWidth"]);
            Assert.Equal("720", seededRows["ScreenHeight"]);
            Assert.Equal("False", seededRows["FullScreen"]);
            Assert.Equal("False", seededRows["VSyncWait"]);
            Assert.Equal("0", seededRows["InputAdjustMs"]);
            Assert.Equal(fixture.DtxRoot, seededRows["SongRoot.0"]);
            Assert.Equal(fixture.SkinRoot, seededRows["SkinPath"]);
            Assert.Equal(fixture.SkinRoot, seededRows["SystemSkinRoot"]);
            Assert.Equal("", seededRows["LibraryUrl"]);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#TITLE: E2E AutoPlay Smoke", chart);
            Assert.Contains("#BPM: 120", chart);
            Assert.Contains($"#WAV01: {E2EFixtureBuilder.AudioFileName}", chart);
            Assert.Contains($"#PREVIEW: {E2EFixtureBuilder.AudioFileName}", chart);
            Assert.Contains("#00001:", chart);
            Assert.Contains("#00011:", chart);

            var audioBytes = File.ReadAllBytes(fixture.AudioPath);
            Assert.True(audioBytes.Length > 44);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(audioBytes, 0, 4));
            Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(audioBytes, 8, 4));

            // The fixture preseeds the authoritative config.db; loading it
            // through the production ConfigManager (explicit-path constructor,
            // no process-global DTXMANIA_APPDATA_ROOT mutation) round-trips
            // every fixture value.
            var configManager = new ConfigManager(fixture.ConfigDatabasePath);
            configManager.LoadConfig();
            Assert.True(File.Exists(fixture.ConfigDatabasePath));

            Assert.True(configManager.Config.EnableGameApi);
            Assert.Equal("e2e-autoplay-smoke-key", configManager.Config.GameApiKey);
            Assert.Equal(18080, configManager.Config.GameApiPort);
            Assert.True(configManager.Config.AutoPlayLanes.SetEquals(Enumerable.Range(0, 10)));
            Assert.True(configManager.Config.NoFail);
            Assert.Equal(100, configManager.Config.PlaySpeedPercent);
            Assert.Equal(0, configManager.Config.PitchSemitones);
            Assert.Equal(fixture.DtxRoot, configManager.Config.SongRoots[0]);
            Assert.Equal(fixture.SkinRoot, configManager.Config.SkinPath);
            Assert.Equal(fixture.SkinRoot, configManager.Config.SystemSkinRoot);
            Assert.Equal("", configManager.Config.LibraryUrl);

            var parsedChart = await DTXChartParser.ParseAsync(fixture.ChartPath);
            var (song, songChart) = await DTXChartParser.ParseSongEntitiesAsync(fixture.ChartPath);

            Assert.Equal("E2E AutoPlay Smoke", song.Title);
            Assert.Equal(10, songChart.DrumLevel);
            Assert.Equal(120.0, parsedChart.Bpm);
            Assert.Equal(6, parsedChart.TotalNotes);
            Assert.True(parsedChart.DurationMs > 0);
        }
        finally
        {
            // Release pooled SQLite handles (the test loads config.db via the
            // real ConfigManager) so recursive deletion works on Windows CI.
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithExtraChartBars_ShouldAppendBars()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                extraChartBars: 3);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#00201:", chart);
            Assert.Contains("#00401:", chart);
            Assert.DoesNotContain("#00501:", chart);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithLibraryUrl_ShouldSeedItAndKeepDefaultEmpty()
    {
        var defaultRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var libraryRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        const string libraryUrl = "http://127.0.0.1:18123";

        try
        {
            var defaultFixture = E2EFixtureBuilder.Build(
                defaultRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);
            Assert.Equal("", new SqliteConfigStore(defaultFixture.ConfigDatabasePath).Load()["LibraryUrl"]);

            var libraryFixture = E2EFixtureBuilder.Build(
                libraryRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                libraryUrl: libraryUrl);
            Assert.Equal(
                libraryUrl,
                new SqliteConfigStore(libraryFixture.ConfigDatabasePath).Load()["LibraryUrl"]);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(defaultRoot))
                Directory.Delete(defaultRoot, recursive: true);
            if (Directory.Exists(libraryRoot))
                Directory.Delete(libraryRoot, recursive: true);
        }
    }

    [Fact]
    public void BuildNeonSongSelectFixture_WithLibraryUrl_ShouldSeedItAndKeepDefaultEmpty()
    {
        var defaultRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var libraryRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        const string libraryUrl = "http://127.0.0.1:18124";

        try
        {
            var defaultFixture = E2EFixtureBuilder.BuildNeonSongSelectFixture(
                defaultRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                useBundledDefaultSkin: true);
            Assert.Equal("", new SqliteConfigStore(defaultFixture.ConfigDatabasePath).Load()["LibraryUrl"]);

            var libraryFixture = E2EFixtureBuilder.BuildNeonSongSelectFixture(
                libraryRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                useBundledDefaultSkin: true,
                libraryUrl: libraryUrl);
            Assert.Equal(
                libraryUrl,
                new SqliteConfigStore(libraryFixture.ConfigDatabasePath).Load()["LibraryUrl"]);
            var configManager = new ConfigManager(libraryFixture.ConfigDatabasePath);
            configManager.LoadConfig();
            Assert.Equal(libraryUrl, configManager.Config.LibraryUrl);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(defaultRoot))
                Directory.Delete(defaultRoot, recursive: true);
            if (Directory.Exists(libraryRoot))
                Directory.Delete(libraryRoot, recursive: true);
        }
    }

    [Fact]
    public void Build_WithNoFailDisabled_ShouldSeedNoFailFalse()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                noFail: false);

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal("False", seededRows["NoFail"]);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Build_WithDrumNoteTailBars_ShouldExtendDrumNotesAndVideoRetriggers()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));

        try
        {
            // includeBackgroundVideo copies the committed rawvideo fixture out
            // of the repo tree; a stub stands in because the test cwd is the
            // build output directory, not the repo root.
            var videoDirectory = Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video");
            Directory.CreateDirectory(videoDirectory);
            File.WriteAllBytes(
                Path.Combine(videoDirectory, E2EFixtureBuilder.BackgroundVideoFileName),
                new byte[] { 0x01 });

            var fixture = E2EFixtureBuilder.Build(
                root,
                repoRoot,
                apiPort: 18080,
                includeBackgroundVideo: true,
                drumNoteTailBars: 2);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#00211: 0100000000000000", chart);
            Assert.Contains("#00212: 0001000000000000", chart);
            Assert.Contains("#00213: 0000010000000000", chart);
            Assert.Contains("#00311: 0100000000000000", chart);
            Assert.DoesNotContain("#00411:", chart);

            // Bar 1 re-triggers mid-bar and every tail bar restarts the
            // one-second clip twice, so the video stays active through the
            // widened capture window instead of ending at ~3s.
            Assert.Contains("#00154: 0101", chart);
            Assert.Contains("#00254: 0101", chart);
            Assert.Contains("#00354: 0101", chart);
            Assert.DoesNotContain("#00454:", chart);
            Assert.True(File.Exists(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.BackgroundVideoFileName)));

            var parsedChart = await DTXChartParser.ParseAsync(fixture.ChartPath);
            Assert.Equal(12, parsedChart.TotalNotes);
            Assert.Equal(
                new[] { 0.0, 2000.0, 3000.0, 4000.0, 5000.0, 6000.0, 7000.0 },
                parsedChart.VideoEvents.Select(videoEvent => videoEvent.TimeMs).ToArray());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void Build_WithDrumNoteTailBarsAndNoVideo_ShouldNotEmitVideoTriggers()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                drumNoteTailBars: 1);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#00211: 0100000000000000", chart);
            Assert.DoesNotContain("54:", chart);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithVideoAndNoDrumNoteTail_ShouldEmitConsistentBarOneRetrigger()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));

        try
        {
            var videoDirectory = Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video");
            Directory.CreateDirectory(videoDirectory);
            File.WriteAllBytes(
                Path.Combine(videoDirectory, E2EFixtureBuilder.BackgroundVideoFileName),
                new byte[] { 0x01 });

            var fixture = E2EFixtureBuilder.Build(
                root,
                repoRoot,
                apiPort: 18080,
                includeBackgroundVideo: true);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#00154: 0101\n", chart);
            Assert.DoesNotContain("#00211:", chart);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void Build_WithDrumNoteTailAndExtraChartBars_ShouldConcatenateWithoutOverlap()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                drumNoteTailBars: 2,
                extraChartBars: 3);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains("#00211:", chart);
            Assert.Contains("#00311:", chart);
            Assert.DoesNotContain("#00201:", chart);
            Assert.DoesNotContain("#00301:", chart);
            Assert.Contains("#00401:", chart);
            Assert.Contains("#00501:", chart);
            Assert.Contains("#00601:", chart);
            Assert.DoesNotContain("#00701:", chart);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithBundledDefaultSkin_ShouldUseDefaultTokenAndNoFixtureSkin()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // HPA-798 clean-first-run shape: no fixture skin directory exists and
            // the bootstrap config selects the bundled "Default" skin token, exactly
            // like a fresh install that has never picked a custom skin.
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                useBundledDefaultSkin: true);

            Assert.False(Directory.Exists(fixture.SkinRoot));

            var bundledRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal(ConfigManager.DefaultSkinPathToken, bundledRows["SkinPath"]);
            Assert.Equal(
                Path.Combine(fixture.AppDataRoot, "System"),
                bundledRows["SystemSkinRoot"]);

            var configManager = new ConfigManager(fixture.ConfigDatabasePath);
            configManager.LoadConfig();

            Assert.Equal(ConfigManager.DefaultSkinPathToken, configManager.Config.SkinPath);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(fixture.AppDataRoot, "System")),
                configManager.Config.SystemSkinRoot);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithoutAutoPlayLanes_ShouldLoadEmptyLaneSetThroughConfigManager()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // The manual-play seed used by the MIDI gameplay smoke: no
            // AutoPlay.{lane} rows at all.
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                enableAutoPlayLanes: false);

            var manualRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.False(manualRows.ContainsKey("AutoPlay"));
            Assert.DoesNotContain(manualRows.Keys, key => key.StartsWith("AutoPlay.", StringComparison.Ordinal));

            var configManager = new ConfigManager(fixture.ConfigDatabasePath);
            configManager.LoadConfig();

            Assert.Empty(configManager.Config.AutoPlayLanes);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithTabNoteDisplayStyle_ShouldLoadTabThroughConfigManager()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // HPA-411 Tab smoke seed: the preseeded config.db carries the
            // requested style as a canonical row.
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                noteDisplayStyle: DrumsNoteDisplayStyle.Tab);

            var tabRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal("Tab", tabRows["NoteDisplayStyle"]);

            var configManager = new ConfigManager(fixture.ConfigDatabasePath);
            configManager.LoadConfig();

            Assert.Equal(DrumsNoteDisplayStyle.Tab, configManager.Config.NoteDisplayStyle);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Build_WithPlaybackProfile_ShouldWriteCanonicalSpeedPitchAndDeterministicAudio()
    {
        var firstRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var secondRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var first = E2EFixtureBuilder.Build(
                firstRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                playSpeedPercent: 77,
                pitchSemitones: 3);
            var second = E2EFixtureBuilder.Build(
                secondRoot,
                Directory.GetCurrentDirectory(),
                apiPort: 18081,
                playSpeedPercent: 75,
                pitchSemitones: 3);

            var profileRows = new SqliteConfigStore(first.ConfigDatabasePath).Load();
            Assert.Equal("75", profileRows["PlaySpeedPercent"]);
            Assert.Equal("3", profileRows["PitchSemitones"]);
            Assert.Equal(
                File.ReadAllBytes(first.AudioPath),
                File.ReadAllBytes(second.AudioPath));
        }
        finally
        {
            if (Directory.Exists(firstRoot))
                Directory.Delete(firstRoot, recursive: true);
            if (Directory.Exists(secondRoot))
                Directory.Delete(secondRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Build_WithRenderAudioMarkersAndBackgroundVideo_ShouldEmitVideoEventsAndSixNotes()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));

        try
        {
            var videoDirectory = Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video");
            Directory.CreateDirectory(videoDirectory);
            File.WriteAllBytes(
                Path.Combine(videoDirectory, E2EFixtureBuilder.BackgroundVideoFileName),
                new byte[] { 0x01 });

            var fixture = E2EFixtureBuilder.Build(
                root,
                repoRoot,
                apiPort: 18080,
                includeBackgroundVideo: true,
                renderAudioMarkers: true);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.Contains($"#AVI01: {E2EFixtureBuilder.BackgroundVideoFileName}", chart);
            Assert.Contains("#00254: 01", chart);
            Assert.Contains("#00354: 0101", chart);
            Assert.True(File.Exists(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.BackgroundVideoFileName)));

            var parsedChart = await DTXMania.Game.Lib.Song.DTXChartParser.ParseAsync(fixture.ChartPath);
            Assert.Equal(6, parsedChart.TotalNotes);
            Assert.Equal(
                new[] { 4000.0, 6000.0, 7000.0 },
                parsedChart.VideoEvents.Select(videoEvent => videoEvent.TimeMs).ToArray());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Build_WithRenderAudioMarkersAndNoBackgroundVideo_ShouldEmitNoVideoTriggers()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.Build(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                renderAudioMarkers: true);

            var chart = File.ReadAllText(fixture.ChartPath);
            Assert.DoesNotContain("54:", chart);
            Assert.DoesNotContain("#AVI01:", chart);

            var parsedChart = await DTXMania.Game.Lib.Song.DTXChartParser.ParseAsync(fixture.ChartPath);
            Assert.Equal(6, parsedChart.TotalNotes);
            Assert.Empty(parsedChart.VideoEvents);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task BuildMixedCase_WithBackgroundVideo_ShouldEmitVideoEventsAndStageDriftedAvi()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));

        try
        {
            var videoDirectory = Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video");
            Directory.CreateDirectory(videoDirectory);
            File.WriteAllBytes(
                Path.Combine(videoDirectory, E2EFixtureBuilder.BgaPresenceVideoFileName),
                new byte[] { 0x01 });

            var fixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
                root,
                repoRoot,
                apiPort: 18080);

            var chart = await File.ReadAllTextAsync(fixture.ChartPath);
            Assert.Contains($"#AVI01: {E2EFixtureBuilder.BgaPresenceVideoFileName}", chart);
            Assert.Contains("#00154: 01", chart);
            Assert.DoesNotContain("#00254:", chart);
            Assert.DoesNotContain("#00354:", chart);
            Assert.True(File.Exists(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.MixedCaseAviFileName)));

            var parsedChart = await DTXMania.Game.Lib.Song.DTXChartParser.ParseAsync(fixture.ChartPath);
            Assert.Equal(6, parsedChart.TotalNotes);
            Assert.Equal(
                new[] { 2000.0 },
                parsedChart.VideoEvents.Select(videoEvent => videoEvent.TimeMs).ToArray());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public async Task BuildMixedCase_WithoutBackgroundVideo_ShouldEmitNoVideoTriggersOrAvi()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));

        try
        {
            var videoDirectory = Path.Combine(repoRoot, "DTXMania.Test", "TestData", "Video");
            Directory.CreateDirectory(videoDirectory);
            File.WriteAllBytes(
                Path.Combine(videoDirectory, E2EFixtureBuilder.BackgroundVideoFileName),
                new byte[] { 0x01 });

            var fixture = E2EFixtureBuilder.BuildMixedCaseRenderFixture(
                root,
                repoRoot,
                apiPort: 18080,
                includeBackgroundVideo: false);

            var chart = await File.ReadAllTextAsync(fixture.ChartPath);
            Assert.DoesNotContain("54:", chart);
            Assert.DoesNotContain("#AVI01:", chart);
            Assert.False(File.Exists(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.MixedCaseAviFileName)));

            var parsedChart = await DTXMania.Game.Lib.Song.DTXChartParser.ParseAsync(fixture.ChartPath);
            Assert.Equal(6, parsedChart.TotalNotes);
            Assert.Empty(parsedChart.VideoEvents);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public void Build_WhenArtifactRootEnvironmentOverrideIsSet_ShouldUseOverride()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var artifactRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-artifacts-" + Guid.NewGuid().ToString("N"));
        var previousArtifactRoot = Environment.GetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable);

        try
        {
            Environment.SetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable, artifactRoot);

            var fixture = E2EFixtureBuilder.Build(root, Directory.GetCurrentDirectory(), apiPort: 18080);

            Assert.Equal(Path.GetFullPath(artifactRoot), fixture.ArtifactRoot);
            Assert.True(Directory.Exists(fixture.ArtifactRoot));
        }
        finally
        {
            Environment.SetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable, previousArtifactRoot);

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(artifactRoot))
                Directory.Delete(artifactRoot, recursive: true);
        }
    }

    [Fact]
    public void Build_WhenArtifactRootEnvironmentOverrideIsRelative_ShouldResolveFromRepoRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));
        var repoRoot = Path.Combine(Path.GetTempPath(), "dtx-e2e-repo-" + Guid.NewGuid().ToString("N"));
        var artifactRoot = Path.Combine(repoRoot, "TestResults", "e2e");
        var previousArtifactRoot = Environment.GetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable);

        try
        {
            Directory.CreateDirectory(repoRoot);
            Environment.SetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable, "TestResults/e2e");

            var fixture = E2EFixtureBuilder.Build(root, repoRoot, apiPort: 18080);

            Assert.Equal(Path.GetFullPath(artifactRoot), fixture.ArtifactRoot);
            Assert.True(Directory.Exists(fixture.ArtifactRoot));
        }
        finally
        {
            Environment.SetEnvironmentVariable(E2EFixtureBuilder.ArtifactRootEnvironmentVariable, previousArtifactRoot);

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(repoRoot))
                Directory.Delete(repoRoot, recursive: true);
        }
    }

    [Fact]
    public async Task BuildTypographyFixture_ShouldWriteThreeSongsWithExactMetadataCodepoints()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // HPA-736 baseline library: bundled CX Neon skin (the defect
            // reproductions require it), autoplay lanes, fresh app-data.
            var fixture = E2EFixtureBuilder.BuildTypographyFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);

            Assert.Equal(
                Path.Combine(fixture.DtxRoot, E2EFixtureBuilder.TypographySongDirectoryName),
                fixture.SongDirectory);
            Assert.Equal(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.TypographyChartFileName),
                fixture.ChartPath);
            Assert.Equal(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.AudioFileName),
                fixture.AudioPath);
            Assert.False(Directory.Exists(fixture.SkinRoot));
            Assert.False(File.Exists(Path.Combine(fixture.AppDataRoot, "songs.db")));

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal(ConfigManager.DefaultSkinPathToken, seededRows["SkinPath"]);
            Assert.Equal(
                Path.Combine(fixture.AppDataRoot, "System"),
                seededRows["SystemSkinRoot"]);
            Assert.Equal("Lanes", seededRows["NoteDisplayStyle"]);
            Assert.Equal("100", seededRows["PlaySpeedPercent"]);
            Assert.Equal("0", seededRows["PitchSemitones"]);
            Assert.Equal("1280", seededRows["ScreenWidth"]);
            Assert.Equal("720", seededRows["ScreenHeight"]);
            for (var lane = 0; lane < 10; lane++)
            {
                Assert.Equal("true", seededRows[$"AutoPlay.{lane}"]);
            }

            var songSpecs = new[]
            {
                (E2EFixtureBuilder.TypographySongDirectoryName, E2EFixtureBuilder.TypographyChartFileName, E2EFixtureBuilder.TypographySongTitle, E2EFixtureBuilder.TypographySongArtist),
                (E2EFixtureBuilder.JapaneseSongDirectoryName, E2EFixtureBuilder.JapaneseChartFileName, E2EFixtureBuilder.JapaneseSongTitle, E2EFixtureBuilder.JapaneseSongArtist),
                (E2EFixtureBuilder.LiteralStarSongDirectoryName, E2EFixtureBuilder.LiteralStarChartFileName, E2EFixtureBuilder.LiteralStarSongTitle, E2EFixtureBuilder.LiteralStarSongArtist),
            };
            foreach (var (directoryName, chartFileName, expectedTitle, expectedArtist) in songSpecs)
            {
                var chartPath = Path.Combine(fixture.DtxRoot, directoryName, chartFileName);
                Assert.True(File.Exists(chartPath));
                Assert.True(File.Exists(
                    Path.Combine(fixture.DtxRoot, directoryName, E2EFixtureBuilder.AudioFileName)));

                var (song, songChart) = await DTXChartParser.ParseSongEntitiesAsync(chartPath);
                Assert.Equal(expectedTitle, song.Title);
                Assert.Equal(expectedArtist, song.Artist);
                // No chart ships a jacket: the missing-jacket fallback must
                // stay visible in every baseline view.
                Assert.True(string.IsNullOrEmpty(songChart.PreviewImage));

                var parsedChart = await DTXChartParser.ParseAsync(chartPath);
                Assert.Equal(6, parsedChart.TotalNotes);
            }

            // The typography title must decode to every required codepoint:
            // real U+00A0 separators, U+00B7, literal '*', supported Latin-1
            // and the punctuation block the CX Neon faces must cover.
            var (typographySong, _) = await DTXChartParser.ParseSongEntitiesAsync(fixture.ChartPath);
            var typographyTitle = typographySong.Title ?? string.Empty;
            foreach (var requiredCodepoint in new[]
            {
                '\u00A0', '\u00B7', '*', '\u00E9', '\u00FC', '\u00DF', '\u2014', '\u2019', '\u201C', '\u201D', '\u2022', '\u2026',
            })
            {
                Assert.True(
                    typographyTitle.Contains(requiredCodepoint),
                    $"Decoded title is missing U+{(int)requiredCodepoint:X4}: {typographyTitle}");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildTypographyFixture_WithSandboxSkin_ShouldSeedSkinPathAndHitEffect()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            var fixture = E2EFixtureBuilder.BuildTypographyFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                useBundledDefaultSkin: false);

            Assert.True(Directory.Exists(fixture.SkinRoot));
            Assert.True(File.Exists(
                Path.Combine(fixture.SkinRoot, "Graphics", "hit_fx.png")));

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal(fixture.SkinRoot, seededRows["SkinPath"]);
            Assert.Equal(fixture.SkinRoot, seededRows["SystemSkinRoot"]);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildTypographyFixture_WithPlaybackProfile_ShouldSeedCanonicalSpeedPitchRows()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // HPA-736 Task 5: a non-default pitch keeps the playback caption
            // ("PLAY 1.00x · PITCH +2 st") visible for visual recapture while
            // speed stays at the default.
            var fixture = E2EFixtureBuilder.BuildTypographyFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080,
                pitchSemitones: 2);

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal("100", seededRows["PlaySpeedPercent"]);
            Assert.Equal("2", seededRows["PitchSemitones"]);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildTypographyFixture_WithExistingSongsDatabase_ShouldThrowWithoutDeleting()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // Fresh root materializes fine; a stray songs.db (e.g. a prior game
            // run with plays/bookmarks) must be rejected, never deleted.
            var fixture = E2EFixtureBuilder.BuildTypographyFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);
            var songsDbPath = Path.Combine(fixture.AppDataRoot, "songs.db");
            File.WriteAllText(songsDbPath, "pre-existing game data");

            var exception = Assert.Throws<InvalidOperationException>(() =>
                E2EFixtureBuilder.BuildTypographyFixture(
                    root,
                    Directory.GetCurrentDirectory(),
                    apiPort: 18080));
            Assert.Contains("fresh run root", exception.Message);
            Assert.Equal("pre-existing game data", File.ReadAllText(songsDbPath));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildTypographyFixture_WithOnlySongsDatabase_ShouldThrowWithoutDeleting()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // A root holding ONLY songs.db (no config.db) isolates the songs.db
            // guard: with config.db absent the throw can only come from songs.db,
            // so the test fails if that specific check is ever removed.
            var appDataRoot = Path.Combine(root, "appdata");
            Directory.CreateDirectory(appDataRoot);
            var songsDbPath = Path.Combine(appDataRoot, "songs.db");
            File.WriteAllText(songsDbPath, "pre-existing game data");

            var exception = Assert.Throws<InvalidOperationException>(() =>
                E2EFixtureBuilder.BuildTypographyFixture(
                    root,
                    Directory.GetCurrentDirectory(),
                    apiPort: 18080));
            // The guard must name the rejected songs.db by its full path, not
            // just the basename - and must not be satisfiable by config.db.
            Assert.Contains(songsDbPath, exception.Message);
            Assert.Equal("pre-existing game data", File.ReadAllText(songsDbPath));
            Assert.False(File.Exists(Path.Combine(appDataRoot, "config.db")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildTypographyFixture_WithReusedRunRoot_ShouldThrow()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // The first build seeds config.db, so a second build on the same
            // root must refuse even without a songs.db present.
            E2EFixtureBuilder.BuildTypographyFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);

            Assert.Throws<InvalidOperationException>(() =>
                E2EFixtureBuilder.BuildTypographyFixture(
                    root,
                    Directory.GetCurrentDirectory(),
                    apiPort: 18080));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task BuildRankFixture_ShouldSeedBdOnlyAutoPlayBundledSkinAndRankChart()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // HPA-1121 rank smoke: the bundled CX Neon skin (the rank art must
            // be the real 8_rank*.png sprites), AutoPlay on the BD lane only,
            // and a fresh app-data root.
            var fixture = E2EFixtureBuilder.BuildRankFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);

            Assert.Equal(
                Path.Combine(fixture.DtxRoot, E2EFixtureBuilder.RankSongDirectoryName),
                fixture.SongDirectory);
            Assert.Equal(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.RankChartFileName),
                fixture.ChartPath);
            Assert.Equal(
                Path.Combine(fixture.SongDirectory, E2EFixtureBuilder.AudioFileName),
                fixture.AudioPath);
            Assert.False(Directory.Exists(fixture.SkinRoot));
            Assert.False(File.Exists(Path.Combine(fixture.AppDataRoot, "songs.db")));

            var seededRows = new SqliteConfigStore(fixture.ConfigDatabasePath).Load();
            Assert.Equal(ConfigManager.DefaultSkinPathToken, seededRows["SkinPath"]);
            Assert.Equal(
                Path.Combine(fixture.AppDataRoot, "System"),
                seededRows["SystemSkinRoot"]);
            Assert.Equal("True", seededRows["NoFail"]);
            Assert.Equal("true", seededRows["AutoPlay.5"]);
            Assert.False(seededRows.ContainsKey("AutoPlay"));
            Assert.DoesNotContain(
                seededRows.Keys,
                key => key.StartsWith("AutoPlay.", StringComparison.Ordinal)
                    && !string.Equals(key, "AutoPlay.5", StringComparison.Ordinal));

            var configManager = new ConfigManager(fixture.ConfigDatabasePath);
            configManager.LoadConfig();
            Assert.True(configManager.Config.AutoPlayLanes.SetEquals(new[] { 5 }));
            Assert.True(configManager.Config.NoFail);

            var (song, _) = await DTXChartParser.ParseSongEntitiesAsync(fixture.ChartPath);
            Assert.Equal(E2EFixtureBuilder.RankSongTitle, song.Title);

            var parsedChart = await DTXChartParser.ParseAsync(fixture.ChartPath);
            var bdNotes = parsedChart.Notes.Where(note => note.Channel == 0x13).ToList();
            var snNotes = parsedChart.Notes.Where(note => note.Channel == 0x12).ToList();
            Assert.Equal(77, bdNotes.Count);
            Assert.Equal(23, snNotes.Count);
            Assert.Equal(100, parsedChart.TotalNotes);
            // Channel 0x13 maps to lane 5 (the seeded AutoPlay lane) and 0x12 to
            // lane 3: the assisted run's Perfect/Miss split depends on it.
            Assert.All(bdNotes, note => Assert.Equal(5, note.LaneIndex));
            Assert.All(snNotes, note => Assert.Equal(3, note.LaneIndex));
            // Every SN chip lands after the last BD chip so the max combo is
            // exactly the 77-chip BD streak (77*0.85 + 77*0.15 = 77.00 skill).
            Assert.True(
                snNotes.Min(note => note.TimeMs) > bdNotes.Max(note => note.TimeMs),
                "Every SN chip must land after the last BD chip.");
            // ~12.9 s at 120 BPM: last chip at 12.375 s plus the parser's
            // 500 ms end buffer.
            Assert.InRange(parsedChart.DurationMs, 12_000, 14_000);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildRankFixture_WithReusedRunRoot_ShouldThrow()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-e2e-fixture-" + Guid.NewGuid().ToString("N"));

        try
        {
            // Same fresh-root contract as the typography fixture: the first
            // build seeds config.db, so a second build on the same root must
            // refuse rather than delete existing data.
            E2EFixtureBuilder.BuildRankFixture(
                root,
                Directory.GetCurrentDirectory(),
                apiPort: 18080);

            Assert.Throws<InvalidOperationException>(() =>
                E2EFixtureBuilder.BuildRankFixture(
                    root,
                    Directory.GetCurrentDirectory(),
                    apiPort: 18080));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
