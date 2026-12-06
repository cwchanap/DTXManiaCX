using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using Microsoft.Xna.Framework;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    [Trait("Category", "Unit")]
    public class TabModeArtTests
    {
        private static Mock<ITexture> Texture(int width, int height)
        {
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.Width).Returns(width);
            texture.SetupGet(t => t.Height).Returns(height);
            return texture;
        }

        private static SkinTheme ThemeWithAllArt() => SkinTheme.Parse(new[]
        {
            "Tab.StripTexture=Graphics/7_Tab_strip.png",
            "Tab.PanelTexture=Graphics/7_Tab_panel.png",
            "Tab.HitLineTexture=Graphics/7_Tab_hitline.png",
            "Tab.HitBurstTexture=Graphics/7_Tab_hitburst.png",
            "Tab.HitFlareTexture=Graphics/7_Tab_hitflare.png",
            "Tab.HitCapTexture=Graphics/7_Tab_hitcap.png",
            "Tab.ComboRingTexture=Graphics/7_Tab_comboring.png",
            "Tab.MissPuffTexture=Graphics/7_Tab_misspuff.png",
        });

        private static void Loads(Mock<IResourceManager> resourceManager, string path, ITexture texture)
        {
            var value = texture;
            resourceManager.Setup(r => r.TryLoadTexture(path, out value)).Returns(true);
        }

        [Fact]
        public void Load_WhenThemeNamesNoTabArt_ShouldLoadNothing()
        {
            var resourceManager = new Mock<IResourceManager>(MockBehavior.Strict);

            var art = TabModeArt.Load(resourceManager.Object, SkinTheme.Empty);

            Assert.Null(art.Strip);
            Assert.Null(art.Panel);
            Assert.Null(art.HitLine);
            Assert.Null(art.HitBurst);
            Assert.Null(art.HitFlare);
            Assert.Null(art.HitCap);
            Assert.Null(art.ComboRing);
            Assert.Null(art.MissPuff);
        }

        [Fact]
        public void Load_WhenResourceManagerOrThemeIsMissing_ShouldReturnNone()
        {
            Assert.Same(TabModeArt.None, TabModeArt.Load(null, ThemeWithAllArt()));
            Assert.Same(TabModeArt.None, TabModeArt.Load(new Mock<IResourceManager>().Object, null));
        }

        [Fact]
        public void Load_WhenLoadTextureReturnsNull_ShouldLeaveSlotEmpty()
        {
            var resourceManager = new Mock<IResourceManager>();
            ITexture missing = null;
            resourceManager.Setup(r => r.TryLoadTexture(It.IsAny<string>(), out missing)).Returns(false);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Null(art.Strip);
            Assert.Null(art.Panel);
            Assert.Null(art.HitLine);
            Assert.Null(art.HitBurst);
            Assert.Null(art.HitFlare);
            Assert.Null(art.HitCap);
            Assert.Null(art.ComboRing);
            Assert.Null(art.MissPuff);
        }

        [Fact]
        public void Load_WhenThemeNamesValidTextures_ShouldHoldEachSlot()
        {
            var strip = Texture(1280, 290);
            var panel = Texture(128, 128);
            var hitLine = Texture(64, 290);
            var resourceManager = new Mock<IResourceManager>();
            var stripResult = strip.Object;
            var panelResult = panel.Object;
            var hitLineResult = hitLine.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_strip.png", out stripResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_panel.png", out panelResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitline.png", out hitLineResult)).Returns(true);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Same(strip.Object, art.Strip);
            Assert.Same(panel.Object, art.Panel);
            Assert.Same(hitLine.Object, art.HitLine);
        }

        [Fact]
        public void Load_WhenThemeNamesAllEightSlots_ShouldHoldEachSlot()
        {
            var strip = Texture(1280, 290);
            var panel = Texture(128, 128);
            var hitLine = Texture(64, 290);
            var burst = Texture(256, 256);
            var flare = Texture(256, 256);
            var cap = Texture(128, 32);
            var ring = Texture(256, 256);
            var puff = Texture(128, 128);
            var resourceManager = new Mock<IResourceManager>();
            Loads(resourceManager, "Graphics/7_Tab_strip.png", strip.Object);
            Loads(resourceManager, "Graphics/7_Tab_panel.png", panel.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitline.png", hitLine.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitburst.png", burst.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitflare.png", flare.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitcap.png", cap.Object);
            Loads(resourceManager, "Graphics/7_Tab_comboring.png", ring.Object);
            Loads(resourceManager, "Graphics/7_Tab_misspuff.png", puff.Object);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Same(strip.Object, art.Strip);
            Assert.Same(panel.Object, art.Panel);
            Assert.Same(hitLine.Object, art.HitLine);
            Assert.Same(burst.Object, art.HitBurst);
            Assert.Same(flare.Object, art.HitFlare);
            Assert.Same(cap.Object, art.HitCap);
            Assert.Same(ring.Object, art.ComboRing);
            Assert.Same(puff.Object, art.MissPuff);
        }

        [Fact]
        public void Load_WhenOptionalLayersAreMissingOrInvalid_ShouldKeepValidSlotsAndRejectTheInvalidOne()
        {
            var strip = Texture(1280, 290);
            var burst = Texture(256, 256);
            var fallback = Texture(1, 1);
            var resourceManager = new Mock<IResourceManager>();
            Loads(resourceManager, "Graphics/7_Tab_strip.png", strip.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitburst.png", burst.Object);
            var fallbackResult = fallback.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitcap.png", out fallbackResult)).Returns(false);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Same(strip.Object, art.Strip);
            Assert.Same(burst.Object, art.HitBurst);
            // Optional textures that fail to load stay empty.
            Assert.Null(art.HitFlare);
            Assert.Null(art.ComboRing);
            Assert.Null(art.MissPuff);
            // The 1x1 fallback is disposed and its slot stays empty.
            Assert.Null(art.HitCap);
            fallback.Verify(t => t.Dispose(), Times.Once);
        }

        [Fact]
        public void Load_WhenALateOptionalAcquisitionThrows_ShouldReleaseEveryAcquisitionAndPreserveTheFailure()
        {
            var strip = Texture(1280, 290);
            var hitLine = Texture(64, 290);
            var burst = Texture(256, 256);
            var ring = new Mock<ITexture>();
            var failure = new InvalidOperationException("ring dimensions");
            ring.SetupGet(t => t.Width).Throws(failure);
            var resourceManager = new Mock<IResourceManager>();
            Loads(resourceManager, "Graphics/7_Tab_strip.png", strip.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitline.png", hitLine.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitburst.png", burst.Object);
            var ringResult = ring.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_comboring.png", out ringResult)).Returns(true);

            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
                TabModeArt.Load(resourceManager.Object, ThemeWithAllArt())));

            strip.Verify(t => t.RemoveReference(), Times.Once);
            hitLine.Verify(t => t.RemoveReference(), Times.Once);
            burst.Verify(t => t.RemoveReference(), Times.Once);
            ring.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Load_WhenTwoKeysShareACachedTexture_ShouldOwnOneReferencePerAcquisition()
        {
            var shared = Texture(256, 256);
            var resourceManager = new Mock<IResourceManager>();
            var sharedResult = shared.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitburst.png", out sharedResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitflare.png", out sharedResult)).Returns(true);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Same(shared.Object, art.HitBurst);
            Assert.Same(shared.Object, art.HitFlare);

            art.Release();

            shared.Verify(t => t.RemoveReference(), Times.Exactly(2));
        }

        [Fact]
        public void Load_WhenLaterTextureValidationThrows_ShouldReleaseEveryAcquiredTexture()
        {
            var strip = Texture(1280, 290);
            var panel = new Mock<ITexture>();
            var failure = new InvalidOperationException("panel dimensions");
            panel.SetupGet(t => t.Width).Throws(failure);
            var resourceManager = new Mock<IResourceManager>();
            var stripResult = strip.Object;
            var panelResult = panel.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_strip.png", out stripResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_panel.png", out panelResult)).Returns(true);

            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
                TabModeArt.Load(resourceManager.Object, ThemeWithAllArt())));

            strip.Verify(t => t.RemoveReference(), Times.Once);
            panel.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Load_WhenTextureIsOnePixelFallback_ShouldDisposeItAndLeaveSlotEmpty()
        {
            var fallback = Texture(1, 1);
            var panel = Texture(128, 128);
            var resourceManager = new Mock<IResourceManager>();
            var fallbackResult = fallback.Object;
            var panelResult = panel.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_strip.png", out fallbackResult)).Returns(false);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_panel.png", out panelResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitline.png", out It.Ref<ITexture>.IsAny)).Throws(new InvalidOperationException("missing"));

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            Assert.Null(art.Strip);
            fallback.Verify(t => t.Dispose(), Times.Once);
            Assert.Same(panel.Object, art.Panel);
            Assert.Null(art.HitLine);
        }

        [Theory]
        [InlineData(1, 290)]
        [InlineData(1280, 1)]
        public void Load_WhenFileTextureIsOnePixelThin_ShouldReleaseItWithoutDisposing(int width, int height)
        {
            var thinLine = Texture(width, height);
            var resourceManager = new Mock<IResourceManager>();
            var thinLineResult = thinLine.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitline.png", out thinLineResult)).Returns(true);

            var art = TabModeArt.Load(resourceManager.Object, SkinTheme.Parse(new[]
            {
                "Tab.HitLineTexture=Graphics/7_Tab_hitline.png",
            }));

            Assert.Null(art.HitLine);
            thinLine.Verify(t => t.RemoveReference(), Times.Once);
            thinLine.Verify(t => t.Dispose(), Times.Never);
        }

        [Fact]
        public void Release_WhenSomeSlotsAreEmpty_ShouldReleaseOnlyHeldTextures()
        {
            var panel = Texture(128, 128);
            var resourceManager = new Mock<IResourceManager>();
            var panelResult = panel.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_panel.png", out panelResult)).Returns(true);
            var art = TabModeArt.Load(resourceManager.Object, SkinTheme.Parse(new[]
            {
                "Tab.PanelTexture=Graphics/7_Tab_panel.png",
            }));

            art.Release();
            TabModeArt.None.Release();

            panel.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Release_ShouldRemoveEveryHeldReference()
        {
            var strip = Texture(1280, 290);
            var panel = Texture(128, 128);
            var hitLine = Texture(64, 290);
            var resourceManager = new Mock<IResourceManager>();
            var stripResult = strip.Object;
            var panelResult = panel.Object;
            var hitLineResult = hitLine.Object;
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_strip.png", out stripResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_panel.png", out panelResult)).Returns(true);
            resourceManager.Setup(r => r.TryLoadTexture("Graphics/7_Tab_hitline.png", out hitLineResult)).Returns(true);
            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            art.Release();

            strip.Verify(t => t.RemoveReference(), Times.Once);
            panel.Verify(t => t.RemoveReference(), Times.Once);
            hitLine.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Release_WhenMultipleRemovalsThrow_ShouldReleaseEverySlotAndRethrowTheFirstFailure()
        {
            var strip = Texture(1280, 290);
            var panel = Texture(128, 128);
            var hitLine = Texture(64, 290);
            var hitBurst = Texture(256, 256);
            var hitFlare = Texture(256, 256);
            var hitCap = Texture(128, 32);
            var comboRing = Texture(256, 256);
            var missPuff = Texture(128, 128);
            var firstFailure = new InvalidOperationException("strip release");
            var secondFailure = new InvalidOperationException("burst release");
            strip.Setup(t => t.RemoveReference()).Throws(firstFailure);
            hitBurst.Setup(t => t.RemoveReference()).Throws(secondFailure);
            var resourceManager = new Mock<IResourceManager>();
            Loads(resourceManager, "Graphics/7_Tab_strip.png", strip.Object);
            Loads(resourceManager, "Graphics/7_Tab_panel.png", panel.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitline.png", hitLine.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitburst.png", hitBurst.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitflare.png", hitFlare.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitcap.png", hitCap.Object);
            Loads(resourceManager, "Graphics/7_Tab_comboring.png", comboRing.Object);
            Loads(resourceManager, "Graphics/7_Tab_misspuff.png", missPuff.Object);
            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            // The FIRST failure (strip, not the later burst failure) is the one rethrown.
            Assert.Same(firstFailure, Assert.Throws<InvalidOperationException>(art.Release));

            strip.Verify(t => t.RemoveReference(), Times.Once);
            panel.Verify(t => t.RemoveReference(), Times.Once);
            hitLine.Verify(t => t.RemoveReference(), Times.Once);
            hitBurst.Verify(t => t.RemoveReference(), Times.Once);
            hitFlare.Verify(t => t.RemoveReference(), Times.Once);
            hitCap.Verify(t => t.RemoveReference(), Times.Once);
            comboRing.Verify(t => t.RemoveReference(), Times.Once);
            missPuff.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Load_WhenUncachedTextureValidationThrows_ShouldDisposeItAndPreserveOriginalFailure()
        {
            var fallback = new Mock<ITexture>();
            var failure = new InvalidOperationException("dimensions");
            fallback.SetupGet(t => t.Width).Throws(failure);
            fallback.Setup(t => t.Dispose()).Throws(new InvalidOperationException("cleanup"));
            var resources = new Mock<IResourceManager>();
            var value = fallback.Object;
            resources.Setup(r => r.TryLoadTexture("Graphics/7_Tab_strip.png", out value)).Returns(false);

            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
                TabModeArt.Load(resources.Object, ThemeWithAllArt())));
            fallback.Verify(t => t.Dispose(), Times.Once);
            fallback.Verify(t => t.RemoveReference(), Times.Never);
        }

        [Fact]
        public void GetNineSlice_ShouldKeepCornersAndStretchEdgesAndCenter()
        {
            var sources = new Rectangle[9];
            var destinations = new Rectangle[9];

            TabModeArt.GetNineSlice(new Rectangle(16, 12, 864, 70), 256, 256, 24, sources, destinations);

            // Quarter-size source corners: 64 px of a 256 px plate.
            Assert.Equal(new Rectangle(0, 0, 64, 64), sources[0]);
            Assert.Equal(new Rectangle(64, 64, 128, 128), sources[4]);
            Assert.Equal(new Rectangle(192, 192, 64, 64), sources[8]);

            Assert.Equal(new Rectangle(16, 12, 24, 24), destinations[0]);
            Assert.Equal(new Rectangle(40, 12, 816, 24), destinations[1]);
            Assert.Equal(new Rectangle(40, 36, 816, 22), destinations[4]);
            Assert.Equal(new Rectangle(856, 58, 24, 24), destinations[8]);
        }

        [Fact]
        public void GetNineSlice_WhenSourceIsNotSquare_ShouldSplitEachAxisByItsOwnQuarter()
        {
            var sources = new Rectangle[9];
            var destinations = new Rectangle[9];

            TabModeArt.GetNineSlice(new Rectangle(16, 12, 864, 70), 256, 64, 24, sources, destinations);

            // 256x64 plate: 64 px borders on X, 16 px on Y.
            Assert.Equal(new Rectangle(0, 0, 64, 16), sources[0]);
            Assert.Equal(new Rectangle(64, 16, 128, 32), sources[4]);
            Assert.Equal(new Rectangle(192, 48, 64, 16), sources[8]);
            foreach (var source in sources)
            {
                Assert.True(source.Width > 0 && source.Height > 0, $"invalid source {source}");
            }
        }

        [Fact]
        public void GetNineSlice_WhenRectIsShorterThanTwoCorners_ShouldClampCornerToHalfHeight()
        {
            var sources = new Rectangle[9];
            var destinations = new Rectangle[9];

            TabModeArt.GetNineSlice(new Rectangle(195, 258, 1069, 24), 256, 256, 24, sources, destinations);

            Assert.Equal(new Rectangle(195, 258, 12, 12), destinations[0]);
            Assert.Equal(0, destinations[4].Height);
            Assert.Equal(new Rectangle(1252, 270, 12, 12), destinations[8]);
        }

        [Fact]
        public void Release_CalledTwice_ShouldRemoveEachReferenceOnlyOnce()
        {
            var strip = Texture(1280, 290);
            var burst = Texture(256, 256);
            var resourceManager = new Mock<IResourceManager>();
            Loads(resourceManager, "Graphics/7_Tab_strip.png", strip.Object);
            Loads(resourceManager, "Graphics/7_Tab_hitburst.png", burst.Object);

            var art = TabModeArt.Load(resourceManager.Object, ThemeWithAllArt());

            art.Release();
            art.Release();

            strip.Verify(t => t.RemoveReference(), Times.Once);
            burst.Verify(t => t.RemoveReference(), Times.Once);
        }
    }
}
