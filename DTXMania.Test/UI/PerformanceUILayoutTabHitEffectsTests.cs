using DTXMania.Game.Lib.UI.Layout;
using Xunit;

namespace DTXMania.Test.UI
{
    /// <summary>
    /// Pins the HPA-724 Tab hit-effect animation constants to the design table
    /// (start scale, scale-1 time, end scale/expiry, drift, judgement burst
    /// factors and combo-ring depth). Times are seconds — the playfield Update
    /// passes seconds; the design table is ms.
    /// </summary>
    [Trait("Category", "Unit")]
    public class PerformanceUILayoutTabHitEffectsTests
    {
        [Fact]
        public void TabHitEffects_ShouldPinNominalDestinations()
        {
            Assert.Equal(100f, PerformanceUILayout.TabHitEffects.BurstSize);
            Assert.Equal(144f, PerformanceUILayout.TabHitEffects.StarSize);
            Assert.Equal(128f, PerformanceUILayout.TabHitEffects.CapWidth);
            Assert.Equal(32f, PerformanceUILayout.TabHitEffects.CapHeight);
            Assert.Equal(96f, PerformanceUILayout.TabHitEffects.PuffSize);
            Assert.Equal(150f, PerformanceUILayout.TabHitEffects.ComboRingSize);
        }

        [Fact]
        public void TabHitEffects_ShouldPinBurstCurve()
        {
            Assert.Equal(0.35f, PerformanceUILayout.TabHitEffects.BurstStartScale);
            Assert.Equal(0.06f, PerformanceUILayout.TabHitEffects.BurstScaleOneTimeSeconds);
            Assert.Equal(1.3f, PerformanceUILayout.TabHitEffects.BurstEndScale);
            Assert.Equal(0.25f, PerformanceUILayout.TabHitEffects.BurstDurationSeconds);
        }

        [Fact]
        public void TabHitEffects_ShouldPinStarCurve()
        {
            Assert.Equal(0.35f, PerformanceUILayout.TabHitEffects.StarStartScale);
            Assert.Equal(0.06f, PerformanceUILayout.TabHitEffects.StarScaleOneTimeSeconds);
            Assert.Equal(1.15f, PerformanceUILayout.TabHitEffects.StarEndScale);
            Assert.Equal(0.28f, PerformanceUILayout.TabHitEffects.StarDurationSeconds);
        }

        [Fact]
        public void TabHitEffects_ShouldPinCapCurve()
        {
            Assert.Equal(0.7f, PerformanceUILayout.TabHitEffects.CapStartScale);
            Assert.Equal(0.04f, PerformanceUILayout.TabHitEffects.CapScaleOneTimeSeconds);
            Assert.Equal(1.15f, PerformanceUILayout.TabHitEffects.CapEndScale);
            Assert.Equal(0.16f, PerformanceUILayout.TabHitEffects.CapDurationSeconds);
        }

        [Fact]
        public void TabHitEffects_ShouldPinPuffCurveAndDrift()
        {
            Assert.Equal(0.6f, PerformanceUILayout.TabHitEffects.PuffStartScale);
            Assert.Equal(0.08f, PerformanceUILayout.TabHitEffects.PuffScaleOneTimeSeconds);
            Assert.Equal(1.2f, PerformanceUILayout.TabHitEffects.PuffEndScale);
            Assert.Equal(0.32f, PerformanceUILayout.TabHitEffects.PuffDurationSeconds);
            Assert.Equal(8f, PerformanceUILayout.TabHitEffects.PuffDriftDistance);
        }

        [Fact]
        public void TabHitEffects_ShouldPinComboRingCurve()
        {
            Assert.Equal(0.35f, PerformanceUILayout.TabHitEffects.ComboRingStartScale);
            Assert.Equal(1.3f, PerformanceUILayout.TabHitEffects.ComboRingEndScale);
            Assert.Equal(0.5f, PerformanceUILayout.TabHitEffects.ComboRingDurationSeconds);
        }

        [Fact]
        public void TabHitEffects_ShouldPinComboRingDepthBetweenBarFillAndTextShadow()
        {
            Assert.Equal(0.175f, PerformanceUILayout.TabHitEffects.DepthComboRing);
            Assert.True(PerformanceUILayout.TabHitEffects.DepthComboRing > PerformanceUILayout.TabHud.DepthTextShadow,
                "the ring draws behind the combo text shadow (BackToFront: larger = farther)");
            Assert.True(PerformanceUILayout.TabHitEffects.DepthComboRing < PerformanceUILayout.TabHud.DepthBarFill,
                "the ring draws in front of the panel/bar planes (BackToFront: smaller = nearer)");
        }

        [Fact]
        public void TabHitEffects_ShouldPinJudgementBurstScaleFactors()
        {
            Assert.Equal(1.00f, PerformanceUILayout.TabHitEffects.PerfectBurstScaleFactor);
            Assert.Equal(0.85f, PerformanceUILayout.TabHitEffects.GreatBurstScaleFactor);
            Assert.Equal(0.70f, PerformanceUILayout.TabHitEffects.GoodBurstScaleFactor);
            Assert.Equal(0.55f, PerformanceUILayout.TabHitEffects.PoorBurstScaleFactor);
        }
    }
}
