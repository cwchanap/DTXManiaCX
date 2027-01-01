#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;

namespace DTXMania.Game.Lib.Stage.Performance
{
    /// <summary>
    /// Which notes the Lanes screens still show. As in DTXManiaNX a note is gone the moment it
    /// is hit, early or late, and a note nobody hits falls on past the hit line.
    /// </summary>
    internal sealed class HitNotes
    {
        private readonly HashSet<int> _hit = new();

        public void Record(JudgementEvent judgement)
        {
            if (judgement.IsHit())
                _hit.Add(judgement.NoteRef);
        }

        public IEnumerable<Note> StillShown(ChartManager chart, double songTimeMs, double lookAheadMs, double pastMs) =>
            chart.GetActiveNotes(songTimeMs, lookAheadMs, pastMs).Where(note => !_hit.Contains(note.Id));
    }
}
