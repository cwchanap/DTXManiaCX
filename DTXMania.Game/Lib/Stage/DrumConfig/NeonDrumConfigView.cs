using System;
using System.Linq;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.Neon;
using DTXMania.Game.Lib.UI;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using N = DTXMania.Game.Lib.UI.Layout.DrumConfigNeonLayout;

namespace DTXMania.Game.Lib.Stage.DrumConfig
{
    /// <summary>
    /// The CX Neon drum mapping screen (DTXCX-90). It owns this screen's textures and fonts
    /// and draws one frame from the stage's <see cref="DrumConfigView"/>. It decides nothing.
    /// </summary>
    internal sealed class NeonDrumConfigView
    {
        private static readonly string[] ArtFiles =
        {
            TexturePath.NeonBackground, TexturePath.DrumKitSet, TexturePath.UiIcons, TexturePath.PadCaps,
            TexturePath.NeonDrumMapHeader, TexturePath.NeonDrumMapFooter, TexturePath.NeonDrumMapRow,
            TexturePath.NeonDrumMapRowSelected, TexturePath.NeonDrumMapRowUnbound, TexturePath.NeonDrumMapRowFlash,
            TexturePath.NeonDrumMapPadFlash, TexturePath.NeonDrumMapPadHalo, TexturePath.NeonDrumMapPlate,
            TexturePath.NeonDrumMapBadge, TexturePath.NeonDrumMapChips, TexturePath.NeonDrumMapDialog
        };

        private static readonly NeonFace[] Faces =
        {
            NeonFace.Medium13, NeonFace.Medium19, NeonFace.Bold11, NeonFace.Bold12, NeonFace.Bold13, NeonFace.Bold15,
            NeonFace.Black19, NeonFace.Caps11, NeonFace.Caps13
        };

        private const string ScreenName = "drum mapping screen";
        private const float HoverAlpha = 0.4f;
        private const float RowPencilAlpha = 0.55f;

        private readonly NeonViewArt _art;
        private readonly NeonFontSet _fonts;
        private readonly NeonCanvas _canvas;
        private bool _released;

        private NeonDrumConfigView(NeonViewArt art, NeonFontSet fonts)
        {
            _art = art;
            _fonts = fonts;
            _canvas = new NeonCanvas(art);
            ChipSizes = N.Chips.Sizes(
                text => Width(N.Chips.Value, text), text => Width(N.Chips.Prefix, text));
        }

        /// <summary>The plate's chip sizes with this view's fonts; the rows measure keys with them too.</summary>
        public DrumChipSizes ChipSizes { get; }

        /// <summary>
        /// Null, with the reason logged and nothing held, when a texture or face is missing or
        /// has another size than the layout needs; the stage then keeps the classic page.
        /// </summary>
        public static NeonDrumConfigView? TryCreate(IResourceManager resources, ILogger? logger = null)
        {
            NeonViewArt? art = null;
            NeonFontSet? fonts = null;
            try
            {
                using var probe = new ResourceProbe(quiet: true);
                art = NeonViewArt.TryLoad(resources, logger, ArtFiles, ScreenName);
                if (art != null && HasSheetSizes(art, logger))
                {
                    art.Prepare(resources);
                    fonts = NeonFontSet.TryLoad(resources, logger, Faces, ScreenName);
                    if (fonts != null && fonts.HasBakedSizes(logger, ScreenName))
                        return new NeonDrumConfigView(art, fonts);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "CX Neon drum mapping screen unavailable");
            }

            art?.Release();
            fonts?.Release();
            return null;
        }

        private static bool HasSheetSizes(NeonViewArt art, ILogger? logger)
        {
            foreach (var (path, size) in N.SheetSizes)
            {
                if (art[path].Width == size.X && art[path].Height == size.Y)
                    continue;
                logger?.LogInformation(
                    "CX Neon {Screen} unavailable: {File} is not {Width}x{Height}", ScreenName, path, size.X, size.Y);
                return false;
            }
            return true;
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

        /// <summary>Begins and ends its own batches.</summary>
        public void Draw(SpriteBatch spriteBatch, DrumConfigView view)
        {
            if (_released)
                return;

            _canvas.Start(spriteBatch);
            try
            {
                _canvas.Image(TexturePath.NeonBackground, Point.Zero);
                DrawHeader(view);
                DrawKit(view);
                DrawPlate(view);
                DrawStatus(view.Status);
                DrawRows(view);
                DrawFooter(view);
                if (view.ResetPrompt is { IsOpen: true } prompt)
                    DrawPrompt(prompt);
            }
            finally
            {
                _canvas.Finish();
            }
        }

        private void DrawHeader(DrumConfigView view)
        {
            _canvas.Image(TexturePath.NeonDrumMapHeader, Point.Zero);
            _canvas.Icon(NeonIcon.Settings, N.Header.GearIcon, Color.White);

            var name = N.Header.Device.Fit(_fonts, view.Midi.Text);
            var midi = N.Header.Midi.Fit(_fonts, "MIDI");
            var (dot, midiLeft) = N.Header.Place(name?.Width() ?? 0f, midi?.Width(N.Header.Midi.Spacing) ?? 0f);
            _canvas.Text(midi, N.Header.Midi with { Anchor = midiLeft });
            var color = view.Midi.Connected ? N.Header.Connected : N.Header.NotConnected;
            foreach (var (bounds, coverage) in NeonShapes.Disc(
                dot.Location.ToVector2() + new Vector2(N.Header.DotSize / 2f), N.Header.DotSize / 2f))
                _canvas.Fill(bounds, color * coverage);
            _canvas.Text(name, N.Header.Device);
        }

        private void DrawKit(DrumConfigView view)
        {
            _canvas.Image(TexturePath.DrumKitSet, N.Kit.Art);
            for (int lane = 0; lane < N.PadNames.Count; lane++)
            {
                var center = N.Kit.PadCenter(lane);
                bool selected = lane == view.SelectedLane;
                if (view.FlashOf(lane) is > 0f and var flash)
                {
                    _canvas.Image(
                        _art[TexturePath.NeonDrumMapPadFlash], N.Badge.FlashPlace(center), null,
                        N.PadColors[lane] * flash);
                }
                if (selected)
                {
                    DrawBadge(center, N.Badge.Glow, N.PadColors[lane]);
                    DrawBadge(center, N.Badge.Disk, Color.White);
                }
                else
                {
                    if (lane == view.HoveredLane)
                        DrawBadge(center, N.Badge.Glow, Color.White * HoverAlpha);
                    var halo = N.Badge.Halo(lane);
                    _canvas.Image(
                        _art[TexturePath.NeonDrumMapPadHalo], halo.Destination, halo.Source, N.PadColors[lane]);
                }
                DrawPad(lane, N.Kit.Pad(lane, selected));
            }
        }

        private void DrawBadge(Point center, Rectangle cell, Color color) =>
            _canvas.Image(_art[TexturePath.NeonDrumMapBadge], N.Badge.Place(center), cell, color);

        private void DrawPad(int lane, Rectangle box)
        {
            var source = _art.PadSource(lane);
            _canvas.Image(_art[TexturePath.PadCaps], N.Contain(source.Size, box), source, Color.White);
        }

        private void DrawPlate(DrumConfigView view)
        {
            var plate = _art[TexturePath.NeonDrumMapPlate];
            int lane = view.SelectedLane;
            _canvas.Image(plate, N.Plate.Art, N.Plate.DarkSource, Color.White);
            _canvas.Image(plate, N.Plate.Art, N.Plate.TintSource, lane >= 0 ? N.PadColors[lane] : N.Danger);
            if (lane < 0)
            {
                _canvas.Icon(NeonIcon.Reset, N.Plate.ResetIcon, Color.White);
                Write(N.Plate.Name, N.Plate.ResetTitle);
                Write(N.Plate.Note, N.Plate.ResetNote);
                return;
            }

            DrawPad(lane, N.Plate.Pad);
            Write(N.Plate.Name, N.PadNames[lane].ToUpperInvariant());
            if (view.Listening)
                Write(N.Plate.ListeningLabel, N.Plate.ListeningText);
            _canvas.Icon(view.Listening ? NeonIcon.Back : NeonIcon.Edit, N.Plate.Button, Color.White);
            DrawPlateChips(view.Plate);
        }

        private void DrawPlateChips(DrumBindingRow? plate)
        {
            if (plate == null)
                return;

            foreach (var chip in plate.Chips)
                DrawChip(chip);
            if (plate.HiddenCount > 0)
                Write(N.Chips.More with { Anchor = plate.OverflowPosition }, $"+{plate.HiddenCount}");
            if (plate.Chips.Count > 0)
                return;

            var area = N.Plate.ChipArea;
            var text = N.Chips.Value.Fit(_fonts, N.Plate.UnboundText);
            var box = area with { Width = (int)MathF.Ceiling(text?.Width(N.Chips.Value.Spacing) ?? 0f) + 2 * N.Chips.PadX };
            Stretched(N.Chips.Unbound, box);
            _canvas.Text(text, N.Chips.Value with
            {
                Color = N.DangerText,
                Anchor = new Vector2(box.X + N.Chips.PadX, box.Center.Y)
            });
        }

        private void DrawChip(DrumChip chip)
        {
            Stretched(chip.Focused ? N.Chips.Focused : N.Chips.Plain, chip.Bounds);
            float x = chip.Bounds.X + N.Chips.PadX;
            float y = chip.Bounds.Center.Y;
            x += Write(N.Chips.Prefix with { Anchor = new(x, y) }, chip.Prefix) + N.Chips.PrefixGap;
            x += Write(N.Chips.Value with { Anchor = new(x, y) }, chip.Value) + N.Chips.VelocityGap;
            if (chip.Velocity != null)
                Write(N.Chips.Velocity with { Anchor = new(x, y) }, chip.Velocity);
            if (!chip.Focused)
                return;

            if (chip.Kind == DrumChipKind.Midi)
            {
                Slice(TexturePath.NeonDrumMapChips, N.Chips.Button(N.Chips.Minus, chip.Decrement));
                Slice(TexturePath.NeonDrumMapChips, N.Chips.Button(N.Chips.Plus, chip.Increment));
            }
            Slice(TexturePath.NeonDrumMapChips, N.Chips.Button(N.Chips.Remove, chip.Remove));
        }

        private void DrawStatus(DrumStatusLine status)
        {
            var tone = N.Status.Text with { Color = N.Status.ColorOf(status.Tone) };
            var parts = new[] { (tone, status.Text), (N.Status.Emphasis, status.Emphasis), (tone, status.Suffix) }
                .Where(part => !string.IsNullOrEmpty(part.Item2)).ToArray();

            // All parts are narrowed alike when the line is too long.
            float total = parts.Sum(part => Width(part.Item1, part.Item2));
            float share = total > N.Status.MaxWidth ? N.Status.MaxWidth / total : 1f;
            var left = N.Status.Left;
            foreach (var (slot, text) in parts)
            {
                int room = share < 1f ? (int)(Width(slot, text) * share) : 0;
                left.X += Write(slot with { Anchor = left, MaxWidth = room }, text);
            }
        }

        private void DrawRows(DrumConfigView view)
        {
            foreach (var (text, slot) in N.Rows.Heads)
                Write(slot, text);
            foreach (var row in view.Rows)
                DrawRow(view, row);
        }

        private void DrawRow(DrumConfigView view, DrumBindingRow row)
        {
            int lane = row.Lane;
            bool selected = lane == view.SelectedLane;
            bool unbound = N.Rows.IsUnbound(row);
            float flash = view.FlashOf(lane);
            var art = N.Rows.Art(lane);
            _canvas.Image(
                selected ? TexturePath.NeonDrumMapRowSelected
                : unbound ? TexturePath.NeonDrumMapRowUnbound
                : TexturePath.NeonDrumMapRow, art);
            if (flash > 0f)
                _canvas.Image(_art[TexturePath.NeonDrumMapRowFlash], art, null, N.PadColors[lane] * flash);
            else if (lane == view.HoveredLane && !selected)
                _canvas.Image(TexturePath.NeonDrumMapRowFlash, art, HoverAlpha);

            var textColor = selected ? N.DarkText : Color.White;
            DrawPad(lane, N.Rows.Pad(lane));
            var nameLeft = N.Rows.NameLeft(lane);
            float nameWidth = Write(N.Rows.Name with { Color = textColor, Anchor = nameLeft }, N.PadNames[lane]);
            if (unbound)
            {
                var tag = N.Rows.Unbound with { Anchor = nameLeft + new Vector2(nameWidth + N.Rows.UnboundGap, 0f) };
                Write(selected ? tag with { Color = N.Rows.UnboundSelected } : tag, N.Rows.UnboundText);
            }

            DrumChip? key = null, note = null;
            foreach (var chip in row.Chips)
            {
                if (chip.Kind == DrumChipKind.Key)
                    key = chip;
                else
                    note = chip;
            }

            var more = selected ? N.Chips.More with { Color = N.Rows.MoreSelected } : N.Chips.More;
            bool listening = lane == view.ListeningLane;
            var cap = key is { } bound && !listening ? bound.Bounds : N.Rows.Cap(lane, 0f);
            Stretched(N.Chips.KeyCap, cap);
            Write(
                N.Rows.KeyText with { Anchor = cap.Center.ToVector2() },
                listening ? N.Rows.ListeningText : key?.Value ?? N.Rows.NoneText);
            if (key is { More: > 0 } keys && !listening)
                Write(more with { Anchor = N.Rows.KeyMoreLeft(lane, cap) }, $"+{keys.More}");
            Write(N.Rows.Note with { Color = textColor, Anchor = N.Rows.NoteCenter(lane) }, note?.Value ?? N.Rows.NoneText);
            if (note is { More: > 0 } notes)
                Write(more with { Anchor = N.Rows.NoteMoreLeft(lane) }, $"+{notes.More}");
            _canvas.Icon(
                NeonIcon.Edit, N.Rows.Pencil(lane), Color.White * (selected ? 1f : RowPencilAlpha));

            if (flash > 0f && view.FlashTextOf(lane) is { } hit)
                DrawHit(lane, hit, flash);
        }

        private void DrawHit(int lane, string hit, float flash)
        {
            var label = N.Rows.Hit.Fit(_fonts, NeonText.SingleLine(hit));
            // Solid until the last third, so that the note it covers does not show through.
            float alpha = Math.Min(1f, 3f * flash);
            var box = N.Rows.HitBox(lane, label?.Width(N.Rows.Hit.Spacing) ?? 0f);
            _canvas.SlantedFill(box, N.Rows.HitBack * alpha);
            _canvas.Text(label, N.Rows.Hit with
            {
                Color = NeonPalette.Mix(N.PadColors[lane], Color.White, 0.65f) * alpha,
                Anchor = N.Rows.HitRight(box)
            });
        }

        private void DrawFooter(DrumConfigView view)
        {
            _canvas.Image(TexturePath.NeonDrumMapFooter, N.Footer.ArtPosition);
            foreach (var (lane, bounds) in N.Footer.Pads)
                DrawPad(lane, bounds);
            _canvas.Icon(NeonIcon.Back, N.Footer.BackIcon, Color.White);
            _canvas.Icon(NeonIcon.Confirm, N.Footer.ConfirmIcon, Color.White);
            if (view.ResetFocused || view.ResetHovered)
            {
                DrawBadge(
                    N.Footer.Reset.Center, N.Badge.ResetRing, Color.White * (view.ResetFocused ? 1f : HoverAlpha));
            }
            _canvas.Icon(NeonIcon.Reset, N.Footer.ResetIcon, Color.White);

            if (!view.Listening)
                return;
            foreach (var wash in N.Footer.Washes)
                Stretched(N.Chips.Wash, wash);
            if (!view.LeftCymbalStops)
                Stretched(N.Chips.Wash, N.Footer.LeftCymbalWash);
        }

        private void DrawPrompt(ConfirmPrompt prompt)
        {
            _canvas.Fill(new Rectangle(0, 0, 1280, 720), N.Dialog.Shade);
            _canvas.Image(
                _art[TexturePath.NeonDrumMapDialog], N.Dialog.Panel, N.Dialog.PanelSource, Color.White);
            Write(N.Dialog.Title, prompt.Title);
            var lines = prompt.Message.Split('\n');
            for (int i = 0; i < lines.Length; i++)
                Write(N.Dialog.Message(i), lines[i]);
            Write(N.Dialog.Hint, ConfirmPrompt.Hint);
            DrawButton(confirm: false, !prompt.ConfirmFocused, prompt.CancelLabel);
            DrawButton(confirm: true, prompt.ConfirmFocused, prompt.ConfirmLabel);
        }

        private void DrawButton(bool confirm, bool focused, string text)
        {
            var (art, label) = N.Dialog.Button(confirm, focused);
            Slice(TexturePath.NeonDrumMapDialog, art);
            Write(label, text);
        }

        private void Stretched(int cell, Rectangle box)
        {
            foreach (var slice in N.Chips.Stretched(cell, box))
                Slice(TexturePath.NeonDrumMapChips, slice);
        }

        private void Slice(string path, NeonSlice slice) =>
            _canvas.Image(_art[path], slice.Destination, slice.Source, Color.White);

        /// <summary>Draws a text in its slot and returns how wide it is.</summary>
        private float Write(NeonTextSlot slot, string? text)
        {
            var label = slot.Fit(_fonts, text);
            _canvas.Text(label, slot);
            return label?.Width(slot.Spacing) ?? 0f;
        }

        private float Width(NeonTextSlot slot, string? text) =>
            slot.Fit(_fonts, text)?.Width(slot.Spacing) ?? 0f;
    }
}
