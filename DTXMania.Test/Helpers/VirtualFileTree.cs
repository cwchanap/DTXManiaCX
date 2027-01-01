using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DTXMania.Test.Helpers;

/// <summary>
/// In-memory exact-case file tree for chart-picture lookup tests. Directories
/// exist only under their exact spelling and listing a directory that does not
/// exist throws, so case-insensitive fallback runs deterministically on
/// case-insensitive hosts (macOS, Windows) as well as case-sensitive ones.
/// </summary>
internal sealed class VirtualFileTree
{
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unlistable = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _children = new(StringComparer.Ordinal);

    public VirtualFileTree AddFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!_files.Add(fullPath))
            return this;

        var directory = Path.GetDirectoryName(fullPath);
        AddChild(directory, Path.GetFileName(fullPath));
        while (!string.IsNullOrEmpty(directory))
        {
            var parent = Path.GetDirectoryName(directory);
            if (string.IsNullOrEmpty(parent))
                break;

            AddChild(parent, Path.GetFileName(directory));
            directory = parent;
        }

        return this;
    }

    public VirtualFileTree WithoutListing(string directory)
    {
        _unlistable.Add(Path.GetFullPath(directory));
        return this;
    }

    public bool Exists(string path) => _files.Contains(path);

    public bool DirectoryExists(string path) => _children.ContainsKey(path);

    public IEnumerable<string> ListEntries(string directory)
    {
        if (_unlistable.Contains(directory))
            throw new UnauthorizedAccessException(directory);

        if (_children.TryGetValue(directory, out var children))
            return children.Select(name => Path.Combine(directory, name));

        throw new DirectoryNotFoundException(directory);
    }

    private void AddChild(string? directory, string? name)
    {
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(name))
            return;

        if (!_children.TryGetValue(directory, out var children))
        {
            children = new List<string>();
            _children[directory] = children;
        }

        if (!children.Contains(name, StringComparer.Ordinal))
            children.Add(name);
    }
}
