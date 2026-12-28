#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The Chart author window of NX skins (DTXCX-87) drawn on a real device. With
/// <c>DTXMANIACX_NEON_SONG_SELECT_FRAMES</c> set to a folder, the frames are saved there.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NxAuthorWindowGraphicsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "nx-author-frames");
    private static readonly Color Panel = new(28, 28, 32);
    private static readonly Color Row = new(40, 40, 50);
    private static readonly Color Lit = new(60, 60, 80);

    private static readonly string[] Titles =
    {
        "Ember Road", "Evergreen", "Hollow Pines",
        "漢字とかなの長い曲名をここに書いてみる漢字とかなの長い曲名をここに書いてみる", "Satellite Kids"
    };

    [GraphicsFact]
    public void Draw_OnASong_ShouldShowTheAuthorsAndTheCheckMark()
    {
        var pixels = Draw("nx-window-song", 0, _ => { }, out var areas);

        Assert.Equal(Lit, NeonRig.At(pixels, areas.Rows[0].X + 2, areas.Rows[0].Y + 2));
        Assert.All(areas.Rows.Skip(1), row => Assert.Equal(Row, NeonRig.At(pixels, row.X + 2, row.Y + 2)));
        Assert.True(IsInked(pixels, SongSelectionUILayout.AuthorWindow.CheckMark(areas.Rows[0]), Panel));
        Assert.False(IsInked(pixels, SongSelectionUILayout.AuthorWindow.CheckMark(areas.Rows[1]), Panel));
        Assert.True(IsInked(pixels, areas.Rows[2], Row));
    }

    [GraphicsFact]
    public void Draw_LongNamesAndAMessage_ShouldKeepTextInItsPlace()
    {
        var pixels = Draw("nx-window-long", 3, window =>
        {
            window.UpdateOpeningKey(isDown: false);
            foreach (char character in new string('W', 40))
                window.Type(character);
            window.Message = ChartAuthorWindow.CannotSaveMessage;
        }, out var areas);

        // Between the title and the right arrow, and right of the field and the row.
        Assert.False(IsInked(pixels, new Rectangle(870, 236, 10, 26), Panel));
        Assert.False(IsInked(pixels, new Rectangle(902, 278, 36, 80), Panel));
        Assert.True(IsInked(pixels, SongSelectionUILayout.AuthorWindow.MessageLine, Panel));
        Assert.Single(areas.Rows);
    }

    [GraphicsFact]
    public void Draw_OnAFolderWithALongName_ShouldStillShowItsSongCount()
    {
        var line = SongSelectionUILayout.AuthorWindow.TargetLine;
        // The end of the count, just before the right arrow.
        var count = new Rectangle(820, line.Y, 50, line.Height);

        var ordinary = Draw("nx-window-folder", 0, window => window.ChangeTarget(1), out _);
        var longName = Draw(
            "nx-window-folder-long", 0, window => window.ChangeTarget(1), out _, folder: new string('W', 60));

        Assert.True(IsInked(ordinary, count, Panel));
        Assert.Equal(Crop(ordinary, count), Crop(longName, count));
        Assert.False(IsInked(longName, new Rectangle(870, line.Y, 10, line.Height), Panel));
    }

    [GraphicsFact]
    public void Draw_AnAuthorOfFortyCharacters_ShouldUseTheWidthUpToTheCount()
    {
        const string ordinary = "The Longest Chart Author Name In Forty C";
        var pixels = Draw("nx-window-forty", 0, _ => { }, out var areas, ordinary);
        var row = areas.Rows[1];
        // The count is one digit wide, so the name may end 12 px before it.
        Assert.True(IsInked(pixels, new Rectangle(row.Right - 60, row.Y + 2, 24, row.Height - 4), Lit));

        pixels = Draw("nx-window-forty-wide", 0, _ => { }, out areas, new string('W', 40));
        row = areas.Rows[1];
        Assert.False(IsInked(pixels, new Rectangle(row.Right - 29, row.Y + 2, 8, row.Height - 4), Lit));
    }

    private static bool IsInked(Color[] pixels, Rectangle area, Color ground) =>
        Enumerable.Range(area.Y, area.Height).Any(y =>
            Enumerable.Range(area.X, area.Width).Any(x => NeonRig.At(pixels, x, y) != ground));

    private static Color[] Crop(Color[] pixels, Rectangle area) =>
        Enumerable.Range(area.Y, area.Height)
            .SelectMany(y => Enumerable.Range(area.X, area.Width).Select(x => NeonRig.At(pixels, x, y)))
            .ToArray();

    private static Color[] Draw(
        string frame, int song, Action<ChartAuthorWindow> change, out ChartAuthorWindowAreas areas,
        string firstAuthor = "approvedtx", string folder = "Pack")
    {
        var songs = Titles.Select(title => Song(title, folder)).ToArray();
        using var rig = new NeonRig();
        var font = rig.Resources.LoadFont("Arial", 16, FontStyle.Regular);
        var fallback = rig.Resources.LoadFont("BIZUDPGothic", 16, FontStyle.Regular);
        using var white = new Texture2D(rig.Device, 1, 1);
        white.SetData(new[] { Color.White });
        var authors = SongAuthors.Empty
            .WithSong(songs[0], firstAuthor).WithSong(songs[1], "jumprocks1").WithSong(songs[2], "くだむ");
        var library = new SongLibrarySnapshot(1, songs, new[] { Root }, songs.Length, songs.Length);
        var window = new ChartAuthorWindow(ChartAuthorTarget.ListFor(songs[song], library), songs, authors);
        change(window);
        using var view = new NxAuthorWindow(
            white, font, fallback, rig.Resources.LoadOptionalTexture(TexturePath.UiIcons))
        { Window = window };

        view.Activate();
        rig.Draw(batch =>
        {
            batch.Begin();
            view.Draw(batch, 0.0);
            batch.End();
        });
        var target = Environment.GetEnvironmentVariable("DTXMANIACX_NEON_SONG_SELECT_FRAMES");
        if (!string.IsNullOrEmpty(target))
            rig.Save(Path.Combine(target, $"{frame}.png"));
        areas = SongSelectionUILayout.AuthorWindow.GetAreas(window.VisibleRowCount, window.HasSeveralTargets);
        return rig.FramePixels();
    }

    private static SongListNode Song(string title, string folder)
    {
        var chart = new SongChart
        {
            FilePath = Path.Combine(Root, folder, title, "1.dtx"),
            HasDrumChart = true,
            DrumLevel = 50
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = new SongEntity { Title = title, Charts = new List<SongChart> { chart } },
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = Path.GetDirectoryName(chart.FilePath)
        };
    }
}
