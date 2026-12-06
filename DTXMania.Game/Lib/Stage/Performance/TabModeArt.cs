using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Resources;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Optional skin art for Tab mode, named by the active skin's Theme.ini:
    /// <c>Tab.StripTexture</c> (opaque strip backplate), <c>Tab.PanelTexture</c>
    /// (nine-slice HUD panel with quarter-size borders), <c>Tab.HitLineTexture</c>
    /// (vertical hit-line beam) and five optional HPA-724 hit-effect sprites
    /// (<c>Tab.HitBurstTexture</c>, <c>Tab.HitFlareTexture</c>,
    /// <c>Tab.HitCapTexture</c>, <c>Tab.ComboRingTexture</c>,
    /// <c>Tab.MissPuffTexture</c>). Each slot is independent: a missing key, a
    /// missing file or LoadTexture's 1x1 fallback leaves it null. The
    /// strip/panel/hit-line slots then draw that part procedurally (in the
    /// theme palette); a missing hit-effect sprite skips only that layer (no
    /// procedural fallback).
    /// The Tab playfield owns the instance and calls <see cref="Release"/> on teardown.
    /// </summary>
    public sealed class TabModeArt
    {
        public const string StripKey = "Tab.StripTexture";
        public const string PanelKey = "Tab.PanelTexture";
        public const string HitLineKey = "Tab.HitLineTexture";
        public const string HitBurstKey = "Tab.HitBurstTexture";
        public const string HitFlareKey = "Tab.HitFlareTexture";
        public const string HitCapKey = "Tab.HitCapTexture";
        public const string ComboRingKey = "Tab.ComboRingTexture";
        public const string MissPuffKey = "Tab.MissPuffTexture";

        private static readonly List<ITexture> NoReferences = new();

        // Owned references in acquisition order; acquisitions are counted, not
        // distinct identities (two keys sharing a cached texture own two
        // references). The same list drives rollback and Release.
        private readonly List<ITexture> _acquired;
        private bool _released;

        public static readonly TabModeArt None = new(NoReferences, null, null, null, null, null, null, null, null);

        private TabModeArt(List<ITexture> acquired, ITexture? strip, ITexture? panel, ITexture? hitLine,
            ITexture? hitBurst, ITexture? hitFlare, ITexture? hitCap, ITexture? comboRing, ITexture? missPuff)
        {
            _acquired = acquired;
            Strip = strip;
            Panel = panel;
            HitLine = hitLine;
            HitBurst = hitBurst;
            HitFlare = hitFlare;
            HitCap = hitCap;
            ComboRing = comboRing;
            MissPuff = missPuff;
        }

        public ITexture? Strip { get; }
        public ITexture? Panel { get; }
        public ITexture? HitLine { get; }
        public ITexture? HitBurst { get; }
        public ITexture? HitFlare { get; }
        public ITexture? HitCap { get; }
        public ITexture? ComboRing { get; }
        public ITexture? MissPuff { get; }

        public static TabModeArt Load(IResourceManager? resourceManager, ISkinTheme? theme)
        {
            if (resourceManager == null || theme == null)
                return None;

            var acquired = new List<ITexture>();

            // Local helper per the acquired-list pattern: records every
            // successful non-null slot acquisition, in call order, in the list
            // that becomes the owner's references (rollback and Release).
            ITexture? Acquire(string key)
            {
                var texture = TryLoad(resourceManager, theme, key);
                if (texture != null)
                    acquired.Add(texture);
                return texture;
            }

            try
            {
                return new TabModeArt(
                    acquired,
                    Acquire(StripKey),
                    Acquire(PanelKey),
                    Acquire(HitLineKey),
                    Acquire(HitBurstKey),
                    Acquire(HitFlareKey),
                    Acquire(HitCapKey),
                    Acquire(ComboRingKey),
                    Acquire(MissPuffKey));
            }
            catch
            {
                foreach (var texture in acquired)
                {
                    try { texture.RemoveReference(); }
                    catch { }
                }
                throw;
            }
        }

        /// <summary>Drops the references taken by <see cref="Load"/>, one per acquisition.</summary>
        public void Release()
        {
            if (_released)
                return;
            _released = true;
            Exception? firstFailure = null;
            foreach (var texture in _acquired)
            {
                try { texture.RemoveReference(); }
                catch (Exception ex) { firstFailure ??= ex; }
            }
            if (firstFailure != null) ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        private static ITexture? TryLoad(IResourceManager resourceManager, ISkinTheme theme, string key)
        {
            var path = theme.GetString(key, string.Empty);
            if (string.IsNullOrWhiteSpace(path))
                return null;

            ITexture? texture;
            bool cached;
            try
            {
                cached = resourceManager.TryLoadTexture(path, out texture);
            }
            catch
            {
                return null;
            }

            if (texture == null)
                return null;
            try
            {
                var width = texture.Width;
                var height = texture.Height;
                if (width > 1 && height > 1)
                    return texture;

                // A 1x1 fallback is uncached; thin real textures are shared.
                var invalid = texture;
                texture = null;
                if (width == 1 && height == 1)
                    invalid.Dispose();
                else
                    invalid.RemoveReference();
            }
            catch
            {
                try
                {
                    if (cached) texture?.RemoveReference();
                    else texture?.Dispose();
                }
                catch { }
                throw;
            }
            return null;
        }

        /// <summary>
        /// Nine-slice patches for drawing a <paramref name="sourceWidth"/> x
        /// <paramref name="sourceHeight"/> panel texture with quarter-size borders
        /// (a quarter of the width on X, a quarter of the height on Y) into
        /// <paramref name="destination"/>: corners are drawn at
        /// <paramref name="destinationCorner"/> px (clamped to half the destination),
        /// edges stretch along one axis and the center along both. Writes nine
        /// row-major source/destination pairs.
        /// </summary>
        internal static void GetNineSlice(
            Rectangle destination,
            int sourceWidth,
            int sourceHeight,
            int destinationCorner,
            Span<Rectangle> sources,
            Span<Rectangle> destinations)
        {
            int sourceCornerX = sourceWidth / 4;
            int sourceCornerY = sourceHeight / 4;
            int corner = Math.Min(destinationCorner, Math.Min(destination.Width, destination.Height) / 2);

            Span<int> sx = stackalloc int[] { 0, sourceCornerX, sourceWidth - sourceCornerX, sourceWidth };
            Span<int> sy = stackalloc int[] { 0, sourceCornerY, sourceHeight - sourceCornerY, sourceHeight };
            Span<int> dx = stackalloc int[] { destination.Left, destination.Left + corner, destination.Right - corner, destination.Right };
            Span<int> dy = stackalloc int[] { destination.Top, destination.Top + corner, destination.Bottom - corner, destination.Bottom };

            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    int i = row * 3 + col;
                    sources[i] = new Rectangle(sx[col], sy[row], sx[col + 1] - sx[col], sy[row + 1] - sy[row]);
                    destinations[i] = new Rectangle(dx[col], dy[row], dx[col + 1] - dx[col], dy[row + 1] - dy[row]);
                }
            }
        }
    }
}
