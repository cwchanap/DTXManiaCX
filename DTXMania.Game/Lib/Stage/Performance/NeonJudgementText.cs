#nullable enable

using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Assets = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.SpriteJudgementTextAssets;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>One lane's judgment word as it stands now; Glow is 1 at the hit and 0 at rest.</summary>
    internal readonly record struct NeonWord(JudgementType Judgement, float Scale, float Alpha, float Glow);

    /// <summary>
    /// The CX Neon judgment words (DTXCX-93): one slot per lane, so a new judgment replaces
    /// the word there. Motion and lifetime are those of <see cref="SpriteJudgementTextPopup"/>.
    /// The sheet is borrowed.
    /// </summary>
    internal sealed class NeonJudgementText
    {
        private static readonly Color Outline = new(2, 4, 26);

        private static readonly Vector2[] OutlineOffsets =
        {
            new(-1f, 0f), new(1f, 0f), new(0f, -1f), new(0f, 1f),
            new(-0.7f, -0.7f), new(0.7f, -0.7f), new(-0.7f, 0.7f), new(0.7f, 0.7f)
        };

        private readonly ITexture _sheet;
        private readonly Func<ITexture, bool> _isLost;
        private readonly SpriteJudgementTextPopup?[] _slots =
            new SpriteJudgementTextPopup?[PerformanceUILayout.LaneCount];
        private readonly NeonLabel?[] _written = new NeonLabel?[5];

        public NeonJudgementText(ITexture sheet, NeonFontSet fonts, Func<ITexture, bool>? isLost = null)
        {
            _sheet = sheet;
            _isLost = isLost ?? IsLost;
            for (int i = 0; i < _written.Length; i++)
                _written[i] = PerformanceNeonLayout.WrittenWord(fonts, (JudgementType)i);
        }

        internal static void PrepareFirstHit()
        {
            FirstHitWarmup.Compile<NeonJudgementText>(nameof(Spawn), nameof(Update), nameof(Draw), nameof(DrawWritten));
            _ = PerformanceNeonLayout.WordBounds(0, 1f);
            _ = PerformanceNeonLayout.JudgementCell(JudgementType.Perfect, glow: true);
        }

        public void Spawn(JudgementEvent judgement)
        {
            if (judgement.Lane < 0 || judgement.Lane >= _slots.Length)
                return;

            // The position is unused: the word is placed by its lane.
            _slots[judgement.Lane] = new SpriteJudgementTextPopup(
                judgement.Type, PerformanceNeonLayout.JudgementCell(judgement.Type, glow: false), Vector2.Zero);
        }

        public void Update(double deltaTime)
        {
            for (int lane = 0; lane < _slots.Length; lane++)
            {
                if (_slots[lane] is { } word && !word.Update(deltaTime))
                    _slots[lane] = null;
            }
        }

        public void Clear() => Array.Clear(_slots);

        public NeonWord? Word(int lane)
        {
            if (lane < 0 || lane >= _slots.Length || _slots[lane] is not { } word)
                return null;

            // The glow goes out as the word shrinks to its size at rest.
            float glow = MathHelper.Clamp(
                (word.Scale - Assets.SettledScale) / (Assets.InitialScale - Assets.SettledScale), 0f, 1f);
            return new NeonWord(word.JudgementType, word.Scale, word.Alpha, glow);
        }

        /// <summary>Draws every word; written in Kanit while the lettering picture is lost.</summary>
        public void Draw(NeonCanvas canvas)
        {
            bool lost = _isLost(_sheet);
            for (int lane = 0; lane < _slots.Length; lane++)
            {
                if (Word(lane) is not { } word)
                    continue;

                if (lost)
                {
                    DrawWritten(canvas, lane, word);
                    continue;
                }

                var bounds = PerformanceNeonLayout.WordBounds(lane, word.Scale);
                canvas.Image(
                    _sheet, bounds, PerformanceNeonLayout.JudgementCell(word.Judgement, glow: false),
                    Color.White * word.Alpha);
                if (word.Glow > 0f)
                {
                    canvas.Image(
                        _sheet, bounds, PerformanceNeonLayout.JudgementCell(word.Judgement, glow: true),
                        Color.White * (word.Glow * word.Alpha));
                }
            }
        }

        private void DrawWritten(NeonCanvas canvas, int lane, NeonWord word)
        {
            if (_written[(int)word.Judgement] is not { } label)
                return;

            var centre = new Vector2(PerformanceNeonLayout.Geometry.CentreX(lane), Assets.GetLaneTextCenterY(lane));
            var at = centre + label.TopLeft(Vector2.Zero, NeonAlign.Center);
            at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
            // Scaled and slanted about the word's centre.
            var transform = Matrix.CreateTranslation(-centre.X, -centre.Y, 0f)
                * Matrix.CreateScale(word.Scale, word.Scale, 1f)
                * NeonText.SlantMatrix
                * Matrix.CreateTranslation(centre.X, centre.Y, 0f);
            var colour = PerformanceNeonLayout.WordColour(word.Judgement);
            canvas.Transformed(transform, batch =>
            {
                foreach (var offset in OutlineOffsets)
                {
                    NeonCanvas.Write(
                        batch, label, at + offset * PerformanceNeonLayout.WordOutline, Outline * word.Alpha,
                        0f, Vector2.Zero);
                }
                NeonCanvas.Write(batch, label, at, colour * word.Alpha, 0f, Vector2.Zero);
            });
        }

        private static bool IsLost(ITexture sheet) =>
            sheet.IsDisposed || sheet.Texture is not { IsDisposed: false };
    }
}
