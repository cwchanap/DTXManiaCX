using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;

namespace DTXMania.Test.Stage.Performance;

[Trait("Category", "Unit")]
public class NoteRendererLogicTests
{
    [Fact]
    public void SetScrollSpeed_WhenValueIsInvalid_ShouldThrowArgumentException()
    {
        var renderer = CreateRenderer();

        Assert.Throws<ArgumentException>(() => renderer.SetScrollSpeed(0));
    }

    [Theory]
    [InlineData(50, 0.089375)]
    [InlineData(100, 0.17875)]
    [InlineData(400, 0.715)]
    public void SetScrollSpeed_ShouldMatchNxDrumScrollVelocity(
        int scrollSpeedSetting,
        double expectedPixelsPerMs)
    {
        var renderer = CreateRenderer();

        renderer.SetScrollSpeed(scrollSpeedSetting);

        Assert.Equal(expectedPixelsPerMs, renderer.ScrollPixelsPerMs, 6);
    }

    [Theory]
    // (JudgementY + half a chip) / px-per-ms: a centred chip is still half-visible
    // until its centre is 32px above the top edge.
    [InlineData(50, 6634.965035)]
    [InlineData(100, 3317.482517)]
    [InlineData(400, 829.370629)]
    public void SetScrollSpeed_ShouldDeriveLookAheadFromNxVelocity(
        int scrollSpeedSetting,
        double expectedLookAheadMs)
    {
        var renderer = CreateRenderer();

        renderer.SetScrollSpeed(scrollSpeedSetting);

        Assert.Equal(expectedLookAheadMs, renderer.EffectiveLookAheadMs, 6);
    }

    [Fact]
    public void SetBpm_WhenValueIsInvalid_ShouldThrowArgumentException()
    {
        var renderer = CreateRenderer();

        Assert.Throws<ArgumentException>(() => renderer.SetBpm(0));
    }

    [Fact]
    public void SetBpm_WhenValueIsValid_ShouldUpdateProperty()
    {
        var renderer = CreateRenderer();

        renderer.SetBpm(180.0);

        Assert.Equal(180.0, renderer.Bpm);
    }

    [Fact]
    public void FilterVisibleNotes_WhenNotesAreNull_ShouldReturnEmpty()
    {
        var renderer = CreateRenderer();

        var result = renderer.FilterVisibleNotes(null!, 1000.0);

        Assert.Empty(result);
    }

    [Fact]
    public void FilterVisibleNotes_ShouldReturnOnlyNotesWithinVisibleWindow()
    {
        var renderer = CreateRenderer();
        var notes = new[]
        {
            new Note { TimeMs = 799.0 },
            new Note { TimeMs = 800.0 },
            new Note { TimeMs = 2000.0 },
            new Note { TimeMs = 2600.0 }
        };

        var result = renderer.FilterVisibleNotes(notes, 1000.0, 1000.0).ToList();

        Assert.Equal(2, result.Count);
        Assert.Contains(notes[1], result);
        Assert.Contains(notes[2], result);
    }

    [Theory]
    [InlineData(50)]  // x0.5: wider window than the static default
    [InlineData(400)] // x4.0: narrower window than the static default
    public void FilterVisibleNotes_WhenLookAheadOmitted_ShouldUseConfiguredEffectiveLookAhead(
        int scrollSpeedSetting)
    {
        var renderer = CreateRenderer();
        renderer.SetScrollSpeed(scrollSpeedSetting);
        var horizonMs = 1000.0 + renderer.EffectiveLookAheadMs;
        var notes = new[]
        {
            new Note { TimeMs = 799.9 },          // past grace buffer, excluded
            new Note { TimeMs = 1000.0 },         // current time, included
            new Note { TimeMs = horizonMs },      // exactly at look-ahead horizon, included
            new Note { TimeMs = horizonMs + 0.1 } // beyond horizon, excluded
        };

        var result = renderer.FilterVisibleNotes(notes, 1000.0).ToList();

        Assert.Equal(2, result.Count);
        Assert.Contains(notes[1], result);
        Assert.Contains(notes[2], result);
    }

    [Fact]
    public void GetNoteScreenY_ShouldUseConfiguredScrollSpeed()
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_scrollPixelsPerMs", 0.5);

        var y = renderer.GetNoteScreenY(1000.0, 900.0);

        Assert.Equal(renderer.JudgementY - 50.0, y, 3);
    }

    [Theory]
    // From the line at 561 to half a chip below the screen: 191 px.
    [InlineData(0.5, 382.0)]
    [InlineData(0.25, 764.0)]
    public void PastMs_PositiveScroll_ShouldLastUntilTheNoteLeavesTheScreen(
        double pixelsPerMs,
        double expectedMs)
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_scrollPixelsPerMs", pixelsPerMs);

        Assert.Equal(expectedMs, renderer.PastMs, precision: 3);
    }

    [Fact]
    public void PastMs_InOfflineRender_ShouldEndNotesAndLines20PixelsBelowTheLine()
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_scrollPixelsPerMs", 0.5);
        ReflectionHelpers.SetPrivateField(renderer, "_offlineLook", true);

        Assert.Equal(40.0, renderer.PastMs);
    }

    [Theory]
    [InlineData(561.0)]
    [InlineData(300.4)]
    [InlineData(12.75)]
    public void GetCenteredTopY_ForChipSprite_ShouldShareCenterWithMeasureLine(double y)
    {
        // NX draws 64px chips at y - 32 and 2px bar lines at y - 1, so both are centred on y.
        var chipTop = NoteRenderer.GetCenteredTopY(y, 64);
        var measureLine = PerformanceUILayout.MeasureLine.GetDestinationRect(y);

        Assert.Equal(measureLine.Top + (measureLine.Height / 2.0), chipTop + 32.0);
        Assert.Equal(Math.Floor(y) - 32, chipTop);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    public void PastMs_NonPositiveScroll_ShouldReturnZero(
        double pixelsPerMs)
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_scrollPixelsPerMs", pixelsPerMs);

        Assert.Equal(0.0, renderer.PastMs);
    }

    [Fact]
    public void Update_ShouldAdvanceAnimationAndDecayFlashAlpha()
    {
        var renderer = CreateReadyRenderer();
        var flashAlpha = new[] { 1.0f, 0.005f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f };
        ReflectionHelpers.SetPrivateField(renderer, "_laneFlashAlpha", flashAlpha);

        renderer.Update(0.1);

        Assert.Equal(100.0, ReflectionHelpers.GetPrivateField<double>(renderer, "_animationTimeMs"), 3);
        Assert.InRange(flashAlpha[0], 0.44f, 0.46f);
        Assert.Equal(0.0f, flashAlpha[1]);
    }

    [Fact]
    public void TriggerLaneFlash_WhenLaneIsValid_ShouldSetLaneAlphaToOne()
    {
        var renderer = CreateRenderer();
        var flashAlpha = ReflectionHelpers.GetPrivateField<float[]>(renderer, "_laneFlashAlpha");

        renderer.TriggerLaneFlash(3);

        Assert.Equal(1.0f, flashAlpha[3]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(PerformanceUILayout.LaneCount)]
    public void TriggerLaneFlash_WhenLaneIsInvalid_ShouldLeaveFlashAlphaUnchanged(int laneIndex)
    {
        var renderer = CreateRenderer();
        var flashAlpha = ReflectionHelpers.GetPrivateField<float[]>(renderer, "_laneFlashAlpha");
        flashAlpha[0] = 0.25f;

        renderer.TriggerLaneFlash(laneIndex);

        Assert.Equal(0.25f, flashAlpha[0]);
    }

    [Fact]
    public void DrawNotes_WhenRendererIsNotReady_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateRenderer();

        var exception = Record.Exception(() =>
            renderer.DrawNotes((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { new Note() }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawMeasureLines_WhenRendererIsNotReady_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateRenderer();

        var exception = Record.Exception(() => renderer.DrawMeasureLines(
            (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)),
            new[] { new MeasureLine { Bar = 0, TimeMs = 0.0 } },
            0.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawMeasureLines_WhenInputIsNull_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var spriteBatch =
            (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

        var exception = Record.Exception(() =>
        {
            renderer.DrawMeasureLines(null!, Array.Empty<MeasureLine>(), 0.0);
            renderer.DrawMeasureLines(spriteBatch, null!, 0.0);
        });

        Assert.Null(exception);
    }

    [Theory]
    [InlineData(-10000.0)]
    [InlineData(10000.0)]
    public void DrawMeasureLines_WhenLineIsOffscreen_ShouldReturnWithoutThrowing(
        double currentSongTimeMs)
    {
        var renderer = CreateReadyRenderer();
        var spriteBatch =
            (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

        var exception = Record.Exception(() => renderer.DrawMeasureLines(
            spriteBatch,
            new[] { new MeasureLine { Bar = 0, TimeMs = 0.0 } },
            currentSongTimeMs));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNote_WhenLaneIndexIsInvalid_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = -1, TimeMs = 1000.0 };

        var exception = Record.Exception(() =>
            renderer.DrawNote((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), note, 1000.0));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData(2500.0)]
    [InlineData(-4000.0)]
    public void DrawNote_WhenNoteIsOutsideVisibleRange_ShouldReturnWithoutThrowing(double currentSongTimeMs)
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = 0, TimeMs = 1000.0 };

        var exception = Record.Exception(() =>
            renderer.DrawNote((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), note, currentSongTimeMs));

        Assert.Null(exception);
    }

    [Fact]
    public void NoteAndOverlayCulling_ShouldKeepEdgesAndRejectOffscreenPositions()
    {
        var bottom = PerformanceUILayout.LaneHeight + 32.0;
        Assert.False(NoteRenderer.IsNoteOutsideVisibleRange(-32));
        Assert.True(NoteRenderer.IsNoteOutsideVisibleRange(-32.001));
        Assert.False(NoteRenderer.IsNoteOutsideVisibleRange(bottom));
        Assert.True(NoteRenderer.IsNoteOutsideVisibleRange(bottom + 0.001));
    }

    [Fact]
    public void DrawNote_WhenTextureUnavailableAndFallbackTextureMissing_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = 0, Channel = 0x13, TimeMs = 1000.0 };
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", null);
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", null);

        var exception = Record.Exception(() =>
            renderer.DrawNote((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), note, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNote_WhenSpriteColumnIsInvalidAndFallbackTextureMissing_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRendererWithValidSpriteTexture();
        var note = new Note { LaneIndex = 0, Channel = 0x99, TimeMs = 1000.0 };
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", null);

        var exception = Record.Exception(() =>
            renderer.DrawNote((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), note, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNoteOverlays_WhenRendererIsNotReady_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateRenderer();

        var exception = Record.Exception(() =>
            renderer.DrawNoteOverlays((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { new Note() }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNoteOverlays_WhenNoteUsesSnareOrTomOverlay_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = 3, Channel = 0x12, TimeMs = 1000.0 };

        var exception = Record.Exception(() =>
            renderer.DrawNoteOverlays((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { note }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNoteOverlays_WhenLaneIndexIsInvalid_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = -1, Channel = 0x13, TimeMs = 1000.0 };

        var exception = Record.Exception(() =>
            renderer.DrawNoteOverlays((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { note }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNoteOverlays_WhenTextureUnavailable_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRenderer();
        var note = new Note { LaneIndex = 0, Channel = 0x13, TimeMs = 1000.0 };
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", null);

        var exception = Record.Exception(() =>
            renderer.DrawNoteOverlays((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { note }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void DrawNoteOverlays_WhenSpriteColumnIsInvalid_ShouldReturnWithoutThrowing()
    {
        var renderer = CreateReadyRendererWithValidSpriteTexture();
        var note = new Note { LaneIndex = 0, Channel = 0x99, TimeMs = 1000.0 };

        var exception = Record.Exception(() =>
            renderer.DrawNoteOverlays((SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch)), new[] { note }, 1000.0));

        Assert.Null(exception);
    }

    [Fact]
    public void CheckAndReloadResources_WhenDrumTextureIsMissing_ShouldAttemptReloadAndLeaveTextureNull()
    {
        var renderer = CreateRenderer();
        var resourceManager = new Mock<IResourceManager>();
        var placeholder = new Mock<ITexture>();
        var missing = placeholder.Object;
        resourceManager.Setup(manager => manager.TryLoadTexture(TexturePath.DrumChips, out missing)).Returns(false);
        ReflectionHelpers.SetPrivateField(renderer, "_resourceManager", resourceManager.Object);
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D)));
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", null);

        ReflectionHelpers.InvokePrivateMethod(renderer, "CheckAndReloadResources");

        Assert.Null(ReflectionHelpers.GetPrivateField<ManagedSpriteTexture>(renderer, "_drumChipsTexture"));
        ReflectionHelpers.InvokePrivateMethod(renderer, "CheckAndReloadResources");
        resourceManager.Verify(manager => manager.TryLoadTexture(TexturePath.DrumChips, out missing), Times.Once);
        placeholder.Verify(t => t.Dispose(), Times.Once);
    }

    [Fact]
    public void CreateWhiteTexture_WhenGraphicsDeviceIsMissing_ShouldThrowInvalidOperationException()
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_graphicsDevice", null);

        var exception = Assert.Throws<TargetInvocationException>(() => ReflectionHelpers.InvokePrivateMethod(renderer, "CreateWhiteTexture"));

        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Theory]
    [InlineData(0x13, 0)]
    [InlineData(0x19, 1)]
    [InlineData(0x12, 2)]
    [InlineData(0x14, 3)]
    [InlineData(0x15, 4)]
    [InlineData(0x17, 5)]
    [InlineData(0x16, 6)]
    [InlineData(0x11, 7)]
    [InlineData(0x1C, 11)] // LBD Graphics type A draws left bass as LP
    [InlineData(0x1A, 9)]
    [InlineData(0x18, 10)]
    [InlineData(0x1B, 11)]
    [InlineData(0x99, -1)]
    public void GetSpriteColumnForChannel_ShouldReturnExpectedMapping(int channel, int expectedColumn)
    {
        var result = NoteRenderer.GetSpriteColumnForChannel(channel);

        Assert.Equal(expectedColumn, result);
    }

    [Fact]
    public void GetSpriteColumnForChannel_ColorCodedLeftBass_ShouldKeepTheLeftBassColumn()
    {
        Assert.Equal(8, NoteRenderer.GetSpriteColumnForChannel(0x1C, colorCodedLeftBass: true));
        Assert.Equal(11, NoteRenderer.GetSpriteColumnForChannel(0x1B, colorCodedLeftBass: true));
    }

    [Theory]
    [InlineData(0, 70)]
    [InlineData(1, 58)]
    [InlineData(2, 64)]
    [InlineData(3, 56)]
    [InlineData(4, 56)]
    [InlineData(5, 56)]
    [InlineData(6, 74)]
    [InlineData(7, 48)]
    [InlineData(8, 58)]
    [InlineData(9, 74)]
    [InlineData(10, 48)]
    [InlineData(11, 58)]
    [InlineData(99, 64)]
    public void GetSpriteWidthForColumn_ShouldReturnExpectedWidths(int columnIndex, int expectedWidth)
    {
        var result = NoteRenderer.GetSpriteWidthForColumn(columnIndex);

        Assert.Equal(expectedWidth, result);
    }

    [Theory]
    [InlineData(0x12, true)]
    [InlineData(0x14, true)]
    [InlineData(0x15, true)]
    [InlineData(0x17, true)]
    [InlineData(0x13, false)]
    public void IsSnareOrTomChannel_ShouldMatchExpectedChannels(int channel, bool expected)
    {
        var renderer = CreateRenderer();

        var result = ReflectionHelpers.InvokePrivateMethod<bool>(renderer, "IsSnareOrTomChannel", channel);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(0, false)]
    public void IsSnareOrTomLane_ShouldMatchExpectedLanes(int laneIndex, bool expected)
    {
        var renderer = CreateRenderer();

        var result = ReflectionHelpers.InvokePrivateMethod<bool>(renderer, "IsSnareOrTomLane", laneIndex);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(-1, 0, 64)]
    [InlineData(0, 0, 70)]
    [InlineData(1, 70, 58)]
    [InlineData(2, 128, 64)]
    [InlineData(11, 662, 58)]
    public void GetCustomSpriteSourceRectangleForColumn_ShouldUseExpectedOffsetsAndWidths(int columnIndex, int expectedX, int expectedWidth)
    {
        var result = NoteRenderer.GetCustomSpriteSourceRectangleForColumn(columnIndex);

        Assert.Equal(expectedX, result.X);
        Assert.Equal(expectedWidth, result.Width);
    }

    [Fact]
    public void Dispose_WhenRendererHasNoResources_ShouldMarkDisposed()
    {
        var renderer = CreateRenderer();

        renderer.Dispose();

        Assert.True(ReflectionHelpers.GetPrivateField<bool>(renderer, "_disposed"));
    }

    [Fact]
    public void Dispose_ShouldReleaseCachedWhitePixelReference_AndNotDisposeBorrowedRawPixel()
    {
        // HPA-796: the white pixel is borrowed from the cached ITexture; disposal releases
        // the reference and must leave the raw texture untouched.
        var renderer = CreateRenderer();
        var whitePixel = ReflectionHelpers.CreateUninitialized<Texture2D>();
        GC.SuppressFinalize(whitePixel);
        var whitePixelResource = new Mock<ITexture>();
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", whitePixel);
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTextureResource", whitePixelResource.Object);

        renderer.Dispose();

        whitePixelResource.Verify(resource => resource.RemoveReference(), Times.Once);
        whitePixelResource.Verify(resource => resource.Dispose(), Times.Never);
        Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(renderer, "_whiteTextureResource"));
        Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(renderer, "_whiteTexture"));
    }

    [Fact]
    public void CreateWhiteTexture_WhenReacquireThrows_ShouldClearPreviousResourceAndNotDoubleReleaseOnDispose()
    {
        var renderer = CreateRenderer();
        var oldPixel = ReflectionHelpers.CreateUninitialized<Texture2D>();
        GC.SuppressFinalize(oldPixel);
        var oldResource = new Mock<ITexture>();
        var resourceManager = new Mock<IResourceManager>();
        resourceManager.Setup(m => m.CreateTextureFromColor(Color.White))
            .Throws(new InvalidOperationException("cache-error"));
        ReflectionHelpers.SetPrivateField(renderer, "_resourceManager", resourceManager.Object);
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTextureResource", oldResource.Object);
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", oldPixel);

        var ex = Assert.Throws<TargetInvocationException>(
            () => ReflectionHelpers.InvokePrivateMethod(renderer, "CreateWhiteTexture"));

        Assert.IsType<InvalidOperationException>(ex.InnerException);
        Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(renderer, "_whiteTextureResource"));
        Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(renderer, "_whiteTexture"));

        renderer.Dispose();

        oldResource.Verify(r => r.RemoveReference(), Times.Once);
    }

    [Fact]
    public void LoadDrumChipsTexture_WhenSpriteConstructionThrows_ShouldReleaseReferenceAndLeaveTextureNull()
    {
        // A zero-width drum-chips texture yields spriteWidth == 0 (Width / 12 columns),
        // so ManagedSpriteTexture divides by zero during construction. The inner catch must
        // release the cache reference added by LoadTexture and rethrow; the outer catch then
        // swallows the rethrow and leaves _drumChipsTexture null.
        var renderer = CreateRenderer();
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        var zeroWidthTexture = CreateTrackingTexture(width: 0, height: 64);
        var baseTexture = new ManagedTexture(graphicsDevice, zeroWidthTexture, TexturePath.DrumChips);
        var resourceManager = new Mock<IResourceManager>();
        ITexture sheet = baseTexture;
        resourceManager.Setup(x => x.TryLoadTexture(TexturePath.DrumChips, out sheet)).Returns(true);
        ReflectionHelpers.SetPrivateField(renderer, "_graphicsDevice", graphicsDevice);
        ReflectionHelpers.SetPrivateField(renderer, "_resourceManager", resourceManager.Object);
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", null);

        var exception = Record.Exception(() =>
            ReflectionHelpers.InvokePrivateMethod(renderer, "LoadDrumChipsTexture"));

        // Outer catch swallows the rethrown exception.
        Assert.Null(exception);
        Assert.Null(ReflectionHelpers.GetPrivateField<ManagedSpriteTexture>(renderer, "_drumChipsTexture"));
    }

    [Fact]
    public void LoadDrumChipsTexture_WhenLoadTextureThrows_ShouldLeaveTextureNull()
    {
        // If the resource manager itself throws, the outer catch must swallow it and leave
        // _drumChipsTexture null rather than propagating.
        var renderer = CreateRenderer();
        var graphicsDevice = (GraphicsDevice)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDevice));
        var resourceManager = new Mock<IResourceManager>();
        resourceManager
            .Setup(x => x.TryLoadTexture(TexturePath.DrumChips, out It.Ref<ITexture>.IsAny))
            .Throws(new InvalidOperationException("load failed"));
        ReflectionHelpers.SetPrivateField(renderer, "_graphicsDevice", graphicsDevice);
        ReflectionHelpers.SetPrivateField(renderer, "_resourceManager", resourceManager.Object);
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", null);

        var exception = Record.Exception(() =>
            ReflectionHelpers.InvokePrivateMethod(renderer, "LoadDrumChipsTexture"));

        Assert.Null(exception);
        Assert.Null(ReflectionHelpers.GetPrivateField<ManagedSpriteTexture>(renderer, "_drumChipsTexture"));
    }

    private static TrackingTexture2D CreateTrackingTexture(int width, int height)
    {
        var texture = ReflectionHelpers.CreateUninitialized<TrackingTexture2D>();
        ReflectionHelpers.SetPrivateField(texture, "width", width);
        ReflectionHelpers.SetPrivateField(texture, "height", height);
        ReflectionHelpers.SetPrivateField(texture, "<TexelWidth>k__BackingField", 1f / Math.Max(1, width));
        ReflectionHelpers.SetPrivateField(texture, "<TexelHeight>k__BackingField", 1f / Math.Max(1, height));
        return texture;
    }

    private sealed class TrackingTexture2D : Texture2D
    {
        public TrackingTexture2D() : base(null!, 1, 1)
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }

    private static NoteRenderer CreateRenderer()
    {
        var renderer = ReflectionHelpers.CreateUninitialized<NoteRenderer>();
        ReflectionHelpers.SetPrivateField(renderer, "_lanePositions", new Vector2[PerformanceUILayout.LaneCount]);
        ReflectionHelpers.SetPrivateField(renderer, "_laneColors", Enumerable.Repeat(Color.White, PerformanceUILayout.LaneCount).ToArray());
        ReflectionHelpers.SetPrivateField(renderer, "_laneFlashAlpha", new float[PerformanceUILayout.LaneCount]);
        ReflectionHelpers.SetPrivateField(renderer, "_scrollPixelsPerMs", 0.5);
        ReflectionHelpers.SetPrivateField(renderer, "<EffectiveLookAheadMs>k__BackingField", 1200.0);
        ReflectionHelpers.SetPrivateField(renderer, "_disposed", false);
        return renderer;
    }

    private static NoteRenderer CreateReadyRenderer()
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_whiteTexture", (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D)));
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", (ManagedSpriteTexture)RuntimeHelpers.GetUninitializedObject(typeof(ManagedSpriteTexture)));
        return renderer;
    }

    private static NoteRenderer CreateReadyRendererWithValidSpriteTexture()
    {
        var renderer = CreateRenderer();
        ReflectionHelpers.SetPrivateField(renderer, "_drumChipsTexture", CreateSpriteTexture());
        return renderer;
    }

    private static ManagedSpriteTexture CreateSpriteTexture()
    {
        var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var spriteTexture = (ManagedSpriteTexture)RuntimeHelpers.GetUninitializedObject(typeof(ManagedSpriteTexture));
        ReflectionHelpers.SetPrivateField(spriteTexture, "_texture", texture);
        return spriteTexture;
    }
}
