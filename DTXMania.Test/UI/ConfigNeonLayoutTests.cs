#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Test.Helpers;
using DTXMania.Test.Stage;
using DTXMania.Test.TestData;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Moq;
using Xunit;
using Layout = DTXMania.Game.Lib.UI.Layout.ConfigNeonLayout;

namespace DTXMania.Test.UI;

/// <summary>The CX Neon config screen's places and text rules, checked on the real baked fonts.</summary>
[Trait("Category", "Unit")]
[Collection("ManagedFont")]
public sealed class ConfigNeonLayoutTests
{
    private const string LongSkin =
        "ネオンCX Neon とても長いスキンの名前 with a very long Latin part 夜空と星 Special Edition 2026 完全版";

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
        return NeonFontSet.TryLoad(resources.Object, null, Enum.GetValues<NeonFace>(), "config screen")!;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Values_OfEveryRealSettingAndALongSkinName_ShouldStayClearOfNameAndArrows(bool editing)
    {
        var fonts = Fonts();
        foreach (var (name, value) in RealRows().Append(("Skin", LongSkin)))
        {
            var (nameInk, place, valueInk) = Row(fonts, name, value, editing);

            float left = editing ? place.Box.Left : place.LeftArrow.X - 6;
            Assert.True(nameInk.Right + 4 <= left, $"{name}: name ends at {nameInk.Right}, value starts at {left}");
            Assert.True(place.LeftArrow.X + 6 <= valueInk.Left, $"{name}: left arrow touches {value}");
            Assert.True(valueInk.Right <= Layout.Rows.RightArrow(0, editing).X - 6, $"{name}: right arrow touches {value}");
        }
    }

    [Fact]
    public void Value_Usual_ShouldKeepTheMockupsPlace()
    {
        var (_, place, _) = Row(Fonts(), "Input Adjust", "+1 ms", editing: true);

        Assert.Equal(new Rectangle(950, 123, 248, 43), place.Box);
        Assert.Equal(1076f, place.Text.Anchor.X);
        Assert.Equal(970f, place.LeftArrow.X);
        Assert.Equal(972f, Row(Fonts(), "Input Adjust", "+1 ms", editing: false).Place.LeftArrow.X);
    }

    [Fact]
    public void Value_Long_ShouldFirstWidenTheBoxThenNarrowThenBeCut()
    {
        var fonts = Fonts();

        var (_, wider, _) = Row(fonts, "Skin", "CX Neon Special Edition 2026", editing: true);
        var whole = wider.Text.Fit(fonts, "CX Neon Special Edition 2026")!.Value;
        var (_, longest, _) = Row(fonts, "Skin", LongSkin, editing: true);
        var cut = longest.Text.Fit(fonts, LongSkin)!.Value;

        Assert.InRange(wider.Box.Left, longest.Box.Left + 1, 949);
        Assert.Equal("CX Neon Special Edition 2026", whole.Run.Text);
        Assert.Equal(whole.Run.Scale.Y, whole.Run.Scale.X);
        Assert.EndsWith("...", cut.Run.Text);
        Assert.True(cut.Run.Scale.X < cut.Run.Scale.Y);
        Assert.Equal(1198, longest.Box.Right);
    }

    [Fact]
    public void RealRows_ShouldReachBothEndsOfANumberRange()
    {
        var values = RealRows().Where(row => row.Name == "Input Adjust").Select(row => row.Value).ToList();

        Assert.Contains("-99 ms", values);
        Assert.Contains("+99 ms", values);
    }

    [Fact]
    public void Names_OfEveryRealSetting_ShouldBeDrawnWhole()
    {
        var fonts = Fonts();
        foreach (var (name, _) in RealRows())
        {
            var label = Layout.Rows.Name(0, bright: true).Fit(fonts, name)!.Value;

            Assert.Equal(name, label.Run.Text);
            Assert.Equal(label.Run.Scale.Y, label.Run.Scale.X);
        }
    }

    [Fact]
    public void Help_OfEveryRealSetting_ShouldFitWholeInTwoLines()
    {
        var fonts = Fonts();
        foreach (var help in RealItems().Select(item => item.Description).Where(text => text.Length > 0))
        {
            var lines = NeonConfigView.HelpLines(fonts, help);

            Assert.InRange(lines.Count, 1, 2);
            Assert.Equal(help, string.Join(' ', lines.Select(line => line.Run.Text)));
            Assert.All(lines, line => Assert.Equal(line.Run.Scale.Y, line.Run.Scale.X));
        }
    }

    [Fact]
    public void Help_TooLong_ShouldEndInTheSecondLine()
    {
        var lines = NeonConfigView.HelpLines(Fonts(), string.Join(' ', Enumerable.Repeat("explanation", 60)));

        Assert.Equal(2, lines.Count);
        Assert.EndsWith("...", lines[1].Run.Text);
        Assert.All(lines, line => Assert.True(line.Size.X <= Layout.Help.Width));
    }

    [Fact]
    public void StatusRowsHelpAndFooter_ShouldNotOverlap()
    {
        var fonts = Fonts();
        var status = Ink(Layout.Status, Layout.Status.Fit(fonts, "Importing (gjpqy) 12/345")!.Value);
        var help = Layout.Help.Lines.Select(line => Ink(line, line.Fit(fonts, "Applies (gjpqy) |")!.Value)).ToList();

        Assert.True(status.Top >= Layout.Header.Box.Bottom, $"{status}");
        Assert.True(status.Bottom <= Layout.Rows.Area.Top, $"{status}");
        Assert.True(help[0].Top >= Layout.Rows.Area.Bottom, $"{help[0]}");
        Assert.True(help[1].Top >= help[0].Bottom, $"{help[0]} {help[1]}");
        Assert.True(help[1].Bottom <= Layout.Footer.Box.Top, $"{help[1]}");
        Assert.True(Layout.Position.Track.Left >= Layout.Rows.Area.Right);
        Assert.True(Layout.Position.Track.Right <= Layout.Screen.Right);
    }

    [Fact]
    public void Rows_ShouldFollowEachOtherWithoutOverlap()
    {
        for (int row = 1; row < Layout.Rows.Visible; row++)
            Assert.True(Layout.Rows.Art(row).Top > Layout.Rows.Art(row - 1).Bottom);
        Assert.Equal(Layout.Rows.Area.Bottom, Layout.Rows.Art(Layout.Rows.Visible - 1).Bottom);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(9)]
    public void PositionBar_ShouldRunFromEndToEndOfItsTrack(int count)
    {
        var top = Layout.Position.Thumb(0, count)!.Value;
        var bottom = Layout.Position.Thumb(count - Layout.Rows.Visible, count)!.Value;

        Assert.Equal(Layout.Position.Track.Top, top.Top);
        Assert.Equal(Layout.Position.Track.Bottom, bottom.Bottom);
        Assert.True(bottom.Top > top.Top);
        Assert.InRange(top.Height / (float)Layout.Position.Track.Height, 7.5f / count, 8f / count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(8)]
    public void PositionBar_WhenEverythingIsVisible_ShouldBeHidden(int count) =>
        Assert.Null(Layout.Position.Thumb(0, count));

    [Theory]
    [InlineData(0, "SYSTEM")]
    [InlineData(1, "DRUMS")]
    [InlineData(2, "EXIT")]
    public void Category_Current_ShouldStandTwelvePixelsFurtherRight(int category, string word)
    {
        var fonts = Fonts();
        var dark = Layout.Categories.Place(category, current: false);
        var bright = Layout.Categories.Place(category, current: true);

        Assert.Equal(dark.Art + new Point(12, 0), bright.Art);
        Assert.Equal(dark.Icon.Location + new Point(12, 0), bright.Icon.Location);
        Assert.Equal(dark.Text.Anchor + new Vector2(12, 0), bright.Text.Anchor);
        Assert.True(Ink(dark.Text, dark.Text.Fit(fonts, word)!.Value).Left > dark.Icon.Right - 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Footer_PadsIconsAndWords_ShouldNotTouch(bool editing)
    {
        var fonts = Fonts();
        var parts = Layout.Footer.Pads(editing).Select(pad => pad.Bounds)
            .Append(Layout.Footer.Back.Bounds).Append(Layout.Footer.Confirm.Bounds).ToList();
        if (editing)
        {
            parts.Add(Ink(Layout.Footer.Increase, Layout.Footer.Increase.Fit(fonts, "Increase")!.Value));
            parts.Add(Ink(Layout.Footer.Decrease, Layout.Footer.Decrease.Fit(fonts, "Decrease")!.Value));
        }
        else
        {
            parts.Add(Layout.Footer.OtherCategory.Bounds);
        }

        Assert.All(parts, part => Assert.True(Layout.Footer.Box.Contains(part), $"{part}"));
        for (int i = 0; i < parts.Count; i++)
        {
            for (int j = i + 1; j < parts.Count; j++)
                Assert.False(parts[i].Intersects(parts[j]), $"{parts[i]} and {parts[j]}");
        }
    }

    private static (Rectangle NameInk, DTXMania.Game.Lib.UI.Layout.ConfigValuePlace Place, Rectangle ValueInk) Row(
        NeonFontSet fonts, string name, string value, bool editing)
    {
        var nameSlot = Layout.Rows.Name(0, bright: true);
        var nameLabel = nameSlot.Fit(fonts, name)!.Value;
        var place = NeonConfigView.PlaceValue(fonts, 0, nameLabel, value, bright: true, editing);
        return (Ink(nameSlot, nameLabel), place, Ink(place.Text, place.Text.Fit(fonts, value)!.Value));
    }

    private static Rectangle Ink(NeonTextSlot slot, NeonLabel label)
    {
        var topLeft = label.TopLeft(slot.Anchor, slot.Align, slot.Spacing);
        var ink = NeonText.InkBounds(label, slot.Spacing);
        // Slanted text leans about its middle: allow for the shift at its top and bottom.
        float lean = slot.Slanted ? label.Size.Y / 2f * MathF.Tan(MathHelper.ToRadians(NeonText.SlantDegrees)) : 0f;
        int left = (int)MathF.Floor(topLeft.X + ink.Left - lean);
        int top = (int)MathF.Floor(topLeft.Y + ink.Top);
        return new Rectangle(
            left, top, (int)MathF.Ceiling(topLeft.X + ink.Right + lean) - left,
            (int)MathF.Ceiling(topLeft.Y + ink.Bottom) - top);
    }

    private static List<IConfigItem> RealItems()
    {
        var (stage, inputManager) = ConfigStageTestFactory.CreateStage(resourceManager: new MockResourceManager());
        using (inputManager)
        {
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            return ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!
                .SelectMany(category => category.Items).ToList();
        }
    }

    /// <summary>Every setting with each value a player can step it to, both ends of number ranges included.</summary>
    private static IEnumerable<(string Name, string Value)> RealRows()
    {
        foreach (var item in RealItems())
        {
            yield return (item.Name, ConfigStage.GetItemValueText(item));
            if (item is NavigationConfigItem || item.Name == "Skin")
                continue;
            foreach (var step in new Action[] { item.PreviousValue, item.NextValue })
            {
                // Numbers stop at their end, lists come round to where they started.
                var first = ConfigStage.GetItemValueText(item);
                for (string last = first, value; ; last = value)
                {
                    step();
                    value = ConfigStage.GetItemValueText(item);
                    if (value == last || value == first)
                        break;
                    yield return (item.Name, value);
                }
            }
        }
    }
}
