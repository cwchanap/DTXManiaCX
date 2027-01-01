using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Layout = DTXMania.Game.Lib.UI.Layout.SongSelectionNeonLayout.AuthorWindow;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The Chart author window over the Neon song select (DTXCX-87).</summary>
    internal sealed class NeonAuthorWindow
    {
        // Shares of the baked sizes that give the mockup's.
        private const float LineScale = 0.87f;
        private const float FieldScale = 1.1f;
        private const float NameScale = 0.95f;
        private const float NameSpacing = -1f;
        private const float UnavailableAlpha = 0.25f;

        // About twice the size they are drawn at, for jackets that are not square.
        private const int SongPictureSize = 104;
        private const int FolderPictureSize = 52;

        private sealed record RowText(ChartAuthorRow Row, bool Lit, NeonLabel? Name, NeonLabel? Count);

        /// <summary>The pictures of one target. Released ones no longer take what arrives.</summary>
        private sealed class Pictures
        {
            private int _released;

            public Pictures(ChartAuthorTarget target, int count)
            {
                Target = target;
                Jackets = new ITexture?[count];
            }

            public ChartAuthorTarget Target { get; }
            public ITexture?[] Jackets { get; }

            /// <summary>Also read on the loading thread.</summary>
            public bool Released => Volatile.Read(ref _released) != 0;

            public void Release()
            {
                Volatile.Write(ref _released, 1);
                for (int i = 0; i < Jackets.Length; i++)
                {
                    Jackets[i]?.RemoveReference();
                    Jackets[i] = null;
                }
            }
        }

        private readonly NeonFontSet _fonts;
        private readonly IBackgroundAssetLoader? _loader;
        private readonly PreviewImagePanel _preview;

        /// <summary>Test seams for chart-picture lookups; null uses the file system.</summary>
        internal Func<string, bool>? PreviewImageFileExists { get; set; }
        internal Func<string, IEnumerable<string>>? PreviewImageDirectoryEntries { get; set; }
        internal Func<string, bool>? PreviewImageDirectoryExists { get; set; }
        private readonly NeonLabel? _heading;
        private readonly NeonLabel? _close;
        private readonly NeonLabel? _fieldHint;
        private readonly List<RowText> _rows = new();

        private ChartAuthorWindow? _window;
        private (ChartAuthorWindow?, ChartAuthorTarget?, string?, int, string?) _key;
        private ChartAuthorWindowAreas _areas;
        private Pictures? _pictures;
        private NeonLabel? _title;
        private NeonLabel? _line;
        private NeonLabel? _typed;
        private NeonLabel? _message;

        /// <param name="preview">Has the jacket of a song without one.</param>
        public NeonAuthorWindow(NeonFontSet fonts, IBackgroundAssetLoader? loader, PreviewImagePanel preview)
        {
            _fonts = fonts;
            _loader = loader;
            _preview = preview;
            _heading = fonts.Label(NeonFace.Black19, "CHART AUTHOR");
            _close = fonts.Label(NeonFace.Oxanium23, "×");
            _fieldHint = fonts.Label(NeonFace.Medium13, "Find or add an author", scale: FieldScale);
        }

        /// <param name="window">Null while it is closed.</param>
        public void Update(ChartAuthorWindow? window)
        {
            _window = window;
            if (!ReferenceEquals(window?.Target, _pictures?.Target))
            {
                Release();
                if (window != null)
                    LoadPictures(window.Target);
            }

            var key = (window, window?.Target, window?.Text, window?.HighlightedIndex ?? 0, window?.Message);
            if (key == _key)
                return;
            _key = key;
            if (window != null)
                BuildText(window);
        }

        /// <summary>Gives the pictures back.</summary>
        public void Release()
        {
            _pictures?.Release();
            _pictures = null;
        }

        private void LoadPictures(ChartAuthorTarget target)
        {
            bool isFolder = target.Folder != null;
            var songs = target.Songs.Take(isFolder ? Layout.FolderPictureCount : 1).ToList();
            var pictures = new Pictures(target, songs.Count);
            _pictures = pictures;
            for (int i = 0; i < songs.Count; i++)
            {
                var song = songs[i];
                if (SongBarRenderer.GetPreviewImageReference(song) == null)
                    continue;

                int index = i;
                // Resolving #PREIMAGE happens in the loader's worker path step.
                var fileExists = PreviewImageFileExists;
                var listEntries = PreviewImageDirectoryEntries;
                var directoryExists = PreviewImageDirectoryExists;
                _loader?.LoadTexture(
                    _ => Task.FromResult(SongBarRenderer.GetResolvedPreviewImagePath(
                        song, fileExists, listEntries, directoryExists)),
                    () => !pictures.Released,
                    result => pictures.Jackets[index] = result.Texture,
                    isFolder ? FolderPictureSize : SongPictureSize,
                    mipmaps: true);
            }
        }

        private void BuildText(ChartAuthorWindow window)
        {
            bool hasSteps = window.HasSeveralTargets;
            _areas = Layout.GetAreas(window.VisibleRowCount, window.Message != null, hasSteps);
            var target = window.Target;
            int room = Layout.TargetTextMaxWidth(Layout.Picture(_areas.Panel, hasSteps), hasSteps);
            _title = _fonts.Label(NeonFace.Bold15, target.Title, room, NameSpacing);
            _line = target.Folder != null
                ? _fonts.Label(NeonFace.Medium13, target.SongCountText, scale: LineScale)
                : _fonts.Label(NeonFace.Medium13, ArtistOf(target.Song), room, scale: LineScale);
            _typed = window.Text.Length == 0 ? null : TypedText(window.Text);
            _message = window.Message == null
                ? null
                : _fonts.Label(NeonFace.Medium13, window.Message, Layout.MessageMaxWidth, scale: LineScale);

            _rows.Clear();
            for (int i = 0; i < window.VisibleRowCount; i++)
            {
                int index = window.FirstVisibleRow + i;
                var row = window.Rows[index];
                var count = row.Kind == ChartAuthorRowKind.Author
                    ? _fonts.Label(
                        NeonFace.Oxanium12, row.SongCount.ToString("N0", CultureInfo.InvariantCulture))
                    : null;
                _rows.Add(new RowText(
                    row,
                    index == window.HighlightedIndex,
                    _fonts.Label(
                        NeonFace.Bold15, row.Label, Layout.RowNameMaxWidth(count?.Size.X ?? 0f), NameSpacing, NameScale),
                    count));
            }
        }

        private static string ArtistOf(SongListNode? song) =>
            song?.DatabaseSong?.Artist is { Length: > 0 } artist ? artist : "Unknown Artist";

        // Text too long for the field loses its start, not what is being typed.
        private NeonLabel? TypedText(string text)
        {
            var label = _fonts.Label(NeonFace.Medium13, text, scale: FieldScale);
            for (int start = 1; label?.Size.X > Layout.FieldTextMaxWidth && start < text.Length; start++)
            {
                // Never half an emoji.
                if (!char.IsLowSurrogate(text[start]))
                    label = _fonts.Label(NeonFace.Medium13, "…" + text[start..], scale: FieldScale);
            }
            return label;
        }

        public void Draw(NeonCanvas canvas)
        {
            if (_window is not { } window)
                return;

            var panel = _areas.Panel;
            NeonDrumGuide.DrawPanel(
                canvas, panel, NeonPalette.WindowEdge, NeonPalette.WindowGlow, NeonPalette.WindowStops,
                vertical: true);
            canvas.Icon(NeonIcon.ByAuthor, Layout.HeadingIcon(panel), Color.White);
            canvas.SlantedText(_heading, Layout.TitleLeft(panel), Color.White);
            canvas.Text(_close, Layout.CloseCenter(panel), NeonPalette.GuideClose, NeonAlign.Center);
            canvas.Fill(Layout.HeadingRule(panel), NeonPalette.GuideRule);

            DrawTarget(canvas, window);
            DrawField(canvas, panel);
            for (int i = 0; i < _rows.Count; i++)
                DrawRow(canvas, _rows[i], _areas.Rows[i]);
            canvas.Text(_message, Layout.MessageLeft(panel), NeonPalette.GuideTwice);
        }

        private void DrawTarget(NeonCanvas canvas, ChartAuthorWindow window)
        {
            if (_areas.PreviousTarget is { } previous)
                DrawStep(canvas, previous, pointsRight: false, window.HasPreviousTarget ? 1f : UnavailableAlpha);
            if (_areas.NextTarget is { } next)
                DrawStep(canvas, next, pointsRight: true, window.HasNextTarget ? 1f : UnavailableAlpha);

            var picture = Layout.Picture(_areas.Panel, _areas.NextTarget != null);
            canvas.Fill(picture, NeonPalette.JacketEdge);
            var jackets = _pictures!.Jackets;
            bool isFolder = window.Target.Folder != null;
            if (isFolder)
            {
                for (int i = 0; i < Layout.FolderPictureCount; i++)
                {
                    // A folder can hold no songs.
                    var jacket = jackets.Length == 0 ? null : jackets[i % jackets.Length];
                    DrawJacket(canvas, jacket, Layout.TilePicture(picture, i));
                }
            }
            else
            {
                DrawJacket(canvas, jackets[0], Inset(picture, 1));
            }

            canvas.Text(_title, Layout.TargetTitleLeft(picture), Color.White, spacing: NameSpacing);
            var line = Layout.TargetLineLeft(picture);
            if (isFolder)
            {
                var icon = Layout.TargetFolderIcon(picture);
                canvas.Icon(NeonIcon.Folder, icon, Color.White);
                line.X = icon.Right + 6;
            }
            canvas.Text(_line, line, NeonPalette.WindowLine);
        }

        private void DrawJacket(NeonCanvas canvas, ITexture? jacket, Rectangle bounds)
        {
            if ((jacket ?? _preview.DefaultPreview) is { } picture)
            {
                canvas.Image(
                    picture, bounds,
                    NeonShapes.CoverSource(picture.Width, picture.Height, bounds.Width, bounds.Height), Color.White);
            }
            else
            {
                canvas.Fill(bounds, NeonPalette.Placeholder);
            }
        }

        private static void DrawStep(NeonCanvas canvas, Rectangle bounds, bool pointsRight, float alpha)
        {
            DrawBox(canvas, bounds, 1, NeonPalette.WindowStepEdge * alpha, NeonPalette.WindowStep * alpha);
            int side = pointsRight ? 1 : -1;
            var tip = new Vector2(bounds.Center.X + 4 * side, bounds.Center.Y);
            var arrow = NeonPalette.WindowStepArrow * alpha;
            canvas.Line(new Vector2(tip.X - 7 * side, tip.Y - 7), tip, 2, arrow);
            canvas.Line(tip, new Vector2(tip.X - 7 * side, tip.Y + 7), 2, arrow);
        }

        private void DrawField(NeonCanvas canvas, Rectangle panel)
        {
            var field = Layout.Field(panel);
            for (int spread = 12; spread > 0; spread -= 2)
                canvas.Fill(Inset(field, -spread), NeonPalette.FieldGlow);
            DrawBox(canvas, field, 2, NeonPalette.FieldEdge, NeonPalette.FieldFill);
            canvas.Icon(NeonIcon.Search, Layout.FieldIcon(panel), Color.White);
            canvas.Text(
                _typed ?? _fieldHint, Layout.FieldTextLeft(panel),
                _typed == null ? NeonPalette.FieldHint : Color.White);
        }

        private static void DrawRow(NeonCanvas canvas, RowText text, Rectangle bounds)
        {
            DrawBox(
                canvas, bounds, 1, text.Lit ? NeonPalette.ChoiceLitEdge : NeonPalette.ChoiceEdge,
                NeonPalette.WindowStep);
            if (text.Lit)
            {
                foreach (var (strip, color) in NeonShapes.GradientSteps(
                    Inset(bounds, 1), 4, NeonPalette.ChoiceLitStops))
                {
                    canvas.Fill(strip, color);
                }
            }

            var name = text.Lit ? NeonPalette.ChoiceLitName
                : text.Row.Kind == ChartAuthorRowKind.NoAuthor ? NeonPalette.ChoiceNone
                : NeonPalette.ChoiceName;
            var icon = Layout.RowIcon(bounds);
            if (text.Row.IsCurrent)
            {
                canvas.Icon(NeonIcon.Confirm, icon, Color.White);
            }
            else if (text.Row.Kind == ChartAuthorRowKind.Add)
            {
                canvas.Fill(new Rectangle(icon.Center.X - 7, icon.Center.Y - 1, 14, 2), name);
                canvas.Fill(new Rectangle(icon.Center.X - 1, icon.Center.Y - 7, 2, 14), name);
            }

            canvas.Text(text.Name, Layout.RowNameAt(bounds), name, spacing: NameSpacing);
            canvas.Text(
                text.Count, Layout.RowCountRight(bounds),
                text.Lit ? NeonPalette.ChoiceLitCount : NeonPalette.ChoiceCount, NeonAlign.Right);
        }

        private static void DrawBox(NeonCanvas canvas, Rectangle bounds, int edge, Color edgeColor, Color fill)
        {
            canvas.Fill(new Rectangle(bounds.X, bounds.Y, bounds.Width, edge), edgeColor);
            canvas.Fill(new Rectangle(bounds.X, bounds.Bottom - edge, bounds.Width, edge), edgeColor);
            canvas.Fill(new Rectangle(bounds.X, bounds.Y + edge, edge, bounds.Height - 2 * edge), edgeColor);
            canvas.Fill(
                new Rectangle(bounds.Right - edge, bounds.Y + edge, edge, bounds.Height - 2 * edge), edgeColor);
            canvas.Fill(Inset(bounds, edge), fill);
        }

        private static Rectangle Inset(Rectangle bounds, int by)
        {
            bounds.Inflate(-by, -by);
            return bounds;
        }
    }
}
