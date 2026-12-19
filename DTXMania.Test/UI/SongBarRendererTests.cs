using Xunit;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.Config;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using System;
using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// Unit tests for SongBarRenderer component (Phase 4 enhancement)
    /// </summary>
    [Collection("GraphicsTests")]
    public class SongBarRendererTests : IDisposable
    {
        private readonly MockResourceManager? _resourceManager;
        private readonly TestGraphicsDeviceService _graphicsService;
        private readonly SongBarRenderer? _renderer;
        private readonly List<Texture2D> _fontTextures = new();
        private RenderTarget2D? _sharedRenderTarget;
        private readonly SongListNode _testSongNode;

        public SongBarRendererTests()
        {
            _graphicsService = new TestGraphicsDeviceService();
            try
            {
                if (_graphicsService.GraphicsDevice is { } graphicsDevice)
                {
                    _resourceManager = new MockResourceManager(graphicsDevice);
                    _sharedRenderTarget = new RenderTarget2D(graphicsDevice, 1024, 1024);
                    _renderer = new SongBarRenderer(graphicsDevice, _resourceManager, _sharedRenderTarget);
                    _renderer.SetFont(CreateTestFont());
                }
            }
            catch
            {
                Dispose();
                throw;
            }

            // Create test song and chart
            var testSong = new DTXMania.Game.Lib.Song.Entities.Song
            {
                Title = "Test Song",
                Artist = "Test Artist",
                Genre = "Test Genre"
            };

            var testChart = new SongChart
            {
                FilePath = "test.dtx",
                Bpm = 120.0,
                DrumLevel = 85,
                PreviewImage = "preview.png"
            };

            // Create test song node
            _testSongNode = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Test Song",
                DatabaseSong = testSong,
                DatabaseChart = testChart,
                Scores =
                [
                    new SongScore
                    {
                        Instrument = EInstrumentPart.DRUMS,
                        BestScore = 950000,
                        BestRank = 85,
                        BestAchievementRate = 75,
                        FullCombo = true,
                        PlayCount = 5
                    }
                ]
            };

        }
        [GraphicsFact]
        public void Constructor_WithNullGraphicsDevice_ShouldThrow()
        {
            // Arrange
            var graphicsDevice = _graphicsService.RequiredDevice;

            using var titleRT = new RenderTarget2D(graphicsDevice, 400, 24);

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => new SongBarRenderer(null, _resourceManager!, titleRT));
        }
        [GraphicsFact]
        public void Constructor_WithNullResourceManager_ShouldThrow()
        {
            // Arrange
            var graphicsDevice = _graphicsService.RequiredDevice;

            using var sharedRT = new RenderTarget2D(graphicsDevice, 512, 512);

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => new SongBarRenderer(graphicsDevice, null, sharedRT));
        }

        [GraphicsFact]
        public void Constructor_WithNullRenderTarget_ShouldThrow()
        {
            // Arrange
            var graphicsDevice = _graphicsService.RequiredDevice;

            // Act & Assert
            Assert.Throws<ArgumentNullException>(() => new SongBarRenderer(graphicsDevice, _resourceManager!, null));
        }

        [GraphicsFact]
        public void Constructor_ShouldLendCachedWhitePixelToGraphicsGenerator()
        {
            // HPA-796 positive propagation (GPU-only: the generator chain needs a live device):
            // the renderer owns the cached pixel (RemoveReference on Dispose) and lends the
            // SAME raw Texture2D to its DefaultGraphicsGenerator, which never allocates its own.
            var graphicsDevice = _graphicsService.RequiredDevice;
            using var sharedRT = new RenderTarget2D(graphicsDevice, 512, 512);
            using var renderer = new SongBarRenderer(graphicsDevice, _resourceManager!, sharedRT);

            var whitePixelResource = ReflectionHelpers.GetPrivateField<ITexture>(renderer, "_whitePixelResource");
            Assert.NotNull(whitePixelResource);

            var generator = ReflectionHelpers.GetPrivateField<DefaultGraphicsGenerator>(renderer, "_graphicsGenerator");
            Assert.NotNull(generator);
            Assert.Same(whitePixelResource.Texture, ReflectionHelpers.GetPrivateField<Texture2D>(generator, "_whitePixel"));
        }

        [GraphicsFact]
        public void RenderTitle_WithNullSongNode_ShouldReturnFalse()
        {
            using var target = Renderer.CreateTitleTarget();

            Assert.False(Renderer.RenderTitle(null!, target));
        }

        [GraphicsFact]
        public void RenderTitle_WithoutFont_ShouldReturnFalse()
        {
            using var renderer = new SongBarRenderer(_graphicsService.RequiredDevice, _resourceManager!, _sharedRenderTarget!);
            using var target = renderer.CreateTitleTarget();

            Assert.False(renderer.RenderTitle(_testSongNode, target));
        }

        [GraphicsFact]
        public void CreateTitleTarget_ShouldMatchTitleTextureSize()
        {
            using var target = Renderer.CreateTitleTarget();

            Assert.Equal(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.SongBars.TitleTextureWidth, target.Width);
            Assert.Equal(DTXMania.Game.Lib.UI.Layout.SongSelectionUILayout.SongBars.TitleTextureHeight, target.Height);
        }

        [GraphicsTheory]
        [InlineData(NodeType.Score)]
        [InlineData(NodeType.Box)]
        [InlineData(NodeType.BackBox)]
        [InlineData(NodeType.Random)]
        public void RenderTitle_ShouldDrawTextAndRestorePreviousRenderTarget(NodeType nodeType)
        {
            var graphicsDevice = _graphicsService.RequiredDevice;
            using var target = Renderer.CreateTitleTarget();
            using var outer = new RenderTarget2D(graphicsDevice, 4, 4);
            var node = new SongListNode
            {
                Type = nodeType,
                Title = nodeType == NodeType.Box ? "Test Box" : "Test Song"
            };

            graphicsDevice.SetRenderTarget(outer);
            try
            {
                Assert.True(Renderer.RenderTitle(node, target));

                var bindings = graphicsDevice.GetRenderTargets();
                Assert.Single(bindings);
                Assert.Same(outer, bindings[0].RenderTarget);
            }
            finally
            {
                graphicsDevice.SetRenderTarget(null);
            }

            var pixels = new Color[target.Width * target.Height];
            target.GetData(pixels);
            Assert.Contains(pixels, pixel => pixel.A > 0);
        }

        [GraphicsFact]
        public void GetClearLamp_WithScoreNode_ShouldReturnSharedGeneratorTexture()
        {
            var lamp = Renderer.GetClearLamp(_testSongNode, 0, PlaySpeedRange.Default);

            Assert.NotNull(lamp);
            // Same difficulty and status: the generator hands out the same texture.
            Assert.Same(lamp, Renderer.GetClearLamp(_testSongNode, 0, PlaySpeedRange.Default));
        }

        [GraphicsFact]
        public void GetClearLamp_WithNonScoreOrNullNode_ShouldReturnNull()
        {
            Assert.Null(Renderer.GetClearLamp(new SongListNode { Type = NodeType.Box, Title = "Test Box" }, 0, PlaySpeedRange.Default));
            Assert.Null(Renderer.GetClearLamp(null, 0, PlaySpeedRange.Default));
        }

        [GraphicsTheory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void GetClearLamp_WithDifferentDifficulties_ShouldReturnTexture(int difficulty)
        {
            Assert.NotNull(Renderer.GetClearLamp(_testSongNode, difficulty, PlaySpeedRange.Default));
        }

        private SongBarRenderer Renderer =>
            _renderer ?? throw _graphicsService.CreateMissingDeviceException();

        private SpriteFont CreateTestFont(int lineSpacing = 38)
        {
            var font = TestFontFactory.Create(_graphicsService.RequiredDevice, out var texture, lineSpacing);
            _fontTextures.Add(texture);
            return font;
        }



        [Fact]
        public void SongBarInfo_Defaults_ShouldRequestFirstLampRefresh()
        {
            var barInfo = new SongBarInfo { SongNode = _testSongNode };

            // -1 never matches a real difficulty, so the first update resolves a lamp.
            Assert.Equal(-1, barInfo.DifficultyLevel);
            Assert.Equal(PlaySpeedRange.Default, barInfo.PlaySpeedPercent);
            Assert.Null(barInfo.TitleTexture);
            Assert.Null(barInfo.PreviewImage);
            Assert.Null(barInfo.ClearLamp);
        }

        public void Dispose()
        {
            _renderer?.Dispose();
            _sharedRenderTarget?.Dispose();
            _sharedRenderTarget = null;
            foreach (var texture in _fontTextures)
                texture.Dispose();
            _fontTextures.Clear();
            _resourceManager?.Dispose();
            _graphicsService?.Dispose();
        }
    }
}
