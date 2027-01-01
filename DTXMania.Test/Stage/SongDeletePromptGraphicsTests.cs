#nullable enable

using System;
using System.Collections.Generic;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song;
using DTXMania.Game.Lib.Song.Components;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Game.Lib.Stage.SongSelection;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Xunit;
using SongEntity = DTXMania.Game.Lib.Song.Entities.Song;

namespace DTXMania.Test.Stage;

/// <summary>
/// The delete prompt (DTXCX-96 spec section 5) on a real device: drawn last on both
/// layouts — over the CX Neon song select view and over the classic NX screen's dark
/// backdrop — with a Japanese name line in its CJK serif face.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class SongDeletePromptGraphicsTests
{
    private static readonly Color Backdrop = new(8, 8, 16);

    [GraphicsFact]
    public void Draw_WithAJapaneseName_ShouldDrawTheSameBoxLastOnBothLayouts()
    {
        using var rig = new NeonRig();
        var title = rig.Resources.LoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.TitleFontSize);
        var body = rig.Resources.LoadFont(ConfirmPrompt.BodyFontFamily, ConfirmPrompt.BodyFontSize);
        var button = rig.Resources.LoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.ButtonFontSize);
        var serif = rig.Resources.LoadFont(ConfirmPrompt.SerifFontFamily, ConfirmPrompt.SerifFontSize);
        var prompt = Prompt(body, serif);
        var white = rig.Resources.CreateTextureFromColor(Color.White);

        // CX Neon: the view draws the screen, then the prompt over everything.
        var loader = new FakeBackgroundAssetLoader();
        var list = new SongListDisplay { AssetLoader = loader };
        var view = NeonSongSelectView.TryCreate(
            rig.Resources, rig.Device, rig.Graphics.Object, list, new PreviewImagePanel(),
            new Dictionary<Keys, InputCommandType>(), assetLoader: loader);
        Assert.NotNull(view);
        list.ShowList(new List<SongListNode> { Song() }, 0);
        view!.SetContent(NeonSongSelectContent.Create(Song(), 0, 100));
        view.Update(0.0, new NeonViewState(
            SongSelectionTab.AllSongs, KeyboardHints: true, Captions: false, GuideOpen: false,
            OverlayOpen: false, FilterSummary: "", Message: null, PlaySpeed: null));
        foreach (var request in loader.TextureRequests)
            Assert.True(request.Complete(rig.Resources.CreateTextureFromColor(Color.Yellow)));
        var neon = rig.Draw(sb =>
        {
            view.Draw(sb);
            sb.Begin();
            SongDeletePromptRenderer.Draw(sb, white.Texture!, null, prompt, null, title, body, button, serif);
            sb.End();
        });
        CheckBatchClosed(rig);
        view.Release();

        // NX: the classic stage's dark backdrop behind, then the same prompt last.
        var nx = rig.Draw(sb =>
        {
            sb.Begin();
            sb.Draw(white.Texture!, new Rectangle(0, 0, 1280, 720), Backdrop);
            SongDeletePromptRenderer.Draw(sb, white.Texture!, null, prompt, null, title, body, button, serif);
            sb.End();
        });
        CheckBatchClosed(rig);

        var panel = ConfirmPrompt.Bounds;
        foreach (var pixels in new[] { neon, nx })
        {
            // The rule under the title, in the palette's danger tone, on both layouts.
            var rule = NeonRig.At(pixels, panel.Center.X, panel.Y + 52);
            Assert.True(rule.R > rule.G && rule.R > rule.B && rule.R > 60, rule.ToString());
            // The title and the Japanese name line (the serif face draws it). The
            // name band ends at the row's own pitch, so the next body row — the
            // same colour — cannot satisfy it.
            Assert.True(HasInk(pixels, Row(panel.Y + 14, 40), IsPrimaryText));
            Assert.True(
                HasInk(pixels, Row(panel.Y + 60, (int)(body.LineSpacing + ConfirmPrompt.LineGap)), IsSecondaryText));
            // Both buttons: CANCEL's accent border (the focus opens on it), DELETE's
            // dimmed unfocused danger one (Danger * 0.5 over the dark fill).
            var cancel = NeonRig.At(pixels, ConfirmPrompt.CancelButton.Center.X, ConfirmPrompt.CancelButton.Y);
            Assert.True(cancel.B > 80 && cancel.R < 70, cancel.ToString());
            var confirm = NeonRig.At(pixels, ConfirmPrompt.ConfirmButton.Center.X, ConfirmPrompt.ConfirmButton.Y);
            Assert.True(confirm.R > 100 && confirm.R > confirm.G + 50 && confirm.R > confirm.B + 50, confirm.ToString());
            // Last, and only in the box: nothing of the prompt above the panel.
            Assert.False(HasInk(pixels, Row(panel.Y - 60, 40), IsPrimaryText));
        }
        white.RemoveReference();
    }

    [GraphicsFact]
    public void Draw_WithALongFailedFilename_ShouldKeepItsTextInsideTheBox()
    {
        using var rig = new NeonRig();
        var title = rig.Resources.LoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.TitleFontSize);
        var body = rig.Resources.LoadFont(ConfirmPrompt.BodyFontFamily, ConfirmPrompt.BodyFontSize);
        var button = rig.Resources.LoadFont(ConfirmPrompt.DisplayFontFamily, ConfirmPrompt.ButtonFontSize);
        var serif = rig.Resources.LoadFont(ConfirmPrompt.SerifFontFamily, ConfirmPrompt.SerifFontSize);
        var fileName = new string('x', 200) + ".dtx";
        var message = SongDeletePrompt.FileErrorText(Path.Combine("songs", fileName));
        var errorBox = new ConfirmPrompt(
            SongDeletePrompt.ErrorTitle,
            message,
            SongDeletePrompt.ErrorButtonLabel,
            acceptPads: true,
            singleButton: true);
        errorBox.Open();
        var white = rig.Resources.CreateTextureFromColor(Color.White);

        var pixels = rig.Draw(sb =>
        {
            sb.Begin();
            sb.Draw(white.Texture!, new Rectangle(0, 0, 1280, 720), Backdrop);
            SongDeletePromptRenderer.Draw(sb, white.Texture!, null, null, errorBox, title, body, button, serif);
            sb.End();
        });
        CheckBatchClosed(rig);

        var panel = ConfirmPrompt.Bounds;
        var firstBodyRow = new Rectangle(
            panel.X + ConfirmPrompt.Padding,
            panel.Y + 60,
            panel.Width - (2 * ConfirmPrompt.Padding),
            (int)(body.LineSpacing + ConfirmPrompt.LineGap));
        Assert.True(HasInk(pixels, firstBodyRow, IsSecondaryText));
        var outsideRight = new Rectangle(panel.Right + 8, panel.Y + 52, 240, 48);
        Assert.False(HasInk(pixels, outsideRight, IsSecondaryText));
        white.RemoveReference();
    }

    /// <summary>Begin throws when a frame left a batch open.</summary>
    private static void CheckBatchClosed(NeonRig rig)
    {
        rig.Batch.Begin();
        rig.Batch.End();
    }

    private static ConfirmPrompt Prompt(IFont? body, IFont? serif)
    {
        var plan = new SongDeletionPlan
        {
            Reason = SongDeletionReason.WholeFolder,
            ChartCount = 4,
            FileCount = 8,
            SizeBytes = 17_300_000
        };
        var prompt = new ConfirmPrompt(
            SongDeletePrompt.Title,
            SongDeletePrompt.Message("太鼓の達人 ドラムマスター！", "和太鼓アーティスト", plan, body, serif),
            SongDeletePrompt.ConfirmLabel,
            acceptPads: false);
        prompt.Open();
        return prompt;
    }

    private static Rectangle Row(int y, int height) =>
        new(ConfirmPrompt.Bounds.X + 20, y, ConfirmPrompt.Bounds.Width - 40, height);

    private static bool IsPrimaryText(Color color) => color.R > 150 && color.G > 150;

    private static bool IsSecondaryText(Color color) => color.R > 110 && color.G > 140 && color.B > 140;

    private static bool HasInk(Color[] pixels, Rectangle area, Func<Color, bool> isInk)
    {
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (isInk(NeonRig.At(pixels, x, y)))
                    return true;
        return false;
    }

    /// <summary>A score node with a Japanese title, as the list behind the prompt shows.</summary>
    private static SongListNode Song()
    {
        var directory = Path.Combine(Path.GetTempPath(), "taiko");
        Directory.CreateDirectory(directory);
        var picture = Path.Combine(directory, "1.png");
        if (!File.Exists(picture))
            File.WriteAllBytes(picture, Array.Empty<byte>());
        var chart = new SongChart
        {
            FilePath = Path.Combine(directory, "1.dtx"),
            HasDrumChart = true,
            DrumLevel = 735,
            DifficultyLevel = 3,
            DifficultyLabel = "EXTREME",
            PreviewImage = "1.png"
        };
        return new SongListNode
        {
            Type = NodeType.Score,
            Title = "太鼓の達人 ドラムマスター！",
            DatabaseSong = new SongEntity
            {
                Id = 1,
                Title = "太鼓の達人 ドラムマスター！",
                Artist = "和太鼓アーティスト",
                Charts = new List<SongChart> { chart }
            },
            DatabaseChart = chart,
            ExistingCharts = new[] { chart },
            DirectoryPath = directory
        };
    }
}
