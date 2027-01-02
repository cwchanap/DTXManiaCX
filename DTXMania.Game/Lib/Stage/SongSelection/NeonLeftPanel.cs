using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// The left side of the Neon song select (HPA-1107): jacket, title, facts, note graph,
    /// difficulty cards and record of one <see cref="NeonSongSelectContent"/>. A folder of
    /// the By level, By artist and By author tabs has its counts and first songs there instead.
    /// </summary>
    internal sealed class NeonLeftPanel : IDisposable
    {
        /// <summary>The mockup letter-spaces the featured artist and the line under a built folder's name.</summary>
        private const float ArtistSpacing = 1.5f;
        private const float AuthorSpacing = -0.6f;
        private const int StripePitch = 5;

        // Shares of the baked sizes, and the mockup's letter-spacing, for a folder's words.
        private const float SongArtistScale = 0.88f;
        private const float MoreScale = 0.88f;
        private const float HintSpacing = 1f;
        private const float SongTitleSpacing = -0.6f;
        private const int SongRowStep = 25;
        private const int MinArtistWidth = 40;
        private const int KeyNameMaxWidth = 68;

        private static readonly IReadOnlyList<(Rectangle Bounds, float Coverage)> BadgeRing = NeonShapes.Disc(
            SongSelectionNeonLayout.Folder.BadgeCenter, SongSelectionNeonLayout.Folder.BadgeRadius);
        private static readonly IReadOnlyList<(Rectangle Bounds, float Coverage)> BadgeFill = NeonShapes.Disc(
            SongSelectionNeonLayout.Folder.BadgeCenter,
            SongSelectionNeonLayout.Folder.BadgeRadius - SongSelectionNeonLayout.Folder.BadgeRing);
        private static readonly IReadOnlyList<IReadOnlyList<(Rectangle Bounds, float Coverage)>> BadgeGlow =
            new[] { 3f, 7f, 12f }
                .Select(spread => NeonShapes.Disc(
                    SongSelectionNeonLayout.Folder.BadgeCenter,
                    SongSelectionNeonLayout.Folder.BadgeRadius + spread))
                .ToArray();
        private static readonly IReadOnlyList<(Rectangle Bounds, float Coverage)> SongBadgeOuter = NeonShapes.Disc(
            SongSelectionNeonLayout.SongBadge.Center, SongSelectionNeonLayout.SongBadge.FillRadius);
        private static readonly IReadOnlyList<(Rectangle Bounds, float Coverage)> SongBadgeInner = NeonShapes.Disc(
            SongSelectionNeonLayout.SongBadge.Center, SongSelectionNeonLayout.SongBadge.FillRadius * 0.66f);

        private static readonly NeonIcon[] SongFactIcons =
            SongSelectionNeonLayout.Facts.Cells.Select(cell => cell.Icon).ToArray();
        private static readonly NeonIcon[] FolderFactIcons =
            SongSelectionNeonLayout.Folder.Facts.Select(cell => cell.Icon).ToArray();

        private static readonly Color[] RecordColors =
        {
            NeonPalette.BestScore, NeonPalette.Skill, NeonPalette.Combo, NeonPalette.Clears
        };

        private sealed record Card(
            Rectangle Bounds, NeonCardStyle Style, NeonCardText Text,
            NeonLabel? Name, NeonLabel? Rate, NeonGradientText? Level);

        private sealed record FolderSongText(
            NeonLabel? Title, NeonLabel? Artist, IReadOnlyList<(Rectangle Bounds, Color Tier, NeonLabel? Level)> Chips,
            IReadOnlyList<(Rectangle Bounds, Color Color)> Plate);

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly SongListDisplay _list;
        private readonly PreviewImagePanel _preview;
        private readonly GraphicsDevice _device;
        private readonly NeonLabel? _openKey;
        private readonly NeonLabel? _openHint;
        private readonly List<FolderSongText> _songs = new();
        private readonly List<Card> _cards = new();
        private readonly List<IReadOnlyList<(Rectangle Bounds, Color Color)>> _bars = new();

        private NeonSongSelectContent _content = new();
        private NeonLeftParts _parts;
        private IReadOnlyList<Rectangle> _gridLines = Array.Empty<Rectangle>();
        private SpriteBatch? _textBatch;
        private bool _captions;
        private string? _playSpeed;
        private bool _stale;

        private NeonLabel? _title;
        private NeonGradientText? _titleText;
        private NeonLabel? _subtitle;
        private NeonLabel? _author;
        private NeonLabel?[] _facts = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _factCaptions = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _record = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _recordCaptions = Array.Empty<NeonLabel?>();
        private NeonLabel? _graphTitle;
        private NeonLabel? _heading;
        private NeonLabel? _speed;
        private NeonLabel? _rangeNote;
        private NeonLabel? _more;

        // The not-downloaded strip of a Latest song (DTXCX-85).
        private NeonLabel? _latestSize;
        private NeonLabel? _latestSizeUnit;
        private NeonLabel? _latestAuthor;
        private NeonLabel? _latestDate;
        private NeonLabel?[] _latestCaptions = Array.Empty<NeonLabel?>();

        public NeonLeftPanel(
            NeonViewArt art, NeonFontSet fonts, SongListDisplay list, PreviewImagePanel preview,
            GraphicsDevice graphicsDevice, string openKey)
        {
            _list = list;
            _openKey = fonts.Label(NeonFace.Oxanium12, openKey, KeyNameMaxWidth, HintSpacing);
            _openHint = fonts.Label(NeonFace.Oxanium12, "Open folder", spacing: HintSpacing);
            _art = art;
            _fonts = fonts;
            _preview = preview;
            _device = graphicsDevice;
        }

        public void SetContent(NeonSongSelectContent content)
        {
            _content = content;
            _stale = true;
        }

        /// <summary>The device was reset: the text textures may be blank.</summary>
        public void Invalidate() => _stale = true;

        public void Update(bool captions, string? playSpeed)
        {
            if (captions != _captions || playSpeed != _playSpeed)
            {
                _captions = captions;
                _playSpeed = playSpeed;
                _stale = true;
            }

            if (!_stale)
                return;
            _stale = false;
            Rebuild();
        }

        public void Dispose()
        {
            ReleaseTextures();
            _textBatch?.Dispose();
            _textBatch = null;
        }

        private void ReleaseTextures()
        {
            _titleText?.Dispose();
            _titleText = null;
            foreach (var card in _cards)
                card.Level?.Dispose();
            _cards.Clear();
        }

        private void Rebuild()
        {
            ReleaseTextures();
            _bars.Clear();
            _songs.Clear();
            _parts = NeonLeftParts.For(_content);
            if (!_parts.Featured)
                return;

            BuildTitle();
            if (_content.Folder is { } folder)
                BuildFolder(folder);
            if (!_parts.SongDetails)
                return;

            BuildFacts(
                new[] { _content.Bpm, _content.Duration, _content.Notes },
                SongSelectionNeonLayout.Facts.Cells.Select(cell => cell.Caption));
            BuildGraph();
            _heading = _fonts.Label(NeonFace.Black12, "DRUM DIFFICULTY");
            _speed = _playSpeed == null ? null : _fonts.Label(NeonFace.Black12, _playSpeed);
            _rangeNote = _content.RangeNote.Length == 0
                ? null
                : _fonts.Label(NeonFace.Oxanium12, _content.RangeNote);
            BuildCards();
            BuildRecord();
        }

        private void BuildTitle()
        {
            _author = _content.Author.Length == 0 || _content.IsNotDownloaded
                ? null
                : _fonts.Label(
                    NeonFace.Bold12, _content.Author, SongSelectionNeonLayout.Featured.AuthorMaxWidth,
                    AuthorSpacing);
            _subtitle = _fonts.Label(
                NeonFace.Medium13, _parts.Subtitle,
                SongSelectionNeonLayout.Featured.LineMaxWidth(
                    !_parts.SongDetails, _author?.Width(AuthorSpacing) ?? 0f),
                SubtitleSpacing);
            _title = _fonts.Label(NeonFace.Marker37, _parts.Title, _parts.TitleMaxWidth);
            _titleText = _title is { } title && title.Size.X > 0
                ? NeonGoldTitle.Render(
                    TextBatch(), NeonFace.Marker37, title, SongSelectionNeonLayout.Featured.TitleLeft,
                    includeGlyphInk: false)
                : null;
        }

        private void BuildFacts(IEnumerable<string> values, IEnumerable<string> captions)
        {
            var face = _captions ? NeonFace.Oxanium15 : NeonFace.Oxanium18;
            _facts = values.Select(value => _fonts.Label(face, value)).ToArray();
            _factCaptions = captions.Select(caption => _fonts.Label(NeonFace.Caps10, caption)).ToArray();
        }

        private void BuildFolder(NeonFolderContent folder)
        {
            BuildFacts(
                new[] { folder.Songs, folder.Charts, folder.Cleared }
                    .Select(count => count.ToString("N0", CultureInfo.InvariantCulture)),
                SongSelectionNeonLayout.Folder.Facts.Select(cell => cell.Caption));
            _heading = _fonts.Label(NeonFace.Black12, "IN THIS FOLDER");
            for (int i = 0; i < folder.First.Count; i++)
                _songs.Add(BuildFolderSong(folder.First[i], i));
            _more = folder.More == 0
                ? null
                : _fonts.Label(
                    NeonFace.Oxanium12,
                    $"+ {folder.More.ToString("N0", CultureInfo.InvariantCulture)} more song{(folder.More == 1 ? "" : "s")}",
                    spacing: HintSpacing, scale: MoreScale);
        }

        private FolderSongText BuildFolderSong(NeonFolderSong song, int index)
        {
            var levels = song.Charts.Select(chart => _fonts.Label(NeonFace.Oxanium12, chart.Level)).ToList();
            var chips = SongSelectionNeonLayout.Folder.Chips(
                index, levels.Select(level => level?.Size.X ?? 0f).ToList());

            int room = SongSelectionNeonLayout.Folder.SongTextMaxWidth(chips);
            var title = _fonts.Label(NeonFace.Bold13, song.Title, room, SongTitleSpacing);
            int left = (int)(SongSelectionNeonLayout.Folder.SongTitleLeft(index).X + room
                - SongSelectionNeonLayout.Folder.SongArtistLeft(index, title?.Width(SongTitleSpacing) ?? 0f).X);
            return new FolderSongText(
                title,
                left < MinArtistWidth
                    ? null
                    : _fonts.Label(NeonFace.Medium13, song.Artist, left, scale: SongArtistScale),
                chips.Select((chip, i) => (chip, NeonPalette.Tier(song.Charts[i].Tier), levels[i])).ToList(),
                NeonShapes.GradientSteps(
                    SongSelectionNeonLayout.Folder.SongRow(index), SongRowStep, NeonPalette.FolderSongStops));
        }

        private void BuildGraph()
        {
            _graphTitle = _fonts.Label(NeonFace.Caps10, "NOTES BY LANE");
            _gridLines = SongSelectionNeonLayout.Graph.GridLines(_captions);
            foreach (var bar in SongSelectionNeonLayout.Graph.Bars(_content.LaneCounts, _captions))
                _bars.Add(BarStrips(bar.Bounds, bar.Color));
        }

        /// <summary>
        /// A graph bar as one strip per pixel row from the bottom: shaded towards the foot,
        /// a dark line every fifth row and a light cap.
        /// </summary>
        internal static IReadOnlyList<(Rectangle Bounds, Color Color)> BarStrips(Rectangle bar, Color color)
        {
            var strips = new (Rectangle, Color)[bar.Height];
            var foot = NeonPalette.Mix(color, NeonPalette.BarShade, 0.4f);
            for (int i = 0; i < bar.Height; i++)
            {
                var strip = Color.Lerp(foot, color, i / MathF.Max(1f, bar.Height - 1f));
                if (i >= bar.Height - SongSelectionNeonLayout.Graph.CapHeight)
                    strip = NeonPalette.BarCap;
                else if (i % StripePitch == StripePitch - 1)
                    strip = NeonPalette.Mix(NeonPalette.BarStripe, strip, NeonPalette.BarStripeShare);
                strips[i] = (new Rectangle(bar.X, bar.Bottom - 1 - i, bar.Width, 1), strip);
            }
            return strips;
        }

        private void BuildCards()
        {
            var charts = _content.Cards;
            // A lone card is always the whole strip.
            var bounds = SongSelectionNeonLayout.Cards.Resolve(
                charts.Count, charts.Count == 1 ? 0 : _content.SelectedCard);

            for (int i = 0; i < charts.Count; i++)
            {
                var chart = charts[i];
                var style = NeonCardStyle.For(chart.Tier, charts.Count, i == _content.SelectedCard, chart.Played);

                var (wholeText, decimalsText) = NeonShapes.SplitLevel(chart.Level);
                var whole = _fonts.Label(style.WholeFace, wholeText);
                var decimals = _fonts.Label(style.DecimalsFace, decimalsText);
                var rate = _fonts.Label(style.RateFace, chart.Rate);
                float levelWidth = (whole?.Size.X ?? 0f) + (decimals?.Size.X ?? 0f);

                var text = SongSelectionNeonLayout.Cards.Text(bounds[i], style.Raised);
                var name = _fonts.Label(
                    style.NameFace, chart.Name,
                    style.SingleInterior ? SongSelectionNeonLayout.Cards.SingleNameMaxWidth : (int)text.NameMaxWidth);
                if (style.SingleInterior)
                {
                    text = SongSelectionNeonLayout.Cards.SingleText(
                        bounds[i], name?.Size.X ?? 0f, levelWidth, rate?.Size.X ?? 0f);
                }

                _cards.Add(new Card(
                    bounds[i], style, text, name, rate, LevelTexture(whole, decimals, style, text)));
            }
        }

        private NeonGradientText? LevelTexture(
            NeonLabel? whole, NeonLabel? decimals, NeonCardStyle style, NeonCardText text)
        {
            var parts = new List<(NeonLabel, Vector2)>(2);
            float width = (whole?.Size.X ?? 0f) + (decimals?.Size.X ?? 0f);
            var left = new Vector2(text.LevelCenter.X - width / 2f, text.LevelCenter.Y);
            if (whole is { } first)
            {
                parts.Add((first, first.TopLeft(left)));
                left.X += first.Size.X;
            }
            if (decimals is { } second)
                parts.Add((second, second.TopLeft(new Vector2(left.X, text.DecimalsY))));
            if (width <= 0f)
                return null;

            var glow = style.LevelGlow;
            float inkHalf = NeonFontSet.Spec(style.WholeFace).Size * 0.46f;
            return NeonGradientText.Render(
                TextBatch(), parts, text.LevelCenter.Y - inkHalf, text.LevelCenter.Y + inkHalf, style.LevelStops,
                new[]
                {
                    (new Vector2(-2f, 0f), glow), (new Vector2(3f, 1f), glow),
                    (new Vector2(0f, -2f), glow), (new Vector2(0f, 4f), glow), style.LevelShadow
                }, includeGlyphInk: false);
        }

        private void BuildRecord()
        {
            if (_content.IsLatest && _content.IsNotDownloaded)
            {
                _record = Array.Empty<NeonLabel?>();
                _recordCaptions = Array.Empty<NeonLabel?>();
                BuildLatestRecord();
                return;
            }

            _latestCaptions = Array.Empty<NeonLabel?>();
            _latestSize = _latestSizeUnit = _latestAuthor = _latestDate = null;
            var record = _content.Record;
            _record = record == null
                ? Array.Empty<NeonLabel?>()
                : new[] { record.BestScore, record.Skill, record.MaxCombo, record.Clears }
                    .Select(value => _fonts.Label(NeonFace.Oxanium18, value))
                    .ToArray();
            _recordCaptions = SongSelectionNeonLayout.Record.Cells
                .Select(cell => _fonts.Label(NeonFace.Caps10, cell.Caption))
                .ToArray();
        }

        private void BuildLatestRecord()
        {
            var cells = SongSelectionNeonLayout.LatestRecord.Cells;
            float valueScale = _captions
                ? SongSelectionNeonLayout.LatestRecord.ValueHintsScale
                : SongSelectionNeonLayout.LatestRecord.ValueScale;
            _latestCaptions = cells
                .Select(cell => _fonts.Label(
                    NeonFace.Caps14, cell.Caption, scale: SongSelectionNeonLayout.LatestRecord.CaptionScale))
                .ToArray();
            var (number, unit) = LatestSongsText.SplitSize(_content.LatestSize);
            _latestSizeUnit = unit.Length == 0
                ? null
                : _fonts.Label(
                    NeonFace.Bold15, unit, cells[0].MaxWidth,
                    scale: SongSelectionNeonLayout.LatestRecord.UnitScale);
            int unitWidth = (int)MathF.Ceiling(_latestSizeUnit?.Size.X ?? 0f);
            int gap = _latestSizeUnit == null ? 0 : 3;
            _latestSize = _fonts.Label(
                NeonFace.Oxanium23, number, Math.Max(1, cells[0].MaxWidth - unitWidth - gap),
                scale: valueScale);
            _latestAuthor = _fonts.Label(
                NeonFace.Bold18, _content.Author, cells[1].MaxWidth,
                scale: _captions
                    ? SongSelectionNeonLayout.LatestRecord.AuthorHintsScale
                    : SongSelectionNeonLayout.LatestRecord.AuthorScale);
            _latestDate = _fonts.Label(
                NeonFace.Oxanium23, _content.LatestPublished, cells[2].MaxWidth, scale: valueScale);
        }

        private float SubtitleSpacing => _parts.SongDetails || _content.Folder != null ? ArtistSpacing : 0f;

        private SpriteBatch TextBatch() => _textBatch ??= new SpriteBatch(_device);

        /// <summary>The plate behind the details of a song or built folder, drawn right over the background.</summary>
        public void DrawPlate(NeonCanvas canvas)
        {
            if (_parts.SongDetails || _content.Folder != null)
                canvas.Image(TexturePath.NeonSongPlate, SongSelectionNeonLayout.Featured.PlatePosition);
        }

        public void Draw(NeonCanvas canvas)
        {
            if (!_parts.Featured)
                return;

            if (_content.Folder is { } folder)
                DrawFolderPictures(canvas, folder);
            else
                DrawJacket(canvas);
            DrawTitle(canvas);
            if (!_parts.SongDetails)
            {
                canvas.Text(
                    _subtitle, SongSelectionNeonLayout.Featured.FolderSummaryLeft, NeonPalette.Artist,
                    spacing: SubtitleSpacing);
                DrawAuthor(canvas);
                if (_content.Folder != null)
                    DrawFolder(canvas, _content.Folder);
                return;
            }

            foreach (var bar in SongSelectionNeonLayout.Featured.EqualizerBars)
                canvas.Fill(bar, NeonPalette.Gold);
            canvas.Text(
                _subtitle, SongSelectionNeonLayout.Featured.ArtistLeft, NeonPalette.Artist,
                spacing: SubtitleSpacing);
            DrawAuthor(canvas);

            DrawFacts(canvas, SongFactIcons);
            DrawGraph(canvas);
            DrawHeading(canvas, NeonIcon.Drums, _speed, _rangeNote);
            DrawCards(canvas);
            DrawRecord(canvas);
        }

        private void DrawAuthor(NeonCanvas canvas)
        {
            if (_author is not { } author)
                return;

            var (icon, left) = SongSelectionNeonLayout.Featured.Author(
                !_parts.SongDetails, _subtitle?.Width(SubtitleSpacing) ?? 0f, author.Width(AuthorSpacing));
            canvas.Icon(NeonIcon.Edit, icon, Color.White);
            canvas.Text(author, left, NeonPalette.ChartAuthor, spacing: AuthorSpacing);
        }

        private void DrawJacket(NeonCanvas canvas)
        {
            // A song's jacket arrives after the list has rested; other rows use the default.
            var jacket = _parts.SongDetails ? _preview.ShownPreview : _preview.DefaultPreview;
            const int size = SongSelectionNeonLayout.Jacket.Size;
            const float degrees = SongSelectionNeonLayout.Jacket.RotationDegrees;

            canvas.Image(TexturePath.NeonJacketRing, SongSelectionNeonLayout.Jacket.RingPosition);
            if (jacket == null)
            {
                canvas.Turned(
                    _art.White, SongSelectionNeonLayout.Jacket.Center, new Point(size),
                    new Rectangle(0, 0, 1, 1), degrees, NeonPalette.Placeholder);
            }
            else
            {
                canvas.Turned(
                    jacket, SongSelectionNeonLayout.Jacket.Center, new Point(size),
                    NeonShapes.CoverSource(jacket.Width, jacket.Height, size, size), degrees, Color.White);
            }
            canvas.Image(TexturePath.NeonJacketFrame, SongSelectionNeonLayout.Jacket.FramePosition);
            if (_content.IsLatest)
                DrawSongBadge(canvas);
        }

        private void DrawSongBadge(NeonCanvas canvas)
        {
            bool downloaded = !_content.IsNotDownloaded;
            DrawDisc(canvas, SongBadgeOuter, downloaded ? NeonPalette.BadgeOkEdge : NeonPalette.BadgeOnlineEdge);
            DrawDisc(canvas, SongBadgeInner, downloaded ? NeonPalette.BadgeOkFill : NeonPalette.BadgeFill);
            canvas.Image(
                TexturePath.NeonBadge,
                new Rectangle(
                    SongSelectionNeonLayout.SongBadge.ArtPosition, SongSelectionNeonLayout.SongBadge.ArtSize),
                downloaded ? NeonPalette.BadgeOkRing : NeonPalette.BadgeRing);
            canvas.Icon(
                downloaded ? NeonIcon.Confirm : NeonIcon.Cloud, SongSelectionNeonLayout.SongBadge.Icon, Color.White);
        }

        /// <summary>Four jackets in the frame of one, with the folder badge on its corner.</summary>
        private void DrawFolderPictures(NeonCanvas canvas, NeonFolderContent folder)
        {
            const float degrees = SongSelectionNeonLayout.Jacket.RotationDegrees;
            const int size = SongSelectionNeonLayout.Folder.PictureSize;
            var pixel = new Rectangle(0, 0, 1, 1);
            var bar = folder.Node == null ? null : _list.GetCachedBar(folder.Node);

            canvas.Image(TexturePath.NeonJacketRing, SongSelectionNeonLayout.Jacket.RingPosition);
            for (int i = 0; i < SongListDisplay.FolderJacketCount; i++)
            {
                var center = SongSelectionNeonLayout.Folder.PictureCenter(i);
                if (NeonListPanel.FolderPicture(bar, i, _preview.DefaultPreview) is { } jacket)
                {
                    canvas.Turned(
                        jacket, center, new Point(size),
                        NeonShapes.CoverSource(jacket.Width, jacket.Height, size, size), degrees, Color.White);
                }
                else
                {
                    canvas.Turned(_art.White, center, new Point(size), pixel, degrees, NeonPalette.Placeholder);
                }
            }
            foreach (var (from, to) in SongSelectionNeonLayout.Folder.Seams)
                canvas.SoftLine(from, to, SongSelectionNeonLayout.Folder.SeamWidth, NeonPalette.FolderMosaic);
            canvas.Image(TexturePath.NeonJacketFrame, SongSelectionNeonLayout.Jacket.FramePosition);

            foreach (var glow in BadgeGlow)
                DrawDisc(canvas, glow, NeonPalette.BadgeGlow);
            DrawDisc(canvas, BadgeRing, NeonPalette.BadgeRing);
            DrawDisc(canvas, BadgeFill, NeonPalette.BadgeFill);
            canvas.Icon(NeonIcon.Folder, SongSelectionNeonLayout.Folder.BadgeIcon, Color.White);
        }

        private static void DrawDisc(
            NeonCanvas canvas, IReadOnlyList<(Rectangle Bounds, float Coverage)> disc, Color color)
        {
            foreach (var (bounds, coverage) in disc)
                canvas.Fill(bounds, color * coverage);
        }

        private void DrawFolder(NeonCanvas canvas, NeonFolderContent folder)
        {
            DrawFacts(canvas, FolderFactIcons);

            var keycap = SongSelectionNeonLayout.Folder.Keycap;
            canvas.Sliced(TexturePath.NeonKeycap, keycap, 8, 8);
            canvas.Text(_openKey, keycap.Center.ToVector2(), Color.White, NeonAlign.Center, HintSpacing);
            canvas.SlantedText(
                _openHint, SongSelectionNeonLayout.Folder.HintLeft, NeonPalette.OpenHint, spacing: HintSpacing);

            DrawHeading(canvas, NeonIcon.AllSongs, speed: null, rangeNote: null);
            var bar = folder.Node == null ? null : _list.GetCachedBar(folder.Node);
            for (int i = 0; i < _songs.Count; i++)
                DrawFolderSong(canvas, _songs[i], i, NeonListPanel.FolderPicture(bar, i, _preview.DefaultPreview));
            canvas.SlantedText(
                _more, SongSelectionNeonLayout.Folder.MoreLeft, NeonPalette.ListIndex, spacing: HintSpacing);
        }

        private static void DrawFolderSong(NeonCanvas canvas, FolderSongText song, int index, ITexture? jacket)
        {
            var row = SongSelectionNeonLayout.Folder.SongRow(index);
            foreach (var (bounds, color) in song.Plate)
                canvas.SlantedFill(bounds, color);
            canvas.SoftSlantedFill(row with { Width = 3 }, NeonPalette.FolderSongEdge);

            var place = SongSelectionNeonLayout.Folder.SongJacket(index);
            canvas.Fill(place, NeonPalette.JacketEdge);
            place.Inflate(-1, -1);
            if (jacket == null)
            {
                canvas.Fill(place, NeonPalette.Placeholder);
            }
            else
            {
                canvas.Image(
                    jacket, place, NeonShapes.CoverSource(jacket.Width, jacket.Height, place.Width, place.Height),
                    Color.White);
            }

            canvas.SlantedText(
                song.Title, SongSelectionNeonLayout.Folder.SongTitleLeft(index), NeonPalette.RowTitle,
                spacing: SongTitleSpacing);
            canvas.SlantedText(
                song.Artist, SongSelectionNeonLayout.Folder.SongArtistLeft(
                    index, song.Title?.Width(SongTitleSpacing) ?? 0f),
                NeonPalette.FolderSongArtist);
            foreach (var (bounds, tier, level) in song.Chips)
            {
                DrawBox(
                    canvas, bounds, tier, NeonPalette.Mix(tier, NeonPalette.ChipBase, NeonPalette.ChipTierShare));
                canvas.SlantedText(level, bounds.Center.ToVector2(), Color.White, NeonAlign.Center);
            }
        }

        /// <summary>A leaning box with a 1 px edge.</summary>
        private static void DrawBox(NeonCanvas canvas, Rectangle bounds, Color edge, Color fill)
        {
            canvas.SoftSlantedFill(bounds, edge);
            bounds.Inflate(-1, -1);
            canvas.SoftSlantedFill(bounds, fill);
        }

        private void DrawTitle(NeonCanvas canvas)
        {
            float width = _title?.Size.X ?? 0f;
            var anchor = SongSelectionNeonLayout.Featured.TitleLeft;
            canvas.Gradient(
                _titleText, anchor + new Vector2(width * SongSelectionNeonLayout.Featured.TitlePivot, 0f),
                SongSelectionNeonLayout.Featured.TitleRotationDegrees);
            canvas.Image(TexturePath.NeonTitleSwoosh, SongSelectionNeonLayout.Featured.Swoosh(width));

            if (!_content.IsBookmarked)
                return;

            var box = SongSelectionNeonLayout.Featured.Bookmark;
            canvas.Ribbon(
                new Rectangle(box.X + 4, box.Y + 2, box.Width - 9, box.Height - 4), NeonPalette.Bookmark);
        }

        private void DrawFacts(NeonCanvas canvas, NeonIcon[] icons)
        {
            canvas.Image(TexturePath.NeonFacts, SongSelectionNeonLayout.Facts.ArtPosition);
            for (int i = 0; i < icons.Length; i++)
            {
                var (icon, textLeft) = NeonIconCells.CenterIconText(
                    SongSelectionNeonLayout.Facts.ValueCenter(i, _captions),
                    SongSelectionNeonLayout.Facts.IconSize(_captions), _facts[i]?.Size.X ?? 0f);
                canvas.Icon(icons[i], icon, Color.White);
                canvas.SlantedText(_facts[i], textLeft, Color.White);
                if (_captions)
                {
                    canvas.SlantedText(
                        _factCaptions[i], SongSelectionNeonLayout.Facts.CaptionCenter(i), NeonPalette.FactCaption,
                        NeonAlign.Center);
                }
            }
        }

        private void DrawGraph(NeonCanvas canvas)
        {
            if (_captions)
            {
                canvas.Text(_graphTitle, SongSelectionNeonLayout.Graph.TitleLeft, NeonPalette.GraphTitle);
                canvas.Fill(
                    SongSelectionNeonLayout.Graph.TitleRule(_graphTitle?.Size.X ?? 0f), NeonPalette.GraphRule);
            }

            foreach (var line in _gridLines)
                canvas.Fill(line, NeonPalette.GridLine);
            foreach (var bar in _bars)
            {
                foreach (var (bounds, color) in bar)
                    canvas.Fill(bounds, color);
            }
            for (int lane = 0; lane < PerformanceUILayout.LaneCount; lane++)
                canvas.Pad(lane, SongSelectionNeonLayout.Graph.PadPicture(lane, _captions));
        }

        private void DrawHeading(NeonCanvas canvas, NeonIcon picture, NeonLabel? speed, NeonLabel? rangeNote)
        {
            var icon = SongSelectionNeonLayout.DifficultyHeading.Icon;
            canvas.Icon(picture, icon, Color.White);
            float contentRight = icon.Right;
            float captionWidth = _heading?.Size.X ?? 0f;

            if (_captions)
            {
                var left = SongSelectionNeonLayout.DifficultyHeading.CaptionLeft;
                canvas.SlantedText(_heading, left + new Vector2(-1f, 2f), NeonPalette.HeadingShadow);
                canvas.SlantedText(_heading, left, Color.White);
                contentRight = left.X + captionWidth;
            }
            if (speed is { } speedText)
            {
                var left = SongSelectionNeonLayout.DifficultyHeading.PlaySpeedLeft(_captions, captionWidth);
                canvas.SlantedText(speedText, left, NeonPalette.PlaySpeed);
                contentRight = left.X + speedText.Size.X;
            }
            if (rangeNote is { } note)
            {
                var box = SongSelectionNeonLayout.DifficultyHeading.RangeNote(contentRight, note.Size.X);
                DrawBox(canvas, box, NeonPalette.RangeNoteEdge, NeonPalette.RangeNoteFill);
                canvas.SlantedText(
                    note, box.Center.ToVector2(), NeonPalette.RangeNote, NeonAlign.Center);
                contentRight = box.Right + 5;
            }

            canvas.Sliced(
                TexturePath.NeonDivider, SongSelectionNeonLayout.DifficultyHeading.Divider(contentRight), 16, 69);
        }

        private void DrawCards(NeonCanvas canvas)
        {
            // The raised card goes last, over its neighbours' glow.
            foreach (var card in _cards)
            {
                if (!card.Style.Raised)
                    DrawCard(canvas, card);
            }
            foreach (var card in _cards)
            {
                if (card.Style.Raised)
                    DrawCard(canvas, card);
            }
        }

        private void DrawCard(NeonCanvas canvas, Card card)
        {
            var style = card.Style;
            var bounds = SongSelectionNeonLayout.Cards.ArtBounds(card.Bounds, style.Raised);
            canvas.Sliced(style.Art, bounds, style.Slice, style.Slice);
            // A lone card has its own interior over the raised card's rim.
            if (style.SingleInterior)
                canvas.Image(TexturePath.NeonCardSingle, bounds);
            if (style.Raised)
                canvas.Image(TexturePath.NeonCardPointer, SongSelectionNeonLayout.Cards.PointerBounds(card.Bounds));

            var nameCenter = card.Text.NameCenter;
            if (style.NameShadow is { } shadow)
                canvas.SlantedText(card.Name, nameCenter + new Vector2(0f, 1f), shadow, NeonAlign.Center);
            canvas.SlantedText(card.Name, nameCenter, style.NameColor, NeonAlign.Center);

            canvas.SlantedGradient(card.Level, card.Text.LevelCenter.Y);
            canvas.SlantedText(card.Rate, card.Text.RateCenter, style.RateColor, NeonAlign.Center);
        }

        private void DrawRecord(NeonCanvas canvas)
        {
            if (_content.IsLatest && _content.IsNotDownloaded)
            {
                DrawLatestRecord(canvas);
                return;
            }

            if (_content.Record is not { } record)
                return;

            canvas.Image(TexturePath.NeonRecord, SongSelectionNeonLayout.Record.ArtPosition);
            canvas.Image(record.BadgePath, SongSelectionNeonLayout.Record.Badge);
            for (int i = 0; i < _record.Length; i++)
            {
                var (icon, textLeft) = NeonIconCells.CenterIconText(
                    SongSelectionNeonLayout.Record.ValueCenter(i, _captions),
                    SongSelectionNeonLayout.Record.IconSize, _record[i]?.Size.X ?? 0f);
                canvas.Icon(SongSelectionNeonLayout.Record.Cells[i].Icon, icon, Color.White);
                canvas.SlantedText(_record[i], textLeft, RecordColors[i]);
                if (_captions)
                {
                    canvas.SlantedText(
                        _recordCaptions[i], SongSelectionNeonLayout.Record.CaptionCenter(i),
                        NeonPalette.RecordCaption, NeonAlign.Center);
                }
            }
        }

        private void DrawLatestRecord(NeonCanvas canvas)
        {
            canvas.Image(TexturePath.NeonRecordLatest, SongSelectionNeonLayout.LatestRecord.ArtPosition);
            canvas.Icon(NeonIcon.Cloud, SongSelectionNeonLayout.LatestRecord.Icon, Color.White);

            var cells = SongSelectionNeonLayout.LatestRecord.Cells;
            var valueAnchor = SongSelectionNeonLayout.LatestRecord.ValueAnchor(0, _captions);
            float numberWidth = _latestSize?.Size.X ?? 0f;
            float gap = _latestSizeUnit == null ? 0f : 3f;
            float unitWidth = _latestSizeUnit?.Size.X ?? 0f;
            float left = cells[0].ValueCenterX - (numberWidth + gap + unitWidth) / 2f;
            canvas.SlantedText(_latestSize, new Vector2(left, valueAnchor.Y), NeonPalette.LatestRecordSize);
            if (_latestSizeUnit != null)
            {
                canvas.SlantedText(
                    _latestSizeUnit,
                    new Vector2(
                        left + numberWidth + gap,
                        valueAnchor.Y + SongSelectionNeonLayout.LatestRecord.UnitOffsetY),
                    NeonPalette.LatestRecordUnit);
            }
            canvas.SlantedText(
                _latestAuthor, SongSelectionNeonLayout.LatestRecord.AuthorAnchor(_captions), Color.White,
                NeonAlign.Center);
            canvas.SlantedText(
                _latestDate, SongSelectionNeonLayout.LatestRecord.ValueAnchor(2, _captions), Color.White,
                NeonAlign.Center);
            if (!_captions)
                return;

            for (int i = 0; i < _latestCaptions.Length; i++)
            {
                canvas.SlantedText(
                    _latestCaptions[i], SongSelectionNeonLayout.LatestRecord.CaptionAnchor(i),
                    NeonPalette.RecordCaption, NeonAlign.Center);
            }
        }
    }
}
