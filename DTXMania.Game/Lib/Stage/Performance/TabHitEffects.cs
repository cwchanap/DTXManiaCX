using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Notation;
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
    /// tint-times-alpha convention, whose rendered brightness follows alpha².
    /// A missing sprite skips only that layer.
    /// </summary>
    internal sealed class TabHitEffects
    {
        private readonly SkinPalette _palette;
        private readonly TabModeArt _art;
        private readonly NotationGeometry _geometry;
        private readonly Func<int, int, Color>? _noteColor;

        // Lane fallback rows come from the same anchor source the HUD key caps
        // use. Lane 2 merges pedal hi-hat and left bass, so a judged note's
        // engraved row wins whenever its ID is in the notation chart.
        private readonly float[] _laneAnchorY = new float[PerformanceUILayout.LaneCount];
        private readonly float[] _laneEffectY = new float[PerformanceUILayout.LaneCount];
        private readonly Dictionary<int, float> _noteAnchorY = new();

        // The colour of each lane's newest burst.
        private readonly Color[] _laneColor = new Color[PerformanceUILayout.LaneCount];

        // Elapsed timers accumulate as double straight from the double
        // deltaTime; expiry is decided in the constants' own precision — a
        // slot is expired once (float)elapsed meets the float duration
        // constant — so every fixed-step sum retires exactly on its intended
        // frame (14 × 0.02 s ends the star too, where decimal 0.28 sits below
        // the promoted constant) and an expired slot is never submitted to
        // Draw. Projection still derives from the double elapsed, clamped.
        private readonly bool[] _laneActive = new bool[PerformanceUILayout.LaneCount];
        private readonly JudgementType[] _laneJudgement = new JudgementType[PerformanceUILayout.LaneCount];
        private readonly double[] _laneElapsed = new double[PerformanceUILayout.LaneCount];
        private bool _capActive;
        private JudgementType _capJudgement;
        private double _capElapsed;

        /// <param name="geometry">Where the notes stand; null for the first Tab layout.</param>
        /// <param name="noteColor">Colour of a burst by pad and channel of the note; null for the palette's lane colours.</param>
        internal TabHitEffects(
            SkinPalette palette, TabModeArt art, NotationChart chart,
            NotationGeometry? geometry = null, Func<int, int, Color>? noteColor = null)
        {
            _geometry = geometry ?? NotationGeometry.First;
            _noteColor = noteColor;
            _palette = palette;
            _art = art;
            foreach (var anchor in NotationStripLayout.GetKeyColumnLabels())
            {
                if (anchor.Lane >= 0 && anchor.Lane < _laneAnchorY.Length)
                    _laneAnchorY[anchor.Lane] = _geometry.StepToY(anchor.StaffStep);
            }
            foreach (var measure in chart.Measures)
                foreach (var entry in measure.Entries)
                    foreach (var head in entry.Heads)
                    {
                        float y = _geometry.StepToY(head.Position.StaffStep);
                        foreach (var note in head.Notes)
                            _noteAnchorY[note.Id] = y;
                    }
        }

        /// <summary>Record a judged hit: replace the lane slot and, for non-Miss, the shared cap slot.</summary>
        internal void OnJudgement(JudgementType type, int lane, int noteRef = -1, int channel = 0)
        {
            if (lane < 0 || lane >= PerformanceUILayout.LaneCount)
                return;
            _laneJudgement[lane] = type;
            _laneEffectY[lane] = _noteAnchorY.TryGetValue(noteRef, out float noteY) ? noteY : _laneAnchorY[lane];
            _laneColor[lane] = _noteColor?.Invoke(lane, channel) ?? _palette.LaneColor(lane);
            _laneElapsed[lane] = 0;
            _laneActive[lane] = true;
            if (type == JudgementType.Miss)
                return;
            _capJudgement = type;
            _capElapsed = 0;
            _capActive = true;
        }

        /// <summary>Advance every slot by <paramref name="deltaTime"/> seconds; expired slots retire.</summary>
        internal void Update(double deltaTime)
        {
            if (!(deltaTime > 0))
                return;
            for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
            {
                if (!_laneActive[lane])
                    continue;
                _laneElapsed[lane] += deltaTime;
                if ((float)_laneElapsed[lane] >= SlotDuration(_laneJudgement[lane]))
                    _laneActive[lane] = false;
            }
            if (_capActive)
            {
                _capElapsed += deltaTime;
                if ((float)_capElapsed >= CapDurationSeconds)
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
            if (_art.HitCap is not ITexture texture || texture.IsDisposed || CapState() is not { } state)
                return;
            var dimensions = TextureDimensions(texture, CapWidth, CapHeight);
            DrawLayer(texture, spriteBatch, CapSnapshot(_geometry.StripTop, state, dimensions));
            DrawLayer(texture, spriteBatch, CapSnapshot(_geometry.StripBottom, state, dimensions));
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
                || (float)_laneElapsed[lane] >= BurstDurationSeconds)
                return null;
            var (scale, alpha) = Project(_laneElapsed[lane], BurstStartScale, BurstScaleOneTimeSeconds, BurstEndScale, BurstDurationSeconds);
            scale *= BurstScaleFactor(_laneJudgement[lane]);
            return LaneSnapshot(lane, scale, alpha, 0f, _laneColor[lane],
                CenteredDestination(LaneCenter(lane), BurstSize, BurstSize, scale,
                    TextureDimensions(_art.HitBurst, BurstSize, BurstSize)));
        }

        private TabHitEffectSnapshot? StarEffect(int lane)
        {
            if (!_laneActive[lane] || _laneJudgement[lane] != JudgementType.Perfect
                || (float)_laneElapsed[lane] >= StarDurationSeconds)
                return null;
            var (scale, alpha) = Project(_laneElapsed[lane], StarStartScale, StarScaleOneTimeSeconds, StarEndScale, StarDurationSeconds);
            return LaneSnapshot(lane, scale, alpha, 0f, _palette.Perfect,
                CenteredDestination(LaneCenter(lane), StarSize, StarSize, scale,
                    TextureDimensions(_art.HitFlare, StarSize, StarSize)));
        }

        private TabHitEffectSnapshot? PuffEffect(int lane)
        {
            if (!_laneActive[lane] || _laneJudgement[lane] != JudgementType.Miss
                || (float)_laneElapsed[lane] >= PuffDurationSeconds)
                return null;
            float drift = PuffDrift(_laneElapsed[lane]);
            var (scale, alpha) = Project(_laneElapsed[lane], PuffStartScale, PuffScaleOneTimeSeconds, PuffEndScale, PuffDurationSeconds);
            return LaneSnapshot(lane, scale, alpha, drift, _palette.Miss,
                CenteredDestination(new Vector2(HitMarkerX, LaneCenter(lane).Y + drift), PuffSize, PuffSize, scale,
                    TextureDimensions(_art.MissPuff, PuffSize, PuffSize)));
        }

        private TabHitEffectSnapshot? CapEffect(float centerY)
        {
            if (CapState() is not { } state)
                return null;
            return CapSnapshot(centerY, state, TextureDimensions(_art.HitCap, CapWidth, CapHeight));
        }

        private (float Scale, float Alpha, Color Tint)? CapState()
        {
            if (!_capActive || (float)_capElapsed >= CapDurationSeconds)
                return null;
            var (scale, alpha) = Project(_capElapsed, CapStartScale, CapScaleOneTimeSeconds, CapEndScale, CapDurationSeconds);
            return (scale, alpha, _palette.ForJudgement(_capJudgement));
        }

        private TabHitEffectSnapshot CapSnapshot(float centerY, (float Scale, float Alpha, Color Tint) state, (int Width, int Height) texture) =>
            new(true, _capJudgement, _capElapsed, state.Scale, state.Alpha, 0f, state.Tint,
                CenteredDestination(new Vector2(HitMarkerX, centerY), CapWidth, CapHeight, state.Scale, texture));

        // Linear interpolation between the named scale points, progress clamped:
        // start scale rises to 1 at the scale-1 time, then coasts to the end
        // scale; alpha holds StartAlpha through the scale-1 time, then lerps
        // linearly to EndAlpha at the duration. This is the projected alpha;
        // additive brightness squares it under the Nx convention. Progress
        // derives from the double elapsed and only converts to float for the
        // final draw values.
        private static (float Scale, float Alpha) Project(double elapsed, float startScale, float scaleOneTime, float endScale, float duration)
        {
            double t = Math.Clamp(elapsed, 0d, duration);
            bool holding = t <= scaleOneTime;
            float progress = (float)(holding
                ? t / scaleOneTime
                : (t - scaleOneTime) / (duration - scaleOneTime));
            float scale = holding
                ? MathHelper.Lerp(startScale, 1f, progress)
                : MathHelper.Lerp(1f, endScale, progress);
            float alpha = holding
                ? StartAlpha
                : MathHelper.Lerp(StartAlpha, EndAlpha, progress);
            return (scale, alpha);
        }

        private static float PuffDrift(double elapsed) =>
            PuffDriftDistance * (float)Math.Clamp(elapsed / PuffDurationSeconds, 0d, 1d);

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

        // Whole-PNG destination for the nominal box (nominal size × scale) with
        // the texture's own aspect ratio preserved: the entire texture is fitted
        // inside the box (uniform factor min(boxW/texW, boxH/texH)) and centered
        // on the anchor, rounded to pixels (NxAttackEffectManager's
        // centered-destination convention; ink never cropped or stretched).
        internal static Rectangle CenteredDestination(Vector2 center, float nominalWidth, float nominalHeight, float scale, (int Width, int Height) texture)
        {
            float boxWidth = nominalWidth * scale;
            float boxHeight = nominalHeight * scale;
            int textureWidth = texture.Width > 0 ? texture.Width : Math.Max(1, (int)nominalWidth);
            int textureHeight = texture.Height > 0 ? texture.Height : Math.Max(1, (int)nominalHeight);
            float fit = Math.Min(boxWidth / textureWidth, boxHeight / textureHeight);
            int width = Math.Max(1, (int)MathF.Round(textureWidth * fit));
            int height = Math.Max(1, (int)MathF.Round(textureHeight * fit));
            return new Rectangle(
                (int)MathF.Round(center.X - width / 2f),
                (int)MathF.Round(center.Y - height / 2f),
                width,
                height);
        }

        // The layer's texture dimensions for the aspect fit; a missing sprite is
        // never drawn, so its snapshot destination falls back to the nominal box.
        private static (int Width, int Height) TextureDimensions(ITexture? texture, float nominalWidth, float nominalHeight) =>
            texture is ITexture loaded ? (loaded.Width, loaded.Height) : ((int)nominalWidth, (int)nominalHeight);

        private Vector2 LaneCenter(int lane) => new(HitMarkerX, _laneEffectY[lane]);

        private TabHitEffectSnapshot LaneSnapshot(int lane, float scale, float alpha, float driftY, Color tint, Rectangle destination) =>
            new(true, _laneJudgement[lane], _laneElapsed[lane], scale, alpha, driftY, tint, destination);

        #endregion

        #region Test accessors

        internal TabHitEffectSnapshot BurstForTesting(int lane) => BurstEffect(lane) ?? default;

        internal TabHitEffectSnapshot StarForTesting(int lane) => StarEffect(lane) ?? default;

        internal TabHitEffectSnapshot PuffForTesting(int lane) => PuffEffect(lane) ?? default;

        internal TabHitEffectSnapshot CapTopForTesting() => CapEffect(_geometry.StripTop) ?? default;

        internal TabHitEffectSnapshot CapBottomForTesting() => CapEffect(_geometry.StripBottom) ?? default;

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
    }
}
