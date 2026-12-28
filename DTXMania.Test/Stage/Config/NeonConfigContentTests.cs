#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Stage;
using DTXMania.Game.Lib.Stage.Config;
using DTXMania.Test.Helpers;
using DTXMania.Test.TestData;
using Xunit;

namespace DTXMania.Test.Stage.Config;

/// <summary>What the CX Neon config screen (DTXCX-91) shows for the stage's settings and focus.</summary>
[Trait("Category", "Unit")]
public sealed class NeonConfigContentTests
{
    private const int System = 0;
    private const int Drums = 1;
    private const int Exit = 2;

    [Theory]
    [InlineData(9, 0, 0, 0)]
    [InlineData(9, 3, 0, 3)]
    [InlineData(9, 4, 1, 3)]
    [InlineData(9, 8, 1, 7)]
    [InlineData(30, 0, 0, 0)]
    [InlineData(30, 3, 0, 3)]
    [InlineData(30, 15, 12, 3)]
    [InlineData(30, 25, 22, 3)]
    [InlineData(30, 26, 22, 4)]
    [InlineData(30, 29, 22, 7)]
    [InlineData(2, 1, 0, 1)]
    public void Create_AnyFocus_ShouldShowAWindowWithTheFocusedRow(int count, int focused, int first, int bright)
    {
        var category = Category("Numbers", count);
        category.SelectedIndex = focused;

        var content = NeonConfigContent.Create(new[] { category }, 0, false, false, "");

        Assert.Equal((count, first, bright), (content.RowCount, content.FirstRow, content.BrightRow));
        Assert.Equal(Math.Min(8, count), content.Rows.Count);
        Assert.Equal($"Item {focused}", content.Rows[bright].Name);
    }

    [Fact]
    public void Create_AfterWrappingPastEitherEnd_ShouldShowThatEnd()
    {
        var category = Category("Numbers", 30);

        category.MoveSelectionUp();
        var last = NeonConfigContent.Create(new[] { category }, 0, false, false, "");
        category.MoveSelectionDown();
        var first = NeonConfigContent.Create(new[] { category }, 0, false, false, "");

        Assert.Equal((22, 7), (last.FirstRow, last.BrightRow));
        Assert.Equal((0, 0), (first.FirstRow, first.BrightRow));
    }

    [Theory]
    [InlineData(System)]
    [InlineData(Drums)]
    public void Create_EveryRealSetting_ShouldGiveARowWithItsNameAndValue(int index)
    {
        WithRealCategories(categories =>
        {
            var category = categories[index];
            foreach (var item in category.Items)
            {
                var content = NeonConfigContent.Create(categories, index, false, false, "");
                var row = content.Rows[content.BrightRow!.Value];

                Assert.Equal(item.Name, row.Name);
                Assert.Equal(item.Description, content.Help);
                if (item.Name == "Drum Key Mapping")
                    Assert.Equal((NeonConfigRowKind.DrumMapping, ""), (row.Kind, row.Value));
                else if (item is NavigationConfigItem && item.Name != "Song Folders")
                    Assert.Equal((NeonConfigRowKind.Opens, ""), (row.Kind, row.Value));
                else
                {
                    Assert.Equal(
                        item is NavigationConfigItem ? NeonConfigRowKind.Opens : NeonConfigRowKind.Value, row.Kind);
                    Assert.Equal($"{item.Name}: {row.Value}", item.GetDisplayText());
                }
                category.MoveSelectionDown();
            }
            Assert.Equal(0, category.SelectedIndex);
        });
    }

    [Fact]
    public void Create_FocusOnTheCategories_ShouldHaveNoBrightRowAndNoHelp()
    {
        var category = Category("Numbers", 9);

        var content = NeonConfigContent.Create(new[] { category }, 0, true, false, "");

        Assert.Null(content.BrightRow);
        Assert.Equal("", content.Help);
        Assert.Equal(8, content.Rows.Count);
    }

    [Fact]
    public void Create_Exit_ShouldHaveNoRows()
    {
        WithRealCategories(categories =>
        {
            var content = NeonConfigContent.Create(categories, Exit, true, false, "Reloading songs");

            Assert.Empty(content.Rows);
            Assert.Equal((Exit, 0, 0), (content.Category, content.RowCount, content.FirstRow));
            Assert.Null(content.BrightRow);
            Assert.Equal("Reloading songs", content.Status);
        });
    }

    [Fact]
    public void Create_Editing_ShouldChangeNothingButTheFlag()
    {
        var category = Category("Numbers", 9);
        category.SelectedIndex = 5;

        var browsing = NeonConfigContent.Create(new[] { category }, 0, false, false, "status");
        var editing = NeonConfigContent.Create(new[] { category }, 0, false, true, "status");

        Assert.False(browsing.Editing);
        Assert.True(editing.Editing);
        Assert.Equal(browsing.Rows, editing.Rows);
        Assert.Equal(browsing with { Rows = editing.Rows, Editing = true }, editing);
    }

    [Fact]
    public void Create_StatusWithLineBreaks_ShouldBeOneLine()
    {
        var content = NeonConfigContent.Create(
            new[] { Category("Numbers", 2) }, 0, true, false, "Reload failed: disk error\r\n  at the root");

        // The screen has one line for it, between the header and the first row.
        Assert.Equal("Reload failed: disk error at the root", content.Status);
    }

    private static ConfigCategory Category(string name, int count) => new(
        name, "", Enumerable.Range(0, count)
            .Select(i => (IConfigItem)new ToggleConfigItem($"Item {i}", () => false, _ => { }) { Description = $"Help {i}" })
            .ToList());

    private static void WithRealCategories(Action<IReadOnlyList<ConfigCategory>> check)
    {
        var (stage, inputManager) = ConfigStageTestFactory.CreateStage(resourceManager: new MockResourceManager());
        using (inputManager)
        {
            ReflectionHelpers.InvokePrivateMethod(stage, "SetupConfigItems");
            check(ReflectionHelpers.GetPrivateField<List<ConfigCategory>>(stage, "_categories")!);
        }
    }
}
