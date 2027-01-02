using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Graphics;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Stage.Neon;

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
        string? PlaySpeed,
        IReadOnlyList<SongSelectionTab>? Tabs = null,
        SongListNode? OpenFolder = null,
        ChartAuthorWindow? AuthorWindow = null,
        bool ConfirmDimmed = false)
    {
        /// <summary>The tabs that are drawn and clickable now.</summary>
        internal IReadOnlyList<SongSelectionTab> AvailableTabs =>
            Tabs ?? SongSelectionTabs.TabsWithoutLatestSongs;
    }

    /// <summary>
    /// The CX Neon song select screen (HPA-1107). It draws what the list, the preview panel,
    /// the content and the state say, and answers what is under a point. It decides nothing
    /// about selection, tabs or input.
    /// </summary>
    internal sealed class NeonSongSelectView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.NeonSongPlate, TexturePath.NeonHeader,
            TexturePath.NeonFooterPads, TexturePath.NeonFooterKeys, TexturePath.NeonKeycap,
            TexturePath.NeonHelp, TexturePath.NeonHelpOn,
            TexturePath.NeonSwitchPads, TexturePath.NeonSwitchKeys,
            TexturePath.NeonTab, TexturePath.NeonTabActive,
            TexturePath.NeonRow, TexturePath.NeonRowSelected,
            TexturePath.NeonRowDownloaded, TexturePath.NeonRowOnline, TexturePath.NeonRowSelectedOnline,
            TexturePath.NeonConfirmPads, TexturePath.NeonConfirmKeys,
            TexturePath.NeonJacketRing, TexturePath.NeonJacketFrame, TexturePath.NeonTitleSwoosh,
            TexturePath.NeonFacts, TexturePath.NeonDivider,
            TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected,
            TexturePath.NeonCardAdvanced, TexturePath.NeonCardAdvancedSelected,
            TexturePath.NeonCardExtreme, TexturePath.NeonCardExtremeSelected,
            TexturePath.NeonCardMaster, TexturePath.NeonCardMasterSelected,
            TexturePath.NeonCardEncore, TexturePath.NeonCardEncoreSelected,
            TexturePath.NeonCardSingle, TexturePath.NeonCardPointer,
            TexturePath.NeonRecord, TexturePath.NeonRecordLatest, TexturePath.NeonRankEmpty,
            TexturePath.NeonBadge,
            TexturePath.NeonRankSS, TexturePath.NeonRankS, TexturePath.NeonRankA, TexturePath.NeonRankB,
            TexturePath.NeonRankC, TexturePath.NeonRankD, TexturePath.NeonRankE,
            TexturePath.UiIcons, TexturePath.PadCaps, TexturePath.DrumKitSet
        };

        private static readonly NeonFace[] Faces =
        {
            NeonFace.Marker23, NeonFace.Marker37, NeonFace.Medium13, NeonFace.Bold11, NeonFace.Bold12,
            NeonFace.Bold13, NeonFace.Bold15, NeonFace.Bold18, NeonFace.Black12, NeonFace.Black17,
            NeonFace.Black19, NeonFace.Oxanium12, NeonFace.Oxanium15, NeonFace.Oxanium18, NeonFace.Oxanium23,
            NeonFace.Oxanium26, NeonFace.Oxanium31, NeonFace.Oxanium33, NeonFace.Oxanium38, NeonFace.Oxanium47,
            NeonFace.Caps10, NeonFace.Caps13, NeonFace.Caps14
        };

        private const string ScreenName = "song select";

        /// <summary>The selected row draws its jacket at 68 px.</summary>
        private const int ThumbnailSize = 72;

        /// <summary>A quarter of the large picture of a folder.</summary>
        private const int FolderJacketSize = 128;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly IGraphicsManager _graphics;
        private readonly NeonCanvas _canvas;
        private readonly NeonLeftPanel _left;
        private readonly NeonListPanel _list;
        private readonly NeonFooter _footer;
        private readonly NeonDrumGuide _guide;
        private readonly NeonAuthorWindow _authorWindow;
        private readonly TabSlide _tabSlide = new();
        private readonly Dictionary<SongSelectionTab, NeonLabel?> _tabCaptions;
        private NeonViewState _state;
        private int _tabCount;
        private bool _released;

        private NeonSongSelectView(
            NeonViewArt art, NeonFontSet fonts, IResourceManager resources, GraphicsDevice graphicsDevice,
            IGraphicsManager graphicsManager, SongListDisplay list, PreviewImagePanel preview,
            IReadOnlyDictionary<Keys, InputCommandType> keys, IBackgroundAssetLoader? assetLoader)
        {
            _art = art;
            _fonts = fonts;
            _graphics = graphicsManager;
            _canvas = new NeonCanvas(art);
            _left = new NeonLeftPanel(
                art, fonts, list, preview, graphicsDevice, NeonFooter.ActivateKey(keys));
            _list = new NeonListPanel(fonts, resources, list, preview);
            _footer = new NeonFooter(fonts, keys);
            _guide = new NeonDrumGuide(fonts);
            _authorWindow = new NeonAuthorWindow(fonts, assetLoader, preview);
            _tabCaptions = SongSelectionNeonLayout.Tabs.Cells
                .ToDictionary(cell => cell.Tab, cell => fonts.Label(NeonFace.Caps10, cell.Caption));

            graphicsManager.DeviceReset += OnDeviceReset;
            // Last: a view that cannot be built leaves the list as it was.
            list.ThumbnailSize = ThumbnailSize;
            list.FolderJacketSize = FolderJacketSize;
            list.RenderTitleTextures = false;
            list.VisibleRows = SongSelectionNeonLayout.Rows.Count;
        }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or font the layout
        /// needs is missing or building the view fails; the stage then keeps the classic
        /// layout. Create it before the list is filled, so its jackets load at this layout's
        /// size.
        /// </summary>
        public static NeonSongSelectView? TryCreate(
            IResourceManager resources,
            GraphicsDevice graphicsDevice,
            IGraphicsManager graphicsManager,
            SongListDisplay list,
            PreviewImagePanel preview,
            IReadOnlyDictionary<Keys, InputCommandType> keys,
            ILogger? logger = null,
            IBackgroundAssetLoader? assetLoader = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                art = NeonViewArt.TryLoad(
                    resources, logger, ArtFiles, ScreenName, SongSelectionUILayout.Tabs.IconRows);
                if (art != null)
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    if (fonts != null)
                    {
                        return new NeonSongSelectView(
                            art, fonts, resources, graphicsDevice, graphicsManager, list, preview, keys,
                            assetLoader);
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
            var tabs = state.AvailableTabs;
            if (tabs.Count != _tabCount)
            {
                _tabCount = tabs.Count;
                // The slots move when the tab count changes: place the highlight on the
                // active tab at once instead of sliding from where the old slots were.
                _tabSlide.Reset();
            }

            int slot = 0;
            while (slot < tabs.Count && tabs[slot] != state.Tab)
                slot++;
            if (slot == tabs.Count)
                slot = 0;
            _tabSlide.Update(deltaTime, slot);
            _list.Update(state);
            _left.Update(state.Captions, state.PlaySpeed);
            _authorWindow.Update(state.AuthorWindow);
        }

        /// <summary>Begins and ends its own batches; draw overlays after it.</summary>
        public void Draw(SpriteBatch spriteBatch)
        {
            _canvas.Start(spriteBatch);
            _canvas.Image(TexturePath.NeonBackground, Point.Zero);
            // Under the header, whose shadow falls on it.
            _left.DrawPlate(_canvas);
            DrawHeader();
            _left.Draw(_canvas);
            // Moving rows pass over the heading line and the footer, so those follow the list.
            _list.DrawRows(_canvas);
            _list.DrawHeading(_canvas);
            _footer.Draw(
                _canvas, _state.KeyboardHints, _state.Captions, _state.Tab == SongSelectionTab.AllSongs,
                _state.ConfirmDimmed);
            if (_state.GuideOpen)
                _guide.Draw(_canvas);
            _authorWindow.Draw(_canvas);
            _canvas.Finish();
        }

        /// <summary>The click target under a point of the 1280x720 screen, as last updated.
        /// The hidden hints (a system command on E or Delete) move "?" here too.</summary>
        public NeonClickTarget? HitTest(Point point) => SongSelectionNeonLayout.HitTest(
            _state.AvailableTabs,
            point, _state.KeyboardHints, _state.Captions, _state.Tab == SongSelectionTab.AllSongs,
            _state.OverlayOpen, _footer.HasAuthorKey, _footer.HasDeleteKey);

        public void Release()
        {
            if (_released)
                return;
            _released = true;
            _graphics.DeviceReset -= OnDeviceReset;
            _left.Dispose();
            _authorWindow.Release();
            _art.Release();
            _fonts.Release();
        }

        private void OnDeviceReset(object? sender, EventArgs e) => _left.Invalidate();

        private void DrawHeader()
        {
            _canvas.Image(TexturePath.NeonHeader, Point.Zero);
            if (!SongSelectionNeonLayout.Header.ControlsShown(_state.OverlayOpen))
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
            var tabs = _state.AvailableTabs;
            int count = tabs.Count;

            for (int i = 0; i < count; i++)
                DrawTabArt(SongSelectionNeonLayout.Tabs.Slot(i, count), active: false);

            if (_tabSlide.IsPlaced)
                DrawTabArt(SongSelectionNeonLayout.Tabs.Highlight(_tabSlide.Position, count), active: true);

            for (int i = 0; i < count; i++)
            {
                var tab = tabs[i];
                var cell = SongSelectionNeonLayout.Tabs.For(tab);
                bool active = tab == _state.Tab;
                var slot = SongSelectionNeonLayout.Tabs.Slot(i, count);
                var (icon, _) = NeonIconCells.CenterIconText(
                    SongSelectionNeonLayout.Tabs.IconCenter(slot, captions),
                    SongSelectionNeonLayout.Tabs.IconSize(captions, active),
                    textWidth: 0f);
                _canvas.Icon(cell.Icon, icon, Color.White);
                if (!captions)
                    continue;

                var caption = _tabCaptions[tab];
                var center = SongSelectionNeonLayout.Tabs.CaptionCenter(slot, active);
                if (active)
                {
                    _canvas.Text(caption, center + new Vector2(-1f, 0f), NeonPalette.TabGlow, NeonAlign.Center);
                    _canvas.Text(caption, center + new Vector2(1f, 0f), NeonPalette.TabGlow, NeonAlign.Center);
                }
                _canvas.Text(
                    caption, center, active ? Color.White : NeonPalette.TabCaption, NeonAlign.Center);
            }
        }

        private void DrawTabArt(Rectangle slot, bool active)
        {
            // The art's slanted ends stay; its middle takes the slot's width.
            const int end = SongSelectionNeonLayout.Tabs.ArtEnd;
            _canvas.Sliced(
                active ? TexturePath.NeonTabActive : TexturePath.NeonTab,
                SongSelectionNeonLayout.Tabs.ArtBounds(slot, active), end, end);
        }
    }
}
