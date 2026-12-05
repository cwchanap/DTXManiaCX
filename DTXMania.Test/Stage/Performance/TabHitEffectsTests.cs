using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Performance;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;

namespace DTXMania.Test.Stage.Performance
{
    [Trait("Category", "Unit")]
    public class TabHitEffectsTests
    {
        // Staff-row anchor Y per lane (0..9), pinned from NotationStripLayout's drum
        // staff (LC B5 400, HH G5 420, LP D4 520, SN C5 460, HT E5 440, BD F4 500,
        // LT D5 450, FT A4 480, CY A5 410, RD F5 430) at hit-marker X 220.
        private static readonly float[] LaneAnchorY = { 400f, 420f, 520f, 460f, 440f, 500f, 450f, 480f, 410f, 430f };

        private static Mock<ITexture> Texture(int width, int height)
        {
            var texture = new Mock<ITexture>();
            texture.SetupGet(t => t.Width).Returns(width);
            texture.SetupGet(t => t.Height).Returns(height);
            return texture;
        }

        private static TabModeArt Art(Mock<ITexture>? burst, Mock<ITexture>? flare, Mock<ITexture>? cap, Mock<ITexture>? puff)
        {
            var resources = new Mock<IResourceManager>();

            void Loads(string path, Mock<ITexture>? texture)
            {
                if (texture == null)
                    return;
                ITexture value = texture.Object;
                resources.Setup(r => r.TryLoadTexture(path, out value)).Returns(true);
            }

            Loads("Graphics/7_Tab_hitburst.png", burst);
            Loads("Graphics/7_Tab_hitflare.png", flare);
            Loads("Graphics/7_Tab_hitcap.png", cap);
            Loads("Graphics/7_Tab_misspuff.png", puff);

            var theme = SkinTheme.Parse(new[]
            {
                "Tab.HitBurstTexture=Graphics/7_Tab_hitburst.png",
                "Tab.HitFlareTexture=Graphics/7_Tab_hitflare.png",
                "Tab.HitCapTexture=Graphics/7_Tab_hitcap.png",
                "Tab.ComboRingTexture=Graphics/7_Tab_comboring.png",
                "Tab.MissPuffTexture=Graphics/7_Tab_misspuff.png",
            });
            return TabModeArt.Load(resources.Object, theme);
        }

        private static (TabHitEffects Effects, Mock<ITexture> Burst, Mock<ITexture> Flare, Mock<ITexture> Cap, Mock<ITexture> Puff) Create()
        {
            var burst = Texture(128, 128);
            var flare = Texture(128, 128);
            var cap = Texture(128, 32);
            var puff = Texture(128, 128);
            var effects = new TabHitEffects(SkinPalette.Default, Art(burst, flare, cap, puff));
            return (effects, burst, flare, cap, puff);
        }

        // Odd pixel sizes shift the rect center by ±0.5px (round-half-even on odd
        // half-widths), matching NxAttackEffectManager's centered-destination
        // convention; lane Ys are multiples of 10, so the offsets are uniform.
        private static Rectangle BurstSpawnRect(int lane) => new(208, (int)LaneAnchorY[lane] - 12, 25, 25);

        private static Rectangle StarSpawnRect(int lane) => new(206, (int)LaneAnchorY[lane] - 14, 28, 28);

        private static Rectangle PuffSpawnRect(int lane) => new(191, (int)LaneAnchorY[lane] - 29, 58, 58);

        [Theory]
        [InlineData(JudgementType.Perfect, 0.35f)]
        [InlineData(JudgementType.Great, 0.2975f)]
        [InlineData(JudgementType.Good, 0.245f)]
        [InlineData(JudgementType.Poor, 0.1925f)]
        public void OnJudgement_WhenHit_ShouldScaleBurstByJudgementFactorAndTintCapByJudgement(JudgementType type, float expectedBurstScale)
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(type, 3);

            var burst = effects.BurstForTesting(3);
            Assert.True(burst.Active);
            Assert.Equal(type, burst.Judgement);
            Assert.Equal(expectedBurstScale, burst.Scale, 5);
            Assert.Equal(1f, burst.Alpha, 5);
            Assert.Equal(PerformanceUILayout.GetLaneColor(3), burst.Tint);
            Assert.Equal(0, burst.ElapsedSeconds, 6);
            Assert.Equal(0f, burst.DriftY, 5);

            var cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(type, cap.Judgement);
            Assert.Equal(0.7f, cap.Scale, 5);
            Assert.Equal(1f, cap.Alpha, 5);
            Assert.Equal(SkinPalette.Default.ForJudgement(type), cap.Tint);

            Assert.Equal(type == JudgementType.Perfect, effects.StarForTesting(3).Active);
            Assert.False(effects.PuffForTesting(3).Active);
        }

        [Fact]
        public void OnJudgement_WhenPerfect_ShouldSpawnStarWithPerfectTint()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Perfect, 6);

            var star = effects.StarForTesting(6);
            Assert.True(star.Active);
            Assert.Equal(JudgementType.Perfect, star.Judgement);
            Assert.Equal(0.35f, star.Scale, 5);
            Assert.Equal(1f, star.Alpha, 5);
            Assert.Equal(SkinPalette.Default.Perfect, star.Tint);
            Assert.Equal(0f, star.DriftY, 5);
        }

        [Fact]
        public void OnJudgement_WhenMiss_ShouldSpawnPuffOnlyWithoutCapFlare()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Miss, 2);

            var puff = effects.PuffForTesting(2);
            Assert.True(puff.Active);
            Assert.Equal(JudgementType.Miss, puff.Judgement);
            Assert.Equal(0.6f, puff.Scale, 5);
            Assert.Equal(1f, puff.Alpha, 5);
            Assert.Equal(SkinPalette.Default.Miss, puff.Tint);
            Assert.Equal(0f, puff.DriftY, 5);

            Assert.False(effects.BurstForTesting(2).Active);
            Assert.False(effects.StarForTesting(2).Active);
            Assert.False(effects.CapTopForTesting().Active);
            Assert.False(effects.CapBottomForTesting().Active);
        }

        [Fact]
        public void SpawnedPerfectEffects_ShouldPinExactSpawnDestinations()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Perfect, 0);

            Assert.Equal(new Rectangle(208, 388, 25, 25), effects.BurstForTesting(0).Destination);
            Assert.Equal(new Rectangle(206, 386, 28, 28), effects.StarForTesting(0).Destination);
            Assert.Equal(new Rectangle(192, 283, 56, 14), effects.CapTopForTesting().Destination);
            Assert.Equal(new Rectangle(192, 573, 56, 14), effects.CapBottomForTesting().Destination);
        }

        [Fact]
        public void SpawnedMissPuff_ShouldPinExactSpawnDestination()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Miss, 0);

            Assert.Equal(new Rectangle(191, 371, 58, 58), effects.PuffForTesting(0).Destination);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        [InlineData(9)]
        public void LaneEffects_ShouldCenterOnHitMarkerXAndStaffRow(int lane)
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Perfect, lane);
            Assert.Equal(BurstSpawnRect(lane), effects.BurstForTesting(lane).Destination);
            Assert.Equal(StarSpawnRect(lane), effects.StarForTesting(lane).Destination);

            effects.OnJudgement(JudgementType.Miss, lane);
            Assert.Equal(PuffSpawnRect(lane), effects.PuffForTesting(lane).Destination);
        }

        [Fact]
        public void Caps_ShouldCenterOnHitMarkerXAndStripEdges()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Good, 5);

            // Even pixel sizes keep the pixel-center exactly on the anchor.
            Assert.Equal(new Rectangle(192, 283, 56, 14), effects.CapTopForTesting().Destination);
            Assert.Equal(new Rectangle(192, 573, 56, 14), effects.CapBottomForTesting().Destination);
        }

        [Fact]
        public void BurstLifecycle_ShouldPinSpawnScaleOneMidFadeExactAndPastExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 3);

            effects.Update(0.06);
            var burst = effects.BurstForTesting(3);
            Assert.True(burst.Active);
            Assert.Equal(1f, burst.Scale, 5);
            Assert.Equal(1f, burst.Alpha, 5);

            effects.Update(0.095);
            burst = effects.BurstForTesting(3);
            Assert.True(burst.Active);
            Assert.Equal(1.15f, burst.Scale, 5);
            Assert.Equal(0.5f, burst.Alpha, 5);

            effects.Update(0.095);
            Assert.False(effects.BurstForTesting(3).Active);
        }

        [Fact]
        public void BurstLifecycle_WhenPerfectUpdatedFullDuration_ShouldStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 3);

            effects.Update(0.25);

            Assert.False(effects.BurstForTesting(3).Active);
        }

        [Fact]
        public void BurstLifecycle_WhenUpdatedPastExpiry_ShouldStayInactive()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Good, 3);

            effects.Update(0.3);

            Assert.False(effects.BurstForTesting(3).Active);
        }

        [Fact]
        public void PoorBurst_ShouldScaleItsWholeCurveByThePoorFactor()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Poor, 3);

            effects.Update(0.06);
            Assert.Equal(0.55f, effects.BurstForTesting(3).Scale, 5);

            effects.Update(0.095);
            Assert.Equal(1.15f * PerformanceUILayout.TabHitEffects.PoorBurstScaleFactor, effects.BurstForTesting(3).Scale, 5);
        }

        [Fact]
        public void StarLifecycle_ShouldPinCurveAndStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 6);

            effects.Update(0.06);
            var star = effects.StarForTesting(6);
            Assert.True(star.Active);
            Assert.Equal(1f, star.Scale, 5);
            Assert.Equal(1f, star.Alpha, 5);

            effects.Update(0.11);
            star = effects.StarForTesting(6);
            Assert.True(star.Active);
            Assert.Equal(1.075f, star.Scale, 5);
            Assert.Equal(0.5f, star.Alpha, 5);

            effects.Update(0.11);
            Assert.False(effects.StarForTesting(6).Active);
        }

        [Fact]
        public void StarLifecycle_WhenBurstExpired_ShouldStillDrawBeforeItsOwnExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 6);

            effects.Update(0.26);

            Assert.False(effects.BurstForTesting(6).Active);
            Assert.True(effects.StarForTesting(6).Active);
        }

        [Fact]
        public void StarLifecycle_WhenUpdatedFullDuration_ShouldStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 6);

            effects.Update(0.28);

            Assert.False(effects.StarForTesting(6).Active);
        }

        [Fact]
        public void CapLifecycle_ShouldPinCurveAndStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 3);

            effects.Update(0.04);
            var cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(1f, cap.Scale, 5);
            Assert.Equal(1f, cap.Alpha, 5);

            effects.Update(0.06);
            cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(1.075f, cap.Scale, 5);
            Assert.Equal(0.5f, cap.Alpha, 5);

            effects.Update(0.06);
            Assert.False(effects.CapTopForTesting().Active);
        }

        [Fact]
        public void CapLifecycle_WhenUpdatedFullDuration_ShouldStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 3);

            effects.Update(0.16);

            Assert.False(effects.CapTopForTesting().Active);
            Assert.False(effects.CapBottomForTesting().Active);
        }

        [Fact]
        public void PuffLifecycle_ShouldPinCurveDriftAndStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Miss, 2);

            effects.Update(0.08);
            var puff = effects.PuffForTesting(2);
            Assert.True(puff.Active);
            Assert.Equal(1f, puff.Scale, 5);
            Assert.Equal(1f, puff.Alpha, 5);
            Assert.Equal(2f, puff.DriftY, 5);

            effects.Update(0.12);
            puff = effects.PuffForTesting(2);
            Assert.True(puff.Active);
            Assert.Equal(1.1f, puff.Scale, 5);
            Assert.Equal(0.5f, puff.Alpha, 5);
            Assert.Equal(5f, puff.DriftY, 5);

            effects.Update(0.12);
            Assert.False(effects.PuffForTesting(2).Active);
        }

        [Fact]
        public void PuffLifecycle_WhenUpdatedFullDuration_ShouldStopAtExactExpiry()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Miss, 2);

            effects.Update(0.32);

            Assert.False(effects.PuffForTesting(2).Active);
        }

        [Fact]
        public void Chord_ShouldKeepEveryLaneSlotIndependent()
        {
            var (effects, _, _, _, _) = Create();

            effects.OnJudgement(JudgementType.Perfect, 0);
            effects.OnJudgement(JudgementType.Miss, 1);
            effects.OnJudgement(JudgementType.Great, 2);
            effects.OnJudgement(JudgementType.Poor, 3);
            effects.Update(0.05);

            Assert.True(effects.BurstForTesting(0).Active);
            Assert.True(effects.StarForTesting(0).Active);
            Assert.True(effects.PuffForTesting(1).Active);
            Assert.False(effects.StarForTesting(1).Active);
            Assert.True(effects.BurstForTesting(2).Active);
            Assert.False(effects.StarForTesting(2).Active);
            Assert.True(effects.BurstForTesting(3).Active);

            Assert.True(effects.CapTopForTesting().Active);
            Assert.Equal(JudgementType.Poor, effects.CapTopForTesting().Judgement);
        }

        [Fact]
        public void NewerJudgement_ShouldReplaceEntireLaneSlotIncludingStar()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 4);
            effects.Update(0.1);

            effects.OnJudgement(JudgementType.Miss, 4);

            Assert.False(effects.BurstForTesting(4).Active);
            Assert.False(effects.StarForTesting(4).Active);
            var puff = effects.PuffForTesting(4);
            Assert.True(puff.Active);
            Assert.Equal(0, puff.ElapsedSeconds, 6);

            // The shared cap slot is unrelated to lane 4's smoke: it keeps burning.
            var cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(JudgementType.Perfect, cap.Judgement);
            Assert.Equal(0.1, cap.ElapsedSeconds, 6);
        }

        [Fact]
        public void NewerJudgement_ShouldResetBurstFactorAndRespawnStar()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Great, 4);
            effects.Update(0.1);

            effects.OnJudgement(JudgementType.Perfect, 4);

            var burst = effects.BurstForTesting(4);
            Assert.True(burst.Active);
            Assert.Equal(0.35f, burst.Scale, 5);
            Assert.True(effects.StarForTesting(4).Active);
        }

        [Fact]
        public void CapFlare_ShouldKeepNewestNonMissJudgementAndIgnoreMiss()
        {
            var (effects, _, _, _, _) = Create();
            effects.OnJudgement(JudgementType.Good, 0);
            effects.Update(0.02);

            effects.OnJudgement(JudgementType.Poor, 1);
            effects.Update(0.03);
            var cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(JudgementType.Poor, cap.Judgement);
            Assert.Equal(0.03, cap.ElapsedSeconds, 6);

            // A Miss neither recolors nor resets the burning cap flare.
            effects.OnJudgement(JudgementType.Miss, 2);
            effects.Update(0.05);
            cap = effects.CapTopForTesting();
            Assert.True(cap.Active);
            Assert.Equal(JudgementType.Poor, cap.Judgement);
            Assert.Equal(0.08, cap.ElapsedSeconds, 6);

            // And it expires on its own schedule.
            effects.Update(0.08);
            Assert.False(effects.CapTopForTesting().Active);
        }

        [Fact]
        public void Draw_ShouldDrawBurstThenStarThenBothCapsWithExactArguments()
        {
            var (effects, burst, flare, cap, puff) = Create();
            effects.OnJudgement(JudgementType.Perfect, 3);

            var sequence = new MockSequence();
            burst.InSequence(sequence).Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()));
            flare.InSequence(sequence).Setup(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()));

            effects.Draw(null!);

            burst.Verify(t => t.Draw((SpriteBatch)null!, new Rectangle(208, 448, 25, 25), null,
                PerformanceUILayout.GetLaneColor(3), 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
            flare.Verify(t => t.Draw((SpriteBatch)null!, new Rectangle(206, 446, 28, 28), null,
                SkinPalette.Default.Perfect, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
            cap.Verify(t => t.Draw((SpriteBatch)null!, new Rectangle(192, 283, 56, 14), null,
                SkinPalette.Default.Perfect, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
            cap.Verify(t => t.Draw((SpriteBatch)null!, new Rectangle(192, 573, 56, 14), null,
                SkinPalette.Default.Perfect, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
            puff.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
        }

        [Fact]
        public void Draw_ShouldTintPuffByMissAndDriftItsDestination()
        {
            var (effects, _, _, _, puff) = Create();
            effects.OnJudgement(JudgementType.Miss, 0);
            effects.Update(0.08);

            effects.Draw(null!);

            // At the 80 ms scale-1 time the puff is full 96 px size, tinted Miss
            // (alpha still 1), drifted 2 px down the staff row.
            puff.Verify(t => t.Draw((SpriteBatch)null!, new Rectangle(172, 354, 96, 96), null,
                SkinPalette.Default.Miss, 0f, Vector2.Zero, SpriteEffects.None, 0f), Times.Once);
        }

        [Fact]
        public void Draw_WhenExpired_ShouldNotDrawAnything()
        {
            var (effects, burst, flare, cap, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 0);
            effects.Update(0.28);

            effects.Draw(null!);

            burst.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
            flare.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
            cap.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
        }

        [Fact]
        public void Draw_WhenPuffExpired_ShouldNotDrawSmoke()
        {
            var (effects, _, _, _, puff) = Create();
            effects.OnJudgement(JudgementType.Miss, 0);
            effects.Update(0.32);

            effects.Draw(null!);

            puff.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
        }

        [Fact]
        public void Draw_WhenBurstExpiredButStarAlive_ShouldDrawOnlyStar()
        {
            var (effects, burst, flare, cap, _) = Create();
            effects.OnJudgement(JudgementType.Perfect, 0);
            effects.Update(0.26);

            effects.Draw(null!);

            burst.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
            flare.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Once);
            cap.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
        }

        [Fact]
        public void Draw_WhenOnlyBurstArtIsPresent_ShouldSkipOnlyTheMissingLayers()
        {
            var burst = Texture(128, 128);
            var effects = new TabHitEffects(SkinPalette.Default, Art(burst, null, null, null));
            effects.OnJudgement(JudgementType.Perfect, 0);

            effects.Draw(null!);

            burst.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Once);
        }

        [Fact]
        public void Effects_WhenArtIsMissing_ShouldKeepStateButDrawNothing()
        {
            var effects = new TabHitEffects(SkinPalette.Default, TabModeArt.None);
            effects.OnJudgement(JudgementType.Perfect, 0);
            effects.OnJudgement(JudgementType.Miss, 1);

            effects.Draw(null!);

            Assert.True(effects.BurstForTesting(0).Active);
            Assert.True(effects.StarForTesting(0).Active);
            Assert.True(effects.CapTopForTesting().Active);
            Assert.True(effects.PuffForTesting(1).Active);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(10)]
        public void OnJudgement_WithOutOfRangeLane_ShouldBeIgnored(int lane)
        {
            var (effects, burst, _, cap, puff) = Create();

            effects.OnJudgement(JudgementType.Perfect, lane);
            effects.Draw(null!);

            burst.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
            cap.Verify(t => t.Draw(It.IsAny<SpriteBatch>(), It.IsAny<Rectangle>(), It.IsAny<Rectangle?>(),
                It.IsAny<Color>(), It.IsAny<float>(), It.IsAny<Vector2>(), It.IsAny<SpriteEffects>(), It.IsAny<float>()),
                Times.Never);
            for (int i = 0; i < PerformanceUILayout.LaneCount; i++)
            {
                Assert.False(effects.BurstForTesting(i).Active);
                Assert.False(effects.PuffForTesting(i).Active);
            }
        }
    }
}
