using System;
using DTXMania.Game.Lib.UI;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// The highlight motion of a tab control (HPA-1165, shared with HPA-1107): each new
    /// target is reached in 150 ms of elapsed time, eased out, so it looks the same at any
    /// refresh rate. The first target is taken at once.
    /// </summary>
    internal sealed class TabSlide
    {
        private const double DurationMilliseconds = 150.0;

        private float _from;
        private float _target;
        private double _elapsedMs;
        private bool _sliding;

        /// <summary>Where the highlight is, in the unit of the targets.</summary>
        public float Position { get; private set; }

        /// <summary>False until the first target, and again after <see cref="Reset"/>.</summary>
        public bool IsPlaced { get; private set; }

        /// <summary>Hides the highlight; the next target places it without a slide.</summary>
        public void Reset()
        {
            IsPlaced = false;
            _sliding = false;
        }

        /// <param name="deltaTime">Seconds since the previous update.</param>
        public void Update(double deltaTime, float target)
        {
            if (!IsPlaced)
            {
                Position = _target = target;
                IsPlaced = true;
                _sliding = false;
                return;
            }

            if (target != _target)
            {
                _target = target;
                _from = Position;
                _elapsedMs = 0.0;
                _sliding = true;
            }

            if (!_sliding)
                return;

            _elapsedMs += Math.Max(0.0, deltaTime) * 1000.0;
            // 9 frames at 60 Hz accumulate slightly under 150 ms: snap only on >=,
            // so the highlight always lands exactly on its target.
            if (_elapsedMs >= DurationMilliseconds)
            {
                Position = target;
                _sliding = false;
                return;
            }

            float t = (float)(_elapsedMs / DurationMilliseconds);
            Position = _from + (target - _from) * DTXManiaVisualTheme.Animations.EaseOutQuad(t);
        }
    }
}
