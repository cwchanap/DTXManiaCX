#nullable enable

using System;
using Microsoft.Xna.Framework;
using Effects = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.TabHitEffects;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The ring behind the combo at every hundred (HPA-724), for both Tab layouts. It follows
    /// the combo as it is after the rules, whatever judgment gained it.
    /// </summary>
    internal sealed class ComboMilestone
    {
        public int PreviousCombo { get; private set; }
        public bool Active { get; private set; }
        public double Elapsed { get; private set; }

        /// <summary>Passing a hundred starts the ring; a combo that falls ends it.</summary>
        public void Notify(int combo)
        {
            if (combo < PreviousCombo)
            {
                Active = false;
            }
            else if (combo / 100 > PreviousCombo / 100)
            {
                Active = true;
                Elapsed = 0;
            }
            PreviousCombo = combo;
        }

        public void Update(double deltaTime)
        {
            if (!Active)
                return;
            // Compared in the constant's own precision, so a sum of frame times ends on its frame.
            Elapsed += deltaTime;
            if ((float)Elapsed >= Effects.ComboRingDurationSeconds)
                Active = false;
        }

        /// <summary>Where the whole ring picture goes now, about <paramref name="center"/>, and how visible it is.</summary>
        public (Rectangle Bounds, float Alpha) Ring(Vector2 center, (int Width, int Height) texture)
        {
            const float duration = Effects.ComboRingDurationSeconds;
            float progress = (float)(Math.Clamp(Elapsed, 0d, (double)duration) / duration);
            float scale = MathHelper.Lerp(Effects.ComboRingStartScale, Effects.ComboRingEndScale, progress);
            return (
                TabHitEffects.CenteredDestination(center, Effects.ComboRingSize, Effects.ComboRingSize, scale, texture),
                MathHelper.Lerp(Effects.StartAlpha, Effects.EndAlpha, progress));
        }
    }
}
