using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.Helpers.TestFontFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// Pure logic tests for SkillMeterDisplay math helpers — runs on all platforms.
    /// </summary>
    [Collection("ManagedFont")]
    [Trait("Category", "Unit")]
    public class SkillMeterDisplayLogicTests
    {
        [Theory]
        [InlineData(0.0, 0)]
        [InlineData(50.0, 217)]
        [InlineData(100.0, 434)]
        [InlineData(150.0, 434)]   // clamped
        [InlineData(-5.0, 0)]   // clamped low
        [InlineData(33.33, 144)]  // 434 * 33.33 / 100 = 144.6522 -> truncates to 144
        public void ComputeGaugeHeight_ReturnsExpected(double skill, int expected)
        {
            Assert.Equal(expected, SkillMeterDisplay.ComputeGaugeHeight(skill));
        }

        [Fact]
        public void ComputeBarTopY_FullGauge_ShouldEqualBackgroundTop()
        {
            // GaugeBaselineY (527) - GaugeMaxHeight (434) = 93
            Assert.Equal(93, SkillMeterDisplay.ComputeBarTopY(100.0));
        }

        [Fact]
        public void ComputeBarTopY_EmptyGauge_ShouldEqualBaseline()
        {
            Assert.Equal(527, SkillMeterDisplay.ComputeBarTopY(0.0));
        }

        [Fact]
        public void ShouldDrawBar_ZeroSkill_ShouldBeFalse()
        {
            Assert.False(SkillMeterDisplay.ShouldDrawBar(0.0));
        }

        [Fact]
        public void ShouldDrawBar_AnyPositiveSkill_ShouldBeTrue()
        {
            Assert.True(SkillMeterDisplay.ShouldDrawBar(0.01));
            Assert.True(SkillMeterDisplay.ShouldDrawBar(100.0));
        }

        [Fact]
        public void SkillMeterLayout_BackgroundDepth_ShouldSitBehindGaugeAndInFrontOfProgressFrame()
        {
            // BackToFront: larger depth is farther. Combo/gauge ink draws at 0 and the
            // progress frame draws at 0.2, so the meter frame needs a strictly middle plane.
            Assert.True(PerformanceUILayout.SkillMeter.BackgroundDepth > 0f);
            Assert.True(PerformanceUILayout.SkillMeter.BackgroundDepth < 0.2f);
        }

        /// <summary>
        /// Verifies that Draw() clamps Skill before passing to helpers, so bar and
        /// numeric overlay never disagree. We test the clamping pattern indirectly:
        /// an over-range Skill fed through the same clamp+helper pipeline that Draw()
        /// uses must produce the same results as a max-valid Skill.
        /// </summary>
        [Fact]
        public void ClampedSkill_OverflowValue_ShouldMatchMaxValue()
        {
            double overflow = 150.0;
            double clamped = Math.Clamp(overflow, 0.0, 100.0);

            Assert.Equal(100.0, clamped);
            Assert.Equal(
                SkillMeterDisplay.ComputeGaugeHeight(100.0),
                SkillMeterDisplay.ComputeGaugeHeight(clamped));
            Assert.Equal(
                SkillMeterDisplay.ComputeBarTopY(100.0),
                SkillMeterDisplay.ComputeBarTopY(clamped));
            Assert.True(SkillMeterDisplay.ShouldDrawBar(clamped));
        }

        [Fact]
        public void ClampedSkill_NegativeValue_ShouldMatchZero()
        {
            double negative = -10.0;
            double clamped = Math.Clamp(negative, 0.0, 100.0);

            Assert.Equal(0.0, clamped);
            Assert.Equal(
                SkillMeterDisplay.ComputeGaugeHeight(0.0),
                SkillMeterDisplay.ComputeGaugeHeight(clamped));
            Assert.False(SkillMeterDisplay.ShouldDrawBar(clamped));
        }

        // HPA-736: the numeric overlay prefers the theme's skill-value face;
        // the serif ManagedFont stays the fallback and sole face when the role
        // is unset or the load fails.

        [Fact]
        public void Constructor_WhenSkillValueFamilyConfigured_ShouldLoadThemedFont()
        {
            var rm = new Mock<IResourceManager>();
            var skillFont = new Mock<IFont>();
            rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Performance.SkillValueFontFamily=Orbitron",
                "Performance.SkillValueFontSize=14"
            }));
            rm.Setup(x => x.LoadFont("Orbitron", 14)).Returns(skillFont.Object);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Same(skillFont.Object,
                GetPrivateField<IFont?>(display, "_skillValueFont"));
            rm.Verify(x => x.LoadFont("Orbitron", 14), Times.Once);
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenSkillValueFamilyEmpty_ShouldNotLoadFont()
        {
            var rm = new Mock<IResourceManager>();
            rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Empty);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<IFont?>(display, "_skillValueFont"));
            rm.Verify(x => x.LoadFont(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenSkillValueLoadThrows_ShouldKeepNullAndStillConstruct()
        {
            var rm = new Mock<IResourceManager>();
            rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Performance.SkillValueFontFamily=BrokenFace"
            }));
            rm.Setup(x => x.LoadFont("BrokenFace", It.IsAny<int>()))
                .Throws(new InvalidOperationException("font unavailable"));

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<IFont?>(display, "_skillValueFont"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenSkillValueFontIsFlaggedDefaultFallback_ShouldReleaseAndKeepNull()
        {
            // A family that failed to load wraps the shared default asset;
            // it must not silently win the numeric-overlay role.
            var rm = new Mock<IResourceManager>();
            rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Performance.SkillValueFontFamily=Orbitron",
                "Performance.SkillValueFontSize=14"
            }));
            var fallbackFont = new Mock<IFont>();
            fallbackFont.SetupGet(font => font.IsDefaultFontFallback).Returns(true);
            rm.Setup(x => x.LoadFont("Orbitron", 14)).Returns(fallbackFont.Object);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<IFont?>(display, "_skillValueFont"));
            fallbackFont.Verify(font => font.RemoveReference(), Times.Once);
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenSkillValueFamilySubstitutes_ShouldReleaseAndKeepNull()
        {
            // ManagedFont substitutes NotoSerifJP for unrecognized families
            // and records the real family in ResolvedFamily; the requested
            // "MissingFace" must be rejected, not adopted.
            var rm = new Mock<IResourceManager>();
            rm.SetupGet(x => x.CurrentTheme).Returns(SkinTheme.Parse(new[]
            {
                "Performance.SkillValueFontFamily=MissingFace"
            }));
            var substituted = CreateManagedFontWithFamily("NotoSerifJP");
            rm.Setup(x => x.LoadFont("MissingFace", It.IsAny<int>())).Returns(substituted);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<IFont?>(display, "_skillValueFont"));
            Assert.True(substituted.IsDisposed);
            display.Dispose();
        }

        private static ManagedFont CreateManagedFontWithFamily(string? resolvedFamily)
        {
            var spriteFont = (SpriteFont)RuntimeHelpers.GetUninitializedObject(typeof(SpriteFont));
            return new ManagedFont(spriteFont, "TestFont", 14, FontStyle.Regular,
                isDefaultFontFallback: false, resolvedFamily: resolvedFamily);
        }

        [Fact]
        public void Draw_WhenSkillValueFontCovers_ShouldDrawOverlayOnThemedFace()
        {
            var display = CreateUninitializedDisplay();
            var skillFont = new Mock<IFont>();
            skillFont.Setup(f => f.SupportsCharacter(It.IsAny<char>())).Returns(true);
            SetPrivateField(display, "_skillValueFont", skillFont.Object);
            SetPrivateField(display, "_font", null);
            SetPrivateField(display, "_backgroundTexture", new Mock<ITexture>().Object);
            SetPrivateField(display, "_gaugeTexture", new Mock<ITexture>().Object);
            display.Skill = 50.0;
            var spriteBatch = CreateUninitializedSpriteBatch();

            try
            {
                display.Draw(spriteBatch);

                skillFont.Verify(x => x.DrawStringWithShadow(
                    It.IsAny<SpriteBatch>(),
                    It.Is<string>(text => text.Contains("50.00", StringComparison.Ordinal)),
                    It.IsAny<Vector2>(),
                    Color.White,
                    PerformanceUILayout.Visual.StandardShadowColor,
                    It.IsAny<Vector2>()),
                    Times.Once);
            }
            finally
            {
                GC.SuppressFinalize(spriteBatch);
            }
        }

        [Fact]
        public void Dispose_WhenSkillValueFontLoaded_ShouldReleaseReference()
        {
            var display = CreateUninitializedDisplay();
            var skillFont = new Mock<IFont>();
            SetPrivateField(display, "_skillValueFont", skillFont.Object);

            InvokeDisposeBool(display, true);

            skillFont.Verify(x => x.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<IFont?>(display, "_skillValueFont"));
        }

        [Fact]
        public void SkillValueFontResolvers_WithTheme_ShouldReturnConfiguredValues()
        {
            var theme = SkinTheme.Parse(new[]
            {
                "Performance.SkillValueFontFamily=Orbitron",
                "Performance.SkillValueFontSize=14"
            });

            Assert.Equal("Orbitron", SkillMeterDisplay.ResolveSkillValueFontFamily(theme));
            Assert.Equal(14, SkillMeterDisplay.ResolveSkillValueFontSize(theme));
        }

        [Fact]
        public void SkillValueFontResolvers_WithEmptyTheme_ShouldDisableRoleAndKeepNxDefault()
        {
            Assert.Equal(string.Empty, SkillMeterDisplay.ResolveSkillValueFontFamily(SkinTheme.Empty));
            Assert.Equal(12, SkillMeterDisplay.ResolveSkillValueFontSize(SkinTheme.Empty));
        }

        private static SkillMeterDisplay CreateUninitializedDisplay()
        {
#pragma warning disable SYSLIB0050
            return (SkillMeterDisplay)FormatterServices.GetUninitializedObject(typeof(SkillMeterDisplay));
#pragma warning restore SYSLIB0050
        }

        private static void InvokeDisposeBool(object target, bool disposing)
        {
            var method = typeof(SkillMeterDisplay).GetMethod(
                "Dispose",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(bool) },
                null);
            Assert.NotNull(method);
            method!.Invoke(target, new object[] { disposing });
        }

        #region Constructor Tests

        [Fact]
        public void Constructor_NullResourceManager_ShouldThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new SkillMeterDisplay(null!, null!));
        }

        [Fact]
        public void Constructor_NullGraphicsDevice_ShouldThrowArgumentNullException()
        {
            var rm = new Mock<IResourceManager>().Object;
            Assert.Throws<ArgumentNullException>(() => new SkillMeterDisplay(rm, null!));
        }

        [Fact]
        public void Constructor_WithTexturesAvailable_ShouldStoreTexturesAndIgnoreUnavailableFont()
        {
            var rm = new Mock<IResourceManager>();
            var backgroundTexture = new Mock<ITexture>().Object;
            var gaugeTexture = new Mock<ITexture>().Object;
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphMain, out backgroundTexture)).Returns(true);
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphGauge, out gaugeTexture)).Returns(true);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Same(backgroundTexture, GetPrivateField<ITexture?>(display, "_backgroundTexture"));
            Assert.Same(gaugeTexture, GetPrivateField<ITexture?>(display, "_gaugeTexture"));
            Assert.Null(GetPrivateField<ManagedFont?>(display, "_font"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenBackgroundLoadFails_ShouldStillLoadGaugeTexture()
        {
            var rm = new Mock<IResourceManager>();
            var gaugeTexture = new Mock<ITexture>().Object;
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphMain, out It.Ref<ITexture>.IsAny)).Throws(new Exception("background failed"));
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphGauge, out gaugeTexture)).Returns(true);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<ITexture?>(display, "_backgroundTexture"));
            Assert.Same(gaugeTexture, GetPrivateField<ITexture?>(display, "_gaugeTexture"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenGaugeLoadFails_ShouldKeepGaugeTextureNull()
        {
            var rm = new Mock<IResourceManager>();
            var backgroundTexture = new Mock<ITexture>().Object;
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphMain, out backgroundTexture)).Returns(true);
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphGauge, out It.Ref<ITexture>.IsAny)).Throws(new Exception("gauge failed"));

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Same(backgroundTexture, GetPrivateField<ITexture?>(display, "_backgroundTexture"));
            Assert.Null(GetPrivateField<ITexture?>(display, "_gaugeTexture"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_TextureLoadFails_ShouldSetBackgroundTextureNull()
        {
            var rm = new Mock<IResourceManager>();
            rm.Setup(x => x.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny)).Throws(new Exception("load failed"));

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<ITexture>(display, "_backgroundTexture"));
            Assert.Null(GetPrivateField<ITexture>(display, "_gaugeTexture"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhenGraphSheetFailsToLoad_ShouldDisposeItsFallbackAndUseTheFontValue()
        {
            var rm = new Mock<IResourceManager>();
            var fallback = new Mock<ITexture>();
            var fallbackTexture = fallback.Object;
            var gaugeTexture = new Mock<ITexture>().Object;
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphMain, out fallbackTexture)).Returns(false);
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphGauge, out gaugeTexture)).Returns(true);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            var background = GetPrivateField<ITexture?>(display, "_backgroundTexture");
            Assert.Null(background);
            fallback.Verify(x => x.Dispose(), Times.Once);
            fallback.Verify(x => x.RemoveReference(), Times.Never);
            Assert.False(SkillMeterDisplay.DrawsBitmapValue(bitmapStyle: true, background));
            Assert.True(SkillMeterDisplay.DrawsBitmapValue(bitmapStyle: true, gaugeTexture));
            Assert.False(SkillMeterDisplay.DrawsBitmapValue(bitmapStyle: false, gaugeTexture));
            display.Dispose();
            fallback.Verify(x => x.RemoveReference(), Times.Never);
        }

        [Fact]
        public void Constructor_BackgroundTextureLoadFails_ShouldSetBackgroundTextureNullOnly()
        {
            var rm = new Mock<IResourceManager>();
            var gaugeTexture = new Mock<ITexture>().Object;
            ITexture missing = null;
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphMain, out missing)).Returns(false);
            rm.Setup(x => x.TryLoadTexture(TexturePath.PerfGraphGauge, out gaugeTexture)).Returns(true);

            var display = WithManagedFontUnavailable(() =>
                new SkillMeterDisplay(rm.Object, CreateUninitialized<GraphicsDevice>()));

            Assert.Null(GetPrivateField<ITexture>(display, "_backgroundTexture"));
            Assert.Same(gaugeTexture, GetPrivateField<ITexture>(display, "_gaugeTexture"));
            display.Dispose();
        }

        #endregion

        #region Update Tests

        [Fact]
        public void Update_ShouldNotThrow()
        {
            var display = CreateUninitializedDisplay();
            var exception = Record.Exception(() => display.Update(1.0));
            Assert.Null(exception);
        }

        #endregion

        #region Draw Tests

        [Fact]
        public void Draw_WhenDisposed_ShouldReturnImmediately()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", true);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            display.Draw(null!);
        }

        [Fact]
        public void Draw_WhenSpriteBatchNull_ShouldReturnImmediately()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            display.Draw(null!);
        }

        // These Draw tests drive the real branches (background frame + label, gauge
        // bar, font overlay) through an uninitialized SpriteBatch — the batch is only
        // ever passed through to the ITexture.Draw / IFont seams, which are mocked,
        // so no GraphicsDevice is needed. The null-batch early-return is covered by
        // the guard tests above.

        [Fact]
        public void Draw_WithNoTextures_ShouldNotThrow()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);
            display.Skill = 50.0;

            var exception = Record.Exception(() => display.Draw(CreateUninitializedSpriteBatch()));
            Assert.Null(exception);
        }

        [Fact]
        public void Draw_WithBackgroundTextureAndNoGauge_ShouldDrawFrameAndLabelOnly()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            var backgroundTexture = new Mock<ITexture>();
            SetPrivateField(display, "_backgroundTexture", backgroundTexture.Object);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);
            display.Skill = 0.0;
            var spriteBatch = CreateUninitializedSpriteBatch();

            var exception = Record.Exception(() => display.Draw(spriteBatch));
            Assert.Null(exception);
            backgroundTexture.Verify(
                t => t.Draw(
                    spriteBatch,
                    PerformanceUILayout.SkillMeter.BackgroundDestination,
                    PerformanceUILayout.SkillMeter.BackgroundSourceRect,
                    Color.White,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    PerformanceUILayout.SkillMeter.BackgroundDepth),
                Times.Once);
            backgroundTexture.Verify(
                t => t.Draw(
                    spriteBatch,
                    PerformanceUILayout.SkillMeter.LabelPosition,
                    PerformanceUILayout.SkillMeter.LabelSourceRect),
                Times.Once);
        }

        [Fact]
        public void Draw_WithGaugeTextureAndPositiveSkill_ShouldDrawGaugeBar()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", new Mock<ITexture>().Object);
            var gaugeTexture = new Mock<ITexture>();
            SetPrivateField(display, "_gaugeTexture", gaugeTexture.Object);
            SetPrivateField(display, "_font", null);
            display.Skill = 75.0;
            var spriteBatch = CreateUninitializedSpriteBatch();

            var exception = Record.Exception(() => display.Draw(spriteBatch));
            Assert.Null(exception);
            // The fill draws at GaugeDepth so the BackToFront batch keeps it
            // behind the 現在 label instead of reordering them each frame.
            gaugeTexture.Verify(
                t => t.Draw(
                    spriteBatch,
                    It.IsAny<Rectangle>(),
                    It.IsAny<Rectangle?>(),
                    It.IsAny<Color>(),
                    It.IsAny<float>(),
                    It.IsAny<Vector2>(),
                    It.IsAny<SpriteEffects>(),
                    PerformanceUILayout.SkillMeter.GaugeDepth),
                Times.Once);
        }

        [Fact]
        public void Draw_WithFontAndPositiveSkill_ShouldNotThrow()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", new Mock<ITexture>().Object);
            SetPrivateField(display, "_gaugeTexture", new Mock<ITexture>().Object);
            // Non-null font enters the numeric-overlay branch; the uninitialized
            // ManagedFont's null _spriteFont makes the shadow draw a safe no-op.
            SetPrivateField(display, "_font", CreateUninitialized<ManagedFont>());
            display.Skill = 42.5;

            var exception = Record.Exception(() => display.Draw(CreateUninitializedSpriteBatch()));
            Assert.Null(exception);
        }

        [Fact]
        public void Draw_WithZeroSkill_ShouldNotDrawGaugeBar()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            var backgroundTexture = new Mock<ITexture>();
            var gaugeTexture = new Mock<ITexture>();
            SetPrivateField(display, "_backgroundTexture", backgroundTexture.Object);
            SetPrivateField(display, "_gaugeTexture", gaugeTexture.Object);
            SetPrivateField(display, "_font", null);
            display.Skill = 0.0;
            var spriteBatch = CreateUninitializedSpriteBatch();

            var exception = Record.Exception(() => display.Draw(spriteBatch));
            Assert.Null(exception);
            gaugeTexture.Verify(
                t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()),
                Times.Never);
            backgroundTexture.Verify(
                t => t.Draw(
                    spriteBatch,
                    PerformanceUILayout.SkillMeter.BackgroundDestination,
                    PerformanceUILayout.SkillMeter.BackgroundSourceRect,
                    Color.White,
                    0f,
                    Vector2.Zero,
                    SpriteEffects.None,
                    PerformanceUILayout.SkillMeter.BackgroundDepth),
                Times.Once);
            backgroundTexture.Verify(
                t => t.Draw(
                    spriteBatch,
                    PerformanceUILayout.SkillMeter.LabelPosition,
                    PerformanceUILayout.SkillMeter.LabelSourceRect),
                Times.Once);
        }

        [Fact]
        public void Draw_BackgroundFrame_ShouldSubmitBehindActualComboGlyphDepth()
        {
            var spriteBatch = CreateUninitializedSpriteBatch();

            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            float backgroundDepth = float.NaN;
            var backgroundTexture = CreateDepthCapturingTexture(spriteBatch, depth => backgroundDepth = depth);
            SetPrivateField(display, "_backgroundTexture", backgroundTexture);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);
            display.Skill = 50.0;

            display.Draw(spriteBatch);

            var combo = CreateUninitialized<ComboDisplay>();
            SetPrivateField(combo, "_visible", true);
            SetPrivateField(combo, "_currentCombo", 106);
            float comboDepth = float.NaN;
            SetPrivateField(combo, "_comboTexture", CreateDepthCapturingTexture(spriteBatch, depth => comboDepth = depth));
            SetPrivateField(combo, "_comboTextureAlt", CreateDepthCapturingTexture(spriteBatch, _ => { }));
            SetPrivateField(combo, "_comboFont", null);
            SetPrivateField(combo, "_labelFont", null);

            combo.Draw(spriteBatch);

            Assert.Equal(PerformanceUILayout.SkillMeter.BackgroundDepth, backgroundDepth);
            Assert.Equal(0f, comboDepth);
            // BackToFront draws larger depths first; BackgroundDepth must stay behind combo's 0.
            Assert.True(backgroundDepth > comboDepth,
                $"meter background {backgroundDepth} must sort behind combo {comboDepth}");
        }

        private static ITexture CreateDepthCapturingTexture(SpriteBatch spriteBatch, Action<float> onDraw)
        {
            var texture = new Mock<ITexture>();
            texture
                .Setup(t => t.Draw(
                    spriteBatch,
                    It.IsAny<Rectangle>(),
                    It.IsAny<Rectangle?>(),
                    It.IsAny<Color>(),
                    It.IsAny<float>(),
                    It.IsAny<Vector2>(),
                    It.IsAny<SpriteEffects>(),
                    It.IsAny<float>()))
                .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                    (_, _, _, _, _, _, _, depth) => onDraw(depth));
            return texture.Object;
        }

        #endregion

        #region Skill Property Tests

        [Fact]
        public void Skill_GetterSetter_ShouldWork()
        {
            var display = CreateUninitializedDisplay();
            display.Skill = 88.5;
            Assert.Equal(88.5, display.Skill);
        }

        #endregion

        #region Dispose Tests

        [Fact]
        public void Dispose_ShouldSetDisposed()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            display.Dispose();

            Assert.True(GetPrivateField<bool>(display, "_disposed"));
        }

        [Fact]
        public void Dispose_CalledTwice_ShouldNotThrow()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            display.Dispose();
            var exception = Record.Exception(() => display.Dispose());
            Assert.Null(exception);
        }

        [Fact]
        public void Dispose_ShouldReleaseTextures()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            var bgTex = new Mock<ITexture>();
            var gaugeTex = new Mock<ITexture>();
            bgTex.Setup(t => t.RemoveReference());
            gaugeTex.Setup(t => t.RemoveReference());
            SetPrivateField(display, "_backgroundTexture", bgTex.Object);
            SetPrivateField(display, "_gaugeTexture", gaugeTex.Object);
            SetPrivateField(display, "_font", null);

            display.Dispose();

            bgTex.Verify(t => t.RemoveReference(), Times.Once);
            gaugeTex.Verify(t => t.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<ITexture>(display, "_backgroundTexture"));
            Assert.Null(GetPrivateField<ITexture>(display, "_gaugeTexture"));
            Assert.True(GetPrivateField<bool>(display, "_disposed"));
        }

        [Fact]
        public void Dispose_ShouldHandleNullFontAndTextures()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_backgroundTexture", null);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            var exception = Record.Exception(() => display.Dispose());
            Assert.Null(exception);
            Assert.True(GetPrivateField<bool>(display, "_disposed"));
        }

        #endregion

        #region Dispose(bool) Tests

        [Fact]
        public void Dispose_BoolDisposingFalse_ShouldStillSetDisposed()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            var bgTex = new Mock<ITexture>();
            bgTex.Setup(t => t.RemoveReference());
            SetPrivateField(display, "_backgroundTexture", bgTex.Object);
            SetPrivateField(display, "_gaugeTexture", null);
            SetPrivateField(display, "_font", null);

            InvokeDisposeBool(display, false);

            Assert.True(GetPrivateField<bool>(display, "_disposed"));
            Assert.NotNull(GetPrivateField<ITexture>(display, "_backgroundTexture"));
            bgTex.Verify(t => t.RemoveReference(), Times.Never);
        }

        [Fact]
        public void Dispose_BoolDisposingTrue_ShouldReleaseResources()
        {
            var display = CreateUninitializedDisplay();
            SetPrivateField(display, "_disposed", false);
            var bgTex = new Mock<ITexture>();
            var gaugeTex = new Mock<ITexture>();
            bgTex.Setup(t => t.RemoveReference());
            gaugeTex.Setup(t => t.RemoveReference());
            SetPrivateField(display, "_backgroundTexture", bgTex.Object);
            SetPrivateField(display, "_gaugeTexture", gaugeTex.Object);
            SetPrivateField(display, "_font", null);

            InvokeDisposeBool(display, true);

            bgTex.Verify(t => t.RemoveReference(), Times.Once);
            gaugeTex.Verify(t => t.RemoveReference(), Times.Once);
            Assert.Null(GetPrivateField<ITexture>(display, "_backgroundTexture"));
            Assert.Null(GetPrivateField<ITexture>(display, "_gaugeTexture"));
            Assert.True(GetPrivateField<bool>(display, "_disposed"));
        }

        #endregion
    }
}
