using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.UI;

[Trait("Category", "UI")]
public class SongStatusPanelLogicTests
{
    [Fact]
    public void PropertyAccessors_ShouldRoundTripValues()
    {
        var panel = new SongStatusPanel();

        panel.UseStandaloneBPMBackground = true;
        Assert.True(panel.UseStandaloneBPMBackground);

        panel.Font = null;
        Assert.Null(panel.Font);

        panel.SmallFont = null;
        Assert.Null(panel.SmallFont);

        panel.WhitePixel = null;
        Assert.Null(panel.WhitePixel);

        var managedFont = new Mock<IFont>();
        managedFont.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);
        panel.ManagedFont = managedFont.Object;
        Assert.Same(managedFont.Object, panel.ManagedFont);
        Assert.Null(panel.Font);

        var managedSmallFont = new Mock<IFont>();
        managedSmallFont.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);
        panel.ManagedSmallFont = managedSmallFont.Object;
        Assert.Same(managedSmallFont.Object, panel.ManagedSmallFont);
        Assert.Null(panel.SmallFont);

        panel.ManagedFont = null;
        panel.ManagedSmallFont = null;
        Assert.Null(panel.ManagedFont);
        Assert.Null(panel.ManagedSmallFont);
        Assert.Null(panel.Font);
        Assert.Null(panel.SmallFont);
    }

    [Fact]
    public void LayoutPropertyGetters_ShouldReturnPositiveValues()
    {
        var panel = new SongStatusPanel();

        var lineHeight = InvokePrivate<float>(panel, "get_LINE_HEIGHT");
        var sectionSpacing = InvokePrivate<float>(panel, "get_SECTION_SPACING");
        var indent = InvokePrivate<float>(panel, "get_INDENT");

        Assert.True(lineHeight > 0f);
        Assert.True(sectionSpacing >= 0f);
        Assert.True(indent >= 0f);
    }

    [Fact]
    public void InitializeGraphicsGenerator_WithNullRenderTarget_ShouldDisableGenerator()
    {
        var panel = new SongStatusPanel();

        var ex = Record.Exception(() => panel.InitializeGraphicsGenerator(null, null));

        Assert.Null(ex);
        Assert.Null(GetField<object?>(panel, "_graphicsGenerator"));
    }

    [Fact]
    public void InitializeGraphicsGenerator_WhenResourceManagerAlreadyAvailable_ShouldNotThrowAndLeaveGeneratorDisabled()
    {
        var panel = new SongStatusPanel();
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        var resourceManager = new Mock<IResourceManager>();
        SetField(panel, "_resourceManager", resourceManager.Object);

        var ex = Record.Exception(() => panel.InitializeGraphicsGenerator(graphicsDevice, null!));

        Assert.Null(ex);
        Assert.Same(graphicsDevice, GetField<GraphicsDevice>(panel, "_cachedGraphicsDevice"));
        Assert.Null(GetField<object?>(panel, "_graphicsGenerator"));
    }

    [Fact]
    public void InitializeGraphicsGenerator_WhenReinitThrowsOnNullWhitePixel_ShouldClearDisposedGenerator()
    {
        var panel = new SongStatusPanel();
        var previousGenerator = (DefaultGraphicsGenerator)RuntimeHelpers.GetUninitializedObject(typeof(DefaultGraphicsGenerator));
        SetField(previousGenerator, "_generatedTextures", new Dictionary<string, ITexture>());
        SetField(panel, "_graphicsGenerator", previousGenerator);
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        GC.SuppressFinalize(graphicsDevice);
        var renderTarget = (RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D));
        GC.SuppressFinalize(renderTarget);

        Assert.Throws<ArgumentNullException>(() => panel.InitializeGraphicsGenerator(graphicsDevice, renderTarget));

        Assert.True(GetField<bool>(previousGenerator, "_disposed"));
        Assert.Null(GetField<object?>(panel, "_graphicsGenerator"));
    }

    [Fact]
    public void InitializeAuthenticGraphics_WithThrowingResourceManager_ShouldNotThrow()
    {
        var panel = new SongStatusPanel();
        var rm = new Mock<IResourceManager>();

        rm.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny)).Throws(new Exception("load-failed"));

        var ex = Record.Exception(() => panel.InitializeAuthenticGraphics(rm.Object));

        Assert.Null(ex);
        Assert.Same(rm.Object, GetField<IResourceManager>(panel, "_resourceManager"));
        rm.Verify(x => x.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny), Times.AtLeastOnce);
    }

    [Fact]
    public void TryLoadNumberFont_WhenProbeFails_ShouldDisposeFallbackAndReturnNull()
    {
        var panel = new SongStatusPanel();
        var fallback = new Mock<ITexture>();
        var fallbackResult = fallback.Object;
        var rm = new Mock<IResourceManager>();
        rm.Setup(x => x.TryLoadTexture(TexturePath.SongSelectDifficultyNumber, out fallbackResult)).Returns(false);
        SetField(panel, "_resourceManager", rm.Object);

        var result = InvokePrivate<ITexture?>(
            panel,
            "TryLoadNumberFont",
            TexturePath.SongSelectDifficultyNumber,
            "difficulty number font");

        Assert.Null(result);
        fallback.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public void InitializeAuthenticGraphics_WithValidTextures_ShouldAssignLoadedTextures()
    {
        var panel = new SongStatusPanel();
        var rm = new Mock<IResourceManager>();

        var status = new Mock<ITexture>().Object;
        var bpm = new Mock<ITexture>().Object;
        var difficultyPanel = new Mock<ITexture>().Object;
        var difficultyFrame = new Mock<ITexture>().Object;
        var graphDrums = new Mock<ITexture>().Object;
        var graphGb = new Mock<ITexture>().Object;
        var skillPointPanel = new Mock<ITexture>().Object;
        var skillIcon = new Mock<ITexture>().Object;

        rm.Setup(x => x.LoadTexture(TexturePath.SongStatusPanel)).Returns(status);
        rm.Setup(x => x.LoadTexture(TexturePath.BpmBackground)).Returns(bpm);
        rm.Setup(x => x.LoadTexture(TexturePath.DifficultyPanel)).Returns(difficultyPanel);
        rm.Setup(x => x.LoadTexture(TexturePath.DifficultyFrame)).Returns(difficultyFrame);
        rm.Setup(x => x.LoadTexture(TexturePath.GraphPanelDrums)).Returns(graphDrums);
        rm.Setup(x => x.LoadTexture(TexturePath.GraphPanelGuitarBass)).Returns(graphGb);
        rm.Setup(x => x.LoadTexture(TexturePath.SkillPointPanel)).Returns(skillPointPanel);
        rm.Setup(x => x.LoadTexture(TexturePath.SkillIcon)).Returns(skillIcon);

        panel.InitializeAuthenticGraphics(rm.Object);

        Assert.Same(status, GetField<ITexture>(panel, "_statusPanelTexture"));
        Assert.Same(bpm, GetField<ITexture>(panel, "_bpmBackgroundTexture"));
        Assert.Same(difficultyPanel, GetField<ITexture>(panel, "_difficultyPanelTexture"));
        Assert.Same(difficultyFrame, GetField<ITexture>(panel, "_difficultyFrameTexture"));
        Assert.Same(graphDrums, GetField<ITexture>(panel, "_graphPanelDrumsTexture"));
        Assert.Same(graphGb, GetField<ITexture>(panel, "_graphPanelGuitarBassTexture"));
        Assert.Same(skillPointPanel, GetField<ITexture>(panel, "_skillPointPanelTexture"));
        Assert.Same(skillIcon, GetField<ITexture>(panel, "_skillIconTexture"));
    }

    [Fact]
    public void InitializeAuthenticGraphics_WhenCachedGraphicsDeviceIsPresent_ShouldAssignLoadedTextures()
    {
        var panel = new SongStatusPanel();
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        var rm = new Mock<IResourceManager>();

        var status = new Mock<ITexture>().Object;
        var bpm = new Mock<ITexture>().Object;
        var difficultyPanel = new Mock<ITexture>().Object;
        var difficultyFrame = new Mock<ITexture>().Object;
        var graphDrums = new Mock<ITexture>().Object;
        var graphGb = new Mock<ITexture>().Object;
        var skillPointPanel = new Mock<ITexture>().Object;
        var skillIcon = new Mock<ITexture>().Object;

        rm.Setup(x => x.LoadTexture(TexturePath.SongStatusPanel)).Returns(status);
        rm.Setup(x => x.LoadTexture(TexturePath.BpmBackground)).Returns(bpm);
        rm.Setup(x => x.LoadTexture(TexturePath.DifficultyPanel)).Returns(difficultyPanel);
        rm.Setup(x => x.LoadTexture(TexturePath.DifficultyFrame)).Returns(difficultyFrame);
        rm.Setup(x => x.LoadTexture(TexturePath.GraphPanelDrums)).Returns(graphDrums);
        rm.Setup(x => x.LoadTexture(TexturePath.GraphPanelGuitarBass)).Returns(graphGb);
        rm.Setup(x => x.LoadTexture(TexturePath.SkillPointPanel)).Returns(skillPointPanel);
        rm.Setup(x => x.LoadTexture(TexturePath.SkillIcon)).Returns(skillIcon);
        SetField(panel, "_cachedGraphicsDevice", graphicsDevice);

        var ex = Record.Exception(() => panel.InitializeAuthenticGraphics(rm.Object));

        Assert.Null(ex);
        Assert.Same(status, GetField<ITexture>(panel, "_statusPanelTexture"));
        Assert.Same(skillIcon, GetField<ITexture>(panel, "_skillIconTexture"));
    }

    [Fact]
    public void Dispose_ShouldReleaseManagedTexturesWithRemoveReference()
    {
        var panel = new SongStatusPanel();

        var status = new Mock<ITexture>();
        var bpm = new Mock<ITexture>();
        var difficultyPanel = new Mock<ITexture>();
        var difficultyFrame = new Mock<ITexture>();
        var graphDrums = new Mock<ITexture>();
        var graphGb = new Mock<ITexture>();
        var skillPointPanel = new Mock<ITexture>();
        var skillIcon = new Mock<ITexture>();

        SetField(panel, "_statusPanelTexture", status.Object);
        SetField(panel, "_bpmBackgroundTexture", bpm.Object);
        SetField(panel, "_difficultyPanelTexture", difficultyPanel.Object);
        SetField(panel, "_difficultyFrameTexture", difficultyFrame.Object);
        SetField(panel, "_graphPanelDrumsTexture", graphDrums.Object);
        SetField(panel, "_graphPanelGuitarBassTexture", graphGb.Object);
        SetField(panel, "_skillPointPanelTexture", skillPointPanel.Object);
        SetField(panel, "_skillIconTexture", skillIcon.Object);

        panel.Dispose();

        status.Verify(x => x.RemoveReference(), Times.Once);
        bpm.Verify(x => x.RemoveReference(), Times.Once);
        difficultyPanel.Verify(x => x.RemoveReference(), Times.Once);
        difficultyFrame.Verify(x => x.RemoveReference(), Times.Once);
        graphDrums.Verify(x => x.RemoveReference(), Times.Once);
        graphGb.Verify(x => x.RemoveReference(), Times.Once);
        skillPointPanel.Verify(x => x.RemoveReference(), Times.Once);
        skillIcon.Verify(x => x.RemoveReference(), Times.Once);
    }

    [Fact]
    public void FormatDuration_ShouldFormatShortAndLongDurations()
    {
        Assert.Equal("2:05", SongStatusPanel.FormatDuration(125.0));
        Assert.Equal("1:02:05", SongStatusPanel.FormatDuration(3725.0));
    }

    [Fact]
    public void GetCurrentScore_ShouldReturnNullForInvalidDifficulty()
    {
        var panel = new SongStatusPanel();
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Scores = [new SongScore { PlayCount = 2 }, null, null, null, null]
        };

        var inRange = InvokePrivate<SongScore?>(panel, "GetCurrentScore", node, 0);
        var negative = InvokePrivate<SongScore?>(panel, "GetCurrentScore", node, -1);
        var outOfRange = InvokePrivate<SongScore?>(panel, "GetCurrentScore", node, 8);

        Assert.NotNull(inRange);
        Assert.Null(negative);
        Assert.Null(outOfRange);
    }

    [Fact]
    public void GetCurrentScore_ShouldReturnNullWhenSongOrScoresAreMissing()
    {
        var panel = new SongStatusPanel();
        var nodeWithoutScores = new SongListNode { Type = NodeType.Score, Scores = null };

        Assert.Null(InvokePrivate<SongScore?>(panel, "GetCurrentScore", null!, 0));
        Assert.Null(InvokePrivate<SongScore?>(panel, "GetCurrentScore", nodeWithoutScores, 0));
    }

    // Chart resolution now lives in SongChartHelper.GetCurrentDifficultyChart
    // (covered by SongChartHelperTests); the panel has no private resolver.

    [Fact]
    public void GetAvailableChartsWithLevels_ShouldProduceInstrumentColumnsAndDeduplicate()
    {
        var panel = new SongStatusPanel();

        var chartA = new SongChart
        {
            FilePath = "a.dtx",
            DifficultyLevel = 2,
            HasDrumChart = true,
            DrumLevel = 35,
            HasBassChart = true,
            BassLevel = 20,
            HasGuitarChart = true,
            GuitarLevel = 25
        };

        var chartB = new SongChart
        {
            FilePath = "b.dtx",
            DifficultyLevel = 2,
            HasDrumChart = true,
            DrumLevel = 50
        };

        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chartA, chartB } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chartA };
        panel.UpdateSongInfo(node, 0);

        var levels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");

        Assert.Contains(levels, x => x.InstrumentColumn == 0 && x.InstrumentName == "DRUMS");
        Assert.Contains(levels, x => x.InstrumentColumn == 1 && x.InstrumentName == "GUITAR");
        Assert.Contains(levels, x => x.InstrumentColumn == 2 && x.InstrumentName == "BASS");

        var duplicateKeyCount = levels.GroupBy(x => new { x.Chart.DifficultyLevel, x.InstrumentColumn }).Max(g => g.Count());
        Assert.Equal(1, duplicateKeyCount);
    }

    [Fact]
    public void GetAvailableChartsWithLevels_WhenResolvedChartCollides_ShouldKeepResolvedChart()
    {
        // HPA-732: two charts sharing a SET.def level and instrument collide in
        // one dedupe group; the cell must keep the chart GetCurrentDifficultyChart
        // resolves (here the easier chartB at cursor 0), not the first in list
        // order (chartA).
        var panel = new SongStatusPanel();

        var chartA = new SongChart
        {
            FilePath = "a.dtx",
            DifficultyLevel = 2,
            HasDrumChart = true,
            DrumLevel = 90
        };
        var chartB = new SongChart
        {
            FilePath = "b.dtx",
            DifficultyLevel = 2,
            HasDrumChart = true,
            DrumLevel = 30
        };

        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chartA, chartB } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chartA };
        panel.UpdateSongInfo(node, 0);

        var levels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");

        var drumEntries = levels.Where(x => x.InstrumentColumn == 0).ToList();
        Assert.Single(drumEntries);
        Assert.Same(chartB, drumEntries[0].Chart);
        Assert.Equal(30, drumEntries[0].Level);
    }

    [Fact]
    public void GetAvailableChartsWithLevels_DrumNotesWithoutDrumLevel_ShouldUseDrumsColumnWithLevelFallback()
    {
        var panel = new SongStatusPanel();
        var chart = new SongChart
        {
            FilePath = "drum-no-dlevel.dtx",
            DifficultyLevel = 1,
            DrumNoteCount = 25,
            HasDrumChart = false,
            DrumLevel = 0,
            HasGuitarChart = true,
            GuitarLevel = 70,
            GuitarLevelDec = 33
        };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chart } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chart };
        panel.UpdateSongInfo(node, 0);

        var levels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");

        var drumEntry = Assert.Single(levels, x => x.Chart == chart && x.InstrumentColumn == 0);
        Assert.Equal("DRUMS", drumEntry.InstrumentName);
        Assert.Equal(70, drumEntry.Level);
        Assert.Equal(33, drumEntry.LevelDec);
        Assert.True(InvokePrivate<bool>(panel, "IsChartSelected", drumEntry));
    }

    [Fact]
    public void GetAvailableChartsWithLevels_StringOnlyFallbackChart_ShouldUseDrumsColumnWithLevelFallback()
    {
        // A string-only chart in a song without positive-DLEVEL drum charts is
        // the drum-played fallback and its score slot is DRUMS. The grid needs
        // a DRUMS cell or that saved rank/FC/achievement can never be read back.
        var panel = new SongStatusPanel();
        var chart = new SongChart
        {
            FilePath = "string-only.dtx",
            DifficultyLevel = 1,
            DrumNoteCount = 0,
            HasDrumChart = false,
            DrumLevel = 0,
            HasGuitarChart = true,
            GuitarLevel = 70,
            GuitarLevelDec = 33
        };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chart } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chart };
        panel.UpdateSongInfo(node, 0);

        var levels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");

        var drumEntry = Assert.Single(levels, x => x.Chart == chart && x.InstrumentColumn == 0);
        Assert.Equal("DRUMS", drumEntry.InstrumentName);
        Assert.Equal(70, drumEntry.Level);
        Assert.Equal(33, drumEntry.LevelDec);
        Assert.True(InvokePrivate<bool>(panel, "IsChartSelected", drumEntry));
    }

    [Fact]
    public void DrawDifficultyFrame_WhenResolvedChartWinsEarlierNonDrumGroup_ShouldDrawOnDrumsColumn()
    {
        // Regression: chart1 (guitar-only) creates the GUITAR dedupe group before
        // chart2 (drums+guitar) creates the DRUMS group at the same DifficultyLevel.
        // Because chart2 is the resolved chart, it wins both groups and appears
        // under GUITAR first in GetAvailableChartsWithLevels(). DrawDifficultyFrame
        // must still highlight the DRUMS column (matching IsChartSelected).
        var panel = new SongStatusPanel();
        var frameTexture = new Mock<ITexture>();
        SetField(panel, "_difficultyFrameTexture", frameTexture.Object);

        var guitarOnlyChart = new SongChart
        {
            FilePath = "guitar-only.dtx",
            DifficultyLevel = 1,
            HasDrumChart = false,
            DrumNoteCount = 0,
            HasGuitarChart = true,
            GuitarLevel = 50
        };
        var drumsAndGuitarChart = new SongChart
        {
            FilePath = "drums-and-guitar.dtx",
            DifficultyLevel = 1,
            HasDrumChart = true,
            DrumLevel = 50,
            HasGuitarChart = true,
            GuitarLevel = 80
        };

        var song = new SongEntity
        {
            Title = "Song",
            Charts = new List<SongChart> { guitarOnlyChart, drumsAndGuitarChart }
        };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = drumsAndGuitarChart };
        panel.UpdateSongInfo(node, 0);

        var method = typeof(SongStatusPanel).GetMethod("DrawDifficultyFrame", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(panel, new object?[] { null });

        var expectedDrumsCell = SongSelectionUILayout.DifficultyGrid.GetCellPosition(0, 0);
        frameTexture.Verify(t => t.Draw(null!, expectedDrumsCell), Times.Once);
    }

    [Fact]
    public void GetAvailableChartsWithLevels_WhenCurrentSongMissingCharts_ShouldReturnEmptyList()
    {
        var panel = new SongStatusPanel();

        panel.UpdateSongInfo(null, 0);
        var levelsWithNullSong = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");
        Assert.Empty(levelsWithNullSong);

        var nodeWithoutCharts = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = new SongEntity { Title = "NoCharts", Charts = null }
        };
        panel.UpdateSongInfo(nodeWithoutCharts, 0);

        var levelsWithNullCharts = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");
        Assert.Empty(levelsWithNullCharts);
    }

    [Fact]
    public void IsChartSelected_ShouldMatchCurrentInstrumentAndChart()
    {
        var panel = new SongStatusPanel();

        var chart = new SongChart
        {
            FilePath = "drum.dtx",
            DifficultyLevel = 1,
            HasDrumChart = true,
            DrumLevel = 30
        };

        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chart } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chart };
        panel.UpdateSongInfo(node, 0);

        var selectedInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = chart
        };
        var nonSelectedInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "GUITAR",
            InstrumentColumn = 2,
            Chart = chart
        };

        Assert.True(InvokePrivate<bool>(panel, "IsChartSelected", selectedInfo));
        Assert.False(InvokePrivate<bool>(panel, "IsChartSelected", nonSelectedInfo));
    }

    [Fact]
    public void IsChartSelected_WhenInfoIsNullOrChartDiffers_ShouldReturnFalse()
    {
        var panel = new SongStatusPanel();
        var chartA = new SongChart { FilePath = "a.dtx", HasDrumChart = true, DrumLevel = 30 };
        var chartB = new SongChart { FilePath = "b.dtx", HasDrumChart = true, DrumLevel = 50 };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chartA, chartB } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = chartA };
        panel.UpdateSongInfo(node, 0);

        var method = typeof(SongStatusPanel).GetMethod("IsChartSelected", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var nullInfoResult = (bool)method!.Invoke(panel, new object?[] { null })!;
        Assert.False(nullInfoResult);

        var mismatchInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = chartB
        };
        Assert.False(InvokePrivate<bool>(panel, "IsChartSelected", mismatchInfo));

        panel.UpdateSongInfo(null, 0);
        var noSongInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = chartA
        };
        Assert.False(InvokePrivate<bool>(panel, "IsChartSelected", noSongInfo));
    }

    [Fact]
    public void LoadGraphPanelTextures_WhenResourceManagerIsNull_ShouldKeepGraphTexturesNull()
    {
        var panel = new SongStatusPanel();

        SetField(panel, "_resourceManager", null);
        InvokePrivate<object?>(panel, "LoadGraphPanelTextures");

        Assert.Null(GetField<ITexture?>(panel, "_graphPanelDrumsTexture"));
        Assert.Null(GetField<ITexture?>(panel, "_graphPanelGuitarBassTexture"));
    }

    [Fact]
    public void LoadStatusPanelGraphics_WhenResourceManagerIsNull_ShouldLeaveStatusTextureNull()
    {
        var panel = new SongStatusPanel();

        SetField(panel, "_resourceManager", null);
        InvokePrivate<object?>(panel, "LoadStatusPanelGraphics");

        Assert.Null(GetField<ITexture?>(panel, "_statusPanelTexture"));
    }

    [Fact]
    public void PrivateTextureLoaders_WhenResourceManagerIsNull_ShouldReturnWithoutAssigning()
    {
        var panel = new SongStatusPanel();

        SetField(panel, "_resourceManager", null);
        InvokePrivate<object?>(panel, "LoadBPMBackgroundTexture");
        InvokePrivate<object?>(panel, "LoadDifficultyPanelTexture");
        InvokePrivate<object?>(panel, "LoadDifficultyFrameTexture");

        Assert.Null(GetField<ITexture?>(panel, "_bpmBackgroundTexture"));
        Assert.Null(GetField<ITexture?>(panel, "_difficultyPanelTexture"));
        Assert.Null(GetField<ITexture?>(panel, "_difficultyFrameTexture"));
    }

    [Fact]
    public void SkillTextureLoaders_WhenResourceManagerIsNull_ShouldKeepSkillTexturesNull()
    {
        var panel = new SongStatusPanel();

        SetField(panel, "_resourceManager", null);
        InvokePrivate<object?>(panel, "LoadSkillPointPanelTexture");
        InvokePrivate<object?>(panel, "LoadSkillIconTexture");

        Assert.Null(GetField<ITexture?>(panel, "_skillPointPanelTexture"));
        Assert.Null(GetField<ITexture?>(panel, "_skillIconTexture"));
    }

    [Fact]
    public void LaneColorHelpers_ShouldReturnExpectedFallbackForUnknownLane()
    {
        var panel = new SongStatusPanel();

        var drumKnown = InvokePrivate<Color>(panel, "GetDrumLaneColor", 5);
        var drumUnknown = InvokePrivate<Color>(panel, "GetDrumLaneColor", 999);

        // Drum bars reuse the authentic gameplay lane palette (PerformanceUILayout.LaneColors),
        // so lane 5 (LP/Bass) is the gameplay orange (255,128,0) rather than XNA's Color.Orange.
        Assert.Equal(new Color(255, 128, 0), drumKnown);
        Assert.Equal(Color.White, drumUnknown);
    }

    [Theory]
    [InlineData(0, 160, 64, 255)]   // LC - Purple
    [InlineData(1, 255, 200, 0)]    // HH - Yellow
    [InlineData(2, 255, 96, 255)]   // LP(missing) - Magenta
    [InlineData(3, 255, 64, 64)]    // SD - Red
    [InlineData(4, 0, 200, 255)]    // HT - Light Blue
    [InlineData(5, 255, 128, 0)]    // LP (Bass) - Orange
    [InlineData(6, 0, 128, 255)]    // LT - Blue
    [InlineData(7, 0, 255, 128)]    // FT - Green
    [InlineData(8, 255, 100, 200)]  // RC - Pink
    [InlineData(9, 255, 100, 200)]  // RD - Pink (was White before reusing gameplay palette)
    public void GetDrumLaneColor_MapsCommonNamedLanes(int lane, byte r, byte g, byte b)
    {
        var panel = new SongStatusPanel();

        var color = InvokePrivate<Color>(panel, "GetDrumLaneColor", lane);

        Assert.Equal(new Color(r, g, b), color);
    }

    [Theory]
    [InlineData(0, 219, 112, 147)]  // LC
    [InlineData(1, 0, 191, 255)]    // HH
    [InlineData(2, 255, 105, 180)]  // LP
    [InlineData(3, 255, 255, 0)]    // SN
    [InlineData(4, 0, 128, 0)]      // HT
    [InlineData(5, 147, 112, 219)]  // BD
    [InlineData(6, 255, 0, 0)]      // LT
    [InlineData(7, 255, 165, 0)]    // FT
    [InlineData(8, 0, 191, 255)]    // CY
    [InlineData(9, 53, 245, 180)]   // RD
    public void GetDrumLaneColor_ArcadeSkinUsesItsOwnPalette(int lane, byte r, byte g, byte b)
    {
        var panel = new SongStatusPanel();
        var resources = new Mock<IResourceManager>();
        resources.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "Arcade.Artwork=true" }));
        SetField(panel, "_resourceManager", resources.Object);
        Assert.Equal(new Color(r, g, b), InvokePrivate<Color>(panel, "GetDrumLaneColor", lane));
    }

    [Fact]
    public void GetInstrumentFromDifficulty_ShouldAlwaysReturnDrums()
    {
        var panel = new SongStatusPanel();

        Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 0));
        Assert.Equal("DRUMS", InvokePrivate<string>(panel, "GetInstrumentFromDifficulty", 4));
    }

    [Fact]
    public void Draw_WhenPanelIsInvisible_ShouldReturnWithoutRendering()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object,
            Visible = false
        };

        var ex = Record.Exception(() => panel.Draw(null!, 0));

        Assert.Null(ex);
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void Draw_WhenScoreSongUsesManagedFontAndTextures_ShouldRenderAuthenticSections()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            Size = new Vector2(640, 480),
            ManagedFont = font.Object,
            ManagedSmallFont = font.Object,
            WhitePixel = null
        };
        var bpmTexture = CreateTexture(width: 187, height: 67);
        var difficultyPanelTexture = CreateTexture(width: 240, height: 321);
        var difficultyFrameTexture = CreateTexture(width: 80, height: 60);
        var graphTexture = CreateTexture(width: 240, height: 321);
        var skillPointTexture = CreateTexture(width: 187, height: 64);
        var skillIconTexture = CreateTexture(width: 350, height: 53);

        SetField(panel, "_bpmBackgroundTexture", bpmTexture.Object);
        SetField(panel, "_difficultyPanelTexture", difficultyPanelTexture.Object);
        SetField(panel, "_difficultyFrameTexture", difficultyFrameTexture.Object);
        SetField(panel, "_graphPanelDrumsTexture", graphTexture.Object);
        SetField(panel, "_skillPointPanelTexture", skillPointTexture.Object);
        SetField(panel, "_skillIconTexture", skillIconTexture.Object);

        panel.UpdateSongInfo(CreateScoreNodeForDraw(), 0);
        panel.Activate();

        panel.Draw(null!, 0);

        bpmTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        difficultyPanelTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        difficultyFrameTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        graphTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        skillPointTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        skillIconTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()), Times.AtLeastOnce);
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeast(8));
    }

    [Fact]
    public void Draw_WhenSelectedNodeIsNonScore_ShouldRenderSimplifiedInfo()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            Size = new Vector2(320, 240),
            ManagedFont = font.Object,
            WhitePixel = null
        };

        panel.UpdateSongInfo(new SongListNode { Type = NodeType.Box, Title = "Folder" }, 0);
        panel.Activate();

        panel.Draw(null!, 0);

        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "📁 FOLDER", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "Folder", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void Draw_WhenSongMissing_ShouldRenderNoSongMessageWithManagedFont()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            Size = new Vector2(320, 240),
            ManagedFont = font.Object,
            WhitePixel = null
        };
        panel.Activate();

        panel.Draw(null!, 0);

        font.Verify(x => x.MeasureString("No song selected"), Times.Once);
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "No song selected", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawNotesCounter_WhenChartHasNoNotes_ShouldRenderNoNotesMessage()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        var chart = new SongChart();

        InvokePrivate<object?>(panel, "DrawNotesCounter", null!, chart, new Vector2(100, 200));

        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "No notes", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawNotesCounter_WhenChartIsNull_ShouldReturnWithoutDrawing()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };

        var ex = Record.Exception(() => InvokePrivate<object?>(panel, "DrawNotesCounter", null!, null!, new Vector2(100, 200)));

        Assert.Null(ex);
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawNotesCounter_WhenDrumCountIsZero_ShouldRenderDrumTotalNotOtherInstruments()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        // HPA-732: the counter shows DrumNoteCount only — a chart carrying notes
        // on another instrument must not leak them into the drum total.
        var chart = new SongChart
        {
            GuitarNoteCount = 123,
            HasGuitarChart = true,
            GuitarLevel = 40
        };

        InvokePrivate<object?>(panel, "DrawNotesCounter", null!, chart, new Vector2(100, 200));

        font.Verify(x => x.MeasureString("0"), Times.Once);
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "0", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(NodeType.Score, "♪ SONG")]
    [InlineData(NodeType.BackBox, "⬅ BACK")]
    [InlineData((NodeType)(-1), "UNKNOWN")]
    public void DrawSongTypeInfo_ShouldRenderAdditionalTypeLabels(NodeType nodeType, string expectedLabel)
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        float x = 10f;
        float y = 20f;

        InvokePrivate<object?>(
            panel,
            "DrawSongTypeInfo",
            null!,
            x,
            y,
            300f,
            new SongListNode { Type = nodeType, Title = "Node" },
            0);

        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), expectedLabel, It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawNoSongMessage_WhenNoFontsAvailable_ShouldNotThrow()
    {
        var panel = new SongStatusPanel();

        InvokePrivate<object?>(panel, "DrawNoSongMessage", null!, new Rectangle(0, 0, 320, 240));

        Assert.Null(panel.ManagedFont);
        Assert.Null(panel.Font);
        Assert.Null(panel.SmallFont);
    }

    [Fact]
    public void DrawSongTypeInfo_WhenTitleIsLongAndNodeIsRandom_ShouldTruncateAndUseRandomLabel()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        float x = 10f;
        float y = 20f;
        var longTitle = new string('A', 35);

        InvokePrivate<object?>(
            panel,
            "DrawSongTypeInfo",
            null!,
            x,
            y,
            300f,
            new SongListNode { Type = NodeType.Random, Title = longTitle },
            0);

        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "🎲 RANDOM", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
        font.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), $"{new string('A', 27)}...", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawBPMBackground_WhenTextureDisposed_ShouldClearCachedTexture()
    {
        var panel = new SongStatusPanel();
        var bpmTexture = new Mock<ITexture>();
        bpmTexture
            .Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()))
            .Throws(new ObjectDisposedException("bpm"));
        SetField(panel, "_bpmBackgroundTexture", bpmTexture.Object);

        InvokePrivate<object?>(panel, "DrawBPMBackground", (SpriteBatch)null!);

        Assert.Null(GetField<ITexture?>(panel, "_bpmBackgroundTexture"));
    }

    [Fact]
    public void DrawGraphPanelBackground_WhenTextureDisposed_ShouldClearDrumGraphTexture()
    {
        var panel = new SongStatusPanel();
        var graphTexture = new Mock<ITexture>();
        graphTexture.SetupGet(x => x.Width).Returns(220);
        graphTexture.SetupGet(x => x.Height).Returns(180);
        graphTexture
            .Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Throws(new ObjectDisposedException("graph"));
        var guitarBassTexture = new Mock<ITexture>();
        SetField(panel, "_graphPanelDrumsTexture", graphTexture.Object);
        SetField(panel, "_graphPanelGuitarBassTexture", guitarBassTexture.Object);

        InvokePrivate<object?>(panel, "DrawGraphPanelBackground", null!, new Vector2(1, 2), new Vector2(220, 180));

        Assert.Null(GetField<ITexture?>(panel, "_graphPanelDrumsTexture"));
        Assert.Same(guitarBassTexture.Object, GetField<ITexture?>(panel, "_graphPanelGuitarBassTexture"));
    }

    [Fact]
    public void DrawBPMBackground_WhenStandaloneEnabled_ShouldDrawAtStandaloneOrigin()
    {
        var panel = new SongStatusPanel { UseStandaloneBPMBackground = true };
        var bpmTexture = new Mock<ITexture>();
        Vector2? drawnPosition = null;
        bpmTexture
            .Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()))
            .Callback<Microsoft.Xna.Framework.Graphics.SpriteBatch, Vector2>((_, position) => drawnPosition = position);
        SetField(panel, "_bpmBackgroundTexture", bpmTexture.Object);

        InvokePrivate<object?>(panel, "DrawBPMBackground", (SpriteBatch)null!);

        Assert.Equal(new Vector2(490, 385), drawnPosition);
    }

    [Fact]
    public void DrawBPMSection_WhenAuthenticTextureMissing_ShouldUseFallbackLabels()
    {
        var panel = new SongStatusPanel();
        var managedFont = CreateManagedFont();
        var song = CreateScoreNodeForDraw();

        panel.ManagedFont = managedFont.Object;
        panel.ManagedSmallFont = managedFont.Object;

        InvokePrivate<object?>(panel, "DrawBPMSection", null!, Rectangle.Empty, song, 0);

        managedFont.Verify(
            x => x.DrawString(It.IsAny<SpriteBatch>(), "Length: 2:05", It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Exactly(2));
        managedFont.Verify(
            x => x.DrawString(It.IsAny<SpriteBatch>(), "BPM: 180", It.IsAny<Vector2>(), It.IsAny<Color>()),
            Times.Exactly(2));
    }

    [Theory]
    [InlineData(0, 0.0, false)]   // failed-only: never cleared, no rate
    [InlineData(1, 0.0, true)]    // 0% clear
    [InlineData(0, 77.0, true)]   // NX-imported rate without a clear
    public void HasRankToShow_WhenDerivedFromClearCountAndRate_ShouldMatchExpected(
        int clearCount, double bestAchievementRate, bool expected)
    {
        var score = new SongScore { ClearCount = clearCount, BestAchievementRate = bestAchievementRate };

        Assert.Equal(expected, SongStatusPanel.HasRankToShow(score));
    }

    [Fact]
    public void DrawRankSymbol_WhenScoreHasRankAndFullCombo_ShouldDrawRankAndBadge()
    {
        var panel = new SongStatusPanel();
        var sourceRects = new List<Rectangle?>();
        var skillIcon = new Mock<ITexture>();
        skillIcon.SetupGet(x => x.Height).Returns(20);
        skillIcon
            .Setup(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()))
            .Callback<SpriteBatch, Vector2, Rectangle?>((_, _, sourceRect) => sourceRects.Add(sourceRect));

        SetField(panel, "_skillIconTexture", skillIcon.Object);

        var score = new SongScore
        {
            Instrument = EInstrumentPart.DRUMS,
            PlayCount = 5,
            BestRank = 95,
            BestAchievementRate = 97,
            FullCombo = true
        };
        var chartInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentColumn = 0,
            InstrumentName = "DRUMS",
            Chart = new SongChart
            {
                Scores = new List<SongScore> { score }
            }
        };

        InvokePrivate<object?>(
            panel,
            "DrawRankSymbol",
            null!,
            10,
            20,
            chartInfo,
            0,
            DTXMania.Game.Lib.Config.PlaySpeedRange.Default);

        var expectedRankIndex = (int)score.BestRankGrade;
        Assert.Equal(2, sourceRects.Count);
        Assert.Equal(new Rectangle(35 * expectedRankIndex, 0, 35, 20), sourceRects[0]);
        Assert.Equal(new Rectangle(35 * 8, 0, 35, 20), sourceRects[1]);
    }

    [Fact]
    public void DrawRankSymbol_WhenImportedFullComboWithoutRank_ShouldDrawBadgeOnly()
    {
        // HPA-734: an NX-imported FC row (PlayCount > 0, no clear, no rate) must
        // draw only the FC badge, never a rank sprite from the E placeholder grade.
        var panel = new SongStatusPanel();
        var sourceRects = new List<Rectangle?>();
        var skillIcon = new Mock<ITexture>();
        skillIcon.SetupGet(x => x.Height).Returns(20);
        skillIcon
            .Setup(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()))
            .Callback<SpriteBatch, Vector2, Rectangle?>((_, _, sourceRect) => sourceRects.Add(sourceRect));

        SetField(panel, "_skillIconTexture", skillIcon.Object);

        var score = new SongScore
        {
            Instrument = EInstrumentPart.DRUMS,
            PlayCount = 1,
            ClearCount = 0,
            BestAchievementRate = 0,
            FullCombo = true
        };
        var chartInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentColumn = 0,
            InstrumentName = "DRUMS",
            Chart = new SongChart
            {
                Scores = new List<SongScore> { score }
            }
        };

        InvokePrivate<object?>(
            panel,
            "DrawRankSymbol",
            null!,
            10,
            20,
            chartInfo,
            0,
            DTXMania.Game.Lib.Config.PlaySpeedRange.Default);

        Assert.Single(sourceRects);
        Assert.Equal(new Rectangle(35 * 8, 0, 35, 20), sourceRects[0]);
    }

    [Fact]
    public void DrawRankSymbol_WhenNeverClearedFailedOnly_ShouldDrawNothing()
    {
        // HPA-734: a chart played but never cleared and never rated hides the
        // rank icon entirely (ComputeRank(0) would otherwise draw an E sprite).
        var panel = new SongStatusPanel();
        var sourceRects = new List<Rectangle?>();
        var skillIcon = new Mock<ITexture>();
        skillIcon.SetupGet(x => x.Height).Returns(20);
        skillIcon
            .Setup(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()))
            .Callback<SpriteBatch, Vector2, Rectangle?>((_, _, sourceRect) => sourceRects.Add(sourceRect));

        SetField(panel, "_skillIconTexture", skillIcon.Object);

        var score = new SongScore
        {
            Instrument = EInstrumentPart.DRUMS,
            PlayCount = 1,
            ClearCount = 0,
            BestAchievementRate = 0,
            FullCombo = false
        };
        var chartInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentColumn = 0,
            InstrumentName = "DRUMS",
            Chart = new SongChart
            {
                Scores = new List<SongScore> { score }
            }
        };

        InvokePrivate<object?>(
            panel,
            "DrawRankSymbol",
            null!,
            10,
            20,
            chartInfo,
            0,
            DTXMania.Game.Lib.Config.PlaySpeedRange.Default);

        Assert.Empty(sourceRects);
    }

    [Fact]
    public void DrawRankSymbol_WhenRateGradeDisagreesWithBestRank_ShouldDrawRateColumn()
    {
        // HPA-1121: the icon column comes from BestAchievementRate (77.00 -> A -> column 2),
        // not the legacy BestRank bucket (70 would have been column 3).
        var panel = new SongStatusPanel();
        var sourceRects = new List<Rectangle?>();
        var skillIcon = new Mock<ITexture>();
        skillIcon.SetupGet(x => x.Height).Returns(20);
        skillIcon
            .Setup(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()))
            .Callback<SpriteBatch, Vector2, Rectangle?>((_, _, sourceRect) => sourceRects.Add(sourceRect));

        SetField(panel, "_skillIconTexture", skillIcon.Object);

        var score = new SongScore
        {
            Instrument = EInstrumentPart.DRUMS,
            PlayCount = 5,
            BestRank = 70,
            BestAchievementRate = 77.00,
            FullCombo = false
        };
        var chartInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentColumn = 0,
            InstrumentName = "DRUMS",
            Chart = new SongChart
            {
                Scores = new List<SongScore> { score }
            }
        };

        InvokePrivate<object?>(
            panel,
            "DrawRankSymbol",
            null!,
            10,
            20,
            chartInfo,
            0,
            DTXMania.Game.Lib.Config.PlaySpeedRange.Default);

        Assert.Single(sourceRects);
        Assert.Equal(new Rectangle(35 * 2, 0, 35, 20), sourceRects[0]);
    }

    [Fact]
    public void GetAvailableChartsWithLevels_ShouldExpandSupportedInstrumentsAndDeduplicateByGridSlot()
    {
        var panel = new SongStatusPanel();
        var chart1 = new SongChart { DifficultyLevel = 1, HasDrumChart = true, DrumLevel = 30, HasGuitarChart = true, GuitarLevel = 45 };
        var chart2 = new SongChart { DifficultyLevel = 1, HasDrumChart = true, DrumLevel = 60, HasBassChart = true, BassLevel = 25 };
        var chart3 = new SongChart { DifficultyLevel = 3, HasDrumChart = true, DrumLevel = 80 };
        var song = new SongEntity { Charts = new List<SongChart> { chart1, chart2, chart3 } };

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, DatabaseSong = song });

        var chartLevels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");

        Assert.Equal(4, chartLevels.Count);
        Assert.Equal(1, chartLevels.GroupBy(info => new { info.Chart.DifficultyLevel, info.InstrumentColumn }).Max(group => group.Count()));
        Assert.Contains(chartLevels, info => info.InstrumentColumn == 0 && info.Chart.DifficultyLevel == 1 && info.Level == 30);
        Assert.Contains(chartLevels, info => info.InstrumentColumn == 1 && info.Chart.DifficultyLevel == 1 && info.Level == 45);
        Assert.Contains(chartLevels, info => info.InstrumentColumn == 2 && info.Chart.DifficultyLevel == 1 && info.Level == 25);
        Assert.Contains(chartLevels, info => info.InstrumentColumn == 0 && info.Chart.DifficultyLevel == 3 && info.Level == 80);
    }

    [Fact]
    public void IsChartSelected_ShouldRequireMatchingInstrumentAndCurrentChart()
    {
        var panel = new SongStatusPanel();
        var chart1 = new SongChart { DifficultyLevel = 1, HasDrumChart = true, DrumLevel = 30, HasGuitarChart = true, GuitarLevel = 45 };
        var chart2 = new SongChart { DifficultyLevel = 2, HasDrumChart = true, DrumLevel = 60 };
        var song = new SongEntity { Charts = new List<SongChart> { chart1, chart2 } };

        SetField(panel, "_currentSong", new SongListNode { Type = NodeType.Score, DatabaseSong = song });
        SetField(panel, "_currentDifficulty", 0);

        var chartLevels = InvokePrivate<List<SongStatusPanel.ChartLevelInfo>>(panel, "GetAvailableChartsWithLevels");
        var selectedDrum = chartLevels.Single(info => info.Chart == chart1 && info.InstrumentColumn == 0);
        var guitarInfo = chartLevels.Single(info => info.Chart == chart1 && info.InstrumentColumn == 1);
        var method = typeof(SongStatusPanel).GetMethod("IsChartSelected", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        Assert.False((bool)method!.Invoke(panel, new object?[] { null })!);
        Assert.True(InvokePrivate<bool>(panel, "IsChartSelected", selectedDrum));
        Assert.False(InvokePrivate<bool>(panel, "IsChartSelected", guitarInfo));
    }

    [Fact]
    public void DrawBackground_WhenGraphicsGeneratorHasCachedTexture_ShouldReuseAndDrawGeneratedBackground()
    {
        var panel = new SongStatusPanel();
        var background = CreateTexture();
        SetField(panel, "_graphicsGenerator", CreateGraphicsGeneratorWithCachedTexture("Panel_320x240_True", background.Object));

        InvokePrivate<object?>(panel, "DrawBackground", null!, new Rectangle(10, 20, 320, 240));

        background.Verify(x => x.Draw(It.IsAny<SpriteBatch>(), new Vector2(10, 20)), Times.Once);
        Assert.Same(background.Object, GetField<ITexture?>(panel, "_cachedBackgroundTexture"));
        Assert.Equal(new Rectangle(10, 20, 320, 240), GetField<Rectangle>(panel, "_cachedBackgroundSize"));
    }

    [Fact]
    public void DrawBPMBackground_WhenGraphicsGeneratorThrows_ShouldFallbackWithoutThrowing()
    {
        var panel = new SongStatusPanel();
        SetField(panel, "_graphicsGenerator", CreateBrokenGraphicsGenerator());

        var ex = Record.Exception(() => InvokePrivate<object?>(panel, "DrawBPMBackground", (SpriteBatch)null!));

        Assert.Null(ex);
    }

    [Fact]
    public void DrawBPMBackground_WhenGraphicsGeneratorMissing_ShouldUseSimpleFallbackWithoutThrowing()
    {
        var panel = new SongStatusPanel();

        var ex = Record.Exception(() => InvokePrivate<object?>(panel, "DrawBPMBackground", (SpriteBatch)null!));

        Assert.Null(ex);
    }

    [Fact]
    public void DrawGraphPanelBackground_WhenNoTextureIsAvailable_ShouldFallbackWithoutThrowing()
    {
        var panel = new SongStatusPanel();

        var ex = Record.Exception(() => InvokePrivate<object?>(panel, "DrawGraphPanelBackground", null!, new Vector2(1, 2), new Vector2(220, 180)));

        Assert.Null(ex);
        Assert.Null(GetField<ITexture?>(panel, "_graphPanelDrumsTexture"));
        Assert.Null(GetField<ITexture?>(panel, "_graphPanelGuitarBassTexture"));
    }

    [Fact]
    public void DrawTextWithShadow_WhenTextIsEmpty_ShouldReturnWithoutDrawing()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };

        var ex = Record.Exception(() => InvokePrivate<object?>(panel, "DrawTextWithShadow", null!, null!, string.Empty, Vector2.Zero, Color.White));

        Assert.Null(ex);
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    #region Note distribution projection (HPA-732)

    [Fact]
    public void ProjectNoteDistributionBarHeights_AllZeroCounts_ReturnsAllZeroHeights()
    {
        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(new int[10], 252);

        Assert.Equal(10, heights.Length);
        Assert.All(heights, height => Assert.Equal(0, height));
    }

    [Fact]
    public void ProjectNoteDistributionBarHeights_SkewedCounts_ProjectsProportionalHeights()
    {
        // maxCount = 100, maxBarHeight = 252: 50% → 126, 25% → 63, 10% → 25.2 → 25,
        // 5% → 12.6 → 13, 1% → 2.52 → 3, zero lanes stay 0.
        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(
            new[] { 100, 50, 25, 10, 5, 1, 0, 0, 0, 0 },
            252);

        Assert.Equal(new[] { 252, 126, 63, 25, 13, 3, 0, 0, 0, 0 }, heights);
    }

    [Fact]
    public void ProjectNoteDistributionBarHeights_EqualCounts_AllReachMaxBarHeight()
    {
        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(
            new[] { 7, 7, 7, 7, 7, 7, 7, 7, 7, 7 },
            252);

        Assert.All(heights, height => Assert.Equal(252, height));
    }

    [Fact]
    public void ProjectNoteDistributionBarHeights_SingleMaxLane_ReachesMaxBarHeight()
    {
        var counts = new int[10];
        counts[4] = 500;

        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(counts, 252);

        for (var i = 0; i < heights.Length; i++)
            Assert.Equal(i == 4 ? 252 : 0, heights[i]);
    }

    [Fact]
    public void ProjectNoteDistributionBarHeights_TinyPositiveCount_ClampsToOnePixel()
    {
        var counts = new int[10];
        counts[0] = 10000;
        counts[9] = 1; // 1/10000 × 252 = 0.0252 → rounds to 0 → clamped to 1

        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(counts, 252);

        Assert.Equal(252, heights[0]);
        Assert.Equal(1, heights[9]);
        Assert.Equal(0, heights[1]);
    }

    [Theory]
    [InlineData(0)]  // LC
    [InlineData(5)]  // BD
    [InlineData(9)]  // RD
    public void ProjectNoteDistributionBarHeights_PreservesCanonicalLaneOrder(int lane)
    {
        // DrumLaneNoteCounts is indexed in canonical gameplay lane order; a
        // single nonzero count must project onto the same index.
        var counts = new int[10];
        counts[lane] = 42;

        var heights = SongStatusPanel.ProjectNoteDistributionBarHeights(counts, 252);

        for (var i = 0; i < heights.Length; i++)
            Assert.Equal(i == lane ? 252 : 0, heights[i]);
    }

    [Fact]
    public void ProjectNoteDistributionBarHeights_DoesNotMutateSourceCounts()
    {
        var counts = new[] { 100, 50, 25, 10, 5, 1, 0, 0, 0, 0 };
        var snapshot = (int[])counts.Clone();

        SongStatusPanel.ProjectNoteDistributionBarHeights(counts, 252);

        Assert.Equal(snapshot, counts);
    }

    [Fact]
    public void ProjectNoteDistributionBars_ShouldEmitCanonicalLaneRectsAndColors()
    {
        // Render-path evidence for HPA-732: the bars DrawNoteDistributionBars
        // submits are bottom-anchored 4px columns on an 8px pitch starting at
        // X=46/Y-bottom=641 (NX-authentic layout constants), emitted in
        // canonical gameplay lane order (LC,HH,LP,SN,HT,BD,LT,FT,CY,RD) and
        // colored by the gameplay lane palette.
        var chart = new SongChart
        {
            FilePath = "song.dtx",
            HasDrumChart = true,
            DrumLaneNoteCounts = new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 }
        };

        var bars = WithCxNoteGraph(new SongStatusPanel()).ProjectNoteDistributionBars(chart);

        // Heights: round(count/100 × 252) for all ten lanes.
        var expected = new (int Lane, int Height)[]
        {
            (0, 25), (1, 50), (2, 76), (3, 101), (4, 126),
            (5, 151), (6, 176), (7, 202), (8, 227), (9, 252)
        };
        Assert.Equal(expected.Length, bars.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            var (lane, height) = expected[i];
            Assert.Equal(lane, bars[i].Lane);
            Assert.Equal(
                new Rectangle(46 + lane * 8, 389 + 252 - height, 4, height),
                bars[i].Bounds);
            Assert.Equal(PerformanceUILayout.GetLaneColor(lane), bars[i].Color);
        }
    }

    [Fact]
    public void DrawGraphPanel_NoteDistribution_ShouldEmitIdenticalTenLaneBarsForPlayedAndUnplayed()
    {
        // HPA-732 fix round 2: exercise the real DrawGraphPanel path. The
        // recording sink observes exactly what DrawNoteDistributionBars
        // submits, so removing the graph draw call or gating it on score
        // state would emit zero bars and fail here. With no textures or fonts
        // configured, every other graph-panel draw stays inert.
        var chart = new SongChart
        {
            FilePath = "song.dtx",
            HasDrumChart = true,
            DrumLevel = 50,
            DrumNoteCount = 550,
            DrumLaneNoteCounts = new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 }
        };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chart } };

        var playedNode = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = song,
            Scores = [new SongScore { PlayCount = 3 }, null, null, null, null]
        };
        var unplayedNode = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = song,
            Scores = new SongScore?[5] // never played
        };

        var playedPanel = WithCxNoteGraph(new RecordingDistributionPanel());
        var unplayedPanel = WithCxNoteGraph(new RecordingDistributionPanel());
        InvokeDrawGraphPanel(playedPanel, playedNode);
        InvokeDrawGraphPanel(unplayedPanel, unplayedNode);

        // All ten canonical lanes emit a bar; played and unplayed are identical.
        Assert.Equal(10, playedPanel.Bars.Count);
        Assert.Equal(playedPanel.Bars, unplayedPanel.Bars);

        var expectedHeights = new[] { 25, 50, 76, 101, 126, 151, 176, 202, 227, 252 };
        for (var lane = 0; lane < expectedHeights.Length; lane++)
        {
            var height = expectedHeights[lane];
            Assert.Equal(lane, playedPanel.Bars[lane].Lane);
            Assert.Equal(
                new Rectangle(46 + lane * 8, 389 + 252 - height, 4, height),
                playedPanel.Bars[lane].Bounds);
            Assert.Equal(PerformanceUILayout.GetLaneColor(lane), playedPanel.Bars[lane].Color);
        }
    }

    [Fact]
    public void ProjectNoteDistributionBars_WithNxSkin_ShouldDrawNxNineBarGraph()
    {
        // NX (CActSelectStatusPanel): nine bars with fixed colours, RD folded into
        // CY, each count * 252 / 300 px capped at 252.
        var chart = new SongChart
        {
            FilePath = "song.dtx",
            HasDrumChart = true,
            DrumLaneNoteCounts = new[] { 10, 600, 30, 400, 50, 300, 70, 80, 90, 100 }
        };

        var bars = new SongStatusPanel().ProjectNoteDistributionBars(chart);

        var expectedHeights = new[] { 8, 252, 25, 252, 42, 252, 58, 67, 159 };
        Assert.Equal(9, bars.Count);
        for (var bar = 0; bar < expectedHeights.Length; bar++)
        {
            var height = expectedHeights[bar];
            Assert.Equal(new Rectangle(46 + bar * 8, 389 + 252 - height, 4, height), bars[bar].Bounds);
            Assert.Equal(SongStatusPanel.NxDrumGraphColors[bar], bars[bar].Color);
        }
        Assert.Equal(new[]
        {
            Color.PaleVioletRed, Color.DeepSkyBlue, Color.HotPink, Color.Yellow, Color.Green,
            Color.MediumPurple, Color.Red, Color.Orange, Color.DeepSkyBlue,
        }, SongStatusPanel.NxDrumGraphColors);
    }

    [Fact]
    public void UsesNxNoteGraph_ShouldDefaultToNxUnlessThemePinsCx()
    {
        Assert.True(SongStatusPanel.UsesNxNoteGraph(SkinTheme.Empty));
        Assert.False(SongStatusPanel.UsesNxNoteGraph(SkinTheme.Parse(new[] { "SongSelect.NoteGraphStyle=cx" })));
    }

    [Fact]
    public void ProjectNxProgressStrip_ShouldStackSixtyFourSectionsBottomUp()
    {
        var progress = "1" + new string('0', 61) + "23";

        var strip = SongStatusPanel.ProjectNxProgressStrip(progress);

        Assert.Equal(64, strip.Count);
        Assert.Equal(new Rectangle(33, 389 + 289, 4, 5), strip[0].Bounds);   // round(294 - 294/64) = 289
        Assert.Equal(Color.DeepSkyBlue, strip[0].Color);
        Assert.Equal(Color.Black, strip[1].Color);
        Assert.Equal(Color.Yellow, strip[62].Color);
        Assert.Equal(Color.Yellow, strip[63].Color);
        Assert.Equal(389, strip[63].Bounds.Top);
        Assert.Equal(294, strip.Sum(s => s.Bounds.Height));
    }

    [Fact]
    public void ProjectNxProgressStrip_ShouldDrawBlackForBadLengthAndNothingWhenEmpty()
    {
        Assert.Equal(new[] { (new Rectangle(33, 389, 4, 294), Color.Black) },
            SongStatusPanel.ProjectNxProgressStrip("0123"));
        Assert.Empty(SongStatusPanel.ProjectNxProgressStrip(""));
        Assert.Empty(SongStatusPanel.ProjectNxProgressStrip(null));
    }

    private static T WithCxNoteGraph<T>(T panel) where T : SongStatusPanel
    {
        var rm = new Mock<IResourceManager>();
        rm.SetupGet(r => r.CurrentTheme).Returns(SkinTheme.Parse(new[] { "SongSelect.NoteGraphStyle=cx" }));
        panel.InitializeAuthenticGraphics(rm.Object);
        return panel;
    }

    [Fact]
    public void ProjectNoteDistributionBars_AllZeroCountsOrNullChart_ShouldEmitNoBars()
    {
        // All-zero snapshot (uncatalogued/default chart) and a missing chart
        // both produce no bars — matching the previous no-draw behavior.
        var chart = new SongChart { FilePath = "song.dtx", HasDrumChart = true };
        var panel = new SongStatusPanel();

        Assert.Empty(panel.ProjectNoteDistributionBars(chart));
        Assert.Empty(panel.ProjectNoteDistributionBars(null));
    }

    #endregion

    #region Shared chart resolution consistency (HPA-732)

    [Fact]
    public void IsChartSelected_WithMultipleDrumCharts_ShouldFollowSharedResolvedChart()
    {
        var panel = new SongStatusPanel();
        var easy = new SongChart { FilePath = "easy.dtx", HasDrumChart = true, DrumLevel = 30, DifficultyLevel = 1 };
        var hard = new SongChart { FilePath = "hard.dtx", HasDrumChart = true, DrumLevel = 60, DifficultyLevel = 2 };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { easy, hard } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song };
        panel.UpdateSongInfo(node, 1);

        // The panel must highlight the same chart SongChartHelper resolves for gameplay.
        Assert.Same(hard, node.GetCurrentDifficultyChart(1));

        var resolvedInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = hard
        };
        var otherInfo = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = easy
        };

        Assert.True(InvokePrivate<bool>(panel, "IsChartSelected", resolvedInfo));
        Assert.False(InvokePrivate<bool>(panel, "IsChartSelected", otherInfo));
    }

    [Fact]
    public void DrawBPMSection_WithMultipleCharts_ShouldShowResolvedChartDurationAndBpm()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object,
            ManagedSmallFont = font.Object
        };
        var easy = new SongChart { FilePath = "easy.dtx", HasDrumChart = true, DrumLevel = 30, Duration = 125, Bpm = 180 };
        var hard = new SongChart { FilePath = "hard.dtx", HasDrumChart = true, DrumLevel = 60, Duration = 65, Bpm = 90 };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { easy, hard } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = easy };

        InvokePrivate<object?>(panel, "DrawBPMSection", null!, Rectangle.Empty, node, 1);

        // Difficulty 1 resolves to the harder chart: TIME 1:05 / BPM 90, not the primary's.
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Length: 1:05", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "BPM: 90", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawGraphPanel_WhenChartHasNoScore_ShouldRenderNotesCounter()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        var chart = new SongChart
        {
            FilePath = "song.dtx",
            Duration = 125,
            Bpm = 180,
            HasDrumChart = true,
            DrumLevel = 50,
            DrumNoteCount = 550, // sums the ten lane counts below
            DrumLaneNoteCounts = new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 }
        };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { chart } };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            DatabaseSong = song,
            DatabaseChart = chart,
            Scores = new SongScore?[5] // never played
        };

        var ex = Record.Exception(() =>
            InvokePrivate<object?>(panel, "DrawGraphPanel", null!, Rectangle.Empty, node, 0, DTXMania.Game.Lib.Config.PlaySpeedRange.Default));

        Assert.Null(ex);
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "550", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
    }

    [Fact]
    public void DrawGraphPanel_WithMultipleCharts_ShouldShowResolvedChartNoteCount()
    {
        var font = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = font.Object
        };
        var easy = new SongChart { FilePath = "easy.dtx", HasDrumChart = true, DrumLevel = 30, DrumNoteCount = 111 };
        var hard = new SongChart { FilePath = "hard.dtx", HasDrumChart = true, DrumLevel = 60, DrumNoteCount = 222 };
        var song = new SongEntity { Title = "Song", Charts = new List<SongChart> { easy, hard } };
        var node = new SongListNode { Type = NodeType.Score, DatabaseSong = song, DatabaseChart = easy };

        var ex = Record.Exception(() =>
            InvokePrivate<object?>(panel, "DrawGraphPanel", null!, Rectangle.Empty, node, 1, DTXMania.Game.Lib.Config.PlaySpeedRange.Default));

        Assert.Null(ex);
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "222", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(2));
        font.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "111", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    #endregion

    #region Difficulty label fit (HPA-732)

    // Glyph budget: LabelBounds is 100x19; the unscaled (2,2) shadow reserves
    // 98x17 of drawable space.
    private const float LabelBudgetWidth = 98f;
    private const float LabelBudgetHeight = 17f;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FitDifficultyLabel_EmptyLabel_ShouldReturnNull(string? label)
    {
        var result = SongStatusPanel.FitDifficultyLabel(
            label, isKnownTier: true,
            text => new Vector2(50f, 10f),
            (text, budget) => text);

        Assert.Null(result);
    }

    [Fact]
    public void FitDifficultyLabel_MultilineLabel_ShouldNormalizeToSingleLine()
    {
        var result = SongStatusPanel.FitDifficultyLabel(
            "My\nLabel", isKnownTier: false,
            text => new Vector2(text.Length * 10f, 10f),
            (text, budget) => text);

        Assert.NotNull(result);
        Assert.Equal("My Label", result!.Value.Text);
    }

    [Fact]
    public void FitDifficultyLabel_KnownTier_ShouldScaleToFitBothDimensions()
    {
        // Unscaled measurement 200x30 exceeds both budgets: scale = min(1, 17/30, 98/200)
        // = min(0.5667, 0.49) = 0.49 — the width constraint binds for recognized tiers.
        // Derived scales carry a 0.9999 float-rounding bias (see FitDifficultyLabel).
        var result = SongStatusPanel.FitDifficultyLabel(
            "EXTREME", isKnownTier: true,
            text => new Vector2(200f, 30f),
            (text, budget) => text);

        Assert.NotNull(result);
        Assert.Equal("EXTREME", result!.Value.Text);
        Assert.Equal(98f / 200f * 0.9999f, result.Value.Scale, 5);
        Assert.True(result.Value.Scale * 200f <= LabelBudgetWidth + 0.001f);
        Assert.True(result.Value.Scale * 30f <= LabelBudgetHeight + 0.001f);
    }

    [Fact]
    public void FitDifficultyLabel_CustomLabel_ShouldTruncateAtUnscaledBudgetOverScale()
    {
        // Custom names never shrink horizontally: scale comes from height only
        // ((17/40) * 0.9999 rounding bias), and truncation receives the
        // unscaled budget 98/scale carrying the same 0.9999 bias.
        float? capturedBudget = null;
        var result = SongStatusPanel.FitDifficultyLabel(
            "A very long custom chart name", isKnownTier: false,
            text => new Vector2(text.Length * 10f, 40f),
            (text, budget) =>
            {
                capturedBudget = budget;
                return text[..Math.Min(text.Length, (int)(budget / 10f))];
            });

        Assert.NotNull(result);
        Assert.Equal(LabelBudgetWidth / (LabelBudgetHeight / 40f * 0.9999f) * 0.9999f, capturedBudget!.Value, 4);
        Assert.True(result!.Value.Scale * 10f * result.Value.Text.Length <= LabelBudgetWidth + 0.001f);
    }

    [Fact]
    public void FitDifficultyLabel_CustomLabelTruncateBudget_ShouldBeBiasedBelowUnscaledBudget()
    {
        // Regression: budgetWidth / scale can round up, admitting truncated text
        // whose scaled width lands a hair over the band (e.g. 98.0000076) and
        // discarding an otherwise valid fit. The truncation budget carries the
        // same 0.9999 rounding bias as the derived scale.
        float? capturedBudget = null;
        var result = SongStatusPanel.FitDifficultyLabel(
            "A very long custom chart name", isKnownTier: false,
            text => new Vector2(text.Length * 10f, 40f),
            (text, budget) =>
            {
                capturedBudget = budget;
                return text[..Math.Min(text.Length, (int)(budget / 10f))];
            });

        Assert.NotNull(result);
        var scale = LabelBudgetHeight / 40f * 0.9999f;
        var unbiasedBudget = LabelBudgetWidth / scale;
        Assert.Equal(unbiasedBudget * 0.9999f, capturedBudget!.Value, 3);
        Assert.True(capturedBudget.Value < unbiasedBudget);
    }

    [Fact]
    public void FitDifficultyLabel_CustomLabelThatStillOverflows_ShouldReturnNull()
    {
        // Truncation that cannot bring the text inside the band yields no draw.
        var result = SongStatusPanel.FitDifficultyLabel(
            "Unfittable", isKnownTier: false,
            text => new Vector2(500f, 20f),
            (text, budget) => text); // truncate returns the same oversized text

        Assert.Null(result);
    }

    [Fact]
    public void FitDifficultyLabel_AlreadyFittingLabel_ShouldUseScaleOne()
    {
        var result = SongStatusPanel.FitDifficultyLabel(
            "DTX", isKnownTier: true,
            text => new Vector2(40f, 10f),
            (text, budget) => text);

        Assert.NotNull(result);
        Assert.Equal(1f, result!.Value.Scale);
    }

    [Fact]
    public void EmitFittedDifficultyLabel_ShouldDrawUnscaledShadowThenScaledGlyphs()
    {
        var calls = new List<(string Text, Vector2 Position, Color Color, Vector2 Scale)>();
        var origin = new Vector2(120f, 30f);

        SongStatusPanel.EmitFittedDifficultyLabel(
            "BASIC", origin, 0.5f, Color.Yellow,
            (text, position, color, scale) => calls.Add((text, position, color, scale)));

        Assert.Equal(2, calls.Count);
        // Shadow first: offset (2,2) is NOT multiplied by the glyph scale.
        Assert.Equal(origin + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset, calls[0].Position);
        Assert.Equal(DTXManiaVisualTheme.FontEffects.DefaultShadowColor, calls[0].Color);
        Assert.Equal(new Vector2(0.5f), calls[0].Scale);
        // Main glyphs second at the un-offset origin with the caller's color.
        Assert.Equal(origin, calls[1].Position);
        Assert.Equal(Color.Yellow, calls[1].Color);
        Assert.Equal(new Vector2(0.5f), calls[1].Scale);
    }

    [Fact]
    public void FitDifficultyLabel_KnownTier_143x20_ShouldNotRejectOnFloatRounding()
    {
        // Regression: 143 * (98/143) rounds to 98.0000076 > 98, which used to
        // reject a correctly fitted tier at the strict bounds check. The scale
        // is biased down so the constructed fit survives.
        var result = SongStatusPanel.FitDifficultyLabel(
            "EXTREME", isKnownTier: true,
            text => new Vector2(143f, 20f),
            (text, budget) => text);

        Assert.NotNull(result);
        var expectedScale = 98f / 143f * 0.9999f;
        Assert.Equal(expectedScale, result!.Value.Scale, 5);
        Assert.True(result.Value.Scale * 143f <= LabelBudgetWidth);
        Assert.True(result.Value.Scale * 20f <= LabelBudgetHeight);
    }

    [Fact]
    public void DrawDifficultyLabel_WithManagedSmallFont_ShouldDrawShadowThenGlyphsAtLabelOrigin()
    {
        // Path-level coverage: the managed-font route must select the small
        // font, fit the label, and emit the unscaled shadow before the glyphs.
        var smallFont = CreateManagedFont();
        var panel = new SongStatusPanel { ManagedSmallFont = smallFont.Object };
        var info = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = new SongChart { DifficultyLabel = "BASIC" }
        };

        InvokePrivate<object?>(panel, "DrawDifficultyLabel", null!, 100, 50, info);

        var bounds = SongSelectionUILayout.DifficultyGrid.LabelBounds;
        var origin = new Vector2(100 + bounds.X, 50 + bounds.Y);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "BASIC",
            origin + DTXManiaVisualTheme.FontEffects.DefaultShadowOffset,
            DTXManiaVisualTheme.FontEffects.DefaultShadowColor,
            0f, Vector2.Zero, It.IsAny<Vector2>(), SpriteEffects.None, 0f), Times.Once);
        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), "BASIC", origin, Color.White,
            0f, Vector2.Zero, It.IsAny<Vector2>(), SpriteEffects.None, 0f), Times.Once);
    }

    [Fact]
    public void DrawDifficultyLabel_ShouldPreferManagedSmallFontOverManagedFont()
    {
        var smallFont = CreateManagedFont();
        var regularFont = CreateManagedFont();
        var panel = new SongStatusPanel
        {
            ManagedFont = regularFont.Object,
            ManagedSmallFont = smallFont.Object
        };
        var info = new SongStatusPanel.ChartLevelInfo
        {
            InstrumentName = "DRUMS",
            InstrumentColumn = 0,
            Chart = new SongChart { DifficultyLabel = "ADVANCED" }
        };

        InvokePrivate<object?>(panel, "DrawDifficultyLabel", null!, 0, 0, info);

        smallFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Exactly(2));
        regularFont.Verify(x => x.DrawString(
            It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
            Times.Never);
    }

    [Fact]
    public void DrawDifficultyText_FallbackTop_ShouldAlignWithLevelNumberBand()
    {
        // When the level-number bitmap is missing the SpriteFont fallback draws
        // the level text; its top must land on the same cell-relative y=25 band
        // the bitmap uses (CellHeight - LevelTextOffsetFromBottom), staying
        // clear of the difficulty-label band above.
        var contentOffsetY = SongSelectionUILayout.DifficultyGrid.GetCellContentPosition(0, 0).Y
                           - SongSelectionUILayout.DifficultyGrid.GetCellPosition(0, 0).Y;
        var bitmapBandTop = SongSelectionUILayout.DifficultyGrid.CellHeight
                          - SongSelectionUILayout.DifficultyGrid.LevelTextOffsetFromBottom;

        Assert.Equal(bitmapBandTop, contentOffsetY + SongStatusPanel.LevelTextFallbackTopOffset);
        Assert.True(contentOffsetY + SongStatusPanel.LevelTextFallbackTopOffset
                    > SongSelectionUILayout.DifficultyGrid.LabelBounds.Bottom - 1);
    }

    #endregion

    private static Mock<IFont> CreateManagedFont()
    {
        var font = new Mock<IFont>();
        font.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);
        font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string text) => new Vector2(text.Length * 8, 16));
        font.Setup(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()));
        return font;
    }

    private static Mock<ITexture> CreateTexture(int width = 64, int height = 64)
    {
        var texture = new Mock<ITexture>();
        texture.SetupGet(x => x.Width).Returns(width);
        texture.SetupGet(x => x.Height).Returns(height);
        texture.Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()));
        texture.Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()));
        texture.Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()));
        texture.Setup(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<float>(), It.IsAny<Vector2>()));
        return texture;
    }

    private static DefaultGraphicsGenerator CreateGraphicsGeneratorWithCachedTexture(string cacheKey, ITexture texture)
    {
        var generator = (DefaultGraphicsGenerator)RuntimeHelpers.GetUninitializedObject(typeof(DefaultGraphicsGenerator));
        SetField(generator, "_generatedTextures", new Dictionary<string, ITexture> { [cacheKey] = texture });
        return generator;
    }

    private static DefaultGraphicsGenerator CreateBrokenGraphicsGenerator()
    {
        var generator = (DefaultGraphicsGenerator)RuntimeHelpers.GetUninitializedObject(typeof(DefaultGraphicsGenerator));
        SetField(generator, "_generatedTextures", null);
        return generator;
    }

    private static SongListNode CreateScoreNodeForDraw()
    {
        var chart = new SongChart
        {
            FilePath = "song.dtx",
            Duration = 125,
            Bpm = 180,
            DifficultyLevel = 3,
            DrumLevel = 68,
            HasDrumChart = true,
            DrumNoteCount = 321,
            Scores = new List<SongScore>
            {
                new()
                {
                    Instrument = EInstrumentPart.DRUMS,
                    PlayCount = 7,
                    BestRank = 95,
                    BestAchievementRate = 97,
                    FullCombo = true
                }
            }
        };
        var song = new SongEntity
        {
            Title = "Draw Song",
            Charts = new List<SongChart> { chart }
        };
        chart.Song = song;

        return new SongListNode
        {
            Type = NodeType.Score,
            Title = "Draw Song",
            DatabaseSong = song,
            DatabaseChart = chart,
            Scores =
            [
                new SongScore
                {
                    Instrument = EInstrumentPart.DRUMS,
                    PlayCount = 5,
                    HighSkill = 88.88,
                    BestRank = 95,
                    BestAchievementRate = 97,
                    FullCombo = true
                },
                null,
                null,
                null,
                null
            ]
        };
    }

    /// <summary>
    /// Invokes the private DrawGraphPanel on any SongStatusPanel (including
    /// recording subclasses). The lookup must target the base type: private
    /// methods are not visible through GetType() on a derived class.
    /// </summary>
    private static void InvokeDrawGraphPanel(SongStatusPanel panel, SongListNode node)
    {
        var method = typeof(SongStatusPanel).GetMethod(
            "DrawGraphPanel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(panel, new object?[]
        {
            null, Rectangle.Empty, node, 0, DTXMania.Game.Lib.Config.PlaySpeedRange.Default
        });
    }

    /// <summary>
    /// Panel whose note-distribution draw sink records every bar the panel
    /// submits instead of rasterizing it, so DrawGraphPanel can be exercised
    /// end-to-end without a GraphicsDevice.
    /// </summary>
    private sealed class RecordingDistributionPanel : SongStatusPanel
    {
        public List<(int Lane, Rectangle Bounds, Color Color)> Bars { get; } = new();

        internal override void DrawNoteDistributionBarSprites(
            SpriteBatch spriteBatch,
            IReadOnlyList<(int Lane, Rectangle Bounds, Color Color)> bars)
        {
            Bars.AddRange(bars);
        }
    }

    private static T InvokePrivate<T>(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return (T)method!.Invoke(target, args)!;
    }

    private static T GetField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field!.GetValue(target)!;
    }

    private static void SetField(object target, string fieldName, object? value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(target, value);
    }
}
