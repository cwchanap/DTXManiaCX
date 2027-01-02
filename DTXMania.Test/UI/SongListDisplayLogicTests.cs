using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Game.Lib.Utilities;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.UI;

[Trait("Category", "UI")]
public class SongListDisplayLogicTests
{
    [Fact]
    public void TruncateTextToWidth_ShouldReturnOriginalOrTruncated()
    {
        var font = new Mock<IFont>();
        font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string s) => new Vector2(s.Length * 10, 10));

        var original = TextHelper.TruncateToWidth("ABC", 100f, font.Object);
        var truncated = TextHelper.TruncateToWidth("ABCDEFGHIJ", 40f, font.Object);

        Assert.Equal("ABC", original);
        Assert.EndsWith("...", truncated);
        Assert.True(font.Object.MeasureString(truncated).X <= 40f);
    }

    [Fact]
    public void TruncateTextToWidth_WhenSpriteFontTextIsTooLong_ShouldReturnFittingEllipsis()
    {
        var font = CreateSpriteFont(
            [(' ', 4), ('.', 4), ('A', 10), ('B', 10), ('C', 10), ('D', 10), ('E', 10), ('F', 10), ('G', 10), ('H', 10)]);

        var truncated = TextHelper.TruncateToWidth("ABCDEFGH", 44f, font);

        Assert.EndsWith("...", truncated);
        Assert.True(font.MeasureString(truncated).X <= 44f);
    }

    [Fact]
    public void WrapTextToWidth_WhenFontIsNull_ShouldReturnSingleOriginalLine()
    {
        var display = new SongListDisplay();

        var lines = InvokePrivate<string[]>(display, "WrapTextToWidth", "hello world", 100f, null, 1f);

        Assert.Single(lines);
        Assert.Equal("hello world", lines[0]);
    }

    [Fact]
    public void WrapTextToWidth_WhenSpriteFontTextExceedsWidth_ShouldWrapIntoMultipleLines()
    {
        var display = new SongListDisplay();
        var font = CreateSpriteFont([(' ', 4), ('A', 10), ('B', 10), ('C', 10)]);

        var lines = InvokePrivate<string[]>(display, "WrapTextToWidth", "AA BB CC", 30f, font, 1f);

        Assert.Equal(["AA", "BB", "CC"], lines);
        Assert.All(lines, line => Assert.True(font.MeasureString(line).X <= 30f));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(100, 2)]
    [InlineData(101, 3)]
    [InlineData(300, 3)]
    [InlineData(301, 4)]
    [InlineData(500, 4)]
    [InlineData(501, 8)]
    [InlineData(5000, 8)]
    public void GetScrollStep_ShouldMatchNxAccelerationTable(int distance, int expectedStep)
    {
        Assert.Equal(expectedStep, SongListDisplay.GetScrollStep(distance));
    }

    [Fact]
    public void UpdateScrollAnimation_ShouldNotDependOnFrameRate()
    {
        var at60 = new SongListDisplay();
        var at240 = new SongListDisplay();
        foreach (var display in new[] { at60, at240 })
        {
            SetField(display, "_currentScrollCounter", 0);
            SetField(display, "_targetScrollCounter", 700);
        }

        for (int frame = 0; frame < 6; frame++)
        {
            InvokePrivate<object?>(at60, "UpdateScrollAnimation", 1.0 / 60.0);
            for (int sub = 0; sub < 4; sub++)
                InvokePrivate<object?>(at240, "UpdateScrollAnimation", 1.0 / 240.0);
        }

        var position = GetField<int>(at60, "_currentScrollCounter");
        Assert.InRange(position, 1, 699);
        Assert.Equal(position, GetField<int>(at240, "_currentScrollCounter"));
    }

    [Fact]
    public void UpdateScrollAnimation_WhenOneRowAway_ShouldSettleInNxTime()
    {
        // NX: 2 counts per 2 ms over the last 100 counts, so one row takes 100 ms.
        var display = new SongListDisplay();
        SetField(display, "_currentScrollCounter", 0);
        SetField(display, "_targetScrollCounter", 100);

        InvokePrivate<object?>(display, "UpdateScrollAnimation", 0.098);
        Assert.True(display.IsScrolling);

        InvokePrivate<object?>(display, "UpdateScrollAnimation", 0.002);
        Assert.False(display.IsScrolling);
        Assert.Equal(100, GetField<int>(display, "_currentScrollCounter"));
    }

    [Fact]
    public void UpdateScrollAnimation_ShouldMoveTowardsTarget()
    {
        var display = new SongListDisplay();

        SetField(display, "_currentScrollCounter", 0);
        SetField(display, "_targetScrollCounter", 300);
        InvokePrivate<object?>(display, "UpdateScrollAnimation", 1.0 / 60.0);
        var forward = GetField<int>(display, "_currentScrollCounter");
        Assert.InRange(forward, 1, 300);

        SetField(display, "_currentScrollCounter", 0);
        SetField(display, "_targetScrollCounter", -300);
        InvokePrivate<object?>(display, "UpdateScrollAnimation", 1.0 / 60.0);
        var backward = GetField<int>(display, "_currentScrollCounter");
        Assert.InRange(backward, -300, -1);
    }

    [Fact]
    public void CycleDifficulty_WithMissingScoreSlots_ShouldStepThroughTheChartsAndWrap()
    {
        var charts = new[]
        {
            new SongChart { FilePath = "/a.dtx", HasDrumChart = true, DrumLevel = 30 },
            new SongChart { FilePath = "/b.dtx", HasDrumChart = true, DrumLevel = 60 }
        };
        var song = new SongEntity { Title = "Song", Charts = charts.ToList() };
        var display = new SongListDisplay
        {
            CurrentList =
            [
                new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Song",
                    DatabaseSong = song,
                    ExistingCharts = charts,
                    Scores =
                    [
                        null,
                        new SongScore { DifficultyLevel = 1 },
                        null,
                        null,
                        new SongScore { DifficultyLevel = 4 }
                    ]
                }
            ]
        };

        DifficultyChangedEventArgs? args = null;
        display.DifficultyChanged += (_, e) => args = e;
        display.CurrentDifficulty = 0;

        display.CycleDifficulty();
        Assert.Equal(1, display.CurrentDifficulty);
        Assert.NotNull(args);
        Assert.Equal(1, args!.NewDifficulty);

        display.CycleDifficulty();
        Assert.Equal(0, display.CurrentDifficulty);
    }

    [Fact]
    public void IsScrolling_ShouldBeTrueOnlyWhileCountersDiffer()
    {
        var display = new SongListDisplay();

        SetField(display, "_targetScrollCounter", 0);
        SetField(display, "_currentScrollCounter", 0);
        Assert.False(display.IsScrolling);

        SetField(display, "_targetScrollCounter", 500);
        Assert.True(display.IsScrolling);

        // At rest on any row other than the first, the list is not moving.
        SetField(display, "_currentScrollCounter", 500);
        Assert.False(display.IsScrolling);
    }

    [Fact]
    public void SelectedIndex_WhenCurrentListIsNull_ShouldReturnWithoutChangingState()
    {
        var display = new SongListDisplay();

        SetField(display, "_currentList", null);
        SetField(display, "_selectedIndex", 5);

        display.SelectedIndex = 12;

        Assert.Equal(5, GetField<int>(display, "_selectedIndex"));
    }

    [Fact]
    public void SelectedIndex_WhenCurrentListIsEmpty_ShouldReturnWithoutChangingState()
    {
        var display = new SongListDisplay();

        SetField(display, "_currentList", new List<SongListNode>());
        SetField(display, "_selectedIndex", 3);

        display.SelectedIndex = 9;

        Assert.Equal(3, GetField<int>(display, "_selectedIndex"));
    }

    [Fact]
    public void UpdateSelection_ShouldWrapNegativeIndexAndRaiseSelectionChanged()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(3)
        };

        SongSelectionChangedEventArgs? args = null;
        display.SelectionChanged += (_, e) => args = e;

        SetField(display, "_selectedIndex", -1);
        InvokePrivate<object?>(display, "UpdateSelection");

        Assert.NotNull(args);
        Assert.Equal(display.CurrentList[2], display.SelectedSong);
        Assert.Equal(display.SelectedSong, args!.SelectedSong);
    }

    [Fact]
    public void UpdateSelection_WhenListIsEmpty_ShouldSetSelectedSongNullAndNotRaiseEvent()
    {
        var display = new SongListDisplay
        {
            CurrentList = new List<SongListNode>()
        };

        var fired = false;
        display.SelectionChanged += (_, _) => fired = true;

        InvokePrivate<object?>(display, "UpdateSelection");

        Assert.Null(display.SelectedSong);
        Assert.False(fired);
    }

    [Fact]
    public void GetOrCreateBarInfo_ShouldCreateOneEntryPerNodeAndReuseIt()
    {
        var display = new SongListDisplay();
        var node = new SongListNode { Type = NodeType.Box, Title = "Folder", TextColor = Color.Cyan };

        var created = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);
        var reused = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(created);
        Assert.Same(created, reused);
        Assert.Same(node, created!.SongNode);
        Assert.Equal(BarType.Box, created.BarType);
        // NX shows BOX titles bare, in the box.def colour.
        Assert.Equal("Folder", created.TitleString);
        Assert.Equal(Color.Cyan, created.TextColor);
        // No renderer: no title texture, the bar draws its text directly.
        Assert.Null(created.TitleTexture);
        Assert.Single(GetBarCache(display));
    }

    // HPA-736: the bar-title role face is resolved once per cache entry so the
    // pooled render target and every direct fallback draw the same face.

    private static Mock<IFont> CreateCoveringFont()
    {
        var font = new Mock<IFont>();
        font.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        return font;
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenBarTitleFontCoversTitle_ShouldStoreTitleFace()
    {
        var display = new SongListDisplay();
        var titleFont = CreateCoveringFont();
        display.BarTitleFont = titleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(barInfo);
        Assert.Same(titleFont.Object, barInfo!.TitleFace);
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenBarTitleFontCannotCover_ShouldStoreNullTitleFace()
    {
        var display = new SongListDisplay();
        var titleFont = new Mock<IFont>();
        titleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        display.BarTitleFont = titleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(barInfo);
        Assert.Null(barInfo!.TitleFace);
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenNoBarTitleFont_ShouldStoreNullTitleFace()
    {
        var display = new SongListDisplay();
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(barInfo);
        Assert.Null(barInfo!.TitleFace);
    }

    [Fact]
    public void BarTitleFont_WhenReassigned_ShouldReleaseBarCache()
    {
        var display = new SongListDisplay();
        var node = new SongListNode { Type = NodeType.Box, Title = "Folder" };
        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);
        Assert.Single(GetBarCache(display));

        display.BarTitleFont = CreateCoveringFont().Object;

        // A new role face must re-render every pooled title; stale entries
        // would keep the previous face's render target.
        Assert.Empty(GetBarCache(display));
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenEntryReused_ShouldNotRescanTitleCoverage()
    {
        // The display face is resolved once per cache entry: a stable title is
        // not rescanned on every update pass.
        var display = new SongListDisplay();
        var titleFont = CreateCoveringFont();
        display.BarTitleFont = titleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);
        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        titleFont.Verify(f => f.SupportsCharacter('S'), Times.Once);
    }

    // HPA-736 merge review: the shared song-title family face is the middle
    // tier — a title the themed role cannot cover still keeps the song-title
    // look through SongTitleFont before falling back to the shared UI font.

    [Fact]
    public void GetOrCreateBarInfo_WhenBarTitleCannotCoverButSongTitleCan_ShouldStoreSongTitleFace()
    {
        var display = new SongListDisplay();
        var barTitleFont = new Mock<IFont>();
        barTitleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        var songTitleFont = CreateCoveringFont();
        display.BarTitleFont = barTitleFont.Object;
        display.SongTitleFont = songTitleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(barInfo);
        Assert.Same(songTitleFont.Object, barInfo!.TitleFace);
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenNoPreferredFaceCovers_ShouldStoreNullTitleFace()
    {
        var display = new SongListDisplay();
        var barTitleFont = new Mock<IFont>();
        barTitleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        var songTitleFont = new Mock<IFont>();
        songTitleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        display.BarTitleFont = barTitleFont.Object;
        display.SongTitleFont = songTitleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        Assert.NotNull(barInfo);
        Assert.Null(barInfo!.TitleFace);
    }

    [Fact]
    public void SongTitleFont_WhenReassigned_ShouldReleaseBarCache()
    {
        var display = new SongListDisplay();
        var node = new SongListNode { Type = NodeType.Box, Title = "Folder" };
        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);
        Assert.Single(GetBarCache(display));

        display.SongTitleFont = CreateCoveringFont().Object;

        // The family face participates in the cached title-face choice, so a
        // swap must re-render every pooled title like a role-font change.
        Assert.Empty(GetBarCache(display));
    }

    [Fact]
    public void ThemedFontSetters_WhenReassigned_ShouldDropStaleCoverageEntries()
    {
        var display = new SongListDisplay();
        display.BarTitleFont = CreateCoveringFont().Object;

        InvokePrivate<IFont?>(display, "ResolveBarTitleFace", "Song");
        Assert.NotEmpty(GetCoverageResults(display));
        display.BarTitleFont = CreateCoveringFont().Object;
        Assert.Empty(GetCoverageResults(display));

        InvokePrivate<IFont?>(display, "ResolveBarTitleFace", "Song");
        Assert.NotEmpty(GetCoverageResults(display));
        display.ArtistFont = CreateCoveringFont().Object;
        Assert.Empty(GetCoverageResults(display));

        InvokePrivate<IFont?>(display, "ResolveBarTitleFace", "Song");
        Assert.NotEmpty(GetCoverageResults(display));
        display.SongTitleFont = CreateCoveringFont().Object;
        Assert.Empty(GetCoverageResults(display));
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenPooledRenderFailsOnThemedFace_ShouldReturnTargetToPool()
    {
        // The pooled title path with a selected role face: the render attempt
        // still happens once, a failed render keeps the entry on the direct
        // fallback, and the rented target goes back to the pool.
        var display = new SongListDisplay();
        var titleFont = CreateCoveringFont();
        display.BarTitleFont = titleFont.Object;
        SetField(display, "_font", RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont)));
        SetField(display, "_barRenderer", RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer)));
        var target = new Mock<ITexture>();
        target.Setup(x => x.Texture).Returns((RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D)));
        var pool = GetField<Stack<ITexture>>(display, "_titleTargetPool");
        pool.Push(target.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        var barInfo = InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, true);

        Assert.NotNull(barInfo);
        Assert.True(barInfo!.TitleRenderAttempted);
        Assert.Null(barInfo.TitleTexture);
        Assert.Same(titleFont.Object, barInfo.TitleFace);
        Assert.Contains(target.Object, pool);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenManagedFontOnly_ShouldDrawBookmarkGlyphThroughManagedFace()
    {
        // Managed-font mode (_font == null, only _managedFont set) with a live
        // themed title face covering the title: the U+2605 bookmark glyph
        // must still draw through the managed fallback exactly once and never
        // through the themed face — the star exists only in the CJK fallback's
        // baked coverage, so routing it through a role face would substitute
        // the default glyph there.
        var managedFont = CreateManagedFont();
        var titleFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            BarTitleFont = titleFont.Object
        };
        Assert.Null(GetField<SpriteFont?>(display, "_font"));
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX", IsBookmarked = true },
            Scores = new SongScore?[5]
        };
        // Populate the bar cache so the themed TitleFace is genuinely live for
        // this bar's title — the competing face really is on the draw path.
        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        // The themed face drew the title, proving it was live for this bar.
        titleFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(),
            "Song", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
        // The bookmark glyph went through the managed fallback exactly once...
        managedFont.Verify(x => x.DrawString(
            It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(),
            SongBookmarkIndicator.Glyph,
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
        managedFont.Verify(x => x.DrawString(
            It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(),
            SongBookmarkIndicator.Glyph,
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
        // ...and never through the themed face (either DrawString overload).
        titleFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(),
            SongBookmarkIndicator.Glyph,
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        titleFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(),
            SongBookmarkIndicator.Glyph,
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    // HPA-736 fix: the cached per-entry face drives every direct render path
    // (basic mode reads the same TitleFace the pooled renderer would use),
    // and the artist caption's per-frame coverage check is memoized per
    // (font, text) so a stable name is not rescanned every frame.

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenTitleFaceCached_ShouldDrawTitleOnRoleFace()
    {
        var managedFont = CreateManagedFont();
        var titleFont = CreateCoveringFont();
        var display = new SongListDisplay { ManagedFont = managedFont.Object };
        display.BarTitleFont = titleFont.Object;
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        // Populate the bar cache the way Update does; the basic path reads
        // the same TitleFace the pooled renderer would have used.
        InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", node, false);
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        titleFont.Verify(x => x.DrawString(null!, "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
        managedFont.Verify(x => x.DrawString(null!, "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenArtistFontCannotCover_ShouldKeepManagedFace()
    {
        var managedFont = CreateManagedFont();
        var artistFont = new Mock<IFont>();
        artistFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            ArtistFont = artistFont.Object
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        // The uncovered name stays on the managed serif face; the themed
        // artist face never drew it.
        managedFont.Verify(x => x.DrawString(null!, "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenArtistCannotCoverButSongTitleCan_ShouldDrawOnSongTitleFace()
    {
        // Artist names follow the same three-tier chain as bar titles: the
        // themed role, then the shared song-title family face, then the
        // CJK-capable managed font — never '*' glyphs from a partial face.
        var managedFont = CreateManagedFont();
        var artistFont = new Mock<IFont>();
        artistFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        var songTitleFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            ArtistFont = artistFont.Object,
            SongTitleFont = songTitleFont.Object
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        managedFont.Verify(x => x.DrawString(null!, "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenArtistFontCovers_ShouldDrawOnRoleFace()
    {
        var managedFont = CreateManagedFont();
        var artistFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            ArtistFont = artistFont.Object
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        managedFont.Verify(x => x.DrawString(null!, "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawArtistNameWithManagedFont_WhenDrawnTwice_ShouldNotRescanCoverage()
    {
        // The per-frame coverage scan is memoized: two draws of the same
        // (font, text) pair probe SupportsCharacter once.
        var managedFont = CreateManagedFont();
        var artistFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            ArtistFont = artistFont.Object
        };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);
        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        artistFont.Verify(f => f.SupportsCharacter('A'), Times.Once);
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Exactly(2));
    }

    // HPA-736 merge review: the basic render path's cache-miss branch and the
    // comment bar must run the same coverage selection as the cached paths —
    // the shared song-title family face before the CJK-capable UI font.

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenTitleNotCached_ShouldResolveSongTitleFace()
    {
        // No GetOrCreateBarInfo: the bar cache has no entry, so the draw must
        // resolve the covering face per string instead of dropping straight
        // to the managed UI font.
        var managedFont = CreateManagedFont();
        var songTitleFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            SongTitleFont = songTitleFont.Object
        };
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
        managedFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenNoSharedFonts_ShouldDrawTitleOnTitleFace()
    {
        // HPA-736 merge review: when both shared UI fonts failed to load but a
        // covering title face exists, the basic path must draw the title on
        // that face instead of only the placeholder rectangle.
        var titleFont = CreateCoveringFont();
        var display = new SongListDisplay { SongTitleFont = titleFont.Object };
        Assert.Null(GetField<SpriteFont?>(display, "_font"));
        Assert.Null(GetField<IFont?>(display, "_managedFont"));
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        titleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenNoSharedFonts_ShouldDrawArtistOnCoveringFace()
    {
        // HPA-736 merge review: with both shared UI fonts missing, the
        // selected song's artist still draws through its own covering face —
        // the artist role face first, then the song-title family face.
        var artistFont = CreateCoveringFont();
        var songTitleFont = CreateCoveringFont();
        var display = new SongListDisplay
        {
            ArtistFont = artistFont.Object,
            SongTitleFont = songTitleFont.Object
        };
        Assert.Null(GetField<SpriteFont?>(display, "_font"));
        Assert.Null(GetField<IFont?>(display, "_managedFont"));
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        // The title resolves through the song-title family face (no bar-title
        // role face is set)...
        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
        // ...and the artist through the preferred artist role face.
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenTitleUncoverable_ShouldStillDrawArtist()
    {
        // HPA-736 merge review: artist visibility must not depend on title-face
        // resolvability. No shared UI fonts, an ASCII-only song-title face that
        // cannot cover the title's CJK character (titleFont resolves null, the
        // title takes the rectangle fallback), yet the artist role face covers
        // the name — the artist must still draw and nothing may crash.
        var artistFont = CreateCoveringFont();
        var songTitleFont = new Mock<IFont>();
        songTitleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>()))
            .Returns((char c) => c >= ' ' && c <= '~');
        var display = new SongListDisplay
        {
            ArtistFont = artistFont.Object,
            SongTitleFont = songTitleFont.Object
        };
        Assert.Null(GetField<SpriteFont?>(display, "_font"));
        Assert.Null(GetField<IFont?>(display, "_managedFont"));
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "两",
            DatabaseSong = new SongEntity { Artist = "APEX" }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        // The artist draws on its covering role face...
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "APEX",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        // ...while the uncoverable title draws nothing on either face.
        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
        songTitleFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void ResolveCommentFace_WhenSongTitleFontCovers_ShouldReturnIt()
    {
        var songTitleFont = CreateCoveringFont();
        var display = new SongListDisplay { SongTitleFont = songTitleFont.Object };

        var face = InvokePrivate<IFont?>(display, "ResolveCommentFace", "a comment");

        Assert.Same(songTitleFont.Object, face);
    }

    [Fact]
    public void ResolveCommentFace_WhenSongTitleFontCannotCover_ShouldReturnNull()
    {
        var songTitleFont = new Mock<IFont>();
        songTitleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        var display = new SongListDisplay { SongTitleFont = songTitleFont.Object };

        var face = InvokePrivate<IFont?>(display, "ResolveCommentFace", "a comment");

        Assert.Null(face);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void DrawBasicSongItemWithPerspective_BookmarkGlyph_ShouldDrawOnManagedSerifFace(bool bookmarked, int expectedDraws)
    {
        // The star glyph (U+2605) exists only in the Noto faces, so the
        // bookmark overlay always draws on the managed serif — never on a
        // themed role face.
        var managedFont = CreateManagedFont();
        var display = new SongListDisplay { ManagedFont = managedFont.Object };
        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = "Song",
            DatabaseSong = new SongEntity { Artist = "APEX", IsBookmarked = bookmarked }
        };
        var skin = CreateTexture();
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(665, 269, 510, 48), true, true, 0, 1f, 1f);

        managedFont.Verify(x => x.DrawString(null!, SongBookmarkIndicator.Glyph,
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Exactly(expectedDraws));
    }

    [Fact]
    public void GetSkinBarTexture_ShouldUseFallbackTexturesPerBarType()
    {
        var display = new SongListDisplay();
        var score = new Mock<ITexture>().Object;
        var selected = new Mock<ITexture>().Object;
        var box = new Mock<ITexture>().Object;

        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", score);
        SetField(display, "_barScoreSelectedTexture", selected);
        SetField(display, "_barBoxTexture", box);
        SetField(display, "_barBoxSelectedTexture", null);
        SetField(display, "_barOtherTexture", null);
        SetField(display, "_barOtherSelectedTexture", null);

        Assert.Same(selected, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Score, true));
        Assert.Same(score, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Score, false));
        Assert.Same(selected, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Box, true));
        Assert.Same(box, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Box, false));
        Assert.Same(selected, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Other, true));
        Assert.Same(score, InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Other, false));
    }

    [Fact]
    public void PropertySetters_ShouldUpdateStateWithoutRenderer()
    {
        var display = new SongListDisplay();

        display.Font = null;
        Assert.Null(display.Font);

        display.WhitePixel = null;
        Assert.Null(display.WhitePixel);

        var managedFont = new Mock<IFont>();
        managedFont.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);

        display.ManagedFont = managedFont.Object;
        Assert.Same(managedFont.Object, display.ManagedFont);
        Assert.Null(display.Font);

        display.ManagedFont = null;
        Assert.Null(display.ManagedFont);
        Assert.Null(display.Font);
    }

    [Fact]
    public void FontSetter_WhenManagedFontExists_ShouldNotClearManagedFont()
    {
        var display = new SongListDisplay();
        var managedFont = new Mock<IFont>();
        managedFont.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);
        display.ManagedFont = managedFont.Object;

        display.Font = null;

        Assert.Same(managedFont.Object, display.ManagedFont);
        Assert.Null(display.Font);
    }

    [Fact]
    public void SetResourceManager_WhenCommentBarMissing_ShouldLoadCommentBarTexture()
    {
        var display = new SongListDisplay();
        var resourceManager = new Mock<IResourceManager>();
        var commentTexture = new Mock<ITexture>().Object;

        resourceManager.Setup(x => x.TryLoadTexture(TexturePath.CommentBar, out commentTexture)).Returns(true);

        display.SetResourceManager(resourceManager.Object);

        Assert.Same(commentTexture, GetField<ITexture?>(display, "_commentBarTexture"));
        resourceManager.Verify(x => x.TryLoadTexture(TexturePath.CommentBar, out It.Ref<ITexture>.IsAny), Times.Once);
    }

    [Fact]
    public void SetResourceManager_WhenCommentBarAlreadyLoaded_ShouldNotReload()
    {
        var display = new SongListDisplay();
        var existing = new Mock<ITexture>().Object;
        var resourceManager = new Mock<IResourceManager>();

        SetField(display, "_commentBarTexture", existing);

        display.SetResourceManager(resourceManager.Object);

        resourceManager.Verify(x => x.LoadTexture(It.IsAny<string>()), Times.Never);
        resourceManager.Verify(x => x.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny), Times.Never);
        Assert.Same(existing, GetField<ITexture?>(display, "_commentBarTexture"));
    }

    [Fact]
    public void SetResourceManager_WhenCommentBarLoadThrows_ShouldKeepTextureNull()
    {
        var display = new SongListDisplay();
        var resourceManager = new Mock<IResourceManager>();
        resourceManager.Setup(x => x.TryLoadTexture(TexturePath.CommentBar, out It.Ref<ITexture>.IsAny)).Throws(new Exception("load-failed"));

        var ex = Record.Exception(() => display.SetResourceManager(resourceManager.Object));

        Assert.Null(ex);
        Assert.Null(GetField<ITexture?>(display, "_commentBarTexture"));
    }

    [Fact]
    public void SetEnhancedRendering_ShouldToggleInternalFlag()
    {
        var display = new SongListDisplay();

        display.SetEnhancedRendering(false);
        Assert.False(GetField<bool>(display, "_useEnhancedRendering"));

        display.SetEnhancedRendering(true);
        Assert.True(GetField<bool>(display, "_useEnhancedRendering"));
    }

    [Fact]
    public void InitializeEnhancedRendering_WhenRenderTargetIsNull_ShouldDisableBarRenderer()
    {
        var display = new SongListDisplay();

        var ex = Record.Exception(() => display.InitializeEnhancedRendering(null, null, null));

        Assert.Null(ex);
        Assert.Null(GetField<SongBarRenderer?>(display, "_barRenderer"));
    }

    [Fact]
    public void InitializeEnhancedRendering_WhenSongBarRendererThrows_ShouldClearDisposedBarRendererAndReleaseWhitePixel()
    {
        var display = new SongListDisplay();
        var previousRenderer = (SongBarRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer));
        SetField(display, "_barRenderer", previousRenderer);
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        GC.SuppressFinalize(graphicsDevice);
        var renderTarget = (RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D));
        GC.SuppressFinalize(renderTarget);
        var whitePixelResource = new Mock<ITexture>();
        var resourceManager = new Mock<IResourceManager>();
        resourceManager.Setup(m => m.CreateTextureFromColor(Color.White)).Returns(whitePixelResource.Object);

        Assert.Throws<ArgumentNullException>(() => display.InitializeEnhancedRendering(graphicsDevice, resourceManager.Object, renderTarget));

        Assert.True(GetField<bool>(previousRenderer, "_disposed"));
        Assert.Null(GetField<SongBarRenderer?>(display, "_barRenderer"));
        whitePixelResource.Verify(r => r.RemoveReference(), Times.Once);
    }

    [Fact]
    public void Update_WhenActive_ShouldAnimateScrollAndTolerateMissingRenderer()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(3)
        };

        SetField(display, "_currentScrollCounter", 0);
        SetField(display, "_targetScrollCounter", 200);
        display.Activate();

        display.Update(1.0 / 60.0);

        Assert.InRange(GetField<int>(display, "_currentScrollCounter"), 1, 200);
    }

    [Fact]
    public void RefreshDisplay_ShouldReleaseBarsAndReturnTitlesToPool()
    {
        var display = new SongListDisplay();
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        var title = new Mock<ITexture>();
        var preview = new Mock<ITexture>();
        var lamp = new Mock<ITexture>();
        GetBarCache(display)[node] = new SongBarInfo
        {
            SongNode = node,
            TitleTexture = title.Object,
            PreviewImage = preview.Object,
            ClearLamp = lamp.Object
        };
        GetField<HashSet<string>>(display, "_failedPreviewImageReferences").Add("broken\0preview");

        display.RefreshDisplay();

        Assert.Empty(GetBarCache(display));
        Assert.Empty(GetField<HashSet<string>>(display, "_failedPreviewImageReferences"));
        // The bar owned the jacket; the title target is pooled and the lamp belongs
        // to the renderer, so neither is released.
        preview.Verify(x => x.RemoveReference(), Times.Once);
        title.Verify(x => x.RemoveReference(), Times.Never);
        lamp.Verify(x => x.RemoveReference(), Times.Never);
        Assert.Contains(title.Object, GetField<Stack<ITexture>>(display, "_titleTargetPool"));
    }

    [Fact]
    public void LoadSkinBarTextures_WhenAllTexturesLoad_ShouldAssignTexturesAndEnableFlag()
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>();

        var score = new Mock<ITexture>().Object;
        var scoreSel = new Mock<ITexture>().Object;
        var box = new Mock<ITexture>().Object;
        var boxSel = new Mock<ITexture>().Object;
        var other = new Mock<ITexture>().Object;
        var otherSel = new Mock<ITexture>().Object;

        rm.Setup(x => x.ResourceExists(TexturePath.BarScore)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarScoreSelected)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarBox)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarBoxSelected)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarOther)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarOtherSelected)).Returns(true);

        rm.Setup(x => x.LoadTexture(TexturePath.BarScore)).Returns(score);
        rm.Setup(x => x.LoadTexture(TexturePath.BarScoreSelected)).Returns(scoreSel);
        rm.Setup(x => x.LoadTexture(TexturePath.BarBox)).Returns(box);
        rm.Setup(x => x.LoadTexture(TexturePath.BarBoxSelected)).Returns(boxSel);
        rm.Setup(x => x.LoadTexture(TexturePath.BarOther)).Returns(other);
        rm.Setup(x => x.LoadTexture(TexturePath.BarOtherSelected)).Returns(otherSel);

        SetField(display, "_resourceManager", rm.Object);

        InvokePrivate<object?>(display, "LoadSkinBarTextures");

        Assert.True(GetField<bool>(display, "_skinBarTexturesLoaded"));
        Assert.Same(score, GetField<ITexture?>(display, "_barScoreTexture"));
        Assert.Same(scoreSel, GetField<ITexture?>(display, "_barScoreSelectedTexture"));
        Assert.Same(box, GetField<ITexture?>(display, "_barBoxTexture"));
        Assert.Same(boxSel, GetField<ITexture?>(display, "_barBoxSelectedTexture"));
        Assert.Same(other, GetField<ITexture?>(display, "_barOtherTexture"));
        Assert.Same(otherSel, GetField<ITexture?>(display, "_barOtherSelectedTexture"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadSkinBarTextures_ShouldLoadDefaultPreviewOnlyWhenAssetExists(bool exists)
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>();
        var preview = CreateTexture(400, 400);
        rm.Setup(x => x.ResourceExists(TexturePath.ResultDefaultPreview)).Returns(exists);
        rm.Setup(x => x.LoadTexture(TexturePath.ResultDefaultPreview)).Returns(preview.Object);
        SetField(display, "_resourceManager", rm.Object);

        InvokePrivate<object?>(display, "LoadSkinBarTextures");

        Assert.Same(exists ? preview.Object : null, GetField<ITexture?>(display, "_defaultBarPreview"));
        rm.Verify(x => x.LoadTexture(TexturePath.ResultDefaultPreview), exists ? Times.Once() : Times.Never());
        display.Dispose();
        preview.Verify(x => x.RemoveReference(), exists ? Times.Once() : Times.Never());
        preview.Verify(x => x.Dispose(), Times.Never);
    }

    [Fact]
    public void DefaultBarPreview_WhenRefreshingAndReinitializing_ShouldReleaseOnlyAtReinitialization()
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>();
        var preview = CreateTexture(400, 400);
        rm.Setup(x => x.ResourceExists(TexturePath.ResultDefaultPreview)).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.ResultDefaultPreview)).Returns(preview.Object);
        SetField(display, "_resourceManager", rm.Object);
        InvokePrivate<object?>(display, "LoadSkinBarTextures");

        display.RefreshDisplay();
        preview.Verify(x => x.RemoveReference(), Times.Never);
        display.InitializeEnhancedRendering(null, rm.Object, null);
        display.Dispose();

        preview.Verify(x => x.RemoveReference(), Times.Exactly(2));
        preview.Verify(x => x.AddReference(), Times.Never);
        preview.Verify(x => x.Dispose(), Times.Never);
        rm.Verify(x => x.LoadTexture(TexturePath.ResultDefaultPreview), Times.Exactly(2));
    }

    [Theory]
    [InlineData(true, BarType.Score, false, true)]
    [InlineData(false, BarType.Score, false, true)]
    [InlineData(true, BarType.Score, true, false)]
    [InlineData(false, BarType.Score, true, false)]
    [InlineData(true, BarType.Box, false, false)]
    [InlineData(false, BarType.Other, false, false)]
    public void DrawBarInfoWithPerspective_ShouldPreferRealPreviewAndUseDefaultOnlyForScores(
        bool selected, BarType barType, bool hasPreview, bool usesDefault)
    {
        var display = new SongListDisplay();
        var fallback = CreateTexture(400, 400);
        var realPreview = CreateTexture();
        var rm = new Mock<IResourceManager>(MockBehavior.Strict);
        SetField(display, "_resourceManager", rm.Object);
        SetField(display, "_defaultBarPreview", fallback.Object);
        var barInfo = new SongBarInfo
        {
            SongNode = new SongListNode { Type = NodeType.Score },
            BarType = barType,
            PreviewImage = hasPreview ? realPreview.Object : null
        };
        var bounds = selected ? new Rectangle(665, 269, 510, 48) : new Rectangle(673, 100, 510, 48);
        var slot = selected ? new Rectangle(672, 266, 44, 44) : new Rectangle(704, 102, 44, 44);

        InvokePrivate<object?>(display, "DrawBarInfoWithPerspective", null!, barInfo, bounds, selected, selected, 1f, 0.5f);

        fallback.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f, 0f, Vector2.Zero, SpriteEffects.None, 0f), usesDefault ? Times.Once() : Times.Never());
        realPreview.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f, 0f, Vector2.Zero, SpriteEffects.None, 0f), hasPreview ? Times.Once() : Times.Never());
        Assert.Same(hasPreview ? realPreview.Object : null, barInfo.PreviewImage);
        fallback.Verify(x => x.AddReference(), Times.Never);
        fallback.Verify(x => x.RemoveReference(), Times.Never);
        rm.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, NodeType.Score, true, true)]
    [InlineData(false, NodeType.Score, true, true)]
    [InlineData(true, NodeType.Box, true, false)]
    [InlineData(false, NodeType.Random, true, false)]
    [InlineData(false, NodeType.BackBox, true, false)]
    [InlineData(true, NodeType.Score, false, false)]
    public void DrawBasicSongItemWithPerspective_ShouldUseDefaultOnlyForSkinScoreBars(
        bool selected, NodeType nodeType, bool hasSkin, bool usesDefault)
    {
        var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object };
        var fallback = CreateTexture(400, 400);
        var skin = CreateTexture();
        SetField(display, "_defaultBarPreview", fallback.Object);
        SetField(display, "_skinBarTexturesLoaded", hasSkin);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var bounds = selected ? new Rectangle(665, 269, 510, 48) : new Rectangle(673, 100, 510, 48);
        var slot = selected ? new Rectangle(672, 266, 44, 44) : new Rectangle(704, 102, 44, 44);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            new SongListNode { Type = nodeType }, bounds, selected, selected, 0, 1f, 0.5f);

        fallback.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f, 0f, Vector2.Zero, SpriteEffects.None, 0f), usesDefault ? Times.Once() : Times.Never());
    }

    [Theory]
    [InlineData(true, 1f)]
    [InlineData(false, 1f)]
    [InlineData(false, 0.8f)]
    public void DrawBasicSongItemWithPerspective_ShouldKeepTitleClearOfThumbnail(bool selected, float scale)
    {
        var font = CreateManagedFont();
        var display = new SongListDisplay { ManagedFont = font.Object };
        var preview = CreateTexture(400, 400);
        var skin = CreateTexture();
        Rectangle thumbnail = default;
        Vector2 title = default;
        preview.Setup(x => x.Draw(null!, It.IsAny<Rectangle>(), null, It.IsAny<Color>(),
                0f, Vector2.Zero, SpriteEffects.None, 0f))
            .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                (_, bounds, _, _, _, _, _, _) => thumbnail = bounds);
        font.Setup(x => x.DrawString(null!, "Song", It.IsAny<Vector2>(), It.IsAny<Color>()))
            .Callback<SpriteBatch, string, Vector2, Color>((_, _, position, _) => title = position);
        SetField(display, "_defaultBarPreview", preview.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            new SongListNode { Type = NodeType.Score, Title = "Song" },
            new Rectangle(665, 269, 510, 48), selected, selected, 0, scale, 1f);

        Assert.Equal(44, thumbnail.Width);
        Assert.True(title.X >= thumbnail.Right, $"Title X={title.X} overlaps thumbnail {thumbnail}");
        Assert.Equal(selected ? 720f : 743f, title.X);
    }

    // HPA-736 round 7: the basic draw path bypassed the pooled/enhanced
    // screen-edge budget, so an over-wide title face ran off the 1280px
    // edge. Both managed branches now squeeze X through the scaled
    // overload at the bar's actual title origin while Y stays untouched.

    [Theory]
    [InlineData(709, false, false, 787f)] // CX Neon unselected bar + preview offset 78
    [InlineData(701, true, true, 756f)]   // CX Neon selected bar + preview offset 55
    public void DrawBasicSongItemWithPerspective_WhenManagedTitleExceedsBudget_ShouldCompressXOnly(
        int barX, bool isSelected, bool isCenter, float titleLeftX)
    {
        var managedFont = new Mock<IFont>();
        managedFont.SetupGet(f => f.SpriteFont).Returns((SpriteFont?)null);
        managedFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(700f, 16f));
        var display = new SongListDisplay { ManagedFont = managedFont.Object };
        var preview = CreateTexture(400, 400);
        var skin = CreateTexture();
        SetField(display, "_defaultBarPreview", preview.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        var bounds = new Rectangle(barX, isCenter ? 269 : 100, 510, 48);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, bounds, isSelected, isCenter, 0, 1f, 1f);

        var budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(titleLeftX);
        var expectedCompressX = budget / 700f;
        managedFont.Verify(x => x.DrawString(
            null!, "Song",
            It.Is<Vector2>(p => Math.Abs(p.X - titleLeftX) < 0.01f),
            It.IsAny<Color>(),
            0f, Vector2.Zero,
            It.Is<Vector2>(s => Math.Abs(s.X - expectedCompressX) < 0.001f && s.Y == 1f),
            SpriteEffects.None, 0f), Times.Once);
        managedFont.Verify(x => x.DrawString(null!, "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenOnlyTitleFaceAvailable_ShouldCompressOnThatFace()
    {
        // Both shared UI fonts failed to load: the covering title face alone
        // still owes the screen-edge budget its squeeze.
        var titleFont = new Mock<IFont>();
        titleFont.SetupGet(f => f.SpriteFont).Returns((SpriteFont?)null);
        titleFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
        titleFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(700f, 16f));
        var display = new SongListDisplay { BarTitleFont = titleFont.Object };
        var preview = CreateTexture(400, 400);
        var skin = CreateTexture();
        SetField(display, "_defaultBarPreview", preview.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(709, 100, 510, 48), false, false, 0, 1f, 1f);

        var budget = SongSelectionUILayout.SongBars.TitleWidthBudgetToScreenEdge(787f);
        titleFont.Verify(x => x.DrawString(
            null!, "Song",
            It.Is<Vector2>(p => Math.Abs(p.X - 787f) < 0.01f),
            It.IsAny<Color>(),
            0f, Vector2.Zero,
            It.Is<Vector2>(s => Math.Abs(s.X - budget / 700f) < 0.001f && s.Y == 1f),
            SpriteEffects.None, 0f), Times.Once);
        titleFont.Verify(x => x.DrawString(null!, "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenManagedTitleFitsBudget_ShouldKeepPlainDraw()
    {
        var managedFont = new Mock<IFont>();
        managedFont.SetupGet(f => f.SpriteFont).Returns((SpriteFont?)null);
        managedFont.Setup(f => f.MeasureString(It.IsAny<string>())).Returns(new Vector2(300f, 16f));
        var display = new SongListDisplay { ManagedFont = managedFont.Object };
        var preview = CreateTexture(400, 400);
        var skin = CreateTexture();
        SetField(display, "_defaultBarPreview", preview.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, new Rectangle(709, 100, 510, 48), false, false, 0, 1f, 1f);

        // 300px fits the 488px budget at the 787 origin: the plain 4-arg draw
        // stays, exactly as before the budget existed on this path.
        managedFont.Verify(x => x.DrawString(null!, "Song",
            It.Is<Vector2>(p => Math.Abs(p.X - 787f) < 0.01f),
            It.IsAny<Color>()), Times.Once);
        managedFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "Song",
            It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(),
            It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenPreviewNotYetGenerated_ShouldKeepDefaultWithoutLoading()
    {
        // Preview file work belongs to the Update-phase texture queue; Draw
        // must never touch the resource manager, even when a chart advertises
        // a jacket that has not been generated yet.
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var previewPath = Path.GetFullPath(Path.Combine(dir, "jacket.png"));
            File.WriteAllBytes(previewPath, new byte[16]);

            var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object };
            var fallback = CreateTexture(400, 400);
            var skin = CreateTexture();
            var rm = new Mock<IResourceManager>(MockBehavior.Strict);
            SetField(display, "_resourceManager", rm.Object);
            SetField(display, "_defaultBarPreview", fallback.Object);
            SetField(display, "_skinBarTexturesLoaded", true);
            SetField(display, "_barScoreTexture", skin.Object);
            SetField(display, "_barScoreSelectedTexture", skin.Object);
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseChart = new SongChart
                {
                    FilePath = Path.Combine(dir, "song.dtx"),
                    PreviewImage = "jacket.png"
                }
            };
            var bounds = new Rectangle(665, 269, 510, 48);
            var slot = new Rectangle(672, 266, 44, 44);

            InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
                node, bounds, true, true, 0, 1f, 0.5f);
            InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
                node, bounds, true, true, 0, 1f, 0.5f);

            fallback.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f,
                0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Exactly(2));
            rm.VerifyNoOtherCalls();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenNodeHasNoChart_ShouldKeepDefaultPreview()
    {
        var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object };
        var fallback = CreateTexture(400, 400);
        var skin = CreateTexture();
        var rm = new Mock<IResourceManager>(MockBehavior.Strict);
        SetField(display, "_resourceManager", rm.Object);
        SetField(display, "_defaultBarPreview", fallback.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var bounds = new Rectangle(665, 269, 510, 48);
        var slot = new Rectangle(672, 266, 44, 44);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            new SongListNode { Type = NodeType.Score, Title = "Song" },
            bounds, true, true, 0, 1f, 0.5f);

        fallback.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f,
            0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
        rm.VerifyNoOtherCalls();
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenPreviewFileMissing_ShouldKeepDefaultPreview()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object };
            var fallback = CreateTexture(400, 400);
            var skin = CreateTexture();
            var rm = new Mock<IResourceManager>(MockBehavior.Strict);
            SetField(display, "_resourceManager", rm.Object);
            SetField(display, "_defaultBarPreview", fallback.Object);
            SetField(display, "_skinBarTexturesLoaded", true);
            SetField(display, "_barScoreTexture", skin.Object);
            SetField(display, "_barScoreSelectedTexture", skin.Object);
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseChart = new SongChart
                {
                    FilePath = Path.Combine(dir, "song.dtx"),
                    PreviewImage = "absent.png"
                }
            };
            var bounds = new Rectangle(665, 269, 510, 48);
            var slot = new Rectangle(672, 266, 44, 44);

            InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
                node, bounds, true, true, 0, 1f, 0.5f);

            fallback.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f,
                0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
            rm.Verify(x => x.LoadTexture(It.IsAny<string>()), Times.Never);
            rm.VerifyNoOtherCalls();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenBarInfoHoldsPreview_ShouldReuseCachedTexture()
    {
        var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object };
        var fallback = CreateTexture(400, 400);
        var barPreview = CreateTexture();
        var skin = CreateTexture();
        var rm = new Mock<IResourceManager>(MockBehavior.Strict);
        SetField(display, "_resourceManager", rm.Object);
        SetField(display, "_defaultBarPreview", fallback.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        GetBarCache(display)[node] = new SongBarInfo { SongNode = node, PreviewImage = barPreview.Object };
        var bounds = new Rectangle(665, 269, 510, 48);
        var slot = new Rectangle(672, 266, 44, 44);

        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, bounds, true, true, 0, 1f, 0.5f);

        barPreview.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f,
            0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
        fallback.Verify(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), null,
            It.IsAny<Color>(), 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Never);
        rm.VerifyNoOtherCalls();
    }

    [Fact]
    public void ResolveBasicScorePreview_WhenNodeNull_ShouldReturnNull()
    {
        var display = new SongListDisplay();

        Assert.Null(InvokePrivate<ITexture?>(display, "ResolveBasicScorePreview", (SongListNode)null!));
    }

    [Fact]
    public void ResolveBasicScorePreview_WhenJacketCached_ShouldServeItWithoutLoading()
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>(MockBehavior.Strict);
        var cached = CreateTexture();
        SetField(display, "_resourceManager", rm.Object);
        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        GetBarCache(display)[node] = new SongBarInfo { SongNode = node, PreviewImage = cached.Object };

        var result = InvokePrivate<ITexture?>(display, "ResolveBasicScorePreview", node);

        Assert.Same(cached.Object, result);
        rm.VerifyNoOtherCalls();
    }




    [Fact]
    public async Task UpdateBarCache_WhenChartPictureLookupBlocks_ShouldReturnBeforeTheLookupIsReleased()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-row-blocking-lookup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var picture = Path.Combine(root, "jacket.png");
            File.WriteAllBytes(picture, Array.Empty<byte>());
            var scope = new StageBackgroundWorkScope();
            var loader = new StageAssetLoader(() => scope, () => null, NullLogger.Instance);
            var display = new SongListDisplay { AssetLoader = loader };
            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var releaseLookup = new ManualResetEventSlim(false);
            display.PreviewImageFileExists = path =>
            {
                lookupStarted.TrySetResult();
                releaseLookup.Wait(TimeSpan.FromSeconds(5));
                return File.Exists(path);
            };
            display.CurrentList = new List<SongListNode>
            {
                new()
                {
                    Type = NodeType.Score,
                    Title = "Song",
                    DatabaseChart = new SongChart
                    {
                        FilePath = Path.Combine(root, "1.dtx"),
                        PreviewImage = "jacket.png"
                    }
                }
            };
            display.Activate();
            try
            {
                var update = Task.Run(() => display.Update(0));
                Assert.True(
                    await Task.WhenAny(update, Task.Delay(TimeSpan.FromSeconds(5))) == update,
                    "The list update blocked on the chart-picture lookup.");
                await lookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(releaseLookup.IsSet);

                releaseLookup.Set();
                await update;
                Assert.True(SpinWait.SpinUntil(
                    () => scope.WaitForPending(TimeSpan.Zero), TimeSpan.FromSeconds(5)));
                scope.Drain();
                Assert.Contains(
                    SongBarRenderer.GetPreviewImageReference(display.CurrentList[0])!,
                    GetField<HashSet<string>>(display, "_failedPreviewImageReferences"));
            }
            finally
            {
                releaseLookup.Set();
                scope.Retire();
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void UpdateBarCache_WhenChartPictureIsParentRelative_ShouldResolveItAboveTheChartDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "dtx-row-parent-" + Guid.NewGuid().ToString("N"));
        var charts = Path.Combine(root, "song", "charts");
        Directory.CreateDirectory(charts);
        try
        {
            var cover = Path.Combine(root, "song", "cover.png");
            File.WriteAllBytes(cover, Array.Empty<byte>());
            var loader = new FakeBackgroundAssetLoader();
            var display = new SongListDisplay { AssetLoader = loader };
            display.CurrentList = new List<SongListNode>
            {
                new()
                {
                    Type = NodeType.Score,
                    Title = "Song",
                    DatabaseChart = new SongChart
                    {
                        FilePath = Path.Combine(charts, "1.dtx"),
                        PreviewImage = "../cover.png"
                    }
                }
            };

            InvokePrivate<object?>(display, "UpdateBarCache");

            var request = Assert.Single(loader.TextureRequests);
            Assert.Equal(Path.GetFullPath(cover), request.ResolvePath());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void UpdateBarCache_WhenChartPictureIsMissing_ShouldResolveToNothingAndKeepDefault()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        var songs = CreateSongsWithJackets(1);
        songs[0].DatabaseChart!.PreviewImage = "absent.png";
        display.CurrentList = songs;

        InvokePrivate<object?>(display, "UpdateBarCache");

        var request = Assert.Single(loader.TextureRequests);
        Assert.Null(request.ResolvePath());
        Assert.Null(display.GetCachedBar(songs[0])!.PreviewImage);
    }

    [Trait("Category", "LinuxCase")]
    [Fact]
    public void UpdateBarCache_WhenChartPictureCaseDiffers_ShouldAskForTheExistingFile()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        var songs = CreateSongsWithJackets(1);
        songs[0].DatabaseChart!.PreviewImage = "JACKET0.PNG";
        display.CurrentList = songs;

        InvokePrivate<object?>(display, "UpdateBarCache");

        var request = Assert.Single(loader.TextureRequests);
        var path = request.ResolvePath();
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void UpdateBarCache_WhenPreviewPathHasInvalidChars_ShouldSkipThatJacketWithoutThrowing()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        var songs = CreateSongsWithJackets(2);
        songs[0].DatabaseChart!.PreviewImage = "bad\0jacket.png";
        display.CurrentList = songs;

        InvokePrivate<object?>(display, "UpdateBarCache");

        var request = Assert.Single(loader.TextureRequests);
        Assert.EndsWith("jacket1.png", request.ResolvePath());
    }

    [Fact]
    public void ResolveBasicScorePreview_WhenNoBarInfoCached_ShouldReturnNullWithoutLoading()
    {
        // ResolveBasicScorePreview is a pure cache read — preview loading and
        // negative caching live in SongBarRenderer during Update-phase texture
        // generation, never inside Draw.
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var previewPath = Path.GetFullPath(Path.Combine(dir, "jacket.png"));
            File.WriteAllBytes(previewPath, new byte[16]);
            var display = new SongListDisplay();
            var rm = new Mock<IResourceManager>(MockBehavior.Strict);
            SetField(display, "_resourceManager", rm.Object);
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseChart = new SongChart
                {
                    FilePath = Path.Combine(dir, "song.dtx"),
                    PreviewImage = "jacket.png"
                }
            };

            Assert.Null(InvokePrivate<ITexture?>(display, "ResolveBasicScorePreview", node));
            Assert.Null(InvokePrivate<ITexture?>(display, "ResolveBasicScorePreview", node));

            rm.VerifyNoOtherCalls();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UpdateBarCache_WithALargerThumbnailSize_ShouldLoadJacketsThatLarge()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader, ThumbnailSize = 72 };
        var songs = CreateSongsWithJackets(2);
        display.CurrentList = songs;

        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.NotEmpty(loader.TextureRequests);
        Assert.All(loader.TextureRequests, request => Assert.Equal(72, request.ThumbnailSize));
        Assert.Same(songs[0], display.GetCachedBar(songs[0])!.SongNode);
        Assert.Null(display.GetCachedBar(new SongListNode { Type = NodeType.Score, Title = "Elsewhere" }));
    }

    [Fact]
    public void UpdateBarCache_WithTitleTexturesOff_ShouldNotRenderNxTitles()
    {
        var display = new SongListDisplay { RenderTitleTextures = false };
        // With both in place a title render is attempted, and remembered, unless it is off.
        SetField(display, "_barRenderer", RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer)));
        SetField(display, "_font", RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont)));
        var folder = new SongListNode { Type = NodeType.Box, Title = "Folder" };
        display.CurrentList = new List<SongListNode> { folder };

        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.False(display.GetCachedBar(folder)!.TitleRenderAttempted);
    }

    [Fact]
    public void UpdateBarCache_AtRest_ShouldLoadVisibleJacketsOffThread()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        var jacket = CreateTexture(400, 400);
        display.CurrentList = CreateSongsWithJackets(3);

        InvokePrivate<object?>(display, "UpdateBarCache");

        // One request per score bar, shrunk to the 44 px bar thumbnail, and
        // none repeated on the next pass.
        Assert.Equal(3, loader.TextureRequests.Count);
        Assert.All(loader.TextureRequests,
            r => Assert.Equal(SongSelectionUILayout.SongBars.PreviewImageSize, r.ThumbnailSize));
        InvokePrivate<object?>(display, "UpdateBarCache");
        Assert.Equal(3, loader.TextureRequests.Count);

        var request = loader.TextureRequests.Single(r => r.ResolvePath()!.EndsWith("jacket0.png"));
        Assert.True(request.Complete(jacket.Object));
        Assert.Same(jacket.Object,
            InvokePrivate<ITexture?>(display, "ResolveBasicScorePreview", display.CurrentList[0]));
    }

    [Fact]
    public void UpdateBarCache_WhenTitleRenderFails_ShouldNotRetryEachFrameAndShouldChargeMarginBudget()
    {
        // A renderer without a font fails every title render, like a title
        // with a glyph the font lacks (HPA-736).
        var display = new SongListDisplay();
        SetField(display, "_font", RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont)));
        SetField(display, "_barRenderer", RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer)));
        var target = new Mock<ITexture>();
        target.Setup(x => x.Texture).Returns((RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D)));
        GetField<Stack<ITexture>>(display, "_titleTargetPool").Push(target.Object);
        display.CurrentList = CreateSongs(60);

        // First pass: every visible bar tries once, the margin only up to its
        // per-frame budget.
        InvokePrivate<object?>(display, "UpdateBarCache");
        int visibleAndBudget = 13 + 2;
        target.VerifyGet(x => x.Texture, Times.Exactly(visibleAndBudget));

        // Idle passes try only the next margin bars, never the failed ones again.
        InvokePrivate<object?>(display, "UpdateBarCache");
        target.VerifyGet(x => x.Texture, Times.Exactly(visibleAndBudget + 2));
        Assert.Single(GetField<Stack<ITexture>>(display, "_titleTargetPool"));
    }

    private static Rectangle PooledTitleBand(int row)
    {
        int titleHeight = (int)(SongSelectionUILayout.SongBars.TitleTextureHeight
            * SongSelectionUILayout.SongBars.TitleDisplayScale);
        int top = SongListDisplay.GetBarY(row)
            + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY
            + (SongSelectionUILayout.SongBars.BarHeight
                - SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY - titleHeight) / 2;
        return new Rectangle(0, top, 0, titleHeight);
    }

    [Fact]
    public void UpdateBarCache_WithThirteenSongs_ShouldNotReRenderTheCounterSafeVisibleTitle()
    {
        // With 13 songs the margin wraps onto the visible rows: row 11 sits both in
        // view (crossing the counter) and in the margin. The margin pass must not
        // re-render its title at the unrestricted width every pass.
        var display = new SongListDisplay();
        SetField(display, "_font", RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont)));
        SetField(display, "_barRenderer", RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer)));
        SetField(display, "_itemNumbersTexture", new Mock<ITexture>().Object);
        var target = new Mock<ITexture>();
        target.Setup(x => x.Texture).Returns((RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D)));
        GetField<Stack<ITexture>>(display, "_titleTargetPool").Push(target.Object);
        var songs = CreateSongs(13);
        songs[11].Title = new string('W', 80);
        display.ShowList(songs, 5);

        var counter = SongSelectionUILayout.ItemCounter.DigitBounds(4);
        float titleLeftX = SongSelectionUILayout.SongBars.UnselectedBarX
            + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetX;
        var row11Band = PooledTitleBand(11);
        float counterWidth = SongBarRenderer.ResolveMaxTitleRenderWidth(
            SkinTheme.Empty, latest: false, titleLeftX, row11Band, counter);
        float baselineWidth = SongBarRenderer.ResolveMaxTitleRenderWidth(SkinTheme.Empty, latest: false);
        Assert.True(counterWidth < baselineWidth,
            $"row 11's band {row11Band} should cross the counter {counter}");
        Assert.Equal(
            (counter.Left - SongSelectionUILayout.ItemCounter.TitleGap
                - (titleLeftX + SongSelectionUILayout.SongBars.TextPositionX
                    * SongSelectionUILayout.SongBars.TitleDisplayScale))
                * SongSelectionUILayout.SongBars.TitleRenderScale,
            counterWidth, 3);

        InvokePrivate<object?>(display, "UpdateBarCache");
        var row11 = display.GetCachedBar(songs[11])!;
        Assert.Equal(counterWidth, row11.TitleRenderWidth, 3);
        for (int pass = 0; pass < 4; pass++)
        {
            InvokePrivate<object?>(display, "UpdateBarCache");
            Assert.Equal(counterWidth, row11.TitleRenderWidth, 3);
        }
        // Visible titles render once; the margin never re-renders them.
        target.VerifyGet(x => x.Texture, Times.Exactly(13));
    }

    [Fact]
    public void UpdateBarCache_WithNineteenHundredSongs_ShouldRenderMarginTitlesWithinBudget()
    {
        var display = new SongListDisplay();
        SetField(display, "_font", RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont)));
        SetField(display, "_barRenderer", RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer)));
        SetField(display, "_itemNumbersTexture", new Mock<ITexture>().Object);
        var target = new Mock<ITexture>();
        target.Setup(x => x.Texture).Returns((RenderTarget2D)RuntimeHelpers.GetUninitializedObject(typeof(RenderTarget2D)));
        GetField<Stack<ITexture>>(display, "_titleTargetPool").Push(target.Object);
        var songs = CreateSongs(1932);
        songs[11].Title = new string('W', 80);
        display.ShowList(songs, 5);

        InvokePrivate<object?>(display, "UpdateBarCache");
        target.VerifyGet(x => x.Texture, Times.Exactly(13 + 2));

        for (int pass = 0; pass < 5; pass++)
            InvokePrivate<object?>(display, "UpdateBarCache");
        target.VerifyGet(x => x.Texture, Times.Exactly(13 + 12));

        InvokePrivate<object?>(display, "UpdateBarCache");
        target.VerifyGet(x => x.Texture, Times.Exactly(13 + 12));
    }

    [Fact]
    public void UpdateBarCache_WhenLoaderArrivesAfterFirstUpdate_ShouldStillRequestJackets()
    {
        var display = new SongListDisplay();
        display.CurrentList = CreateSongsWithJackets(1);
        InvokePrivate<object?>(display, "UpdateBarCache");

        // A bar cached before the loader was set must not stay latched as
        // "requested" forever.
        var loader = new FakeBackgroundAssetLoader();
        display.AssetLoader = loader;
        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.Single(loader.TextureRequests);
    }

    [Fact]
    public void UpdateBarCache_WhileScrolling_ShouldRequestJacketsForBarsEnteringWindow()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        display.CurrentList = CreateSongsWithJackets(60);
        display.Activate();
        display.Update(0);

        // The window is the visible bars plus the margin: songs -11..13.
        Assert.Contains(loader.TextureRequests, r => r.ResolvePath()!.EndsWith("jacket13.png"));
        Assert.DoesNotContain(loader.TextureRequests, r => r.ResolvePath()!.EndsWith("jacket14.png"));

        display.MoveNext();
        display.MoveNext();
        display.MoveNext();
        display.Update(0.1); // past one row, still moving

        // Like NX, a bar that enters asks for its jacket without waiting for
        // the list to stop.
        Assert.True(display.IsScrolling);
        Assert.Contains(loader.TextureRequests, r => r.ResolvePath()!.EndsWith("jacket14.png"));
    }

    [Fact]
    public void UpdateBarCache_WhenBarLeavesWindow_ShouldEvictAndDropLateJacket()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        var songs = CreateSongsWithJackets(100);
        display.CurrentList = songs;
        InvokePrivate<object?>(display, "UpdateBarCache");
        var firstRequest = loader.TextureRequests.Single(r => r.ResolvePath()!.EndsWith("jacket0.png"));
        var loadedJacket = CreateTexture();
        var lateJacket = CreateTexture();
        var otherRequest = loader.TextureRequests.Single(r => r.ResolvePath()!.EndsWith("jacket1.png"));
        Assert.True(otherRequest.Complete(loadedJacket.Object));

        // Jump far enough that songs 0 and 1 leave the window.
        display.SelectedIndex = 50;
        SetField(display, "_currentScrollCounter", GetField<int>(display, "_targetScrollCounter"));
        InvokePrivate<object?>(display, "UpdateBarCache");

        var cache = GetBarCache(display);
        Assert.False(cache.ContainsKey(songs[0]));
        Assert.False(cache.ContainsKey(songs[1]));
        loadedJacket.Verify(x => x.RemoveReference(), Times.Once);
        // A decode that finishes after its bar left is not delivered.
        Assert.False(firstRequest.Complete(lateJacket.Object));
    }

    [Fact]
    public void UpdateBarCache_BuiltFolder_ShouldLoadTheJacketsOfItsFirstFourSongs()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader, FolderJacketSize = 128 };
        var songs = CreateSongsWithJackets(6);
        songs[1].DatabaseChart!.PreviewImage = null;
        var folder = CreateBuiltFolder(songs);
        display.CurrentList = new List<SongListNode> { folder };

        InvokePrivate<object?>(display, "UpdateBarCache");
        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.Equal(new[] { "jacket0.png", "jacket2.png", "jacket3.png" },
            loader.TextureRequests.Select(r => Path.GetFileName(r.ResolvePath())));
        Assert.All(loader.TextureRequests, r => Assert.Equal((128, true), (r.ThumbnailSize, r.Mipmaps)));
        var third = CreateTexture();
        Assert.True(loader.TextureRequests[1].Complete(third.Object));
        Assert.Equal(new[] { null, null, third.Object, null }, display.GetCachedBar(folder)!.FolderJackets);
    }

    [Theory]
    [InlineData(false, 128)] // an All Songs folder
    [InlineData(true, 0)] // a skin that draws no folder jackets
    public void UpdateBarCache_OtherFolder_ShouldLoadNoJackets(bool built, int size)
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader, FolderJacketSize = size };
        var folder = built
            ? CreateBuiltFolder(CreateSongsWithJackets(4))
            : new SongListNode { Type = NodeType.Box, Title = "Box", Children = CreateSongsWithJackets(4) };
        display.CurrentList = new List<SongListNode> { folder };

        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.Empty(loader.TextureRequests);
        Assert.Empty(display.GetCachedBar(folder)!.FolderJackets);
    }

    [Fact]
    public void UpdateBarCache_BuiltFolderLeavesTheWindow_ShouldReleaseItsJacketsAndDropALateOne()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader, FolderJacketSize = 128 };
        var list = CreateSongs(100);
        list[0] = CreateBuiltFolder(CreateSongsWithJackets(3));
        display.CurrentList = list;
        InvokePrivate<object?>(display, "UpdateBarCache");
        var loaded = new[] { CreateTexture(), CreateTexture() };
        Assert.True(loader.TextureRequests[0].Complete(loaded[0].Object));
        Assert.True(loader.TextureRequests[1].Complete(loaded[1].Object));

        display.SelectedIndex = 50;
        SetField(display, "_currentScrollCounter", GetField<int>(display, "_targetScrollCounter"));
        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.Null(display.GetCachedBar(list[0]));
        Assert.All(loaded, jacket => jacket.Verify(x => x.RemoveReference(), Times.Once));
        Assert.False(loader.TextureRequests[2].Complete(CreateTexture().Object));
    }

    [Fact]
    public void Dispose_WithABuiltFolder_ShouldReleaseItsJacketsOnce()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader, FolderJacketSize = 128 };
        display.CurrentList = new List<SongListNode> { CreateBuiltFolder(CreateSongsWithJackets(1)) };
        InvokePrivate<object?>(display, "UpdateBarCache");
        var jacket = CreateTexture();
        Assert.True(Assert.Single(loader.TextureRequests).Complete(jacket.Object));

        display.Dispose();

        jacket.Verify(x => x.RemoveReference(), Times.Once);
    }

    private static SongListNode CreateBuiltFolder(List<SongListNode> songs) => new()
    {
        Type = NodeType.Box,
        Title = "Signal Coast",
        Group = new SongGroupInfo(SongGroupKind.Artist, "artist:SIGNAL COAST"),
        Children = songs
    };

    [Fact]
    public void UpdateBarCache_WhileScrollingThroughLargeList_ShouldStayBounded()
    {
        var display = new SongListDisplay();
        display.CurrentList = CreateSongs(600);
        display.Activate();

        for (int step = 0; step < 300; step++)
        {
            display.MoveNext();
            display.Update(1.0 / 60.0);
            Assert.InRange(GetBarCache(display).Count, 1, SongListDisplay.MaxBarCacheEntries);
        }
    }

    [Fact]
    public void UpdateBarCache_WhenListIsSmall_ShouldCacheOnlyItsNodes()
    {
        var display = new SongListDisplay();
        display.CurrentList = CreateSongs(3);

        InvokePrivate<object?>(display, "UpdateBarCache");

        Assert.Equal(3, GetBarCache(display).Count);
    }

    [Fact]
    public void UpdateBarCache_WhenJacketDecodeFails_ShouldNotRetryUntilRefresh()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { AssetLoader = loader };
        display.CurrentList = CreateSongsWithJackets(1);

        InvokePrivate<object?>(display, "UpdateBarCache");
        var request = Assert.Single(loader.TextureRequests);
        Assert.True(request.Complete(null, cacheableFailure: true));
        Assert.Contains(
            SongBarRenderer.GetPreviewImageReference(display.CurrentList[0])!,
            GetField<HashSet<string>>(display, "_failedPreviewImageReferences"));

        // Even a fresh bar entry for the same jacket does not retry it.
        GetBarCache(display).Clear();
        InvokePrivate<object?>(display, "UpdateBarCache");
        Assert.Single(loader.TextureRequests);

        display.RefreshDisplay();
        InvokePrivate<object?>(display, "UpdateBarCache");
        Assert.Equal(2, loader.TextureRequests.Count);
    }

    [Fact]
    public void DrawBasicSongItemWithPerspective_WhenRendererUnavailable_ShouldDrawLoadedPreview()
    {
        var loader = new FakeBackgroundAssetLoader();
        var display = new SongListDisplay { ManagedFont = CreateManagedFont().Object, AssetLoader = loader };
        var jacket = CreateTexture(400, 400);
        var fallback = CreateTexture(400, 400);
        var skin = CreateTexture();
        var rm = new Mock<IResourceManager>(MockBehavior.Strict);
        // Bar title colours read the skin theme; no asset goes through the resource manager.
        rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Empty);
        SetField(display, "_resourceManager", rm.Object);
        SetField(display, "_defaultBarPreview", fallback.Object);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", skin.Object);
        SetField(display, "_barScoreSelectedTexture", skin.Object);
        display.CurrentList = CreateSongsWithJackets(1);
        var node = display.CurrentList[0];
        var bounds = new Rectangle(665, 269, 510, 48);
        var slot = new Rectangle(672, 266, 44, 44);

        InvokePrivate<object?>(display, "UpdateBarCache");
        Assert.Single(loader.TextureRequests).Complete(jacket.Object);
        InvokePrivate<object?>(display, "DrawBasicSongItemWithPerspective", null!,
            node, bounds, true, true, 0, 1f, 0.5f);

        jacket.Verify(x => x.Draw(null!, slot, null, Color.White * 0.5f,
            0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
        fallback.Verify(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), null,
            It.IsAny<Color>(), 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Never);
        rm.VerifyGet(x => x.CurrentTheme, Times.AtLeastOnce());
        rm.VerifyNoOtherCalls();
    }

    [Fact]
    public void InitializeEnhancedRendering_WhenRenderTargetMissing_ShouldStillLoadSkinBarTextures()
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>();
        var score = CreateTexture();
        var scoreSelected = CreateTexture();
        var preview = CreateTexture(400, 400);
        rm.Setup(x => x.ResourceExists(It.IsAny<string>())).Returns(true);
        rm.Setup(x => x.LoadTexture(TexturePath.BarScore)).Returns(score.Object);
        rm.Setup(x => x.LoadTexture(TexturePath.BarScoreSelected)).Returns(scoreSelected.Object);
        rm.Setup(x => x.LoadTexture(TexturePath.ResultDefaultPreview)).Returns(preview.Object);

        display.InitializeEnhancedRendering(null, rm.Object, null);

        // The null-render-target early return must not strand the basic path
        // without its skin bar textures or default preview.
        Assert.Null(GetField<SongBarRenderer?>(display, "_barRenderer"));
        Assert.True(GetField<bool>(display, "_skinBarTexturesLoaded"));
        Assert.Same(preview.Object, GetField<ITexture?>(display, "_defaultBarPreview"));
    }

    [Fact]
    public void LoadSkinBarTextures_WhenResourceManagerMissing_ShouldNotEnableSkinFlag()
    {
        var display = new SongListDisplay();

        SetField(display, "_resourceManager", null);
        InvokePrivate<object?>(display, "LoadSkinBarTextures");

        Assert.False(GetField<bool>(display, "_skinBarTexturesLoaded"));
    }

    [Fact]
    public void GetSkinBarTexture_WhenUnknownBarType_ShouldFallbackToScoreTextures()
    {
        var display = new SongListDisplay();
        var score = new Mock<ITexture>().Object;
        var scoreSel = new Mock<ITexture>().Object;

        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreTexture", score);
        SetField(display, "_barScoreSelectedTexture", scoreSel);

        var selected = InvokePrivate<ITexture?>(display, "GetSkinBarTexture", (BarType)(-1), true);
        var unselected = InvokePrivate<ITexture?>(display, "GetSkinBarTexture", (BarType)(-1), false);

        Assert.Same(scoreSel, selected);
        Assert.Same(score, unselected);
    }

    [Fact]
    public void GetOrCreateBarInfo_WhenNodeIsNull_ShouldReturnNull()
    {
        var display = new SongListDisplay();

        Assert.Null(InvokePrivate<SongBarInfo?>(display, "GetOrCreateBarInfo", null, true));
        Assert.Empty(GetBarCache(display));
    }

    [Fact]
    public void LoadSkinBarTextures_WhenCoreTextureResourceMissing_ShouldDisableSkinFlagAndSkipLoad()
    {
        var display = new SongListDisplay();
        var rm = new Mock<IResourceManager>();

        rm.Setup(x => x.ResourceExists(TexturePath.BarScore)).Returns(false);
        rm.Setup(x => x.ResourceExists(TexturePath.BarScoreSelected)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarBox)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarBoxSelected)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarOther)).Returns(true);
        rm.Setup(x => x.ResourceExists(TexturePath.BarOtherSelected)).Returns(true);

        rm.Setup(x => x.LoadTexture(TexturePath.BarScoreSelected)).Returns(new Mock<ITexture>().Object);
        rm.Setup(x => x.LoadTexture(TexturePath.BarBox)).Returns(new Mock<ITexture>().Object);
        rm.Setup(x => x.LoadTexture(TexturePath.BarBoxSelected)).Returns(new Mock<ITexture>().Object);
        rm.Setup(x => x.LoadTexture(TexturePath.BarOther)).Returns(new Mock<ITexture>().Object);
        rm.Setup(x => x.LoadTexture(TexturePath.BarOtherSelected)).Returns(new Mock<ITexture>().Object);

        SetField(display, "_resourceManager", rm.Object);
        InvokePrivate<object?>(display, "LoadSkinBarTextures");

        rm.Verify(x => x.LoadTexture(TexturePath.BarScore), Times.Never);
        Assert.False(GetField<bool>(display, "_skinBarTexturesLoaded"));
        Assert.Null(GetField<ITexture?>(display, "_barScoreTexture"));
        Assert.NotNull(GetField<ITexture?>(display, "_barScoreSelectedTexture"));
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenSelected_ShouldApplyYOffset()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(665, 269, 510, 48);
        const int selectedTextureWidth = 640;
        const int selectedTextureHeight = 96;

        var textureBounds = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, true, selectedTextureWidth, selectedTextureHeight);

        // NX selected skin renders at natural 640x96, shifted upward by 30px.
        Assert.Equal(itemBounds.Y + SongSelectionUILayout.SongBars.SelectedBarTextureYOffset, textureBounds.Y);
        Assert.Equal(itemBounds.X, textureBounds.X);
        Assert.Equal(selectedTextureWidth, textureBounds.Width);
        Assert.Equal(selectedTextureHeight, textureBounds.Height);
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenNotSelected_ShouldUseOriginalY()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(673, 100, 510, 48);

        var textureBounds = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, false, -1, -1);

        Assert.Equal(itemBounds.Y, textureBounds.Y);
        Assert.Equal(itemBounds.X, textureBounds.X);
        Assert.Equal(itemBounds.Height, textureBounds.Height);
    }

    [Fact]
    public void ResolveArtistNamePosition_ShouldUseAbsoluteNXCoordinates()
    {
        float textWidth = 150f;

        var pos = SongListDisplay.ResolveArtistNamePosition(textWidth, SkinTheme.Empty);

        // NX: x = 1260 - 25 - textWidth = 1235 - textWidth
        Assert.Equal(SongSelectionUILayout.SongBars.ArtistNameAbsoluteRightEdge - textWidth, pos.X);
        Assert.Equal(SongSelectionUILayout.SongBars.ArtistNameAbsoluteY, (int)pos.Y);
    }

    [Fact]
    public void ResolveArtistNamePosition_WhenTextWouldOverflow_ShouldClampToZero()
    {
        float textWidth = 1400f;

        var pos = SongListDisplay.ResolveArtistNamePosition(textWidth, SkinTheme.Empty);

        Assert.Equal(0f, pos.X);
    }

    [Fact]
    public void TruncateTextToWidth_WhenTextIsNull_ShouldReturnNull()
    {
        var font = new Mock<IFont>();

        var result = TextHelper.TruncateToWidth(null, 100f, font.Object);

        Assert.Null(result);
    }

    [Fact]
    public void TruncateTextToWidth_WhenTextIsEmpty_ShouldReturnEmpty()
    {
        var font = new Mock<IFont>();

        var result = TextHelper.TruncateToWidth("", 100f, font.Object);

        Assert.Equal("", result);
    }

    [Fact]
    public void TruncateTextToWidth_WhenFontIsNull_ShouldReturnOriginalText()
    {
        var result = TextHelper.TruncateToWidth("test", 100f, (IFont)null);

        Assert.Equal("test", result);
    }

    [Fact]
    public void TruncateTextToWidth_WhenTextFitsExactly_ShouldReturnOriginal()
    {
        var font = new Mock<IFont>();
        font.Setup(x => x.MeasureString("exact")).Returns(new Vector2(100f, 10f));

        var result = TextHelper.TruncateToWidth("exact", 100f, font.Object);

        Assert.Equal("exact", result);
    }

    [Fact]
    public void TruncateTextToWidth_WhenVeryLongText_ShouldTruncateWithEllipsis()
    {
        var font = new Mock<IFont>();
        font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string s) => new Vector2(s.Length * 10, 10));

        var longText = new string('A', 100);
        var result = TextHelper.TruncateToWidth(longText, 50f, font.Object);

        Assert.EndsWith("...", result);
        Assert.True(result.Length < longText.Length);
        Assert.True(font.Object.MeasureString(result).X <= 50f);
    }

    [Fact]
    public void WrapTextToWidth_WhenTextIsNull_ShouldReturnSingleEmptyLine()
    {
        var display = new SongListDisplay();

        var lines = InvokePrivate<string[]>(display, "WrapTextToWidth", null, 100f, (SpriteFont)null, 1f);

        Assert.Single(lines);
        Assert.Equal("", lines[0]);
    }

    [Fact]
    public void WrapTextToWidth_WhenTextIsEmpty_ShouldReturnSingleEmptyLine()
    {
        var display = new SongListDisplay();

        var lines = InvokePrivate<string[]>(display, "WrapTextToWidth", "", 100f, (SpriteFont)null, 1f);

        Assert.Single(lines);
        Assert.Equal("", lines[0]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenTextFitsOnOneLine_ShouldReturnSingleLine()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "hello world", 200f, measureText);

        Assert.Single(lines);
        Assert.Equal("hello world", lines[0]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenTextExceedsWidth_ShouldWrapAtWordBoundaries()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "hello world foo", 100f, measureText);

        Assert.Equal(2, lines.Length);
        Assert.Equal("hello", lines[0]);
        Assert.Equal("world foo", lines[1]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenMultipleWordsExceedWidth_ShouldWrapMultipleTimes()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "one two three four five", 80f, measureText);

        Assert.Equal(4, lines.Length);
        Assert.Equal("one two", lines[0]);
        Assert.Equal("three", lines[1]);
        Assert.Equal("four", lines[2]);
        Assert.Equal("five", lines[3]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenSingleWordExceedsWidth_ShouldAddWordAnyway()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "superlongword", 50f, measureText);

        Assert.Single(lines);
        Assert.Equal("superlongword", lines[0]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenSingleWordExceedsWidthInMiddle_ShouldPlaceOnNewLine()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "short superlongword end", 100f, measureText);

        Assert.Equal(3, lines.Length);
        Assert.Equal("short", lines[0]);
        Assert.Equal("superlongword", lines[1]);
        Assert.Equal("end", lines[2]);
    }

    [Fact]
    public void WrapTextWithMeasurement_WhenExactlyFitsWidth_ShouldNotWrap()
    {
        var display = new SongListDisplay();
        System.Func<string, float> measureText = text => text.Length * 10f;

        var lines = InvokePrivate<string[]>(display, "WrapTextWithMeasurement", "hello", 50f, measureText);

        Assert.Single(lines);
        Assert.Equal("hello", lines[0]);
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenTextureSizeProvided_ShouldUseProvidedSize()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(100, 200, 500, 50);

        var result = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, false, 640, 96);

        Assert.Equal(640, result.Width);
        Assert.Equal(96, result.Height);
        Assert.Equal(itemBounds.X, result.X);
        Assert.Equal(itemBounds.Y, result.Y);
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenTextureSizeNegative_ShouldUseItemBoundsSize()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(100, 200, 500, 50);

        var result = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, false, -1, -1);

        Assert.Equal(itemBounds.Width, result.Width);
        Assert.Equal(itemBounds.Height, result.Height);
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenWidthOnlyProvided_ShouldUseItemBoundsHeight()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(100, 200, 500, 50);

        var result = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, false, 640, -1);

        Assert.Equal(640, result.Width);
        Assert.Equal(itemBounds.Height, result.Height);
    }

    [Fact]
    public void CalculateBarTextureBounds_WhenHeightOnlyProvided_ShouldUseItemBoundsWidth()
    {
        var display = new SongListDisplay();
        var itemBounds = new Rectangle(100, 200, 500, 50);

        var result = InvokePrivate<Rectangle>(display, "CalculateBarTextureBounds", itemBounds, false, -1, 96);

        Assert.Equal(itemBounds.Width, result.Width);
        Assert.Equal(96, result.Height);
    }

    [Fact]
    public void MoveNext_ShouldStartScrollAndSelectSongWhenRowArrives()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        display.MoveNext();

        // The key only moves the target; the centre bar has not moved yet.
        Assert.Equal(100, GetField<int>(display, "_targetScrollCounter"));
        Assert.Equal(0, display.SelectedIndex);
        Assert.Same(display.CurrentList[0], display.SelectedSong);
        Assert.Empty(events);

        // The bars start sliding on the next update, before the row arrives.
        display.Update(1.0 / 60.0);
        Assert.InRange(GetField<int>(display, "_currentScrollCounter"), 1, 99);
        Assert.Same(display.CurrentList[0], display.SelectedSong);
        Assert.Empty(events);

        display.Update(1.0);

        Assert.Equal(1, display.SelectedIndex);
        Assert.Same(display.CurrentList[1], display.SelectedSong);
        var arrived = Assert.Single(events);
        Assert.Same(display.CurrentList[1], arrived.SelectedSong);
        Assert.True(arrived.IsScrollComplete);
    }

    [Fact]
    public void MovePrevious_WhenAtFirstSong_ShouldSelectLastSongOnceRowArrives()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(3)
        };
        display.Activate();
        SongSelectionChangedEventArgs? args = null;
        display.SelectionChanged += (_, e) => args = e;

        display.MovePrevious();
        Assert.Equal(-100, GetField<int>(display, "_targetScrollCounter"));
        Assert.Same(display.CurrentList[0], display.SelectedSong);

        display.Update(1.0);

        Assert.Equal(-1, display.SelectedIndex);
        Assert.Same(display.CurrentList[2], display.SelectedSong);
        Assert.NotNull(args);
        Assert.Same(display.CurrentList[2], args!.SelectedSong);
        Assert.True(args.IsScrollComplete);
    }

    [Fact]
    public void HeldScroll_ShouldReportEachRowAsIncompleteAndTheStopAsComplete()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        display.MoveNext();
        display.MoveNext();
        display.MoveNext();
        for (int frame = 0; frame < 120 && display.IsScrolling; frame++)
            display.Update(1.0 / 60.0);

        Assert.Equal(
            new[] { display.CurrentList[1], display.CurrentList[2], display.CurrentList[3] },
            events.Select(e => e.SelectedSong).ToArray());
        Assert.Equal(new[] { false, false, true }, events.Select(e => e.IsScrollComplete).ToArray());
    }

    [Fact]
    public void ReversedScroll_WhenNoRowPassed_ShouldRaiseNoSelectionEvent()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var fired = false;
        display.SelectionChanged += (_, _) => fired = true;

        display.MoveNext();
        display.Update(0.02);
        Assert.InRange(GetField<int>(display, "_currentScrollCounter"), 1, 99);
        display.MovePrevious();
        display.Update(1.0);

        Assert.False(display.IsScrolling);
        Assert.Equal(0, display.SelectedIndex);
        Assert.False(fired);
    }

    [Fact]
    public void ReversedScroll_WhenStoppingOnPassedRow_ShouldReportScrollComplete()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        display.MoveNext();
        display.MoveNext();
        UpdateUntilFirstRowArrives(display);
        Assert.False(Assert.Single(events).IsScrollComplete);

        // Back up onto the row that already passed: the list stops there without
        // the selection changing again, and the panels still need the stop.
        display.MovePrevious();
        display.Update(1.0);

        Assert.Equal(1, display.SelectedIndex);
        Assert.Equal(2, events.Count);
        Assert.Same(display.CurrentList[1], events[1].SelectedSong);
        Assert.True(events[1].IsScrollComplete);
    }

    [Fact]
    public void ReversedScroll_WhenKeyMovesTargetOntoPassedRow_ShouldReportScrollComplete()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        // Down, Down: the second press lands the counter exactly on row 1 at a
        // frame end (20 steps of 2, then 20 steps of 3).
        display.MoveNext();
        display.Update(0.0401);
        Assert.Equal(40, GetField<int>(display, "_currentScrollCounter"));
        display.MoveNext();
        display.Update(0.0401);
        Assert.Equal(100, GetField<int>(display, "_currentScrollCounter"));
        Assert.False(Assert.Single(events).IsScrollComplete);

        // Up moves the target onto the counter: the list stops on row 1 with no
        // further step, and the stop must still reach the panels.
        display.MovePrevious();
        display.Update(1.0 / 60.0);

        Assert.False(display.IsScrolling);
        Assert.Equal(2, events.Count);
        Assert.Same(display.CurrentList[1], events[1].SelectedSong);
        Assert.True(events[1].IsScrollComplete);
        Assert.Same(display.CurrentList[1], GetField<SongListNode?>(display, "_restSong"));
    }

    [Fact]
    public void SelectedIndex_WhenSetMidScroll_ShouldJumpAndReportScrollComplete()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        display.MoveNext();
        display.MoveNext();
        UpdateUntilFirstRowArrives(display);

        display.SelectedIndex = 1;

        Assert.False(display.IsScrolling);
        Assert.Equal(100, GetField<int>(display, "_currentScrollCounter"));
        Assert.Equal(2, events.Count);
        Assert.Same(display.CurrentList[1], events[1].SelectedSong);
        Assert.True(events[1].IsScrollComplete);
    }

    [Fact]
    public void SelectedIndex_WhenSetBeforeReversalStopSettles_ShouldReportScrollComplete()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();
        var events = new List<SongSelectionChangedEventArgs>();
        display.SelectionChanged += (_, e) => events.Add(e);

        // Down, Down, then Up lands the target on the counter at row 1: the list
        // has stopped but the stop settles only on the next update.
        display.MoveNext();
        display.Update(0.0401);
        display.MoveNext();
        display.Update(0.0401);
        display.MovePrevious();
        Assert.False(display.IsScrolling);
        Assert.False(Assert.Single(events).IsScrollComplete);

        display.SelectedIndex = 1;

        Assert.Equal(2, events.Count);
        Assert.Same(display.CurrentList[1], events[1].SelectedSong);
        Assert.True(events[1].IsScrollComplete);
    }

    [Fact]
    public void CommentBarSong_ShouldChangeOnlyWhenListStops()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(20)
        };
        display.Activate();

        display.MoveNext();
        display.MoveNext();
        UpdateUntilFirstRowArrives(display);

        Assert.Same(display.CurrentList[1], display.SelectedSong);
        Assert.Same(display.CurrentList[0], GetField<SongListNode?>(display, "_restSong"));

        display.FinishScroll();

        Assert.Same(display.CurrentList[2], GetField<SongListNode?>(display, "_restSong"));
    }

    [Fact]
    public void SelectedIndex_WhenValueUnchanged_ShouldNotRaiseSelectionChangedOrUpdateTarget()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(3)
        };
        var fired = false;

        display.SelectionChanged += (_, _) => fired = true;
        SetField(display, "_selectedIndex", 1);
        SetField(display, "_targetScrollCounter", 100);
        SetField(display, "_currentScrollCounter", 100);

        display.SelectedIndex = 1;

        Assert.False(fired);
        Assert.Equal(1, GetField<int>(display, "_selectedIndex"));
        Assert.Equal(100, GetField<int>(display, "_targetScrollCounter"));
    }

    [Theory]
    [InlineData(0, 0, 5f, 0)]
    [InlineData(50, 0, 4.5f, 0)]
    [InlineData(50, -5, -0.5f, 15)]
    [InlineData(50, 8, 12.5f, 8)]
    [InlineData(-50, 0, 4.5f, 19)]
    [InlineData(150, 1, 5.5f, 2)]
    public void TryResolveSlidingBar_ShouldPlaceBarsBetweenRows(
        int scrollCounter, int slot, float expectedRow, int expectedSongIndex)
    {
        Assert.True(SongListDisplay.TryResolveSlidingBar(
            scrollCounter, slot, 20, out int songIndex, out float row, out float alpha));

        Assert.Equal(expectedSongIndex, songIndex);
        Assert.Equal(expectedRow, row, 3);
        Assert.Equal(1f, alpha);
    }

    [Theory]
    [InlineData(0, -6)] // above the top row
    [InlineData(0, 8)]  // the bar that slides in below is off screen at rest
    [InlineData(-50, -6)]
    public void TryResolveSlidingBar_ShouldSkipBarsOffScreen(int scrollCounter, int slot)
    {
        Assert.False(SongListDisplay.TryResolveSlidingBar(
            scrollCounter, slot, 20, out _, out _, out _));
    }

    [Fact]
    public void TryResolveSlidingBar_WhenListIsSmall_ShouldFadeBarsAcrossWindowEdge()
    {
        // Three songs fill the rows next to the centre (offsets -1..1). Halfway
        // down, the top bar is fading out and the next one fading in below.
        Assert.True(SongListDisplay.TryResolveSlidingBar(50, -1, 3, out _, out _, out float leaving));
        Assert.True(SongListDisplay.TryResolveSlidingBar(50, 0, 3, out _, out _, out float centre));
        Assert.True(SongListDisplay.TryResolveSlidingBar(50, 2, 3, out int enteringSong, out _, out float entering));
        Assert.False(SongListDisplay.TryResolveSlidingBar(0, 2, 3, out _, out _, out _));

        Assert.Equal(0.5f, leaving, 3);
        Assert.Equal(1f, centre, 3);
        Assert.Equal(0.5f, entering, 3);
        Assert.Equal(2, enteringSong);
    }

    [Theory]
    [InlineData(0f, 5)]
    [InlineData(5f, 270)]
    [InlineData(12f, 668)]
    [InlineData(4.5f, 240)]
    [InlineData(-1f, -46)]
    [InlineData(13f, 719)]
    public void GetBarY_ShouldBlendRowsAndExtendPastEdges(float row, int expectedY)
    {
        Assert.Equal(expectedY, SongListDisplay.GetBarY(row));
    }

    [Fact]
    public void CycleDifficulty_WhenOnlyOneDifficultyExists_ShouldKeepTheCursorWithoutEvent()
    {
        var display = new SongListDisplay
        {
            CurrentList = new List<SongListNode>
            {
                new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Song",
                    Scores = new SongScore[5]
                }
            }
        };
        DifficultyChangedEventArgs? args = null;

        display.CurrentList[0].Scores![2] = new SongScore { DifficultyLevel = 2, DifficultyLabel = "Hard" };
        display.DifficultyChanged += (_, e) => args = e;
        display.CurrentDifficulty = 3;

        Assert.False(display.CycleDifficulty(1));
        Assert.False(display.CycleDifficulty(-1));

        Assert.Equal(3, display.CurrentDifficulty);
        Assert.Null(args);
    }

    [Fact]
    public void CycleDifficulty_WhenSelectedSongHasNoScores_ShouldLeaveDifficultyUnchanged()
    {
        var display = new SongListDisplay
        {
            CurrentList =
            [
                new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Song",
                    Scores = null
                }
            ]
        };
        var fired = false;

        display.DifficultyChanged += (_, _) => fired = true;
        display.CurrentDifficulty = 3;

        display.CycleDifficulty();

        Assert.Equal(3, display.CurrentDifficulty);
        Assert.False(fired);
    }

    [Fact]
    public void ActivateSelected_ShouldRaiseSongActivatedWithCurrentDifficulty()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(2)
        };
        SongActivatedEventArgs? args = null;

        display.SongActivated += (_, e) => args = e;
        display.CurrentDifficulty = 4;
        display.ActivateSelected();

        Assert.NotNull(args);
        Assert.Same(display.SelectedSong, args!.Song);
        Assert.Equal(4, args.Difficulty);
    }

    [Fact]
    public void ActivateSelected_WhenSelectedSongIsNull_ShouldNotRaiseSongActivated()
    {
        var display = new SongListDisplay();
        var fired = false;

        display.SongActivated += (_, _) => fired = true;
        display.ActivateSelected();

        Assert.False(fired);
    }

    [Fact]
    public void Draw_WhenUsingManagedFontAndSkinTextures_ShouldRenderBasicSongList()
    {
        var managedFont = CreateManagedFont();
        var selectedBarTexture = CreateTexture(width: 640, height: 96);
        var scoreBarTexture = CreateTexture(width: 620, height: 48);
        var commentBarTexture = CreateTexture(width: 620, height: 60);
        var scrollbarTexture = CreateTexture(width: 12, height: 373);
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            WhitePixel = null,
            CurrentList = CreateSongsForDraw(SongSelectionUILayout.SongBars.VisibleItems)
        };

        SetField(display, "_useEnhancedRendering", false);
        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreSelectedTexture", selectedBarTexture.Object);
        SetField(display, "_barScoreTexture", scoreBarTexture.Object);
        SetField(display, "_commentBarTexture", commentBarTexture.Object);
        SetField(display, "_scrollbarTexture", scrollbarTexture.Object);
        display.Activate();

        display.Draw(null!, 0);

        selectedBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.AtLeastOnce);
        scoreBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.AtLeastOnce);
        commentBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        scrollbarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        managedFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()), Times.AtLeast(13));
        // The selected song's artist name uses the scaled 9-arg DrawString
        // overload (theme-aware ArtistNameScale); the 4-arg overload covers the
        // remaining song-title draws.
        managedFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.AtLeastOnce);
    }

    [Fact]
    public void Draw_WhenInvisible_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(2),
            Visible = false
        };

        var exception = Record.Exception(() => display.Draw(null!, 0));

        Assert.Null(exception);
    }

    [Fact]
    public void Draw_WhenCurrentListIsNull_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay();

        var exception = Record.Exception(() => display.Draw(null!, 0));

        Assert.Null(exception);
    }

    [Fact]
    public void Draw_WhenCurrentListEmptyAndManagedFontPresent_ShouldRenderEmptyMessage()
    {
        var managedFont = CreateManagedFont();
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object,
            WhitePixel = null,
            CurrentList = new List<SongListNode>()
        };
        display.Activate();

        display.Draw(null!, 0);

        managedFont.Verify(x => x.MeasureString("No songs found"), Times.Once);
        managedFont.Verify(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), "No songs found", It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Once);
    }

    [Fact]
    public void DrawBarInfoWithPerspective_WhenTexturesExist_ShouldDrawBarPartsAndArtist()
    {
        var managedFont = CreateManagedFont();
        var selectedBarTexture = CreateTexture(width: 640, height: 96);
        var titleTexture = CreateTexture(width: 240, height: 32);
        var previewTexture = CreateTexture(width: 64, height: 64);
        var clearLampTexture = CreateTexture(width: 7, height: 41);
        var display = new SongListDisplay
        {
            ManagedFont = managedFont.Object
        };
        var barInfo = new SongBarInfo
        {
            SongNode = CreateSongsForDraw()[0],
            BarType = BarType.Score,
            TitleTexture = titleTexture.Object,
            PreviewImage = previewTexture.Object,
            ClearLamp = clearLampTexture.Object,
            TitleString = "Song 0"
        };

        SetField(display, "_skinBarTexturesLoaded", true);
        SetField(display, "_barScoreSelectedTexture", selectedBarTexture.Object);

        InvokePrivate<object?>(display, "DrawBarInfoWithPerspective", null!, barInfo, new Rectangle(665, 269, 510, 48), true, true, 1f, 1f);

        selectedBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        clearLampTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        previewTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        titleTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
    }

    [Fact]
    public void DrawBarInfoWithPerspective_WhenBarIsFading_ShouldFadeCachedTitleTexture()
    {
        var titleTexture = CreateTexture(width: 1020, height: 76);
        var display = new SongListDisplay();
        var barInfo = new SongBarInfo
        {
            SongNode = CreateSongsForDraw()[0],
            BarType = BarType.Score,
            TitleTexture = titleTexture.Object,
            TitleString = "Song 0"
        };

        InvokePrivate<object?>(display, "DrawBarInfoWithPerspective", null!, barInfo, new Rectangle(673, 100, 510, 48), false, false, 1f, 0.25f);

        titleTexture.Verify(x => x.Draw(null!, It.Is<Rectangle>(r => r.Width == 510 && r.Height == 38), null, Color.White * 0.25f, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
    }

    [Fact]
    public void DrawBarInfoWithPerspective_WhenBarIsFadingWithoutSkinBars_ShouldFadeGeneratedBackground()
    {
        var background = CreateTexture(width: 510, height: 48);
        var generator = (DefaultGraphicsGenerator)RuntimeHelpers.GetUninitializedObject(typeof(DefaultGraphicsGenerator));
        SetField(generator, "_generatedTextures", new Dictionary<string, ITexture>
        {
            ["BarType_510x48_Score_False_False"] = background.Object
        });
        var display = new SongListDisplay();
        SetField(display, "_graphicsGenerator", generator);
        var barInfo = new SongBarInfo
        {
            SongNode = CreateSongsForDraw()[0],
            BarType = BarType.Score,
            TitleString = "Song 0"
        };

        InvokePrivate<object?>(display, "DrawBarInfoWithPerspective", null!, barInfo, new Rectangle(673, 100, 510, 48), false, false, 1f, 0.25f);

        background.Verify(x => x.Draw(null!, new Rectangle(673, 100, 510, 48), null, Color.White * 0.25f, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
    }

    [Fact]
    public void DrawCommentBar_WhenSelectedSongIsScore_ShouldDrawBackgroundTexture()
    {
        var display = new SongListDisplay();
        var commentBarTexture = CreateTexture(width: 620, height: 60);

        display.CurrentList = CreateSongsForDraw();
        SetField(display, "_commentBarTexture", commentBarTexture.Object);

        InvokePrivate<object?>(display, "DrawCommentBar", (SpriteBatch)null!);

        commentBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
    }

    [Fact]
    public void DrawCommentBar_WhenSelectedSongMissingOrNonScore_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay();

        var noSongException = Record.Exception(() => InvokePrivate<object?>(display, "DrawCommentBar", (SpriteBatch)null!));
        Assert.Null(noSongException);

        display.CurrentList = [new SongListNode { Type = NodeType.Box, Title = "Folder" }];

        var nonScoreException = Record.Exception(() => InvokePrivate<object?>(display, "DrawCommentBar", (SpriteBatch)null!));
        Assert.Null(nonScoreException);
    }

    [Fact]
    public void DrawCommentBar_WhenTextureMissingAndResourceManagerAvailable_ShouldLazyLoadAndDraw()
    {
        var display = new SongListDisplay
        {
            CurrentList =
            [
                new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Song 0",
                    DatabaseSong = new SongEntity
                    {
                        Title = "Song 0",
                        Artist = "Artist 0",
                        Comment = "A comment"
                    },
                    Scores = new SongScore[5]
                }
            ]
        };
        var resourceManager = new Mock<IResourceManager>();
        var commentBarTexture = CreateTexture(width: 620, height: 60);

        var commentBarResult = commentBarTexture.Object;
        resourceManager.Setup(x => x.TryLoadTexture(TexturePath.CommentBar, out commentBarResult)).Returns(true);
        SetField(display, "_resourceManager", resourceManager.Object);
        SetField(display, "_commentBarTexture", null);
        SetField(display, "_font", null);

        InvokePrivate<object?>(display, "DrawCommentBar", (SpriteBatch)null!);

        resourceManager.Verify(x => x.TryLoadTexture(TexturePath.CommentBar, out It.Ref<ITexture>.IsAny), Times.Once);
        commentBarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
        Assert.Same(commentBarTexture.Object, GetField<ITexture>(display, "_commentBarTexture"));
    }

    [Fact]
    public void DrawCommentBar_WhenTextureAndResourceManagerAreMissing_ShouldSkipFallbackSafely()
    {
        var display = new SongListDisplay
        {
            CurrentList =
            [
                new SongListNode
                {
                    Type = NodeType.Score,
                    Title = "Song 0",
                    DatabaseSong = new SongEntity
                    {
                        Title = "Song 0",
                        Artist = "Artist 0",
                        Comment = null
                    },
                    Scores = new SongScore[5]
                }
            ]
        };
        SetField(display, "_commentBarTexture", null);
        SetField(display, "_resourceManager", null);
        SetField(display, "_whitePixel", null);

        var exception = Record.Exception(() => InvokePrivate<object?>(display, "DrawCommentBar", (SpriteBatch)null!));

        Assert.Null(exception);
        Assert.Null(GetField<ITexture?>(display, "_commentBarTexture"));
    }

    [Fact]
    public void DrawScrollbar_WhenTextureAvailable_ShouldDrawTrack()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongsForDraw()
        };
        var scrollbarTexture = CreateTexture(width: 12, height: 373);

        SetField(display, "_scrollbarTexture", scrollbarTexture.Object);
        SetField(display, "_selectedIndex", 1);
        SetField(display, "_whitePixel", null);

        InvokePrivate<object?>(display, "DrawScrollbar", (SpriteBatch)null!);

        scrollbarTexture.Verify(x => x.Draw(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<Vector2>()), Times.Once);
    }

    [Fact]
    public void DrawScrollbar_WhenListHasSingleItem_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(1)
        };

        var exception = Record.Exception(() => InvokePrivate<object?>(display, "DrawScrollbar", (SpriteBatch)null!));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawItemCounter_WhenListEmptyOrFontMissing_ShouldReturnWithoutThrowing()
    {
        var emptyDisplay = new SongListDisplay
        {
            CurrentList = new List<SongListNode>()
        };

        var emptyException = Record.Exception(() => InvokePrivate<object?>(emptyDisplay, "DrawItemCounter", (SpriteBatch)null!));
        Assert.Null(emptyException);

        var noFontDisplay = new SongListDisplay
        {
            CurrentList = CreateSongs(2),
            Font = null
        };

        var noFontException = Record.Exception(() => InvokePrivate<object?>(noFontDisplay, "DrawItemCounter", (SpriteBatch)null!));
        Assert.Null(noFontException);
    }

    [Fact]
    public void DrawSongItems_WhenListEmptyAndNoFonts_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            CurrentList = new List<SongListNode>(),
            Font = null,
            ManagedFont = null
        };

        var exception = Record.Exception(() => InvokePrivate<object?>(display, "DrawSongItems", (SpriteBatch)null!, new Rectangle(0, 0, 640, 480)));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawSongItemWithPerspective_WhenNoFontsTexturesOrFallbackPixel_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            Font = null,
            ManagedFont = null,
            WhitePixel = null
        };
        var node = new SongListNode { Type = NodeType.Box, Title = "Folder" };

        var exception = Record.Exception(() => InvokePrivate<object?>(
            display,
            "DrawSongItemWithPerspective",
            (SpriteBatch)null!,
            node,
            new Rectangle(100, 200, 510, 48),
            false,
            false,
            0,
            1f,
            1f));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawSongItemWithPerspective_WhenCachedEnhancedBarExists_ShouldUseEnhancedPath()
    {
        var display = new SongListDisplay
        {
            Font = CreateSpriteFontStub()
        };
        var node = new SongListNode { Type = NodeType.Box, Title = "Folder" };
        var titleTexture = CreateTexture(width: 240, height: 32);
        var fakeRenderer = (SongBarRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SongBarRenderer));

        SetField(display, "_useEnhancedRendering", true);
        SetField(display, "_barRenderer", fakeRenderer);
        GetBarCache(display)[node] = new SongBarInfo
        {
            SongNode = node,
            BarType = BarType.Box,
            TitleTexture = titleTexture.Object,
            TitleString = "Folder",
            DifficultyLevel = 0
        };

        InvokePrivate<object?>(
            display,
            "DrawSongItemWithPerspective",
            (SpriteBatch)null!,
            node,
            new Rectangle(100, 200, 510, 48),
            false,
            false,
            0,
            1f,
            1f);

        titleTexture.Verify(x => x.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
    }

    [Fact]
    public void DrawBarInfoWithPerspective_WhenOptionalAssetsAreMissing_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            Font = null
        };
        var barInfo = new SongBarInfo
        {
            SongNode = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song 0",
                DatabaseSong = new SongEntity
                {
                    Title = "Song 0",
                    Artist = null
                }
            },
            BarType = BarType.Score,
            TitleTexture = null,
            PreviewImage = null,
            ClearLamp = null,
            TitleString = "Song 0"
        };

        var exception = Record.Exception(() => InvokePrivate<object?>(
            display,
            "DrawBarInfoWithPerspective",
            (SpriteBatch)null!,
            barInfo,
            new Rectangle(665, 269, 510, 48),
            false,
            false,
            1f,
            1f));

        Assert.Null(exception);
    }

    [Fact]
    public void LoadCommentBarTexture_WhenResourceManagerMissing_ShouldLeaveTextureUnset()
    {
        var display = new SongListDisplay();

        SetField(display, "_resourceManager", null);
        InvokePrivate<object?>(display, "LoadCommentBarTexture");

        Assert.Null(GetField<ITexture?>(display, "_commentBarTexture"));
    }

    [Fact]
    public void LoadCommentBarTexture_WhenLoadSucceeds_ShouldAssignTexture()
    {
        var display = new SongListDisplay();
        var resourceManager = new Mock<IResourceManager>();
        var commentBarTexture = new Mock<ITexture>().Object;
        resourceManager.Setup(x => x.TryLoadTexture(TexturePath.CommentBar, out commentBarTexture)).Returns(true);

        SetField(display, "_resourceManager", resourceManager.Object);
        InvokePrivate<object?>(display, "LoadCommentBarTexture");

        Assert.Same(commentBarTexture, GetField<ITexture?>(display, "_commentBarTexture"));
    }

    [Fact]
    public void GetSkinBarTexture_WhenSkinTexturesDisabled_ShouldReturnNull()
    {
        var display = new SongListDisplay();

        SetField(display, "_skinBarTexturesLoaded", false);

        Assert.Null(InvokePrivate<ITexture?>(display, "GetSkinBarTexture", BarType.Score, true));
    }

    [Fact]
    public void UpdateScrollAnimation_WhenTargetAlreadyReached_ShouldLeavePositionUntouched()
    {
        var display = new SongListDisplay();

        SetField(display, "_currentScrollCounter", 200);
        SetField(display, "_targetScrollCounter", 200);

        InvokePrivate<object?>(display, "UpdateScrollAnimation", 1.0 / 60.0);

        Assert.Equal(200, GetField<int>(display, "_currentScrollCounter"));
        Assert.False(display.IsScrolling);
    }

    [Fact]
    public void DrawScrollbar_WhenTrackAndIndicatorResourcesMissing_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            CurrentList = CreateSongs(3),
            WhitePixel = null
        };

        SetField(display, "_scrollbarTexture", null);
        SetField(display, "_selectedIndex", 1);

        var exception = Record.Exception(() => InvokePrivate<object?>(display, "DrawScrollbar", (SpriteBatch)null!));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawCommentBarCommentText_WhenTextIsEmptyOrFontMissing_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            Font = null
        };

        var emptyException = Record.Exception(() => InvokePrivate<object?>(display, "DrawCommentBarCommentText", (SpriteBatch)null!, string.Empty));
        var noFontException = Record.Exception(() => InvokePrivate<object?>(display, "DrawCommentBarCommentText", (SpriteBatch)null!, "comment"));

        Assert.Null(emptyException);
        Assert.Null(noFontException);
    }

    [Fact]
    public void DrawArtistNameWithManagedFont_WhenArtistMissingOrManagedFontMissing_ShouldReturnWithoutThrowing()
    {
        var display = new SongListDisplay
        {
            ManagedFont = null
        };
        var itemBounds = new Rectangle(665, 269, 510, 48);

        var missingArtistException = Record.Exception(() => InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            string.Empty,
            itemBounds,
            Vector2.One,
            1f));

        var missingFontException = Record.Exception(() => InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            "Artist",
            itemBounds,
            Vector2.One,
            1f));

        Assert.Null(missingArtistException);
        Assert.Null(missingFontException);
    }

    [Fact]
    public void DrawArtistNameWithManagedFont_WhenArtistExists_ShouldMeasureTruncateAndDraw()
    {
        var display = new SongListDisplay();
        var managedFont = CreateManagedFont();
        var itemBounds = new Rectangle(665, 269, 510, 48);
        string? drawnText = null;
        Vector2 drawnScale = Vector2.Zero;

        managedFont.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string text) => new Vector2(text.Length * 24, 16));
        managedFont
            .Setup(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, text, _, _, _, _, scale, _, _) => { drawnText = text; drawnScale = scale; });
        display.ManagedFont = managedFont.Object;

        InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            "Artist Name That Needs Truncation Artist Name That Needs Truncation Again",
            itemBounds,
            Vector2.One,
            1f);

        managedFont.Verify(x => x.MeasureString(It.IsAny<string>()), Times.AtLeastOnce);
        managedFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        Assert.NotNull(drawnText);
        Assert.EndsWith("...", drawnText);
        // Empty theme → ResolveArtistNameScale defaults to 1.0, so the incoming
        // Vector2.One scale passes through unchanged. This guards against the
        // old "no scaling support" regression where the scale was dropped.
        Assert.Equal(1f, drawnScale.X);
        Assert.Equal(1f, drawnScale.Y);
    }

    [Fact]
    public void DrawArtistNameWithManagedFont_WithThemedArtistNameScale_ShouldApplyScaleToDrawCall()
    {
        // Regression guard for I1: the managed-font path must honour
        // "SongSelect.ArtistNameScale" exactly as the SpriteFont path does.
        // CX Neon sets 0.75; before the fix the managed-font path dropped it.
        var display = new SongListDisplay();
        var managedFont = CreateManagedFont();
        var itemBounds = new Rectangle(665, 269, 510, 48);
        Vector2 drawnScale = Vector2.Zero;

        managedFont.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string text) => new Vector2(text.Length * 24, 16));
        managedFont
            .Setup(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
                It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()))
            .Callback<SpriteBatch, string, Vector2, Color, float, Vector2, Vector2, SpriteEffects, float>(
                (_, _, _, _, _, _, scale, _, _) => drawnScale = scale);
        display.ManagedFont = managedFont.Object;

        var resourceManager = new MockResourceManager();
        resourceManager.CurrentTheme = SkinTheme.Parse(new[] { "SongSelect.ArtistNameScale=0.75" });
        display.SetResourceManager(resourceManager);

        InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            "Artist",
            itemBounds,
            Vector2.One,
            1f);

        // Incoming Vector2.One * 0.75 themed scale = 0.75 on both axes.
        Assert.Equal(0.75f, drawnScale.X);
        Assert.Equal(0.75f, drawnScale.Y);
    }

    // HPA-736: the artist caption's themed face wins only when the acquired
    // font covers the whole name; otherwise the shared managed font keeps
    // drawing so measure/truncate/ink stay on one face.

    [Fact]
    public void DrawArtistNameWithManagedFont_WhenArtistFontCovers_ShouldDrawOnThemedFace()
    {
        var display = new SongListDisplay();
        var managedFont = CreateManagedFont();
        var artistFont = CreateCoveringFont();
        display.ManagedFont = managedFont.Object;
        display.ArtistFont = artistFont.Object;

        InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            "AC/DC",
            new Rectangle(665, 269, 510, 48),
            Vector2.One,
            1f);

        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "AC/DC", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        managedFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "AC/DC", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void DrawArtistNameWithManagedFont_WhenArtistFontCannotCover_ShouldKeepManagedFont()
    {
        var display = new SongListDisplay();
        var managedFont = CreateManagedFont();
        var artistFont = new Mock<IFont>();
        artistFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(false);
        display.ManagedFont = managedFont.Object;
        display.ArtistFont = artistFont.Object;

        InvokePrivate<object?>(
            display,
            "DrawArtistNameWithManagedFont",
            (SpriteBatch)null!,
            "AC/DC",
            new Rectangle(665, 269, 510, 48),
            Vector2.One,
            1f);

        managedFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), "AC/DC", It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Once);
        artistFont.Verify(x => x.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>(),
            It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
    }

    [Fact]
    public void Dispose_ShouldReleaseManagedTexturesAndClearCaches()
    {
        var display = new SongListDisplay();
        var scrollbar = new Mock<ITexture>();
        var score = new Mock<ITexture>();
        var scoreSelected = new Mock<ITexture>();
        var box = new Mock<ITexture>();
        var boxSelected = new Mock<ITexture>();
        var other = new Mock<ITexture>();
        var otherSelected = new Mock<ITexture>();
        var comment = new Mock<ITexture>();
        var title = new Mock<ITexture>();
        var pooledTitle = new Mock<ITexture>();
        var preview = new Mock<ITexture>();
        var lamp = new Mock<ITexture>();

        SetField(display, "_scrollbarTexture", scrollbar.Object);
        SetField(display, "_barScoreTexture", score.Object);
        SetField(display, "_barScoreSelectedTexture", scoreSelected.Object);
        SetField(display, "_barBoxTexture", box.Object);
        SetField(display, "_barBoxSelectedTexture", boxSelected.Object);
        SetField(display, "_barOtherTexture", other.Object);
        SetField(display, "_barOtherSelectedTexture", otherSelected.Object);
        SetField(display, "_commentBarTexture", comment.Object);
        SetField(display, "_skinBarTexturesLoaded", true);

        var node = new SongListNode { Type = NodeType.Score, Title = "Song" };
        GetBarCache(display)[node] = new SongBarInfo
        {
            SongNode = node,
            TitleTexture = title.Object,
            PreviewImage = preview.Object,
            ClearLamp = lamp.Object
        };
        GetField<Stack<ITexture>>(display, "_titleTargetPool").Push(pooledTitle.Object);

        display.Dispose();

        scrollbar.Verify(x => x.RemoveReference(), Times.Once);
        score.Verify(x => x.RemoveReference(), Times.Once);
        scoreSelected.Verify(x => x.RemoveReference(), Times.Once);
        box.Verify(x => x.RemoveReference(), Times.Once);
        boxSelected.Verify(x => x.RemoveReference(), Times.Once);
        other.Verify(x => x.RemoveReference(), Times.Once);
        otherSelected.Verify(x => x.RemoveReference(), Times.Once);
        comment.Verify(x => x.RemoveReference(), Times.Once);
        preview.Verify(x => x.RemoveReference(), Times.Once);
        lamp.Verify(x => x.RemoveReference(), Times.Never);
        // Pooled title targets are owned by the display and disposed with it.
        title.Verify(x => x.Dispose(), Times.Once);
        pooledTitle.Verify(x => x.Dispose(), Times.Once);
        Assert.Empty(GetBarCache(display));
        Assert.Empty(GetField<Stack<ITexture>>(display, "_titleTargetPool"));
        Assert.False(GetField<bool>(display, "_skinBarTexturesLoaded"));
    }

    private static List<SongListNode> CreateSongs(int count)
    {
        var songs = new List<SongListNode>();
        for (int i = 0; i < count; i++)
        {
            songs.Add(new SongListNode
            {
                Type = NodeType.Score,
                Title = $"Song {i}",
                Scores = new SongScore[5]
            });
        }

        return songs;
    }

    private static List<SongListNode> CreateSongsForDraw(int count = 2)
    {
        var songs = new List<SongListNode>();
        for (int i = 0; i < count; i++)
        {
            songs.Add(new SongListNode
            {
                Type = NodeType.Score,
                Title = $"Song {i}",
                DatabaseSong = new SongEntity
                {
                    Title = $"Song {i}",
                    Artist = $"Artist {i}",
                    Comment = ""
                },
                Scores = new SongScore[5]
            });
        }

        return songs;
    }

    private static Mock<IFont> CreateManagedFont()
    {
        var font = new Mock<IFont>();
        font.SetupGet(x => x.SpriteFont).Returns((Microsoft.Xna.Framework.Graphics.SpriteFont?)null);
        font.Setup(x => x.MeasureString(It.IsAny<string>())).Returns((string text) => new Vector2(text.Length * 8, 16));
        font.Setup(x => x.DrawString(It.IsAny<Microsoft.Xna.Framework.Graphics.SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(), It.IsAny<Color>()));
        return font;
    }

    /// <summary>
    /// Updates a list scrolling down from row 0 until row 1 reaches the centre,
    /// bounded so a regression fails instead of hanging.
    /// </summary>
    private static void UpdateUntilFirstRowArrives(SongListDisplay display)
    {
        for (int frame = 0; frame < 60 && display.SelectedIndex == 0; frame++)
            display.Update(1.0 / 60.0);

        Assert.Equal(1, display.SelectedIndex);
        Assert.True(display.IsScrolling);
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

    private static SpriteFont CreateSpriteFont((char character, int width)[] glyphs, int lineSpacing = 16, char? defaultCharacter = null)
    {
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var glyphBounds = new List<Rectangle>();
        var cropping = new List<Rectangle>();
        var characters = new List<char>();
        var kerning = new List<Vector3>();
        var x = 0;

        foreach (var (character, width) in glyphs.OrderBy(glyph => glyph.character))
        {
            glyphBounds.Add(new Rectangle(x, 0, width, lineSpacing));
            cropping.Add(new Rectangle(0, 0, width, lineSpacing));
            characters.Add(character);
            kerning.Add(new Vector3(0, width, 0));
            x += width;
        }

        return (SpriteFont)Activator.CreateInstance(
            typeof(SpriteFont),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            args: [texture, glyphBounds, cropping, characters, lineSpacing, 0f, kerning, defaultCharacter],
            culture: null)!;
    }

    private static List<SongListNode> CreateSongsWithJackets(int count)
    {
        // The shared chart-picture lookup requires the named #PREIMAGE file to
        // exist; the fake loader itself never reads it.
        var dir = Path.Combine(Path.GetTempPath(), "hpa1224-jackets");
        var songs = new List<SongListNode>();
        for (int i = 0; i < count; i++)
        {
            var songDirectory = Path.Combine(dir, $"song{i}");
            Directory.CreateDirectory(songDirectory);
            var imagePath = Path.Combine(songDirectory, $"jacket{i}.png");
            if (!File.Exists(imagePath))
                File.WriteAllBytes(imagePath, Array.Empty<byte>());
            songs.Add(new SongListNode
            {
                Type = NodeType.Score,
                Title = $"Song {i}",
                Scores = new SongScore[5],
                DatabaseChart = new SongChart
                {
                    FilePath = Path.Combine(songDirectory, "song.dtx"),
                    PreviewImage = $"jacket{i}.png"
                }
            });
        }

        return songs;
    }

    private static Dictionary<SongListNode, SongBarInfo> GetBarCache(SongListDisplay display)
    {
        return GetField<Dictionary<SongListNode, SongBarInfo>>(display, "_barCache");
    }

    private static IDictionary GetCoverageResults(SongListDisplay display)
    {
        var cache = GetField<DisplayText.CanRenderCache>(display, "_coverageCache");
        var field = typeof(DisplayText.CanRenderCache).GetField("_results", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (IDictionary)field!.GetValue(cache)!;
    }

    private static SpriteFont CreateSpriteFontStub()
    {
        return (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
    }

    private static T InvokePrivate<T>(object target, string methodName, params object[] args)
    {
        MethodInfo? method = null;
        foreach (var candidate in target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (candidate.Name != methodName)
                continue;

            var parameters = candidate.GetParameters();
            if (parameters.Length != args.Length)
                continue;

            bool isMatch = true;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (args[i] == null)
                    continue;

                if (!parameters[i].ParameterType.IsInstanceOfType(args[i]))
                {
                    isMatch = false;
                    break;
                }
            }

            if (isMatch)
            {
                method = candidate;
                break;
            }
        }

        Assert.NotNull(method);
        var result = method!.Invoke(target, args);
        // For reference types, handle null results safely
        // For value types, the cast will succeed or throw with a clearer error
        if (result == null)
        {
            // If T is a reference type, return default (null)
            // If T is a value type, this will throw but that's expected behavior
            return default!;
        }
        return (T)result;
    }

    private static void SetField(object target, string fieldName, object? value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field!.SetValue(target, value);
    }

    private static T GetField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field!.GetValue(target)!;
    }

    private sealed class TrackingTexture2D : Texture2D
    {
        public TrackingTexture2D() : base(null!, 1, 1)
        {
        }

        public bool WasDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
        }
    }
}
