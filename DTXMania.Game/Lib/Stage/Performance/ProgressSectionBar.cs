using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using Microsoft.Xna.Framework;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>What a section of the progress bar shows; Empty draws nothing.</summary>
    internal enum ProgressSectionState { Empty, Upcoming, Cleared, Missed }

    /// <summary>One section now: its state and its note density as a width of up to 20 px.</summary>
    internal readonly record struct ProgressSection(ProgressSectionState State, int Width);

    /// <summary>
    /// NX's section progress bar beside the lanes (CActPerfProgressBar): the chart is cut
    /// into 64 time sections drawn bottom-up, each as wide as its note density. A section
    /// still ahead is grey; a passed one turns yellow when every note in it was hit Good or
    /// better and blue otherwise. With every lane on autoplay all sections stay grey. A
    /// white fill rises with the song position.
    /// </summary>
    internal sealed class ProgressSectionBar
    {
        public const int SectionCount = NxProgressRecord.SectionCount;
        public const int Width = 20;
        public const int Height = 540;
        private const int MaxBlocks = 10;
        private const double ChipsForFullWidth = 1600.0;
        private const int FillEdgeHeight = 8;

        /// <summary>Top-left of the bar (NX pBarPosition for drums).</summary>
        public static readonly Point Origin = new(855, 15);

        public static readonly Color UpcomingColor = Color.White * (64f / 255f);
        public static readonly Color ClearedColor = Color.Yellow * (192f / 255f);
        public static readonly Color MissedColor = Color.DeepSkyBlue;
        public static readonly Color FillColor = Color.White * (48f / 255f);
        public static readonly Color FillEdgeColor = Color.White * (128f / 255f);
        public static readonly Color StripeDark = new(10, 10, 10);
        public static readonly Color StripeLight = new(14, 14, 14);

        private readonly int[] _chipCounts = new int[SectionCount];
        private readonly int[] _hitCounts = new int[SectionCount];
        private readonly Dictionary<int, int> _noteSections = new();
        private readonly HashSet<int> _hitNotes = new();
        private object? _boundChart;

        /// <summary>The chart time the 64 sections span (NX: the last chip's time).</summary>
        public double SpanMs { get; private set; }

        public bool IsBound => SpanMs > 0;

        /// <summary>
        /// Binds a chart once; a different chart instance starts a fresh run. Hits recorded
        /// before the first bind (judged while nothing was drawn yet) are kept.
        /// </summary>
        public void Bind(ChartManager chart)
        {
            if (ReferenceEquals(_boundChart, chart)) return;
            if (_boundChart != null) _hitNotes.Clear();
            _boundChart = chart;
            Bind(chart.AllNotes, chart.DurationMs);
        }

        internal void Bind(IReadOnlyList<Note> notes, double durationMs)
        {
            Array.Clear(_chipCounts);
            Array.Clear(_hitCounts);
            _noteSections.Clear();

            double lastNoteMs = 0;
            foreach (var note in notes) lastNoteMs = Math.Max(lastNoteMs, note.TimeMs);
            SpanMs = Math.Max(lastNoteMs, durationMs - ParsedChart.DurationEndBufferMs);
            // A chart whose notes all land at 0 ms still lasts durationMs.
            if (SpanMs <= 0 && notes.Count > 0) SpanMs = Math.Max(durationMs, 1);
            if (SpanMs <= 0) return;

            foreach (var note in notes)
            {
                int section = GetSectionIndex(note.TimeMs, SpanMs);
                _noteSections[note.Id] = section;
                _chipCounts[section]++;
            }
            foreach (var noteId in _hitNotes)
            {
                if (_noteSections.TryGetValue(noteId, out var section)) _hitCounts[section]++;
            }
        }

        /// <summary>Starts a fresh run on <paramref name="chart"/>, even when it is already bound.</summary>
        public void Restart(ChartManager chart)
        {
            _boundChart = null;
            _hitNotes.Clear();
            Bind(chart);
        }

        /// <summary>
        /// The run's NX progress record at <paramref name="songMs"/>
        /// (CActPerfProgressBar.GetScoreIniString, see <see cref="NxProgressRecord"/>):
        /// a section counts as reached once the song passes its end. Empty while no
        /// chart is bound.
        /// </summary>
        public string GetRecord(double songMs)
        {
            if (!IsBound) return string.Empty;
            var record = new char[SectionCount];
            for (int i = 0; i < SectionCount; i++)
            {
                record[i] = !IsReached(i, songMs, SpanMs) ? '0'
                    : _chipCounts[i] == 0 ? '3'
                    : _hitCounts[i] == _chipCounts[i] ? '2'
                    : '1';
            }
            return new string(record);
        }

        /// <summary>NX: a section is reached once the song passes its last millisecond.</summary>
        internal static bool IsReached(int section, double songMs, double spanMs) =>
            !(Math.Floor((section + 1) * spanMs / SectionCount) - 1 > songMs);

        /// <summary>NX counts Perfect, Great and Good hits toward a cleared section.</summary>
        public void Record(int noteId, JudgementType type)
        {
            if (type is not (JudgementType.Perfect or JudgementType.Great or JudgementType.Good)) return;
            if (!_hitNotes.Add(noteId)) return;
            if (_noteSections.TryGetValue(noteId, out var section)) _hitCounts[section]++;
        }

        internal static int GetSectionIndex(double timeMs, double spanMs) =>
            Math.Clamp((int)(timeMs * SectionCount / spanMs), 0, SectionCount - 1);

        /// <summary>
        /// Section <paramref name="section"/>'s block relative to <see cref="Origin"/>:
        /// sections stack from the bottom, 2px wide per 2.5 notes, up to 20px.
        /// </summary>
        internal static Rectangle GetSectionRect(int section, int chipCount)
        {
            int top = SectionTop(section);
            int bottom = section == 0 ? Height : SectionTop(section - 1);
            return new Rectangle(0, top, GetSectionWidth(chipCount), bottom - top);
        }

        private static int GetSectionWidth(int chipCount) =>
            Math.Min(MaxBlocks, (int)(chipCount / (ChipsForFullWidth / MaxBlocks / SectionCount)) + 1)
                * (Width / MaxBlocks);

        private static int SectionTop(int section) =>
            (int)Math.Round(Height - (section + 1.0) * Height / SectionCount);

        private static ProgressSectionState GetSectionState(int section, int chipCount, int hitCount,
            double songMs, double spanMs, bool allAutoPlay)
        {
            if (allAutoPlay) return chipCount > 0 ? ProgressSectionState.Upcoming : ProgressSectionState.Empty;
            if (!IsReached(section, songMs, spanMs)) return ProgressSectionState.Upcoming;
            if (chipCount <= 0) return ProgressSectionState.Empty;
            return hitCount == chipCount ? ProgressSectionState.Cleared : ProgressSectionState.Missed;
        }

        private static Color? GetStateColor(ProgressSectionState state) => state switch
        {
            ProgressSectionState.Upcoming => UpcomingColor,
            ProgressSectionState.Cleared => ClearedColor,
            ProgressSectionState.Missed => MissedColor,
            _ => null
        };

        /// <summary>The colour NX gives a section now, or null when it draws nothing.</summary>
        internal static Color? GetSectionColor(int section, int chipCount, int hitCount,
            double songMs, double spanMs, bool allAutoPlay) =>
            GetStateColor(GetSectionState(section, chipCount, hitCount, songMs, spanMs, allAutoPlay));

        /// <summary>Section <paramref name="section"/> now; empty while no chart is bound.</summary>
        public ProgressSection GetSection(int section, double songMs, bool allAutoPlay) =>
            IsBound
                ? new ProgressSection(
                    GetSectionState(section, _chipCounts[section], _hitCounts[section], songMs, SpanMs, allAutoPlay),
                    GetSectionWidth(_chipCounts[section]))
                : default;

        /// <summary>The song's place in the section span, 0 to 1.</summary>
        public float GetFraction(double songMs) => (float)GetFraction(songMs, SpanMs);

        private static double GetFraction(double songMs, double spanMs) =>
            spanMs > 0 ? Math.Clamp(songMs / spanMs, 0.0, 1.0) : 0.0;

        /// <summary>The blocks to draw now, in screen coordinates.</summary>
        public IEnumerable<(Rectangle Bounds, Color Color)> GetBlocks(double songMs, bool allAutoPlay)
        {
            if (!IsBound) yield break;
            for (int i = 0; i < SectionCount; i++)
            {
                if (GetStateColor(GetSection(i, songMs, allAutoPlay).State) is not { } color)
                    continue;
                var rect = GetSectionRect(i, _chipCounts[i]);
                rect.Offset(Origin);
                yield return (rect, color);
            }
        }

        /// <summary>Height of the rising fill: song position over the section span.</summary>
        internal static int GetFillHeight(double songMs, double spanMs) =>
            (int)(GetFraction(songMs, spanMs) * Height);

        /// <summary>The striped background: alternating 5px rows, 2px wider than the bar.</summary>
        public static IEnumerable<(Rectangle Bounds, Color Color)> GetStripes()
        {
            for (int y = 0; y < Height; y += 5)
            {
                yield return (new Rectangle(Origin.X, Origin.Y + y, Width + 2, Math.Min(5, Height - y)),
                    y / 5 % 2 == 0 ? StripeDark : StripeLight);
            }
        }

        /// <summary>
        /// Drawn over the stripes and under the blocks: the 2px edge line and the rising
        /// fill with its brighter leading 8px.
        /// </summary>
        public IEnumerable<(Rectangle Bounds, Color Color)> GetFill(double songMs)
        {
            yield return (new Rectangle(Origin.X + Width, Origin.Y, 1, Height), Color.White * (64f / 255f));
            yield return (new Rectangle(Origin.X + Width + 1, Origin.Y, 1, Height), Color.White * (32f / 255f));

            int fill = GetFillHeight(songMs, SpanMs);
            if (fill <= 0) yield break;
            int top = Origin.Y + Height - fill;
            int edge = Math.Min(FillEdgeHeight, fill);
            yield return (new Rectangle(Origin.X, top, Width, edge), FillEdgeColor);
            if (fill > edge)
                yield return (new Rectangle(Origin.X, top + edge, Width, fill - edge), FillColor);
        }
    }
}
