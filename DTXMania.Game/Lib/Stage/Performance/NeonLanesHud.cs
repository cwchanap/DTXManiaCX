#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Layout = DTXMania.Game.Lib.UI.Layout.PerformanceNeonLayout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The two columns of the CX Neon gameplay screen (DTXCX-93). It builds a text only when
    /// that text changes, and owns the title texture; art, fonts and jacket are borrowed.
    /// </summary>
    internal sealed class NeonLanesHud : IDisposable
    {
        /// <summary>One text in its slot, fitted again only when the text changes.</summary>
        private sealed class Line
        {
            private string? _text;

            public Line(ResultTextSlot slot) => Slot = slot;

            public ResultTextSlot Slot { get; set; }
            public NeonLabel? Label { get; private set; }

            public void Set(NeonFontSet fonts, string text)
            {
                if (text == _text)
                    return;
                _text = text;
                Label = Slot.Fit(fonts, text);
            }
        }

        private static readonly Color PlainTitle = NeonPalette.Gold;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly ITexture? _jacket;
        private readonly NeonLanesContent _content;
        private readonly bool _showCombo;
        private readonly ILogger? _logger;
        private readonly GraphicsDevice? _device;
        private readonly Func<NeonLabel, Vector2, NeonGradientText?> _renderTitle;
        private readonly Action<SpriteBatch> _drawLifeBar, _drawSongBar;

        private readonly Line _player, _artist, _score, _life, _tempo, _scroll, _maxCombo, _rate, _skill;
        private readonly Line _elapsed, _total, _percent;
        private readonly Line[] _countLabels = new Line[5];
        private readonly Line[] _counts = new Line[5];
        private readonly NeonLabel? _title, _chipName, _chipLevel;
        private IReadOnlyList<(NeonLabel? Label, ResultTextSlot Slot)> _fastSlow =
            Array.Empty<(NeonLabel?, ResultTextSlot)>();

        private float _lifeShare, _songShare, _comboPen;
        private int _combo;
        private NeonGradientText? _titleText;
        private SpriteBatch? _textBatch;
        private bool _titleStale = true;
        private bool _titleFailed;

        public NeonLanesHud(
            NeonViewArt art, NeonFontSet fonts, GraphicsDevice? device, ITexture? jacket, NeonLanesContent content,
            bool showCombo, Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle, ILogger? logger)
        {
            _art = art;
            _fonts = fonts;
            _device = device;
            _jacket = jacket;
            _content = content;
            _showCombo = showCombo;
            _renderTitle = renderTitle ?? RenderGoldTitle;
            _logger = logger;
            // Made once: the bar passes are drawn every frame.
            _drawLifeBar = DrawLifeBar;
            _drawSongBar = DrawSongBar;

            var song = content.Song;
            _player = Fixed(Layout.PlayerName, song.PlayerName);
            _artist = Fixed(Layout.Artist, song.Artist);
            _title = Layout.Title.Fit(fonts, song.Title);
            if (song.HasChart)
                (_chipName, _chipLevel) = Layout.Chip(fonts, song.DifficultyName, song.Level);

            _score = new Line(Layout.Score);
            _life = new Line(Layout.LifeValue);
            _percent = new Line(Layout.LifePercent(0f));
            _tempo = new Line(Layout.TempoValue);
            _scroll = new Line(Layout.ScrollValue);
            _maxCombo = new Line(Layout.MaxComboValue);
            _rate = new Line(Layout.RateValue);
            _skill = new Line(Layout.SkillValue);
            _elapsed = new Line(Layout.ElapsedTime);
            _total = new Line(Layout.TotalTime);
            for (int i = 0; i < _counts.Length; i++)
            {
                _countLabels[i] = Fixed(Layout.CountLabel(i), Layout.CountLabels[i]);
                _counts[i] = new Line(Layout.CountNumber(i));
            }
        }

        /// <summary>The frame texts on screen; null before the first frame of a run.</summary>
        public NeonLanesFrameTexts? ShownTexts { get; private set; }

        /// <summary>The combo on screen; 0 draws nothing.</summary>
        public int ShownCombo => _combo;

        /// <summary>Takes the values of the drawn frame.</summary>
        public void Refresh(in PerformanceFrameState frame, int scrollSpeedPercent)
        {
            _lifeShare = NeonLanesContent.Share(frame.Life);
            _songShare = NeonLanesContent.Share(frame.Progress);

            int combo = _showCombo ? Math.Max(0, frame.Combo) : 0;
            if (combo != _combo)
            {
                _combo = combo;
                _comboPen = Layout.ComboPenStart(combo);
            }

            var texts = _content.Texts(frame, scrollSpeedPercent);
            if (ReferenceEquals(texts, ShownTexts))
                return;

            var previous = ShownTexts;
            ShownTexts = texts;
            _score.Set(_fonts, texts.Score);
            for (int i = 0; i < _counts.Length; i++)
                _counts[i].Set(_fonts, texts.Counts[i]);
            _life.Set(_fonts, texts.Life);
            _percent.Set(_fonts, "%");
            _percent.Slot = Layout.LifePercent(_life.Label?.Width() ?? 0f);
            _tempo.Set(_fonts, texts.Tempo);
            _scroll.Set(_fonts, texts.ScrollSpeed);
            _maxCombo.Set(_fonts, texts.MaxCombo);
            _rate.Set(_fonts, texts.Rate);
            _skill.Set(_fonts, texts.Skill);
            _elapsed.Set(_fonts, texts.Elapsed);
            _total.Set(_fonts, texts.Total);
            if (previous == null || previous.Fast != texts.Fast || previous.Slow != texts.Slow)
                _fastSlow = Layout.FastSlow(_fonts, texts.Fast, texts.Slow);
        }

        /// <summary>Forgets the run shown so far.</summary>
        public void Reset()
        {
            ShownTexts = null;
            _combo = 0;
            _lifeShare = _songShare = 0f;
        }

        /// <summary>The title texture is made again by the next <see cref="UpdateTitle"/>.</summary>
        public void InvalidateTitle() => _titleStale = true;

        /// <summary>
        /// Makes the title texture when it is still to be made; call outside draw. A failure
        /// is logged once, and the title is then written in plain colour.
        /// </summary>
        public void UpdateTitle()
        {
            if (!_titleStale)
                return;
            _titleStale = false;
            _titleText?.Dispose();
            _titleText = null;
            if (_title is not { } title)
                return;

            try
            {
                _titleText = _renderTitle(title, Layout.TitleLeft(title.Width()));
            }
            catch (Exception ex)
            {
                if (!_titleFailed)
                    _logger?.LogWarning(ex, "CX Neon gameplay title drawn plain: its texture could not be made");
                _titleFailed = true;
            }
        }

        /// <summary>The panels' shade and fixed art, into the caller's depth-sorted batch.</summary>
        public void DrawPanels(SpriteBatch batch, float depth)
        {
            DrawPanel(batch, TexturePath.NeonPlayLeftPanel, Layout.LeftPanel, depth);
            DrawPanel(batch, TexturePath.NeonPlayRightPanel, Layout.RightPanel, depth);
        }

        public void Draw(NeonCanvas canvas)
        {
            DrawPlayer(canvas);
            Write(canvas, _score);
            DrawCombo(canvas);
            for (int i = 0; i < _counts.Length; i++)
            {
                Write(canvas, _countLabels[i]);
                Write(canvas, _counts[i]);
            }
            DrawLife(canvas);
            DrawSong(canvas);
            DrawFacts(canvas);
            DrawSongTime(canvas);
        }

        public void Dispose()
        {
            _titleText?.Dispose();
            _titleText = null;
            _textBatch?.Dispose();
            _textBatch = null;
        }

        private NeonGradientText? RenderGoldTitle(NeonLabel title, Vector2 left)
        {
            if (_device == null || title.Size.X <= 0f)
                return null;

            // Half the drawn size, above and below the middle, takes the gradient.
            float inkHalf = NeonFontSet.Spec(Layout.Title.Face).Size * Layout.Title.Scale / 2f * (4f / 3f);
            _textBatch ??= new SpriteBatch(_device);
            return NeonGoldTitle.Render(
                _textBatch, Layout.Title.Face, title, left, includeGlyphInk: true, inkHalf: inkHalf);
        }

        private Line Fixed(ResultTextSlot slot, string text)
        {
            var line = new Line(slot);
            line.Set(_fonts, text);
            return line;
        }

        private void DrawPanel(SpriteBatch batch, string path, Rectangle bounds, float depth) =>
            _art[path].Draw(batch, bounds, null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, depth);

        private static void Write(NeonCanvas canvas, Line line) => Write(canvas, line.Label, line.Slot);

        private static void Write(NeonCanvas canvas, NeonLabel? label, ResultTextSlot slot)
        {
            if (slot.Slanted)
                canvas.SlantedText(label, slot.Anchor, slot.Color, slot.Align, slot.Spacing);
            else
                canvas.Text(label, slot.Anchor, slot.Color, slot.Align, slot.Spacing);
        }

        private void NeonIconArt(NeonCanvas canvas, Rectangle bounds, Rectangle source) =>
            canvas.Image(_art[TexturePath.NeonPlayIcons], bounds, source, Color.White);

        private void DrawPlayer(NeonCanvas canvas)
        {
            var (icon, name) = Layout.PlayerRow(_player.Label?.Width() ?? 0f);
            NeonIconArt(canvas, icon, Layout.PlayerIcon);
            Write(canvas, _player.Label, _player.Slot with { Anchor = name });
        }

        private void DrawCombo(NeonCanvas canvas)
        {
            if (_combo <= 0)
                return;

            var sheet = _art[TexturePath.NeonPlayCombo];
            Span<int> digits = stackalloc int[10];
            int count = 0;
            for (int rest = _combo; rest > 0; rest /= 10)
                digits[count++] = rest % 10;

            // Every glow before any digit, so a glow never covers its neighbour.
            for (int pass = 0; pass < 2; pass++)
            {
                float pen = _comboPen;
                for (int i = count - 1; i >= 0; i--)
                {
                    var cell = pass == 0 ? Layout.ComboGlowCell(digits[i]) : Layout.ComboDigitCell(digits[i]);
                    var bounds = new Rectangle(
                        (int)MathF.Round(pen) - Layout.ComboDigitPenX, Layout.ComboDigitTop, cell.Width, cell.Height);
                    canvas.Image(sheet, bounds, cell, Color.White);
                    pen += Layout.ComboAdvances[digits[i]];
                }
            }
            canvas.Image(sheet, Layout.ComboLabel, Layout.ComboLabelSource, Color.White);
        }

        private void DrawLife(NeonCanvas canvas)
        {
            canvas.Icon(NeonIcon.Skill, Layout.LifeIconBounds, Color.White);
            Write(canvas, _life);
            Write(canvas, _percent);

            Leaning(canvas, Layout.LifeSkewDegrees, Layout.LifeBar.Center.Y, _drawLifeBar);
        }

        private void DrawLifeBar(SpriteBatch batch)
        {
            var sheet = _art[TexturePath.NeonPlayBars];
            var bar = Layout.LifeBar;
            int filled = (int)MathF.Round(_lifeShare * bar.Width);
            Part(batch, sheet, bar, Layout.LifeTrack);
            FilledPart(
                batch, sheet, bar with { Width = filled }, Layout.LifeFill, Layout.LifeStripes, bar.Width,
                Layout.LifeEdge, Layout.LifeEdgePad);
        }

        private void DrawSongTime(NeonCanvas canvas)
        {
            Leaning(canvas, Layout.SongSkewDegrees, Layout.SongBar.Center.Y, _drawSongBar);
            Write(canvas, _elapsed);
            Write(canvas, _total);
        }

        private void DrawSongBar(SpriteBatch batch)
        {
            var sheet = _art[TexturePath.NeonPlayBars];
            var bar = Layout.SongBarFill;
            int filled = (int)MathF.Round(_songShare * bar.Width);
            Part(batch, sheet, Layout.SongBar, Layout.SongTrack);
            FilledPart(
                batch, sheet, bar with { Width = filled }, Layout.SongFill, Layout.SongStripes, bar.Width,
                Layout.SongEdge, Layout.SongEdgePad);
        }

        /// <summary>A pass leaning as CSS skewX does, about <paramref name="middleY"/>.</summary>
        private static void Leaning(NeonCanvas canvas, float degrees, int middleY, Action<SpriteBatch> draw)
        {
            float tangent = MathF.Tan(MathHelper.ToRadians(degrees));
            canvas.Transformed(Matrix.Identity with { M21 = tangent, M41 = -tangent * middleY }, draw);
        }

        private static void Part(SpriteBatch batch, ITexture sheet, Rectangle bounds, Rectangle source) =>
            sheet.Draw(batch, bounds, source, Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);

        /// <summary>
        /// The filled share of a bar: the fill stretched to it, the stripes cut to it, and
        /// the edge round it in three slices. Nothing at width 0.
        /// </summary>
        private static void FilledPart(
            SpriteBatch batch, ITexture sheet, Rectangle filled, Rectangle fill, Rectangle stripes, int fullWidth,
            Rectangle edge, int pad)
        {
            if (filled.Width <= 0)
                return;

            Part(batch, sheet, filled, fill);
            Part(batch, sheet, filled, stripes with { Width = filled.Width * stripes.Width / fullWidth });

            int end = pad + Layout.BarEdgeInset;
            var around = new Rectangle(
                filled.X - pad, filled.Y - pad,
                Math.Max(filled.Width, 2 * Layout.BarEdgeInset) + 2 * pad, edge.Height);
            var (left, middle, right) = NeonShapes.Slices(edge.Width, edge.Height, around, end, end);
            Slice(batch, sheet, edge, left.Source, left.Destination);
            Slice(batch, sheet, edge, middle.Source, middle.Destination);
            Slice(batch, sheet, edge, right.Source, right.Destination);
        }

        /// <summary>One slice of the cell <paramref name="cell"/>; its source is relative to it.</summary>
        private static void Slice(
            SpriteBatch batch, ITexture sheet, Rectangle cell, Rectangle source, Rectangle bounds)
        {
            source.Offset(cell.Location);
            Part(batch, sheet, bounds, source);
        }

        private void DrawSong(NeonCanvas canvas)
        {
            if (_jacket != null)
            {
                canvas.Turned(
                    _jacket, Layout.JacketCentre, new Point(Layout.JacketSize),
                    NeonShapes.CoverSource(_jacket.Width, _jacket.Height, Layout.JacketSize, Layout.JacketSize),
                    Layout.JacketDegrees, Color.White);
            }
            else
            {
                canvas.Turned(
                    _art.White, Layout.JacketCentre, new Point(Layout.JacketSize), new Rectangle(0, 0, 1, 1),
                    Layout.JacketDegrees, NeonPalette.Placeholder);
            }
            canvas.Image(TexturePath.NeonPlayJacketFrame, Layout.JacketFrame);

            if (_title is { } title)
            {
                float width = title.Width();
                if (_titleText != null)
                {
                    canvas.Gradient(_titleText, Layout.Title.Anchor, Layout.TitleDegrees);
                }
                else
                {
                    // TurnedText turns about the middle of the text's left end; put that where
                    // the turn about the title's middle would.
                    float radians = MathHelper.ToRadians(Layout.TitleDegrees);
                    var left = Layout.Title.Anchor
                        - new Vector2(MathF.Cos(radians), MathF.Sin(radians)) * (width / 2f);
                    canvas.TurnedText(title, left, Layout.TitleDegrees, PlainTitle);
                }
                canvas.Image(TexturePath.NeonTitleSwoosh, Layout.TitleSwoosh(width));
            }
            Write(canvas, _artist);

            if (_content.Song.HasChart)
            {
                const int slice = SongTransitionNeonLayout.Badge.ArtSlice;
                canvas.Sliced(
                    TexturePath.NeonTransitionChip, Layout.ChipArtBounds, slice, slice,
                    tint: NeonPalette.Tier(_content.Song.Tier));
                canvas.Sliced(TexturePath.NeonTransitionChipShade, Layout.ChipArtBounds, slice, slice);
                Write(canvas, _chipName, Layout.ChipName);
                Write(canvas, _chipLevel, Layout.ChipLevel);
            }
        }

        private void DrawFacts(NeonCanvas canvas)
        {
            canvas.Icon(NeonIcon.Tempo, Layout.TempoIconBounds, Color.White);
            Write(canvas, _tempo);
            Write(canvas, _scroll);

            canvas.Icon(NeonIcon.Combo, Layout.MaxComboIconBounds, Color.White);
            Write(canvas, _maxCombo);
            NeonIconArt(canvas, Layout.FastSlowIconBounds, Layout.FastSlowIcon);
            for (int i = 0; i < _fastSlow.Count; i++)
                Write(canvas, _fastSlow[i].Label, _fastSlow[i].Slot);
            NeonIconArt(canvas, Layout.RateIconBounds, Layout.AchievementIcon);
            Write(canvas, _rate);
            canvas.Icon(NeonIcon.Skill, Layout.SkillIconBounds, Color.White);
            Write(canvas, _skill);
        }
    }
}
