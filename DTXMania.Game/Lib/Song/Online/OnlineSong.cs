using System;
using System.Collections.Generic;

namespace DTXMania.Game.Lib.Song.Online;

/// <summary>
/// One chart of an online library song (DTXCX-85, spec section 3). <see cref="Level"/>
/// is the raw <c>#DLEVEL</c> and <see cref="Notes"/> keeps the ten lanes in the game's
/// lane order (LC, HH, LP, SN, HT, BD, LT, FT, CY, RD).
/// </summary>
public sealed class OnlineChart
{
    public OnlineChart(string label, int level, long bytes, IReadOnlyList<int>? notes = null)
    {
        Label = label ?? string.Empty;
        Level = level;
        Bytes = bytes;

        var laneCounts = new int[10];
        if (notes != null)
        {
            for (var lane = 0; lane < laneCounts.Length && lane < notes.Count; lane++)
                laneCounts[lane] = notes[lane];
        }
        Notes = laneCounts;
    }

    public string Label { get; }
    public int Level { get; }
    public long Bytes { get; }
    public IReadOnlyList<int> Notes { get; }
}

/// <summary>
/// One song in the online library's answer (DTXCX-85, spec section 3).
/// </summary>
public sealed class OnlineSong
{
    public OnlineSong(
        string id,
        string title,
        string artist,
        string author,
        DateOnly published,
        double bpm,
        int seconds,
        long bytes,
        bool hasImage,
        bool hasPreview,
        IReadOnlyList<OnlineChart> charts)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        Title = title ?? string.Empty;
        Artist = artist ?? string.Empty;
        Author = author ?? string.Empty;
        Published = published;
        Bpm = bpm;
        Seconds = seconds;
        Bytes = bytes;
        HasImage = hasImage;
        HasPreview = hasPreview;
        Charts = charts ?? Array.Empty<OnlineChart>();
    }

    public string Id { get; }
    public string Title { get; }
    public string Artist { get; }
    public string Author { get; }
    public DateOnly Published { get; }
    public double Bpm { get; }
    public int Seconds { get; }
    public long Bytes { get; }
    public bool HasImage { get; }
    public bool HasPreview { get; }
    public IReadOnlyList<OnlineChart> Charts { get; }
}
