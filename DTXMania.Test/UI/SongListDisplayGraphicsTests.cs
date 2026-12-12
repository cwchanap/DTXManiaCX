using Xunit;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Moq;
using System.Collections.Generic;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;
using SongScore = DTXMania.Game.Lib.Song.Entities.SongScore;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// GPU-opt-in tests for the SongListDisplay borrowed white pixel (HPA-796):
    /// InitializeEnhancedRendering must lend the display's WhitePixel to its own
    /// DefaultGraphicsGenerator instead of allocating a pixel.
    /// </summary>
    [Trait("Category", "UI")]
    [Collection("GraphicsTests")]
    public class SongListDisplayGraphicsTests : IDisposable
    {
        private readonly TestGraphicsDeviceService _graphicsService = new();
        private readonly List<Texture2D> _fontTextures = new();

        [GraphicsFact]
        public void InitializeEnhancedRendering_ShouldLendWhitePixelToGraphicsGenerator()
        {
            var graphicsDevice = _graphicsService.RequiredDevice;
            using var sharedRT = new RenderTarget2D(graphicsDevice, 512, 512);
            // Stand-in for the stage-owned pixel the display borrows and must pass through.
            using var borrowedPixel = new Texture2D(graphicsDevice, 1, 1);

            using var display = new SongListDisplay { WhitePixel = borrowedPixel };

            display.InitializeEnhancedRendering(graphicsDevice, new MockResourceManager(graphicsDevice), sharedRT);

            // The display's own generator borrows the same pixel.
            var displayGenerator = ReflectionHelpers.GetPrivateField<DefaultGraphicsGenerator>(display, "_graphicsGenerator");
            Assert.NotNull(displayGenerator);
            Assert.Same(borrowedPixel, ReflectionHelpers.GetPrivateField<Texture2D>(displayGenerator!, "_whitePixel"));
        }

        [GraphicsFact]
        public void InitializeEnhancedRendering_WhenReinitThrowsOnNullWhitePixel_ShouldClearDisposedGenerator()
        {
            var graphicsDevice = _graphicsService.RequiredDevice;
            using var sharedRT = new RenderTarget2D(graphicsDevice, 512, 512);
            using var borrowedPixel = new Texture2D(graphicsDevice, 1, 1);

            using var display = new SongListDisplay { WhitePixel = borrowedPixel };
            var resources = new MockResourceManager(graphicsDevice);
            display.InitializeEnhancedRendering(graphicsDevice, resources, sharedRT);
            Assert.NotNull(ReflectionHelpers.GetPrivateField<DefaultGraphicsGenerator>(display, "_graphicsGenerator"));

            display.WhitePixel = null!;
            Assert.Throws<System.ArgumentNullException>(() =>
                display.InitializeEnhancedRendering(graphicsDevice, resources, sharedRT));

            Assert.Null(ReflectionHelpers.GetPrivateField<DefaultGraphicsGenerator>(display, "_graphicsGenerator"));
        }

        // HPA-736: the pooled title path and the raw-SpriteFont draw paths need
        // a live device — pooled targets are real RenderTarget2Ds and the
        // SpriteFont ink goes through a begun SpriteBatch.

        private SpriteFont CreateTestFont()
        {
            return CreateTestFont(Color.White);
        }

        private SpriteFont CreateTestFont(Color atlasColor)
        {
            var font = TestFontFactory.Create(_graphicsService.RequiredDevice, atlasColor, out var texture);
            _fontTextures.Add(texture);
            return font;
        }

        /// <summary>
        /// Fallback font whose atlas is white except the U+2605 bookmark glyph,
        /// which samples a green texel — pixel readback can then prove the star
        /// (not the '?' default substitution) was actually drawn.
        /// </summary>
        private SpriteFont CreateBookmarkCapableFont()
        {
            var font = TestFontFactory.CreateWithAccentedGlyph(
                _graphicsService.RequiredDevice, Color.White, '★', Color.Lime,
                out var texture);
            _fontTextures.Add(texture);
            return font;
        }

        private static Mock<IFont> CoveringRoleFace(SpriteFont spriteFont)
        {
            var face = new Mock<IFont>();
            face.SetupGet(f => f.SpriteFont).Returns(spriteFont);
            face.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            return face;
        }

        private static int CountPixels(Color[] pixels, Func<Color, bool> predicate)
        {
            var count = 0;
            foreach (var pixel in pixels)
                if (predicate(pixel))
                    count++;
            return count;
        }

        [GraphicsFact]
        public void UpdateBarCache_ShouldRenderPooledTitleOnThemedFace_AndReusePooledTarget()
        {
            var graphicsDevice = _graphicsService.RequiredDevice;
            using var sharedRT = new RenderTarget2D(graphicsDevice, 512, 512);
            using var pixel = new Texture2D(graphicsDevice, 1, 1);
            pixel.SetData(new[] { Color.White });
            var resources = new MockResourceManager(graphicsDevice);

            // The themed face's atlas is red and the fallback font's is white:
            // pooled-title ink proves WHICH face rendered, not just that a
            // texture exists (red atlas * White node color = red ink; the
            // fallback would leave white ink).
            var themedFace = CoveringRoleFace(CreateTestFont(Color.Red));
            using var display = new SongListDisplay
            {
                WhitePixel = pixel,
                Font = CreateTestFont(),
                BarTitleFont = themedFace.Object
            };
            display.InitializeEnhancedRendering(graphicsDevice, resources, sharedRT);

            var songs = new List<SongListNode>
            {
                new() { Type = NodeType.Score, Title = "Song A", Scores = new SongScore?[5] },
                new() { Type = NodeType.Score, Title = "Song B", Scores = new SongScore?[5] }
            };
            display.CurrentList = songs;
            display.Activate();
            display.Update(0);

            var barCache = ReflectionHelpers.GetPrivateField<Dictionary<SongListNode, SongBarInfo>>(display, "_barCache");
            var infoA = barCache[songs[0]];
            var infoB = barCache[songs[1]];
            // The themed face covered the titles, so the cache entries kept it
            // and the pooled render targets were produced through RenderTitle.
            Assert.Same(themedFace.Object, infoA.TitleFace);
            Assert.Same(themedFace.Object, infoB.TitleFace);
            Assert.True(infoA.TitleRenderAttempted);
            Assert.NotNull(infoA.TitleTexture);
            Assert.NotNull(infoB.TitleTexture);
            var pooledTitles = new HashSet<ITexture> { infoA.TitleTexture!, infoB.TitleTexture! };

            // Pixel proof: the pooled target's ink is the themed face's red
            // atlas, never the fallback's white.
            AssertTitleTargetInkIsRed(infoA.TitleTexture!);
            AssertTitleTargetInkIsRed(infoB.TitleTexture!);

            // A different list evicts A's entries; their targets return to the pool.
            display.CurrentList = new List<SongListNode>
            {
                new() { Type = NodeType.Score, Title = "Other", Scores = new SongScore?[5] }
            };
            display.Update(0);
            Assert.DoesNotContain(songs[0], barCache.Keys);

            // Back on the songs the pooled targets are rented again — the pool
            // is LIFO, so either evicted wrapper may serve either bar — and
            // the re-rendered ink is still the themed face's.
            display.CurrentList = songs;
            display.Update(0);
            Assert.Contains(barCache[songs[0]].TitleTexture!, pooledTitles);
            Assert.Contains(barCache[songs[1]].TitleTexture!, pooledTitles);
            AssertTitleTargetInkIsRed(barCache[songs[0]].TitleTexture!);
            AssertTitleTargetInkIsRed(barCache[songs[1]].TitleTexture!);
        }

        private static void AssertTitleTargetInkIsRed(ITexture titleTexture)
        {
            var renderTarget = Assert.IsType<RenderTarget2D>(
                Assert.IsType<ManagedTexture>(titleTexture).Texture);
            var pixels = new Color[renderTarget.Width * renderTarget.Height];
            renderTarget.GetData(pixels);
            Assert.True(CountPixels(pixels, p => p.R > 180 && p.G < 100 && p.B < 100 && p.A > 200) > 0,
                "Expected red ink from the themed face's atlas in the pooled title target");
            Assert.True(CountPixels(pixels, p => p.R > 200 && p.G > 200 && p.B > 200 && p.A > 200) == 0,
                "Fallback white-atlas ink must not appear in the pooled title target");
        }

        [GraphicsFact]
        public void DrawBarInfoWithPerspective_RawSpriteFontMode_ShouldDrawOnSelectedFaces_AndKeepBookmarkOnFallback()
        {
            var graphicsDevice = _graphicsService.RequiredDevice;
            // Three distinguishable atlases prove WHICH face carried each ink:
            //   title face = red, artist face = blue, fallback font = white
            //   whose '★' glyph alone samples a green texel (the '?' default
            //   would render gold through the white texel instead).
            var fallbackFont = CreateBookmarkCapableFont();
            var titleFace = CoveringRoleFace(CreateTestFont(Color.Red));
            var artistFace = CoveringRoleFace(CreateTestFont(Color.Blue));
            var managedFont = new Mock<IFont>();

            // ManagedFont first (it would null _font), then Font — the display
            // ends in raw SpriteFont mode with a managed face still attached,
            // so any managed draw is a mode leak the verifies below catch.
            using var display = new SongListDisplay
            {
                ManagedFont = managedFont.Object,
                Font = fallbackFont,
                BarTitleFont = titleFace.Object,
                ArtistFont = artistFace.Object
            };
            var node = new SongListNode
            {
                Type = NodeType.Score,
                Title = "Song",
                DatabaseSong = new SongEntity { Artist = "APEX", IsBookmarked = true },
                Scores = new SongScore?[5]
            };
            var barInfo = new SongBarInfo
            {
                SongNode = node,
                BarType = BarType.Score,
                TitleString = "Song",
                TitleFace = titleFace.Object
            };

            // Draw into a render target so the ink can be read back: title ink
            // must be the red title face, artist ink the blue artist face, and
            // the bookmark star the fallback font's green accent texel.
            using var target = new RenderTarget2D(graphicsDevice, 1280, 720);
            var previousTargets = graphicsDevice.GetRenderTargets();
            try
            {
                graphicsDevice.SetRenderTarget(target);
                graphicsDevice.Clear(Color.Transparent);
                using var spriteBatch = new SpriteBatch(graphicsDevice);
                spriteBatch.Begin();
                try
                {
                    ReflectionHelpers.InvokePrivateMethod(display, "DrawBarInfoWithPerspective",
                        spriteBatch, barInfo, new Rectangle(665, 269, 510, 48), true, true, 1f, 1f);
                }
                finally
                {
                    spriteBatch.End();
                }
            }
            finally
            {
                graphicsDevice.SetRenderTargets(previousTargets);
            }

            var pixels = new Color[target.Width * target.Height];
            target.GetData(pixels);

            // Title: red atlas * selected Yellow tint = red ink. White-atlas
            // fallback would leave yellow ink; assert both directions.
            Assert.True(CountPixels(pixels, p => p.R > 180 && p.G < 100 && p.B < 100 && p.A > 200) > 0,
                "Expected red title ink from the themed title face");
            Assert.True(CountPixels(pixels, p => p.R > 200 && p.G > 200 && p.B < 100 && p.A > 200) == 0,
                "Fallback-font title ink (yellow) must not appear");

            // Artist: blue atlas * LightGray*0.8 tint, alpha-blended over the
            // cleared target → ~(0,0,134,204); the fallback's gray ink lands
            // ~(134,134,134,204). The tint's ~204 alpha halves the RGB under
            // SrcAlpha blending, so thresholds sit below the blended values.
            Assert.True(CountPixels(pixels, p => p.B > 100 && p.R < 100 && p.G < 120 && p.A > 150) > 0,
                "Expected blue artist ink from the themed artist face");
            Assert.True(CountPixels(pixels,
                    p => p.R > 60 && p.R < 230 && Math.Abs(p.G - p.R) < 12 && Math.Abs(p.B - p.R) < 12 && p.A > 150) == 0,
                "Fallback-font artist ink (gray) must not appear");

            // Bookmark: the fallback font's '★' samples the green accent texel
            // (* Gold tint = green ink). A '?' substitution would leave gold
            // ink through the white texel; no bookmark at all leaves nothing.
            Assert.True(CountPixels(pixels, p => p.G > 140 && p.R < 120 && p.B < 120 && p.A > 200) > 0,
                "Expected green accent ink proving the U+2605 glyph drew through the fallback font");
            Assert.True(CountPixels(pixels, p => p.R > 200 && p.G > 150 && p.B < 100 && p.A > 200) == 0,
                "Substituted-glyph gold ink must not appear");

            // The artist caption's coverage probe ran on the themed face, and
            // the managed face drew nothing — title, artist and the bookmark
            // glyph all stayed on the raw SpriteFont path.
            artistFace.Verify(f => f.SupportsCharacter('A'), Times.Once);
            managedFont.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>()), Times.Never);
            managedFont.Verify(f => f.DrawString(It.IsAny<SpriteBatch>(), It.IsAny<string>(),
                It.IsAny<Vector2>(), It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(),
                It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()), Times.Never);
        }

        public void Dispose()
        {
            foreach (var texture in _fontTextures)
                texture.Dispose();
            _fontTextures.Clear();
            _graphicsService.Dispose();
        }
    }
}
