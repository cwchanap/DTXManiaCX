using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song;

namespace DTXMania.Game.Lib.Stage.SongSelection
{
    /// <summary>
    /// The place in one folder tab of song select: which folders are open and which list
    /// shows. Holds no UI; the stage puts the list on screen.
    /// </summary>
    internal sealed class SongBrowseState
    {
        // The folders to open again after the rebuild that RebuildLater asked for.
        private IReadOnlyList<string>? _pathAfterRebuild;

        /// <summary>The nodes at the current place, or null before the library was shown.</summary>
        internal List<SongListNode>? CurrentList { get; set; }

        /// <summary>The names of the open folders, empty at the top.</summary>
        internal string Breadcrumb { get; set; } = "";

        /// <summary>
        /// One entry for each open folder, with the list (Children) and the breadcrumb
        /// (Title) to go back to.
        /// </summary>
        internal Stack<SongListNode> OuterLists { get; } = new();

        internal bool IsInFolder => OuterLists.Count > 0;

        /// <summary>True until the top level was built, and again after the library changed.</summary>
        internal bool NeedsRebuild => CurrentList == null || _pathAfterRebuild != null;

        /// <summary>
        /// Empties the lists, which belong to an older library. <see cref="Rebuild"/> opens
        /// the folders of the path again.
        /// </summary>
        internal void RebuildLater(IReadOnlyList<string> path)
        {
            ShowTopLevel(new List<SongListNode>());
            _pathAfterRebuild = path;
        }

        internal void Rebuild(List<SongListNode> topLevel) =>
            RestorePath(_pathAfterRebuild ?? Array.Empty<string>(), topLevel);

        internal void ShowTopLevel(List<SongListNode> nodes)
        {
            _pathAfterRebuild = null;
            OuterLists.Clear();
            Breadcrumb = "";
            CurrentList = nodes;
        }

        internal void Open(SongListNode folder)
        {
            var currentList = CurrentList ?? throw new InvalidOperationException(
                "Song selection cannot navigate into a box before the current song list is initialized.");

            OuterLists.Push(new SongListNode
            {
                Children = currentList,
                Title = Breadcrumb
            });
            CurrentList = folder.Children;
            Breadcrumb = string.IsNullOrEmpty(Breadcrumb)
                ? folder.DisplayTitle
                : $"{Breadcrumb} > {folder.DisplayTitle}";
        }

        /// <summary>The folder whose nodes show, or null at the top.</summary>
        internal SongListNode? OpenFolder =>
            IsInFolder ? FindFolder(OuterLists.Peek().Children, CurrentList) : null;

        /// <summary>
        /// Goes back to the list outside the open folder and returns that folder. Does
        /// nothing at the top.
        /// </summary>
        internal SongListNode? Leave()
        {
            if (!IsInFolder)
                return null;

            var folder = OpenFolder;
            var outer = OuterLists.Pop();
            CurrentList = outer.Children;
            Breadcrumb = outer.Title ?? "";
            return folder;
        }

        /// <summary>The keys of the open folders, outermost first.</summary>
        internal IReadOnlyList<string> CapturePath()
        {
            if (_pathAfterRebuild != null)
                return _pathAfterRebuild;

            var outerLists = OuterLists.Reverse().ToList();
            var path = new List<string>(outerLists.Count);

            for (int index = 0; index < outerLists.Count; index++)
            {
                var innerList = index + 1 < outerLists.Count
                    ? outerLists[index + 1].Children
                    : CurrentList;
                var key = GetFolderKey(FindFolder(outerLists[index].Children, innerList));
                if (key == null)
                    break;
                path.Add(key);
            }

            return path;
        }

        /// <summary>
        /// Shows the top level and opens the folders of the path again, as far as they
        /// still exist.
        /// </summary>
        internal void RestorePath(IReadOnlyList<string> path, List<SongListNode> topLevel)
        {
            ShowTopLevel(topLevel);
            foreach (var key in path)
            {
                var folder = CurrentList!.FirstOrDefault(node =>
                    StringComparer.Ordinal.Equals(GetFolderKey(node), key));
                if (folder == null)
                    break;

                Open(folder);
            }
        }

        private static SongListNode? FindFolder(List<SongListNode> nodes, List<SongListNode>? content) =>
            nodes.FirstOrDefault(node =>
                node.Type == NodeType.Box && ReferenceEquals(node.Children, content));

        /// <summary>Finds a folder again after the library was rebuilt. Null for other nodes.</summary>
        internal static string? GetFolderKey(SongListNode? node)
        {
            if (node?.Group is { } group)
                return group.Key;

            if (node?.Type != NodeType.Box
                || !SongPathIdentity.TryNormalize(node.DirectoryPath, out var path))
            {
                return null;
            }

            return path;
        }
    }
}
