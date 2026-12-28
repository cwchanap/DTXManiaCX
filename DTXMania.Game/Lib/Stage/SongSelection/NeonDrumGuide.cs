using System;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using DTXMania.Game.Lib.Stage.Neon;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>The illustrated drum guide over the Neon song select (HPA-1107).</summary>
    internal sealed class NeonDrumGuide
    {
        private const int PanelBands = 96;

        private readonly NeonLabel? _title;
        private readonly NeonLabel? _close;
        private readonly NeonLabel? _timesTwo;
        private readonly NeonLabel? _note;
        private readonly NeonLabel? _noteTime;
        private readonly NeonLabel? _firstLine;
        private readonly NeonLabel? _secondLine;
        private readonly (NeonGuideRow Row, NeonLabel? Name, NeonLabel? Action)[] _legend;

        public NeonDrumGuide(NeonFontSet fonts)
        {
            const int width = SongSelectionNeonLayout.DrumGuide.ParagraphWidth;
            _title = fonts.Label(NeonFace.Black19, "DRUM CONTROLS");
            _close = fonts.Label(NeonFace.Oxanium23, "×");
            _timesTwo = fonts.Label(NeonFace.Oxanium12, "×2");
            _note = fonts.Label(NeonFace.Medium13, "Hit the same pad twice within ");
            _noteTime = fonts.Label(NeonFace.Bold13, "500 ms.");
            _firstLine = fonts.Label(
                NeonFace.Medium13, "The first floor tom hit switches tabs. A second opens Search & Filter in", width);
            _secondLine = fonts.Label(NeonFace.Medium13, "All Songs.", width);
            _legend = SongSelectionNeonLayout.DrumGuide.Legend
                .Select(row => (row, fonts.Label(NeonFace.Medium13, row.Name), fonts.Label(NeonFace.Medium13, row.Action)))
                .ToArray();
        }

        public void Draw(NeonCanvas canvas)
        {
            DrawPanel(
                canvas, SongSelectionNeonLayout.DrumGuide.Panel, NeonPalette.GuideBorder, NeonPalette.GuideGlow,
                NeonPalette.GuideStops, vertical: false);

            canvas.Icon(NeonIcon.Drums, SongSelectionNeonLayout.DrumGuide.HeadingIcon, Color.White);
            canvas.SlantedText(_title, SongSelectionNeonLayout.DrumGuide.TitleLeft, Color.White);
            canvas.Text(
                _close, SongSelectionNeonLayout.DrumGuide.CloseCenter, NeonPalette.GuideClose, NeonAlign.Center);
            canvas.Fill(SongSelectionNeonLayout.DrumGuide.HeadingRule, NeonPalette.GuideRule);

            canvas.Image(TexturePath.DrumKitSet, SongSelectionNeonLayout.DrumGuide.Kit);
            foreach (var (lane, bounds) in SongSelectionNeonLayout.DrumGuide.KitPads)
                canvas.Pad(lane, bounds);

            DrawNotes(canvas);
            for (int i = 0; i < _legend.Length; i++)
                DrawLegendRow(canvas, i);
        }

        private void DrawNotes(NeonCanvas canvas)
        {
            var noteLeft = SongSelectionNeonLayout.DrumGuide.NoteLeft;
            canvas.Text(_timesTwo, SongSelectionNeonLayout.DrumGuide.NoteTimesLeft, NeonPalette.GuideTwice);
            canvas.Text(_note, noteLeft, Color.White);
            canvas.Text(_noteTime, noteLeft + new Vector2(_note?.Size.X ?? 0f, 0f), NeonPalette.GuideTwice);
            canvas.Text(
                _firstLine, SongSelectionNeonLayout.DrumGuide.ParagraphFirstLineLeft, NeonPalette.GuideParagraph);
            canvas.Text(
                _secondLine, SongSelectionNeonLayout.DrumGuide.ParagraphSecondLineLeft, NeonPalette.GuideParagraph);
        }

        private void DrawLegendRow(NeonCanvas canvas, int index)
        {
            var (row, name, action) = _legend[index];
            canvas.Pad(row.Lane, SongSelectionNeonLayout.DrumGuide.LegendPad(index));
            canvas.Text(name, SongSelectionNeonLayout.DrumGuide.LegendNameLeft(index), NeonPalette.GuideName);
            if (row.Twice)
            {
                canvas.Text(
                    _timesTwo, SongSelectionNeonLayout.DrumGuide.LegendTimesCenter(index), NeonPalette.GuideTwice,
                    NeonAlign.Center);
            }
            canvas.Text(action, SongSelectionNeonLayout.DrumGuide.LegendActionLeft(index), Color.White);

            var iconBounds = SongSelectionNeonLayout.DrumGuide.LegendIcon(index);
            if (row.Icon is { } icon)
                canvas.Icon(icon, iconBounds, Color.White);
            else
                DrawChevron(canvas, iconBounds, row.ChevronUp);

            if (index < _legend.Length - 1)
            {
                var bounds = SongSelectionNeonLayout.DrumGuide.LegendRow(index);
                canvas.Fill(new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1), NeonPalette.GuideLine);
            }
        }

        private static void DrawChevron(NeonCanvas canvas, Rectangle box, bool up)
        {
            float point = up ? box.Y + 9 : box.Y + 17;
            float ends = up ? box.Y + 17 : box.Y + 9;
            var apex = new Vector2(box.Center.X, point);
            canvas.Line(new Vector2(box.X + 5, ends), apex, 3, NeonPalette.GuideChevron);
            canvas.Line(apex, new Vector2(box.Right - 5, ends), 3, NeonPalette.GuideChevron);
        }

        /// <summary>
        /// The dimmed screen and on it a glowing, shaded box, as the mockup's modals are. The
        /// Chart author window has one too.
        /// </summary>
        internal static void DrawPanel(
            NeonCanvas canvas, Rectangle panel, Color edge, Color glowStep, (float, Color)[] stops, bool vertical)
        {
            canvas.Fill(new Rectangle(0, 0, 1280, 720), NeonPalette.GuideShade);
            for (int spread = 24; spread > 0; spread -= 3)
            {
                var glow = panel;
                glow.Inflate(spread, spread);
                canvas.Fill(glow, glowStep);
            }

            var border = panel;
            border.Inflate(1, 1);
            canvas.Fill(border, edge);

            for (int i = 0; i < PanelBands; i++)
            {
                int length = vertical ? panel.Height : panel.Width;
                int from = length * i / PanelBands;
                int size = length * (i + 1) / PanelBands - from;
                canvas.Fill(
                    vertical
                        ? new Rectangle(panel.X, panel.Y + from, panel.Width, size)
                        : new Rectangle(panel.X + from, panel.Y, size, panel.Height),
                    NeonShapes.ColorAt(stops, (i + 0.5f) / PanelBands));
            }
        }
    }
}
