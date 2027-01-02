using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Online;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// Online library list state for song select (DTXCX-85): the answer taken over
    /// from <see cref="OnlineLibrary.Current"/> while the visible list rests, its
    /// matching against the applied local library, and the Latest rows made from
    /// that matching. Update-thread owned; the stage supplies overlay/transition
    /// policy and the By-author rebuild seam.
    /// </summary>
    internal sealed class SongSelectionOnlineList
    {
        private readonly Func<OnlineSongList?> _listProvider;
        private readonly SongSelectionLibraryIntake _intake;
        private readonly Func<SongAuthorStore?> _authorStore;
        private readonly Action _rebuildByAuthor;
        private LatestSongsMatching? _matching;
        private long? _matchedHierarchyVersion;
        private List<SongListNode>? _rows;

        public SongSelectionOnlineList(
            Func<OnlineSongList?> listProvider,
            SongSelectionLibraryIntake intake,
            Func<SongAuthorStore?> authorStore,
            Action rebuildByAuthor)
        {
            _listProvider = listProvider ?? throw new ArgumentNullException(nameof(listProvider));
            _intake = intake ?? throw new ArgumentNullException(nameof(intake));
            _authorStore = authorStore ?? throw new ArgumentNullException(nameof(authorStore));
            _rebuildByAuthor = rebuildByAuthor ?? throw new ArgumentNullException(nameof(rebuildByAuthor));
        }

        internal readonly record struct Takeover(bool Changed, bool Available, bool AuthorsChanged);

        /// <summary>The taken-over list, or null while the tab must not show.</summary>
        internal OnlineSongList? List => _matching?.List;

        /// <summary>
        /// The Latest rows for the current matching, made when the tab first needs them.
        /// </summary>
        internal List<SongListNode> EnsureRows()
        {
            if (_rows == null)
            {
                _rows = _matching != null
                    ? LatestSongsBuilder.BuildRows(_matching)
                    : new List<SongListNode>();
            }
            return _rows;
        }

        /// <summary>Drops built rows after a local author edit. True when rows existed.</summary>
        internal bool InvalidateRows()
        {
            if (_rows == null)
                return false;
            _rows = null;
            return true;
        }

        /// <summary>
        /// Takes over the library's current answer when it changed and the stage says the
        /// visible list may change. The stage policy runs only once a different answer is
        /// waiting. Authors are saved at once; rows are made when needed.
        /// </summary>
        internal Takeover TakeOver(Func<bool> mayTakeOver)
        {
            var current = _listProvider();
            if (ReferenceEquals(current, List) || !mayTakeOver())
                return default;

            if (current == null)
            {
                _matching = null;
                _rows = null;
                // The stored list authors stay as they are while the tab is hidden (spec §7).
                return new Takeover(true, false, false);
            }

            Match(current, _intake.AppliedSnapshot);
            return new Takeover(true, true, SaveAuthors());
        }

        /// <summary>
        /// Rematches the taken-over list against a newly applied library and saves authors
        /// when they changed (also retrying an earlier failed save). True when authors changed.
        /// </summary>
        internal bool Rematch(SongLibrarySnapshot snapshot)
        {
            if (List is not { } list)
            {
                _rows = null;
                return false;
            }

            // A score-only publication and a new visit keep the hierarchy, and so the matching.
            if (_matchedHierarchyVersion != snapshot.HierarchyVersion)
                Match(list, snapshot);
            return SaveAuthors();
        }

        private void Match(OnlineSongList list, SongLibrarySnapshot? snapshot)
        {
            _matching = LatestSongsBuilder.Match(
                list, snapshot?.RootSongs ?? Array.Empty<SongListNode>());
            _matchedHierarchyVersion = snapshot?.HierarchyVersion;
            _rows = null;
        }

        private bool SaveAuthors()
        {
            var store = _authorStore();
            // Before any library snapshot is applied there are no local files to name; the
            // matching after the library arrives saves the list's authors then.
            if (store == null || _matching == null || _intake.AppliedSnapshot == null)
                return false;

            var before = store.Current;
            if (!store.TryReplaceOnlineAuthors(_matching.OnlineAuthors)
                || ReferenceEquals(before, store.Current))
            {
                return false;
            }

            _rebuildByAuthor();
            return true;
        }
    }
}
