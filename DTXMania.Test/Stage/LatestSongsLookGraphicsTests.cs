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

    private static Rectangle RequireInk(Color[] pixels, Rectangle area, Func<Color, bool> match, string name)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = Math.Max(0, area.Top); y < Math.Min(720, area.Bottom); y++)
            for (int x = Math.Max(0, area.Left); x < Math.Min(1280, area.Right); x++)
            {
                if (!match(NeonRig.At(pixels, x, y)))
                    continue;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        Assert.True(right >= left, $"{name} ink missing");
        return new Rectangle(left, top, right - left + 1, bottom - top + 1);
    }

    private static void AssertInkSize(Rectangle ink, int width, int height, string name)
    {
        Assert.InRange(ink.Width, width - 3, width + 3);
        Assert.InRange(ink.Height, height - 3, height + 3);
    }

    private static void AssertInkPosition(Rectangle ink, Rectangle reference, string name)
    {
        Assert.InRange(ink.Left, reference.Left - 3, reference.Left + 3);
        Assert.InRange(ink.Right, reference.Right - 3, reference.Right + 3);
        Assert.InRange(ink.Top, reference.Top - 3, reference.Top + 3);
        Assert.InRange(ink.Bottom, reference.Bottom - 3, reference.Bottom + 3);
    }

    private static void AssertLatestRecordTypography(Color[] pixels, bool captions)
    {
        bool Text(Color c) => c.B > 170 && c.G > 140;
        var cells = SongSelectionNeonLayout.LatestRecord.Cells;
        int valueTop = captions ? 582 : 590, valueBottom = captions ? 614 : 622;
        var number = RequireInk(pixels, new Rectangle(150, valueTop, 68, valueBottom - valueTop), Text, "size number");
        var unit = RequireInk(pixels, new Rectangle(219, valueTop, 50, valueBottom - valueTop), Text, "unit");
        var size = Rectangle.Union(number, unit);
        var author = RequireInk(pixels, new Rectangle(292, valueTop, 166, valueBottom - valueTop), Text, "author");
        var date = RequireInk(pixels, new Rectangle(480, valueTop, 180, valueBottom - valueTop), Text, "date");

        var numberReference = captions ? new Rectangle(173, 590, 43, 16) : new Rectangle(168, 598, 47, 18);
        var unitReference = captions ? new Rectangle(219, 596, 21, 10) : new Rectangle(218, 606, 21, 10);
        var authorReference = captions ? new Rectangle(320, 593, 110, 18) : new Rectangle(311, 600, 121, 20);

        AssertInkPosition(date, captions ? new Rectangle(508, 590, 118, 16) : new Rectangle(502, 598, 129, 18), "date");
        AssertInkPosition(number, numberReference, "size number");
        AssertInkSize(unit, unitReference.Width, unitReference.Height, "unit");
        Assert.InRange(unit.Top, unitReference.Top - 3, unitReference.Top + 3);
        Assert.InRange(unit.Bottom, unitReference.Bottom - 3, unitReference.Bottom + 3);
        AssertInkSize(size, captions ? 68 : 72, captions ? 16 : 18, "size");
        AssertInkSize(author, authorReference.Width, authorReference.Height, "author");
        Assert.InRange(author.Top, authorReference.Top - 3, authorReference.Top + 3);
        Assert.InRange(author.Bottom, authorReference.Bottom - 3, authorReference.Bottom + 3);
        Assert.InRange(
            size.Left + size.Width / 2f, cells[0].ValueCenterX - 3, cells[0].ValueCenterX + 3);
        Assert.InRange(
            author.Left + author.Width / 2f, cells[1].ValueCenterX - 3, cells[1].ValueCenterX + 3);
        if (captions)
        {
            Assert.InRange(size.Left, 173 - 3, 173 + 3);
            Assert.InRange(size.Right, 241 - 3, 241 + 3);
            Assert.InRange(author.Left, 320 - 3, 320 + 3);
            Assert.InRange(author.Right, 430 - 3, 430 + 3);
        }

        if (!captions)
            return;

        int[] expectedWidths = { 24, 62, 62 };
        for (int i = 0; i < cells.Count; i++)
        {
            float center = cells[i].CaptionCenterX;
            var area = new Rectangle((int)center - 52, 615, 104, 24);
            var caption = RequireInk(pixels, area, Text, $"caption {i}");
            AssertInkSize(caption, expectedWidths[i], 10, $"caption {i}");
            Assert.InRange(caption.Left + caption.Width / 2f, center - 3, center + 3);
            Assert.InRange(caption.Top, 621 - 3, 621 + 3);
        }
    }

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

        AssertLatestRecordTypography(pixels, captions: false);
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

        AssertLatestRecordTypography(pixels, captions: true);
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
            // keep that order after the list is sorted newest first. Index 11 sits at the
            // item counter's height and carries an 80-character title so the title/counter
            // gap is checked on screen.
            var songs = Enumerable.Range(0, 13)
                .Select(i => i is 3 or 4 or 5
                    ? Online(i == 3 ? 0 : i == 4 ? 1 : 2, glassDownloaded: false)
                    : new OnlineSong(
                        $"filler-{i}", i == 11 ? new string('W', 80) : $"Filler {i}", "Filler Artist", "filler",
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
                Assert.True(Count(pixels, new Rectangle(683, 331, 180, 1), c => c.R > 200 && c.G > 200 && c.B > 200) > 0,
                    "Download line ink should draw above the selected bar at y=331");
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

                // Row 11's 80-character title crosses the item counter vertically; its ink
                // must stop at the counter's reserved gap without hiding the title.
                Assert.Equal(80, listRows[11].Title.Length);
                string counterText = "6/13";
                var counterSize = spriteFont.MeasureString(counterText);
                var counter = SongSelectionUILayout.ItemCounter.TextBounds(counterSize.X, counterSize.Y);
                int titleHeight = (int)(SongSelectionUILayout.SongBars.TitleTextureHeight
                    * SongSelectionUILayout.SongBars.TitleDisplayScale);
                int titleTop = SongListDisplay.GetBarY(11)
                    + SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY
                    + (SongSelectionUILayout.SongBars.BarHeight
                        - SongSelectionUILayout.SongBars.UnselectedBarTitleOffsetY - titleHeight) / 2;
                Assert.True(titleTop < counter.Bottom && titleTop + titleHeight > counter.Top,
                    $"row 11 band {titleTop}..{titleTop + titleHeight} should cross counter {counter}");
                var gapColumn = new Rectangle(
                    counter.Left - SongSelectionUILayout.ItemCounter.TitleGap + 2, titleTop,
                    SongSelectionUILayout.ItemCounter.TitleGap - 4, titleHeight);
                // A not-downloaded title's dimmed ink (min channel well above 60) still
                // stands out over the dark bar art in this gap (all channels below ~40):
                // catch it by min channel so an unrestricted margin render cannot hide.
                Assert.True(Count(pixels, gapColumn, c => c.R > 60 && c.G > 60 && c.B > 60) == 0,
                    "the long unselected title should stop before the item counter");
                var titleArea = new Rectangle(
                    SongSelectionUILayout.SongBars.UnselectedBarX
                        + SongSelectionUILayout.SongBars.Latest.TitleOffsetX(selected: false),
                    titleTop,
                    counter.Left - SongSelectionUILayout.ItemCounter.TitleGap
                        - (SongSelectionUILayout.SongBars.UnselectedBarX
                            + SongSelectionUILayout.SongBars.Latest.TitleOffsetX(selected: false)),
                    titleHeight);
                Assert.True(Count(pixels, titleArea, c => c.R > 140 && c.G > 140 && c.B > 140) > 20,
                    "the long unselected title ink should still be drawn before the counter");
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
