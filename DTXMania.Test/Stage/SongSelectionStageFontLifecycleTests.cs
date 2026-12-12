using DTXMania.Game.Lib.Stage;
using DTXMania.Game;
using DTXMania.Game.Lib.Resources;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using System;
using Xunit;
using DTXMania.Test.TestData;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using System.Runtime.CompilerServices;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class SongSelectionStageFontLifecycleTests
    {
        [Fact]
        public void Deactivate_WhenFontLoaded_ShouldReleaseFontReference()
        {
            var stage = SongSelectionStageTestFactory.CreateStage();
            var mockFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_font", mockFont.Object);

            stage.Deactivate();

            mockFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
        }

        [Fact]
        public void Activate_WhenRenderTargetInitFails_ShouldReleaseFontAndThrow()
        {
            var mockResourceManager = new Mock<IResourceManager>();
            var mockFont = new Mock<IFont>();
            mockResourceManager
                .Setup(x => x.LoadFont(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<FontStyle>()))
                .Returns(mockFont.Object);

            var game = ReflectionHelpers.CreateGame(mockResourceManager.Object);
            // Activation subscribes to library publications (HPA-801); wire a
            // throwaway game-owned library so the render-target failure surfaces.
            ReflectionHelpers.SetPrivateField(game, "_songLibrary", new SongLibrary(new SongDatabase(Path.Combine(
                Path.GetTempPath(), $"songselect_font_{Guid.NewGuid():N}.db"))));
            var stage = new TestableSongSelectionStage(game, new InvalidOperationException("RT init failed"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", mockResourceManager.Object);

            var ex = Assert.Throws<InvalidOperationException>(() => stage.Activate());

            Assert.Equal("RT init failed", ex.Message);
            mockFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_font"));
            // Graphics resources should be null after cleanup in catch block
            Assert.Null(ReflectionHelpers.GetPrivateField<SpriteBatch>(stage, "_spriteBatch"));
            Assert.Null(ReflectionHelpers.GetPrivateField<Texture2D>(stage, "_whitePixel"));
        }

        private class TestableSongSelectionStage : SongSelectionStage
        {
            private readonly Exception _renderTargetException;

            public TestableSongSelectionStage(BaseGame game, Exception renderTargetException) : base(game)
            {
                _renderTargetException = renderTargetException;
            }

            protected override void InitializeGraphicsResources()
            {
                // Skip graphics-dependent initialization for unit testing
            }

            protected override void InitializeStageRenderTargets()
            {
                throw _renderTargetException;
            }
        }

        [Fact]
        public void InitializeUI_WithThemedHistoryFont_ShouldLoadAndRetainConfiguredFace()
        {
            var resourceManager = new Mock<IResourceManager>();
            var historyFont = new Mock<IFont>();
            var uiFont = new Mock<IFont>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "SongSelect.HistoryFontFamily=ShareTechMono",
                "SongSelect.HistoryFontSize=18",
                "SongSelect.HistoryTextScale=1.0"
            }));
            resourceManager.Setup(value => value.LoadFont("ShareTechMono", 18))
                .Returns(historyFont.Object);
            var stage = CreateStage(resourceManager);

            ReflectionHelpers.InvokePrivateMethod(stage, "InitializeUI", uiFont.Object);

            Assert.Same(historyFont.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_historyFont"));
            resourceManager.Verify(value => value.LoadFont("ShareTechMono", 18), Times.Once);
        }

        [Fact]
        public void InitializeUI_WhenThemedHistoryFontFails_ShouldContinueWithSharedFont()
        {
            var resourceManager = new Mock<IResourceManager>();
            var uiFont = new Mock<IFont>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "SongSelect.HistoryFontFamily=BrokenHistory",
                "SongSelect.HistoryFontSize=21"
            }));
            resourceManager.Setup(value => value.LoadFont("BrokenHistory", 21))
                .Throws(new System.InvalidOperationException("history font unavailable"));
            var stage = CreateStage(resourceManager);

            var exception = Record.Exception(() =>
                ReflectionHelpers.InvokePrivateMethod(stage, "InitializeUI", uiFont.Object));

            Assert.Null(exception);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_historyFont"));
            resourceManager.Verify(value => value.LoadFont("BrokenHistory", 21), Times.Once);
        }

        private static SongSelectionStage CreateStage(Mock<IResourceManager> resourceManager)
        {
            var game = new Mock<IStageGame>();
            game.SetupGet(value => value.GraphicsDevice)
                .Returns(ReflectionHelpers.CreateUninitialized<GraphicsDevice>());
            game.SetupGet(value => value.ResourceManager).Returns(resourceManager.Object);

            var stage = ReflectionHelpers.CreateUninitialized<SongSelectionStage>();
            ReflectionHelpers.SetPrivateField(stage, "_game", game.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            return stage;
        }

        private static ManagedFont CreateManagedFontWithFamily(string? resolvedFamily)
        {
            var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
            return new ManagedFont(spriteFont, "TestFont", 18, FontStyle.Regular,
                isDefaultFontFallback: false, resolvedFamily: resolvedFamily);
        }

        // HPA-736: the song-bar title, artist caption and PLAY/PITCH profile
        // each resolve an optional themed role face in Activate; every role is
        // independently nullable so one failure never costs the others, and
        // Deactivate releases each acquired reference.

        [Fact]
        public void TryLoadThemedFont_WhenFamilyIsEmpty_ShouldReturnNullWithoutLoading()
        {
            var resourceManager = new Mock<IResourceManager>();
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", string.Empty, 14);

            Assert.Null(font);
            resourceManager.Verify(
                value => value.LoadFont(It.IsAny<string>(), It.IsAny<int>()),
                Times.Never);
        }

        [Fact]
        public void TryLoadThemedFont_WhenLoadSucceeds_ShouldReturnAcquiredFont()
        {
            var resourceManager = new Mock<IResourceManager>();
            var themedFont = new Mock<IFont>();
            resourceManager.Setup(value => value.LoadFont("Orbitron", 18))
                .Returns(themedFont.Object);
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", "Orbitron", 18);

            Assert.Same(themedFont.Object, font);
            resourceManager.Verify(value => value.LoadFont("Orbitron", 18), Times.Once);
        }

        [Fact]
        public void TryLoadThemedFont_WhenLoadThrows_ShouldReturnNull()
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.Setup(value => value.LoadFont("BrokenFace", 18))
                .Throws(new InvalidOperationException("font unavailable"));
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", "BrokenFace", 18);

            Assert.Null(font);
        }

        [Fact]
        public void TryLoadThemedFont_WhenFontIsFlaggedDefaultFallback_ShouldReleaseAndReturnNull()
        {
            // A family that failed to load wraps the shared default asset;
            // the requested face must not silently win the role.
            var resourceManager = new Mock<IResourceManager>();
            var fallbackFont = new Mock<IFont>();
            fallbackFont.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            resourceManager.Setup(value => value.LoadFont("Orbitron", 18))
                .Returns(fallbackFont.Object);
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", "Orbitron", 18);

            Assert.Null(font);
            fallbackFont.Verify(value => value.RemoveReference(), Times.Once);
        }

        [Fact]
        public void TryLoadThemedFont_WhenFamilySubstitutes_ShouldReleaseAndReturnNull()
        {
            // ManagedFont silently substitutes NotoSerifJP for unrecognized
            // families and records the real family in ResolvedFamily; the
            // requested "MissingFamily" face must be rejected, not adopted.
            var resourceManager = new Mock<IResourceManager>();
            var substituted = CreateManagedFontWithFamily("NotoSerifJP");
            resourceManager.Setup(value => value.LoadFont("MissingFamily", 18))
                .Returns(substituted);
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", "MissingFamily", 18);

            Assert.Null(font);
            Assert.True(substituted.IsDisposed);
        }

        [Fact]
        public void TryLoadThemedFont_WhenResolvedFamilyMatches_ShouldReturnAcquiredFont()
        {
            var resourceManager = new Mock<IResourceManager>();
            var themedFont = CreateManagedFontWithFamily("Orbitron");
            resourceManager.Setup(value => value.LoadFont("Orbitron", 18))
                .Returns(themedFont);
            var stage = CreateStage(resourceManager);

            var font = ReflectionHelpers.InvokePrivateMethod<IFont?>(
                stage, "TryLoadThemedFont", "Orbitron", 18);

            Assert.Same(themedFont, font);
        }

        [Fact]
        public void Deactivate_WhenRoleFontsLoaded_ShouldReleaseEveryReference()
        {
            var stage = SongSelectionStageTestFactory.CreateStage();
            var barTitleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var profileFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_barTitleFont", barTitleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", artistFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", profileFont.Object);

            stage.Deactivate();

            barTitleFont.Verify(x => x.RemoveReference(), Times.Once);
            artistFont.Verify(x => x.RemoveReference(), Times.Once);
            profileFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_barTitleFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackProfileFont"));
        }
    }
}
