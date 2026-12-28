#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PerformanceNeonLayout = DTXMania.Game.Lib.UI.Layout.PerformanceNeonLayout;
using Layout = DTXMania.Game.Lib.UI.Layout.TabNeonLayout;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Everything around the strip of the CX Neon Tab screen (DTXCX-102): header, status line,
    /// combo, waveform and the bottom row with the five counts. It builds a text only when that
    /// text changes, and owns the title texture; art, fonts and jacket are borrowed.
    /// </summary>
    internal sealed class NeonTabHud : IDisposable
    {
        private const int Facts = 4;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly ITexture? _jacket;
        private readonly NeonPlayContent _content;
        private readonly bool _showCombo;

        private readonly NeonPlayTitle _title;
        private readonly NeonDifficultyChip? _chip;
        private readonly NeonTextLine _artist, _score, _tempo, _scroll, _life, _percent, _measure;
        private NeonTextLine _measures;
        private readonly NeonTextLine _elapsed, _total, _maxCombo, _rate, _skill;
        private readonly NeonTextLine[] _countNames = new NeonTextLine[5];
        private readonly NeonTextLine[] _counts = new NeonTextLine[5];
        private IReadOnlyList<(NeonLabel? Label, NeonTextSlot Slot)> _fastSlow =
            Array.Empty<(NeonLabel?, NeonTextSlot)>();

        private IReadOnlyList<(int Digit, int X)> _comboDigits = Array.Empty<(int, int)>();
        private IReadOnlyList<(Rectangle Source, Rectangle Bounds, Color Color)> _wave;
        private float _lifeShare, _songShare;

        /// <param name="jacket">The picture in the record; null leaves a plain square.</param>
        public NeonTabHud(
            NeonViewArt art, NeonFontSet fonts, GraphicsDevice? device, ITexture? jacket, NeonPlayContent content,
            bool showCombo, Func<NeonLabel, Vector2, NeonGradientText?>? renderTitle, ILogger? logger)
        {
            _art = art;
            _fonts = fonts;
            _jacket = jacket;
            _content = content;
            _showCombo = showCombo;
            _wave = Layout.WaveSlices(0f);

            var song = content.Song;
            _title = new NeonPlayTitle(
                fonts, Layout.Title, song.Title, Layout.TitleDegrees, Layout.TitleLook, device, renderTitle, logger);
            _artist = new NeonTextLine(fonts, Layout.Artist, song.Artist.ToUpperInvariant());
            if (song.HasChart)
            {
                var chip = Layout.Chip(fonts, song.DifficultyName, song.Level);
                _chip = new NeonDifficultyChip(chip.Art, song.Tier, chip.Name, chip.NameSlot, chip.Level, chip.LevelSlot);
            }

            _score = new NeonTextLine(fonts, Layout.Score);
            _tempo = new NeonTextLine(fonts, Layout.TempoValue);
            _scroll = new NeonTextLine(fonts, Layout.ScrollValue);
            _life = new NeonTextLine(fonts, Layout.LifeValue);
            _percent = new NeonTextLine(fonts, Layout.LifePercent(0f), "%");
            _measure = new NeonTextLine(fonts, Layout.MeasureNow);
            _measures = new NeonTextLine(fonts, Layout.MeasureTotal(0f));
            _elapsed = new NeonTextLine(fonts, Layout.ElapsedTime);
            _total = new NeonTextLine(fonts, Layout.TotalTime);
            _maxCombo = new NeonTextLine(fonts, Layout.FactValue(0));
            _rate = new NeonTextLine(fonts, Layout.FactValue(2));
            _skill = new NeonTextLine(fonts, Layout.FactValue(3));
            for (int i = 0; i < _counts.Length; i++)
            {
                _countNames[i] = new NeonTextLine(
                    fonts, Layout.CountName(i), PerformanceNeonLayout.CountLabels[i]);
                _counts[i] = new NeonTextLine(fonts, Layout.CountNumber(i));
            }
        }

        /// <summary>The frame texts on screen; null before the first frame of a run.</summary>
        public NeonPlayFrameTexts? ShownTexts { get; private set; }

        /// <summary>The combo on screen; 0 draws nothing.</summary>
        public int ShownCombo { get; private set; }

        /// <summary>How many pixels of the waveform are played.</summary>
        public int PlayedWaveWidth { get; private set; }

        /// <summary>Takes the values of the drawn frame.</summary>
        public void Refresh(in PerformanceFrameState frame, int scrollSpeedPercent)
        {
            _lifeShare = NeonPlayContent.Share(frame.Life);
            _songShare = NeonPlayContent.Share(frame.Progress);
            int played = Layout.WavePlayedWidth(_songShare);
            if (played != PlayedWaveWidth)
            {
                PlayedWaveWidth = played;
                _wave = Layout.WaveSlices(_songShare);
            }

            int combo = _showCombo ? Math.Max(0, frame.Combo) : 0;
            if (combo != ShownCombo)
            {
                ShownCombo = combo;
                _comboDigits = Layout.ComboDigits(combo);
            }

            var texts = _content.Texts(frame, scrollSpeedPercent);
            if (ReferenceEquals(texts, ShownTexts))
                return;

            var previous = ShownTexts;
            ShownTexts = texts;
            _score.Set(texts.Score);
            _tempo.Set(texts.Tempo);
            _scroll.Set(Layout.ScrollText(texts.ScrollSpeed));
            _life.Set(texts.Life);
            _percent.Slot = Layout.LifePercent(_life.Label?.Width() ?? 0f);
            if (previous == null || previous.Measure != texts.Measure || previous.TotalMeasures != texts.TotalMeasures)
            {
                _measure.Set(texts.Measure);
                // Its room depends on the number before it, so it is fitted again with it.
                _measures = new NeonTextLine(
                    _fonts, Layout.MeasureTotal(_measure.Label?.Width() ?? 0f),
                    texts.TotalMeasures.Length > 0 ? "/ " + texts.TotalMeasures : string.Empty);
            }
            _elapsed.Set(texts.Elapsed);
            _total.Set(texts.Total);
            for (int i = 0; i < _counts.Length; i++)
                _counts[i].Set(texts.Counts[i]);
            _maxCombo.Set(texts.MaxCombo);
            if (previous == null || previous.Fast != texts.Fast || previous.Slow != texts.Slow)
                _fastSlow = Layout.FastSlow(_fonts, texts.Fast, texts.Slow);
            _rate.Set(texts.Rate);
            _skill.Set(texts.Skill);
        }

        /// <summary>The title texture is made again by the next <see cref="UpdateTitle"/>.</summary>
        public void InvalidateTitle() => _title.Invalidate();

        /// <summary>Makes the title texture when it is still to be made; call outside draw.</summary>
        public void UpdateTitle() => _title.Update();

        /// <param name="ring">The combo ring at a hundred, or null.</param>
        public void Draw(NeonCanvas canvas, (ITexture Picture, Rectangle Bounds, Color Color)? ring)
        {
            DrawHeader(canvas);
            DrawCombo(canvas, ring);
            DrawStatus(canvas);
            DrawWave(canvas);
            DrawBottomRow(canvas);
        }

        public void Dispose() => _title.Dispose();

        private void Part(NeonCanvas canvas, Point place, Rectangle source, Color? color = null) => canvas.Image(
            _art[TexturePath.NeonPlayTabParts], new Rectangle(place, source.Size), source, color ?? Color.White);

        private void DrawHeader(NeonCanvas canvas)
        {
            var size = new Point(Layout.JacketSize);
            if (_jacket != null)
            {
                canvas.Turned(
                    _jacket, Layout.JacketCentre, size,
                    NeonShapes.CoverSource(_jacket.Width, _jacket.Height, size.X, size.Y),
                    Layout.JacketDegrees, Color.White);
            }
            else
            {
                canvas.Turned(
                    _art.White, Layout.JacketCentre, size, new Rectangle(0, 0, 1, 1), Layout.JacketDegrees,
                    NeonPalette.Placeholder);
            }
            canvas.Image(TexturePath.NeonPlayTabRecord, Layout.Record);

            if (_title.Width > 0f)
            {
                var (centre, lineSize) = Layout.Underline(_title.Width);
                canvas.Turned(
                    _art[TexturePath.NeonPlayTabParts], centre, lineSize, Layout.UnderlinePart, Layout.TitleDegrees,
                    Color.White);
            }
            _title.Draw(canvas);
            _artist.Draw(canvas);

            canvas.Text(_score.Label, Layout.ScoreShadow);
            _score.Draw(canvas);
            _chip?.Draw(canvas);
            canvas.Icon(NeonIcon.Tempo, Layout.TempoIcon, Color.White);
            _tempo.Draw(canvas);
            canvas.Fill(Layout.HeaderRule, Layout.HeaderRuleColor);
            _scroll.Draw(canvas);
        }

        private void DrawCombo(NeonCanvas canvas, (ITexture Picture, Rectangle Bounds, Color Color)? ring)
        {
            if (ShownCombo <= 0)
                return;

            if (ring is { } circle)
                canvas.Image(circle.Picture, circle.Bounds, null, circle.Color);
            var sheet = _art[TexturePath.NeonPlayTabCombo];
            // Every glow before any digit, so a glow never covers its neighbour.
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var (digit, x) in _comboDigits)
                {
                    var cell = pass == 0 ? Layout.ComboGlowCell(digit) : Layout.ComboDigitCell(digit);
                    canvas.Image(sheet, new Rectangle(new Point(x, Layout.ComboTop), cell.Size), cell, Color.White);
                }
            }
            canvas.Image(sheet, Layout.ComboLabel(ShownCombo), Layout.ComboLabelSource, Color.White);
        }

        private void DrawStatus(NeonCanvas canvas)
        {
            Part(canvas, Layout.Heart, Layout.HeartPart);
            Part(canvas, Layout.Life, Layout.LifeUnlitPart);
            int lit = Layout.LifeLitWidth(_lifeShare);
            if (lit > 0)
                Part(canvas, Layout.Life, Layout.LifeLitPart with { Width = lit });
            _life.Draw(canvas);
            _percent.Draw(canvas);

            if (_measure.Label == null)
                return;
            canvas.Icon(NeonIcon.Notes, Layout.NoteIcon, Color.White);
            _measure.Draw(canvas);
            _measures.Draw(canvas);
        }

        private void DrawWave(NeonCanvas canvas)
        {
            var parts = _art[TexturePath.NeonPlayTabParts];
            foreach (var (source, bounds, color) in _wave)
                canvas.Image(parts, bounds, source, color);
            canvas.Image(parts, Layout.Playhead(_songShare), Layout.PlayheadPart, Color.White);
            _elapsed.Draw(canvas);
            _total.Draw(canvas);
        }

        private void DrawBottomRow(NeonCanvas canvas)
        {
            for (int i = 0; i < _counts.Length; i++)
            {
                Part(canvas, Layout.Accent(i).Location, Layout.AccentSource(i));
                _countNames[i].Draw(canvas);
                _counts[i].Draw(canvas);
            }
            Part(canvas, Layout.Divider, Layout.DividerPart);

            var lines = _art[TexturePath.NeonPlayIcons];
            for (int fact = 0; fact < Facts; fact++)
            {
                var bounds = Layout.FactIcon(fact);
                if (fact is 0 or 3)
                    canvas.Icon(fact == 0 ? NeonIcon.Combo : NeonIcon.Skill, bounds, Color.White);
                else
                {
                    canvas.Image(
                        lines, bounds,
                        fact == 1
                            ? PerformanceNeonLayout.FastSlowIcon
                            : PerformanceNeonLayout.AchievementIcon,
                        Color.White);
                }
            }
            _maxCombo.Draw(canvas);
            for (int i = 0; i < _fastSlow.Count; i++)
                canvas.Text(_fastSlow[i].Label, _fastSlow[i].Slot);
            _rate.Draw(canvas);
            _skill.Draw(canvas);
        }
    }
}
