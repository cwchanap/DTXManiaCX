using System;
using System.Linq;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// What the stage owns and the view shows. <paramref name="OverlayOpen"/> is any window
    /// over the screen, the drum guide included; it hides the header's controls.
    /// </summary>
    internal readonly record struct NeonViewState(
        SongSelectionTab Tab,
        bool KeyboardHints,
        bool Captions,
        bool GuideOpen,
        bool OverlayOpen,
        string FilterSummary,
        string? Message,
        string? PlaySpeed);

    /// <summary>
    /// The CX Neon song select screen (HPA-1107). It draws what the list, the preview panel,
    /// the content and the state say, and answers what is under a point. It decides nothing
    /// about selection, tabs or input.
    /// </summary>
    internal sealed class NeonSongSelectView
    {
        /// <summary>The selected row draws its jacket at 68 px.</summary>
        private const int ThumbnailSize = 72;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly IGraphicsManager _graphics;
        private readonly NeonCanvas _canvas;
        private readonly NeonLeftPanel _left;
        private readonly NeonListPanel _list;
        private readonly NeonFooter _footer;
        private readonly NeonDrumGuide _guide;
        private readonly TabSlide _tabSlide = new();
        private readonly NeonLabel?[] _tabCaptions;
        private NeonViewState _state;
        private bool _released;

        private NeonSongSelectView(
            NeonViewArt art, NeonFontSet fonts, IResourceManager resources, GraphicsDevice graphicsDevice,
            IGraphicsManager graphicsManager, SongListDisplay list, PreviewImagePanel preview)
        {
            _art = art;
            _fonts = fonts;
            _graphics = graphicsManager;
            _canvas = new NeonCanvas(art);
            _left = new NeonLeftPanel(art, fonts, preview, graphicsDevice);
            _list = new NeonListPanel(fonts, resources, list, preview);
            _footer = new NeonFooter(fonts);
            _guide = new NeonDrumGuide(fonts);
            _tabCaptions = new[] { "ALL SONGS", "RECENT", "BOOKMARKS" }
                .Select(caption => fonts.Label(NeonFace.Bold11, caption))
                .ToArray();

            graphicsManager.DeviceReset += OnDeviceReset;
            // Last: a view that cannot be built leaves the list as it was.
            list.ThumbnailSize = ThumbnailSize;
            list.RenderTitleTextures = false;
        }

        /// <summary>
        /// Null, with one line logged and nothing held, when the skin lacks a file the layout
        /// needs; the stage then keeps the classic layout. Create it before the list is
        /// filled, so its jackets load at this layout's size.
        /// </summary>
        public static NeonSongSelectView? TryCreate(
            IResourceManager resources,
            GraphicsDevice graphicsDevice,
            IGraphicsManager graphicsManager,
            SongListDisplay list,
            PreviewImagePanel preview,
            ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                art = NeonViewArt.TryLoad(resources, logger);
                if (art != null)
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger);
                    if (fonts != null)
                    {
                        return new NeonSongSelectView(
                            art, fonts, resources, graphicsDevice, graphicsManager, list, preview);
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon song select unavailable");
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        /// <summary>The left side. Set it when the list rests and on a difficulty change.</summary>
        public void SetContent(NeonSongSelectContent content) => _left.SetContent(content);

        /// <summary>Call once per update, after the list's: text textures are made here.</summary>
        public void Update(double deltaTime, in NeonViewState state)
        {
            _state = state;
            int slot = 0;
            while (SongSelectionNeonLayout.Tabs.Order[slot] != state.Tab)
                slot++;
            _tabSlide.Update(deltaTime, slot);
            _list.Update(state);
            _left.Update(state.Captions, state.PlaySpeed);
        }

        /// <summary>Begins and ends its own batches; draw overlays after it.</summary>
        public void Draw(SpriteBatch spriteBatch)
        {
            _canvas.Start(spriteBatch);
            _canvas.Image(TexturePath.NeonBackground, Point.Zero);
            DrawHeader();
            _left.Draw(_canvas);
            // Moving rows pass over the heading line and the footer, so those follow the list.
            _list.DrawRows(_canvas);
            _list.DrawHeading(_canvas);
            _footer.Draw(
                _canvas, _state.KeyboardHints, _state.Captions, _state.Tab == SongSelectionTab.AllSongs);
            if (_state.GuideOpen)
                _guide.Draw(_canvas);
            _canvas.Finish();
        }

        /// <summary>The click target under a point of the 1280x720 screen, as last updated.</summary>
        public NeonClickTarget? HitTest(Point point) => SongSelectionNeonLayout.HitTest(
            point, _state.KeyboardHints, _state.Captions, _state.Tab == SongSelectionTab.AllSongs,
            _state.OverlayOpen || _state.GuideOpen);

        public void Release()
        {
            if (_released)
                return;
            _released = true;
            _graphics.DeviceReset -= OnDeviceReset;
            _left.Dispose();
            _art.Release();
            _fonts.Release();
        }

        private void OnDeviceReset(object? sender, EventArgs e) => _left.Invalidate();

        private void DrawHeader()
        {
            _canvas.Image(TexturePath.NeonHeader, Point.Zero);
            if (_state.OverlayOpen || _state.GuideOpen)
                return;

            _canvas.Image(
                _state.KeyboardHints ? TexturePath.NeonSwitchKeys : TexturePath.NeonSwitchPads,
                SongSelectionNeonLayout.Header.SwitchArtPosition);
            _canvas.Icon(
                NeonIcon.Drums, SongSelectionNeonLayout.Header.DrumPicture,
                _state.KeyboardHints ? NeonPalette.SwitchOff : Color.White);
            DrawTabs();
        }

        private void DrawTabs()
        {
            bool captions = _state.Captions;
            var order = SongSelectionNeonLayout.Tabs.Order;

            for (int i = 0; i < order.Count; i++)
                DrawTabArt(SongSelectionNeonLayout.Tabs.Slot(i, captions), active: false);

            if (_tabSlide.IsPlaced)
            {
                // The position is in slots, so a caption switch keeps the highlight on its tab.
                int from = Math.Clamp((int)_tabSlide.Position, 0, order.Count - 2);
                var left = SongSelectionNeonLayout.Tabs.Slot(from, captions);
                var right = SongSelectionNeonLayout.Tabs.Slot(from + 1, captions);
                left.X = (int)MathF.Round(MathHelper.Lerp(left.X, right.X, _tabSlide.Position - from));
                DrawTabArt(left, active: true);
            }

            for (int i = 0; i < order.Count; i++)
            {
                bool active = order[i] == _state.Tab;
                var slot = SongSelectionNeonLayout.Tabs.Slot(i, captions);
                var caption = captions ? _tabCaptions[i] : null;
                var (icon, textLeft) = SongSelectionNeonLayout.CenterIconText(
                    new Vector2(slot.Center.X, SongSelectionNeonLayout.Tabs.ContentCenterY),
                    SongSelectionNeonLayout.Tabs.IconSize(captions, active),
                    caption?.Size.X ?? 0f);

                _canvas.Icon(SongSelectionNeonLayout.Tabs.Icon(order[i]), icon, Color.White);
                if (active)
                {
                    _canvas.SlantedText(caption, textLeft + new Vector2(-1f, 0f), NeonPalette.TabGlow);
                    _canvas.SlantedText(caption, textLeft + new Vector2(1f, 0f), NeonPalette.TabGlow);
                }
                _canvas.SlantedText(caption, textLeft, active ? Color.White : NeonPalette.TabCaption);
            }
        }

        private void DrawTabArt(Rectangle slot, bool active)
        {
            // Captioned slots are wider than the art: its slanted ends stay, its middle stretches.
            const int end = 44;
            _canvas.Sliced(
                active ? TexturePath.NeonTabActive : TexturePath.NeonTab,
                SongSelectionNeonLayout.Tabs.ArtBounds(slot, active), end, end);
        }
    }
}
