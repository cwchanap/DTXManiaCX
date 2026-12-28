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

    private static readonly SongListNode[] Songs =
    {
        Song("Ember Road"), Song("Evergreen"), Song("Hollow Pines"),
        Song("漢字とかなの長い曲名をここに書いてみる漢字とかなの長い曲名をここに書いてみる"), Song("Satellite Kids")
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

    private static Color[] Draw(
        string frame, int song, Action<ChartAuthorWindow> change, out ChartAuthorWindowAreas areas,
        string firstAuthor = "approvedtx")
    {
        using var rig = new NeonRig();
        var font = rig.Resources.LoadFont("Arial", 16, FontStyle.Regular);
        var fallback = rig.Resources.LoadFont("BIZUDPGothic", 16, FontStyle.Regular);
        using var white = new Texture2D(rig.Device, 1, 1);
        white.SetData(new[] { Color.White });
        var authors = SongAuthors.Empty
            .WithSong(Songs[0], firstAuthor).WithSong(Songs[1], "jumprocks1").WithSong(Songs[2], "くだむ");
        var library = new SongLibrarySnapshot(1, Songs, new[] { Root }, Songs.Length, Songs.Length);
        var window = new ChartAuthorWindow(ChartAuthorTarget.ListFor(Songs[song], library), Songs, authors);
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

    private static SongListNode Song(string title)
    {
        var chart = new SongChart
        {
            FilePath = Path.Combine(Root, "Pack", title, "1.dtx"),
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
