#nullable enable

using System;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// A star or chip piece that moves the way DTXManiaNX's attack effect does
    /// (CActPerfDrumsChipFireD.cs). Its speeds are pixels per tick of NX's counter, so the
    /// motion is the same at every frame rate.
    /// </summary>
    internal sealed class NxHitPiece
    {
        private const double StarTickSeconds = 0.007;
        private const int StarTicks = 40;
        private const double ChipTickSeconds = 0.010;
        private const int ChipTicks = 44;
        private const float ChipRotationPerTick = 0.09f;

        private readonly double _tickSeconds;
        private readonly int _ticks;
        private readonly float _size;
        private readonly int _side;
        private double _elapsedSeconds;
        private int _tick;
        // Right and up.
        private double _speedX;
        private double _speedY;

        private NxHitPiece(
            int artLane, Vector2 position, Rectangle? source, int side, float size,
            double tickSeconds, int ticks, double speedX, double speedY)
        {
            ArtLane = artLane;
            Position = position;
            Source = source;
            _side = side;
            _size = size;
            _tickSeconds = tickSeconds;
            _ticks = ticks;
            _speedX = speedX;
            _speedY = speedY;
        }

        /// <summary>Lane whose star art is drawn.</summary>
        public int ArtLane { get; }

        /// <summary>The chip sheet area of a chip piece; null for a star.</summary>
        public Rectangle? Source { get; }

        public Vector2 Position { get; private set; }

        public bool IsExpired => _tick >= _ticks;

        public float Scale => Source == null
            ? _size * (float)Math.Cos(Math.PI / 2 * _tick / 100.0)
            : 1f;

        /// <summary>The two halves of a chip turn outwards; stars do not turn.</summary>
        public float Rotation => Source == null ? 0f : _side * ChipRotationPerTick * _tick;

        /// <param name="degrees">The direction it flies in, 0 to 359.</param>
        /// <param name="size">0.3 to 0.59 of the star art's drawn size.</param>
        public static NxHitPiece Star(int artLane, Vector2 position, int degrees, float size)
        {
            double angle = Math.PI * 2 * degrees / 360.0;
            return new NxHitPiece(
                artLane, position, null, 0, size, StarTickSeconds, StarTicks,
                0.9 * Math.Cos(angle), 0.9 * Math.Sin(angle) - 0.1);
        }

        /// <param name="side">-1 for the left piece, 1 for the right one.</param>
        public static NxHitPiece Chip(int side, Vector2 position, Rectangle source)
        {
            const double angle = Math.PI / 180;
            return new NxHitPiece(
                0, position, source, side, 1f, ChipTickSeconds, ChipTicks,
                0.91 * Math.Cos(angle) + 0.3, 0.91 * (0.8 - Math.Sin(angle)));
        }

        public void Update(double deltaTime)
        {
            _elapsedSeconds += deltaTime;
            int now = Math.Min(_ticks, (int)(_elapsedSeconds / _tickSeconds));
            for (; _tick < now; _tick++)
            {
                if (Source == null)
                    MoveStar();
                else
                    MoveChip();
            }
        }

        private void MoveStar()
        {
            Position += new Vector2((float)_speedX, (float)-_speedY);
            _speedY = _speedY * 1.010 - 0.0204;
        }

        private void MoveChip()
        {
            const double gravity = 0.031;
            Position += new Vector2(
                (float)(_side * _speedX * 0.5 * 5),
                (float)(-_speedY * Math.Sin(Math.PI / 3) * 10 - Math.Exp(gravity * 2) / 2));
            _speedX *= 0.995;
            _speedY -= gravity;
        }
    }
}
