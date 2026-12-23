using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The right side of the Neon song select (HPA-1107): the rows and the line above them.</summary>
    internal sealed class NeonListPanel
    {
        // Titles are fitted to the narrowest resting row, so a row keeps its text while it moves.
        private const int FittingRowWidth = 495;
        private const int MaxCachedRows = 64;

        // The mockup sets the selected title tighter than the baked face does.
        private const float SelectedTitleSpacing = -1f;

        /// <summary>The text of one row, fitted once for its difficulty, captions and bookmark.</summary>
        private sealed class RowText
        {
            public NeonRowModel Model;
            public int Difficulty;
            public bool Captions;
            public bool Bookmarked;
            public NeonLabel? Title;
            public NeonLabel? Artist;
            public NeonLabel? Level;
            public NeonLabel? Tag;
            public Color TitleColor;
        }

        private readonly NeonFontSet _fonts;
        private readonly IResourceManager _resources;
        private readonly SongListDisplay _list;
        private readonly PreviewImagePanel _preview;
        private readonly Dictionary<(SongListNode Node, bool Selected), RowText> _texts = new();
        private readonly List<(NeonRow Row, SongListNode Node, RowText Text)> _visible = new();

        private List<SongListNode>? _songs;
        private bool _captions;

        private (SongSelectionTab, int, int, string) _headingKey;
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
            var key = (state.Tab, _list.SelectedIndex, count, state.FilterSummary ?? "");
            if (key == _headingKey && _position != null)
                return;

            _headingKey = key;
            _heading = NeonListHeading.For(state.Tab, key.SelectedIndex, count, key.Item4);
            _tabName = _fonts.Label(NeonFace.Oxanium12, _heading.TabName);
            _filter = _fonts.Label(NeonFace.Bold11, _heading.Filter, 340);
            _position = _fonts.Label(NeonFace.Oxanium12, _heading.Position);
            _total = _fonts.Label(NeonFace.Oxanium12, _heading.Total);
        }

        private RowText TextFor(SongListNode node, bool selected)
        {
            int difficulty = _list.CurrentDifficulty;
            bool bookmarked = SongBookmarkIndicator.ShouldShow(node);
            if (_texts.TryGetValue((node, selected), out var text)
                && text.Difficulty == difficulty && text.Captions == _captions && text.Bookmarked == bookmarked)
                return text;

            var model = NeonRowModel.From(node, difficulty);
            var parts = SongSelectionNeonLayout.Rows.Parts(
                new NeonRow(0, new Rectangle(0, 0, FittingRowWidth, 65), 1f, selected), _captions, model.IsBookmarked);
            int titleWidth = (int)parts.TitleMaxWidth;
            var theme = _resources.CurrentTheme ?? SkinTheme.Empty;

            text = new RowText
            {
                Model = model,
                Difficulty = difficulty,
                Captions = _captions,
                Bookmarked = bookmarked,
                Title = _fonts.Label(selected ? NeonFace.Marker23 : NeonFace.Bold18, model.Title, titleWidth),
                Artist = selected ? _fonts.Label(NeonFace.Medium13, model.Artist, titleWidth) : null,
                Level = _fonts.Label(selected ? NeonFace.Oxanium23 : NeonFace.Oxanium18, model.Level),
                Tag = _captions ? _fonts.Label(NeonFace.Bold11, model.Tag) : null,
                TitleColor = TitleColor(node, selected, theme)
            };
            _texts[(node, selected)] = text;
            return text;
        }

        private static Color TitleColor(SongListNode node, bool selected, ISkinTheme theme)
        {
            if (node.Type == NodeType.Score)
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
            var parts = SongSelectionNeonLayout.Rows.Parts(row, _captions, model.IsBookmarked);
            float alpha = row.Alpha;

            if (row.Selected)
            {
                canvas.Image(
                    TexturePath.NeonRowSelected, SongSelectionNeonLayout.Rows.SelectedArtPosition);
            }
            else
            {
                canvas.Sliced(TexturePath.NeonRow, row.Bounds, 70, 160, alpha);
            }

            DrawJacket(canvas, node, parts.Jacket, alpha);

            if (row.Selected)
            {
                float degrees = SongSelectionNeonLayout.Rows.SelectedTitleRotationDegrees;
                canvas.TurnedText(
                    text.Title, parts.TitleLeft + new Vector2(0f, 1f), degrees, Color.White * alpha,
                    SelectedTitleSpacing);
                canvas.TurnedText(text.Title, parts.TitleLeft, degrees, text.TitleColor * alpha, SelectedTitleSpacing);
                canvas.Text(text.Artist, parts.ArtistLeft, NeonPalette.SelectedArtist * alpha);
            }
            else
            {
                canvas.SlantedText(
                    text.Title, parts.TitleLeft + new Vector2(0f, 2f), NeonPalette.RowTitleShadow * alpha);
                canvas.SlantedText(text.Title, parts.TitleLeft, text.TitleColor * alpha);
            }

            if (model.IsBookmarked)
            {
                var ribbon = parts.Bookmark;
                ribbon.Inflate(-3, -3);
                canvas.Ribbon(
                    ribbon, (row.Selected ? NeonPalette.SelectedBookmark : NeonPalette.Bookmark) * alpha);
            }

            if (model.IsSong)
                DrawLevel(canvas, row, parts, text, alpha);
        }

        private void DrawJacket(NeonCanvas canvas, SongListNode node, Rectangle bounds, float alpha)
        {
            var jacket = _list.GetCachedBar(node)?.PreviewImage ?? _preview.DefaultPreview;
            if (jacket == null)
            {
                canvas.Fill(bounds, NeonPalette.Placeholder * alpha);
                return;
            }

            canvas.Image(
                jacket, bounds,
                NeonShapes.CoverSource(jacket.Width, jacket.Height, bounds.Width, bounds.Height),
                Color.White * alpha);
        }

        private void DrawLevel(NeonCanvas canvas, NeonRow row, NeonRowParts parts, RowText text, float alpha)
        {
            var tier = NeonPalette.Tier(text.Model.Tier);
            if (_captions)
            {
                canvas.SlantedText(
                    text.Tag, parts.TierTagRight, NeonPalette.Mix(tier, Color.White, 0.78f) * alpha, NeonAlign.Right);
            }
            else if (text.Level != null && text.Model.Level.Length > 0)
            {
                var size = row.Selected ? new Point(10, 8) : new Point(8, 7);
                foreach (var mark in SongSelectionNeonLayout.Rows.TierMarks(row, text.Model.Tier))
                {
                    // Lean the marks like the level under them.
                    for (int line = 0; line < size.Y; line++)
                    {
                        canvas.Fill(
                            new Rectangle(mark.X + (size.Y - line) / 4, mark.Y + line, mark.Width, 1), tier * alpha);
                    }
                }
            }

            var color = row.Selected ? Color.White : NeonPalette.RowLevel;
            canvas.SlantedText(text.Level, parts.LevelRight, color * alpha, NeonAlign.Right);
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
