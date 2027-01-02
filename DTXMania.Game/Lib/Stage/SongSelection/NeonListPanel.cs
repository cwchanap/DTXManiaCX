using System;
using System.Collections.Generic;
using System.Globalization;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The right side of the Neon song select (HPA-1107): the rows and the line above them.</summary>
    internal sealed class NeonListPanel
    {
        private const int MaxCachedRows = 64;

        // The mockup sets the selected title tighter than the baked face does.
        private const float SelectedTitleSpacing = -1f;

        // The mockup's sizes for a built folder's small words, as shares of the baked ones.
        private const float CountCaptionScale = 0.75f;
        private const float CountCaptionSpacing = 1f;
        private const float PlainDecimalsScale = 0.85f;
        private const float LevelCaptionScale = 0.6f;
        private const float LevelCaptionSpacing = 1f;

        /// <summary>A level tile's colour ends this far down (CSS: 74% of a 150 degree gradient).</summary>
        private const float LevelTileFade = 0.85f;

        /// <summary>The text of one row, fitted once for its difficulty, captions and bookmark.</summary>
        private sealed class RowText
        {
            public NeonRowModel Model;
            public int Difficulty;
            public bool Captions;
            public bool Bookmarked;
            public bool IsLatest;
            public bool IsDownloaded;
            public NeonLabel? Title;
            public NeonLabel? Artist;
            public NeonLabel? SecondLine;
            public NeonLabel? StateLabel;
            public NeonLabel? Level;
            public NeonLabel? Tag;
            public Color TitleColor;

            // Only for a built folder.
            public NeonLabel? Count;
            public NeonLabel? CountCaption;
            public NeonLabel? LevelWhole;
            public NeonLabel? LevelDecimals;
        }

        private readonly NeonFontSet _fonts;
        private readonly IResourceManager _resources;
        private readonly SongListDisplay _list;
        private readonly PreviewImagePanel _preview;
        private readonly Dictionary<(SongListNode Node, bool Selected), RowText> _texts = new();
        private readonly List<(NeonRow Row, SongListNode Node, RowText Text)> _visible = new();
        private readonly NeonLabel? _levelCaption;

        private List<SongListNode>? _songs;
        private bool _captions;

        private (SongSelectionTab, int, int, string, SongListNode?) _headingKey;
        private NeonListHeading _heading;
        private NeonLabel? _tabName;
        private NeonLabel? _filter;
        private NeonLabel? _position;
        private NeonLabel? _total;
        private Rectangle? _thumb;
        private string? _messageText;
        private NeonLabel? _message;

        public NeonListPanel(
            NeonFontSet fonts, IResourceManager resources, SongListDisplay list, PreviewImagePanel preview)
        {
            _fonts = fonts;
            _resources = resources;
            _list = list;
            _preview = preview;
            _levelCaption = fonts.Label(
                NeonFace.Oxanium12, "LV", spacing: LevelCaptionSpacing, scale: LevelCaptionScale);
        }

        public void Update(in NeonViewState state)
        {
            var songs = _list.CurrentList;
            if (!ReferenceEquals(songs, _songs) || _texts.Count > MaxCachedRows)
                _texts.Clear();
            _songs = songs;
            _captions = state.Captions;
            int count = songs?.Count ?? 0;

            _visible.Clear();
            foreach (var row in SongSelectionNeonLayout.Rows.Resolve(
                _list.ScrollCounter, count, _list.IsScrollComplete))
            {
                var node = songs![row.SongIndex];
                _visible.Add((row, node, TextFor(node, row.Selected)));
            }

            UpdateHeading(state, count);
            _thumb = SongSelectionNeonLayout.Scrollbar.Thumb(_list.SelectedIndex, count);

            if (state.Message != _messageText)
            {
                _messageText = state.Message;
                _message = _messageText == null ? null : _fonts.Label(NeonFace.Medium13, _messageText, 500);
            }
        }

        private void UpdateHeading(in NeonViewState state, int count)
        {
            var key = (state.Tab, _list.SelectedIndex, count, state.FilterSummary ?? "", state.OpenFolder);
            if (key == _headingKey && _position != null)
                return;

            _headingKey = key;
            _heading = NeonListHeading.For(state.Tab, key.SelectedIndex, count, key.Item4, state.OpenFolder);
            _tabName = _fonts.Label(
                NeonFace.Oxanium12, _heading.TabName, SongSelectionNeonLayout.ListHeader.TabNameMaxWidth);
            _filter = _fonts.Label(NeonFace.Bold11, _heading.Filter, 340);
            _position = _fonts.Label(NeonFace.Oxanium12, _heading.Position);
            _total = _fonts.Label(NeonFace.Oxanium12, _heading.Total);
        }

        private RowText TextFor(SongListNode node, bool selected)
        {
            int difficulty = _list.CurrentDifficulty;
            bool bookmarked = SongBookmarkIndicator.ShouldShow(node);
            bool isLatest = node.OnlineSong != null;
            bool isDownloaded = isLatest && !SongGroupBuilder.IsOnlineListRow(node);
            if (_texts.TryGetValue((node, selected), out var text)
                && text.Difficulty == difficulty && text.Captions == _captions && text.Bookmarked == bookmarked
                && text.IsLatest == isLatest && text.IsDownloaded == isDownloaded)
                return text;

            var model = NeonRowModel.From(node, difficulty, brushTitle: selected);
            int titleWidth = node.Group != null
                ? SongSelectionNeonLayout.Rows.FolderTitleMaxWidth(selected)
                : isLatest
                    ? SongSelectionNeonLayout.Rows.LatestTitleMaxWidth(selected, _captions, model.IsBookmarked)
                    : SongSelectionNeonLayout.Rows.TitleMaxWidth(selected, model.IsBookmarked);
            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;

            text = new RowText
            {
                Model = model,
                Difficulty = difficulty,
                Captions = _captions,
                Bookmarked = bookmarked,
                IsLatest = isLatest,
                IsDownloaded = isDownloaded,
                Title = _fonts.Label(
                    selected ? NeonFace.Marker23 : NeonFace.Bold18, model.Title, titleWidth,
                    selected ? SelectedTitleSpacing : 0f),
                Artist = selected && !isLatest
                    ? _fonts.Label(NeonFace.Medium13, model.Artist, titleWidth)
                    : null,
                SecondLine = isLatest
                    ? _fonts.Label(
                        NeonFace.Medium13, model.SecondLine,
                        SongSelectionNeonLayout.Rows.LatestSecondLineMaxWidth(
                            selected, _captions, model.IsBookmarked))
                    : null,
                StateLabel = isLatest && _captions
                    ? _fonts.Label(NeonFace.Caps13, model.StateLabel)
                    : null,
                Level = _fonts.Label(selected ? NeonFace.Oxanium23 : NeonFace.Oxanium18, model.Level),
                Tag = _captions ? _fonts.Label(NeonFace.Bold11, model.Tag) : null,
                TitleColor = isLatest
                    ? LatestTitleColor(selected, isDownloaded)
                    : TitleColor(node, selected, theme)
            };
            if (node.Group is { } group)
                AddFolderText(text, group, selected);
            _texts[(node, selected)] = text;
            return text;
        }

        internal static Color LatestTitleColor(bool selected, bool downloaded) => selected
            ? (downloaded ? NeonPalette.SelectedTitle : NeonPalette.LatestGlassTitle)
            : (downloaded ? NeonPalette.RowTitle : NeonPalette.LatestSoftTitle);

        internal static Color LatestSecondLineColor(bool selected, bool downloaded) => selected
            ? (downloaded ? NeonPalette.SelectedArtist : NeonPalette.LatestGlassSecond)
            : (downloaded ? NeonPalette.LatestSecond : NeonPalette.LatestSoftSecond);

        internal static Color LatestStateLabelColor(bool selected, bool downloaded) =>
            downloaded ? (selected ? NeonPalette.LatestSelectedOnPc : NeonPalette.LatestOnPc)
                : NeonPalette.LatestOnline;

        private void AddFolderText(RowText text, SongGroupInfo group, bool selected)
        {
            int songs = text.Model.FolderSongs ?? 0;
            text.Count = _fonts.Label(
                selected ? NeonFace.Oxanium23 : NeonFace.Oxanium18, songs.ToString(CultureInfo.InvariantCulture));
            text.CountCaption = _fonts.Label(
                NeonFace.Oxanium12, songs == 1 ? "SONG" : "SONGS", spacing: CountCaptionSpacing,
                scale: CountCaptionScale);
            if (group.Kind != SongGroupKind.Level)
                return;

            var (whole, decimals) = NeonShapes.SplitLevel(ChartLevelFormatter.FormatHundredths(group.MinLevel));
            text.LevelWhole = _fonts.Label(NeonFace.Oxanium18, whole);
            text.LevelDecimals = _fonts.Label(
                NeonFace.Oxanium12, decimals, scale: selected ? 1f : PlainDecimalsScale);
        }

        internal static Color TitleColor(SongListNode node, bool selected, ISkinTheme theme)
        {
            if (node.Type == NodeType.Score || node.Group != null)
                return selected ? NeonPalette.SelectedTitle : NeonPalette.RowTitle;

            var color = SongBarRenderer.GetNodeTypeColor(node, theme);
            // The selected plate is light: keep the hue, darkened enough to read on it.
            return selected ? NeonPalette.Mix(NeonPalette.SelectedTitle, color, 0.6f) : color;
        }

        public void DrawRows(NeonCanvas canvas)
        {
            foreach (var (row, node, text) in _visible)
                DrawRow(canvas, row, node, text);

            canvas.Text(
                _message, SongSelectionNeonLayout.ListHeader.MessageCenter, NeonPalette.Message, NeonAlign.Center);
        }

        private void DrawRow(NeonCanvas canvas, NeonRow row, SongListNode node, RowText text)
        {
            var model = text.Model;
            bool latest = text.IsLatest;
            var parts = SongSelectionNeonLayout.Rows.Parts(row, _captions, model.IsBookmarked && !latest);
            var latestParts = latest
                ? SongSelectionNeonLayout.Rows.LatestParts(row, _captions, model.IsBookmarked)
                : (NeonLatestRowParts?)null;
            float alpha = row.Alpha;
            NeonFolderRowParts? folder =
                node.Group != null ? SongSelectionNeonLayout.Rows.FolderParts(row) : null;
            var titleLeft = folder?.TitleLeft ?? (latestParts?.TitleLeft ?? parts.TitleLeft);

            if (row.Selected)
            {
                canvas.Image(
                    latest && !text.IsDownloaded ? TexturePath.NeonRowSelectedOnline : TexturePath.NeonRowSelected,
                    SongSelectionNeonLayout.Rows.SelectedArtPosition);
            }
            else if (latest)
            {
                canvas.Sliced(
                    text.IsDownloaded ? TexturePath.NeonRowDownloaded : TexturePath.NeonRowOnline,
                    row.Bounds, 70, 160, alpha);
            }
            else
            {
                canvas.Sliced(TexturePath.NeonRow, row.Bounds, 70, 160, alpha);
            }

            float pictureBrightness = latest && !row.Selected && !text.IsDownloaded ? 0.56f : 1f;
            if (folder is { } folderParts)
                DrawFolder(canvas, node, folderParts, parts.Jacket, row.Selected, text, alpha);
            else
                DrawJacket(canvas, node, parts.Jacket, alpha, pictureBrightness);

            if (latest)
            {
                DrawLatestText(canvas, row, text, titleLeft, latestParts!.Value, alpha);
            }
            else if (row.Selected)
            {
                float degrees = SongSelectionNeonLayout.Rows.SelectedTitleRotationDegrees;
                canvas.TurnedText(
                    text.Title, titleLeft + new Vector2(0f, 1f), degrees, Color.White * alpha,
                    SelectedTitleSpacing);
                canvas.TurnedText(text.Title, titleLeft, degrees, text.TitleColor * alpha, SelectedTitleSpacing);
                canvas.Text(text.Artist, parts.ArtistLeft, NeonPalette.SelectedArtist * alpha);
            }
            else
            {
                canvas.SlantedText(
                    text.Title, titleLeft + new Vector2(0f, 2f), NeonPalette.RowTitleShadow * alpha);
                canvas.SlantedText(text.Title, titleLeft, text.TitleColor * alpha);
            }

            if (model.IsBookmarked)
            {
                var ribbon = latest ? latestParts!.Value.Bookmark : parts.Bookmark;
                ribbon.Inflate(-3, -3);
                canvas.Ribbon(
                    ribbon, (row.Selected ? NeonPalette.SelectedBookmark : NeonPalette.Bookmark) * alpha);
            }

            if (model.IsSong)
                DrawLevel(canvas, row, parts, text, alpha, latestParts);
        }

        private static void DrawLatestText(
            NeonCanvas canvas, NeonRow row, RowText text, Vector2 titleLeft, NeonLatestRowParts parts, float alpha)
        {
            bool downloaded = text.IsDownloaded;
            if (row.Selected)
            {
                float degrees = SongSelectionNeonLayout.Rows.SelectedTitleRotationDegrees;
                if (downloaded)
                {
                    canvas.TurnedText(
                        text.Title, titleLeft + new Vector2(0f, 1f), degrees, Color.White * alpha,
                        SelectedTitleSpacing);
                }
                else
                {
                    canvas.TurnedText(
                        text.Title, titleLeft + new Vector2(0f, 2f), degrees,
                        NeonPalette.LatestGlassShadow * alpha, SelectedTitleSpacing);
                }
                canvas.TurnedText(text.Title, titleLeft, degrees, text.TitleColor * alpha, SelectedTitleSpacing);
                canvas.Text(
                    text.SecondLine, parts.SecondLineLeft,
                    LatestSecondLineColor(true, downloaded) * alpha);
                return;
            }

            if (downloaded)
            {
                canvas.SlantedText(
                    text.Title, titleLeft + new Vector2(0f, 2f), NeonPalette.RowTitleShadow * alpha);
            }
            canvas.SlantedText(text.Title, titleLeft, text.TitleColor * alpha);
            canvas.SlantedText(
                text.SecondLine, parts.SecondLineLeft, LatestSecondLineColor(false, downloaded) * alpha);
        }

        private void DrawFolder(
            NeonCanvas canvas, SongListNode node, NeonFolderRowParts parts, Rectangle picture, bool selected,
            RowText text, float alpha)
        {
            if (node.Group!.Kind == SongGroupKind.Level)
            {
                DrawLevelTile(canvas, node.Group, parts, picture, text, alpha);
            }
            else
            {
                canvas.Fill(picture, NeonPalette.FolderTile * alpha);
                var bar = _list.GetCachedBar(node);
                var cells = SongSelectionNeonLayout.Rows.Mosaic(picture);
                for (int i = 0; i < cells.Count; i++)
                    DrawPicture(canvas, FolderPicture(bar, i, _preview.DefaultPreview), cells[i], alpha);
            }

            canvas.Icon(NeonIcon.Folder, parts.Icon, Color.White * alpha);
            if (selected)
            {
                canvas.SlantedText(
                    text.Count, parts.CountRight + new Vector2(0f, 2f), NeonPalette.SelectedCountShadow * alpha,
                    NeonAlign.Right);
            }
            canvas.SlantedText(text.Count, parts.CountRight, Color.White * alpha, NeonAlign.Right);
            canvas.SlantedText(
                text.CountCaption, parts.CountCaptionRight, NeonPalette.ListIndex * alpha, NeonAlign.Right,
                CountCaptionSpacing);
        }

        private void DrawLevelTile(
            NeonCanvas canvas, SongGroupInfo group, NeonFolderRowParts parts, Rectangle tile, RowText text,
            float alpha)
        {
            const int band = 2;
            var top = NeonPalette.Mix(
                NeonPalette.LevelBand(group.MinLevel), NeonPalette.FolderTile, NeonPalette.LevelBandShare);
            for (int y = 0; y < tile.Height; y += band)
            {
                float t = MathF.Min(1f, (y + band / 2f) / (tile.Height * LevelTileFade));
                canvas.Fill(
                    new Rectangle(tile.X, tile.Y + y, tile.Width, Math.Min(band, tile.Height - y)),
                    Color.Lerp(top, NeonPalette.FolderTile, t) * alpha);
            }

            float wholeWidth = text.LevelWhole?.Size.X ?? 0f;
            float width = wholeWidth + (text.LevelDecimals?.Size.X ?? 0f);
            var whole = new Vector2(parts.LevelCenter.X - width / 2f, parts.LevelCenter.Y);
            var decimals = new Vector2(whole.X + wholeWidth, parts.DecimalsY);
            var drop = new Vector2(0f, 2f);
            canvas.SlantedText(text.LevelWhole, whole + drop, NeonPalette.LevelTileShadow * alpha);
            canvas.SlantedText(text.LevelDecimals, decimals + drop, NeonPalette.LevelTileShadow * alpha);
            canvas.SlantedText(text.LevelWhole, whole, Color.White * alpha);
            canvas.SlantedText(text.LevelDecimals, decimals, Color.White * alpha);
            canvas.Text(
                _levelCaption, parts.LevelCaptionCenter, NeonPalette.LevelTileCaption * alpha, NeonAlign.Center,
                LevelCaptionSpacing);
        }

        /// <summary>
        /// One of a folder's four pictures. Fewer than four songs repeat their jackets, and a
        /// song without one shows <paramref name="fallback"/>.
        /// </summary>
        internal static ITexture? FolderPicture(SongBarInfo? bar, int index, ITexture? fallback) =>
            bar is { FolderJackets: { Length: > 0 } jackets } ? jackets[index % jackets.Length] ?? fallback : fallback;

        private void DrawJacket(NeonCanvas canvas, SongListNode node, Rectangle bounds, float alpha,
            float brightness = 1f) =>
            DrawPicture(
                canvas, _list.GetCachedBar(node)?.PreviewImage ?? _preview.DefaultPreview, bounds, alpha,
                brightness);

        private static void DrawPicture(
            NeonCanvas canvas, ITexture? jacket, Rectangle bounds, float alpha, float brightness = 1f)
        {
            if (jacket == null)
            {
                canvas.Fill(bounds, NeonPalette.Brightness(NeonPalette.Placeholder, brightness) * alpha);
                return;
            }

            canvas.Image(
                jacket, bounds,
                NeonShapes.CoverSource(jacket.Width, jacket.Height, bounds.Width, bounds.Height),
                NeonPalette.Brightness(Color.White, brightness) * alpha);
        }

        private void DrawLevel(
            NeonCanvas canvas, NeonRow row, NeonRowParts parts, RowText text, float alpha,
            NeonLatestRowParts? latestParts = null)
        {
            var tier = NeonPalette.Tier(text.Model.Tier);
            if (_captions)
            {
                canvas.SlantedText(
                    text.Tag, parts.TierTagRight, NeonPalette.Mix(tier, Color.White, 0.78f) * alpha, NeonAlign.Right);
            }
            else if (text.Level != null && text.Model.Level.Length > 0)
            {
                float marksAlpha = alpha * (text.IsLatest && !row.Selected && !text.IsDownloaded
                    ? NeonPalette.LatestSoftMarks
                    : 1f);
                foreach (var mark in SongSelectionNeonLayout.Rows.TierMarks(row, text.Model.Tier))
                {
                    // Lean the marks like the level under them.
                    for (int line = 0; line < mark.Height; line++)
                    {
                        canvas.Fill(
                            new Rectangle(mark.X + (mark.Height - line) / 4, mark.Y + line, mark.Width, 1),
                            tier * marksAlpha);
                    }
                }
            }

            var color = row.Selected
                ? Color.White
                : text.IsLatest
                    ? (text.IsDownloaded ? NeonPalette.RowLevel : NeonPalette.LatestSoftLevel)
                    : NeonPalette.RowLevel;
            canvas.SlantedText(text.Level, parts.LevelRight, color * alpha, NeonAlign.Right);

            if (latestParts is not { } state)
                return;

            canvas.Icon(text.IsDownloaded ? NeonIcon.Confirm : NeonIcon.Cloud, state.StateIcon, Color.White * alpha);
            if (_captions && text.StateLabel != null)
            {
                canvas.Text(
                    text.StateLabel, state.StateLabelCenter,
                    LatestStateLabelColor(row.Selected, text.IsDownloaded) * alpha, NeonAlign.Center);
            }
        }

        public void DrawHeading(NeonCanvas canvas)
        {
            float contentRight = 0f;
            if (_heading.ShowSearch)
            {
                var search = SongSelectionNeonLayout.ListHeader.SearchIcon;
                canvas.Icon(NeonIcon.Search, search, Color.White);
                contentRight = search.Right;
                if (_heading.Filter.Length > 0)
                {
                    var left = SongSelectionNeonLayout.ListHeader.FilterSummaryLeft;
                    canvas.SlantedText(_filter, left, NeonPalette.FilterSummary);
                    contentRight = left.X + (_filter?.Size.X ?? 0f);
                }
            }
            else
            {
                var left = SongSelectionNeonLayout.ListHeader.TabNameLeft;
                canvas.SlantedText(_tabName, left, NeonPalette.ListMuted);
                contentRight = left.X + (_tabName?.Size.X ?? 0f);
            }

            var right = SongSelectionNeonLayout.ListHeader.PositionRight;
            float totalWidth = _total?.Size.X ?? 0f;
            canvas.SlantedText(_total, right, NeonPalette.ListMuted, NeonAlign.Right);
            canvas.SlantedText(
                _position, right - new Vector2(totalWidth, 0f), NeonPalette.ListIndex, NeonAlign.Right);
            canvas.Fill(
                SongSelectionNeonLayout.ListHeader.Rule(contentRight, totalWidth + (_position?.Size.X ?? 0f)),
                NeonPalette.ListRule);

            canvas.Fill(SongSelectionNeonLayout.Scrollbar.Track, NeonPalette.ScrollTrack);
            if (_thumb is { } thumb)
            {
                for (int spread = 4; spread > 0; spread--)
                {
                    var glow = thumb;
                    glow.Inflate(spread, spread);
                    canvas.Fill(glow, NeonPalette.ScrollGlow);
                }
                canvas.Fill(thumb, NeonPalette.ScrollThumb);
            }
        }
    }
}
