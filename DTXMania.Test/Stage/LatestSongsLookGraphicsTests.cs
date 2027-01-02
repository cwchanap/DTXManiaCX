#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Song.Online;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI.Components;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The Latest songs look (DTXCX-85) drawn on a real device with the bundled skin:
/// the three CX Neon mockup states (01, 02, 04) and the NX one. With
/// <c>DTXMANIACX_NEON_SONG_SELECT_FRAMES</c> set to a folder, the frames are saved there.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class LatestSongsLookGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_SONG_SELECT_FRAMES";

    private static readonly (string Id, string Title, string Artist, string Author, int Day, bool Downloaded)[] Mockup =
    {
        ("comet-parade", "Comet Parade", "Lumen Row", "approvedtx", 20, false),
        ("red-line-runner", "Red Line Runner", "Overpass", "jumprocks1", 19, true),
        ("glass-harbor", "Glass Harbor", "Night Ferry", "approvedtx", 16, false),
        ("ameagari-no-machi", "雨上がりの街", "灯台ミュージック", "approvedtx", 13, false),
        ("paper-tigers", "Paper Tigers", "The Lowlights", "jumprocks1", 12, true),
        ("satellite-kids", "Satellite Kids", "Marble Arcade", "approvedtx", 9, false),
        ("ember-road", "Ember Road", "Hollow Pines", "approvedtx", 6, false)
    };

    private static OnlineSong Online(int index, bool glassDownloaded, bool allDownloaded = false)
    {
        var (id, title, artist, author, day, downloaded) = Mockup[index];
        if (index == 2)
            downloaded = glassDownloaded;
        if (allDownloaded)
            downloaded = true;
        long bytes = 11743232;
        var chartBytes = 48213 + index;
        // Downloaded is decided by the matching pass; the flag only picks the roots passed to it.
        return new OnlineSong(
            id, title, artist, author, new DateOnly(2026, 12, day), 134 + index * 10, 200, bytes, true, false,
            new[] { new OnlineChart("EXTREME", 610, chartBytes) });
    }

    private static SongListNode Local(OnlineSong song)
    {
        var chart = new SongChart
        {
            FilePath = $"/tmp/latest-{song.Id}/charts/extreme.dtx",
            FileSize = song.Charts[0].Bytes,
            DrumLevel = song.Charts[0].Level,
            Bpm = song.Bpm,
            HasDrumChart = true,
            DifficultyLevel = 3,
            DifficultyLabel = "EXTREME"
        };
        var databaseSong = new SongEntity
        {
            Title = song.Title,
            Artist = song.Artist,
            Charts = new List<SongChart> { chart }
        };
        chart.Song = databaseSong;
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = song.Title,
            DatabaseSong = databaseSong,
            DatabaseChart = chart,
            ExistingCharts = new[] { chart }
        };
    }

    private static List<SongListNode> Rows(bool glassDownloaded)
    {
        var songs = Enumerable.Range(0, Mockup.Length).Select(i => Online(i, glassDownloaded)).ToList();
        var locals = Mockup
            .Select((entry, index) => (entry, index))
            .Where(pair => pair.entry.Downloaded || pair.index == 2 && glassDownloaded)
            .Select(pair => Local(songs[pair.index]))
            .ToList();
        return LatestSongsBuilder.BuildRows(
            LatestSongsBuilder.Match(new OnlineSongList(songs), locals));
    }

    private static Color[] DrawNeon(
        bool labels, bool keyboardHints, bool glassDownloaded, out NeonRig rig, out SongListNode selected)
    {
        rig = new NeonRig();
        var rows = Rows(glassDownloaded);
        selected = rows[2];
        var list = new SongListDisplay();
        list.ShowList(rows, 2);
        var view = NeonSongSelectView.TryCreate(
            rig.Resources, rig.Device, rig.Graphics.Object, list, new PreviewImagePanel(),
            new Dictionary<Keys, InputCommandType>());
        Assert.NotNull(view);
        InvokePrivateMethod(list, "UpdateBarCache");
        view!.SetContent(NeonSongSelectContent.Create(
            selected, difficulty: 0, playSpeedPercent: 100, author: selected.OnlineSong!.Author));
        view.Update(0.0, new NeonViewState(
            SongSelectionTab.LatestSongs, KeyboardHints: keyboardHints, Captions: labels, GuideOpen: false,
            OverlayOpen: false, FilterSummary: "", Message: null, PlaySpeed: null,
            Tabs: SongSelectionTabs.AllTabs, ConfirmDimmed: !glassDownloaded));
        var pixels = rig.Draw(view.Draw);
        rig.Batch.Begin();
        rig.Batch.End();
        var target = Environment.GetEnvironmentVariable(FramesVariable);
        if (!string.IsNullOrEmpty(target))
            rig.Save(System.IO.Path.Combine(target, $"latest-{(labels ? "02" : glassDownloaded ? "04" : "01")}.png"));
        view.Release();
        return pixels;
    }

    private static int Count(Color[] pixels, Rectangle area, Func<Color, bool> match)
    {
        int count = 0;
        for (int y = Math.Max(0, area.Top); y < Math.Min(720, area.Bottom); y++)
            for (int x = Math.Max(0, area.Left); x < Math.Min(1280, area.Right); x++)
                if (match(NeonRig.At(pixels, x, y)))
                    count++;
        return count;
    }

    private static float Luminance(Color color) => color.R + color.G + color.B;

    [GraphicsFact]
    public void Draw_LatestNotDownloaded_ShouldShowGlassRowBadgeDimConfirmAndCloud()
    {
        var pixels = DrawNeon(labels: false, keyboardHints: false, glassDownloaded: false, out var rig, out var selected);
        using var rigOwner = rig;

        // The selected plate is dark blue glass, not the bright cyan plate.
        var plate = SongSelectionNeonLayout.Rows.SelectedBounds;
        var glass = NeonRig.At(pixels, plate.X + 200, plate.Y + 77);
        Assert.True(glass.R < 60 && glass.B > 80 && glass.B > glass.R + 40, $"selected interior was {glass}");
        // Its cursor is still there.
        Assert.True(NeonRig.At(pixels, plate.X - 10, plate.Y + 43).R > 230);

        // The round badge on the big picture is cyan and carries the cloud, not the check.
        var center = SongSelectionNeonLayout.SongBadge.Center.ToPoint();
        var ring = NeonRig.At(pixels, center.X, center.Y - 37);
        Assert.True(ring.G > 190 && ring.B > 210 && ring.R < 190, $"badge ring was {ring}");
        var selectedRow = new NeonRow(2, plate, 1f, true);
        var state = SongSelectionNeonLayout.Rows.LatestParts(selectedRow, captions: false).StateIcon;
        Assert.True(Count(pixels, state, c => c.B > 170 && c.G > 110 && c.R < 190) > 10,
            "the selected state icon should show the cloud");

        // The pads footer confirm plate is dimmed while the song is not downloaded.
        var confirm = NeonRig.At(pixels, 1100, 700);
        Assert.True(confirm.B < 180, $"dimmed confirm was {confirm}");
        // The downloaded plain row keeps its green left edge; the not-downloaded one does not.
        var resolved = SongSelectionNeonLayout.Rows.Resolve(200, Mockup.Length, atRest: true);
        var red = resolved.Single(row => row.SongIndex == 1);
        var comet = resolved.Single(row => row.SongIndex == 0);
        var redEdge = NeonRig.At(pixels, red.Bounds.X + 2, red.Bounds.Center.Y);
        Assert.True(redEdge.G > 200 && redEdge.R < 150, $"downloaded edge was {redEdge}");
        var cometEdge = NeonRig.At(pixels, comet.Bounds.X + 2, comet.Bounds.Center.Y);
        Assert.False(cometEdge.G > 200 && cometEdge.G > cometEdge.R + 30, $"ghost edge was {cometEdge}");
    }

    [GraphicsFact]
    public void Draw_LatestLabels_ShouldShowStateCaptionsAndDimKeyConfirm()
    {
        var pixels = DrawNeon(labels: true, keyboardHints: true, glassDownloaded: false, out var rig, out _);
        using var rigOwner = rig;

        // The selected row shows ONLINE under its cloud in the widened state column.
        var selectedRow = new NeonRow(2, SongSelectionNeonLayout.Rows.SelectedBounds, 1f, true);
        var parts = SongSelectionNeonLayout.Rows.LatestParts(selectedRow, captions: true);
        var labelRect = new Rectangle(
            (int)parts.StateLabelCenter.X - 30, (int)parts.StateLabelCenter.Y - 10, 60, 20);
        Assert.True(Count(pixels, labelRect, c => c.G > 160 && c.B > 190 && c.R < 220) > 8,
            "ONLINE caption ink missing");
        // The download strip shows the three captions.
        foreach (int cell in Enumerable.Range(0, 3))
        {
            var anchor = SongSelectionNeonLayout.LatestRecord.CaptionAnchor(cell);
            var rect = new Rectangle((int)anchor.X - 50, (int)anchor.Y - 10, 100, 20);
            Assert.True(Count(pixels, rect, c => c.B > 150 && c.G > 120) > 5,
                $"record caption {cell} ink missing");
        }
        // Key footer confirm plate dimmed.
        var confirm = NeonRig.At(pixels, 1115, 691);
        Assert.True(confirm.B < 180, $"dimmed key confirm was {confirm}");
    }

    [GraphicsFact]
    public void Draw_LatestDownloaded_ShouldShowBrightPlateBadgeAndConfirm()
    {
        var pixels = DrawNeon(labels: false, keyboardHints: false, glassDownloaded: true, out var rig, out var selected);
        using var rigOwner = rig;

        Assert.True(selected.OnlineSong != null && !SongGroupBuilder.IsOnlineListRow(selected));
        var plate = SongSelectionNeonLayout.Rows.SelectedBounds;
        var bright = NeonRig.At(pixels, plate.X + 200, plate.Y + 77);
        Assert.True(bright.R > 100 && bright.G > 230 && bright.B > 230, $"selected plate was {bright}");

        var center = SongSelectionNeonLayout.SongBadge.Center.ToPoint();
        var ring = NeonRig.At(pixels, center.X, center.Y - 37);
        Assert.True(ring.G > 220 && ring.R < 190 && ring.B < 220, $"badge ring was {ring}");
        var state = SongSelectionNeonLayout.Rows.LatestParts(
            new NeonRow(2, plate, 1f, true), captions: false).StateIcon;
        Assert.True(Count(pixels, state, c => c.G > 160 && c.G > c.R + 30 && c.B < 180) > 10,
            "the selected state icon should show the green check");

        var confirm = NeonRig.At(pixels, 1100, 700);
        Assert.True(confirm.B > 200 && confirm.G > 180, $"bright confirm was {confirm}");
    }

    private static string CreateNxSkin()
    {
        string root = Path.Combine(
            Path.GetTempPath(), "DTXManiaCX_Tests", "LatestSongsLookGraphics", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Graphics"));
        // A valid custom skin without Theme.ini resolves to the NX defaults; art it does
        // not ship falls back to the bundled System skin.
        File.WriteAllBytes(Path.Combine(root, "Graphics", "1_background.jpg"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(root, "Graphics", "2_background.jpg"), Array.Empty<byte>());
        return root;
    }

    private static void DrawNxFooter(SpriteBatch batch, Texture2D white, IFont font, ISkinTheme theme)
    {
        var tabs = SongSelectionTabs.AllTabs;
        var origin = SongSelectionStage.ResolveTabStripPosition(theme);
        SongSelectionStage.DrawTabBar(
            batch, theme, tabs, SongSelectionTab.LatestSongs, tabIcons: null, font, white);
        float endX = SongSelectionStage.MeasureTabStripEndX(
            tabs, origin.X, label => font.MeasureString(label).X, iconStrip: false);
        var caption = new SongSelectionStage.PlaybackProfileLabel
        {
            Position = SongSelectionStage.ResolvePlaybackProfilePosition(origin, endX),
            Size = SongSelectionUILayout.UILabels.PlaybackProfile.Size,
            Font = font.SpriteFont,
            Text = SongSelectionStage.CreatePlaybackProfileText(125, 0),
            TextColor = Color.LightGreen,
            HasShadow = true,
            HorizontalAlignment = DTXMania.Game.Lib.UI.Components.TextAlignment.Left,
            CaptionScale = SongSelectionUILayout.UILabels.PlaybackProfile.TextScale,
        };
        caption.Activate();
        caption.Draw(batch, 0.0);
    }

    [GraphicsFact]
    public void Draw_NxLatest_ShouldShowIconsDimmingAndTheCommentBand()
    {
        using var rig = new NeonRig();
        string nxSkin = CreateNxSkin();
        IFont? font = null;
        ITexture? icons = null;
        ITexture? background = null;
        ITexture? header = null;
        ITexture? footer = null;
        try
        {
            rig.Resources.SetSkinPath(nxSkin);
            Assert.Equal("classic", rig.Resources.CurrentTheme.GetString("SongSelect.Layout", "classic"));
            font = rig.Resources.LoadFont("Arial", 16, FontStyle.Regular);
            icons = rig.Resources.LoadOptionalTexture(TexturePath.UiIcons);
            background = rig.Resources.LoadOptionalTexture(TexturePath.SongSelectionBackground);
            header = rig.Resources.LoadOptionalTexture(TexturePath.SongSelectionHeaderPanel);
            footer = rig.Resources.LoadOptionalTexture(TexturePath.SongSelectionFooterPanel);
            Assert.NotNull(font);
            Assert.NotNull(icons);
            Assert.NotNull(background);
            Assert.NotNull(header);
            Assert.NotNull(footer);
            var spriteFont = font!.SpriteFont!;
            var white = new Texture2D(rig.Device, 1, 1);
            white.SetData(new[] { Color.White });
            using var whiteOwner = white;
            using var shared = new RenderTarget2D(rig.Device, 512, 512);
            // Index 3 Comet Parade (not downloaded), 4 Red Line Runner (downloaded) and
            // 5 Glass Harbor (not downloaded, selected); the rest are fillers. Dates
            // keep that order after the list is sorted newest first.
            var songs = Enumerable.Range(0, 13)
                .Select(i => i is 3 or 4 or 5
                    ? Online(i == 3 ? 0 : i == 4 ? 1 : 2, glassDownloaded: false)
                    : new OnlineSong(
                        $"filler-{i}", $"Filler {i}", "Filler Artist", "filler",
                        new DateOnly(2026, 12, i < 3 ? 27 - i : 1), 134, 200, 11743232, false, false,
                        new[] { new OnlineChart("EXTREME", 610, 48213) }))
                .ToList();
            var locals = new[] { Local(Online(1, glassDownloaded: false)) };
            var listRows = LatestSongsBuilder.BuildRows(
                LatestSongsBuilder.Match(new OnlineSongList(songs), locals));
            var display = new SongListDisplay
            {
                Position = SongSelectionUILayout.SongListDisplay.Position,
                Size = SongSelectionUILayout.SongListDisplay.Size,
                Font = spriteFont,
                ManagedFont = font,
                SongTitleFont = font,
                ArtistFont = font,
                WhitePixel = white,
                Icons = icons
            };
            using (display)
            {
                display.InitializeEnhancedRendering(rig.Device, rig.Resources, shared);
                display.SetEnhancedRendering(true);
                display.Activate();
                display.ShowList(listRows, 5);
                display.Update(0.1);
                var pixels = rig.Draw(batch =>
                {
                    batch.GraphicsDevice.Clear(Color.Transparent);
                    batch.Begin();
                    background!.Draw(batch, Vector2.Zero);
                    display.Draw(batch, 0.0);
                    header!.Draw(batch, Vector2.Zero);
                    footer!.Draw(batch, new Vector2(0, 720 - footer.Height));
                    DrawNxFooter(batch, white, font, rig.Resources.CurrentTheme);
                    batch.End();
                });
                var target = Environment.GetEnvironmentVariable(FramesVariable);
                if (!string.IsNullOrEmpty(target))
                    rig.Save(Path.Combine(target, "latest-nx.png"));

                // The footer band carries all seven tab names with Latest active, then the
                // playback caption one tab gap after the strip.
                var theme = rig.Resources.CurrentTheme;
                var tabs = SongSelectionTabs.AllTabs;
                var tabOrigin = SongSelectionStage.ResolveTabStripPosition(theme);
                float tabX = tabOrigin.X;
                Rectangle latestLabel = default;
                foreach (var tab in tabs)
                {
                    float width = spriteFont.MeasureString(tab.DisplayLabel()).X;
                    if (tab == SongSelectionTab.LatestSongs)
                        latestLabel = new Rectangle(
                            (int)tabX, (int)tabOrigin.Y, (int)MathF.Ceiling(width), 20);
                    tabX += width + SongSelectionUILayout.Tabs.Spacing;
                }
                Assert.True(latestLabel.Width > 0);
                Assert.True(Count(pixels, latestLabel, c => c.R > 220 && c.G > 220 && c.B > 220) > 5,
                    "the Latest tab name should show in the NX footer band");
                float tabEnd = SongSelectionStage.MeasureTabStripEndX(
                    tabs, tabOrigin.X, label => spriteFont.MeasureString(label).X, iconStrip: false);
                var captionPos = SongSelectionStage.ResolvePlaybackProfilePosition(tabOrigin, tabEnd);
                string captionText = SongSelectionStage.CreatePlaybackProfileText(125, 0);
                var captionRect = new Rectangle(
                    (int)captionPos.X, (int)captionPos.Y,
                    (int)MathF.Ceiling(
                        spriteFont.MeasureString(captionText).X
                        * SongSelectionUILayout.UILabels.PlaybackProfile.TextScale), 20);
                Assert.True(Count(pixels, captionRect, c => c.G > 140 && c.G > c.B + 15) > 5,
                    "the playback caption should show in the NX footer band");

                // Selected (Glass Harbor, not downloaded): cloud icon and the download comment band.
                var selectedBounds = new Rectangle(665, 269, 510, 48);
                var selectedIcon = SongSelectionUILayout.SongBars.Latest.StateIcon(selectedBounds, selected: true);
                Assert.True(Count(pixels, selectedIcon, c => c.B > 170 && c.G > 110 && c.R < 190) > 10,
                    "NX selected cloud icon missing");
                var title = LatestSongsText.DownloadLine(listRows[5].OnlineSong!.Bytes);
                Assert.Equal("Download 11.2 MB", title);
                Assert.True(Count(pixels, new Rectangle(683, 315, 300, 32), c => c.R > 200 && c.G > 200 && c.B > 200) > 20,
                    "Download line ink missing in the NX comment band");
                Assert.True(Count(pixels, new Rectangle(683, 336, 250, 18), c => c.R > 110 && c.G > 110 && c.B > 110) > 5,
                    "author and date line ink missing in the NX comment band");

                // A downloaded row above the selection shows the green check; a plain not-downloaded
                // row's bar is dimmed. Row 4 is Red Line Runner (downloaded); row 3 is Comet Parade.
                var plainBounds = new Rectangle(
                    SongSelectionUILayout.SongBars.UnselectedBarX,
                    SongListDisplay.GetBarY(4),
                    SongSelectionUILayout.SongBars.BarWidth,
                    SongSelectionUILayout.SongBars.BarHeight);
                var plainIcon = SongSelectionUILayout.SongBars.Latest.StateIcon(plainBounds, selected: false);
                Assert.True(listRows[4].OnlineSong != null && !SongGroupBuilder.IsOnlineListRow(listRows[4]));
                Assert.True(Count(pixels, plainIcon, c => c.G > 150 && c.G > c.R + 30 && c.B < 190) > 8,
                    "NX downloaded check icon missing");
                var dimBounds = new Rectangle(
                    SongSelectionUILayout.SongBars.UnselectedBarX,
                    SongListDisplay.GetBarY(3),
                    SongSelectionUILayout.SongBars.BarWidth,
                    SongSelectionUILayout.SongBars.BarHeight);
                var dimRow = listRows[3];
                Assert.True(SongGroupBuilder.IsOnlineListRow(dimRow));
                var dim = NeonRig.At(pixels, dimBounds.X + 400, dimBounds.Y + 42);
                var full = NeonRig.At(pixels, plainBounds.X + 400, plainBounds.Y + 42);
                Assert.True(Luminance(full) > Luminance(dim) + 20,
                    $"downloaded bar {full} should be brighter than dimmed bar {dim}");
            }
        }
        finally
        {
            footer?.RemoveReference();
            header?.RemoveReference();
            background?.RemoveReference();
            icons?.RemoveReference();
            font?.RemoveReference();
            try
            {
                if (Directory.Exists(nxSkin))
                    Directory.Delete(nxSkin, true);
            }
            catch
            {
                // Best-effort temp skin cleanup.
            }
        }
    }
}
