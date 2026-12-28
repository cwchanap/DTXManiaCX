using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;

namespace DTXMania.Game.Lib.Stage.Config
{
    /// <summary>What stands at the right of a setting's row.</summary>
    internal enum NeonConfigRowKind
    {
        /// <summary>A value between two arrows.</summary>
        Value,

        /// <summary>One arrow, after a value if there is one: the row opens or starts something.</summary>
        Opens,

        /// <summary>As <see cref="Opens"/>, with drum pads before the arrow.</summary>
        DrumMapping
    }

    /// <summary>One visible setting.</summary>
    internal sealed record NeonConfigRow(string Name, string Value, NeonConfigRowKind Kind);

    /// <summary>
    /// Everything the CX Neon config screen (DTXCX-91) shows in one frame, read from the
    /// stage's settings and focus. Texts are the game's own.
    /// </summary>
    /// <param name="Rows">The visible rows, from <paramref name="FirstRow"/> of <paramref name="RowCount"/>.</param>
    /// <param name="BrightRow">Place of the focused row among them; null while the focus is on the categories.</param>
    internal sealed record NeonConfigContent(
        int Category, int RowCount, int FirstRow, IReadOnlyList<NeonConfigRow> Rows, int? BrightRow,
        bool Editing, string Help, string Status)
    {
        public static NeonConfigContent Create(
            IReadOnlyList<ConfigCategory> categories, int current, bool focusOnCategories, bool editing, string status)
        {
            var category = categories[current];
            int first = ConfigNeonLayout.Rows.First(category.SelectedIndex, category.Items.Count);
            bool focusOnRows = !focusOnCategories && category.HasItems;
            return new NeonConfigContent(
                current,
                category.Items.Count,
                first,
                category.Items.Skip(first).Take(ConfigNeonLayout.Rows.Visible).Select(Row).ToList(),
                focusOnRows ? category.SelectedIndex - first : null,
                editing,
                focusOnRows ? category.SelectedItem!.Description : string.Empty,
                NeonText.SingleLine(status)!);
        }

        private static NeonConfigRow Row(IConfigItem item)
        {
            if (item.Name == ConfigStage.DrumKeyMappingName)
                return new NeonConfigRow(item.Name, string.Empty, NeonConfigRowKind.DrumMapping);

            var value = ConfigStage.GetItemValueText(item);
            return item is NavigationConfigItem
                ? new NeonConfigRow(
                    item.Name, value == ConfigStage.OpensMarker ? string.Empty : value, NeonConfigRowKind.Opens)
                : new NeonConfigRow(item.Name, value, NeonConfigRowKind.Value);
        }
    }
}
