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

    private readonly record struct LocalKey(long Size, int Level);

    private readonly record struct LocalChart(SongListNode Song, SongChart Chart, int Order);

    /// <summary>
    /// Finds the local song of each list song by any chart of the same file size, drum
    /// level and BPM (within 0.01), and gives the list's authors by local chart file.
    /// Charts whose files are gone do not match. A local song stays with the newer list
    /// song when two match it.
    /// </summary>
    internal static LatestSongsMatching Match(
        OnlineSongList list,
        IEnumerable<SongListNode> rootNodes) =>
        Match(list, rootNodes, out _);

    /// <summary>
    /// Same as <see cref="Match(OnlineSongList, IEnumerable{SongListNode})"/> and reports
    /// how many local chart candidates were compared by BPM (same size and drum level, in
    /// the narrow BPM range); tests use it to guard additive matching work.
    /// </summary>
    internal static LatestSongsMatching Match(
        OnlineSongList list,
        IEnumerable<SongListNode> rootNodes,
        out int candidatesChecked)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(rootNodes);
        candidatesChecked = 0;

        // Only these file sizes can ever match.
        var wantedSizes = new HashSet<long>();
        foreach (var onlineSong in list.Songs)
        {
            foreach (var chart in onlineSong.Charts)
                wantedSizes.Add(chart.Bytes);
        }

        var bySlot = new Dictionary<LocalKey, List<LocalChart>>();
        var seenSongs = new HashSet<SongListNode>();
        var seenSongIds = new HashSet<int>();
        int chartOrder = 0;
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
                    var key = new LocalKey(chart.FileSize, chart.DrumLevel);
                    if (!bySlot.TryGetValue(key, out var candidates))
                    {
                        candidates = new List<LocalChart>();
                        bySlot[key] = candidates;
                    }
                    candidates.Add(new LocalChart(node, chart, chartOrder++));
                }
            }
        }
        Visit(rootNodes);

        foreach (var candidates in bySlot.Values)
        {
            if (candidates.Count > 1)
                candidates.Sort(CompareByBpm);
        }

        int checks = 0;
        var localSongs = new Dictionary<OnlineSong, SongListNode>();
        var onlineAuthors = new Dictionary<string, string>(SongPathIdentity.LegacyAliasComparer);
        var filesBySong = new Dictionary<SongListNode, IReadOnlyList<string>>();
        foreach (var onlineSong in list.Songs)
        {
            SongListNode? matched = null;
            foreach (var onlineChart in onlineSong.Charts)
            {
                if (!bySlot.TryGetValue(
                        new LocalKey(onlineChart.Bytes, onlineChart.Level), out var candidates))
                {
                    continue;
                }

                if (FindCandidate(candidates, onlineSong.Bpm, ref checks) is { } candidate)
                {
                    matched = candidate.Song;
                    break;
                }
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

        candidatesChecked = checks;
        return new LatestSongsMatching(list, localSongs, onlineAuthors);
    }

    private static int CompareByBpm(LocalChart first, LocalChart second)
    {
        int order = first.Chart.Bpm.CompareTo(second.Chart.Bpm);
        return order != 0 ? order : first.Order.CompareTo(second.Order);
    }

    /// <summary>
    /// Finds the earliest local chart of one size and level whose BPM is within the
    /// tolerance. The bucket is sorted by BPM, so only charts in that narrow range are
    /// inspected; unrelated same-size charts cost a binary search.
    /// </summary>
    private static LocalChart? FindCandidate(List<LocalChart> candidates, double bpm, ref int checks)
    {
        double low = bpm - BpmTolerance;
        double high = bpm + BpmTolerance;
        int start = 0;
        int end = candidates.Count;
        while (start < end)
        {
            int middle = start + (end - start) / 2;
            if (candidates[middle].Chart.Bpm.CompareTo(low) < 0)
                start = middle + 1;
            else
                end = middle;
        }

        LocalChart? best = null;
        for (int index = start; index < candidates.Count; index++)
        {
            double candidateBpm = candidates[index].Chart.Bpm;
            if (candidateBpm.CompareTo(high) > 0)
                break;
            checks++;
            if (Math.Abs(candidateBpm - bpm) <= BpmTolerance
                && (best is not { } found || candidates[index].Order < found.Order))
            {
                best = candidates[index];
            }
        }
        return best;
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
