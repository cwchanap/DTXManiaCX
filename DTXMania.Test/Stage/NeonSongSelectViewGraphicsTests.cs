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
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The By level and By artist tabs of the CX Neon song select (DTXCX-98) drawn on a real
/// device with the bundled skin. With <c>DTXMANIACX_NEON_SONG_SELECT_FRAMES</c> set to a
/// folder, the four mockup states are also saved there as PNG files.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonSongSelectViewGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_SONG_SELECT_FRAMES";

    private static readonly Color[] Jackets = { Color.Red, Color.Lime, Color.Blue, Color.Yellow };

    [GraphicsTheory]
    [InlineData(SongSelectionTab.ByLevel, "Level 7.00 – 7.49", null)]
    [InlineData(SongSelectionTab.ByLevel, "Level 7.00 – 7.49", "Solar Veil")]
    [InlineData(SongSelectionTab.ByArtist, "Signal Coast", null)]
    [InlineData(SongSelectionTab.ByArtist, "Signal Coast", "Solar Veil")]
    public void Draw_MockupState_ShouldShowTheFolderOrItsSong(SongSelectionTab tab, string folderName, string? song)
    {
        using var rig = new NeonRig();
        var loader = new FakeBackgroundAssetLoader();
        var list = new SongListDisplay { AssetLoader = loader };
        var view = NeonSongSelectView.TryCreate(
            rig.Resources, rig.Device, rig.Graphics.Object, list, new PreviewImagePanel(),
            new Dictionary<Keys, InputCommandType>());
        Assert.NotNull(view);
        var folders = tab == SongSelectionTab.ByLevel
            ? SongGroupBuilder.BuildLevelFolders(Songs())
            : SongGroupBuilder.BuildArtistFolders(Songs());
        var folder = folders.Single(node => node.Title == folderName);
        var shown = song == null ? folders : folder.Children;
        var selected = song == null ? folder : folder.Children.Single(node => node.Title == song);

        list.ShowList(shown.ToList(), shown.IndexOf(selected));
        InvokePrivateMethod(list, "UpdateBarCache");
        foreach (var request in loader.TextureRequests)
        {
            int color = int.Parse(Path.GetFileNameWithoutExtension(request.ResolvePath())!);
            Assert.True(request.Complete(rig.Resources.CreateTextureFromColor(Jackets[color % Jackets.Length])));
        }
        var open = song == null ? null : folder;
        view!.SetContent(NeonSongSelectContent.Create(selected, 0, 100, open?.Group));
        view.Update(0.0, new NeonViewState(
            tab, KeyboardHints: false, Captions: false, GuideOpen: false, OverlayOpen: false,
            FilterSummary: "", Message: null, PlaySpeed: null, OpenFolder: open));
        var pixels = rig.Draw(view.Draw);

        // Begin throws when the view left a batch open.
        rig.Batch.Begin();
        rig.Batch.End();
        if (song == null)
        {
            // The fourth picture's middle is clear of the badge too.
            for (int i = 0; i < SongListDisplay.FolderJacketCount; i++)
            {
                var at = SongSelectionNeonLayout.Folder.PictureCenter(i).ToPoint();
                var small = SongSelectionNeonLayout.Folder.SongJacket(i).Center;
                Assert.Equal(Jackets[i], NeonRig.At(pixels, at.X, at.Y));
                Assert.Equal(Jackets[i], NeonRig.At(pixels, small.X, small.Y));
            }
            var badge = SongSelectionNeonLayout.Folder.BadgeCenter.ToPoint();
            Assert.DoesNotContain(NeonRig.At(pixels, badge.X, badge.Y + 34), Jackets);
        }
        else
        {
            // The range note's box, left of its first letter.
            var note = SongSelectionNeonLayout.DifficultyHeading.RangeNote(
                SongSelectionNeonLayout.DifficultyHeading.Icon.Right, 100f);
            var inside = NeonRig.At(pixels, note.X + 6, note.Center.Y);
            Assert.Equal(tab == SongSelectionTab.ByLevel, inside == NeonPalette.RangeNoteFill);
        }

        var target = Environment.GetEnvironmentVariable(FramesVariable);
        if (!string.IsNullOrEmpty(target))
            rig.Save(Path.Combine(target, $"{tab}{(song == null ? "" : "-inside")}.png"));
        view.Release();
    }

    /// <summary>Five songs by one artist, each with an EXTREME chart from 7.00 to 7.49 and two others.</summary>
    private static List<SongListNode> Songs() =>
        new[] { "Aurora", "Break Signal", "Orbit Lines", "Solar Veil", "Tidal Lock" }
            .Select((title, i) => Song(title, i, 245 + i, 705 + i * 5, 910 + i))
            .ToList();

    private static SongListNode Song(string title, int jacket, params int[] levels)
    {
        var songDirectory = Path.Combine(Path.GetTempPath(), title);
        Directory.CreateDirectory(songDirectory);
        var picture = Path.Combine(songDirectory, $"{jacket}.png");
        if (!File.Exists(picture))
            File.WriteAllBytes(picture, Array.Empty<byte>());
        var charts = levels.Select((level, i) => new SongChart
        {
            FilePath = Path.Combine(songDirectory, $"{i}.dtx"),
            HasDrumChart = true,
            DrumLevel = level,
            DifficultyLevel = i + 1,
            DifficultyLabel = $"Chart {i}",
            PreviewImage = $"{jacket}.png"
        }).ToArray();
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = title,
            DatabaseSong = new SongEntity { Title = title, Artist = "Signal Coast", Charts = charts.ToList() },
            DatabaseChart = charts[0],
            ExistingCharts = charts,
            DirectoryPath = songDirectory
        };
    }
}
