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
        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly ITexture? _jacket;
        private readonly NeonPlayContent _content;
        private readonly bool _showCombo;
        private readonly Action<SpriteBatch> _drawLifeBar, _drawSongBar;

        private readonly NeonTextLine _player, _artist, _score, _life, _tempo, _scroll, _maxCombo, _rate, _skill;
        private readonly NeonTextLine _elapsed, _total, _percent;
        private readonly NeonTextLine[] _countLabels = new NeonTextLine[5];
        private readonly NeonTextLine[] _counts = new NeonTextLine[5];
        private readonly NeonPlayTitle _title;
        private readonly NeonDifficultyChip? _chip;
        private IReadOnlyList<(NeonLabel? Label, NeonTextSlot Slot)> _fastSlow =
            Array.Empty<(NeonLabel?, NeonTextSlot)>();

        private float _lifeShare, _songShare, _comboPen;
        private int _combo;

        public NeonLanesHud(
            NeonViewArt art, NeonFontSet fonts, GraphicsDevice? device, ITexture? jacket, NeonPlayContent content,
            bool showCombo, Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle, ILogger? logger)
        {
            _art = art;
            _fonts = fonts;
            _jacket = jacket;
            _content = content;
            _showCombo = showCombo;
            // Made once: the bar passes are drawn every frame.
            _drawLifeBar = DrawLifeBar;
            _drawSongBar = DrawSongBar;

            var song = content.Song;
            _player = new NeonTextLine(fonts, Layout.PlayerName, song.PlayerName);
            _artist = new NeonTextLine(fonts, Layout.Artist, song.Artist);
            // Half the drawn size, above and below the middle, takes the gradient.
            float inkHalf = NeonFontSet.Spec(Layout.Title.Face).Size * Layout.Title.Scale / 2f * (4f / 3f);
            _title = new NeonPlayTitle(
                fonts, Layout.Title, song.Title, Layout.TitleDegrees, NeonGoldTitle.Gold(inkHalf),
                device, renderTitle, logger);
            if (song.HasChart)
            {
                var (name, level) = Layout.Chip(fonts, song.DifficultyName, song.Level);
                _chip = new NeonDifficultyChip(
                    Layout.ChipArtBounds, song.Tier, name, Layout.ChipName, level, Layout.ChipLevel);
            }

            _score = new NeonTextLine(fonts, Layout.Score);
            _life = new NeonTextLine(fonts, Layout.LifeValue);
            _percent = new NeonTextLine(fonts, Layout.LifePercent(0f));
            _tempo = new NeonTextLine(fonts, Layout.TempoValue);
            _scroll = new NeonTextLine(fonts, Layout.ScrollValue);
            _maxCombo = new NeonTextLine(fonts, Layout.MaxComboValue);
            _rate = new NeonTextLine(fonts, Layout.RateValue);
            _skill = new NeonTextLine(fonts, Layout.SkillValue);
            _elapsed = new NeonTextLine(fonts, Layout.ElapsedTime);
            _total = new NeonTextLine(fonts, Layout.TotalTime);
            for (int i = 0; i < _counts.Length; i++)
            {
                _countLabels[i] = new NeonTextLine(fonts, Layout.CountLabel(i), Layout.CountLabels[i]);
                _counts[i] = new NeonTextLine(fonts, Layout.CountNumber(i));
            }
        }

        /// <summary>The frame texts on screen; null before the first frame of a run.</summary>
        public NeonPlayFrameTexts? ShownTexts { get; private set; }

        /// <summary>The combo on screen; 0 draws nothing.</summary>
        public int ShownCombo => _combo;

        /// <summary>Takes the values of the drawn frame.</summary>
        public void Refresh(in PerformanceFrameState frame, int scrollSpeedPercent)
        {
            _lifeShare = NeonPlayContent.Share(frame.Life);
            _songShare = NeonPlayContent.Share(frame.Progress);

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
            _score.Set(texts.Score);
            for (int i = 0; i < _counts.Length; i++)
                _counts[i].Set(texts.Counts[i]);
            _life.Set(texts.Life);
            _percent.Set("%");
            _percent.Slot = Layout.LifePercent(_life.Label?.Width() ?? 0f);
            _tempo.Set(texts.Tempo);
            _scroll.Set(texts.ScrollSpeed);
            _maxCombo.Set(texts.MaxCombo);
            _rate.Set(texts.Rate);
            _skill.Set(texts.Skill);
            _elapsed.Set(texts.Elapsed);
            _total.Set(texts.Total);
            if (previous == null || previous.Fast != texts.Fast || previous.Slow != texts.Slow)
                _fastSlow = Layout.FastSlow(_fonts, texts.Fast, texts.Slow);
        }

        /// <summary>The title texture is made again by the next <see cref="UpdateTitle"/>.</summary>
        public void InvalidateTitle() => _title.Invalidate();

        /// <summary>Makes the title texture when it is still to be made; call outside draw.</summary>
        public void UpdateTitle() => _title.Update();

        /// <summary>The panels' shade and fixed art, into the caller's depth-sorted batch.</summary>
        public void DrawPanels(SpriteBatch batch, float depth)
        {
            DrawPanel(batch, TexturePath.NeonPlayLeftPanel, Layout.LeftPanel, depth);
            DrawPanel(batch, TexturePath.NeonPlayRightPanel, Layout.RightPanel, depth);
        }

        public void Draw(NeonCanvas canvas)
        {
            DrawPlayer(canvas);
            _score.Draw(canvas);
            DrawCombo(canvas);
            for (int i = 0; i < _counts.Length; i++)
            {
                _countLabels[i].Draw(canvas);
                _counts[i].Draw(canvas);
            }
            DrawLife(canvas);
            DrawSong(canvas);
            DrawFacts(canvas);
            DrawSongTime(canvas);
        }

        public void Dispose() => _title.Dispose();

        private void DrawPanel(SpriteBatch batch, string path, Rectangle bounds, float depth) =>
            _art[path].Draw(batch, bounds, null, Color.White, 0f, Vector2.Zero, SpriteEffects.None, depth);

        private void NeonIconArt(NeonCanvas canvas, Rectangle bounds, Rectangle source) =>
            canvas.Image(_art[TexturePath.NeonPlayIcons], bounds, source, Color.White);

        private void DrawPlayer(NeonCanvas canvas)
        {
            var (icon, name) = Layout.PlayerRow(_player.Label?.Width() ?? 0f);
            NeonIconArt(canvas, icon, Layout.PlayerIcon);
            canvas.Text(_player.Label, _player.Slot with { Anchor = name });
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
            _life.Draw(canvas);
            _percent.Draw(canvas);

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
            _elapsed.Draw(canvas);
            _total.Draw(canvas);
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

            _title.Draw(canvas);
            if (_title.Width > 0f)
                canvas.Image(TexturePath.NeonTitleSwoosh, Layout.TitleSwoosh(_title.Width));
            _artist.Draw(canvas);

            _chip?.Draw(canvas);
        }

        private void DrawFacts(NeonCanvas canvas)
        {
            canvas.Icon(NeonIcon.Tempo, Layout.TempoIconBounds, Color.White);
            _tempo.Draw(canvas);
            _scroll.Draw(canvas);

            canvas.Icon(NeonIcon.Combo, Layout.MaxComboIconBounds, Color.White);
            _maxCombo.Draw(canvas);
            NeonIconArt(canvas, Layout.FastSlowIconBounds, Layout.FastSlowIcon);
            for (int i = 0; i < _fastSlow.Count; i++)
                canvas.Text(_fastSlow[i].Label, _fastSlow[i].Slot);
            NeonIconArt(canvas, Layout.RateIconBounds, Layout.AchievementIcon);
            _rate.Draw(canvas);
            canvas.Icon(NeonIcon.Skill, Layout.SkillIconBounds, Color.White);
            _skill.Draw(canvas);
        }
    }
}
