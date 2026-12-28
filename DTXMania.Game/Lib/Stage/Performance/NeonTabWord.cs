#nullable enable

using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The one judgment word of the CX Neon Tab screen (DTXCX-102) with its timing text: it
    /// comes in large and glowing, settles, rises a little and fades. The sheet is borrowed.
    /// </summary>
    internal sealed class NeonTabWord
    {
        private const float LifeSeconds = 0.44f;
        private const float FadeSeconds = 0.26f;
        private const float SettleSeconds = 0.12f;
        private const float ExtraScale = 0.15f;
        private const float RisePerSecond = 22f;
        private const float MaxRise = 9f;

        private readonly ITexture _sheet;
        private readonly NeonTextLine _timing;
        private JudgementType? _judgement;
        private Color _timingColor;
        private double _age;

        public NeonTabWord(ITexture sheet, NeonFontSet fonts)
        {
            _sheet = sheet;
            _timing = new NeonTextLine(fonts, TabNeonLayout.TimingLine);
        }

        internal static void PrepareFirstHit()
        {
            FirstHitWarmup.Compile<NeonTabWord>(nameof(Show), nameof(Update), nameof(Draw));
            _ = TabNeonLayout.Timing(0);
            _ = TabNeonLayout.WordBounds(1f);
            _ = TabNeonLayout.WordCell(JudgementType.Perfect, glow: true);
        }

        /// <summary>The timing written beside the word, or null.</summary>
        public string? TimingText { get; private set; }

        public NeonWord? Word
        {
            get
            {
                if (_judgement is not { } judgement)
                    return null;
                float glow = Math.Max(0f, 1f - (float)_age / SettleSeconds);
                return new NeonWord(
                    judgement, 1f + ExtraScale * glow, Math.Min(1f, (LifeSeconds - (float)_age) / FadeSeconds), glow);
            }
        }

        /// <param name="deltaMs">How far off the hit was; null writes no timing.</param>
        public void Show(JudgementType judgement, double? deltaMs)
        {
            _judgement = judgement;
            _age = 0;
            TimingText = null;
            if (deltaMs is { } delta)
            {
                (TimingText, _timingColor) = TabNeonLayout.Timing(delta);
                _timing.Set(TimingText);
            }
        }

        public void Update(double deltaTime)
        {
            if (_judgement == null)
                return;
            _age += deltaTime;
            if ((float)_age >= LifeSeconds)
            {
                _judgement = null;
                TimingText = null;
            }
        }

        public void Draw(NeonCanvas canvas)
        {
            if (Word is not { } word)
                return;

            var (left, top, right, bottom) = TabNeonLayout.WordBounds(word.Scale);
            float rise = Math.Min(MaxRise, RisePerSecond * (float)_age);
            var bounds = new Rectangle(
                (int)MathF.Round(left), (int)MathF.Round(top - rise),
                (int)MathF.Round(right - left), (int)MathF.Round(bottom - top));
            if (word.Glow > 0f)
            {
                canvas.Image(
                    _sheet, bounds, TabNeonLayout.WordCell(word.Judgement, glow: true),
                    Color.White * (word.Glow * word.Alpha));
            }
            canvas.Image(
                _sheet, bounds, TabNeonLayout.WordCell(word.Judgement, glow: false), Color.White * word.Alpha);
            if (TimingText != null)
                canvas.Text(_timing.Label, _timing.Slot with { Color = _timingColor * word.Alpha });
        }
    }
}
