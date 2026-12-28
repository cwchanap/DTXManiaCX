#nullable enable

using System;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.Stage.Config;

/// <summary>
/// The CX Neon config screen (DTXCX-91) drawn on a real device with the bundled skin. With
/// <c>DTXMANIACX_NEON_CONFIG_FRAMES</c> set to a folder, the frames are also saved there as
/// PNG files; the first two show the mockup's own texts, to lay over its pictures.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonConfigViewGraphicsTests
{
    private const string FramesVariable = "DTXMANIACX_NEON_CONFIG_FRAMES";

    private static readonly NeonConfigContent Browsing = new(
        1, 30, 0,
        new[]
        {
            new NeonConfigRow("Drum key mapping", "", NeonConfigRowKind.DrumMapping), Value("Scroll speed", "×1.0"),
            Value("Lane display", "All on"), Value("Note display", "Lanes"), Value("Play speed", "100%"),
            Value("Auto play", "Off"), Value("No fail", "Off"), Value("Risky", "Off")
        },
        0, false, "Assign keys for each drum lane.", "");

    // The mockup's six rows stand one place lower than the game's.
    private static readonly NeonConfigContent Editing = new(
        0, 7, 0,
        new[]
        {
            Value("", ""), Value("Resolution", "1920 × 1080"), Value("Fullscreen", "On"), Value("VSync", "On"),
            Value("Input adjust", "+1 ms"), Value("Skin", "Default"), Value("Random from subfolders", "On")
        },
        4, true, "Shifts every hit by this many ms.", "Importing NX scores: 12 / 345");

    private static readonly NeonConfigContent Exit = new(
        2, 0, 0, Array.Empty<NeonConfigRow>(), null, false, "", "");

    [GraphicsFact]
    public void Draw_EveryState_ShouldLeaveNoBatchTargetOrDeviceStateBehind()
    {
        using var rig = new NeonRig();
        var folder = Environment.GetEnvironmentVariable(FramesVariable);
        var scissor = new Rectangle(3, 5, 7, 11);
        var view = NeonConfigView.TryCreate(rig.Resources)!;
        Assert.NotNull(view);

        foreach (var (name, content) in new[] { ("Browsing", Browsing), ("Editing", Editing), ("Exit", Exit) })
        {
            rig.Device.SetRenderTarget(rig.Frame);
            rig.Device.ScissorRectangle = scissor;

            view.Draw(rig.Batch, content);

            Assert.Same(rig.Frame, Assert.Single(rig.Device.GetRenderTargets()).RenderTarget);
            Assert.Equal(scissor, rig.Device.ScissorRectangle);
            Assert.False(rig.Device.RasterizerState.ScissorTestEnable);
            // A pop-up panel draws in the stage's own batch: Begin throws when the view left one open.
            rig.Batch.Begin();
            rig.Batch.End();
            rig.Device.SetRenderTarget(null);
            if (!string.IsNullOrEmpty(folder))
                rig.Save(Path.Combine(folder, $"Config-{name}-720.png"));
        }
        view.Release();
    }

    [GraphicsFact]
    public void Draw_ShouldShowWhatTheContentSays()
    {
        using var rig = new NeonRig();
        var view = NeonConfigView.TryCreate(rig.Resources)!;
        var browsing = rig.Draw(batch => view.Draw(batch, Browsing));
        var onCategories = rig.Draw(batch => view.Draw(batch, Browsing with { BrightRow = null, Help = "" }));
        var edited = Browsing with { BrightRow = 1 };
        var focused = rig.Draw(batch => view.Draw(batch, edited));
        var editing = rig.Draw(batch => view.Draw(batch, edited with { Editing = true }));
        var exit = rig.Draw(batch => view.Draw(batch, Exit));
        view.Release();

        var help = new Rectangle(500, 616, 730, 38);
        var firstRow = ConfigNeonLayout.Rows.Art(0);
        var footer = ConfigNeonLayout.Footer.Box;
        Assert.NotEqual(Crop(browsing, help), Crop(onCategories, help));
        Assert.NotEqual(Crop(browsing, firstRow), Crop(onCategories, firstRow));
        Assert.Equal(Crop(browsing, footer), Crop(onCategories, footer));

        // Editing changes the value side of its row and the footer, nothing else.
        var changed = Enumerable.Range(0, focused.Length).Where(i => focused[i] != editing[i])
            .Select(i => new Point(i % 1280, i / 1280)).ToList();
        var valueSide = ConfigNeonLayout.ValueBox.Art(ConfigNeonLayout.Rows.Value(1, 0, 0, true, true).Box);
        Assert.All(changed, p => Assert.True(p.Y >= 645 || valueSide.Contains(p), $"{p}"));
        Assert.Contains(changed, valueSide.Contains);
        Assert.Contains(changed, p => p.Y >= footer.Top);

        // Exit shows the plain sky where the rows would be.
        Assert.Equal(rig.Sky(800, 270), NeonRig.At(exit, 800, 270));
        Assert.NotEqual(rig.Sky(800, 270), NeonRig.At(browsing, 800, 270));
    }

    private static NeonConfigRow Value(string name, string value) => new(name, value, NeonConfigRowKind.Value);

    private static Color[] Crop(Color[] pixels, Rectangle area) => Enumerable.Range(area.Top, area.Height)
        .SelectMany(y => pixels.Skip(y * 1280 + area.Left).Take(area.Width)).ToArray();
}
