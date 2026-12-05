using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Pure projection of one active effect layer: state plus the values the
    /// additive draw consumes (destination already rounded to pixels; the tint
    /// is raw — the draw multiplies it by <see cref="Alpha"/>).
    /// </summary>
    internal readonly record struct TabHitEffectSnapshot(
        bool Active,
        JudgementType Judgement,
        double ElapsedSeconds,
        float Scale,
        float Alpha,
        float DriftY,
        Color Tint,
        Rectangle Destination);

    /// <summary>
    /// HPA-724 Tab-mode strip hit effects: one fixed slot per lane (newest
    /// judgement replaces it wholesale) plus one shared hit-line cap slot fed
    /// only by non-Miss judgements. Borrows the skin art and palette and owns
    /// only animation state; every layer projects from the
    /// <see cref="PerformanceUILayout.TabHitEffects"/> constants (seconds) and
    /// draws through the stage's additive batch with NxAttackEffectManager's
    /// tint-times-alpha convention. A missing sprite skips only that layer.
    /// </summary>
    internal sealed class TabHitEffects
    {
        private readonly SkinPalette _palette;
        private readonly TabModeArt _art;

        // Lane → staff-row Y from the same anchor source the HUD key caps use;
        // GetKeyColumnLabels allocates per call, so it is read exactly once.
        private readonly float[] _laneAnchorY = new float[PerformanceUILayout.LaneCount];

        // Elapsed timers stay float so expiry compares against the float
        // duration constants without a double/float rounding gap.
        private readonly bool[] _laneActive = new bool[PerformanceUILayout.LaneCount];
        private readonly JudgementType[] _laneJudgement = new JudgementType[PerformanceUILayout.LaneCount];
        private readonly float[] _laneElapsed = new float[PerformanceUILayout.LaneCount];
        private bool _capActive;
        private JudgementType _capJudgement;
        private float _capElapsed;

        internal TabHitEffects(SkinPalette palette, TabModeArt art)
        {
            _palette = palette;
            _art = art;
            foreach (var anchor in NotationStripLayout.GetKeyColumnLabels())
            {
                if (anchor.Lane >= 0 && anchor.Lane < _laneAnchorY.Length)
                    _laneAnchorY[anchor.Lane] = anchor.YPx;
            }
        }

        /// <summary>Record a judged hit: replace the lane slot and, for non-Miss, the shared cap slot.</summary>
        internal void OnJudgement(JudgementType type, int lane)
        {
            if (lane < 0 || lane >= PerformanceUILayout.LaneCount)
                return;
            _laneJudgement[lane] = type;
            _laneElapsed[lane] = 0f;
            _laneActive[lane] = true;
            if (type == JudgementType.Miss)
                return;
            _capJudgement = type;
            _capElapsed = 0f;
            _capActive = true;
        }

        /// <summary>Advance every slot by <paramref name="deltaTime"/> seconds; expired slots retire.</summary>
        internal void Update(double deltaTime)
        {
            float dt = (float)deltaTime;
            for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            {
                if (!_laneActive[lane])
                    continue;
                _laneElapsed[lane] += dt;
                if (_laneElapsed[lane] >= SlotDuration(_laneJudgement[lane]))
                    _laneActive[lane] = false;
            }
            if (_capActive)
            {
                _capElapsed += dt;
                if (_capElapsed >= CapDurationSeconds)
                    _capActive = false;
            }
        }

        /// <summary>Draw active layers in the stage's additive batch: burst then star per lane, puff for Miss, both caps last.</summary>
        internal void Draw(SpriteBatch? spriteBatch)
        {
            for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            {
                if (!_laneActive[lane])
                    continue;
                switch (_laneJudgement[lane])
                {
                    case JudgementType.Miss:
                        DrawPuff(spriteBatch, lane);
                        break;
                    case JudgementType.Perfect:
                        DrawBurst(spriteBatch, lane);
                        DrawStar(spriteBatch, lane);
                        break;
                    default:
                        DrawBurst(spriteBatch, lane);
                        break;
                }
            }
            DrawCaps(spriteBatch);
        }

        #region Draw

        private void DrawBurst(SpriteBatch? spriteBatch, int lane)
        {
            if (_art.HitBurst is not ITexture texture || texture.IsDisposed || BurstEffect(lane) is not { } effect)
                return;
            DrawLayer(texture, spriteBatch, effect);
        }

        private void DrawStar(SpriteBatch? spriteBatch, int lane)
        {
            if (_art.HitFlare is not ITexture texture || texture.IsDisposed || StarEffect(lane) is not { } effect)
                return;
            DrawLayer(texture, spriteBatch, effect);
        }

        private void DrawPuff(SpriteBatch? spriteBatch, int lane)
        {
            if (_art.MissPuff is not ITexture texture || texture.IsDisposed || PuffEffect(lane) is not { } effect)
                return;
            DrawLayer(texture, spriteBatch, effect);
        }

        private void DrawCaps(SpriteBatch? spriteBatch)
        {
            if (_art.HitCap is not ITexture texture || texture.IsDisposed || CapEffect(StripTop) is not { } top)
                return;
            DrawLayer(texture, spriteBatch, top);
            if (CapEffect(StripBottom) is not { } bottom)
                return;
            DrawLayer(texture, spriteBatch, bottom);
        }

        // MonoGame's draw call is non-nullable; the '!' records the headless seam
        // (tests drive Draw with a null batch through mock textures).
        private static void DrawLayer(ITexture texture, SpriteBatch? spriteBatch, in TabHitEffectSnapshot effect) =>
            texture.Draw(spriteBatch!, effect.Destination, null, effect.Tint * effect.Alpha, 0f, Vector2.Zero, SpriteEffects.None, 0f);

        #endregion

        #region Projections

        private TabHitEffectSnapshot? BurstEffect(int lane)
        {
            if (!_laneActive[lane] || _laneJudgement[lane] == JudgementType.Miss
                || _laneElapsed[lane] >= BurstDurationSeconds)
                return null;
            var (scale, alpha) = Project(_laneElapsed[lane], BurstStartScale, BurstScaleOneTimeSeconds, BurstEndScale, BurstDurationSeconds);
            scale *= BurstScaleFactor(_laneJudgement[lane]);
            return LaneSnapshot(lane, scale, alpha, 0f, PerformanceUILayout.GetLaneColor(lane),
                CenteredDestination(LaneCenter(lane), BurstSize, BurstSize, scale));
        }

        private TabHitEffectSnapshot? StarEffect(int lane)
        {
            if (!_laneActive[lane] || _laneJudgement[lane] != JudgementType.Perfect
                || _laneElapsed[lane] >= StarDurationSeconds)
                return null;
            var (scale, alpha) = Project(_laneElapsed[lane], StarStartScale, StarScaleOneTimeSeconds, StarEndScale, StarDurationSeconds);
            return LaneSnapshot(lane, scale, alpha, 0f, _palette.Perfect,
                CenteredDestination(LaneCenter(lane), StarSize, StarSize, scale));
        }

        private TabHitEffectSnapshot? PuffEffect(int lane)
        {
            if (!_laneActive[lane] || _laneJudgement[lane] != JudgementType.Miss
                || _laneElapsed[lane] >= PuffDurationSeconds)
                return null;
            float drift = PuffDrift(_laneElapsed[lane]);
            var (scale, alpha) = Project(_laneElapsed[lane], PuffStartScale, PuffScaleOneTimeSeconds, PuffEndScale, PuffDurationSeconds);
            return LaneSnapshot(lane, scale, alpha, drift, _palette.Miss,
                CenteredDestination(new Vector2(HitMarkerX, _laneAnchorY[lane] + drift), PuffSize, PuffSize, scale));
        }

        private TabHitEffectSnapshot? CapEffect(float centerY)
        {
            if (!_capActive || _capElapsed >= CapDurationSeconds)
                return null;
            var (scale, alpha) = Project(_capElapsed, CapStartScale, CapScaleOneTimeSeconds, CapEndScale, CapDurationSeconds);
            return new TabHitEffectSnapshot(true, _capJudgement, _capElapsed, scale, alpha, 0f,
                _palette.ForJudgement(_capJudgement),
                CenteredDestination(new Vector2(HitMarkerX, centerY), CapWidth, CapHeight, scale));
        }

        // Linear interpolation between the named scale points, progress clamped:
        // start scale rises to 1 at the scale-1 time, then coasts to the end
        // scale; alpha holds StartAlpha through the scale-1 time, then fades
        // linearly to EndAlpha at the duration.
        private static (float Scale, float Alpha) Project(float elapsed, float startScale, float scaleOneTime, float endScale, float duration)
        {
            float t = Math.Clamp(elapsed, 0f, duration);
            bool holding = t <= scaleOneTime;
            float progress = holding
                ? t / scaleOneTime
                : (t - scaleOneTime) / (duration - scaleOneTime);
            float scale = holding
                ? MathHelper.Lerp(startScale, 1f, progress)
                : MathHelper.Lerp(1f, endScale, progress);
            float alpha = holding
                ? StartAlpha
                : MathHelper.Lerp(StartAlpha, EndAlpha, progress);
            return (scale, alpha);
        }

        private static float PuffDrift(float elapsed) =>
            PuffDriftDistance * Math.Clamp(elapsed / PuffDurationSeconds, 0f, 1f);

        private static float BurstScaleFactor(JudgementType type) => type switch
        {
            JudgementType.Perfect => PerfectBurstScaleFactor,
            JudgementType.Great => GreatBurstScaleFactor,
            JudgementType.Good => GoodBurstScaleFactor,
            _ => PoorBurstScaleFactor,
        };

        // A lane slot lives until its longest layer expires: the Perfect star
        // outlives its burst, the Miss smoke the longest of all.
        private static float SlotDuration(JudgementType type) => type switch
        {
            JudgementType.Perfect => StarDurationSeconds,
            JudgementType.Miss => PuffDurationSeconds,
            _ => BurstDurationSeconds,
        };

        // Whole-PNG destination at scale, rounded to pixels (NxAttackEffectManager's
        // centered-destination convention; ink never cropped or stretched).
        private static Rectangle CenteredDestination(Vector2 center, float nominalWidth, float nominalHeight, float scale)
        {
            int width = Math.Max(1, (int)MathF.Round(nominalWidth * scale));
            int height = Math.Max(1, (int)MathF.Round(nominalHeight * scale));
            return new Rectangle(
                (int)MathF.Round(center.X - width / 2f),
                (int)MathF.Round(center.Y - height / 2f),
                width,
                height);
        }

        private Vector2 LaneCenter(int lane) => new(HitMarkerX, _laneAnchorY[lane]);

        private TabHitEffectSnapshot LaneSnapshot(int lane, float scale, float alpha, float driftY, Color tint, Rectangle destination) =>
            new(true, _laneJudgement[lane], _laneElapsed[lane], scale, alpha, driftY, tint, destination);

        #endregion

        #region Test accessors

        internal TabHitEffectSnapshot BurstForTesting(int lane) => BurstEffect(lane) ?? default;

        internal TabHitEffectSnapshot StarForTesting(int lane) => StarEffect(lane) ?? default;

        internal TabHitEffectSnapshot PuffForTesting(int lane) => PuffEffect(lane) ?? default;

        internal TabHitEffectSnapshot CapTopForTesting() => CapEffect(StripTop) ?? default;

        internal TabHitEffectSnapshot CapBottomForTesting() => CapEffect(StripBottom) ?? default;

        #endregion

        // Fully qualified PerformanceUILayout.TabHitEffects constants: this class
        // shares the name, so the layout class is always spelled out.
        private static float BurstSize => PerformanceUILayout.TabHitEffects.BurstSize;
        private static float StarSize => PerformanceUILayout.TabHitEffects.StarSize;
        private static float CapWidth => PerformanceUILayout.TabHitEffects.CapWidth;
        private static float CapHeight => PerformanceUILayout.TabHitEffects.CapHeight;
        private static float PuffSize => PerformanceUILayout.TabHitEffects.PuffSize;
        private static float StartAlpha => PerformanceUILayout.TabHitEffects.StartAlpha;
        private static float EndAlpha => PerformanceUILayout.TabHitEffects.EndAlpha;
        private static float BurstStartScale => PerformanceUILayout.TabHitEffects.BurstStartScale;
        private static float BurstScaleOneTimeSeconds => PerformanceUILayout.TabHitEffects.BurstScaleOneTimeSeconds;
        private static float BurstEndScale => PerformanceUILayout.TabHitEffects.BurstEndScale;
        private static float BurstDurationSeconds => PerformanceUILayout.TabHitEffects.BurstDurationSeconds;
        private static float StarStartScale => PerformanceUILayout.TabHitEffects.StarStartScale;
        private static float StarScaleOneTimeSeconds => PerformanceUILayout.TabHitEffects.StarScaleOneTimeSeconds;
        private static float StarEndScale => PerformanceUILayout.TabHitEffects.StarEndScale;
        private static float StarDurationSeconds => PerformanceUILayout.TabHitEffects.StarDurationSeconds;
        private static float CapStartScale => PerformanceUILayout.TabHitEffects.CapStartScale;
        private static float CapScaleOneTimeSeconds => PerformanceUILayout.TabHitEffects.CapScaleOneTimeSeconds;
        private static float CapEndScale => PerformanceUILayout.TabHitEffects.CapEndScale;
        private static float CapDurationSeconds => PerformanceUILayout.TabHitEffects.CapDurationSeconds;
        private static float PuffStartScale => PerformanceUILayout.TabHitEffects.PuffStartScale;
        private static float PuffScaleOneTimeSeconds => PerformanceUILayout.TabHitEffects.PuffScaleOneTimeSeconds;
        private static float PuffEndScale => PerformanceUILayout.TabHitEffects.PuffEndScale;
        private static float PuffDurationSeconds => PerformanceUILayout.TabHitEffects.PuffDurationSeconds;
        private static float PuffDriftDistance => PerformanceUILayout.TabHitEffects.PuffDriftDistance;
        private static float PerfectBurstScaleFactor => PerformanceUILayout.TabHitEffects.PerfectBurstScaleFactor;
        private static float GreatBurstScaleFactor => PerformanceUILayout.TabHitEffects.GreatBurstScaleFactor;
        private static float GoodBurstScaleFactor => PerformanceUILayout.TabHitEffects.GoodBurstScaleFactor;
        private static float PoorBurstScaleFactor => PerformanceUILayout.TabHitEffects.PoorBurstScaleFactor;
        private static float HitMarkerX => PerformanceUILayout.NotationStrip.HitMarkerX;
        private static float StripTop => PerformanceUILayout.NotationStrip.StripTop;
        private static float StripBottom => PerformanceUILayout.NotationStrip.StripBottom;
    }
}
