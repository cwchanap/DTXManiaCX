using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    internal enum ChartAuthorRowKind
    {
        Author,
        NoAuthor,
        Add
    }

    /// <summary>One author to pick. <see cref="Name"/> is empty for "No author".</summary>
    internal readonly record struct ChartAuthorRow(
        ChartAuthorRowKind Kind, string Name, int SongCount, bool IsCurrent)
    {
        /// <summary>The text of the row.</summary>
        internal string Label => Kind switch
        {
            ChartAuthorRowKind.NoAuthor => "No author",
            ChartAuthorRowKind.Add => $"Add “{Name}”",
            _ => Name
        };
    }

    /// <summary>
    /// What the Chart author window knows and does, from opening to closing: whose author it
    /// sets, the typed text, the authors to pick from and the highlight. The stage saves; the
    /// two looks draw.
    /// </summary>
    internal sealed class ChartAuthorWindow
    {
        internal const int MaxVisibleRows = 5;

        internal const string CannotSaveMessage = "authors.json can't be read, so nothing can be saved.";
        internal const string SaveFailedMessage = "The author could not be saved.";

        private readonly IReadOnlyList<ChartAuthorTarget> _targets;
        private readonly SongAuthors _authors;
        private readonly IReadOnlyList<(string Name, int SongCount)> _libraryAuthors;
        private readonly int _songsWithoutAuthor;
        private int _targetIndex;

        // The key that opened the window arrives a second time as a character, and again
        // while it is held.
        private bool _isOpeningKeyDown = true;

        /// <param name="targets">At least one, the first being the row the window opened on.</param>
        /// <param name="rootNodes">The top level of the applied library.</param>
        internal ChartAuthorWindow(
            IReadOnlyList<ChartAuthorTarget> targets, IEnumerable<SongListNode> rootNodes, SongAuthors authors)
        {
            _targets = targets;
            _authors = authors;

            // The folders of By author, so names, order and counts are those of the tab.
            var folders = SongGroupBuilder.BuildAuthorFolders(rootNodes, authors);
            var noAuthorKey = SongGroupBuilder.AuthorKey("");
            _libraryAuthors = folders
                .Where(folder => folder.Group!.Key != noAuthorKey)
                .Select(folder => (folder.DisplayTitle, folder.Children.Count))
                .ToList();
            _songsWithoutAuthor =
                folders.FirstOrDefault(folder => folder.Group!.Key == noAuthorKey)?.Children.Count ?? 0;

            Rows = ListRows();
            HighlightedIndex = IndexOfCurrent();
        }

        internal ChartAuthorTarget Target => _targets[_targetIndex];
        internal bool HasSeveralTargets => _targets.Count > 1;
        internal bool HasPreviousTarget => _targetIndex > 0;
        internal bool HasNextTarget => _targetIndex < _targets.Count - 1;

        /// <summary>The typed text, as typed.</summary>
        internal string Text { get; private set; } = "";

        internal IReadOnlyList<ChartAuthorRow> Rows { get; private set; }
        internal int HighlightedIndex { get; private set; }
        internal ChartAuthorRow Highlighted => Rows[HighlightedIndex];

        internal int VisibleRowCount => Math.Min(MaxVisibleRows, Rows.Count);

        /// <summary>The first row on screen; the highlight stays in the middle where it can.</summary>
        internal int FirstVisibleRow =>
            Math.Clamp(HighlightedIndex - MaxVisibleRows / 2, 0, Rows.Count - VisibleRowCount);

        /// <summary>Why nothing was or can be saved, or null.</summary>
        internal string? Message { get; set; }

        internal void MoveHighlight(int step) =>
            HighlightedIndex = (HighlightedIndex + step + Rows.Count) % Rows.Count;

        internal void Highlight(int row) => HighlightedIndex = row;

        /// <summary>Goes to a folder further up (+1) or back down (-1). The typed text stays.</summary>
        internal void ChangeTarget(int step)
        {
            int index = Math.Clamp(_targetIndex + step, 0, _targets.Count - 1);
            if (index == _targetIndex)
                return;

            var highlighted = Highlighted;
            _targetIndex = index;
            Rows = ListRows();
            HighlightedIndex = IndexForText();
            // While typing, the highlight stays on its name; the row can have moved.
            if (Text.Trim().Length > 0
                && IndexOf(row => row.Kind == highlighted.Kind && row.Name == highlighted.Name) is >= 0 and var same)
            {
                HighlightedIndex = same;
            }
        }

        internal void UpdateOpeningKey(bool isDown) => _isOpeningKeyDown &= isDown;

        internal void Type(char character)
        {
            // An emoji arrives as two characters: both must fit, and the second needs the first.
            int length = Text.Length + (char.IsHighSurrogate(character) ? 2 : 1);
            bool hasFirstHalf = Text.Length > 0 && char.IsHighSurrogate(Text[^1]);
            if (char.IsControl(character)
                || length > SongAuthors.MaxNameLength
                || char.IsLowSurrogate(character) != hasFirstHalf
                || (_isOpeningKeyDown && character is 'e' or 'E'))
            {
                return;
            }

            ChangeText(Text + character);
        }

        internal void Backspace()
        {
            if (Text.Length == 0)
                return;

            int length = Text.Length >= 2 && char.IsSurrogatePair(Text, Text.Length - 2) ? 2 : 1;
            ChangeText(Text[..^length]);
        }

        /// <summary>The authors with the highlighted one set on the target.</summary>
        internal SongAuthors Apply(SongAuthors authors) => Target.Song is { } song
            ? authors.WithSong(song, Highlighted.Name)
            : authors.WithFolder(Target.Folder!, Highlighted.Name);

        private void ChangeText(string text)
        {
            Text = text;
            Rows = ListRows();
            HighlightedIndex = IndexForText();
        }

        /// <summary>The current author's row, or while typing the exact match, else the first row.</summary>
        private int IndexForText()
        {
            var typed = Text.Trim();
            return typed.Length == 0
                ? IndexOfCurrent()
                : Math.Max(0, IndexOf(row =>
                    row.Kind == ChartAuthorRowKind.Author && SongAuthors.IsSameName(row.Name, typed)));
        }

        private IReadOnlyList<ChartAuthorRow> ListRows()
        {
            var current = Target.AuthorIn(_authors);
            IEnumerable<(string Name, int SongCount)> authors = _libraryAuthors;
            // A folder's author can have no songs left. It is listed all the same, or Enter
            // without moving would set another one.
            if (current.Length > 0 && !_libraryAuthors.Any(author => SongAuthors.IsSameName(author.Name, current)))
            {
                authors = authors.Append((Name: current, SongCount: 0))
                    .OrderBy(author => author.Name, StringComparer.OrdinalIgnoreCase);
            }

            var typed = Text.Trim();
            var rows = authors
                .Where(author => author.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
                .Select(author => new ChartAuthorRow(
                    ChartAuthorRowKind.Author, author.Name, author.SongCount,
                    SongAuthors.IsSameName(author.Name, current)))
                .ToList();

            if (typed.Length == 0)
            {
                rows.Add(new ChartAuthorRow(
                    ChartAuthorRowKind.NoAuthor, "", _songsWithoutAuthor, current.Length == 0));
            }
            else if (!rows.Any(row => SongAuthors.IsSameName(row.Name, typed)))
            {
                rows.Add(new ChartAuthorRow(ChartAuthorRowKind.Add, SongAuthors.CleanName(Text), 0, false));
            }

            return rows;
        }

        private int IndexOfCurrent() => IndexOf(row => row.IsCurrent);

        private int IndexOf(Func<ChartAuthorRow, bool> matches)
        {
            for (int index = 0; index < Rows.Count; index++)
            {
                if (matches(Rows[index]))
                    return index;
            }

            return -1;
        }
    }
}
