using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;

namespace DTXMania.Game.Lib.Song;

/// <summary>
/// The result of matching an online library list against the applied library
/// (DTXCX-85, spec section 4): which local song each list song is, and the list's
/// authors by local chart file.
/// </summary>
internal sealed class LatestSongsMatching
{
    internal LatestSongsMatching(
        OnlineSongList list,
        IReadOnlyDictionary<OnlineSong, SongListNode> localSongs,
        IReadOnlyDictionary<string, string> onlineAuthors)
    {
        List = list;
        LocalSongs = localSongs;
        OnlineAuthors = onlineAuthors;
    }

    internal OnlineSongList List { get; }

    /// <summary>The library node each downloaded list song matches.</summary>
    internal IReadOnlyDictionary<OnlineSong, SongListNode> LocalSongs { get; }

    /// <summary>The list's authors by local chart file, newest list song first.</summary>
    internal IReadOnlyDictionary<string, string> OnlineAuthors { get; }

    internal SongListNode? LocalSongOf(OnlineSong song) =>
        LocalSongs.TryGetValue(song, out var local) ? local : null;
}

/// <summary>
/// Matches an online library list against the applied library and builds the rows of the
/// Latest songs tab (DTXCX-85, spec section 4). Pure: it reads the library and never
/// changes its nodes.
/// </summary>
internal static class LatestSongsBuilder
{
    internal const int MaxCharts = 5;

    // "within 0.01", with a little room for binary floating point.
    private const double BpmTolerance = 0.01 + 1e-9;

    private readonly record struct LocalChart(SongListNode Song, SongChart Chart);

    /// <summary>
    /// Finds the local song of each list song by any chart of the same file size, drum
    /// level and BPM (within 0.01), and gives the list's authors by local chart file.
    /// Charts whose files are gone do not match. A local song stays with the newer list
    /// song when two match it.
    /// </summary>
    internal static LatestSongsMatching Match(
        OnlineSongList list,
        IEnumerable<SongListNode> rootNodes)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(rootNodes);

        // Only these file sizes can ever match.
        var wantedSizes = new HashSet<long>();
        foreach (var onlineSong in list.Songs)
        {
            foreach (var chart in onlineSong.Charts)
                wantedSizes.Add(chart.Bytes);
        }

        var bySize = new Dictionary<long, List<LocalChart>>();
        var seenSongs = new HashSet<SongListNode>();
        var seenSongIds = new HashSet<int>();
        void Visit(IEnumerable<SongListNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Type == NodeType.Box)
                {
                    Visit(node.Children);
                    continue;
                }
                if (node.Type != NodeType.Score)
                    continue;

                int songId = node.DatabaseSongId ?? node.DatabaseSong?.Id ?? 0;
                if (songId > 0)
                {
                    if (!seenSongIds.Add(songId))
                        continue;
                }
                else if (!seenSongs.Add(node))
                {
                    continue;
                }

                foreach (var chart in RawChartsOf(node))
                {
                    if (!wantedSizes.Contains(chart.FileSize)
                        || !SongPathIdentity.TryNormalize(chart.FilePath, out _))
                    {
                        continue;
                    }
                    if (!bySize.TryGetValue(chart.FileSize, out var candidates))
                    {
                        candidates = new List<LocalChart>();
                        bySize[chart.FileSize] = candidates;
                    }
                    candidates.Add(new LocalChart(node, chart));
                }
            }
        }
        Visit(rootNodes);

        var localSongs = new Dictionary<OnlineSong, SongListNode>();
        var onlineAuthors = new Dictionary<string, string>(SongPathIdentity.LegacyAliasComparer);
        var filesBySong = new Dictionary<SongListNode, IReadOnlyList<string>>();
        foreach (var onlineSong in list.Songs)
        {
            SongListNode? matched = null;
            foreach (var onlineChart in onlineSong.Charts)
            {
                if (!bySize.TryGetValue(onlineChart.Bytes, out var candidates))
                    continue;

                foreach (var candidate in candidates)
                {
                    if (candidate.Chart.DrumLevel == onlineChart.Level
                        && Math.Abs(candidate.Chart.Bpm - onlineSong.Bpm) <= BpmTolerance)
                    {
                        matched = candidate.Song;
                        break;
                    }
                }
                if (matched != null)
                    break;
            }

            if (matched == null)
                continue;

            localSongs[onlineSong] = matched;
            if (!filesBySong.TryGetValue(matched, out var files))
                filesBySong[matched] = files = SongAuthors.ChartFilesOf(matched);
            var author = SongAuthors.CleanName(onlineSong.Author);
            foreach (var file in files)
                onlineAuthors.TryAdd(file, author);
        }

        return new LatestSongsMatching(list, localSongs, onlineAuthors);
    }

    /// <summary>
    /// One row for each list song, newest first, each carrying its list song. A downloaded
    /// song is a view of its library node with all its charts; a song that is not
    /// downloaded is an in-memory node with its charts and no file path.
    /// </summary>
    internal static List<SongListNode> BuildRows(LatestSongsMatching matching)
    {
        ArgumentNullException.ThrowIfNull(matching);

        var rows = new List<SongListNode>(matching.List.Songs.Count);
        foreach (var onlineSong in matching.List.Songs)
        {
            rows.Add(matching.LocalSongOf(onlineSong) is { } local
                ? CreateDownloadedRow(local, onlineSong)
                : CreateOnlineRow(onlineSong));
        }
        return rows;
    }

    /// <summary>
    /// The chart entities a song offers, before path cleaning and sorting: the warm
    /// rebuild's existing charts, else the song's charts, else its primary chart. Same
    /// choice as <see cref="SongAuthors.ChartEntitiesOf"/>.
    /// </summary>
    private static IEnumerable<SongChart> RawChartsOf(SongListNode song)
    {
        IEnumerable<SongChart>? charts = song.ExistingCharts ?? song.DatabaseSong?.Charts;
        bool any = false;
        if (charts != null)
        {
            foreach (var chart in charts)
            {
                any = true;
                yield return chart;
            }
        }
        if (!any && song.DatabaseChart is { } only)
            yield return only;
    }

    private static SongListNode CreateDownloadedRow(SongListNode local, OnlineSong onlineSong)
    {
        var charts = SongGroupBuilder.SlotCharts(local);
        var row = SongGroupBuilder.CreateView(
            local, charts, Enumerable.Range(0, charts.Count).ToArray());
        row.OnlineSong = onlineSong;
        return row;
    }

    private static SongListNode CreateOnlineRow(OnlineSong onlineSong)
    {
        var charts = new List<SongChart>(Math.Min(onlineSong.Charts.Count, MaxCharts));
        for (int index = 0; index < onlineSong.Charts.Count && index < MaxCharts; index++)
        {
            var onlineChart = onlineSong.Charts[index];
            var laneCounts = new int[10];
            int totalNotes = 0;
            for (int lane = 0; lane < laneCounts.Length; lane++)
            {
                int count = lane < onlineChart.Notes.Count ? onlineChart.Notes[lane] : 0;
                laneCounts[lane] = count;
                totalNotes += count;
            }

            charts.Add(new SongChart
            {
                FilePath = "",
                FileSize = onlineChart.Bytes,
                DifficultyLevel = index + 1,
                DifficultyLabel = SongChartHelper.CapDifficultyLabel(onlineChart.Label),
                Bpm = onlineSong.Bpm,
                Duration = onlineSong.Seconds,
                DrumLevel = onlineChart.Level,
                DrumLevelDec = 0,
                HasDrumChart = true,
                DrumNoteCount = totalNotes,
                DrumLaneNoteCounts = laneCounts
            });
        }

        var song = new Entities.Song
        {
            Title = onlineSong.Title,
            Artist = onlineSong.Artist,
            Charts = charts
        };
        foreach (var chart in charts)
            chart.Song = song;

        var node = new SongListNode
        {
            Type = NodeType.Score,
            Title = onlineSong.Title,
            BreadcrumbPath = onlineSong.Title,
            DatabaseSong = song,
            DatabaseSongId = null,
            DatabaseChart = charts.Count > 0 ? charts[0] : null,
            ExistingCharts = charts.ToArray(),
            OnlineSong = onlineSong
        };
        for (int slot = 0; slot < charts.Count; slot++)
            node.DifficultyLabels[slot] = SongChartHelper.GetDisplayName(charts[slot]);
        return node;
    }
}
