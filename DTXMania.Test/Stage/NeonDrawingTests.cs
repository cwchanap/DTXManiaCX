#nullable enable

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>The drawing decisions of the Neon song select (HPA-1107): text, colours and shapes.</summary>
[Trait("Category", "Unit")]
public sealed class NeonDrawingTests
{
    private static SongListNode Song(params (int Level, int Slot, string Label)[] drumCharts)
    {
        var charts = drumCharts
            .Select(c => new SongChart
            {
                FilePath = $"drum{c.Level}.dtx",
                HasDrumChart = true,
                DrumLevel = c.Level,
                DifficultyLevel = c.Slot,
                DifficultyLabel = c.Label
            })
            .ToList();
        var song = new SongEntity { Title = "Song", Artist = "Artist", Charts = charts };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = song,
            DatabaseChart = charts[0]
        };
    }

    [Theory]
    [InlineData(0, "2.45", "BAS", 0)]
    [InlineData(1, "4.80", "ADV", 1)]
    [InlineData(4, "4.80", "ADV", 1)] // past the hardest chart: the one that would start
    public void Row_Song_ShouldShowTheChartTheCurrentDifficultyPicks(int difficulty, string level, string tag, int tier)
    {
        var node = Song((245, 1, "Basic"), (480, 2, "Advanced"));

        var row = NeonRowModel.From(node, difficulty);

        Assert.Equal(("Song", "Artist", level, tag, tier),
            (row.Title, row.Artist, row.Level, row.Tag, row.Tier));
        Assert.True(row.IsSong);
    }

    [Theory]
    [InlineData(NodeType.Box, "DTXFiles.Rock", "Rock")]
    [InlineData(NodeType.BackBox, "..", "<< BACK")]
    [InlineData(NodeType.Random, "Random Select", "< RANDOM SELECT >")]
    public void Row_FolderBackOrRandom_ShouldHaveNoLevel(NodeType type, string title, string shown)
    {
        var row = NeonRowModel.From(new SongListNode { Type = type, Title = title }, 0);

        Assert.Equal(shown, row.Title);
        Assert.False(row.IsSong);
        Assert.Equal("", row.Level);
    }

    [Theory]
    [InlineData(false, "Song [1.25x]", "Artist")]
    [InlineData(true, "Song", "[1.25x] Artist")]
    public void Row_RecentSong_ShouldKeepThePlaySpeedOutOfTheBrushTitle(
        bool brushTitle, string title, string artist)
    {
        var node = Song((245, 1, "Basic"));
        node.RecentPlaySpeedPercent = 125;
        node.Title = SongSelectionTabs.FormatRecentPlayDisplayTitle(node);

        var row = NeonRowModel.From(node, 0, brushTitle);

        Assert.Equal((title, artist), (row.Title, row.Artist));
    }

    [Theory]
    [InlineData(NodeType.Box)]
    [InlineData(NodeType.BackBox)]
    [InlineData(NodeType.Random)]
    public void TitleColor_FolderBackOrRandom_ShouldUseTheThemeColourDarkenedOnTheSelectedPlate(NodeType type)
    {
        var theme = SkinTheme.Parse(new[]
        {
            "[Layout]", "SongSelect.BoxTitleColor=#10C0F0", "SongSelect.BackTitleColor=#F0A010",
            "SongSelect.RandomTitleColor=#F010E0"
        });
        var node = new SongListNode { Type = type, Title = "x" };
        var themed = SongBarRenderer.GetNodeTypeColor(node, theme);

        Assert.Equal(themed, NeonListPanel.TitleColor(node, selected: false, theme));
        Assert.Equal(
            NeonPalette.Mix(NeonPalette.SelectedTitle, themed, 0.6f),
            NeonListPanel.TitleColor(node, selected: true, theme));
    }

    [Fact]
    public void TitleColor_Song_ShouldBeLightOnAPlainRowAndDarkOnTheSelectedPlate()
    {
        var node = Song((245, 1, "Basic"));

        Assert.Equal(NeonPalette.RowTitle, NeonListPanel.TitleColor(node, selected: false, SkinTheme.Empty));
        Assert.Equal(NeonPalette.SelectedTitle, NeonListPanel.TitleColor(node, selected: true, SkinTheme.Empty));
    }

    [Theory]
    [InlineData(-1, TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected)]
    [InlineData(0, TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected)]
    [InlineData(1, TexturePath.NeonCardAdvanced, TexturePath.NeonCardAdvancedSelected)]
    [InlineData(2, TexturePath.NeonCardExtreme, TexturePath.NeonCardExtremeSelected)]
    [InlineData(3, TexturePath.NeonCardMaster, TexturePath.NeonCardMasterSelected)]
    [InlineData(4, TexturePath.NeonCardEncore, TexturePath.NeonCardEncoreSelected)]
    public void CardStyle_Art_ShouldFollowTheTierAndTheSelection(int tier, string normal, string selected)
    {
        var plain = NeonCardStyle.For(tier, cardCount: 4, chosen: false, played: true);
        var raised = NeonCardStyle.For(tier, cardCount: 4, chosen: true, played: true);

        Assert.Equal((normal, 32, false, false), (plain.Art, plain.Slice, plain.Raised, plain.SingleInterior));
        Assert.Equal((selected, 48, true, false), (raised.Art, raised.Slice, raised.Raised, raised.SingleInterior));
    }

    [Theory]
    [InlineData(4, true, NeonFace.Black17, NeonFace.Oxanium47, NeonFace.Oxanium38, NeonFace.Bold15)]
    [InlineData(4, false, NeonFace.Bold15, NeonFace.Oxanium38, NeonFace.Oxanium31, NeonFace.Bold13)]
    [InlineData(5, true, NeonFace.Black12, NeonFace.Oxanium38, NeonFace.Oxanium31, NeonFace.Bold15)]
    [InlineData(5, false, NeonFace.Bold12, NeonFace.Oxanium33, NeonFace.Oxanium26, NeonFace.Bold13)]
    [InlineData(1, false, NeonFace.Bold18, NeonFace.Oxanium47, NeonFace.Oxanium38, NeonFace.Bold15)]
    public void CardStyle_Faces_ShouldFollowTheCardCountAndTheSelection(
        int count, bool chosen, object name, object whole, object decimals, object rate)
    {
        var style = NeonCardStyle.For(tier: 0, count, chosen, played: true);

        Assert.Equal(
            (name, whole, decimals, rate),
            ((object)style.NameFace, (object)style.WholeFace, (object)style.DecimalsFace, (object)style.RateFace));
    }

    [Fact]
    public void CardStyle_RaisedCard_ShouldHaveDarkShadedNameOnItsBrightHead()
    {
        var style = NeonCardStyle.For(tier: 2, cardCount: 4, chosen: true, played: false);

        Assert.Equal(NeonPalette.SelectedCardName, style.NameColor);
        Assert.Equal(NeonPalette.SelectedCardNameShadow, style.NameShadow);
        Assert.Equal(Color.White, style.RateColor);
        Assert.Equal(NeonPalette.SelectedLevelBand, style.LevelStops[1].Color);
        Assert.Equal(NeonPalette.SelectedLevelGlow * 0.35f, style.LevelGlow);
        Assert.Equal((new Vector2(1f, 3f), NeonPalette.SelectedLevelShadow), style.LevelShadow);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CardStyle_PlainCard_ShouldTintItsTextWithTheTier(bool played)
    {
        var tier = NeonPalette.Tier(2);

        var style = NeonCardStyle.For(tier: 2, cardCount: 4, chosen: false, played);

        Assert.Equal(NeonPalette.Mix(tier, Color.White, 0.79f), style.NameColor);
        Assert.Null(style.NameShadow);
        Assert.Equal(played ? NeonPalette.CardRate : NeonPalette.CardDash, style.RateColor);
        Assert.Equal(NeonPalette.Mix(tier, Color.White, 0.28f), style.LevelStops[1].Color);
        Assert.Equal(tier * 0.1f, style.LevelGlow);
        Assert.Equal((new Vector2(1f, 2f), NeonPalette.LevelShadow), style.LevelShadow);
    }

    [Fact]
    public void CardStyle_LoneCard_ShouldBeTheWholeStripWithWhiteTextOnItsOwnInterior()
    {
        var style = NeonCardStyle.For(tier: 1, cardCount: 1, chosen: false, played: false);

        Assert.True(style.Raised);
        Assert.True(style.SingleInterior);
        Assert.Equal(TexturePath.NeonCardAdvancedSelected, style.Art);
        Assert.Equal(Color.White, style.NameColor);
        Assert.Null(style.NameShadow);
        Assert.Equal(Color.White, style.RateColor);
    }

    [Fact]
    public void LeftParts_Song_ShouldShowTitleArtistAndTheSongDetails()
    {
        var parts = NeonLeftParts.For(
            new NeonSongSelectContent { Kind = NeonContentKind.Song, Title = "Tide", Artist = "Band" });

        Assert.Equal(
            new NeonLeftParts(true, true, "Tide", "Band", SongSelectionNeonLayout.Featured.TitleMaxWidth), parts);
    }

    [Theory]
    [InlineData(NeonContentKind_.Folder, "DTXFiles.Rock", "2 songs · 0 folders", "Rock", "2 songs · 0 folders")]
    [InlineData(NeonContentKind_.Back, "..", "", "<< BACK", "")]
    [InlineData(NeonContentKind_.Random, "Random Select", "", "< RANDOM SELECT >", "")]
    public void LeftParts_FolderBackOrRandom_ShouldShowNoSongDetails(
        int kind, string title, string summary, string shownTitle, string shownSubtitle)
    {
        var parts = NeonLeftParts.For(new NeonSongSelectContent
        {
            Kind = (NeonContentKind)kind,
            Title = title,
            FolderSummary = summary
        });

        Assert.Equal(
            new NeonLeftParts(
                true, false, shownTitle, shownSubtitle, SongSelectionNeonLayout.Featured.PlainTitleMaxWidth),
            parts);
    }

    [Fact]
    public void LeftParts_NoSelection_ShouldShowNothing()
    {
        var parts = NeonLeftParts.For(new NeonSongSelectContent());

        Assert.False(parts.Featured);
        Assert.False(parts.SongDetails);
    }

    /// <summary>Public stand-ins: xUnit theory data cannot name the internal enum.</summary>
    public static class NeonContentKind_
    {
        public const int Folder = (int)NeonContentKind.Folder;
        public const int Back = (int)NeonContentKind.Back;
        public const int Random = (int)NeonContentKind.Random;
    }

    [Theory]
    [InlineData(SongSelectionTab.AllSongs, 3, 9, "", true, "", "", "04", " / 09")]
    [InlineData(SongSelectionTab.AllSongs, -1, 9, "Filtered: rock", true, "", "Filtered: rock", "09", " / 09")]
    [InlineData(SongSelectionTab.RecentPlays, 0, 120, "Filtered: rock", false, "RECENTLY PLAYED", "", "01", " / 120")]
    [InlineData(SongSelectionTab.Bookmarks, 0, 0, "", false, "SAVED SONGS", "", "00", " / 00")]
    public void Heading_ShouldNameTheTabOrFilterAndCountTheSongs(
        SongSelectionTab tab, int selected, int count, string filter,
        bool search, string name, string shownFilter, string position, string total)
    {
        var heading = NeonListHeading.For(tab, selected, count, filter);

        Assert.Equal(new NeonListHeading(search, name, shownFilter, position, total), heading);
    }

    [Fact]
    public void ListPanel_SelectedTitle_ShouldCountItsLetterSpacingWhenFitting()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>())).Returns((string _, int size) =>
        {
            var font = new Mock<IFont>();
            font.SetupGet(f => f.Size).Returns(size);
            font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            font.Setup(f => f.MeasureString(It.IsAny<string>()))
                .Returns((string text) => new Vector2(10f * text.Length, size));
            return font.Object;
        });
        // At 10 px a letter this is too long even at 60% width, unless the tighter spacing counts.
        int room = SongSelectionNeonLayout.Rows.TitleMaxWidth(selected: true, bookmarked: false);
        var title = new string('W', room / 6 + 1);
        var list = new SongListDisplay
        {
            CurrentList = new List<SongListNode> { new() { Type = NodeType.Box, Title = title } }
        };
        var panel = new NeonListPanel(
            NeonFontSet.TryLoad(resources.Object, null)!, resources.Object, list, new PreviewImagePanel());

        panel.Update(new NeonViewState(SongSelectionTab.AllSongs, false, false, false, false, "", null, null));

        var row = Assert.Single(GetPrivateField<IList>(panel, "_visible")!.Cast<object>());
        var label = GetPrivateField<NeonLabel?>(GetPrivateField<object>(row, "Item3")!, "Title");
        Assert.Equal(title, label!.Value.Run.Text);
    }

    [Fact]
    public void SplitLevel_ShouldKeepTheDotWithTheSmallerDecimals()
    {
        Assert.Equal(("7", ".35"), NeonShapes.SplitLevel("7.35"));
        Assert.Equal(("12", ""), NeonShapes.SplitLevel("12"));
    }

    [Fact]
    public void Slices_ShouldKeepBothEndsAndStretchTheMiddle()
    {
        var (left, middle, right) = NeonShapes.Slices(505, 65, new Rectangle(10, 20, 600, 65), 70, 160);

        Assert.Equal(new NeonSlice(new(0, 0, 70, 65), new(10, 20, 70, 65)), left);
        Assert.Equal(new NeonSlice(new(70, 0, 275, 65), new(80, 20, 370, 65)), middle);
        Assert.Equal(new NeonSlice(new(345, 0, 160, 65), new(450, 20, 160, 65)), right);
    }

    [Theory]
    [InlineData(400, 200, 100, 0, 200, 200)]
    [InlineData(200, 400, 0, 100, 200, 200)]
    [InlineData(64, 64, 0, 0, 64, 64)]
    public void CoverSource_ShouldCutTheMiddleInTheShapeOfTheTarget(
        int width, int height, int x, int y, int sourceWidth, int sourceHeight)
    {
        Assert.Equal(new Rectangle(x, y, sourceWidth, sourceHeight), NeonShapes.CoverSource(width, height, 53, 53));
    }

    [Fact]
    public void Ribbon_ShouldFillTheBoxAndCutAVeeIntoTheBottom()
    {
        var box = new Rectangle(10, 20, 13, 17);

        var columns = Enumerable.Range(0, box.Width).Select(i => NeonShapes.RibbonColumn(box, i)).ToList();

        Assert.Equal(Enumerable.Range(10, 13), columns.Select(column => column.X));
        Assert.All(columns, column => Assert.Equal((20, 1), (column.Y, column.Width)));
        Assert.InRange(columns[0].Height, 16, 17);
        Assert.Equal(13, columns[6].Height);
        Assert.Equal(columns[0].Height, columns[12].Height);
    }

    [Fact]
    public void BarStrips_ShouldShadeTheBarUpToItsLightCap()
    {
        var bounds = new Rectangle(354, 230, 18, 40);
        var color = new Color(0, 191, 255);

        var strips = NeonShapes.BarStrips(bounds, color);

        // One strip per pixel row, bottom to top, with a dark stripe every fifth.
        Assert.Equal(Enumerable.Range(0, 40).Select(i => bounds.Bottom - 1 - i), strips.Select(s => s.Bounds.Y));
        Assert.All(strips, s => Assert.Equal((bounds.X, bounds.Width), (s.Bounds.X, s.Bounds.Width)));
        Assert.Equal(new Color(226, 253, 255), strips[^1].Color);
        Assert.Equal(new Color(226, 253, 255), strips[^2].Color);
        Assert.True(strips[4].Color.B < strips[3].Color.B);
        Assert.True(strips[35].Color.B > strips[0].Color.B);
    }

    [Fact]
    public void Gradient_ShouldHoldTheEndColoursAndBlendBetweenStops()
    {
        var stops = new[] { (0.25f, Color.White), (0.75f, Color.Black) };

        Assert.Equal(Color.White, NeonShapes.ColorAt(stops, 0f));
        Assert.Equal(new Color(127, 127, 127), NeonShapes.ColorAt(stops, 0.5f));
        Assert.Equal(Color.Black, NeonShapes.ColorAt(stops, 1f));
    }

    [Fact]
    public void GradientBands_ShouldTileTheTextureAndShadeOverTheInkOnly()
    {
        var stops = new[] { (0f, Color.White), (1f, Color.Black) };

        var bands = NeonShapes.GradientBands(new Point(40, 21), inkTop: 5, inkBottom: 15, stops);

        Assert.Equal(21, bands.Sum(b => b.Source.Height));
        Assert.All(bands, b => Assert.Equal((0, 40), (b.Source.X, b.Source.Width)));
        Assert.Equal(Color.White, bands[0].Color);
        Assert.Equal(Color.Black, bands[^1].Color);
    }

    [Theory]
    [InlineData(0, 56, 180, 255)]
    [InlineData(2, 255, 63, 85)]
    [InlineData(4, 78, 255, 195)]
    [InlineData(-1, 56, 180, 255)]
    public void Tier_ShouldBeTheMockupColourOfTheSlot(int tier, int r, int g, int b)
    {
        Assert.Equal(new Color(r, g, b), NeonPalette.Tier(tier));
    }

    [Fact]
    public void Mix_ShouldTakeTheShareOfTheFirstColour()
    {
        Assert.Equal(new Color(255, 191, 191), NeonPalette.Mix(Color.Red, Color.White, 0.25f));
    }

    [Fact]
    public void OpaqueBounds_ShouldFindTheArtInsideItsCell()
    {
        // A 4x4 cell of an 8x4 sheet, with faint pixels that do not count.
        var pixels = new Color[8 * 4];
        pixels[(1 * 8) + 5] = Color.White;
        pixels[(2 * 8) + 6] = Color.White;
        pixels[0] = Color.White;
        pixels[(3 * 8) + 4] = new Color(1, 1, 1, 8);

        Assert.Equal(new Rectangle(5, 1, 2, 2), NeonShapes.OpaqueBounds(pixels, 8, new Rectangle(4, 0, 4, 4)));
    }

    [Fact]
    public void OpaqueBounds_EmptyCell_ShouldKeepTheCell()
    {
        var cell = new Rectangle(4, 0, 4, 4);

        Assert.Equal(cell, NeonShapes.OpaqueBounds(new Color[8 * 4], 8, cell));
    }

    [Theory]
    [InlineData(51, 39, 36, 30, 23)] // wide art: 82% of the box's width
    [InlineData(38, 47, 30, 22, 27)] // tall art: 90% of its height
    public void FitPad_ShouldFillTheBoxWithTheArtAboutItsCentre(
        int artWidth, int artHeight, int box, int width, int height)
    {
        var fitted = NeonShapes.FitPad(new Point(artWidth, artHeight), new Rectangle(100, 200, box, box));

        Assert.Equal((width, height), (fitted.Width, fitted.Height));
        Assert.Equal((100 + box / 2 - width / 2, 200 + box / 2 - height / 2), (fitted.X, fitted.Y));
    }
}
