#nullable enable

using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Xna.Framework;
using Xunit;

namespace DTXMania.Test.UI;

/// <summary>The CX Neon title screen layout (DTXCX-89): nothing overlaps, text has its own room.</summary>
[Trait("Category", "Unit")]
public class TitleNeonLayoutTests
{
    private static readonly Rectangle Screen = new(0, 0, 1280, 720);

    // The closed crash report and update notices, which both skins show in the top right corner.
    private static readonly Rectangle[] Notices = { new(940, 16, 324, 56), new(940, 80, 324, 56) };

    private static IEnumerable<int> Buttons => Enumerable.Range(0, TitleNeonLayout.Menu.Labels.Count);

    [Fact]
    public void Menu_ShouldNameTheStagesThreeEntriesInOrder()
    {
        Assert.Equal(new[] { "GAME START", "CONFIG", "EXIT" }, TitleNeonLayout.Menu.Labels);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Label_ShouldStayBetweenTheIconAndTheChevron(bool focused)
    {
        foreach (int i in Buttons)
        {
            var art = TitleNeonLayout.Menu.ArtBounds(i, focused);
            var slot = TitleNeonLayout.Menu.Label(i, focused);

            Assert.True(slot.Anchor.X >= TitleNeonLayout.Menu.IconBounds(i, focused).Right);
            Assert.True(slot.Anchor.X >= TitleNeonLayout.Menu.PowerBounds(i, focused).Right);
            Assert.True(slot.MaxWidth > 0);
            Assert.True(slot.Anchor.X + slot.MaxWidth < art.X + TitleNeonLayout.Menu.ChevronLeft);
            Assert.InRange(slot.Anchor.Y, art.Top, art.Bottom);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Icons_ShouldSitInsideTheirButton(bool focused)
    {
        foreach (int i in Buttons)
        {
            var art = TitleNeonLayout.Menu.ArtBounds(i, focused);
            Assert.True(art.Contains(TitleNeonLayout.Menu.IconBounds(i, focused)));
            Assert.True(art.Contains(TitleNeonLayout.Menu.PowerBounds(i, focused)));
        }
    }

    [Fact]
    public void HitBounds_ShouldCoverTheButtonFocusedAndNotWithoutTouchingTheNext()
    {
        foreach (int i in Buttons)
        {
            var hit = TitleNeonLayout.Menu.HitBounds(i);
            Assert.True(hit.Contains(TitleNeonLayout.Menu.ArtBounds(i, focused: false)));
            Assert.True(hit.Contains(TitleNeonLayout.Menu.ArtBounds(i, focused: true)));
        }

        for (int i = 1; i < TitleNeonLayout.Menu.Labels.Count; i++)
            Assert.True(TitleNeonLayout.Menu.HitBounds(i - 1).Bottom < TitleNeonLayout.Menu.HitBounds(i).Top);
    }

    [Fact]
    public void ButtonsFooterAndNotices_ShouldNotOverlap()
    {
        var parts = Buttons.Select(TitleNeonLayout.Menu.HitBounds)
            .Append(TitleNeonLayout.Footer.Box).Concat(Notices).ToArray();

        for (int i = 0; i < parts.Length; i++)
        {
            Assert.True(Screen.Contains(parts[i]), $"{parts[i]} leaves the screen");
            for (int j = i + 1; j < parts.Length; j++)
                Assert.False(parts[i].Intersects(parts[j]), $"{parts[i]} overlaps {parts[j]}");
        }
    }

    [Fact]
    public void Footer_ShouldKeepTheVersionClearOfThePads()
    {
        var pads = TitleNeonLayout.Footer.Pads.Select(pad => pad.Bounds)
            .Append(TitleNeonLayout.Footer.CheckBounds).OrderBy(bounds => bounds.X).ToArray();
        var slot = TitleNeonLayout.Footer.Version;

        // High and low tom to move, crash and ride to choose.
        Assert.Equal(new[] { 4, 6, 8, 9 }, TitleNeonLayout.Footer.Pads.Select(pad => pad.Lane));
        for (int i = 1; i < pads.Length; i++)
            Assert.False(pads[i - 1].Intersects(pads[i]));
        // The down arrow ends about 40 px after the low tom, the STRIKE panel starts about 45 px before the crash.
        Assert.True(slot.Anchor.X - (slot.MaxWidth / 2f) > pads[1].Right + 40);
        Assert.True(slot.Anchor.X + (slot.MaxWidth / 2f) < pads[2].Left - 45);
        Assert.InRange(slot.Anchor.Y, TitleNeonLayout.Footer.Box.Top, TitleNeonLayout.Footer.Box.Bottom);
    }
}
