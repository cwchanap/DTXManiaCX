using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using DTXMania.Game;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage
{
    [Trait("Category", "Unit")]
    public class SongTransitionStageFontLifecycleTests
    {
        [Fact]
        public void LoadLevelNumberFont_WhenSucceeds_ShouldReplaceOldFont()
        {
            var stage = CreateUninitializedStage();
            var resourceManager = new Mock<IResourceManager>();
            var oldFont = new Mock<IFont>();
            var newFont = new Mock<IFont>();

            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", 24))
                .Returns(newFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_levelNumberFont", oldFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadLevelNumberFont");

            oldFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Same(newFont.Object, ReflectionHelpers.GetPrivateField<IFont>(stage, "_levelNumberFont"));
        }

        [Fact]
        public void LoadLevelNumberFont_WhenFails_ShouldRestoreOldFont()
        {
            var stage = CreateUninitializedStage();
            var resourceManager = new Mock<IResourceManager>();
            var oldFont = new Mock<IFont>();

            resourceManager
                .Setup(x => x.LoadFont("NotoSerifJP", 24))
                .Throws(new InvalidOperationException("font missing"));
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_levelNumberFont", oldFont.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadLevelNumberFont");

            oldFont.Verify(x => x.RemoveReference(), Times.Never);
            Assert.Same(oldFont.Object, ReflectionHelpers.GetPrivateField<IFont>(stage, "_levelNumberFont"));
        }

        [Fact]
        public void Deactivate_ShouldReleaseAllFonts()
        {
            var stage = CreateUninitializedStage();
            var titleFont = new Mock<IFont>();
            var artistFont = new Mock<IFont>();
            var levelNumberFont = new Mock<IFont>();

            ReflectionHelpers.SetPrivateField(stage, "_titleFont", titleFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistFont", artistFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_levelNumberFont", levelNumberFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            titleFont.Verify(x => x.RemoveReference(), Times.Once);
            artistFont.Verify(x => x.RemoveReference(), Times.Once);
            levelNumberFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_levelNumberFont"));
        }

        private static SongTransitionStage CreateUninitializedStage()
        {
#pragma warning disable SYSLIB0050
            return (SongTransitionStage)FormatterServices.GetUninitializedObject(typeof(SongTransitionStage));
#pragma warning restore SYSLIB0050
        }

        [Fact]
        public void LoadDisplayFonts_WhenTitleFaceFails_ShouldStillLoadArtistFaceAndReleasePreviousFonts()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var oldTitle = new Mock<IFont>();
            var oldArtist = new Mock<IFont>();
            var loadedArtist = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=BrokenTitle",
                "Transition.TitleFontSize=31",
                "Transition.ArtistFontFamily=ArtistFace",
                "Transition.ArtistFontSize=19"
            }));
            resourceManager.Setup(value => value.LoadFont("BrokenTitle", 31))
                .Throws(new InvalidOperationException("title unavailable"));
            resourceManager.Setup(value => value.LoadFont("ArtistFace", 19))
                .Returns(loadedArtist.Object);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleDisplayFont", oldTitle.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistDisplayFont", oldArtist.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            oldTitle.Verify(value => value.RemoveReference(), Times.Once);
            oldArtist.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
            Assert.Same(loadedArtist.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistDisplayFont"));
        }

        [Fact]
        public void LoadDisplayFonts_WhenArtistFaceFails_ShouldKeepLoadedTitleFace()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var loadedTitle = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=TitleFace",
                "Transition.TitleFontSize=29",
                "Transition.ArtistFontFamily=BrokenArtist",
                "Transition.ArtistFontSize=18"
            }));
            resourceManager.Setup(value => value.LoadFont("TitleFace", 29))
                .Returns(loadedTitle.Object);
            resourceManager.Setup(value => value.LoadFont("BrokenArtist", 18))
                .Throws(new InvalidOperationException("artist unavailable"));

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            Assert.Same(loadedTitle.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistDisplayFont"));
        }

        [Fact]
        public void LoadDisplayFonts_ShouldLoadPlaybackProfileFontFromItsOwnRole()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var loadedProfile = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.PlaybackProfileFontFamily=ShareTechMono",
                "Transition.PlaybackProfileFontSize=18"
            }));
            resourceManager.Setup(value => value.LoadFont("ShareTechMono", 18))
                .Returns(loadedProfile.Object);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            Assert.Same(loadedProfile.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackProfileFont"));
            resourceManager.Verify(value => value.LoadFont("ShareTechMono", 18), Times.Once);
        }

        [Fact]
        public void LoadDisplayFonts_WhenPlaybackProfileFaceFails_ShouldKeepTitleAndArtist()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var loadedTitle = new Mock<IFont>();
            var loadedArtist = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=TitleFace",
                "Transition.TitleFontSize=40",
                "Transition.ArtistFontFamily=ArtistFace",
                "Transition.ArtistFontSize=24",
                "Transition.PlaybackProfileFontFamily=BrokenProfile",
                "Transition.PlaybackProfileFontSize=18"
            }));
            resourceManager.Setup(value => value.LoadFont("TitleFace", 40))
                .Returns(loadedTitle.Object);
            resourceManager.Setup(value => value.LoadFont("ArtistFace", 24))
                .Returns(loadedArtist.Object);
            resourceManager.Setup(value => value.LoadFont("BrokenProfile", 18))
                .Throws(new InvalidOperationException("profile font unavailable"));

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            Assert.Same(loadedTitle.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
            Assert.Same(loadedArtist.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistDisplayFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackProfileFont"));
        }

        [Fact]
        public void LoadDisplayFonts_WhenFaceIsFlaggedDefaultFallback_ShouldReleaseAndLeaveNull()
        {
            // A family that failed to load wraps the shared default asset;
            // it must not silently win the title role.
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var fallbackFont = new Mock<IFont>();
            fallbackFont.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=Orbitron",
                "Transition.TitleFontSize=31"
            }));
            resourceManager.Setup(value => value.LoadFont("Orbitron", 31))
                .Returns(fallbackFont.Object);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            fallbackFont.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
        }

        [Fact]
        public void LoadDisplayFonts_WhenFamilySubstitutes_ShouldReleaseAndLeaveNull()
        {
            // ManagedFont substitutes NotoSerifJP for unrecognized families
            // and records the real family in ResolvedFamily; the requested
            // "MissingTitle" face must be rejected, not adopted.
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var substituted = CreateManagedFontWithFamily("NotoSerifJP");
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=MissingTitle",
                "Transition.TitleFontSize=31"
            }));
            resourceManager.Setup(value => value.LoadFont("MissingTitle", 31))
                .Returns(substituted);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
            Assert.True(substituted.IsDisposed);
        }

        [Fact]
        public void LoadDisplayFonts_WhenResolvedFamilyMatches_ShouldKeepFont()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var themedFont = CreateManagedFontWithFamily("TitleFace");
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Transition.TitleFontFamily=TitleFace",
                "Transition.TitleFontSize=29"
            }));
            resourceManager.Setup(value => value.LoadFont("TitleFace", 29))
                .Returns(themedFont);

            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            Assert.Same(themedFont,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleDisplayFont"));
        }

        private static ManagedFont CreateManagedFontWithFamily(string? resolvedFamily)
        {
            var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
            return new ManagedFont(spriteFont, "TestFont", 18, FontStyle.Regular,
                isDefaultFontFallback: false, resolvedFamily: resolvedFamily);
        }

        [Fact]
        public void LoadDisplayFonts_WhenReloading_ShouldReleasePreviousPlaybackProfileFont()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var oldProfile = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager.SetupGet(value => value.CurrentTheme).Returns(SkinTheme.Empty);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", oldProfile.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadDisplayFonts");

            oldProfile.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackProfileFont"));
        }

        [Fact]
        public void Deactivate_WhenPlaybackProfileFontLoaded_ShouldReleaseIt()
        {
            var stage = CreateUninitializedStage();
            var profileFont = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_playbackProfileFont", profileFont.Object);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            profileFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackProfileFont"));
        }

        // HPA-736 merge review: the independent NotoSerifJP fallback faces are
        // stage-owned like every other font — loaded at the role sizes,
        // released on reload and on deactivation.

        [Fact]
        public void LoadSerifFallbackFonts_ShouldLoadNotoSerifJpAtRoleSizesAndReleasePrevious()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var oldTitleSerif = new Mock<IFont>();
            var oldArtistSerif = new Mock<IFont>();
            var serifTitle = new Mock<IFont>();
            var serifSmall = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .Setup(value => value.LoadFont("NotoSerifJP", SongTransitionUILayout.SongTitle.FontSize))
                .Returns(serifTitle.Object);
            resourceManager
                .Setup(value => value.LoadFont("NotoSerifJP", SongTransitionUILayout.Artist.FontSize))
                .Returns(serifSmall.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);
            ReflectionHelpers.SetPrivateField(stage, "_titleSerifFont", oldTitleSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistSerifFont", oldArtistSerif.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSerifFallbackFonts");

            oldTitleSerif.Verify(value => value.RemoveReference(), Times.Once);
            oldArtistSerif.Verify(value => value.RemoveReference(), Times.Once);
            Assert.Same(serifTitle.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleSerifFont"));
            Assert.Same(serifSmall.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistSerifFont"));
            // Artist and playback share the small role size.
            Assert.Same(serifSmall.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackSerifFont"));
        }

        [Fact]
        public void LoadSerifFallbackFonts_WhenOneLoadThrows_ShouldKeepTheOthers()
        {
            var stage = new SongTransitionStage(ReflectionHelpers.CreateGame());
            var serifSmall = new Mock<IFont>();
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .Setup(value => value.LoadFont("NotoSerifJP", SongTransitionUILayout.SongTitle.FontSize))
                .Throws(new InvalidOperationException("serif atlas missing"));
            resourceManager
                .Setup(value => value.LoadFont("NotoSerifJP", SongTransitionUILayout.Artist.FontSize))
                .Returns(serifSmall.Object);
            ReflectionHelpers.SetPrivateField(stage, "_resourceManager", resourceManager.Object);

            ReflectionHelpers.InvokePrivateMethod(stage, "LoadSerifFallbackFonts");

            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleSerifFont"));
            Assert.Same(serifSmall.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistSerifFont"));
            Assert.Same(serifSmall.Object,
                ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackSerifFont"));
        }

        [Fact]
        public void Deactivate_WhenSerifFallbackFontsLoaded_ShouldReleaseAll()
        {
            var stage = CreateUninitializedStage();
            var titleSerif = new Mock<IFont>();
            var artistSerif = new Mock<IFont>();
            var playbackSerif = new Mock<IFont>();
            ReflectionHelpers.SetPrivateField(stage, "_titleSerifFont", titleSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_artistSerifFont", artistSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_playbackSerifFont", playbackSerif.Object);
            ReflectionHelpers.SetPrivateField(stage, "_currentPhase", StagePhase.Normal);

            stage.Deactivate();

            titleSerif.Verify(x => x.RemoveReference(), Times.Once);
            artistSerif.Verify(x => x.RemoveReference(), Times.Once);
            playbackSerif.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_titleSerifFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_artistSerifFont"));
            Assert.Null(ReflectionHelpers.GetPrivateField<IFont>(stage, "_playbackSerifFont"));
        }

        [Fact]
        public void ResolvePlaybackProfileFontFamily_EmptyTheme_ShouldReturnEmpty()
        {
            Assert.Equal(string.Empty,
                SongTransitionStage.ResolvePlaybackProfileFontFamily(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackProfileFontSize_EmptyTheme_ShouldDefaultToArtistSize()
        {
            Assert.Equal(SongTransitionUILayout.Artist.FontSize,
                SongTransitionStage.ResolvePlaybackProfileFontSize(SkinTheme.Empty));
        }

        [Fact]
        public void ResolvePlaybackProfileFontFamilyAndSize_WithTheme_ShouldReturnConfiguredValues()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "Transition.PlaybackProfileFontFamily=ShareTechMono",
                "Transition.PlaybackProfileFontSize=18"
            });

            Assert.Equal("ShareTechMono",
                SongTransitionStage.ResolvePlaybackProfileFontFamily(theme));
            Assert.Equal(18, SongTransitionStage.ResolvePlaybackProfileFontSize(theme));
        }
    }
}
