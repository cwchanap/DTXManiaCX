using System;
using System.Linq;
using System.Runtime.CompilerServices;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// Unit tests for PadRenderer component
    /// Tests pad visual state management without requiring graphics rendering
    /// </summary>
    [Trait("Category", "Performance")]
    public class PadRendererTests
    {
        private sealed record SpriteSheetDrawCall(Rectangle Destination, Rectangle Source, Color Tint, ITexture Texture, float Depth);
        private sealed record FallbackDrawCall(Rectangle Destination, Color Color);

        private sealed class TestablePadRenderer : PadRenderer
        {
            public List<SpriteSheetDrawCall> SpriteSheetDrawCalls { get; } = new();
            public List<FallbackDrawCall> FallbackDrawCalls { get; } = new();

            public TestablePadRenderer(GraphicsDevice graphicsDevice, IResourceManager resourceManager, bool followsNx = false)
                : base(graphicsDevice, resourceManager, followsNx)
            {
            }

            protected override void DrawPadSpriteCore(ITexture texture, SpriteBatch spriteBatch, Rectangle destination, Rectangle source, Color tint, float depth)
            {
                SpriteSheetDrawCalls.Add(new SpriteSheetDrawCall(destination, source, tint, texture, depth));
            }

            protected override void DrawFallbackTextureCore(SpriteBatch spriteBatch, Texture2D texture, Rectangle destination, Color color)
            {
                FallbackDrawCalls.Add(new FallbackDrawCall(destination, color));
            }
        }

        [Fact]
        public void Constructor_NullGraphicsDevice_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            Assert.Throws<ArgumentNullException>(() => new PadRenderer(null, null));
        }

        [Fact]
        public void Constructor_NullResourceManager_ThrowsArgumentNullException()
        {
            var graphicsDevice = CreateGraphicsDeviceStub();

            Assert.Throws<ArgumentNullException>(() => new PadRenderer(graphicsDevice, null!));
        }

        [Fact]
        public void PadVisual_StateEnum_HasCorrectValues()
        {
            // Arrange & Act
            var idleState = PadState.Idle;
            var pressedState = PadState.Pressed;

            // Assert
            Assert.Equal(0, (int)idleState);
            Assert.Equal(1, (int)pressedState);
        }

        [Fact]
        public void PadVisual_Constructor_InitializesWithIdleState()
        {
            // Arrange & Act
            var padVisual = new PadVisual();

            // Assert
            Assert.Equal(PadState.Idle, padVisual.State);
            Assert.Equal(0.0, padVisual.TimePressed);
        }

        [Fact]
        public void PadVisual_SetState_UpdatesCorrectly()
        {
            // Arrange
            var padVisual = new PadVisual();

            // Act
            padVisual.State = PadState.Pressed;
            padVisual.TimePressed = 50.0;

            // Assert
            Assert.Equal(PadState.Pressed, padVisual.State);
            Assert.Equal(50.0, padVisual.TimePressed);
        }

        [Fact]
        public void TriggerPadPress_WhenLaneIsValid_ShouldSetPadPressedAndResetTimer()
        {
            var renderer = CreateRenderer();
            var visuals = GetPadVisuals(renderer);
            visuals[4].TimePressed = 32.5;

            renderer.TriggerPadPress(4, isJudgedHit: false);

            Assert.Equal(PadState.Pressed, visuals[4].State);
            Assert.Equal(0.0, visuals[4].TimePressed);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(PerformanceUILayout.LaneCount)]
        public void TriggerPadPress_WhenLaneIsInvalid_ShouldLeavePadVisualsUnchanged(int laneIndex)
        {
            var renderer = CreateRenderer();
            var visuals = GetPadVisuals(renderer);
            visuals[2].State = PadState.Pressed;
            visuals[2].TimePressed = 12.0;

            renderer.TriggerPadPress(laneIndex);

            Assert.Equal(PadState.Pressed, visuals[2].State);
            Assert.Equal(12.0, visuals[2].TimePressed);
        }

        [Fact]
        public void Update_WhenPressedPadExceedsJudgedDuration_ShouldResetToIdle()
        {
            var renderer = CreateRenderer();
            var visuals = GetPadVisuals(renderer);
            visuals[1].State = PadState.Pressed;
            visuals[1].TimePressed = 0.0;

            renderer.Update(0.1);

            Assert.Equal(PadState.Idle, visuals[1].State);
            Assert.Equal(0.0, visuals[1].TimePressed);
        }

        [Fact]
        public void Update_WhenPressedPadDurationIsBelowThreshold_ShouldRemainPressed()
        {
            var renderer = CreateRenderer();
            var visuals = GetPadVisuals(renderer);
            visuals[1].State = PadState.Pressed;

            renderer.Update(0.05);

            Assert.Equal(PadState.Pressed, visuals[1].State);
            Assert.Equal(50.0, visuals[1].TimePressed, 3);
        }

        [Fact]
        public void Draw_WhenSpriteBatchIsNull_ShouldReturnWithoutThrowing()
        {
            var renderer = CreateRenderer();

            var exception = Record.Exception(() => renderer.Draw(null!));

            Assert.Null(exception);
        }

        [Fact]
        public void Constructor_WhenAlternateTexturePathSucceeds_ShouldLoadSpriteSheetAndCalculateCells()
        {
            var resourceManager = new Mock<IResourceManager>(MockBehavior.Strict);
            resourceManager.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Empty);
            var spriteSheet = new Mock<ITexture>();
            spriteSheet.SetupGet(x => x.Width).Returns(400);
            spriteSheet.SetupGet(x => x.Height).Returns(150);
            ITexture missingTexture = null;
            var spriteSheetResult = spriteSheet.Object;
            resourceManager.Setup(x => x.TryLoadTexture(TexturePath.PadCaps, out missingTexture)).Returns(false);
            resourceManager.Setup(x => x.TryLoadTexture("Graphics/ScreenPlayDrums/7_PadCaps.png", out spriteSheetResult)).Returns(true);

            var renderer = new PadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);

            Assert.Same(spriteSheet.Object, ReflectionHelpers.GetPrivateField<ITexture>(renderer, "_padSpriteSheet"));
            Assert.Equal(4, ReflectionHelpers.GetPrivateField<int>(renderer, "_spriteColumns"));
            Assert.Equal(100, ReflectionHelpers.GetPrivateField<int>(renderer, "_cellWidth"));
            Assert.Equal(50, ReflectionHelpers.GetPrivateField<int>(renderer, "_cellHeight"));
            resourceManager.Verify(x => x.TryLoadTexture(TexturePath.PadCaps, out It.Ref<ITexture>.IsAny), Times.Once);
            resourceManager.Verify(x => x.TryLoadTexture("Graphics/ScreenPlayDrums/7_PadCaps.png", out It.Ref<ITexture>.IsAny), Times.Once);
        }

        [Fact]
        public void Constructor_WhenCalculateCellDimensionsThrows_ShouldClearSpriteSheet()
        {
            var resourceManager = new Mock<IResourceManager>();
            var spriteSheet = new Mock<ITexture>();
            spriteSheet.SetupGet(x => x.Width).Throws(new InvalidOperationException("width failed"));
            var spriteSheetResult = spriteSheet.Object;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out spriteSheetResult)).Returns(true);

            var renderer = new PadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);

            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture>(renderer, "_padSpriteSheet"));
        }

        [Fact]
        public void CalculateCellDimensions_WhenSpriteSheetLoaded_ShouldUseExpectedGrid()
        {
            var renderer = CreateRenderer();
            var spriteSheet = new Mock<ITexture>();
            spriteSheet.SetupGet(x => x.Width).Returns(400);
            spriteSheet.SetupGet(x => x.Height).Returns(150);
            ReflectionHelpers.SetPrivateField(renderer, "_padSpriteSheet", spriteSheet.Object);

            ReflectionHelpers.InvokePrivateMethod(renderer, "CalculateCellDimensions");

            Assert.Equal(4, ReflectionHelpers.GetPrivateField<int>(renderer, "_spriteColumns"));
            Assert.Equal(100, ReflectionHelpers.GetPrivateField<int>(renderer, "_cellWidth"));
            Assert.Equal(50, ReflectionHelpers.GetPrivateField<int>(renderer, "_cellHeight"));
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(1, 1, 0)]
        [InlineData(2, 1, 2)]
        [InlineData(3, 0, 1)]
        [InlineData(4, 1, 1)]
        [InlineData(5, 0, 2)]
        [InlineData(6, 2, 1)]
        [InlineData(7, 3, 1)]
        [InlineData(8, 2, 0)]
        [InlineData(9, 3, 0)]
        [InlineData(99, -1, -1)]
        public void GetSpritePositionForLane_ShouldReturnExpectedMapping(int laneIndex, int expectedColumn, int expectedRow)
        {
            var result = PerformanceUILayout.DrumPads.GetSpritePositionForLane(laneIndex);

            Assert.Equal((expectedColumn, expectedRow), result);
        }

        [Fact]
        public void Dispose_ShouldReleaseSpriteSheetAndMarkRendererDisposed()
        {
            var renderer = CreateRenderer();
            var spriteSheet = new Mock<ITexture>();
            ReflectionHelpers.SetPrivateField(renderer, "_padSpriteSheet", spriteSheet.Object);

            renderer.Dispose();

            spriteSheet.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<ITexture?>(renderer, "_padSpriteSheet"));
            Assert.True(ReflectionHelpers.GetPrivateField<bool>(renderer, "_disposed"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-20)]
        public void Draw_WhenSpriteSheetAvailable_ShouldDrawSpriteSheetPadsForAllLanes(int offset)
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(x => x.CurrentTheme)
                .Returns(SkinTheme.Parse(new[] { $"Performance.PadOffsetY={offset}" }));
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            var renderer = new TestablePadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
            var spriteSheet = new Mock<ITexture>();
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            ReflectionHelpers.SetPrivateField(renderer, "_padSpriteSheet", spriteSheet.Object);
            ReflectionHelpers.SetPrivateField(renderer, "_cellWidth", 100);
            ReflectionHelpers.SetPrivateField(renderer, "_cellHeight", 50);
            ReflectionHelpers.SetPrivateField(renderer, "_spriteColumns", 4);
            GetPadVisuals(renderer)[0].State = PadState.Pressed;

            renderer.Draw(spriteBatch);

            Assert.Equal(PerformanceUILayout.LaneCount, renderer.SpriteSheetDrawCalls.Count);
            Assert.Empty(renderer.FallbackDrawCalls);
            Assert.Equal(new Rectangle(0, 0, 100, 50), renderer.SpriteSheetDrawCalls[0].Source);
            Assert.Equal(Color.White * 1.5f, renderer.SpriteSheetDrawCalls[0].Tint);
            Assert.Equal(new Rectangle(336, 570 + offset, 96, 96), renderer.SpriteSheetDrawCalls[1].Destination);
            Assert.True(renderer.SpriteSheetDrawCalls[1].Destination.Bottom > PerformanceUILayout.Gauge.FramePosition.Y);
        }

        [Fact]
        public void Draw_WhenSpriteSheetAvailable_ShouldUseNxPadRowDestinations()
        {
            var expectedDestinations = new[]
            {
                new Rectangle(263, 570, 96, 96),
                new Rectangle(336, 570, 96, 96),
                new Rectangle(396, 570, 96, 96),
                new Rectangle(446, 570, 96, 96),
                new Rectangle(510, 570, 96, 96),
                new Rectangle(565, 570, 96, 96),
                new Rectangle(622, 570, 96, 96),
                new Rectangle(672, 570, 96, 96),
                new Rectangle(735, 570, 96, 96),
                new Rectangle(791, 570, 96, 96)
            };
            var resourceManager = new Mock<IResourceManager>();
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            var renderer = new TestablePadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
            var spriteSheet = new Mock<ITexture>();
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            ReflectionHelpers.SetPrivateField(renderer, "_padSpriteSheet", spriteSheet.Object);
            ReflectionHelpers.SetPrivateField(renderer, "_cellWidth", 96);
            ReflectionHelpers.SetPrivateField(renderer, "_cellHeight", 96);
            ReflectionHelpers.SetPrivateField(renderer, "_spriteColumns", 4);

            renderer.Draw(spriteBatch);

            Assert.Equal(expectedDestinations, renderer.SpriteSheetDrawCalls.Select(call => call.Destination).ToArray());
        }

        private static (TestablePadRenderer Renderer, Mock<ITexture> Pads, Mock<ITexture> Flush) CreateNxRenderer(
            bool followsNx = true, bool hasFlush = true)
        {
            var pads = new Mock<ITexture>();
            pads.SetupGet(x => x.Width).Returns(384);
            pads.SetupGet(x => x.Height).Returns(288);
            var flush = new Mock<ITexture>();
            var resources = new Mock<IResourceManager>();
            var padsResult = pads.Object;
            var flushResult = flush.Object;
            resources.Setup(x => x.TryLoadTexture(TexturePath.PadCaps, out padsResult)).Returns(true);
            resources.Setup(x => x.TryLoadTexture(TexturePath.PadFlush, out flushResult)).Returns(hasFlush);
            return (new TestablePadRenderer(CreateGraphicsDeviceStub(), resources.Object, followsNx), pads, flush);
        }

        [Fact]
        public void Draw_NxHitPad_ShouldDipAndLightUpInTheLaneColor()
        {
            var (renderer, pads, flush) = CreateNxRenderer();
            var batch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            renderer.TriggerPadPress(5);
            renderer.Update(0.048);
            renderer.Draw(batch);

            var lit = Assert.Single(renderer.SpriteSheetDrawCalls, call => call.Texture == flush.Object);
            var pad = Assert.Single(renderer.SpriteSheetDrawCalls,
                call => call.Texture == pads.Object && call.Source == lit.Source);
            Assert.Equal(new Rectangle(565, 570 + 11, 96, 96), pad.Destination);
            Assert.Equal(pad.Destination, lit.Destination);
            Assert.Equal(new Rectangle(0, 192, 96, 96), lit.Source);
            Assert.Equal(Color.White, pad.Tint);
            Assert.Equal(Color.White * (200 / 255f), lit.Tint);
            Assert.True(lit.Depth < pad.Depth);

            renderer.SpriteSheetDrawCalls.Clear();
            renderer.Update(0.1);
            renderer.Draw(batch);

            Assert.Equal(PerformanceUILayout.LaneCount, renderer.SpriteSheetDrawCalls.Count);
            Assert.All(renderer.SpriteSheetDrawCalls, call => Assert.Equal(570, call.Destination.Y));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void Draw_OfflineOrSkinWithoutLitPads_ShouldKeepThePlainPress(bool followsNx, bool hasFlush)
        {
            var (renderer, pads, flush) = CreateNxRenderer(followsNx, hasFlush);
            var batch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            renderer.TriggerPadPress(0);
            renderer.Update(0.048);
            renderer.Draw(batch);

            Assert.All(renderer.SpriteSheetDrawCalls, call => Assert.Same(pads.Object, call.Texture));
            Assert.Equal(Color.White * 1.5f, renderer.SpriteSheetDrawCalls[0].Tint);
            Assert.Equal(570, renderer.SpriteSheetDrawCalls[0].Destination.Y);
            flush.Verify(x => x.Dispose(), followsNx ? Times.Once : Times.Never);
        }

        [Theory]
        [InlineData(0, 0, 1)]
        [InlineData(8, 2, 1)]
        [InlineData(40, 10, 200 / 255f)]
        [InlineData(48, 11, 200 / 255f)]
        [InlineData(56, 10, 150 / 255f)]
        [InlineData(108, 4, 0)]
        [InlineData(136, 0, 0)]
        public void NxPadMotion_ShouldFollowNxSteps(double ms, int dip, float alpha)
        {
            Assert.Equal(dip, PadRenderer.NxDip(ms));
            Assert.Equal(alpha, PadRenderer.NxFlushAlpha(ms), 3);
        }

        [Fact]
        public void Draw_WhenCellDimensionsInvalid_ShouldUseFallbackPads()
        {
            var resourceManager = new Mock<IResourceManager>();
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            resourceManager.Setup(x => x.CreateTextureFromColor(Color.White)).Returns(CreateWhitePixelResource().Object);
            var renderer = new TestablePadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
            var spriteSheet = new Mock<ITexture>();
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            ReflectionHelpers.SetPrivateField(renderer, "_padSpriteSheet", spriteSheet.Object);
            ReflectionHelpers.SetPrivateField(renderer, "_cellWidth", 0);
            ReflectionHelpers.SetPrivateField(renderer, "_cellHeight", 0);

            renderer.Draw(spriteBatch);

            Assert.Empty(renderer.SpriteSheetDrawCalls);
            Assert.Equal(PerformanceUILayout.LaneCount, renderer.FallbackDrawCalls.Count);
            resourceManager.Verify(x => x.CreateTextureFromColor(Color.White), Times.Once);
        }

        [Fact]
        public void Draw_WhenSpriteSheetMissing_ShouldDrawFallbackPadsForAllLanes()
        {
            var resourceManager = new Mock<IResourceManager>();
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            var whitePixelResource = CreateWhitePixelResource();
            resourceManager.Setup(x => x.CreateTextureFromColor(Color.White)).Returns(whitePixelResource.Object);
            var renderer = new TestablePadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));
            GetPadVisuals(renderer)[2].State = PadState.Pressed;

            renderer.Draw(spriteBatch);

            Assert.Empty(renderer.SpriteSheetDrawCalls);
            Assert.Equal(PerformanceUILayout.LaneCount, renderer.FallbackDrawCalls.Count);
            resourceManager.Verify(x => x.CreateTextureFromColor(Color.White), Times.Once);
            Assert.Equal(Color.Red, renderer.FallbackDrawCalls[2].Color);
            Assert.Equal(Color.Yellow, renderer.FallbackDrawCalls[0].Color);
        }

        [Fact]
        public void Draw_WhenCachedWhitePixelHasNullTexture_ShouldAcquireOnlyOnce()
        {
            var resourceManager = new Mock<IResourceManager>();
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            var emptyPixelResource = new Mock<ITexture>();
            resourceManager.Setup(x => x.CreateTextureFromColor(Color.White)).Returns(emptyPixelResource.Object);
            var renderer = new TestablePadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
            var spriteBatch = (SpriteBatch)RuntimeHelpers.GetUninitializedObject(typeof(SpriteBatch));

            renderer.Draw(spriteBatch);
            renderer.Draw(spriteBatch);

            Assert.Empty(renderer.FallbackDrawCalls);
            resourceManager.Verify(x => x.CreateTextureFromColor(Color.White), Times.Once);
        }

        /// <summary>
        /// HPA-796: fixture-owned managed pixel replacing the deleted CreateFallbackTextureCore
        /// seam — the renderer acquires it lazily through CreateTextureFromColor.
        /// </summary>
        private static Mock<ITexture> CreateWhitePixelResource()
        {
#pragma warning disable SYSLIB0050
            var rawPixel = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
#pragma warning restore SYSLIB0050
            // Uninitialized MonoGame stubs must never be finalized (host crash).
            GC.SuppressFinalize(rawPixel);
            var resource = new Mock<ITexture>();
            resource.SetupGet(t => t.Texture).Returns(rawPixel);
            return resource;
        }

        private static PadRenderer CreateRenderer()
        {
            var resourceManager = new Mock<IResourceManager>();
            ITexture missingPadSheet = null;
            resourceManager.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out missingPadSheet)).Returns(false);
            return new PadRenderer(CreateGraphicsDeviceStub(), resourceManager.Object);
        }

        private static Microsoft.Xna.Framework.Graphics.GraphicsDevice CreateGraphicsDeviceStub()
        {
            return (Microsoft.Xna.Framework.Graphics.GraphicsDevice)RuntimeHelpers.GetUninitializedObject(
                typeof(Microsoft.Xna.Framework.Graphics.GraphicsDevice));
        }

        private static PadVisual[] GetPadVisuals(PadRenderer renderer)
        {
            return ReflectionHelpers.GetPrivateField<PadVisual[]>(renderer, "_padVisuals")!;
        }
    }
}
