using System;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// Draws the optional song-select corner tab icons and the sliding selection
    /// ring (HPA-1165), and maps clicks in 1280x720 space to tabs. The control
    /// exists only when the skin ships the song list header plus all four tab
    /// files: <see cref="TryLoad"/> returns null otherwise, releasing what it
    /// loaded, logging one line, and leaving the skin to behave exactly as today.
    ///
    /// It does NOT own the active tab — <see cref="SongSelectionTabs"/> stays the
    /// only owner and the stage passes the active tab into Update/Draw. The ring
    /// slides for <see cref="SongSelectionUILayout.CornerTabs.SlideMilliseconds"/>
    /// with <see cref="DTXManiaVisualTheme.Animations.EaseOutQuad"/>, scaled by
    /// elapsed time so the motion looks the same at any refresh rate; the first
    /// placement after load (and the return from a slotless tab) snaps to the
    /// slot instead of sliding.
    /// </summary>
    internal sealed class SongSelectionCornerTabs
    {
        private readonly struct Slot
        {
            public readonly SongSelectionTab Tab;
            public readonly ITexture Icon;
            public readonly float CentreX;

            public Slot(SongSelectionTab tab, ITexture icon, float centreX)
            {
                Tab = tab;
                Icon = icon;
                CentreX = centreX;
            }
        }

        private readonly Slot[] _slots;
        private readonly ITexture _cursorTexture;

        // Ring state. _ringCentreX tracks the slot centre the ring is on (or
        // sliding toward); the ring's top-left draws at centre + RingOffset.
        private float _ringCentreX;
        private float _slideFromCentreX;
        private double _slideElapsedMs;
        private bool _sliding;
        private SongSelectionTab _ringTarget;
        // False until the first slotted Update: that placement (after load, or on
        // return from a slotless tab) snaps to the slot instead of sliding.
        private bool _ringPlaced;
        private bool _released;

        private SongSelectionCornerTabs(
            ITexture allIcon, ITexture recentIcon, ITexture bookmarksIcon, ITexture cursorTexture)
        {
            _cursorTexture = cursorTexture;
            _slots = new[]
            {
                new Slot(SongSelectionTab.AllSongs, allIcon, SongSelectionUILayout.CornerTabs.AllSongsCentreX),
                new Slot(SongSelectionTab.RecentPlays, recentIcon, SongSelectionUILayout.CornerTabs.RecentCentreX),
                new Slot(SongSelectionTab.Bookmarks, bookmarksIcon, SongSelectionUILayout.CornerTabs.BookmarksCentreX),
            };
        }

        /// <summary>
        /// Loads the four corner tab files, but only when the song list header
        /// really loaded: the icons sit on that header, so a header that exists
        /// but cannot be decoded turns the control off instead of leaving
        /// clickable icons over a missing header. When anything is missing or
        /// fails to load, every reference acquired here is released, one line is
        /// logged naming the missing file, and null is returned.
        /// </summary>
        public static SongSelectionCornerTabs? TryLoad(
            IResourceManager resources, bool hasListHeader, ILogger? logger = null)
        {
            if (!hasListHeader)
            {
                logger?.LogInformation(
                    "Song select corner tabs disabled: skin art incomplete, missing {File}",
                    TexturePath.SongListHeaderPanel);
                return null;
            }

            var all = LoadOptional(resources, TexturePath.SongListTabAll);
            var recent = LoadOptional(resources, TexturePath.SongListTabRecent);
            var bookmarks = LoadOptional(resources, TexturePath.SongListTabBookmarks);
            var cursor = LoadOptional(resources, TexturePath.SongListTabCursor);

            if (all == null || recent == null || bookmarks == null || cursor == null)
            {
                string missingFile =
                    all == null ? TexturePath.SongListTabAll :
                    recent == null ? TexturePath.SongListTabRecent :
                    bookmarks == null ? TexturePath.SongListTabBookmarks :
                    TexturePath.SongListTabCursor;
                ReleaseOptional(all);
                ReleaseOptional(recent);
                ReleaseOptional(bookmarks);
                ReleaseOptional(cursor);
                logger?.LogInformation(
                    "Song select corner tabs disabled: skin art incomplete, missing {File}",
                    missingFile);
                return null;
            }

            return new SongSelectionCornerTabs(all, recent, bookmarks, cursor);
        }

        private static ITexture? LoadOptional(IResourceManager resources, string path)
        {
            try
            {
                return resources.LoadOptionalTexture(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void ReleaseOptional(ITexture? texture) => texture?.RemoveReference();

        /// <summary>
        /// Advances the ring slide toward the active tab's slot. A tab without a
        /// slot hides the ring; a later slotted tab places it directly.
        /// </summary>
        /// <param name="deltaTime">Seconds since the previous update (the BaseStage value).</param>
        public void Update(double deltaTime, SongSelectionTab activeTab)
        {
            deltaTime = Math.Max(0.0, deltaTime);
            float? centre = SlotCentre(activeTab);
            if (centre is not float target)
            {
                _ringPlaced = false;
                _sliding = false;
                return;
            }

            if (!_ringPlaced)
            {
                _ringCentreX = target;
                _ringTarget = activeTab;
                _ringPlaced = true;
                _sliding = false;
                return;
            }

            if (activeTab != _ringTarget)
            {
                _ringTarget = activeTab;
                _slideFromCentreX = _ringCentreX;
                _slideElapsedMs = 0.0;
                _sliding = true;
            }

            if (!_sliding)
                return;

            _slideElapsedMs += deltaTime * 1000.0;
            double slideMs = SongSelectionUILayout.CornerTabs.SlideMilliseconds;
            // 9 frames at 60 Hz accumulate slightly under 150 ms: snap only on
            // >=, so the ring always lands on the exact slot.
            if (_slideElapsedMs >= slideMs)
            {
                _ringCentreX = target;
                _sliding = false;
                return;
            }

            float t = (float)(_slideElapsedMs / slideMs);
            _ringCentreX = _slideFromCentreX
                + (target - _slideFromCentreX) * DTXManiaVisualTheme.Animations.EaseOutQuad(t);
        }

        /// <summary>
        /// Draws the ring (when the active tab has a slot) and then the three
        /// icons, the active one at full scale. Drawn through ITexture only.
        /// </summary>
        public void Draw(SpriteBatch spriteBatch, SongSelectionTab activeTab)
        {
            if (SlotCentre(activeTab) is float target)
            {
                float ringCentreX = _ringPlaced ? _ringCentreX : target;
                _cursorTexture.Draw(spriteBatch, new Vector2(
                    ringCentreX + SongSelectionUILayout.CornerTabs.RingOffsetX,
                    SongSelectionUILayout.CornerTabs.RingOffsetY));
            }

            foreach (var slot in _slots)
            {
                float scale = slot.Tab == activeTab
                    ? SongSelectionUILayout.CornerTabs.ActiveIconScale
                    : SongSelectionUILayout.CornerTabs.InactiveIconScale;
                var origin = new Vector2(slot.Icon.Width / 2f, slot.Icon.Height / 2f);
                slot.Icon.Draw(
                    spriteBatch,
                    new Vector2(slot.CentreX, SongSelectionUILayout.CornerTabs.IconCentreY),
                    new Vector2(scale, scale),
                    0f,
                    origin);
            }
        }

        /// <summary>
        /// The tab whose half-open hit area contains the point in 1280x720 space,
        /// or null. The areas are centred on the slots and do not touch.
        /// </summary>
        public SongSelectionTab? HitTest(Point point)
        {
            if (point.Y < 0 || point.Y >= SongSelectionUILayout.CornerTabs.HitHeight)
                return null;

            float halfWidth = SongSelectionUILayout.CornerTabs.HitWidth / 2f;
            foreach (var slot in _slots)
            {
                if (point.X >= slot.CentreX - halfWidth && point.X < slot.CentreX + halfWidth)
                    return slot.Tab;
            }

            return null;
        }

        /// <summary>
        /// Drops the texture references. Idempotent: a second call does nothing.
        /// </summary>
        public void Release()
        {
            if (_released)
                return;
            _released = true;
            foreach (var slot in _slots)
                slot.Icon.RemoveReference();
            _cursorTexture.RemoveReference();
        }

        private float? SlotCentre(SongSelectionTab tab)
        {
            foreach (var slot in _slots)
            {
                if (slot.Tab == tab)
                    return slot.CentreX;
            }

            return null;
        }
    }
}
