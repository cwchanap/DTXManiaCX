using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DTXMania.Game.Lib.Song.Online;

/// <summary>
/// The online library's answer as immutable data (DTXCX-85, spec sections 1 and 3):
/// songs newest first, reading the JSON and deciding whether it is a valid list.
/// </summary>
public sealed class OnlineSongList
{
    private static readonly Regex IdPattern =
        new(@"\A[a-z0-9-]+\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public OnlineSongList(IEnumerable<OnlineSong> songs)
    {
        ArgumentNullException.ThrowIfNull(songs);
        // OrderByDescending is stable, so songs of the same day keep the answer's order.
        Songs = songs.OrderByDescending(song => song.Published).ToArray();
    }

    public IReadOnlyList<OnlineSong> Songs { get; }

    /// <summary>
    /// Reads the answer. A JSON object with a <c>songs</c> array is valid, even when the
    /// array is empty; a song without a usable id or without charts is left out.
    /// </summary>
    public static bool TryParse(string? json, out OnlineSongList? list)
    {
        list = null;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;
            if (!document.RootElement.TryGetProperty("songs", out var songsElement)
                || songsElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var songs = new List<OnlineSong>();
            foreach (var element in songsElement.EnumerateArray())
            {
                if (TryReadSong(element, out var song))
                    songs.Add(song!);
            }
            list = new OnlineSongList(songs);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadSong(JsonElement element, out OnlineSong? song)
    {
        song = null;
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        var id = ReadString(element, "id");
        if (string.IsNullOrEmpty(id) || !IdPattern.IsMatch(id))
            return false;

        if (!element.TryGetProperty("charts", out var chartsElement)
            || chartsElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        var charts = ReadCharts(chartsElement);
        if (charts.Count == 0)
            return false;

        song = new OnlineSong(
            id,
            ReadString(element, "title"),
            ReadString(element, "artist"),
            ReadString(element, "author"),
            ReadDate(element, "published"),
            ReadDouble(element, "bpm"),
            ReadInt(element, "seconds"),
            ReadLong(element, "bytes"),
            ReadBool(element, "image"),
            ReadBool(element, "preview"),
            charts);
        return true;
    }

    private static List<OnlineChart> ReadCharts(JsonElement chartsElement)
    {
        var charts = new List<OnlineChart>();
        foreach (var element in chartsElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
                continue;
            charts.Add(new OnlineChart(
                ReadString(element, "label"),
                ReadInt(element, "level"),
                ReadLong(element, "bytes"),
                ReadNotes(element)));
        }
        return charts;
    }

    private static int[] ReadNotes(JsonElement chart)
    {
        var notes = new int[10];
        if (!chart.TryGetProperty("notes", out var notesElement)
            || notesElement.ValueKind != JsonValueKind.Array)
        {
            return notes;
        }

        var lane = 0;
        foreach (var value in notesElement.EnumerateArray())
        {
            if (lane >= notes.Length)
                break;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count))
                notes[lane] = count;
            lane++;
        }
        return notes;
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
                ? number
                : 0;

    private static long ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var number)
                ? number
                : 0;

    private static double ReadDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number)
                ? number
                : 0;

    private static bool ReadBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
            return false;
        return value.ValueKind == JsonValueKind.True;
    }

    private static DateOnly ReadDate(JsonElement element, string name)
    {
        var text = ReadString(element, name);
        if (string.IsNullOrEmpty(text))
            return DateOnly.MinValue;
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        return DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            ? date
            : DateOnly.MinValue;
    }
}
