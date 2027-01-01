#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The Chart author window and the author line of the CX Neon song select (DTXCX-87) drawn on
/// a real device with the bundled skin. With <c>DTXMANIACX_NEON_SONG_SELECT_FRAMES</c> set to
/// a folder, the frames are also saved there as PNG files.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonAuthorWindowGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_SONG_SELECT_FRAMES";
    private const string LongName = "A chart author with a name of forty char";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "author-frames");
    private static readonly Color[] Jackets = { Color.Red, Color.Lime, Color.Blue, Color.Yellow };

    [GraphicsFact]
    public void Draw_OnASong_ShouldShowItsJacketTheAuthorsAndTheCheckMark()
    {
        using var drawn = Draw("window-song", Library(), window => { });

        var areas = drawn.Areas;
        Assert.Equal(Color.Red, drawn.At(SongSelectionNeonLayout.AuthorWindow.Picture(areas.Panel, true).Center));
        Assert.Equal(NeonPalette.WindowStepEdge, drawn.At(new Point(areas.NextTarget!.Value.X, areas.NextTarget.Value.Y)));
        // Only the author the song has is checked, and it is the one highlighted.
        Assert.True(drawn.HasInk(SongSelectionNeonLayout.AuthorWindow.RowIcon(areas.Rows[0]), IsGreen));
        Assert.All(areas.Rows.Skip(1), row => Assert.Equal(NeonPalette.WindowStep, drawn.At(row.X + 4, row.Center.Y)));
        Assert.All(areas.Rows.Skip(1), row =>
            Assert.False(drawn.HasInk(SongSelectionNeonLayout.AuthorWindow.RowIcon(row), IsGreen)));
    }

    [GraphicsFact]
    public void Draw_OnAFolderWithANewName_ShouldShowFourJacketsAndTheAddRow()
    {
        using var drawn = Draw("window-folder-new", Library(), window =>
        {
            window.ChangeTarget(1);
            Type(window, "drumcraft");
        });

        var picture = SongSelectionNeonLayout.AuthorWindow.Picture(drawn.Areas.Panel, true);
        for (int i = 0; i < 4; i++)
        {
            // In the order of the titles.
            Assert.Equal(
                new[] { Color.Blue, Color.Lime, Color.Yellow, Color.Red }[i],
                drawn.At(SongSelectionNeonLayout.AuthorWindow.TilePicture(picture, i).Center));
        }
        // The plus sign.
        Assert.Equal(
            NeonPalette.ChoiceLitName,
            drawn.At(SongSelectionNeonLayout.AuthorWindow.RowIcon(Assert.Single(drawn.Areas.Rows)).Center));
    }

    [GraphicsFact]
    public void Draw_OnAFolderWithoutSongs_ShouldShowThePlaceholders()
    {
        var folder = SongSelectionStageTestFactory.Box("Winter pack", Folder("Winter pack"));
        var snapshot = new SongLibrarySnapshot(1, new[] { folder }, new[] { Root }, 0, 0);
        var window = new ChartAuthorWindow(
            ChartAuthorTarget.ListFor(folder, snapshot), snapshot.RootSongs, SongAuthors.Empty);
        Assert.Empty(window.Target.Songs);

        using var drawn = Draw(
            "window-folder-empty", NeonSongSelectContent.Create(folder, 0, 100), window, snapshot.RootSongs.ToList());

        var picture = SongSelectionNeonLayout.AuthorWindow.Picture(drawn.Areas.Panel, hasSteps: false);
        Assert.All(Enumerable.Range(0, SongSelectionNeonLayout.AuthorWindow.FolderPictureCount), i =>
            Assert.Equal(
                NeonPalette.Placeholder, drawn.At(SongSelectionNeonLayout.AuthorWindow.TilePicture(picture, i).Center)));
    }

    [GraphicsFact]
    public void Draw_MoreThanFiveLongNamesAndAMessage_ShouldKeepEverythingInsideTheWindow()
    {
        var authors = Library();
        int id = 100;
        foreach (var name in new[] { LongName, "漢字とかなの長い作者名をここに書いてみる漢字とかなの長い作者名", "C", "D", "E" })
            authors = authors.WithSong(Song(name, id++, "Other"), name);
        using var drawn = Draw("window-long", authors, window =>
        {
            window.MoveHighlight(1);
            window.Message = ChartAuthorWindow.CannotSaveMessage;
        });

        Assert.Equal(5, drawn.Areas.Rows.Count);
        // Nothing but the glow and the dimmed screen right of the panel.
        var panel = drawn.Areas.Panel;
        Assert.False(drawn.HasInk(new Rectangle(panel.Right + 30, panel.Y, 60, panel.Height), IsBright));
        Assert.All(drawn.Areas.Rows, row =>
            Assert.False(drawn.HasInk(new Rectangle(row.Right + 2, row.Y, panel.Right - row.Right - 4, row.Height), IsBright)));
    }

    [GraphicsFact]
    public void Draw_WithATypedNameTooLongForTheField_ShouldStayInTheField()
    {
        using var drawn = Draw("window-long-typed", Library(), window => Type(window, new string('W', 40)));

        var field = SongSelectionNeonLayout.AuthorWindow.Field(drawn.Areas.Panel);
        Assert.True(drawn.HasInk(new Rectangle(field.Right - 60, field.Y + 8, 40, field.Height - 16), IsBright));
        Assert.False(drawn.HasInk(new Rectangle(field.Right - 12, field.Y + 8, 8, field.Height - 16), IsBright));
    }

    [GraphicsTheory]
    [InlineData("short", "Signal Coast", "approvedtx")]
    [InlineData("long", "An artist with a name that alone fills the whole line", LongName)]
    [InlineData("japanese", "漢字とかなの長いアーティスト名をここに書く", "くだむ")]
    public void Draw_AuthorLineOfASong_ShouldEndWithTheLineAndKeepClearOfTheArtist(
        string name, string artist, string author)
    {
        var song = Song("Solar Veil", 1);
        song.DatabaseSong!.Artist = artist;
        using var drawn = Draw(
            $"author-line-{name}", NeonSongSelectContent.Create(song, 0, 100, author: author), null, null);

        // The pencil and the name end at 681 like the panel, with a gap before them.
        Assert.False(drawn.HasInk(new Rectangle(683, 158, 4, 20), IsBright));
        Assert.True(drawn.HasInk(new Rectangle(660, 158, 22, 20), IsAuthorText));
        var firstText = Enumerable.Range(380, 301).First(x =>
            drawn.HasInk(new Rectangle(x, 158, 1, 20), IsAuthorText));
        Assert.False(drawn.HasInk(new Rectangle(firstText - 41, 160, 9, 16), IsBright));
    }

    [GraphicsFact]
    public void Draw_AuthorLineOfAFolder_ShouldFollowItsCounts()
    {
        var folder = SongSelectionStageTestFactory.Box("Winter pack", Folder("Winter pack"), Song("Evergreen", 1));

        using var drawn = Draw(
            "author-line-folder", NeonSongSelectContent.Create(folder, 0, 100, author: "ApproveDTX"), null, null);

        Assert.True(drawn.HasInk(new Rectangle(348, 158, 333, 20), IsAuthorText));
        Assert.False(drawn.HasInk(new Rectangle(683, 158, 4, 20), IsBright));
    }

    private static bool IsGreen(Color color) => color.G > 150 && color.R < 160 && color.B < 110;
    private static bool IsBright(Color color) => color.R > 150 && color.G > 150;
    private static bool IsAuthorText(Color color) =>
        Math.Abs(color.R - 168) < 12 && color.G > 230 && color.B > 235;

    private static readonly SongListNode[] Songs =
    {
        Song("Solar Veil", 0), Song("Evergreen", 1), Song("Blue Shift", 2), Song("Last Light", 3),
        Song("Paper Lanterns", 4, "Other")
    };

    private static SongAuthors Library() => SongAuthors.Empty
        .WithSong(Songs[0], "approvedtx")
        .WithSong(Songs[1], "jumprocks1")
        .WithSong(Songs[2], "くだむ")
        .WithSong(Songs[3], "jumprocks1");

    private static void Type(ChartAuthorWindow window, string text)
    {
        window.UpdateOpeningKey(isDown: false);
        foreach (char character in text)
            window.Type(character);
    }

    private static Drawn Draw(string frame, SongAuthors authors, Action<ChartAuthorWindow> change)
    {
        var library = Songs.Concat(authors.Songs
            .Where(entry => entry.Key.Contains($"{Path.DirectorySeparatorChar}Other{Path.DirectorySeparatorChar}"))
            .Select((entry, i) => SongAt(entry.Value, 100 + i, Path.GetDirectoryName(entry.Key)!)))
            .ToList();
        var snapshot = new SongLibrarySnapshot(1, library, new[] { Root }, library.Count, library.Count);
        var window = new ChartAuthorWindow(ChartAuthorTarget.ListFor(Songs[0], snapshot), library, authors);
        change(window);
        return Draw(
            frame, NeonSongSelectContent.Create(Songs[0], 0, 100, author: authors.Of(Songs[0])), window, library);
    }

    private static Drawn Draw(
        string frame, NeonSongSelectContent content, ChartAuthorWindow? window, List<SongListNode>? library)
    {
        var rig = new NeonRig();
        var loader = new FakeBackgroundAssetLoader();
        var list = new SongListDisplay();
        var view = NeonSongSelectView.TryCreate(
            rig.Resources, rig.Device, rig.Graphics.Object, list, new PreviewImagePanel(),
            new Dictionary<Keys, InputCommandType>(), assetLoader: loader);
        Assert.NotNull(view);
        list.ShowList(library ?? new List<SongListNode>(), 0);
        view!.SetContent(content);
        var state = new NeonViewState(
            SongSelectionTab.AllSongs, KeyboardHints: true, Captions: false, GuideOpen: false,
            OverlayOpen: window != null, FilterSummary: "", Message: null, PlaySpeed: null, AuthorWindow: window);
        view.Update(0.0, state);
        foreach (var request in loader.TextureRequests)
        {
            int color = int.Parse(Path.GetFileNameWithoutExtension(request.ResolvePath())!);
            Assert.True(request.Complete(rig.Resources.CreateTextureFromColor(Jackets[color % Jackets.Length])));
        }
        var pixels = rig.Draw(view.Draw);

        // Begin throws when the view left a batch open.
        rig.Batch.Begin();
        rig.Batch.End();
        var target = Environment.GetEnvironmentVariable(FramesVariable);
        if (!string.IsNullOrEmpty(target))
            rig.Save(Path.Combine(target, $"{frame}.png"));
        view.Release();
        return new Drawn(
            rig, pixels, window == null
                ? default
                : SongSelectionNeonLayout.AuthorWindow.GetAreas(
                    window.VisibleRowCount, window.Message != null, window.HasSeveralTargets));
    }

    private static string Folder(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    private static SongListNode Song(string title, int jacket, string folder = "Winter pack") =>
        SongAt(title, jacket, Folder(folder, title));

    private static SongListNode SongAt(string title, int jacket, string directory)
    {
        Directory.CreateDirectory(directory);
        var picture = Path.Combine(directory, $"{jacket}.png");
        if (!File.Exists(picture))
            File.WriteAllBytes(picture, Array.Empty<byte>());
        var chart = new SongChart
        {
            FilePath = Path.Combine(directory, "1.dtx"),
            HasDrumChart = true,
            DrumLevel = 735,
            DifficultyLevel = 3,
            DifficultyLabel = "EXTREME",
            PreviewImage = $"{jacket}.png"
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = new SongEntity
            {
                Id = jacket + 1,
                Title = title,
                Artist = "Signal Coast",
                Charts = new List<SongChart> { chart }
            },
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = directory
        };
    }

    private sealed record Drawn(NeonRig Rig, Color[] Pixels, ChartAuthorWindowAreas Areas) : IDisposable
    {
        public Color At(int x, int y) => NeonRig.At(Pixels, x, y);
        public Color At(Point point) => At(point.X, point.Y);

        public bool HasInk(Rectangle area, Func<Color, bool> isInk)
        {
            for (int y = area.Top; y < area.Bottom; y++)
            {
                for (int x = area.Left; x < area.Right; x++)
                {
                    if (isInk(At(x, y)))
                        return true;
                }
            }
            return false;
        }

        public void Dispose() => Rig.Dispose();
    }
}
