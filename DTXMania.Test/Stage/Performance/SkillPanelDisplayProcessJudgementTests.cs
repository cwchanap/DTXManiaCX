using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.Helpers.TestFontFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage.Performance
{
    [Collection("ManagedFont")]
    [Trait("Category", "Unit")]
    public class SkillPanelDisplayTextureTests
    {
        static SkillPanelDisplay CreateDisplay() => CreateUninitialized<SkillPanelDisplay>();

        static void SetField(object target, string name, object value) =>
            SetPrivateField(target, name, value);

        static T GetField<T>(object target, string name) =>
            GetPrivateField<T>(target, name)!;

        static T? InvokeStatic<T>(string methodName, params object[] args)
        {
            var method = typeof(SkillPanelDisplay).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(method);
            return (T?)method!.Invoke(null, args);
        }

        #region GetSmallRateSourceRectangle Tests

        [Theory]
        [InlineData('0')]
        [InlineData('1')]
        [InlineData('2')]
        [InlineData('3')]
        [InlineData('4')]
        [InlineData('5')]
        [InlineData('6')]
        [InlineData('7')]
        [InlineData('8')]
        [InlineData('9')]
        public void GetSmallRateSourceRectangle_Digit_ShouldReturnRect(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetSmallRateSourceRectangle", ch);

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal((ch - '0') * 20, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(20, rect.Width);
            Assert.Equal(26, rect.Height);
        }

        [Fact]
        public void GetSmallRateSourceRectangle_Percent_ShouldReturnRect()
        {
            var result = InvokeStatic<Rectangle?>("GetSmallRateSourceRectangle", '%');

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal(200, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(20, rect.Width);
            Assert.Equal(26, rect.Height);
        }

        [Fact]
        public void GetSmallRateSourceRectangle_Dot_ShouldReturnRect()
        {
            var result = InvokeStatic<Rectangle?>("GetSmallRateSourceRectangle", '.');

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal(210, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(10, rect.Width);
            Assert.Equal(26, rect.Height);
        }

        [Theory]
        [InlineData('a')]
        [InlineData(' ')]
        [InlineData('-')]
        public void GetSmallRateSourceRectangle_InvalidChar_ShouldReturnNull(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetSmallRateSourceRectangle", ch);

            Assert.Null(result);
        }

        #endregion

        #region GetLargeRateSourceRectangle Tests

        [Theory]
        [InlineData('0')]
        [InlineData('5')]
        [InlineData('9')]
        public void GetLargeRateSourceRectangle_Digit_ShouldReturnRect(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetLargeRateSourceRectangle", ch);

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal((ch - '0') * 28, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(28, rect.Width);
            Assert.Equal(42, rect.Height);
        }

        [Fact]
        public void GetLargeRateSourceRectangle_Dot_ShouldReturnRect()
        {
            var result = InvokeStatic<Rectangle?>("GetLargeRateSourceRectangle", '.');

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal(280, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(10, rect.Width);
            Assert.Equal(42, rect.Height);
        }

        [Theory]
        [InlineData('a')]
        [InlineData('-')]
        public void GetLargeRateSourceRectangle_InvalidChar_ShouldReturnNull(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetLargeRateSourceRectangle", ch);

            Assert.Null(result);
        }

        #endregion

        #region GetLevelNumberSourceRectangle Tests

        [Theory]
        [InlineData('0')]
        [InlineData('5')]
        [InlineData('9')]
        public void GetLevelNumberSourceRectangle_Digit_ShouldReturnRect(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetLevelNumberSourceRectangle", ch);

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal((ch - '0') * 16, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(16, rect.Width);
            Assert.Equal(32, rect.Height);
        }

        [Fact]
        public void GetLevelNumberSourceRectangle_Dot_ShouldReturnRect()
        {
            var result = InvokeStatic<Rectangle?>("GetLevelNumberSourceRectangle", '.');

            Assert.NotNull(result);
            var rect = result!.Value;
            Assert.Equal(160, rect.X);
            Assert.Equal(0, rect.Y);
            Assert.Equal(5, rect.Width);
            Assert.Equal(32, rect.Height);
        }

        [Theory]
        [InlineData('-')]
        [InlineData('a')]
        public void GetLevelNumberSourceRectangle_InvalidChar_ShouldReturnNull(char ch)
        {
            var result = InvokeStatic<Rectangle?>("GetLevelNumberSourceRectangle", ch);

            Assert.Null(result);
        }

        #endregion

        #region TryLoadTexture Tests

        [Fact]
        public void TryLoadTexture_WhenLoadSucceeds_ShouldReturnTexture()
        {
            var mockTexture = new Mock<ITexture>();
            var mockResourceManager = new Mock<IResourceManager>();
            var textureResult = mockTexture.Object;
            mockResourceManager
                .Setup(rm => rm.TryLoadTexture("some/path", out textureResult))
                .Returns(true);

            var result = InvokeStatic<ITexture?>("TryLoadTexture", mockResourceManager.Object, "some/path", "test");

            Assert.NotNull(result);
            Assert.Same(mockTexture.Object, result);
        }

        [Fact]
        public void TryLoadTexture_WhenLoadThrows_ShouldReturnNull()
        {
            var mockResourceManager = new Mock<IResourceManager>();
            mockResourceManager
                .Setup(rm => rm.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
                .Throws(new Exception("load failed"));

            var result = InvokeStatic<ITexture?>("TryLoadTexture", mockResourceManager.Object, "bad/path", "test");

            Assert.Null(result);
        }

        #endregion

        #region Dispose with all texture fields

        [Fact]
        public void Dispose_WithAllTextures_ShouldRemoveReferencesOnAll()
        {
            var display = CreateDisplay();
            var mockMaxBadge = new Mock<ITexture>();
            var mockSmallRate = new Mock<ITexture>();
            var mockLargeRate = new Mock<ITexture>();
            var mockLevelNum = new Mock<ITexture>();
            var mockRatePercent = new Mock<ITexture>();

            SetField(display, "_font", null);
            SetField(display, "_disposed", false);
            SetField(display, "_maxBadgeTexture", mockMaxBadge.Object);
            SetField(display, "_smallRateNumbersTexture", mockSmallRate.Object);
            SetField(display, "_largeRateNumbersTexture", mockLargeRate.Object);
            SetField(display, "_levelNumbersTexture", mockLevelNum.Object);
            SetField(display, "_ratePercentTexture", mockRatePercent.Object);

            display.Dispose();

            mockMaxBadge.Verify(t => t.RemoveReference(), Times.Once);
            mockSmallRate.Verify(t => t.RemoveReference(), Times.Once);
            mockLargeRate.Verify(t => t.RemoveReference(), Times.Once);
            mockLevelNum.Verify(t => t.RemoveReference(), Times.Once);
            mockRatePercent.Verify(t => t.RemoveReference(), Times.Once);

            Assert.Null(GetField<ITexture?>(display, "_maxBadgeTexture"));
            Assert.Null(GetField<ITexture?>(display, "_smallRateNumbersTexture"));
            Assert.Null(GetField<ITexture?>(display, "_largeRateNumbersTexture"));
            Assert.Null(GetField<ITexture?>(display, "_levelNumbersTexture"));
            Assert.Null(GetField<ITexture?>(display, "_ratePercentTexture"));
            Assert.True(GetField<bool>(display, "_disposed"));
        }

        #endregion

        #region Fallback draws

        private static (Mock<IFont> Font, List<(string Text, Vector2 Position)> Draws) CreateRecordingFont()
        {
            var draws = new List<(string Text, Vector2 Position)>();
            var font = new Mock<IFont>();
            font
                .Setup(f => f.DrawStringWithShadow(
                    It.IsAny<SpriteBatch>(), It.IsAny<string>(), It.IsAny<Vector2>(),
                    It.IsAny<Color>(), It.IsAny<Color>(), It.IsAny<Vector2>()))
                .Callback<SpriteBatch, string, Vector2, Color, Color, Vector2>(
                    (_, text, position, _, _, _) => draws.Add((text, position)));
            return (font, draws);
        }

        /// <summary>
        /// Panel whose atlas textures fail to load (all fallbacks) with the font factory forced
        /// unavailable; callers inject a recording font to observe the fallback draws.
        /// </summary>
        private static SkillPanelDisplay CreatePanelWithoutTextures(SongChart? chart)
        {
            var resources = new Mock<IResourceManager>();
            resources
                .Setup(r => r.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
                .Throws(new Exception("no textures"));
            return WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resources.Object, CreateUninitialized<GraphicsDevice>(), chart));
        }

        [Fact]
        public void Draw_UnknownLevel_ShouldDrawFontFallbackAtLevelSlotOrigin()
        {
            using var display = CreatePanelWithoutTextures(new SongChart { DrumLevel = 0 });
            var (font, draws) = CreateRecordingFont();
            SetField(display, "_font", font.Object);

            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 0.0 });

            var level = draws.Single(d => d.Text == "--");
            Assert.Equal(PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition, level.Position);

            // The achievement and its percent fall back to their own slot origins/positions.
            Assert.Contains(draws, d =>
                d.Text == SkillPanelDisplay.FormatSkillText(0.0)
                && d.Position == PerformanceUILayout.SkillPanel.SkillPercent.FallbackPosition);
            Assert.Contains(draws, d =>
                d.Text == "%"
                && d.Position == PerformanceUILayout.SkillPanel.SkillPercent
                    .GetPercentDestination()
                    .Location.ToVector2());
        }

        [Fact]
        public void Draw_MissingLevelAndRateSprites_ShouldDrawFallbacksAtTheirSlots()
        {
            using var display = CreatePanelWithoutTextures(new SongChart { DrumLevel = 500 });
            var (font, draws) = CreateRecordingFont();
            SetField(display, "_font", font.Object);

            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 50.0 });

            Assert.Contains(draws, d =>
                d.Text == "5.00"
                && d.Position == PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition);
            Assert.Contains(draws, d =>
                d.Text == SkillPanelDisplay.FormatSkillText(50.0)
                && d.Position == PerformanceUILayout.SkillPanel.SkillPercent.FallbackPosition);
            Assert.Contains(draws, d =>
                d.Text == "%"
                && d.Position == PerformanceUILayout.SkillPanel.SkillPercent
                    .GetPercentDestination()
                    .Location.ToVector2());
        }

        /// <summary>Panel with only the level atlas loaded; captures its glyph draws.</summary>
        private static SkillPanelDisplay CreatePanelWithLevelAtlas(
            SongChart chart, List<(Rectangle Destination, Rectangle Source)> levelDraws)
        {
            var levelTexture = new Mock<ITexture>();
            levelTexture
                .Setup(t => t.Draw(
                    It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                    It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(),
                    It.IsAny<SpriteEffects>(), It.IsAny<float>()))
                .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                    (_, destination, source, _, _, _, _, _) =>
                        levelDraws.Add((destination, source ?? Rectangle.Empty)));
            var levelValue = levelTexture.Object;
            var resources = new Mock<IResourceManager>();
            resources.Setup(r => r.TryLoadTexture(TexturePath.LevelNumbers, out levelValue)).Returns(true);

            return WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resources.Object, CreateUninitialized<GraphicsDevice>(), chart));
        }

        [Fact]
        public void Draw_WhenLevelAtlasAvailable_ShouldDrawLevelGlyphsAndNoLevelFallback()
        {
            var levelDraws = new List<(Rectangle Destination, Rectangle Source)>();
            using var display = CreatePanelWithLevelAtlas(new SongChart { DrumLevel = 500 }, levelDraws);
            var (font, draws) = CreateRecordingFont();
            SetField(display, "_font", font.Object);

            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 50.0 });

            Assert.Equal(4, levelDraws.Count);
            // No duplicate fallback at the level slot origin (that would draw "5.00" over the glyphs).
            Assert.DoesNotContain(draws, d =>
                d.Position == PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition);
        }

        [Fact]
        public void Draw_UnknownLevelWithAtlasLoaded_ShouldStillDrawFontFallback()
        {
            // '--' has no atlas glyphs: the unsupported-glyph guard must fall back to the
            // font even when the level texture itself loaded.
            var levelDraws = new List<(Rectangle Destination, Rectangle Source)>();
            using var display = CreatePanelWithLevelAtlas(new SongChart { DrumLevel = 0 }, levelDraws);
            var (font, draws) = CreateRecordingFont();
            SetField(display, "_font", font.Object);

            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 0.0 });

            Assert.Empty(levelDraws);
            var level = draws.Single(d => d.Text == "--");
            Assert.Equal(PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition, level.Position);
        }

        #endregion
    }
}
