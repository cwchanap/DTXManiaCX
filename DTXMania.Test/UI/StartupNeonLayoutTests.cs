#nullable enable

using System;
using System.Collections.Concurrent;
using System.IO;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.StartupNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>The startup screen's places and text rules, checked on the real baked fonts (DTXCX-88).</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class StartupNeonLayoutTests
{
    private static readonly ConcurrentDictionary<string, SpriteFont> Baked = new();

    private static NeonFontSet Fonts()
    {
        var resources = new Mock<IResourceManager>();
        resources.Setup(r => r.LoadFont(It.IsAny<string>(), It.IsAny<int>()))
            .Returns((string family, int size) => new ManagedFont(
                Baked.GetOrAdd(
                    ManagedFont.GetBestSpriteFontAssetName(family, size, FontStyle.Regular).assetName,
                    name => SpriteFontXnb.ReadSpriteFont(
                        Path.Combine(AppContext.BaseDirectory, "Content", name + ".xnb"))),
                family, size));
        return NeonFontSet.TryLoad(
            resources.Object, null, new[] { NeonFace.Caps15, NeonFace.Caps13, NeonFace.Caps11 }, "startup screen")!;
    }

    // The mockup's text boxes, measured in a browser at 1280x720.
    [Theory]
    [InlineData("status", "Scanning songs", 320f, 442.6f)]
    [InlineData("step", "07", 905.6f, 925f)]
    [InlineData("total", "/ 10", 930.1f, 959f)]
    [InlineData("detail", "extreme.dtx", 320f, 400f)]
    [InlineData("charts", "3,818 charts", 879.9f, 959.5f)]
    [InlineData("version", "DTXManiaCX v1.0.0", 1128.3f, 1239.5f)]
    public void Texts_ShouldStandWhereTheMockupHasThem(string name, string text, float left, float right)
    {
        var slot = name switch
        {
            "status" => Layout.Status,
            "step" => Layout.Step,
            "total" => Layout.StepTotal,
            "detail" => Layout.Detail(80f),
            "charts" => Layout.Charts,
            _ => Layout.Version
        };

        var box = Box(slot, text, Fonts());

        Assert.InRange(box.Left, left - 3f, left + 3f);
        Assert.InRange(box.Right, right - 3f, right + 3f);
    }

    [Theory]
    [InlineData("A very long folder name that goes on and on without an end in sight, or so it seems", "and a file name that is every bit as long as the folder name is.dtx")]
    [InlineData("とても長いフォルダー名で一行には収まらないものをここにたくさん書いておく", "とても長いファイル名のエクストリーム譜面.dtx")]
    [InlineData("新世界のα - Extended Mix (とても長いタイトル) feat. somebody with a long name", "extreme 難しい.dtx")]
    [InlineData("新世界のα - Extended Mix (とても長いタイトル) feat. somebody with a long name (Live Version 2026)", "basic.dtx")]
    public void Detail_LongFolder_ShouldGiveWayToTheFileLeftOfTheChartCount(string folder, string file)
    {
        var fonts = Fonts();
        var charts = Box(Layout.Charts, "123,456 charts", fonts);
        var slot = Layout.Detail(charts.Right - charts.Left);

        var label = Layout.FitDetail(fonts, folder, file, charts.Right - charts.Left)!.Value;

        Assert.Equal(320f, label.TopLeft(slot.Anchor, slot.Align, slot.Spacing).X);
        Assert.InRange(320f + label.Width(slot.Spacing), 600f, charts.Left - 20f);
        Assert.StartsWith(folder[..5], label.Run.Text);
        Assert.EndsWith($"... / {file}", label.Run.Text);
    }

    [Theory]
    [InlineData("Solar Veil", "extreme.dtx", "Solar Veil / extreme.dtx")]
    [InlineData("", "extreme.dtx", "extreme.dtx")]
    public void Detail_ShortNames_ShouldBeWhole(string folder, string file, string expected)
    {
        Assert.Equal(expected, Layout.FitDetail(Fonts(), folder, file, 80f)!.Value.Run.Text);
    }

    [Fact]
    public void Detail_FileThatFillsTheRow_ShouldBeCutWithoutItsFolder()
    {
        var file = new string('W', 200) + ".dtx";

        var text = Layout.FitDetail(Fonts(), "Solar Veil", file, 80f)!.Value.Run.Text;

        Assert.StartsWith("WWW", text);
        Assert.EndsWith("...", text);
    }

    [Fact]
    public void Detail_WithoutAChartCount_ShouldHaveTheWholeRow()
    {
        Assert.Equal(640, Layout.Detail(0f).MaxWidth);
    }

    [Fact]
    public void Status_LongestText_ShouldEndBeforeTheStep()
    {
        var fonts = Fonts();

        Assert.True(
            Box(Layout.Status, new string('W', 200), fonts).Right < Box(Layout.Step, "07", fonts).Left);
    }

    [Theory]
    [InlineData(0.0, 0f)]
    [InlineData(3.5, 90f)]
    [InlineData(14.0, 0f)]
    [InlineData(24.5, 270f)]
    public void Dial_ShouldTurnOnceInFourteenSeconds(double elapsed, float degrees)
    {
        Assert.Equal(degrees, Layout.Dial.Degrees(elapsed), 3);
    }

    [Fact]
    public void Bar_ShouldFillSevenTenthsAsInTheMockup()
    {
        Assert.Equal(new Rectangle(320, 636, 640, 16), Layout.Bar.Track);
        Assert.Equal(444, Layout.Bar.FillWidth(0.7f));
    }

    private static (float Left, float Right) Box(NeonTextSlot slot, string text, NeonFontSet fonts)
    {
        var label = slot.Fit(fonts, text)!.Value;
        float left = label.TopLeft(slot.Anchor, slot.Align, slot.Spacing).X;
        return (left, left + label.Width(slot.Spacing));
    }
}
