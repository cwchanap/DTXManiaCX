using System;
using System.Collections.Generic;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI.Layout;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DTXMania.Game.Lib.Stage.Config
{
    /// <summary>
    /// The CX Neon config screen (DTXCX-91). It owns this screen's textures and fonts and
    /// draws what the content says. It decides nothing about settings, focus or input.
    /// </summary>
    internal sealed class NeonConfigView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.UiIcons, TexturePath.PadCaps,
            TexturePath.NeonConfigHeader, TexturePath.NeonConfigPictureSystem,
            TexturePath.NeonConfigPictureDrums, TexturePath.NeonConfigPictureExit,
            TexturePath.NeonConfigCategory, TexturePath.NeonConfigCategoryOn,
            TexturePath.NeonConfigRow, TexturePath.NeonConfigRowOn, TexturePath.NeonConfigValue,
            TexturePath.NeonConfigArrows, TexturePath.NeonConfigFooter, TexturePath.NeonConfigFooterEdit
        };

        private static readonly NeonFace[] Faces =
        {
            NeonFace.Black19, NeonFace.Bold15, NeonFace.Bold12, NeonFace.Medium13
        };

        private const string ScreenName = "config screen";

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly NeonCanvas _canvas;
        private bool _released;

        private NeonConfigView(NeonViewArt art, NeonFontSet fonts)
        {
            _art = art;
            _fonts = fonts;
            _canvas = new NeonCanvas(art);
        }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or face the layout
        /// needs is missing, a texture it cuts up or a face has another size than it needs, or
        /// loading fails; the stage then keeps the classic layout.
        /// </summary>
        public static NeonConfigView? TryCreate(IResourceManager resources, ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                using (new ResourceProbe(quiet: true))
                {
                    art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                    if (art != null && art.HasSizes(ConfigNeonLayout.CutArtSizes, logger, ScreenName))
                    {
                        art.Prepare(resources);
                        fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    }
                }
                if (art != null && fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                    return new NeonConfigView(art, fonts);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon config screen unavailable");
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        /// <summary>Begins and ends its own batches.</summary>
        public void Draw(SpriteBatch spriteBatch, NeonConfigContent content)
        {
            if (_released)
                return;

            _canvas.Start(spriteBatch);
            try
            {
                DrawScreen(content);
            }
            finally
            {
                _canvas.Finish();
            }
        }

        public void Release()
        {
            if (_released)
                return;

            _released = true;
            _canvas.Release();
            _art.Release();
            _fonts.Release();
        }

        /// <summary>
        /// <paramref name="help"/> broken at spaces into at most two lines; the second takes
        /// the rest and is narrowed, then cut, when that is too long.
        /// </summary>
        internal static IReadOnlyList<NeonLabel> HelpLines(NeonFontSet fonts, string help)
        {
            var slots = ConfigNeonLayout.Help.Lines;
            if (help.Length == 0 || fonts.LoadedFont(slots[0].Face) is not { } font)
                return Array.Empty<NeonLabel>();

            var lines = ConfigStage.WrapText(font, help, ConfigNeonLayout.Help.Width).ToList();
            var shown = lines.Count > 1 ? new[] { lines[0], string.Join(' ', lines.Skip(1)) } : lines.ToArray();
            return shown.Select((line, index) => slots[index].Fit(fonts, line))
                .OfType<NeonLabel>().ToList();
        }

        /// <summary>The place of <paramref name="value"/> beside the drawn <paramref name="name"/>.</summary>
        internal static ConfigValuePlace PlaceValue(
            NeonFontSet fonts, int row, NeonLabel? name, string value, bool bright, bool editing)
        {
            const float spacing = ConfigNeonLayout.LetterSpacing;
            float width = fonts.Label(NeonFace.Bold15, value, spacing: spacing)?.Width(spacing) ?? 0f;
            return ConfigNeonLayout.Rows.Value(row, name?.Width(spacing) ?? 0f, width, bright, editing);
        }

        private void DrawScreen(NeonConfigContent content)
        {
            _canvas.Image(TexturePath.NeonBackground, ConfigNeonLayout.Screen);
            _canvas.Image(TexturePath.NeonConfigHeader, ConfigNeonLayout.Header.ArtPosition);
            _canvas.Image(
                ConfigNeonLayout.Categories.Pictures[content.Category], ConfigNeonLayout.Picture.ArtPosition);
            for (int category = 0; category < ConfigNeonLayout.Categories.Count; category++)
                DrawCategory(category, category == content.Category);

            DrawText(ConfigNeonLayout.Status, content.Status);
            for (int row = 0; row < content.Rows.Count; row++)
            {
                bool bright = row == content.BrightRow;
                DrawRow(row, content.Rows[row], bright, bright && content.Editing);
            }
            DrawPosition(content);
            var help = HelpLines(_fonts, content.Help);
            for (int line = 0; line < help.Count; line++)
                _canvas.Text(help[line], ConfigNeonLayout.Help.Lines[line]);

            DrawFooter(content.Editing);
        }

        private void DrawCategory(int category, bool current)
        {
            var place = ConfigNeonLayout.Categories.Place(category, current);
            _canvas.Image(current ? TexturePath.NeonConfigCategoryOn : TexturePath.NeonConfigCategory, place.Art);
            _canvas.Icon(ConfigNeonLayout.Categories.Icon(category), place.Icon, Color.White);
            DrawText(place.Text, ConfigNeonLayout.Categories.Word(category));
        }

        private void DrawRow(int row, NeonConfigRow setting, bool bright, bool editing)
        {
            _canvas.Image(
                bright ? TexturePath.NeonConfigRowOn : TexturePath.NeonConfigRow,
                ConfigNeonLayout.Rows.Art(row).Location);
            var nameSlot = ConfigNeonLayout.Rows.Name(row, bright);
            var name = nameSlot.Fit(_fonts, setting.Name);
            _canvas.Text(name, nameSlot);

            var arrow = editing ? ConfigNeonLayout.Rows.ArrowEditing
                : bright ? ConfigNeonLayout.Rows.ArrowOnBright
                : ConfigNeonLayout.Rows.ArrowColor;
            if (setting.Kind == NeonConfigRowKind.DrumMapping)
            {
                var lanes = ConfigNeonLayout.Rows.MappingLanes;
                for (int pad = 0; pad < lanes.Count; pad++)
                    _canvas.Pad(lanes[pad], ConfigNeonLayout.Rows.MappingPad(row, pad));
                DrawArrow(ConfigNeonLayout.Rows.MappingArrow(row), arrow, editing: false, turned: false);
                return;
            }

            var value = PlaceValue(_fonts, row, name, setting.Value, bright, editing);
            if (editing)
            {
                _canvas.Sliced(
                    TexturePath.NeonConfigValue, ConfigNeonLayout.ValueBox.Art(value.Box),
                    ConfigNeonLayout.ValueBox.End, ConfigNeonLayout.ValueBox.End);
            }
            DrawText(value.Text, setting.Value);
            if (setting.Kind == NeonConfigRowKind.Value)
                DrawArrow(value.LeftArrow, arrow, editing, turned: true);
            DrawArrow(ConfigNeonLayout.Rows.RightArrow(row, editing), arrow, editing, turned: false);
        }

        /// <summary>Right, or up while editing; turned half around it is left, or down.</summary>
        private void DrawArrow(Vector2 middle, Color color, bool editing, bool turned) => _canvas.Turned(
            _art[TexturePath.NeonConfigArrows], middle, ConfigNeonLayout.Arrows.Size,
            ConfigNeonLayout.Arrows.Source(editing), turned ? 180f : 0f, color);

        private void DrawPosition(NeonConfigContent content)
        {
            if (ConfigNeonLayout.Position.Thumb(content.FirstRow, content.RowCount) is not { } thumb)
                return;

            _canvas.Fill(ConfigNeonLayout.Position.Track, ConfigNeonLayout.Position.TrackColor);
            _canvas.Fill(thumb, ConfigNeonLayout.Position.ThumbColor);
        }

        private void DrawFooter(bool editing)
        {
            _canvas.Image(
                editing ? TexturePath.NeonConfigFooterEdit : TexturePath.NeonConfigFooter,
                ConfigNeonLayout.Footer.ArtPosition);
            foreach (var (lane, bounds) in ConfigNeonLayout.Footer.Pads(editing))
                _canvas.Pad(lane, bounds);
            DrawIcon(ConfigNeonLayout.Footer.Back);
            DrawIcon(ConfigNeonLayout.Footer.Confirm);
            if (editing)
            {
                DrawText(ConfigNeonLayout.Footer.Increase, "Increase");
                DrawText(ConfigNeonLayout.Footer.Decrease, "Decrease");
            }
            else
            {
                DrawIcon(ConfigNeonLayout.Footer.OtherCategory);
            }
        }

        private void DrawIcon((NeonIcon Icon, Rectangle Bounds) icon) =>
            _canvas.Icon(icon.Icon, icon.Bounds, Color.White);

        private void DrawText(NeonTextSlot slot, string text)
        {
            if (text.Length > 0)
                _canvas.Text(slot.Fit(_fonts, text), slot);
        }
    }
}
