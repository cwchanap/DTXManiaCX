#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Which notes the Lanes screens still show. As in DTXManiaNX a note is gone the moment it
    /// is judged. A hit note goes early or late; a note nobody hits falls on past the hit line
    /// until it counts as a Miss. In offline render every note goes at its own time instead.
    /// </summary>
    internal sealed class JudgedNotes(bool followsNx)
    {
        private readonly HashSet<int> _judged = new();

        public void Record(JudgementEvent judgement) => _judged.Add(judgement.NoteRef);

        public IEnumerable<Note> StillShown(ChartManager chart, double songTimeMs, double lookAheadMs, double pastMs) =>
            followsNx
                ? chart.GetActiveNotes(songTimeMs, lookAheadMs, pastMs).Where(note => !_judged.Contains(note.Id))
                : chart.GetActiveNotes(songTimeMs, lookAheadMs);
    }
}
