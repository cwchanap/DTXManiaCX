#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.Stage.Title;
using DTXMania.Game.Lib.UI.Layout;
using DTXMania.Test.Helpers;
using Microsoft.Xna.Framework;
using Xunit;
using static DTXMania.Test.TestData.ReflectionHelpers;

namespace DTXMania.Test.Stage;

/// <summary>
/// Loading, releasing and drawing the Neon title view (DTXCX-89): all of its art and faces or
/// none, one log line, no reference left behind.
/// </summary>
[Trait("Category", "Unit")]
[Collection("GraphicsTests")]
public sealed class NeonTitleViewTests
{
    public static IEnumerable<object[]> EveryTitleFile() =>
        NeonSkinMock.TitleArtFiles().Select(path => new object[] { path });

    public static IEnumerable<object[]> EveryRequiredFont() => new[]
    {
        new object[] { "Kanit-Black", 22 },
        new object[] { "Kanit-Black", 26 },
        new object[] { "Oxanium", 12 }
    };

    [Fact]
    public void Lists_ShouldBeTheTitleScreensRequiredArtAndFaces()
    {
        var files = StaticField<string[]>("ArtFiles");

        Assert.Equal(
            NeonSkinMock.TitleArtFiles().OrderBy(path => path, StringComparer.Ordinal),
            files.OrderBy(path => path, StringComparer.Ordinal));
        Assert.Equal(
            new[] { NeonFace.Black22, NeonFace.Black26, NeonFace.Oxanium12 },
            StaticField<NeonFace[]>("Faces"));
    }

    [Fact]
    public void TryCreate_AllArtAndFonts_ShouldReleaseEverythingOnce()
    {
        var skin = new NeonSkinMock();

        var view = Create(skin);

        Assert.NotNull(view);
        Assert.Empty(skin.Log);
        Assert.Equal("v1.2.3", GetPrivateField<NeonLabel?>(view!, "_version")!.Value.Run.Text);
        view!.Release();
        view.Release();
        skin.AssertNothingHeld();
    }

    [Theory]
    [MemberData(nameof(EveryTitleFile))]
    public void TryCreate_OneTextureMissing_ShouldReturnNullKeepingNoReference(string missing)
    {
        AssertUnavailable(new NeonSkinMock { Missing = missing }, missing);
    }

    [Theory]
    [MemberData(nameof(EveryRequiredFont))]
    public void TryCreate_MissingFont_ShouldReturnNullKeepingNoReference(string family, int size)
    {
        AssertUnavailable(new NeonSkinMock { MissingFont = (family, size) }, $"{family}-{size}");
    }

    [Theory]
    [MemberData(nameof(EveryRequiredFont))]
    public void TryCreate_FaceAtTheWrongBakedSize_ShouldReturnNullKeepingNoReference(string family, int size)
    {
        AssertUnavailable(
            new NeonSkinMock
            {
                FontSize = (asked, askedSize) => asked == family && askedSize == size ? size + 1 : askedSize
            },
            $"{family}-{size}");
    }

    [Fact]
    public void TryCreate_FooterOfAnotherSize_ShouldReturnNullKeepingNoReference()
    {
        var skin = new NeonSkinMock();
        skin.Sizes[TexturePath.NeonTitleFooter] = new Point(1280, 60);

        AssertUnavailable(skin, TexturePath.NeonTitleFooter);
    }

    [Fact]
    public void TryCreate_UnreadablePadSheet_ShouldReturnNullKeepingNoReference()
    {
        AssertUnavailable(new NeonSkinMock { UnreadablePadPixels = true }, "title screen");
    }

    [GraphicsFact]
    public void Draw_EachFocusedEntry_ShouldLightThatButtonOnlyWithTextAtFullWidth()
    {
        using var rig = new NeonRig();
        var view = NeonTitleView.TryCreate(rig.Resources, "v1.2.3");
        Assert.NotNull(view);

        foreach (var (field, focused) in new[] { ("_labels", false), ("_focusedLabels", true) })
        {
            var labels = GetPrivateField<NeonLabel?[]>(view!, field)!;
            for (int i = 0; i < labels.Length; i++)
            {
                var slot = TitleNeonLayout.Menu.Label(i, focused);
                Assert.Equal(TitleNeonLayout.Menu.Labels[i], labels[i]!.Value.Run.Text);
                Assert.True(labels[i]!.Value.Width(slot.Spacing) < slot.MaxWidth, $"{field}[{i}] is too wide");
            }
        }

        for (int focus = 0; focus < TitleNeonLayout.Menu.Labels.Count; focus++)
        {
            var pixels = rig.Draw(batch =>
            {
                rig.Device.Clear(Color.Black);
                view!.Draw(batch, focus);
            });

            // Begin throws when the view left a batch open.
            rig.Batch.Begin();
            rig.Batch.End();
            for (int i = 0; i < TitleNeonLayout.Menu.Labels.Count; i++)
            {
                // Below the text, on the button's fill.
                var at = NeonRig.At(pixels, 300, TitleNeonLayout.Menu.ArtBounds(i, focused: false).Bottom - 7);
                Assert.Equal(i == focus, at.G > 200);
                Assert.NotEqual(Color.Black, at);
            }
            foreach (var (_, pad) in TitleNeonLayout.Footer.Pads)
                Assert.NotEqual(Color.Black, NeonRig.At(pixels, pad.Center.X, pad.Center.Y));
        }

        view!.Release();
        rig.Draw(batch => view.Draw(batch, 0));
    }

    private static NeonTitleView? Create(NeonSkinMock skin) =>
        NeonTitleView.TryCreate(skin.Resources.Object, "v1.2.3", skin.Logger);

    private static void AssertUnavailable(NeonSkinMock skin, string named)
    {
        Assert.Null(Create(skin));

        skin.AssertNothingHeld();
        var line = Assert.Single(skin.Log);
        Assert.Contains("CX Neon title screen unavailable", line);
        Assert.Contains(named, line);
    }

    private static T StaticField<T>(string name) => (T)typeof(NeonTitleView)
        .GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
}
