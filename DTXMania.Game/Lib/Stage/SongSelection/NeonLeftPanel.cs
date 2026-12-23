using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// The left side of the Neon song select (HPA-1107): jacket, title, facts, note graph,
    /// difficulty cards and record of one <see cref="NeonSongSelectContent"/>.
    /// </summary>
    internal sealed class NeonLeftPanel : IDisposable
    {
        private static readonly (string Normal, string Selected)[] CardArt =
        {
            (TexturePath.NeonCardBasic, TexturePath.NeonCardBasicSelected),
            (TexturePath.NeonCardAdvanced, TexturePath.NeonCardAdvancedSelected),
            (TexturePath.NeonCardExtreme, TexturePath.NeonCardExtremeSelected),
            (TexturePath.NeonCardMaster, TexturePath.NeonCardMasterSelected),
            (TexturePath.NeonCardEncore, TexturePath.NeonCardEncoreSelected)
        };

        /// <summary>The mockup letter-spaces the featured artist.</summary>
        private const float ArtistSpacing = 1.5f;

        private static readonly Color[] RecordColors =
        {
            NeonPalette.BestScore, NeonPalette.Skill, NeonPalette.Combo, NeonPalette.Clears
        };

        private sealed record Card(
            Rectangle Bounds, bool Selected, bool Single, int Tier, NeonCardText Text,
            NeonLabel? Name, NeonLabel? Rate, bool Unplayed, NeonGradientText? Level);

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly PreviewImagePanel _preview;
        private readonly GraphicsDevice _device;
        private readonly List<Card> _cards = new();
        private readonly List<IReadOnlyList<(Rectangle Bounds, Color Color)>> _bars = new();

        private NeonSongSelectContent _content = new();
        private IReadOnlyList<Rectangle> _gridLines = Array.Empty<Rectangle>();
        private SpriteBatch? _textBatch;
        private bool _captions;
        private string? _playSpeed;
        private bool _stale;

        private NeonLabel? _title;
        private NeonGradientText? _titleText;
        private NeonLabel? _subtitle;
        private NeonLabel?[] _facts = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _factCaptions = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _record = Array.Empty<NeonLabel?>();
        private NeonLabel?[] _recordCaptions = Array.Empty<NeonLabel?>();
        private NeonLabel? _graphTitle;
        private NeonLabel? _heading;
        private NeonLabel? _speed;

        public NeonLeftPanel(
            NeonViewArt art, NeonFontSet fonts, PreviewImagePanel preview, GraphicsDevice graphicsDevice)
        {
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
            if (_content.Kind == NeonContentKind.None)
                return;

            BuildTitle();
            if (_content.Kind != NeonContentKind.Song)
                return;

            BuildFacts();
            BuildGraph();
            _heading = _fonts.Label(NeonFace.Black12, "DRUM DIFFICULTY");
            _speed = _playSpeed == null ? null : _fonts.Label(NeonFace.Black12, _playSpeed);
            BuildCards();
            BuildRecord();
        }

        private void BuildTitle()
        {
            var (title, subtitle) = _content.Kind switch
            {
                NeonContentKind.Folder =>
                    (SongBarRenderer.GetBoxDisplayTitle(_content.Title), _content.FolderSummary),
                NeonContentKind.Back => (SongBarRenderer.BackBoxDisplayText, ""),
                NeonContentKind.Random => (SongBarRenderer.RandomDisplayText, ""),
                _ => (_content.Title, _content.Artist)
            };

            // The fit does not know of the letter spacing, so its room is taken off first.
            const int artistRoom = SongSelectionNeonLayout.Featured.ArtistMaxWidth;
            _subtitle = _fonts.Label(
                NeonFace.Medium13, subtitle,
                Math.Max(artistRoom / 2, artistRoom - (int)(ArtistSpacing * subtitle.Length)));
            _title = _fonts.Label(
                NeonFace.Marker37, title,
                _content.Kind == NeonContentKind.Song
                    ? SongSelectionNeonLayout.Featured.TitleMaxWidth
                    : SongSelectionNeonLayout.Featured.PlainTitleMaxWidth);
            if (_title is not { } label || label.Size.X <= 0)
                return;

            var anchor = SongSelectionNeonLayout.Featured.TitleLeft;
            float inkHalf = NeonFontSet.Spec(NeonFace.Marker37).Size * 0.5f;
            var glow = NeonPalette.TitleEdge * 0.07f;
            _titleText = NeonGradientText.Render(
                TextBatch(), new[] { (label, label.TopLeft(anchor)) }, anchor.Y - inkHalf, anchor.Y + inkHalf,
                NeonPalette.TitleStops,
                new (Vector2, Color)[]
                {
                    (new(-4f, 0f), glow), (new(4f, 0f), glow), (new(0f, -4f), glow), (new(0f, 6f), glow),
                    (new(-3f, -3f), glow), (new(3f, -3f), glow), (new(-3f, 5f), glow), (new(3f, 5f), glow),
                    (new(0f, 4f), NeonPalette.TitleDrop), (new(-1f, 5f), NeonPalette.TitleDrop),
                    (new(-1f, 2f), NeonPalette.TitleEdge)
                });
        }

        private void BuildFacts()
        {
            var face = _captions ? NeonFace.Oxanium15 : NeonFace.Oxanium18;
            _facts = new[] { _content.Bpm, _content.Duration, _content.Notes }
                .Select(value => _fonts.Label(face, value))
                .ToArray();
            _factCaptions = SongSelectionNeonLayout.Facts.Cells
                .Select(cell => _fonts.Label(NeonFace.Caps10, cell.Caption))
                .ToArray();
        }

        private void BuildGraph()
        {
            _graphTitle = _fonts.Label(NeonFace.Caps10, "NOTES BY LANE");
            _gridLines = SongSelectionNeonLayout.Graph.GridLines(_captions);
            foreach (var bar in SongSelectionNeonLayout.Graph.Bars(_content.LaneCounts, _captions))
                _bars.Add(NeonShapes.BarStrips(bar.Bounds, bar.Color));
        }

        private void BuildCards()
        {
            var charts = _content.Cards;
            bool single = charts.Count == 1;
            bool five = charts.Count == 5;
            // A lone card is always the whole strip.
            var bounds = SongSelectionNeonLayout.Cards.Resolve(charts.Count, single ? 0 : _content.SelectedCard);

            for (int i = 0; i < charts.Count; i++)
            {
                var chart = charts[i];
                bool selected = single || i == _content.SelectedCard;
                var wholeFace = selected
                    ? five ? NeonFace.Oxanium38 : NeonFace.Oxanium47
                    : five ? NeonFace.Oxanium33 : NeonFace.Oxanium38;
                var decimalsFace = selected
                    ? five ? NeonFace.Oxanium31 : NeonFace.Oxanium38
                    : five ? NeonFace.Oxanium26 : NeonFace.Oxanium31;
                var nameFace = single
                    ? NeonFace.Bold18
                    : selected
                        ? five ? NeonFace.Black12 : NeonFace.Black17
                        : five ? NeonFace.Bold12 : NeonFace.Bold15;

                var (wholeText, decimalsText) = NeonShapes.SplitLevel(chart.Level);
                var whole = _fonts.Label(wholeFace, wholeText);
                var decimals = _fonts.Label(decimalsFace, decimalsText);
                var rate = _fonts.Label(selected ? NeonFace.Bold15 : NeonFace.Bold13, chart.Rate);
                float levelWidth = (whole?.Size.X ?? 0f) + (decimals?.Size.X ?? 0f);

                var text = SongSelectionNeonLayout.Cards.Text(bounds[i], selected);
                var name = _fonts.Label(
                    nameFace, chart.Name,
                    single ? SongSelectionNeonLayout.Cards.SingleNameMaxWidth : (int)text.NameMaxWidth);
                if (single)
                {
                    text = SongSelectionNeonLayout.Cards.SingleText(
                        bounds[i], name?.Size.X ?? 0f, levelWidth, rate?.Size.X ?? 0f);
                }

                _cards.Add(new Card(
                    bounds[i], selected, single, chart.Tier, text, name, rate, !chart.Rate.EndsWith('%'),
                    LevelTexture(whole, decimals, wholeFace, text, selected, chart.Tier)));
            }
        }

        private NeonGradientText? LevelTexture(
            NeonLabel? whole, NeonLabel? decimals, NeonFace wholeFace, NeonCardText text, bool selected, int tier)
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

            var color = NeonPalette.Tier(tier);
            var stops = selected
                ? new[] { (0.45f, Color.White), (0.55f, NeonPalette.SelectedLevelBand), (1f, Color.White) }
                : new[]
                {
                    (0.3f, Color.White),
                    (0.55f, NeonPalette.Mix(color, Color.White, 0.28f)),
                    (1f, NeonPalette.Mix(color, Color.White, 0.72f))
                };
            var glow = selected ? NeonPalette.SelectedLevelGlow * 0.35f : color * 0.1f;
            var shadow = selected
                ? (new Vector2(1f, 3f), NeonPalette.SelectedLevelShadow)
                : (new Vector2(1f, 2f), NeonPalette.LevelShadow);

            float inkHalf = NeonFontSet.Spec(wholeFace).Size * 0.46f;
            return NeonGradientText.Render(
                TextBatch(), parts, text.LevelCenter.Y - inkHalf, text.LevelCenter.Y + inkHalf, stops,
                new[]
                {
                    (new Vector2(-2f, 0f), glow), (new Vector2(3f, 1f), glow),
                    (new Vector2(0f, -2f), glow), (new Vector2(0f, 4f), glow), shadow
                });
        }

        private void BuildRecord()
        {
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

        private SpriteBatch TextBatch() => _textBatch ??= new SpriteBatch(_device);

        public void Draw(NeonCanvas canvas)
        {
            if (_content.Kind == NeonContentKind.None)
                return;

            DrawJacket(canvas);
            DrawTitle(canvas);
            if (_content.Kind != NeonContentKind.Song)
            {
                canvas.Text(_subtitle, SongSelectionNeonLayout.Featured.FolderSummaryLeft, NeonPalette.Artist);
                return;
            }

            foreach (var bar in SongSelectionNeonLayout.Featured.EqualizerBars)
                canvas.Fill(bar, NeonPalette.Gold);
            canvas.Text(
                _subtitle, SongSelectionNeonLayout.Featured.ArtistLeft, NeonPalette.Artist,
                spacing: ArtistSpacing);

            DrawFacts(canvas);
            DrawGraph(canvas);
            DrawHeading(canvas);
            DrawCards(canvas);
            DrawRecord(canvas);
        }

        private void DrawJacket(NeonCanvas canvas)
        {
            // A song's jacket arrives after the list has rested; other rows use the default.
            var jacket = _content.Kind == NeonContentKind.Song ? _preview.ShownPreview : _preview.DefaultPreview;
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
            var ribbon = new Rectangle(box.X + 4, box.Y + 2, box.Width - 9, box.Height - 4);
            var glow = ribbon;
            glow.Inflate(2, 2);
            canvas.Ribbon(glow, NeonPalette.Bookmark * 0.12f);
            canvas.Ribbon(ribbon, NeonPalette.Bookmark);
        }

        private void DrawFacts(NeonCanvas canvas)
        {
            canvas.Image(TexturePath.NeonFacts, SongSelectionNeonLayout.Facts.ArtPosition);
            for (int i = 0; i < _facts.Length; i++)
            {
                var (icon, textLeft) = SongSelectionNeonLayout.CenterIconText(
                    SongSelectionNeonLayout.Facts.ValueCenter(i, _captions),
                    SongSelectionNeonLayout.Facts.IconSize(_captions), _facts[i]?.Size.X ?? 0f);
                canvas.Icon(SongSelectionNeonLayout.Facts.Cells[i].Icon, icon, Color.White);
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

        private void DrawHeading(NeonCanvas canvas)
        {
            var icon = SongSelectionNeonLayout.DifficultyHeading.Icon;
            canvas.Icon(NeonIcon.Drums, icon, Color.White);
            float contentRight = icon.Right;
            float captionWidth = _heading?.Size.X ?? 0f;

            if (_captions)
            {
                var left = SongSelectionNeonLayout.DifficultyHeading.CaptionLeft;
                canvas.SlantedText(_heading, left + new Vector2(-1f, 2f), NeonPalette.HeadingShadow);
                canvas.SlantedText(_heading, left, Color.White);
                contentRight = left.X + captionWidth;
            }
            if (_speed is { } speed)
            {
                var left = SongSelectionNeonLayout.DifficultyHeading.PlaySpeedLeft(_captions, captionWidth);
                canvas.SlantedText(speed, left, NeonPalette.PlaySpeed);
                contentRight = left.X + speed.Size.X;
            }

            canvas.Sliced(
                TexturePath.NeonDivider, SongSelectionNeonLayout.DifficultyHeading.Divider(contentRight), 16, 69);
        }

        private void DrawCards(NeonCanvas canvas)
        {
            // The raised card goes last, over its neighbours' glow.
            foreach (var card in _cards)
            {
                if (!card.Selected)
                    DrawCard(canvas, card);
            }
            foreach (var card in _cards)
            {
                if (card.Selected)
                    DrawCard(canvas, card);
            }
        }

        private void DrawCard(NeonCanvas canvas, Card card)
        {
            var art = CardArt[Math.Clamp(card.Tier, 0, CardArt.Length - 1)];
            var bounds = SongSelectionNeonLayout.Cards.ArtBounds(card.Bounds, card.Selected);
            int slice = card.Selected ? 48 : 32;
            canvas.Sliced(card.Selected ? art.Selected : art.Normal, bounds, slice, slice);
            // A lone card has its own interior over the raised card's rim.
            if (card.Single)
                canvas.Image(TexturePath.NeonCardSingle, bounds);
            if (card.Selected)
                canvas.Image(TexturePath.NeonCardPointer, SongSelectionNeonLayout.Cards.PointerBounds(card.Bounds));

            // Dark letters on the raised card's bright head, tinted ones otherwise.
            var tier = NeonPalette.Tier(card.Tier);
            var nameCenter = card.Text.NameCenter;
            if (card.Selected && !card.Single)
            {
                canvas.SlantedText(
                    card.Name, nameCenter + new Vector2(0f, 1f), NeonPalette.SelectedCardNameShadow,
                    NeonAlign.Center);
                canvas.SlantedText(card.Name, nameCenter, NeonPalette.SelectedCardName, NeonAlign.Center);
            }
            else
            {
                canvas.SlantedText(
                    card.Name, nameCenter,
                    card.Single ? Color.White : NeonPalette.Mix(tier, Color.White, 0.79f), NeonAlign.Center);
            }

            canvas.SlantedGradient(card.Level, card.Text.LevelCenter.Y);

            var rateColor = card.Selected ? Color.White : card.Unplayed ? NeonPalette.CardDash : NeonPalette.CardRate;
            canvas.SlantedText(card.Rate, card.Text.RateCenter, rateColor, NeonAlign.Center);
        }

        private void DrawRecord(NeonCanvas canvas)
        {
            if (_content.Record is not { } record)
                return;

            canvas.Image(TexturePath.NeonRecord, SongSelectionNeonLayout.Record.ArtPosition);
            canvas.Image(record.BadgePath, SongSelectionNeonLayout.Record.Badge);
            for (int i = 0; i < _record.Length; i++)
            {
                var (icon, textLeft) = SongSelectionNeonLayout.CenterIconText(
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
    }
}
