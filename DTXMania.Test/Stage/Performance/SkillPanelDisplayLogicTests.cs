using System;
using System.Reflection;
using System.Runtime.Serialization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using static DTXMania.Test.Helpers.TestFontFactory;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage.Performance
{
    /// <summary>
    /// Pure logic tests for SkillPanelDisplay formatting helpers — runs on all platforms.
    /// </summary>
    [Collection("ManagedFont")]
    [Trait("Category", "Unit")]
    public class SkillPanelDisplayLogicTests
    {
        // Level encoding (DTXManiaNX-faithful):
        //   level <  100 → displayed = level/10 + levelDec/100  (e.g. 80+50 → 8.50)
        //   level >= 100 → displayed = level/100                (e.g. 850 → 8.50)
        [Theory]
        [InlineData(78, 0, "7.80")]
        [InlineData(80, 50, "8.50")]
        [InlineData(78, 33, "8.13")]
        [InlineData(50, 0, "5.00")]
        [InlineData(500, 0, "5.00")]   // hundredths encoding of the same 5.00
        [InlineData(815, 0, "8.15")]
        [InlineData(850, 0, "8.50")]
        [InlineData(0, 0, "--")]
        [InlineData(-1, 0, "--")]
        public void FormatLevelText_WithVariousInputs_ShouldReturnExpected(int level, int levelDec, string expected)
        {
            Assert.Equal(expected, SkillPanelDisplay.FormatLevelText(level, levelDec));
        }

        [Theory]
        [InlineData(0.0, "  0.00")]
        [InlineData(87.42, " 87.42")]
        [InlineData(100.0, "100.00")]
        [InlineData(50.5, " 50.50")]
        public void FormatSkillText_WithVariousInputs_ShouldReturnExpected(double skill, string expected)
        {
            Assert.Equal(expected, SkillPanelDisplay.FormatSkillText(skill));
        }

        [Theory]
        [InlineData(0, "   0")]
        [InlineData(7, "   7")]
        [InlineData(123, " 123")]
        [InlineData(1234, "1234")]
        [InlineData(12000, "9999")]
        public void FormatJudgementCount_WithVariousInputs_ShouldReturnFourColumnText(int count, string expected)
        {
            Assert.Equal(expected, SkillPanelDisplay.FormatJudgementCount(count));
        }

        [Theory]
        [InlineData(0, 0, "  0%")]
        [InlineData(1, 4, " 25%")]
        [InlineData(2, 3, " 67%")]
        [InlineData(10, 10, "100%")]
        public void FormatJudgementPercent_WithVariousInputs_ShouldReturnThreeColumnPercent(int count, int total, string expected)
        {
            Assert.Equal(expected, SkillPanelDisplay.FormatJudgementPercent(count, total));
        }

        // Difficulty badge cell selection mirrors Script/difficult.dtxs scene 7 (7_Difficulty.png is a
        // 60x720 vertical strip of twelve 60x60 cells; all cells share X=0, the label picks the Y row).
        [Theory]
        [InlineData("DTX", 0)]
        [InlineData("DEBUT", 60)]
        [InlineData("NOVICE", 120)]
        [InlineData("REGULAR", 180)]
        [InlineData("EXPERT", 240)]
        [InlineData("MASTER", 300)]
        [InlineData("BASIC", 360)]
        [InlineData("ADVANCED", 420)]
        [InlineData("EXTREME", 480)]
        [InlineData("RAW", 540)]
        [InlineData("RWS", 600)]
        [InlineData("REAL", 660)]
        [InlineData("extreme", 480)]   // case-insensitive
        [InlineData("  MASTER  ", 300)] // trimmed
        public void GetDifficultyPanelSourceRect_KnownLabels_SelectExpectedCell(string label, int expectedY)
        {
            var rect = SkillPanelDisplay.GetDifficultyPanelSourceRect(label);
            Assert.Equal(new Rectangle(0, expectedY, 60, 60), rect);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Level 3")]
        [InlineData("SPECIAL")]
        public void GetDifficultyPanelSourceRect_UnknownLabel_FallsBackToFirstCell(string? label)
        {
            var rect = SkillPanelDisplay.GetDifficultyPanelSourceRect(label);
            Assert.Equal(new Rectangle(0, 0, 60, 60), rect);
        }

        [Theory]
        [InlineData("DTX")]
        [InlineData("BASIC")]
        [InlineData("ADVANCED")]
        [InlineData("EXTREME")]
        [InlineData("MASTER")]
        [InlineData("REAL")]
        [InlineData("extreme")]      // case-insensitive
        [InlineData("  BASIC  ")]    // trimmed
        public void IsKnownDifficultyTier_AuthenticTierName_ShouldReturnTrue(string? label)
        {
            Assert.True(SkillPanelDisplay.IsKnownDifficultyTier(label));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("DRUMS Lv.36")]   // synthetic song-select display label, not a tier name
        [InlineData("GUITAR Lv.50")]
        [InlineData("Level 3")]
        [InlineData("SPECIAL")]
        public void IsKnownDifficultyTier_SyntheticOrUnknownLabel_ShouldReturnFalse(string? label)
        {
            Assert.False(SkillPanelDisplay.IsKnownDifficultyTier(label));
        }

        [Fact]
        public void GetProcessedJudgementCount_ShouldSumJudgementCounts()
        {
            Assert.Equal(15, SkillPanelDisplay.GetProcessedJudgementCount(
                perfectCount: 5,
                greatCount: 4,
                goodCount: 3,
                poorCount: 2,
                missCount: 1));
        }

        // CanRenderWithLevelTexture is internal — test via GetLevelNumberSourceRectangle
        // which is the gating check. Digits and '.' should be renderable; '-' should not.
        [Theory]
        [InlineData('0', true)]
        [InlineData('5', true)]
        [InlineData('9', true)]
        [InlineData('.', true)]
        [InlineData('-', false)]
        [InlineData('a', false)]
        [InlineData(' ', false)]
        public void GetLevelNumberSourceRectangle_ShouldOnlySupportDigitsAndDot(char ch, bool shouldHaveSource)
        {
            // Access the static method via reflection since it's private
            var method = typeof(SkillPanelDisplay).GetMethod(
                "GetLevelNumberSourceRectangle",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(method);
            var result = method.Invoke(null, new object[] { ch });
            if (shouldHaveSource)
                Assert.NotNull(result);
            else
                Assert.Null(result);
        }

        [Fact]
        public void CanRenderWithLevelTexture_DashText_ShouldReturnFalse()
        {
            var method = typeof(SkillPanelDisplay).GetMethod(
                "CanRenderWithLevelTexture",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(method);

            // "--" (unknown difficulty) should not be renderable via level texture
            Assert.False((bool)method.Invoke(null, new object[] { "--" })!);
            // "8.50" (normal level) should be renderable
            Assert.True((bool)method.Invoke(null, new object[] { "8.50" })!);
        }

        #region Constructor Guard Tests

        [Fact]
        public void Constructor_NullResourceManager_ShouldThrowArgumentNullException()
        {
            var graphicsDevice = CreateUninitialized<GraphicsDevice>();

            var ex = Assert.Throws<ArgumentNullException>(
                () => new SkillPanelDisplay(null!, graphicsDevice, null));

            Assert.Equal("resourceManager", ex.ParamName);
        }

        [Fact]
        public void Constructor_NullGraphicsDevice_ShouldThrowArgumentNullException()
        {
            var resourceManager = new Mock<IResourceManager>().Object;

            var ex = Assert.Throws<ArgumentNullException>(
                () => new SkillPanelDisplay(resourceManager, null!, null));

            Assert.Equal("graphicsDevice", ex.ParamName);
        }

        [Fact]
        public void Constructor_TextureLoadFails_ShouldSetMaxBadgeTextureNull()
        {
            var resourceManager = new Mock<IResourceManager>();
            resourceManager
                .Setup(rm => rm.TryLoadTexture(It.IsAny<string>(), out It.Ref<ITexture>.IsAny))
                .Throws(new Exception("texture load failure"));

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), null));

            Assert.Null(GetPrivateField<ITexture?>(display, "_maxBadgeTexture"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_TextureLoadSucceeds_ShouldStoreMaxBadgeTexture()
        {
            var resourceManager = new Mock<IResourceManager>();
            var maxBadgeTexture = new Mock<ITexture>().Object;
            resourceManager
                .Setup(rm => rm.TryLoadTexture(TexturePath.SkillMax, out maxBadgeTexture))
                .Returns(true);

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), null));

            Assert.Same(maxBadgeTexture, GetPrivateField<ITexture?>(display, "_maxBadgeTexture"));
            display.Dispose();
        }

        #endregion

        #region Difficulty Label Resolution

        [Fact]
        public void Constructor_ExplicitDifficultyLabel_ShouldBeUsedForBadge()
        {
            var resourceManager = new Mock<IResourceManager>();

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), null, "MASTER"));

            Assert.Equal("MASTER", GetPrivateField<string?>(display, "_difficultyLabel"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_NoExplicitLabel_ShouldFallBackToChartLabel()
        {
            var resourceManager = new Mock<IResourceManager>();
            var chart = new SongChart { DifficultyLabel = "EXTREME" };

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), chart, null));

            Assert.Equal("EXTREME", GetPrivateField<string?>(display, "_difficultyLabel"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_WhitespaceLabel_ShouldFallBackToChartLabel()
        {
            var resourceManager = new Mock<IResourceManager>();
            var chart = new SongChart { DifficultyLabel = "BASIC" };

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), chart, "   "));

            Assert.Equal("BASIC", GetPrivateField<string?>(display, "_difficultyLabel"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_SyntheticSlotLabel_ShouldPreferRealChartLabel()
        {
            // Regression: a single-chart SET.def song keeps the synthetic "DRUMS Lv.36" slot
            // label produced by SongListNode.CreateSongNode. That string never matches a badge
            // cell, so the badge must fall back to the chart's persisted DifficultyLabel
            // (the authentic SET.def label) instead of rendering the default DTX cell.
            var resourceManager = new Mock<IResourceManager>();
            var chart = new SongChart { DifficultyLabel = "BASIC" };

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), chart, "DRUMS Lv.36"));

            Assert.Equal("BASIC", GetPrivateField<string?>(display, "_difficultyLabel"));
            display.Dispose();
        }

        [Fact]
        public void Constructor_SyntheticSlotLabelAndEmptyChartLabel_ShouldKeepSlotLabel()
        {
            // When neither the slot label nor the chart label names a real tier, keep the slot
            // label so a non-empty display string is still rendered as the default DTX cell
            // rather than collapsing to null.
            var resourceManager = new Mock<IResourceManager>();
            var chart = new SongChart { DifficultyLabel = "" };

            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resourceManager.Object, CreateUninitialized<GraphicsDevice>(), chart, "DRUMS Lv.36"));

            Assert.Equal("DRUMS Lv.36", GetPrivateField<string?>(display, "_difficultyLabel"));
            display.Dispose();
        }

        #endregion

        #region Update Tests

        [Fact]
        public void Update_ShouldNotThrow()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();

            var exception = Record.Exception(() => display.Update(1.0));
            Assert.Null(exception);
        }

        #endregion

        #region Draw Guard Tests

        private sealed record TextureDraw(Rectangle Destination, Rectangle Source, float Depth);

        private static List<(Vector2 Position, Rectangle Source)> CapturePositionDraws(Mock<ITexture> texture)
        {
            var draws = new List<(Vector2 Position, Rectangle Source)>();
            texture
                .Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Vector2>(), It.IsAny<Rectangle?>()))
                .Callback<SpriteBatch, Vector2, Rectangle?>((_, position, source) =>
                    draws.Add((position, source ?? Rectangle.Empty)));
            return draws;
        }

        private static List<TextureDraw> CaptureFullDraws(Mock<ITexture> texture)
        {
            var draws = new List<TextureDraw>();
            texture
                .Setup(t => t.Draw(
                    It.IsAny<SpriteBatch>(),
                    It.IsAny<Rectangle>(),
                    It.IsAny<Rectangle?>(),
                    It.IsAny<Color>(),
                    It.IsAny<float>(),
                    It.IsAny<Vector2>(),
                    It.IsAny<SpriteEffects>(),
                    It.IsAny<float>()))
                .Callback<SpriteBatch, Rectangle, Rectangle?, Color, float, Vector2, SpriteEffects, float>(
                    (_, destination, source, _, _, _, _, depth) =>
                        draws.Add(new TextureDraw(destination, source ?? Rectangle.Empty, depth)));
            return draws;
        }

        private sealed record DrawHarness(
            SkillPanelDisplay Display,
            List<TextureDraw> Level,
            List<TextureDraw> Rate,
            List<TextureDraw> Percent,
            List<TextureDraw> MaxBadge,
            List<TextureDraw> DifficultyPanel,
            List<(Vector2 Position, Rectangle Source)> GameSkill);

        /// <summary>
        /// Builds a panel whose atlas textures are mocks; only the full destination-rectangle
        /// draw overload is captured (the game-skill row still draws natively at its position).
        /// </summary>
        private static DrawHarness CreateDrawHarness(int level = 0, int levelDec = 0, int percentWidth = 28, int percentHeight = 32)
        {
            var levelTexture = new Mock<ITexture>();
            var rateTexture = new Mock<ITexture>();
            var percentTexture = new Mock<ITexture>();
            var maxBadgeTexture = new Mock<ITexture>();
            var difficultyTexture = new Mock<ITexture>();

            var levelDraws = CaptureFullDraws(levelTexture);
            var rateDraws = CaptureFullDraws(rateTexture);
            // The game-skill row still draws natively (position + source), unlike the achievement run.
            var gameSkillDraws = CapturePositionDraws(rateTexture);
            var percentDraws = CaptureFullDraws(percentTexture);
            var maxBadgeDraws = CaptureFullDraws(maxBadgeTexture);
            var difficultyDraws = CaptureFullDraws(difficultyTexture);

            percentTexture.SetupGet(t => t.Width).Returns(percentWidth);
            percentTexture.SetupGet(t => t.Height).Returns(percentHeight);
            maxBadgeTexture.SetupGet(t => t.Width).Returns(100);
            maxBadgeTexture.SetupGet(t => t.Height).Returns(42);

            var levelValue = levelTexture.Object;
            var rateValue = rateTexture.Object;
            var percentValue = percentTexture.Object;
            var maxBadgeValue = maxBadgeTexture.Object;
            var difficultyValue = difficultyTexture.Object;

            var resources = new Mock<IResourceManager>();
            resources.Setup(r => r.TryLoadTexture(TexturePath.LevelNumbers, out levelValue)).Returns(true);
            resources.Setup(r => r.TryLoadTexture(TexturePath.RateNumbersLarge, out rateValue)).Returns(true);
            resources.Setup(r => r.TryLoadTexture(TexturePath.RatePercent, out percentValue)).Returns(true);
            resources.Setup(r => r.TryLoadTexture(TexturePath.SkillMax, out maxBadgeValue)).Returns(true);
            resources.Setup(r => r.TryLoadTexture(TexturePath.PerformanceDifficultyPanel, out difficultyValue)).Returns(true);

            var chart = new SongChart { DrumLevel = level, DrumLevelDec = levelDec };
            var display = WithManagedFontUnavailable(() =>
                new SkillPanelDisplay(resources.Object, CreateUninitialized<GraphicsDevice>(), chart));

            return new DrawHarness(display, levelDraws, rateDraws, percentDraws, maxBadgeDraws,
                difficultyDraws, gameSkillDraws);
        }

        private static Rectangle GetExpectedLargeRateSource(char ch)
            => ch == '.'
                ? new Rectangle(280, 0, 10, 42)
                : new Rectangle((ch - '0') * 28, 0, 28, 42);

        private static Rectangle GetExpectedLevelSource(char ch)
            => ch == '.'
                ? new Rectangle(160, 0, 5, 32)
                : new Rectangle((ch - '0') * 16, 0, 16, 32);

        [Fact]
        public void Draw_UsesRulesSnapshotForCountsPercentSkillAndMaxBadge()
        {
            using var input = new FakeInputManager();
            var chart = new ParsedChart("panel-snapshot.dtx");
            chart.Notes.Add(new Note { LaneIndex = 0, TimeMs = 1000 });
            var rules = new GameplayRules(null);
            rules.BindChart(chart);
            rules.InitializeJudgement(input);
            rules.InitializeScoreAndCombo();
            rules.InitializeGaugeAndSkill();
            rules.JudgementManager!.IsActive = true;
            Assert.True(rules.JudgementManager.ResolveAutoHit(chart.Notes[0].Id));
            var frame = rules.BuildFrameState(1000);

            var small = new Mock<ITexture>();
            var harness = CreateDrawHarness();
            using var display = harness.Display;
            // The harness display owns its own resource manager; swap in the small-rate texture.
            SetPrivateField(display, "_smallRateNumbersTexture", small.Object);
            var batch = CreateUninitialized<SpriteBatch>();

            display.Draw(batch, frame);

            var counts = PerformanceUILayout.SkillPanel.JudgementCounts.PerfectCountPos;
            var percent = PerformanceUILayout.SkillPanel.JudgementCounts.PerfectPercentPos;
            small.Verify(t => t.Draw(batch, counts + new Vector2(60, 0), new Rectangle(20, 0, 20, 26)), Times.Once);
            small.Verify(t => t.Draw(batch, percent, new Rectangle(20, 0, 20, 26)), Times.Once);
            Assert.NotEmpty(harness.Rate);
            var slot = PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot;
            Assert.All(harness.Rate, d => Assert.True(slot.Contains(d.Destination)));
            Assert.Equal(slot.Right, Assert.Single(harness.Percent).Destination.Right);
            Assert.Single(harness.MaxBadge);
            rules.ClearJudgement();
            rules.ClearScoreAndCombo();
            rules.ClearGaugeAndSkill();
        }

        [Theory]
        [InlineData(50, 0, "5.00")]
        [InlineData(500, 0, "5.00")]
        [InlineData(815, 0, "8.15")]
        public void Draw_LevelRun_ShouldCenterNativeRunInLowerBand(int level, int levelDec, string expectedText)
        {
            var harness = CreateDrawHarness(level, levelDec);
            using var display = harness.Display;
            display.Draw(CreateUninitialized<SpriteBatch>(), default);

            var slot = PerformanceUILayout.SkillPanel.LevelNumber.Slot;
            Assert.Equal(
                expectedText.Select(GetExpectedLevelSource).ToArray(),
                harness.Level.Select(d => d.Source).ToArray());

            // Full projected rectangles: the native run centered in the band, one cell each.
            var expectedRects = new List<Rectangle>();
            var runWidth = expectedText.Sum(ch => GetExpectedLevelSource(ch).Width);
            var x = slot.X + (slot.Width - runWidth) / 2;
            foreach (var ch in expectedText)
            {
                var source = GetExpectedLevelSource(ch);
                expectedRects.Add(new Rectangle(x, slot.Y, source.Width, slot.Height));
                x += source.Width;
            }

            Assert.Equal(expectedRects, harness.Level.Select(d => d.Destination).ToArray());
        }

        [Fact]
        public void Draw_LongerLevel_ShouldFitScaledRunInsideSlotWithoutOverflow()
        {
            // 9999 is hundredths-encoded "99.99": a 69 px native run in a 60 px slot.
            var harness = CreateDrawHarness(9999, 0);
            using var display = harness.Display;
            var batch = CreateUninitialized<SpriteBatch>();
            display.Draw(batch, default);

            var slot = PerformanceUILayout.SkillPanel.LevelNumber.Slot;
            Assert.Equal(5, harness.Level.Count);
            Assert.All(harness.Level, d => Assert.True(slot.Contains(d.Destination)));
            Assert.Equal(slot.X, harness.Level[0].Destination.X);
            Assert.Equal(slot.Right, harness.Level[^1].Destination.Right);
            Assert.All(harness.Level, d => Assert.True(d.Destination.Width < 16));
            Assert.All(harness.Level, d => Assert.True(d.Destination.Height < slot.Height));
            Assert.Equal(
                new[]
                {
                    GetExpectedLevelSource('9'),
                    GetExpectedLevelSource('9'),
                    GetExpectedLevelSource('.'),
                    GetExpectedLevelSource('9'),
                    GetExpectedLevelSource('9'),
                },
                harness.Level.Select(d => d.Source).ToArray());
        }

        [Fact]
        public void Draw_UnknownLevel_ShouldFallBackAtSlotOriginWithoutAtlasGlyphs()
        {
            var harness = CreateDrawHarness(0, 0);
            using var display = harness.Display;
            var font = new Mock<IFont>();
            SetPrivateField(display, "_font", font.Object);
            var batch = CreateUninitialized<SpriteBatch>();
            display.Draw(batch, default);

            Assert.Empty(harness.Level);
            var slot = PerformanceUILayout.SkillPanel.LevelNumber.Slot;
            Assert.Equal(new Vector2(slot.X, slot.Y), PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition);
            font.Verify(f => f.DrawStringWithShadow(
                batch,
                "--",
                PerformanceUILayout.SkillPanel.LevelNumber.FallbackPosition,
                Color.White,
                PerformanceUILayout.Visual.StandardShadowColor,
                PerformanceUILayout.Visual.StandardShadowOffset), Times.Once);
        }

        [Fact]
        public void Draw_ShouldDrawBadgeBehindLevelDigits()
        {
            var harness = CreateDrawHarness(50, 0);
            using var display = harness.Display;
            var batch = CreateUninitialized<SpriteBatch>();
            display.Draw(batch, default);

            var badge = Assert.Single(harness.DifficultyPanel);
            Assert.Equal(PerformanceUILayout.SkillPanel.DifficultyIcon.Bounds, badge.Destination);
            // BackToFront: larger depth = farther, so the badge sits behind its digits.
            Assert.Equal(PerformanceUILayout.SkillPanel.DifficultyIcon.BadgeDepth, badge.Depth);
            Assert.All(harness.Level, d => Assert.True(d.Depth < badge.Depth));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(9.99)]
        [InlineData(50.0)]
        [InlineData(50.5)]
        [InlineData(99.99)]
        [InlineData(100.0)]
        public void Draw_AchievementValues_ShouldShareOneScaleAndRightAlignCompleteGroup(double achievement)
        {
            var harness = CreateDrawHarness(50, 0);
            using var display = harness.Display;
            var batch = CreateUninitialized<SpriteBatch>();
            display.Draw(batch, new PerformanceFrameState { Achievement = achievement });

            var slot = PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot;
            var text = SkillPanelDisplay.FormatSkillText(achievement).TrimStart(); // leading format padding is not projected

            // Expected projection derived by hand from the slot and the native glyph metrics:
            // one constant scale pinned by the complete 185 px "100.00%" group, right-aligned
            // to the slot's right edge and bottom-aligned to its bottom edge. Deliberately not
            // via the production projection helper, so a left-aligned or mis-sized run fails.
            const int digitAdvance = 29;
            const int periodAdvance = 12;
            const int digitWidth = 28;
            const int periodWidth = 10;
            const int percentWidth = 28;
            const int percentHeight = 32;
            const int digitHeight = 42;
            const double scale = 165.0 / 185.0; // slot width / (5*29 + 12 + 28)

            var nativeWidth = percentWidth; // the trailing percent advance equals its cell width
            foreach (var ch in text)
            {
                nativeWidth += ch == '.' ? periodAdvance : digitAdvance;
            }

            var runWidth = (int)Math.Round(nativeWidth * scale);
            var runLeft = slot.Right - runWidth; // right-aligned: the group ends at the slot edge
            var digitsTop = slot.Bottom - (int)Math.Round(digitHeight * scale); // bottom-aligned

            Assert.Equal(text.Length, harness.Rate.Count);
            Assert.Equal(
                text.Select(GetExpectedLargeRateSource).ToArray(),
                harness.Rate.Select(d => d.Source).ToArray());

            var expectedRects = new List<Rectangle>();
            var advance = 0;
            foreach (var ch in text)
            {
                var glyphWidth = ch == '.' ? periodWidth : digitWidth;
                var left = runLeft + (int)Math.Round(advance * scale);
                var right = runLeft + (int)Math.Round((advance + glyphWidth) * scale);
                expectedRects.Add(new Rectangle(left, digitsTop, right - left,
                    (int)Math.Round(digitHeight * scale)));
                advance += ch == '.' ? periodAdvance : digitAdvance;
            }

            Assert.Equal(expectedRects, harness.Rate.Select(d => d.Destination).ToArray());
            Assert.All(harness.Rate, d => Assert.True(slot.Contains(d.Destination)));
            Assert.Equal(slot.Bottom, harness.Rate[0].Destination.Bottom);

            var percent = Assert.Single(harness.Percent);
            var scaledPercentWidth = (int)Math.Round(percentWidth * scale);
            var scaledPercentHeight = (int)Math.Round(percentHeight * scale);
            Assert.Equal(
                new Rectangle(slot.Right - scaledPercentWidth, slot.Bottom - scaledPercentHeight,
                    scaledPercentWidth, scaledPercentHeight),
                percent.Destination);
        }

        [Fact]
        public void Draw_CustomPercentTexture_ShouldAspectFitBottomRightInPercentCell()
        {
            var harness = CreateDrawHarness(percentWidth: 14, percentHeight: 32);
            using var display = harness.Display;
            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 50.0 });

            var cell = PerformanceUILayout.SkillPanel.SkillPercent.GetPercentDestination();
            var fitScale = Math.Min(cell.Width / 14.0, cell.Height / 32.0);
            var width = (int)Math.Round(14 * fitScale);
            var height = (int)Math.Round(32 * fitScale);
            var expected = new Rectangle(cell.Right - width, cell.Bottom - height, width, height);

            var percent = Assert.Single(harness.Percent);
            Assert.NotEqual(cell, expected);
            Assert.Equal(expected, percent.Destination);
            Assert.Equal(cell.Right, percent.Destination.Right);
            Assert.Equal(cell.Bottom, percent.Destination.Bottom);
        }

        [Theory]
        [InlineData(100.0, false)]
        [InlineData(100.0, true)]
        [InlineData(0.0, false)]
        [InlineData(0.0, true)]
        public void Draw_MaxSkill_ShouldFitBadgeIntoItsSlotOnlyWhenMax(double achievement, bool isMaxSkill)
        {
            var harness = CreateDrawHarness(500, 0);
            using var display = harness.Display;
            var batch = CreateUninitialized<SpriteBatch>();
            display.Draw(batch, new PerformanceFrameState { Achievement = achievement, IsMaxSkill = isMaxSkill });

            var slot = PerformanceUILayout.SkillPanel.SkillPercent.MaxBadgeSlot;
            if (!isMaxSkill)
            {
                Assert.Empty(harness.MaxBadge);
                return;
            }

            var badge = Assert.Single(harness.MaxBadge);
            var expected = LayoutGeometry.ComputeAspectFit(slot, 100, 42);
            Assert.Equal(expected, badge.Destination);
            Assert.True(slot.Contains(badge.Destination));
        }

        [Fact]
        public void Draw_MaxSkill_ShouldNotMoveOrResizeAchievementGroup()
        {
            var withoutMax = CreateDrawHarness(500, 0);
            var withMax = CreateDrawHarness(500, 0);
            using var displayWithoutMax = withoutMax.Display;
            using var displayWithMax = withMax.Display;
            var batch = CreateUninitialized<SpriteBatch>();

            displayWithoutMax.Draw(batch, new PerformanceFrameState { Achievement = 100.0 });
            displayWithMax.Draw(batch, new PerformanceFrameState { Achievement = 100.0, IsMaxSkill = true });

            Assert.Equal(
                withoutMax.Rate.Select(d => (d.Destination, d.Source)).ToArray(),
                withMax.Rate.Select(d => (d.Destination, d.Source)).ToArray());
            Assert.Equal(
                Assert.Single(withoutMax.Percent).Destination,
                Assert.Single(withMax.Percent).Destination);
            Assert.Empty(withoutMax.MaxBadge);
            Assert.Single(withMax.MaxBadge);
        }

        [Fact]
        public void Draw_MaxSkillWithoutBadgeTexture_ShouldNotDrawBadge()
        {
            var harness = CreateDrawHarness(50, 0);
            using var display = harness.Display;
            SetPrivateField(display, "_maxBadgeTexture", null);
            var batch = CreateUninitialized<SpriteBatch>();

            var exception = Record.Exception(() =>
                display.Draw(batch, new PerformanceFrameState { Achievement = 100.0, IsMaxSkill = true }));

            Assert.Null(exception);
            Assert.Empty(harness.MaxBadge);
        }

        [Fact]
        public void SkillPercentRunDestination_WithOrWithoutPercent_ShouldMeasureOnePercentCell()
        {
            Assert.Equal(
                PerformanceUILayout.SkillPanel.SkillPercent.GetRunDestination("100.00"),
                PerformanceUILayout.SkillPanel.SkillPercent.GetRunDestination("100.00%"));
        }

        [Fact]
        public void SkillPanelLayout_ShouldMatchDesignSlots()
        {
            Assert.Equal(new Rectangle(36, 516, 60, 60), PerformanceUILayout.SkillPanel.DifficultyIcon.Bounds);
            Assert.Equal(new Rectangle(36, 540, 60, 32), PerformanceUILayout.SkillPanel.LevelNumber.Slot);
            Assert.Equal(new Rectangle(104, 527, 165, 42), PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot);
            Assert.Equal(new Rectangle(169, 579, 100, 28), PerformanceUILayout.SkillPanel.SkillPercent.MaxBadgeSlot);
            Assert.Equal(new Vector2(110, 613), PerformanceUILayout.SkillPanel.GameSkill.NumbersPosition);
            Assert.Equal(53, PerformanceUILayout.SkillPanel.LevelNumber.ReferenceWidth);

            // One constant scale pinned by the widest complete group, derived from the
            // actual advances (5 digits, period, percent) rather than an approximate width.
            Assert.Equal(PerformanceUILayout.SkillPanel.SkillPercent.ReferenceGroup,
                SkillPanelDisplay.FormatSkillText(100.0) + "%");
            Assert.Equal(
                5 * PerformanceUILayout.SkillPanel.SkillPercent.DigitAdvance
                    + PerformanceUILayout.SkillPanel.SkillPercent.PeriodAdvance
                    + PerformanceUILayout.SkillPanel.SkillPercent.PercentWidth,
                PerformanceUILayout.SkillPanel.SkillPercent.ReferenceWidth);
            Assert.Equal(
                PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot.Width / 185.0,
                PerformanceUILayout.SkillPanel.SkillPercent.Scale, 6);
        }

        [Fact]
        public void SkillPanelLayout_LevelSlot_ShouldBeContainedInCardBelowTierBand()
        {
            var card = PerformanceUILayout.SkillPanel.DifficultyIcon.Bounds;
            var level = PerformanceUILayout.SkillPanel.LevelNumber.Slot;

            Assert.True(card.Contains(level));
            Assert.True(level.Y >= card.Y + PerformanceUILayout.SkillPanel.DifficultyIcon.TierLabelHeight);
        }

        [Fact]
        public void SkillPanelLayout_CardAchievementMaxAndGameSkill_ShouldBeDisjointInsidePanel()
        {
            var panel = PerformanceUILayout.SkillPanel.PanelBounds;
            var card = PerformanceUILayout.SkillPanel.DifficultyIcon.Bounds;
            var level = PerformanceUILayout.SkillPanel.LevelNumber.Slot;
            var achievement = PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot;
            var maxBadge = PerformanceUILayout.SkillPanel.SkillPercent.MaxBadgeSlot;

            // The documented 5.00 acceptance fixture: capture the actual game-skill draw.
            // Higher out-of-range values (e.g. 1999.80 at level 99.99) predate this branch and
            // are out of scope for the game-skill row.
            var harness = CreateDrawHarness(level: 50, levelDec: 0);
            using var display = harness.Display;
            display.Draw(CreateUninitialized<SpriteBatch>(), new PerformanceFrameState { Achievement = 50.0 });
            Assert.NotEmpty(harness.GameSkill);
            var gameSkill = harness.GameSkill
                .Select(d => new Rectangle((int)d.Position.X, (int)d.Position.Y,
                    d.Source.Width, d.Source.Height))
                .Aggregate(Rectangle.Union);

            foreach (var slot in new[] { card, achievement, maxBadge, gameSkill })
            {
                Assert.True(panel.Contains(slot));
            }

            var disjoint = new[] { card, achievement, maxBadge, gameSkill };
            for (var i = 0; i < disjoint.Length; i++)
            {
                for (var j = i + 1; j < disjoint.Length; j++)
                {
                    Assert.False(disjoint[i].Intersects(disjoint[j]),
                        $"slots {disjoint[i]} and {disjoint[j]} must not overlap");
                }
            }

            // The level slot is intentionally contained in the card, not disjoint from it.
            Assert.True(card.Contains(level));
        }

        [Fact]
        public void SkillPanelLayout_JudgementCounts_ShouldStayClearOfNewSlots()
        {
            var achievement = PerformanceUILayout.SkillPanel.SkillPercent.AchievementSlot;
            var maxBadge = PerformanceUILayout.SkillPanel.SkillPercent.MaxBadgeSlot;
            var positions = new[]
            {
                PerformanceUILayout.SkillPanel.JudgementCounts.PerfectCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.GreatCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.GoodCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.PoorCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.MissCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.MaxComboCountPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.PerfectPercentPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.GreatPercentPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.GoodPercentPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.PoorPercentPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.MissPercentPos,
                PerformanceUILayout.SkillPanel.JudgementCounts.MaxComboPercentPos,
            };

            foreach (var position in positions)
            {
                var slot = new Rectangle((int)position.X, (int)position.Y,
                    PerformanceUILayout.SkillPanel.JudgementCounts.MaxDigits
                        * (int)PerformanceUILayout.SkillPanel.JudgementCounts.DigitSize.X,
                    (int)PerformanceUILayout.SkillPanel.JudgementCounts.DigitSize.Y);
                Assert.False(slot.Intersects(achievement));
                Assert.False(slot.Intersects(maxBadge));
            }
        }


        [Fact]
        public void Draw_WhenDisposed_ShouldReturnImmediately()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();
            SetPrivateField(display, "_disposed", true);
            SetPrivateField(display, "_font", CreateUninitialized<ManagedFont>());

            var exception = Record.Exception(() => display.Draw(null!, default));
            Assert.Null(exception);
        }

        [Fact]
        public void Draw_WhenSpriteBatchNull_ShouldReturnImmediately()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_font", CreateUninitialized<ManagedFont>());

            var exception = Record.Exception(() => display.Draw(null!, default));
            Assert.Null(exception);
        }

        [Fact]
        public void Draw_WhenFontNull_ShouldReturnImmediately()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();
            SetPrivateField(display, "_disposed", false);
            SetPrivateField(display, "_font", null);

            var exception = Record.Exception(() => display.Draw(null!, default));
            Assert.Null(exception);
        }

        #endregion

        #region Dispose Tests

        [Fact]
        public void Dispose_ShouldReleaseFontAndTextures()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();
            var mockTexture = new Mock<ITexture>();
            SetPrivateField(display, "_font", null);
            SetPrivateField(display, "_maxBadgeTexture", mockTexture.Object);
            SetPrivateField(display, "_disposed", false);

            display.Dispose();

            Assert.Null(GetPrivateField<ManagedFont?>(display, "_font"));
            Assert.Null(GetPrivateField<ITexture?>(display, "_maxBadgeTexture"));
            Assert.True(GetPrivateField<bool>(display, "_disposed"));
            mockTexture.Verify(t => t.RemoveReference(), Times.Once);
        }

        [Fact]
        public void Dispose_CalledTwice_ShouldNotThrow()
        {
            var display = CreateUninitialized<SkillPanelDisplay>();
            SetPrivateField(display, "_font", null);
            SetPrivateField(display, "_maxBadgeTexture", null);
            SetPrivateField(display, "_disposed", false);

            display.Dispose();
            var exception = Record.Exception(() => display.Dispose());
            Assert.Null(exception);
        }

        #endregion

    }
}
