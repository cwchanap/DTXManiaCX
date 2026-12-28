#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Notation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MeasureLine = DTXMania.Game.Lib.Song.Components.MeasureLine;
using Strip = DTXMania.Game.Lib.UI.Layout.PerformanceUILayout.NotationStrip;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// The moving part of a Tab strip: barlines, stems, beams, noteheads and rests, drawn into
    /// the caller's BackToFront batch. Both Tab layouts use it with their own
    /// <see cref="NotationGeometry"/>. The font and the white pixel are borrowed.
    /// </summary>
    internal sealed class NotationInk
    {
        // Left of the strip by more than the widest glyph.
        private const float GlyphLeftLimit = -60f;

        // A centred glyph starts up to half its width before its time.
        private const float GlyphLead = 20f;

        // Coloured heads can overlap, and the batch sorts equal depths by chance: each lies a
        // little in front of the one before.
        private const float HeadDepthStep = 0.00001f;

        private readonly IFont _font;
        private readonly NotationChart _chart;
        private readonly IReadOnlyList<MeasureLine> _measureLines;
        private readonly NotationGeometry _geometry;

        // Engraving depends only on the chart, so every measure is engraved at most once.
        private readonly Dictionary<int, NotationStripMeasureEngraving> _engravings = new();

        // One string per glyph instead of one per draw.
        private readonly Dictionary<char, string> _glyphStrings = new();

        internal NotationInk(
            IFont font, NotationChart chart, IReadOnlyList<MeasureLine> measureLines, NotationGeometry geometry)
        {
            _font = font;
            _chart = chart;
            _measureLines = measureLines;
            _geometry = geometry;
        }

        internal static IFont? LoadFont(IResourceManager resources) =>
            resources.LoadFont("Bravura-Notation", (int)Strip.BravuraFontSizePt);

        /// <summary>
        /// Loading a missing font silently gives another one, so ask before the first use.
        /// </summary>
        internal static bool HasEveryGlyph([NotNullWhen(true)] IFont? font) =>
            font != null && NotationGlyphs.IsComplete(font.SupportsCharacter);

        /// <summary>The measures that show between the edges of the strip, and one about to.</summary>
        internal NotationMeasureWindow VisibleMeasures(double nowMs, int speedPercent)
        {
            double pxPerMs = Strip.ScrollPixelsPerMs * (speedPercent / 100.0);
            return NotationStripLayout.SelectVisibleMeasures(
                _measureLines,
                nowMs + (Strip.StripLeft - Strip.HitMarkerX) / pxPerMs,
                nowMs + (Strip.StripRight + GlyphLead - Strip.HitMarkerX) / pxPerMs);
        }

        /// <summary>How far the marks at the start of a measure reach to the left of it.</summary>
        internal float ReachBefore(int measure)
        {
            if (measure >= _chart.Measures.Count || _chart.Measures[measure].Entries.Count == 0)
                return 0f;
            double startMs = _chart.Measures[measure].Entries[0].TimeMs;
            return -Engraving(measure).Glyphs.Where(glyph => glyph.TimeMs == startMs).Min(glyph => glyph.DxPx);
        }

        /// <summary>A line of the given height at the start of every visible measure.</summary>
        internal void DrawBarlines(
            SpriteBatch batch, Texture2D pixel, double nowMs, int speedPercent, int top, int bottom, int thickness,
            Color color)
        {
            var window = VisibleMeasures(nowMs, speedPercent);
            for (int i = window.FirstIndex; i <= window.LastIndexInclusive; i++)
            {
                int x = (int)NotationStripLayout.ToScreenX(_measureLines[i].TimeMs, nowMs, speedPercent);
                if (x + thickness < Strip.StripLeft || x > Strip.StripRight)
                    continue;

                Fill(batch, pixel, new Rectangle(x, top, thickness, bottom - top), color, Strip.DepthStaffAndBarlines);
            }
        }

        /// <summary>
        /// Everything written in the visible measures. <paramref name="headColor"/> answers for
        /// the notes of a notehead; all other marks, and all of them without it, have the ink's colour.
        /// </summary>
        internal void DrawNotes(
            SpriteBatch batch, Texture2D pixel, double nowMs, int speedPercent, Color ink,
            Func<IReadOnlyList<Note>, Color>? headColor = null)
        {
            var window = VisibleMeasures(nowMs, speedPercent);
            int last = Math.Min(window.LastIndexInclusive, _chart.Measures.Count - 1);
            float headDepth = Strip.DepthGlyphs;
            for (int i = window.FirstIndex; i <= last; i++)
            {
                var engraving = Engraving(i);
                foreach (var rect in engraving.Rects)
                    DrawRect(batch, pixel, rect, nowMs, speedPercent, ink);

                foreach (var glyph in engraving.Glyphs)
                {
                    if (headColor != null && glyph.Notes is { } notes)
                    {
                        headDepth -= HeadDepthStep;
                        DrawGlyph(batch, glyph, nowMs, speedPercent, headColor(notes), headDepth);
                    }
                    else
                    {
                        DrawGlyph(batch, glyph, nowMs, speedPercent, ink, Strip.DepthGlyphs);
                    }
                }
            }
        }

        private NotationStripMeasureEngraving Engraving(int measure)
        {
            if (!_engravings.TryGetValue(measure, out var engraving))
                _engravings[measure] = engraving = NotationStripLayout.EngraveMeasure(_chart.Measures[measure], _geometry);
            return engraving;
        }

        private static void DrawRect(
            SpriteBatch batch, Texture2D pixel, NotationStripRectAnchor rect, double nowMs, int speedPercent, Color color)
        {
            float leftX = (float)NotationStripLayout.ToScreenX(rect.TimeMs, nowMs, speedPercent) + rect.StartDxPx;
            float rightX = rect.EndTimeMs.HasValue
                ? (float)NotationStripLayout.ToScreenX(rect.EndTimeMs.Value, nowMs, speedPercent) + rect.EndDxPx
                : leftX - rect.StartDxPx + rect.EndDxPx;

            if (rightX < Strip.StripLeft || leftX > Strip.StripRight)
                return;

            Fill(batch, pixel, new Rectangle(
                    (int)leftX,
                    (int)rect.TopPx,
                    Math.Max(1, (int)(rightX - leftX)),
                    Math.Max(1, (int)rect.HeightPx)),
                color, Strip.DepthBeamsAndStems);
        }

        private void DrawGlyph(
            SpriteBatch batch, NotationStripGlyphAnchor glyph, double nowMs, int speedPercent, Color color, float depth)
        {
            float x = (float)NotationStripLayout.ToScreenX(glyph.TimeMs, nowMs, speedPercent) + glyph.DxPx;
            if (x > Strip.StripRight || x < GlyphLeftLimit)
                return;

            // The font's baseline is at half its line spacing, so the glyph's origin lands on
            // the staff position when drawn that much higher.
            _font.DrawString(
                batch, GlyphText(glyph.Glyph), new Vector2(x, glyph.YPx - _font.LineSpacing / 2f), color,
                0f, Vector2.Zero, Vector2.One, SpriteEffects.None, depth);
        }

        private static void Fill(SpriteBatch batch, Texture2D pixel, Rectangle destination, Color color, float depth) =>
            batch.Draw(pixel, destination, null, color, 0f, Vector2.Zero, SpriteEffects.None, depth);

        private string GlyphText(char glyph)
        {
            if (!_glyphStrings.TryGetValue(glyph, out var text))
                _glyphStrings[glyph] = text = glyph.ToString();
            return text;
        }
    }
}
