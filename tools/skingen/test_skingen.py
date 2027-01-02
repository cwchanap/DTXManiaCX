import hashlib
import json
import math
import os
import re
import tempfile
import unittest

from PIL import Image, ImageChops

import generate_source
import neon_art
import neon_config
import neon_drum_mapping
import neon_gameplay
import neon_result
import neon_song_select
import neon_song_transition
import neon_startup
import neon_tab
import neon_title
import skingen


class ScanTexturePathTests(unittest.TestCase):
    def test_scan_finds_known_constants_and_expands_lane_templates(self):
        paths = skingen.scan_texture_paths()
        self.assertIn("Graphics/1_background.jpg", paths)
        self.assertIn("Graphics/7_chips_drums.png", paths)
        # f-string lane templates must expand to all 10 lane codes
        self.assertIn("Graphics/ScreenPlayDrums chip fire_LC.png", paths)
        self.assertIn("Graphics/ScreenPlayDrums chip star_RD.png", paths)
        # a bare prefix (no extension) must not appear
        for p in paths:
            self.assertTrue(p.endswith((".png", ".jpg", ".jpeg", ".mp4")), p)

    def test_scan_marks_video_as_present(self):
        self.assertIn("Graphics/7_background.mp4", skingen.scan_texture_paths())

    def test_manifest_covers_every_scanned_texture_path(self):
        """Guard against bootstrap-forget drift: every path that
        scan_texture_paths() discovers in TexturePath.cs must have a
        corresponding entry in manifest.json. If a new texture constant is
        added to TexturePath.cs but `skingen.py bootstrap` is not re-run,
        the asset would be silently absent from the pack."""
        manifest = skingen.load_manifest(skingen.MANIFEST_PATH)
        manifest_keys = set(manifest.get("assets", {}).keys())
        scanned = set(skingen.scan_texture_paths())
        missing = sorted(scanned - manifest_keys)
        self.assertEqual(missing, [],
                         "TexturePath.cs has paths absent from manifest.json "
                         "(run `python tools/skingen/skingen.py bootstrap`):\n  " +
                         "\n  ".join(missing))


class ArcadeSheetTests(unittest.TestCase):
    def test_skill_icon_sheet_leaves_reserved_f_column_blank_without_shifting_badges(self):
        manifest = skingen.load_manifest(skingen.MANIFEST_PATH)
        cells = manifest["assets"]["Graphics/5_skill icon.png"]["recipe"]["cells"]
        self.assertFalse(any(cell.get("x") == 245 for cell in cells))
        self.assertEqual("FC", next(cell.get("text") for cell in cells if cell.get("x") == 280))
        self.assertEqual("EX", next(cell.get("text") for cell in cells if cell.get("x") == 315))

        path = os.path.join(skingen.REPO_ROOT, "System", "Graphics", "5_skill icon.png")
        with Image.open(path) as sheet:
            alpha = sheet.getchannel("A")
            self.assertIsNone(alpha.crop((245, 0, 280, 53)).getbbox())

    def test_bundled_sheets_have_art_in_every_mapped_cell(self):
        for name, rows, used in (("7_pads.png", 3, 10), ("ui_icons.png", 6, 24)):
            with Image.open(os.path.join(skingen.REPO_ROOT, "System", "Graphics", name)) as sheet:
                self.assertEqual(sheet.size, (384, 96 * rows))
                alpha = sheet.getchannel("A")
                for index in range(4 * rows):
                    with self.subTest(name=name, index=index):
                        x, y = (index % 4) * 96, (index // 4) * 96
                        tile = alpha.crop((x, y, x + 96, y + 96))
                        self.assertEqual(tile.getbbox() is not None, index < used)


class NeonSongSelectArtTests(unittest.TestCase):
    """HPA-1107 song select art: new 5_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_song_select.pieces(generate_source.LANE_COLORS)}

    def test_every_piece_has_a_texture_constant(self):
        self.assertEqual(
            {p for p in skingen.scan_texture_paths() if p.startswith("Graphics/5_neon_")},
            set(self.built))

    def test_every_piece_is_registered_with_its_size(self):
        assets = skingen.load_manifest(skingen.MANIFEST_PATH)["assets"]
        for rel, image in self.built.items():
            with self.subTest(rel=rel):
                entry = assets[rel]
                self.assertEqual((entry["width"], entry["height"]), image.size)
                self.assertEqual(entry["recipe"], {"type": "copy", "source": rel[len("Graphics/"):]})
                self.assertEqual(image.mode, "RGBA")

    def test_committed_art_matches_the_generator(self):
        for rel, image in self.built.items():
            path = os.path.join(skingen.REPO_ROOT, "System", rel)
            with self.subTest(rel=rel), Image.open(path) as committed:
                self.assertEqual(committed.size, image.size)
                # Premultiplied, so the colour of transparent pixels is ignored.
                diff = ImageChops.difference(
                    committed.convert("RGBA").convert("RGBa"), image.convert("RGBa"))
                # Resampling may round a level or two differently elsewhere.
                self.assertLessEqual(
                    max(high for _, high in diff.getextrema()), 2,
                    "stale art: run generate_source.py, then skingen.py compose")

    def test_selected_row_glow_fades_out_inside_the_file(self):
        alpha = self.built["Graphics/5_neon_row_selected.png"].getchannel("A")
        width, height = alpha.size
        for side, box in (("left", (0, 0, 1, height)), ("top", (0, 0, width, 1)),
                          ("right", (width - 1, 0, width, height)),
                          ("bottom", (0, height - 1, width, height))):
            with self.subTest(side=side):
                self.assertEqual(alpha.crop(box).getextrema()[1], 0)

    def test_confirm_plates_moved_out_of_the_footers(self):
        pads = self.built["Graphics/5_neon_footer_pads.png"]
        keys = self.built["Graphics/5_neon_footer_keys.png"]
        confirm_pads = self.built["Graphics/5_neon_confirm_pads.png"]
        confirm_keys = self.built["Graphics/5_neon_confirm_keys.png"]

        self.assertEqual((275, 65), confirm_pads.size)
        self.assertEqual((265, 59), confirm_keys.size)
        self.assertGreater(confirm_pads.getpixel((95, 45))[2], 220)
        self.assertGreater(confirm_keys.getpixel((100, 30))[2], 220)
        self.assertLess(pads.getpixel((1100, 700 - 645))[2], 100)
        self.assertLess(keys.getpixel((1115, 691 - 651))[2], 100)

    def test_rank_originals_are_the_supplied_256px_badges(self):
        for rank in neon_song_select.RANKS:
            path = os.path.join(neon_song_select.RANK_DIR, "rank-%s.png" % rank)
            with self.subTest(rank=rank), Image.open(path) as source:
                self.assertEqual(max(source.size), 256)

    def test_rank_badge_scales_into_the_box_without_colour_fringes(self):
        # The transparent surround is green; it must not bleed into the edge.
        source = Image.new("RGBA", (256, 200), (0, 255, 0, 0))
        source.paste((255, 0, 0, 255), (10, 10, 246, 190))

        fitted = neon_song_select.fit_badge(source)

        self.assertEqual(fitted.size, (96, 96))
        solid = [pixel for pixel in fitted.getdata() if pixel[3] > 16]
        self.assertTrue(solid)
        self.assertLess(max(pixel[1] for pixel in solid), 8)
        left, top, right, bottom = fitted.getchannel("A").getbbox()
        self.assertLessEqual(abs(left - (96 - right)), 1)
        self.assertLessEqual(abs(top - (96 - bottom)), 1)


class CodeDrawnArtChecks:
    """What holds for every module of code-drawn *_neon_* files; a class sets built and owns."""

    def test_every_piece_has_a_texture_constant(self):
        self.assertEqual({p for p in skingen.scan_texture_paths() if self.owns(p)}, set(self.built))

    def test_every_piece_is_registered_with_its_size(self):
        assets = skingen.load_manifest(skingen.MANIFEST_PATH)["assets"]
        for rel, image in self.built.items():
            with self.subTest(rel=rel):
                entry = assets[rel]
                self.assertEqual((entry["width"], entry["height"]), image.size)
                self.assertEqual(entry["recipe"], {"type": "copy", "source": rel[len("Graphics/"):]})
                self.assertEqual(image.mode, "RGBA")

    def test_committed_art_matches_the_generator(self):
        for rel, image in self.built.items():
            path = os.path.join(skingen.REPO_ROOT, "System", rel)
            with self.subTest(rel=rel), Image.open(path) as committed:
                self.assertEqual(committed.size, image.size)
                diff = ImageChops.difference(
                    committed.convert("RGBA").convert("RGBa"), image.convert("RGBa"))
                self.assertLessEqual(
                    max(high for _, high in diff.getextrema()), 2,
                    "stale art: run generate_source.py, then skingen.py compose")

    def test_no_prompt_is_written_for_code_drawn_art(self):
        with tempfile.TemporaryDirectory() as tmp:
            manifest = os.path.join(tmp, "manifest.json")
            descriptors = os.path.join(tmp, "descriptors.json")
            out = os.path.join(tmp, "PROMPTS.md")
            with open(manifest, "w", encoding="utf-8") as f:
                json.dump({"assets": {
                    rel: {"width": image.width, "height": image.height, "optional": False,
                          "recipe": {"type": "copy", "source": rel[len("Graphics/"):]}}
                    for rel, image in self.built.items()}}, f)
            with open(descriptors, "w", encoding="utf-8") as f:
                json.dump({"families": {}, "assets": {}}, f)

            self.assertEqual(skingen.render_prompts(manifest, descriptors, "S", out), [])

            with open(out, encoding="utf-8") as f:
                text = f.read()
            for rel in self.built:
                self.assertNotIn(rel, text)

class NeonGameplayArtTests(CodeDrawnArtChecks, unittest.TestCase):
    """DTXCX-93 Lanes gameplay art: new 7_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_gameplay.pieces(generate_source.LANE_COLORS)}

    @staticmethod
    def owns(path):
        return path.startswith("Graphics/7_neon_") and not path.startswith("Graphics/7_neon_tab_")

    def art(self, name):
        return self.built["Graphics/7_neon_%s.png" % name]

    def test_chips_take_their_colours_from_the_palette_with_the_bass_last(self):
        palette = [(10 * i + 20, 200 - 15 * i, 90, 255) for i in range(10)]
        sheet = neon_gameplay.chips(palette)
        cell_w, _ = neon_gameplay.CHIP_CELL
        margin = neon_gameplay.CHIP_MARGIN
        # Row 5 of the body is the pure lane colour between the top light and the stripe.
        colors = [sheet.getpixel((i * cell_w + margin + 30, margin + 5))[:3] for i in range(11)]

        for seen, wanted in zip(colors, palette + [palette[5]]):
            for a, b in zip(seen, wanted[:3]):
                self.assertAlmostEqual(a, b, delta=25)
        self.assertEqual(colors[10], colors[5])

    def test_chip_body_is_62_by_15(self):
        cell = self.art("chips").crop((0, 0) + neon_gameplay.CHIP_CELL)
        body = cell.getchannel("A").point(lambda v: 255 if v > 250 else 0).getbbox()

        self.assertEqual((body[2] - body[0], body[3] - body[1]), neon_gameplay.CHIP_BODY)

    def test_judgment_words_stay_off_their_cell_edges(self):
        sheet = self.art("judgements").getchannel("A")
        pitch_x, pitch_y = neon_gameplay.WORD_PITCH
        for rank, word in enumerate(neon_gameplay.WORDS):
            for row in (0, 1):
                cell = sheet.crop((rank * pitch_x, row * pitch_y,
                                   rank * pitch_x + 80, row * pitch_y + 21))
                # The glow fades out at the edge; outline and letters never reach it.
                limit = 0 if row == 0 else 12
                for edge in ((0, 0, 80, 1), (0, 20, 80, 21), (0, 0, 1, 21), (79, 0, 80, 21)):
                    with self.subTest(word=word, row=row, edge=edge):
                        self.assertLessEqual(cell.crop(edge).getextrema()[1], limit)

    def test_letters_keep_their_counters_open(self):
        # A letter's hole shows the dark outline, not the letter's own ink.
        mask = neon_gameplay.judgement_word(3, False).convert("RGB")
        light = [sum(mask.getpixel((x, y))) > 300 for y in (8,) for x in range(80)]
        runs = sum(1 for before, now in zip([False] + light, light) if now and not before)

        self.assertGreaterEqual(runs, 7, "P, O, O and R each show both sides of their hole")

    def test_the_layout_steps_combo_digits_as_the_font_does(self):
        path = os.path.join(skingen.REPO_ROOT, "DTXMania.Game", "Lib", "UI", "Layout",
                            "PerformanceNeonLayout.cs")
        with open(path, encoding="utf-8") as f:
            listed = re.search(r"ComboAdvances[^{]*{([^}]*)}", f.read()).group(1)

        self.assertEqual([int(v) for v in listed.split(",")], neon_gameplay.combo_advances())

    def test_the_layout_cuts_the_bar_pieces_where_they_are_drawn(self):
        path = os.path.join(skingen.REPO_ROOT, "DTXMania.Game", "Lib", "UI", "Layout",
                            "PerformanceNeonLayout.cs")
        with open(path, encoding="utf-8") as f:
            source = f.read()
        listed = {
            name: tuple(int(v) for v in values.split(","))
            for name, values in re.findall(
                r"Rectangle ((?:Life|Song)(?:Track|Fill|Stripes|Edge)) = new\(([^)]*)\)", source)}
        drawn = {name.title().replace("_", ""): rect
                 for name, rect in neon_gameplay.bar_rects().items()}

        self.assertEqual(listed, drawn)
        for constant, value in (("LifeEdgePad", neon_gameplay.LIFE_EDGE_PAD),
                                ("SongEdgePad", neon_gameplay.SONG_EDGE_PAD),
                                ("BarEdgeInset", neon_gameplay.EDGE_END)):
            self.assertIn("int %s = %d;" % (constant, value), source)

    def test_lane_frame_stands_outside_the_floor(self):
        alpha = self.art("lanes").getchannel("A")
        left = neon_gameplay.LANES_LEFT - 258
        self.assertEqual(alpha.getpixel((left, 360)), 255)
        self.assertEqual(alpha.getpixel((left - 1, 360)), 255)
        self.assertLess(alpha.getpixel((0, 360)), 40)

    def test_hit_line_is_three_white_rows_on_581(self):
        line = self.art("hit_line").convert("RGBA")
        rows = [y for y in range(line.height) if line.getpixel((350, y)) == (255, 255, 255, 255)]

        self.assertEqual([561 + y for y in rows], [580, 581, 582])

    def test_jacket_frame_is_open_behind_the_picture(self):
        alpha = self.art("jacket_frame").getchannel("A")
        centre = 110

        self.assertEqual(alpha.crop((centre - 62, centre - 62, centre + 62, centre + 62))
                         .getextrema()[1], 0)

    def test_bar_stripes_repeat_every_12_px_so_any_cut_keeps_the_segments(self):
        x, y, w, h = neon_gameplay.bar_rects()["life_stripes"]
        row = [self.art("bars").getpixel((x + i, y + h // 2))[3] for i in range(w)]

        self.assertEqual(row[:12], [0] * 10 + [row[10]] * 2)
        self.assertGreater(row[10], 150)
        self.assertEqual(row[12:24], row[:12])

    def test_bar_edges_have_one_repeated_column_to_stretch(self):
        for name, pad in (("life_edge", neon_gameplay.LIFE_EDGE_PAD),
                          ("song_edge", neon_gameplay.SONG_EDGE_PAD)):
            x, y, w, h = neon_gameplay.bar_rects()[name]
            end = pad + neon_gameplay.EDGE_END
            columns = {self.art("bars").crop((x + i, y, x + i + 1, y + h)).tobytes()
                       for i in range(end, w - end)}
            with self.subTest(name=name):
                self.assertEqual(len(columns), 1)



class NeonTabArtTests(CodeDrawnArtChecks, unittest.TestCase):
    """DTXCX-102 Tab gameplay art: the 7_neon_tab_* files."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder() for rel, builder in neon_tab.pieces()}

    @staticmethod
    def owns(path):
        return path.startswith("Graphics/7_neon_tab_")

    def art(self, name):
        return self.built["Graphics/7_neon_tab_%s.png" % name]

    def assert_same_colour(self, first, second, delta):
        for a, b in zip(first[:3], second[:3]):
            self.assertAlmostEqual(a, b, delta=delta)

    def test_the_shade_does_not_change_the_plain_background(self):
        plain = self.art("background")
        shaded = Image.alpha_composite(plain, self.art("shade"))

        difference = ImageChops.difference(plain.convert("RGB"), shaded.convert("RGB"))
        self.assertLessEqual(max(high for _, high in difference.getextrema()), 2)

    def test_the_shade_darkens_a_white_video_behind_every_text_but_not_behind_the_strip(self):
        video = Image.new("RGBA", (1280, 720), "white")
        shaded = Image.alpha_composite(video, self.art("shade")).convert("L")

        for name, point in {"title": (270, 60), "combo": (220, 170), "life": (900, 180),
                            "score": (920, 50), "measure": (1200, 180), "time": (68, 602),
                            "counts": (90, 690), "facts": (1120, 690)}.items():
            with self.subTest(text=name):
                self.assertLess(shaded.getpixel(point), 90)
        self.assertEqual(self.art("shade").getpixel((640, 400))[3], 0)

    def test_the_cover_shows_in_the_middle_and_fades_out_to_both_sides(self):
        def seen(x, y):
            """How much of a cover's light is left at a place of the header."""
            through = []
            for cover in ("black", "white"):
                header = Image.new("RGBA", (1280, 233), cover)
                header.alpha_composite(self.art("cover_fade"))
                header.alpha_composite(self.art("shade").crop((0, 0, 1280, 233)))
                through.append(header.convert("L").getpixel((x, y)))
            return (through[1] - through[0]) / 255

        self.assertGreater(seen(569, 60), .9)
        self.assertLess(seen(346, 60), .1)
        self.assertLess(seen(792, 60), .1)
        self.assertLess(seen(569, 230), .1, "gone at the strip's edge")
        self.assertEqual(seen(100, 60), 0)
        self.assertEqual(seen(1000, 60), 0)

    def test_the_cover_effect_joins_the_background_without_a_seam(self):
        plain = self.art("background").convert("RGB")
        header = self.art("background").crop((0, 0, 1280, 233))
        header.alpha_composite(self.art("cover_fade"))
        header.alpha_composite(self.art("shade").crop((0, 0, 1280, 233)))
        for point in ((3, 5), (100, 120), (1250, 40), (640, 232)):
            with self.subTest(point=point):
                self.assert_same_colour(header.getpixel(point), plain.getpixel(point), 6)

    def test_the_record_is_open_for_the_jacket_and_covers_its_corners(self):
        record = self.art("record").getchannel("A")
        x, y = neon_tab.RECORD_CENTRE
        x, y = x - neon_tab.RECORD_BOX[0], y - neon_tab.RECORD_BOX[1]

        self.assertEqual(record.getpixel((round(x + 25), round(y))), 0)
        # The turned 76 px picture reaches 54 px from the middle at its corners.
        for degrees in range(0, 360, 15):
            at = (round(x + 47 * math.cos(math.radians(degrees))),
                  round(y + 47 * math.sin(math.radians(degrees))))
            self.assertGreater(record.getpixel(at), 250)

    def test_the_strip_and_the_legend_cover_what_lies_behind_them(self):
        left, top, _, _ = neon_tab.STRIP_BOX
        body = self.art("strip").getchannel("A").crop((0 - left, 232 - top, 1280 - left, 569 - top))
        self.assertEqual(body.getextrema(), (255, 255))
        for x, y, w, h in neon_tab.legend_columns():
            column = self.art("legend").getchannel("A").crop((x, y, x + w, y + h))
            self.assertEqual(column.getextrema(), (255, 255))

    def test_the_named_legend_writes_each_name_in_its_pad_colour_and_white_when_lit(self):
        sheet = self.art("legend")
        plain, named = neon_tab.legend_columns()
        for lane, (color, step, name) in enumerate(neon_tab.PADS):
            x, y, _, _ = neon_tab.plate_box(step, True)
            # Between the pad's picture and the plate's coloured edge.
            place = (x + 38, y + 4 - neon_tab.LEGEND_TOP, x + 62, y + 22 - neon_tab.LEGEND_TOP)
            lit = (lane * 100 + 14 + 38, neon_tab.LIT_TOP + 52 + 13 + 4,
                   lane * 100 + 14 + 62, neon_tab.LIT_TOP + 52 + 13 + 22)
            with self.subTest(name=name):
                wanted = neon_art.rgba(color)[:3]
                inks = self.near(sheet, tuple(v + named[0] * (i % 2 == 0) for i, v in enumerate(place)), wanted)
                self.assertGreater(inks, 25)
                self.assertGreater(self.near(sheet, lit, (255, 255, 255)), 25)
                self.assertEqual(self.near(sheet, place, wanted), 0)

    @staticmethod
    def near(image, box, wanted):
        """How many pixels of a box have about this colour."""
        return sum(all(abs(a - b) < 30 for a, b in zip(pixel[:3], wanted))
                   for pixel in image.crop(box).getdata())

    @staticmethod
    def layout():
        folder = os.path.join(skingen.REPO_ROOT, "DTXMania.Game", "Lib", "UI", "Layout")
        source = ""
        for name in ("TabNeonLayout.cs", "TabNeonLayout.Hud.cs"):
            with open(os.path.join(folder, name), encoding="utf-8") as f:
                source += f.read()
        return source

    def test_the_layout_has_the_pads_colours_in_the_same_order(self):
        listed = re.search(r"PadColors = new\[\]\s*{(.*?)};", self.layout(), re.S).group(1)

        self.assertEqual(
            [tuple(int(v) for v in color.split(",")) for color in re.findall(r"new Color\(([^)]*)\)", listed)],
            [neon_art.rgba(color)[:3] for color, _, _ in neon_tab.PADS])

    def test_the_layout_steps_combo_digits_as_the_font_does(self):
        listed = re.search(r"ComboAdvances[^{]*{([^}]*)}", self.layout()).group(1)

        self.assertEqual([int(v) for v in listed.split(",")], neon_tab.combo_advances())

    def test_the_layout_cuts_the_parts_where_they_are_drawn(self):
        listed = {name: tuple(int(v) for v in values.split(","))
                  for name, values in re.findall(r"Rectangle (\w+)Part = new\(([^)]*)\)", self.layout())}
        drawn = {name.title().replace("_", ""): rect for name, rect in neon_tab.part_rects().items()}

        self.assertEqual(listed, drawn)
        for constant, value in (("WaveBars", neon_tab.WAVE_BARS), ("LifeSegments", neon_tab.LIFE_SEGMENTS)):
            self.assertIn("int %s = %d;" % (constant, value), self.layout())

    def test_the_strip_carries_the_five_staff_lines(self):
        strip = self.art("strip").convert("L")
        top = neon_tab.STRIP_BOX[1]
        column = [strip.getpixel((700, y)) for y in range(300 - top, 550 - top)]
        lines = [y + 300 for y in range(1, len(column) - 1)
                 if column[y] > 60 and column[y] >= column[y - 1] and column[y] > column[y + 1]]

        self.assertEqual(len(lines), 5)
        for seen, wanted in zip(lines, (389, 417, 445, 473, 501)):
            self.assertAlmostEqual(seen, wanted, delta=1)

    def test_judgment_words_fill_their_box_and_stay_off_its_edges(self):
        sheet = self.art("judgements").getchannel("A")
        width, height = neon_tab.WORD.cell
        self.assertEqual((width, height), (197, 51))
        pitch_x, pitch_y = neon_tab.WORD.pitch
        for rank, word in enumerate(neon_gameplay.WORDS):
            for row in (0, 1):
                cell = sheet.crop((rank * pitch_x, row * pitch_y,
                                   rank * pitch_x + width, row * pitch_y + height))
                limit = 0 if row == 0 else 12
                for edge in ((0, 0, width, 1), (0, height - 1, width, height),
                             (0, 0, 1, height), (width - 1, 0, width, height)):
                    with self.subTest(word=word, row=row, edge=edge):
                        self.assertLessEqual(cell.crop(edge).getextrema()[1], limit)
        box = sheet.crop((0, 0, width, height)).getbbox()
        self.assertGreater(box[2] - box[0], 175)

    def test_the_played_waveform_can_be_cut_at_every_bar(self):
        x, y, w, h = neon_tab.part_rects()["wave"]
        wave = self.art("parts").getchannel("A").crop((x, y, x + w, y + h))
        self.assertEqual((w, h), (1053, 40))
        for bar in range(1, neon_tab.WAVE_BARS):
            cut = round(bar * w / neon_tab.WAVE_BARS)
            # A bar across the cut would fill the columns on both sides of it.
            sides = [wave.crop((x, 0, x + 1, h)).getextrema()[1] for x in (cut - 1, cut)]
            self.assertLessEqual(min(sides), 64)


class NeonConfigArtTests(CodeDrawnArtChecks, unittest.TestCase):
    """DTXCX-91 config screen art: new 4_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_config.pieces(generate_source.LANE_COLORS)}

    @staticmethod
    def owns(path):
        return path.startswith("Graphics/4_neon_")

    def art(self, name):
        return self.built["Graphics/4_neon_%s.png" % name]

    def test_pictures_value_box_and_arrows_end_inside_their_files(self):
        for name in ("picture_system", "picture_drums", "picture_exit", "value", "arrows"):
            alpha = self.art(name).getchannel("A")
            width, height = alpha.size
            for side, box in (("left", (0, 0, 1, height)), ("top", (0, 0, width, 1)),
                              ("right", (width - 1, 0, width, height)),
                              ("bottom", (0, height - 1, width, height))):
                with self.subTest(name=name, side=side):
                    self.assertLessEqual(alpha.crop(box).getextrema()[1], 3)

    def test_value_box_is_plain_where_the_game_stretches_it(self):
        value = self.art("value")
        end, middle = neon_config.VALUE_END, neon_config.VALUE_MIDDLE
        self.assertEqual(value.width, 2 * end + middle)
        first = value.crop((end, 0, end + 1, value.height)).tobytes()
        for x in range(end + 1, end + middle):
            self.assertEqual(value.crop((x, 0, x + 1, value.height)).tobytes(), first)


class NeonDrumMappingArtTests(CodeDrawnArtChecks, unittest.TestCase):
    """DTXCX-90 drum mapping art: new drumkit_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_drum_mapping.pieces(generate_source.LANE_COLORS)}

    @staticmethod
    def owns(path):
        return path.startswith("Graphics/drumkit_neon_")

    def art(self, name):
        return self.built["Graphics/drumkit_neon_%s.png" % name]

    def chip(self, name):
        width, height = neon_drum_mapping.CHIP_CELL
        left = neon_drum_mapping.CHIP_CELLS.index(name) * width
        return self.art("chips").crop((left, 0, left + width, height))

    def assert_clear_edges(self, image):
        alpha = image.getchannel("A")
        width, height = alpha.size
        for box in ((0, 0, 1, height), (0, 0, width, 1), (width - 1, 0, width, height),
                    (0, height - 1, width, height)):
            self.assertEqual(alpha.crop(box).getextrema()[1], 0, box)

    def test_glows_fade_inside_their_files_and_cells(self):
        images = {"pad_flash": self.art("pad_flash"), "panel": self.art("dialog").crop(
            (0, 0) + neon_drum_mapping.DIALOG_PANEL)}
        cell = neon_drum_mapping.BADGE_CELL
        for i in range(3):
            images["badge %d" % i] = self.art("badge").crop((i * cell, 0, (i + 1) * cell, cell))
        cell = neon_drum_mapping.HALO_CELL
        for i in range(10):
            images["halo %d" % i] = self.art("pad_halo").crop((i * cell, 0, (i + 1) * cell, cell))
        width, height = neon_drum_mapping.BUTTON_CELL
        top = neon_drum_mapping.DIALOG_PANEL[1]
        for i in range(4):
            images["button %d" % i] = self.art("dialog").crop(
                (i * width, top, (i + 1) * width, top + height))
        for name in neon_drum_mapping.CHIP_CELLS:
            images[name] = self.chip(name)
        for name, image in images.items():
            with self.subTest(name=name):
                self.assertIsNotNone(image.getbbox())
                self.assert_clear_edges(image)

    def test_tinted_art_is_white(self):
        cell = neon_drum_mapping.BADGE_CELL
        width, height = neon_drum_mapping.PLATE_SIZE
        for name, image in (
                ("row_flash", self.art("row_flash")), ("pad_flash", self.art("pad_flash")),
                ("pad_halo", self.art("pad_halo")),
                ("badge", self.art("badge").crop((cell, 0, 2 * cell, cell))),
                ("plate", self.art("plate").crop(
                    (0, neon_drum_mapping.PLATE_TINT_TOP, width, height)))):
            with self.subTest(name=name):
                visible = [p for p in image.getdata() if p[3] > 8]
                self.assertTrue(visible)
                self.assertGreaterEqual(min(min(p[:3]) for p in visible), 250)

    def test_pad_flash_leaves_the_pad_picture_free(self):
        middle = neon_drum_mapping.FLASH_SIZE // 2
        self.assertEqual(self.art("pad_flash").getpixel((middle, middle))[3], 0)

    def test_stretched_chips_have_an_even_middle(self):
        end = neon_drum_mapping.CHIP_END
        width, height = neon_drum_mapping.CHIP_CELL
        for name in ("key_cap", "chip", "focused", "unbound", "wash"):
            with self.subTest(name=name):
                # Only the lean may differ between the middle's columns: at half height, none.
                row = [self.chip(name).getpixel((x, height // 2)) for x in range(end, width - end)]
                self.assertEqual(len(set(row)), 1)


class NeonTitleArtTests(CodeDrawnArtChecks, unittest.TestCase):
    """DTXCX-89 title screen art: new 2_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_title.pieces(generate_source.LANE_COLORS)}

    @staticmethod
    def owns(path):
        return path.startswith("Graphics/2_neon_")

    def test_tinted_art_is_white(self):
        power = self.built["Graphics/2_neon_power.png"]
        visible = [p for p in power.getdata() if p[3] > 0]
        self.assertTrue(visible)
        self.assertEqual({p[:3] for p in visible}, {(255, 255, 255)})


class NeonResultArtTests(unittest.TestCase):
    """DTXCX-92 results screen art: new 8_neon_* files only, sized as registered."""

    RANKS = ("ss", "s", "a", "b", "c", "d", "e")

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder()
                     for rel, builder in neon_result.pieces(generate_source.LANE_COLORS)}

    def art(self, name):
        return self.built["Graphics/8_neon_%s.png" % name]

    def test_every_piece_has_a_texture_constant(self):
        self.assertEqual(
            {p for p in skingen.scan_texture_paths() if p.startswith("Graphics/8_neon_")},
            set(self.built))

    def test_every_piece_is_registered_with_its_size(self):
        assets = skingen.load_manifest(skingen.MANIFEST_PATH)["assets"]
        for rel, image in self.built.items():
            with self.subTest(rel=rel):
                entry = assets[rel]
                self.assertEqual((entry["width"], entry["height"]), image.size)
                self.assertEqual(entry["recipe"], {"type": "copy", "source": rel[len("Graphics/"):]})
                self.assertEqual(image.mode, "RGBA")

    def test_committed_art_matches_the_generator(self):
        for rel, image in self.built.items():
            path = os.path.join(skingen.REPO_ROOT, "System", rel)
            with self.subTest(rel=rel), Image.open(path) as committed:
                self.assertEqual(committed.size, image.size)
                diff = ImageChops.difference(
                    committed.convert("RGBA").convert("RGBa"), image.convert("RGBa"))
                self.assertLessEqual(
                    max(high for _, high in diff.getextrema()), 2,
                    "stale art: run generate_source.py, then skingen.py compose")

    def test_no_prompt_is_written_for_results_art(self):
        with tempfile.TemporaryDirectory() as tmp:
            manifest = os.path.join(tmp, "manifest.json")
            descriptors = os.path.join(tmp, "descriptors.json")
            out = os.path.join(tmp, "PROMPTS.md")
            with open(manifest, "w", encoding="utf-8") as f:
                json.dump({"assets": {
                    rel: {"width": image.width, "height": image.height, "optional": False,
                          "recipe": {"type": "copy", "source": rel[len("Graphics/"):]}}
                    for rel, image in self.built.items()}}, f)
            with open(descriptors, "w", encoding="utf-8") as f:
                json.dump({"families": {}, "assets": {}}, f)

            missing = skingen.render_prompts(manifest, descriptors, "S", out)

            self.assertEqual(missing, [])
            with open(out, encoding="utf-8") as f:
                text = f.read()
            for rel in self.built:
                self.assertNotIn(rel, text)

    def test_glow_and_shadow_art_fade_inside_their_files(self):
        names = ["rays", "clear", "full_combo", "excellent", "failed", "new_record",
                 "save_error", "jacket_frame"] + ["rank_" + r for r in self.RANKS]
        for name in names:
            alpha = self.art(name).getchannel("A")
            width, height = alpha.size
            for side, box in (("left", (0, 0, 1, height)), ("top", (0, 0, width, 1)),
                              ("right", (width - 1, 0, width, height)),
                              ("bottom", (0, height - 1, width, height))):
                with self.subTest(name=name, side=side):
                    self.assertEqual(alpha.crop(box).getextrema()[1], 0)

    def test_tinted_art_is_white(self):
        for name in ("rays", "bar_glow"):
            with self.subTest(name=name):
                visible = [p for p in self.art(name).getdata() if p[3] > 0]
                self.assertTrue(visible)
                self.assertGreaterEqual(min(min(p[:3]) for p in visible), 250)

    def test_rank_badges_are_fitted_into_one_square_without_stretching(self):
        sizes = {rank: self.art("rank_" + rank).size for rank in self.RANKS}
        self.assertEqual(set(sizes.values()), {neon_result.RANK_SIZE})

        for rank in self.RANKS:
            path = os.path.join(neon_art.RANK_DIR, "rank-%s.png" % rank)
            with Image.open(path) as source:
                ratio = source.width / source.height
            solid = self.art("rank_" + rank).getchannel("A").point(
                lambda v: 255 if v >= 250 else 0).getbbox()
            width = solid[2] - solid[0]
            # SS keeps a hard 6 px shelf below, so only the width is exact.
            with self.subTest(rank=rank):
                self.assertAlmostEqual(width, neon_result.BADGE_BOX * min(1, ratio), delta=2)
                self.assertAlmostEqual(solid[0] + solid[2], self.art("rank_" + rank).width, delta=1,
                                 msg="centred across")

    def test_rank_badges_glow_blue_and_more_faintly_under_s_and_e(self):
        # drop-shadow(0 0 28px #30a2ff99), as strong as each picture shows it.
        beside = (neon_result.BADGE_PAD - 4, neon_result.RANK_SIZE[1] // 2)
        glows = {rank: self.art("rank_" + rank).getpixel(beside) for rank in ("a", "s", "e")}

        for rank, (red, _, blue, _) in glows.items():
            with self.subTest(rank=rank):
                self.assertGreater(blue - red, 150)
        self.assertGreater(glows["a"][3], glows["s"][3])
        self.assertGreater(glows["s"][3], glows["e"][3])

    def test_ss_shelf_shows_below_the_hexagon_but_not_under_the_wings(self):
        alpha = self.art("rank_ss").getchannel("A")
        pad = neon_result.BADGE_PAD
        # (column, lowest badge row) in the badge square: a wing, then the
        # hexagon's lower left edge.
        under_wing = alpha.getpixel((pad + 14, pad + 134 + 3))
        under_hexagon = alpha.getpixel((pad + 70, pad + 202 + 3))

        self.assertLess(under_wing, 170)
        self.assertGreater(under_hexagon, 185)

    def test_results_header_has_its_own_divider_and_wordmark_colours(self):
        header = self.art("header").convert("RGBA")

        self.assertEqual(header.getpixel((399, 36))[:3], (0x53, 0x68, 0xaf))
        name = header.crop((418, 30, 500, 44))
        colours = [pixel[:3] for pixel in name.getdata()]
        self.assertIn((0xc6, 0xda, 0xfc), colours)

    def test_row_holds_a_neutral_half_and_a_white_tint_half(self):
        row = self.art("row").convert("RGBA")
        self.assertEqual(row.size, (677, 102))
        neutral = row.crop((0, 0, 677, 50))
        tint = row.crop((0, 52, 677, 102))
        # Neutral: opaque row body from dark start to neutral end, and the track.
        self.assertEqual(neutral.getpixel((12, 25)), (6, 15, 47, 255))
        self.assertEqual(neutral.getpixel((640, 25))[3], 255)
        self.assertEqual(neutral.getpixel((300, 25)), (52, 64, 108, 255))
        # Tint: white, solid left edge, a faint start that is gone past 54 %, no track.
        visible = [p for p in tint.getdata() if p[3] > 0]
        self.assertGreaterEqual(min(min(p[:3]) for p in visible), 250)
        self.assertEqual(tint.getpixel((6, 25))[3], 255)
        self.assertGreater(tint.getpixel((20, 25))[3], 30)
        self.assertLess(tint.getpixel((20, 25))[3], 60)
        self.assertEqual(tint.getpixel((500, 25))[3], 0)
        self.assertEqual(tint.getpixel((300, 25))[3], 0)
        self.assertEqual(neutral.getpixel((2, 25))[3], 0, "nothing under the border's edge")

    def test_bar_glow_wraps_the_bar_and_can_be_stretched_in_the_middle(self):
        glow = self.art("bar_glow").getchannel("A")
        width, height = glow.size
        end = neon_result.GLOW_END
        self.assertEqual((width, height), (2 * end + neon_result.GLOW_MIDDLE, 33))
        # The bar itself is open: the glow only lies around it.
        self.assertLessEqual(glow.getpixel((width // 2, height // 2)), 2)
        self.assertGreater(glow.getpixel((width // 2, 11)), 40)
        middle = [glow.crop((x, 0, x + 1, height)).tobytes()
                  for x in range(end, width - end)]
        self.assertEqual(len(set(middle)), 1)
        # Upright: the game leans it together with the bar.
        self.assertEqual(glow.tobytes(), glow.transpose(Image.Transpose.FLIP_LEFT_RIGHT).tobytes())
        for box in ((0, 0, 1, height), (width - 1, 0, width, height), (0, 0, width, 1),
                    (0, height - 1, width, height)):
            self.assertEqual(glow.crop(box).getextrema()[1], 0)

    def test_jacket_frame_is_open_behind_the_picture(self):
        alpha = self.art("jacket_frame").getchannel("A")
        width, height = alpha.size

        self.assertEqual(alpha.crop((width // 2 - 40, height // 2 - 40,
                                     width // 2 + 40, height // 2 + 40)).getextrema()[1], 0)

    def test_facts_panel_has_its_rules_top_and_bottom(self):
        facts = self.art("facts").convert("RGBA")
        self.assertEqual(facts.size, (669, 66))
        self.assertEqual(facts.getpixel((300, 0)), (66, 92, 170, 255))
        self.assertEqual(facts.getpixel((300, 65)), (66, 92, 170, 255))
        self.assertEqual(facts.getpixel((300, 30)), (11, 18, 62, 221))


class NeonStartupArtTests(unittest.TestCase):
    """DTXCX-88 startup screen art: new 1_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder() for rel, builder in neon_startup.pieces()}

    def test_every_piece_has_a_texture_constant(self):
        self.assertEqual(
            {p for p in skingen.scan_texture_paths() if p.startswith("Graphics/1_neon_")},
            set(self.built))

    def test_every_piece_is_registered_with_its_size(self):
        assets = skingen.load_manifest(skingen.MANIFEST_PATH)["assets"]
        for rel, image in self.built.items():
            with self.subTest(rel=rel):
                entry = assets[rel]
                self.assertEqual((entry["width"], entry["height"]), image.size)
                self.assertEqual(entry["recipe"], {"type": "copy", "source": rel[len("Graphics/"):]})
                self.assertEqual(image.mode, "RGBA")

    def test_committed_art_matches_the_generator(self):
        for rel, image in self.built.items():
            path = os.path.join(skingen.REPO_ROOT, "System", rel)
            with self.subTest(rel=rel), Image.open(path) as committed:
                self.assertEqual(committed.size, image.size)
                diff = ImageChops.difference(
                    committed.convert("RGBA").convert("RGBa"), image.convert("RGBa"))
                self.assertLessEqual(
                    max(high for _, high in diff.getextrema()), 2,
                    "stale art: run generate_source.py, then skingen.py compose")

    def test_dial_and_wordmark_fade_inside_their_files(self):
        for rel in ("Graphics/1_neon_dial.png", "Graphics/1_neon_wordmark.png"):
            with self.subTest(rel=rel):
                alpha = self.built[rel].getchannel("A")
                left, top, right, bottom = alpha.getbbox()
                self.assertGreater(min(left, top), 0)
                self.assertLess(right, alpha.width)
                self.assertLess(bottom, alpha.height)

    def test_dial_has_a_cyan_top_and_a_violet_bottom_arc(self):
        dial = self.built["Graphics/1_neon_dial.png"]
        middle = dial.width // 2
        self.assertEqual(dial.getpixel((middle, 4)), (0x44, 0xfa, 0xff, 255))
        self.assertEqual(dial.getpixel((middle, dial.height - 5)), (0x67, 0x78, 0xff, 255))
        self.assertEqual(dial.getpixel((4, middle))[3], 0)
        self.assertEqual(dial.getpixel((middle, middle))[3], 0)


class NeonSongTransitionArtTests(unittest.TestCase):
    """DTXCX-97 loading screen art: new 6_neon_* files only, sized as registered."""

    @classmethod
    def setUpClass(cls):
        cls.built = {rel: builder() for rel, builder in neon_song_transition.pieces()}

    def test_pieces_are_the_eight_new_loading_files(self):
        self.assertEqual(
            {
                "Graphics/6_neon_split.png",
                "Graphics/6_neon_disk.png",
                "Graphics/6_neon_jacket_frame.png",
                "Graphics/6_neon_chip.png",
                "Graphics/6_neon_chip_shade.png",
                "Graphics/6_neon_progress_track.png",
                "Graphics/6_neon_progress_fill.png",
                "Graphics/6_neon_progress_stripes.png",
            },
            set(self.built))

    def test_every_piece_has_a_texture_constant(self):
        self.assertEqual(
            {p for p in skingen.scan_texture_paths() if p.startswith("Graphics/6_neon_")},
            set(self.built))

    def test_every_piece_is_registered_with_its_size(self):
        assets = skingen.load_manifest(skingen.MANIFEST_PATH)["assets"]
        for rel, image in self.built.items():
            with self.subTest(rel=rel):
                entry = assets[rel]
                self.assertEqual((entry["width"], entry["height"]), image.size)
                self.assertEqual(entry["recipe"], {"type": "copy", "source": rel[len("Graphics/"):]})
                self.assertEqual(image.mode, "RGBA")

    def test_committed_art_matches_the_generator(self):
        for rel, image in self.built.items():
            path = os.path.join(skingen.REPO_ROOT, "System", rel)
            with self.subTest(rel=rel), Image.open(path) as committed:
                self.assertEqual(committed.size, image.size)
                diff = ImageChops.difference(
                    committed.convert("RGBA").convert("RGBa"), image.convert("RGBa"))
                self.assertLessEqual(
                    max(high for _, high in diff.getextrema()), 2,
                    "stale art: run generate_source.py, then skingen.py compose")

    def test_no_prompt_is_written_for_loading_art(self):
        with tempfile.TemporaryDirectory() as tmp:
            manifest = os.path.join(tmp, "manifest.json")
            descriptors = os.path.join(tmp, "descriptors.json")
            out = os.path.join(tmp, "PROMPTS.md")
            with open(manifest, "w", encoding="utf-8") as f:
                json.dump({"assets": {
                    rel: {"width": image.width, "height": image.height, "optional": False,
                          "recipe": {"type": "copy", "source": rel[len("Graphics/"):]}}
                    for rel, image in self.built.items()}}, f)
            with open(descriptors, "w", encoding="utf-8") as f:
                json.dump({"families": {}, "assets": {}}, f)

            missing = skingen.render_prompts(manifest, descriptors, "S", out)

            self.assertEqual(missing, [])
            with open(out, encoding="utf-8") as f:
                text = f.read()
            for rel in self.built:
                self.assertNotIn(rel, text)

    def test_glow_and_shade_art_fade_inside_their_files(self):
        for rel in ("Graphics/6_neon_disk.png", "Graphics/6_neon_jacket_frame.png",
                    "Graphics/6_neon_chip.png", "Graphics/6_neon_chip_shade.png",
                    "Graphics/6_neon_progress_fill.png"):
            alpha = self.built[rel].getchannel("A")
            width, height = alpha.size
            for side, box in (("left", (0, 0, 1, height)), ("top", (0, 0, width, 1)),
                              ("right", (width - 1, 0, width, height)),
                              ("bottom", (0, height - 1, width, height))):
                with self.subTest(rel=rel, side=side):
                    self.assertEqual(alpha.crop(box).getextrema()[1], 0)

    def test_jacket_frame_is_open_behind_the_picture(self):
        frame = self.built["Graphics/6_neon_jacket_frame.png"]
        alpha = frame.getchannel("A")
        width, height = alpha.size

        self.assertEqual(alpha.crop((width // 2 - 100, height // 2 - 100,
                                     width // 2 + 100, height // 2 + 100)).getextrema()[1], 0)
        self.assertGreater(alpha.getextrema()[1], 200)

    def test_progress_assets_are_unskewed_for_the_shared_skew_matrix(self):
        track = self.built["Graphics/6_neon_progress_track.png"]
        self.assertEqual(track.size, (1144, 16))
        # Unskewed: the box fills its whole canvas and its border columns are vertical.
        self.assertEqual(track.getchannel("A").getextrema(), (255, 255))
        for y in (0, 1, 8, 15):
            with self.subTest(row=y):
                self.assertEqual(track.getpixel((0, y)), (0x3d, 0x55, 0x98, 255))
                self.assertEqual(track.getpixel((1143, y)), (0x3d, 0x55, 0x98, 255))
        for y in (0, 15):
            with self.subTest(horizontal_border=y):
                self.assertEqual(track.getpixel((572, y)), (0x3d, 0x55, 0x98, 255))
        self.assertEqual(track.getpixel((572, 8)), (0x17, 0x23, 0x57, 255))

        fill = self.built["Graphics/6_neon_progress_fill.png"]
        self.assertEqual(fill.size, (1200, 60))
        alpha = fill.getchannel("A")
        # Content box at local (31, 25, 1138, 10): the vertical edges do not shift.
        for y in (25, 30, 34):
            with self.subTest(fill_row=y):
                self.assertEqual(alpha.getpixel((31, y)), 255)
                self.assertEqual(alpha.getpixel((1168, y)), 255)
                self.assertLess(alpha.getpixel((30, y)), 255)
                self.assertLess(alpha.getpixel((1169, y)), 255)
                self.assertEqual(alpha.getpixel((30, y)), alpha.getpixel((1169, y)))
        self.assertEqual(fill.getpixel((31, 30))[:3], (0x60, 0x51, 0xff))
        self.assertEqual(fill.getpixel((31 + 569, 30))[:3], (0x13, 0xaf, 0xff))
        right = fill.getpixel((1168, 30))[:3]
        self.assertTrue(all(channel >= 250 for channel in right), right)
        self.assertEqual(right[2], 255)

        stripes = self.built["Graphics/6_neon_progress_stripes.png"]
        self.assertEqual(stripes.size, (1138, 10))
        # Fixed 12 px repeating stripe: 10 px transparent, 2 px #050c48 at 0xbf alpha.
        for y in (0, 5, 9):
            for x in range(1138):
                want_alpha = 0xbf if x % 12 in (10, 11) else 0
                with self.subTest(stripe_row=y, x=x):
                    self.assertEqual(stripes.getpixel((x, y))[3], want_alpha)
        self.assertEqual(stripes.getpixel((10, 5)), (0x05, 0x0c, 0x48, 0xbf))

    def test_progress_contract_keeps_fixed_stripes_and_skew_at_partial_progress(self):
        tan = math.tan(math.radians(16))

        def skew(x, y):
            # CSS skewX(-16deg) about the bar's middle row (640, 660).
            return (x - tan * (y - 660), y)

        for progress in (0.5, 0.78, 1.0):
            width = int(round(1138 * progress))
            with self.subTest(progress=progress, width=width):
                top_left = skew(71, 655)
                bottom_left = skew(71, 665)
                # The fill's edges keep the -16 degree shear at every width.
                self.assertAlmostEqual((bottom_left[0] - top_left[0]) / 10, -tan, places=9)
                for y in (655, 660, 665):
                    self.assertAlmostEqual(skew(71, y)[0] - skew(68, y)[0], 3, places=9)
                self.assertAlmostEqual(skew(71 + width, 660)[0] - skew(71, 660)[0], width, places=9)
                # Stripe spacing measured along any row stays 12 px and starts 10 px in.
                for y in (655, 665):
                    starts = [skew(71 + 10 + 12 * k, y)[0] for k in range(3)]
                    self.assertAlmostEqual(starts[1] - starts[0], 12, places=9)
                    self.assertAlmostEqual(starts[2] - starts[1], 12, places=9)
                    self.assertAlmostEqual(starts[0] - skew(71, y)[0], 10, places=9)
                # The stripes are clipped to the fill's current width.
                self.assertEqual(len([k for k in range(100) if 10 + 12 * k < width]),
                                 (max(0, width - 10) + 11) // 12)


class BootstrapTests(unittest.TestCase):
    def test_bootstrap_preserves_authored_fields_and_adds_null_dim_entries(self):
        # bootstrap only fills gaps from TexturePath.cs: authored dimensions,
        # optionality and recipes survive, and a new entry is left for the
        # author to measure. It must never infer dimensions from the pack.
        with tempfile.TemporaryDirectory() as tmp:
            # The guard is only meaningful while this is a real pack image:
            # old bootstrap behaviour measured existing references only.
            self.assertTrue(
                os.path.exists(os.path.join(
                    skingen.REPO_ROOT, "System", "Graphics", "1_background.jpg")),
                "bootstrap regression guard needs an existing pack image")

            manifest_path = os.path.join(tmp, "manifest.json")
            authored = {"Graphics/keep.png": {
                "width": 12, "height": 7, "optional": False,
                "recipe": {"type": "copy", "source": "keep.png"}}}
            with open(manifest_path, "w", encoding="utf-8") as f:
                json.dump({"assets": authored}, f)

            original_scan = skingen.scan_texture_paths
            original_read_dims = skingen.read_dims
            skingen.scan_texture_paths = lambda: [
                "Graphics/keep.png",
                # A real pack image with null authored dimensions: old
                # bootstrap behaviour measured it and filled in its size.
                "Graphics/1_background.jpg",
                "Graphics/new.png",
                "Graphics/7_background.mp4",
            ]

            def fail_if_measured(_path):
                raise AssertionError(
                    "bootstrap must not infer dimensions from pack assets")

            skingen.read_dims = fail_if_measured
            try:
                skingen.bootstrap(manifest_path)
            finally:
                skingen.scan_texture_paths = original_scan
                skingen.read_dims = original_read_dims

            with open(manifest_path, encoding="utf-8") as f:
                assets = json.load(f)["assets"]

            self.assertEqual(assets["Graphics/keep.png"], authored["Graphics/keep.png"])
            self.assertIsNone(assets["Graphics/1_background.jpg"]["width"])
            self.assertIsNone(assets["Graphics/1_background.jpg"]["height"])
            self.assertIsNone(assets["Graphics/new.png"]["width"])
            self.assertIsNone(assets["Graphics/new.png"]["height"])
            self.assertFalse(assets["Graphics/new.png"]["optional"])
            self.assertTrue(assets["Graphics/7_background.mp4"]["optional"])


class LagAtlasTests(unittest.TestCase):
    ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    ATLAS_PATHS = (
        os.path.join(ROOT, "tools", "skingen", "source", "7_lag numbers.png"),
        os.path.join(ROOT, "System", "Graphics", "7_lag numbers.png"),
    )
    GLYPH_WIDTH = 15
    GLYPH_HEIGHT = 19
    COLUMNS_PER_BANK = 4
    SLOTS_PER_BANK = 12
    BANK_ORIGINS = ((0, 0), (64, 64))

    @classmethod
    def _cell_pixels(cls, image, origin, slot):
        bank_x, bank_y = origin
        x = bank_x + (slot % cls.COLUMNS_PER_BANK) * cls.GLYPH_WIDTH
        y = bank_y + (slot // cls.COLUMNS_PER_BANK) * cls.GLYPH_HEIGHT
        return [
            image.getpixel((x + dx, y + dy))
            for dy in range(cls.GLYPH_HEIGHT)
            for dx in range(cls.GLYPH_WIDTH)
        ]

    @classmethod
    def _bank_pixels(cls, image, origin):
        return [
            pixel
            for slot in range(cls.SLOTS_PER_BANK)
            for pixel in cls._cell_pixels(image, origin, slot)
        ]

    def test_cx_neon_lag_atlas_matches_two_bank_contract(self):
        self.assertEqual(
            (self.BANK_ORIGINS[0][0] + self.COLUMNS_PER_BANK * self.GLYPH_WIDTH,
             self.BANK_ORIGINS[0][1] + 3 * self.GLYPH_HEIGHT),
            (60, 57),
        )
        self.assertEqual(
            (self.BANK_ORIGINS[1][0] + self.COLUMNS_PER_BANK * self.GLYPH_WIDTH,
             self.BANK_ORIGINS[1][1] + 3 * self.GLYPH_HEIGHT),
            (124, 121),
        )

        for path in self.ATLAS_PATHS:
            with self.subTest(path=path), Image.open(path) as image:
                image.load()
                self.assertEqual(image.size, (128, 128))

                for origin in self.BANK_ORIGINS:
                    bank_pixels = self._bank_pixels(image, origin)
                    self.assertTrue(any(pixel[3] > 0 for pixel in bank_pixels))
                    for slot in tuple(range(10)) + (11,):
                        self.assertTrue(
                            any(pixel[3] > 0 for pixel in self._cell_pixels(image, origin, slot)),
                            "slot %d at %s is empty" % (slot, origin),
                        )
                    self.assertFalse(
                        any(pixel[3] > 0 for pixel in self._cell_pixels(image, origin, 10)),
                        "slot 10 at %s must remain unused" % (origin,),
                    )

                fast_pixels = self._bank_pixels(image, self.BANK_ORIGINS[0])
                slow_pixels = self._bank_pixels(image, self.BANK_ORIGINS[1])
                self.assertTrue(
                    any(pixel[:3] == generate_source.CYAN[:3] for pixel in fast_pixels),
                    "FAST bank must visibly use the cyan palette",
                )
                self.assertTrue(
                    any(pixel[:3] == generate_source.DANGER[:3] for pixel in slow_pixels),
                    "SLOW bank must visibly use the danger palette",
                )


class LevelNumberAtlasTests(unittest.TestCase):
    """The level atlas's 5 px period cell must stay visible.

    The composer's default width-derived padding left only 4 supersampled pixels
    for the '.' cell, so it rendered at a nearly invisible size (max alpha
    19/255). The sheet recipe now allows a narrow-cell horizontal padding and
    places the period on the digits' ink baseline (a box ending above the cell
    bottom), not at the bottom of the whole 32 px cell.
    """

    REL = "Graphics/7_LevelNumber.png"
    DIGIT_WIDTH = 16
    DOT_X = 160
    DOT_WIDTH = 5
    HEIGHT = 32
    CORE_ALPHA = 128

    # SHA-256 of the bundled atlas's first 160 columns (RGBA bytes) as checked in
    # before the period repair (base 31bc342b). Pillow 10.x/11.x rasterize this
    # authored text sheet byte-identically; Pillow 12 changed glyph antialiasing,
    # so regenerate this sheet with Pillow 10/11 to keep the digit pixels intact.
    PRE_REPAIR_DIGIT_STRIP_SHA256 = (
        "1d838b76778db8096f5f1f354751f6e4d0e79da83748b73159e8ff0f429ecb6c")

    def test_bundled_digit_strip_is_pixel_identical_to_pre_repair_atlas(self):
        """The period repair must change only the 5 px period cell (columns 160+)."""
        path = os.path.join(skingen.REPO_ROOT, "System", "Graphics", "7_LevelNumber.png")
        with Image.open(path) as image:
            image.load()
            strip = image.convert("RGBA").crop((0, 0, self.DOT_X, self.HEIGHT))
        self.assertEqual(
            hashlib.sha256(strip.tobytes()).hexdigest(),
            self.PRE_REPAIR_DIGIT_STRIP_SHA256,
            "bundled level digit pixels changed; regenerate with Pillow 10/11")

    def _compose_actual_recipe(self, tmp):
        """Compose the real manifest entry into a temporary pack."""
        manifest = skingen.load_manifest(skingen.MANIFEST_PATH)
        manifest_path = os.path.join(tmp, "manifest.json")
        with open(manifest_path, "w", encoding="utf-8") as f:
            json.dump({"assets": {self.REL: manifest["assets"][self.REL]}}, f)
        out = os.path.join(tmp, "out")
        source = os.path.join(os.path.dirname(skingen.MANIFEST_PATH), "source")
        skingen.compose(manifest_path, source, out)
        return os.path.join(out, "Graphics", "7_LevelNumber.png")

    def _assert_atlas_contract(self, image):
        self.assertEqual(image.size, (165, self.HEIGHT))
        alpha = image.getchannel("A")

        def rows(x0, x1):
            return {
                y: max(alpha.getpixel((x, y)) for x in range(x0, x1))
                for y in range(self.HEIGHT)
            }

        # Digit cells keep one shared glyph size: same visible core band, full ink.
        bands = set()
        for digit in range(10):
            cell = rows(digit * self.DIGIT_WIDTH, (digit + 1) * self.DIGIT_WIDTH)
            core = [y for y, value in cell.items() if value > self.CORE_ALPHA]
            self.assertTrue(core, "digit %d has no visible core" % digit)
            self.assertGreaterEqual(len(core), 8, "digit %d shrank" % digit)
            self.assertGreater(max(cell.values()), 200, "digit %d is faint" % digit)
            bands.add((core[0], core[-1]))
        self.assertEqual(len(bands), 1, "digits render at different sizes: %s" % sorted(bands))
        core_top, core_bottom = bands.pop()

        # The period core sits in the lower half of the digit ink band, above the
        # cell's bottom rows (not clipped by the 32 px cell edge).
        dot = rows(self.DOT_X, self.DOT_X + self.DOT_WIDTH)
        dot_core = [y for y, value in dot.items() if value > self.CORE_ALPHA]
        self.assertTrue(dot_core, "period cell has no visible core")
        self.assertGreater(max(dot.values()), 200, "period is faint")
        self.assertGreaterEqual(
            min(dot_core), core_top + (core_bottom - core_top) // 2,
            "period core sits above the lower digit ink band")
        self.assertLessEqual(
            max(dot_core), core_bottom + 1,
            "period core sits below the digit baseline")
        for y in range(core_bottom + 3, self.HEIGHT):
            self.assertEqual(dot[y], 0, "period ink reaches the cell bottom at y=%d" % y)

    def test_composed_and_bundled_level_atlas_keep_visible_period_and_digits(self):
        with tempfile.TemporaryDirectory() as tmp:
            composed = self._compose_actual_recipe(tmp)
            bundled = os.path.join(skingen.REPO_ROOT, "System", "Graphics", "7_LevelNumber.png")
            for path in (composed, bundled):
                with self.subTest(path=path), Image.open(path) as image:
                    image.load()
                    self._assert_atlas_contract(image)


class ValidateTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.pack = os.path.join(self.tmp.name, "Graphics")
        os.makedirs(self.pack)

    def tearDown(self):
        self.tmp.cleanup()

    def _manifest(self, assets):
        path = os.path.join(self.tmp.name, "manifest.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump({"assets": assets}, f)
        return path

    def _png(self, name, size):
        Image.new("RGBA", size, (0, 0, 0, 0)).save(os.path.join(self.pack, name))

    def test_validate_passes_for_complete_pack(self):
        self._png("a.png", (4, 2))
        manifest = self._manifest({"Graphics/a.png": {"width": 4, "height": 2, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(errors, [])

    def test_validate_reports_missing_required_file(self):
        manifest = self._manifest({"Graphics/missing.png": {"width": 4, "height": 2, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("missing.png", errors[0])

    def test_validate_reports_dimension_mismatch(self):
        self._png("a.png", (8, 8))
        manifest = self._manifest({"Graphics/a.png": {"width": 4, "height": 2, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("8x8", errors[0])

    def test_validate_reports_unreadable_image(self):
        # A file that exists but is not a decodable image must be flagged,
        # otherwise the CI validator passes while the C# gate only checks
        # file existence and the broken asset ships and falls back at runtime.
        with open(os.path.join(self.pack, "broken.png"), "wb") as f:
            f.write(b"not a real png")
        manifest = self._manifest({"Graphics/broken.png": {"width": 4, "height": 2, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("UNREADABLE", errors[0])
        self.assertIn("broken.png", errors[0])

    def test_validate_reports_truncated_image_with_valid_header(self):
        # A PNG with a correct header but truncated pixel payload: Image.open
        # reads the header lazily and img.size would match, but img.load()
        # raises because the pixel data is incomplete. Texture2D.FromStream
        # decodes the whole image and would fail at runtime.
        src = os.path.join(self.pack, "truncated.png")
        Image.new("RGBA", (4, 4), (255, 0, 0, 255)).save(src)
        with open(src, "rb") as f:
            data = f.read()
        # Keep the PNG signature + IHDR (first 33 bytes) but drop most IDAT.
        with open(src, "wb") as f:
            f.write(data[:33])
        manifest = self._manifest({"Graphics/truncated.png": {"width": 4, "height": 4, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("UNREADABLE", errors[0])
        self.assertIn("truncated.png", errors[0])

    def test_validate_decodes_null_dim_image_and_flags_corrupt(self):
        # A manifest entry with width/height: null must still be decoded: a
        # corrupt file used to skip read_dims entirely and pass validation
        # because the C# gate checks existence only.
        with open(os.path.join(self.pack, "nodims_broken.png"), "wb") as f:
            f.write(b"not a real png")
        manifest = self._manifest({
            "Graphics/nodims_broken.png": {"width": None, "height": None, "optional": False, "recipe": None},
        })
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("UNREADABLE", errors[0])
        self.assertIn("nodims_broken.png", errors[0])

    def test_validate_rejects_directory_in_place_of_file(self):
        os.makedirs(os.path.join(self.pack, "isdir.png"))
        manifest = self._manifest({"Graphics/isdir.png": {"width": 4, "height": 2, "optional": False, "recipe": None}})
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(len(errors), 1)
        self.assertIn("NOTAFILE", errors[0])

    def test_validate_skips_optional_and_null_dims(self):
        self._png("nodims.png", (3, 3))
        manifest = self._manifest({
            "Graphics/optional.png": {"width": 4, "height": 2, "optional": True, "recipe": None},
            "Graphics/nodims.png": {"width": None, "height": None, "optional": False, "recipe": None},
        })
        errors = skingen.validate_pack(manifest, os.path.dirname(self.pack))
        self.assertEqual(errors, [])


class ComposeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.source = os.path.join(self.tmp.name, "source")
        self.out = os.path.join(self.tmp.name, "out")
        os.makedirs(self.source)

    def tearDown(self):
        self.tmp.cleanup()

    def _manifest(self, assets):
        path = os.path.join(self.tmp.name, "manifest.json")
        with open(path, "w", encoding="utf-8") as f:
            json.dump({"assets": assets}, f)
        return path

    def test_copy_recipe_resizes_to_manifest_dims(self):
        Image.new("RGBA", (100, 50), (255, 0, 0, 255)).save(os.path.join(self.source, "bg.png"))
        manifest = self._manifest({"Graphics/bg.png": {
            "width": 10, "height": 5, "optional": False,
            "recipe": {"type": "copy", "source": "bg.png"}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "bg.png")) as img:
            self.assertEqual(img.size, (10, 5))

    def test_sheet_recipe_places_cells(self):
        Image.new("RGBA", (8, 8), (0, 255, 0, 255)).save(os.path.join(self.source, "glyph.png"))
        manifest = self._manifest({"Graphics/font.png": {
            "width": 16, "height": 8, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"source": "glyph.png", "x": 8, "y": 0, "w": 8, "h": 8}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "font.png")) as img:
            self.assertEqual(img.size, (16, 8))
            self.assertEqual(img.getpixel((0, 0))[3], 0)      # left half transparent
            self.assertEqual(img.getpixel((12, 4)), (0, 255, 0, 255))  # cell placed

    def test_hueshift_recipe_derives_variant_preserving_alpha(self):
        base = Image.new("RGBA", (4, 4), (255, 0, 0, 200))
        base.save(os.path.join(self.source, "fire.png"))
        manifest = self._manifest({
            "Graphics/fire_LC.png": {"width": 4, "height": 4, "optional": False,
                                     "recipe": {"type": "copy", "source": "fire.png"}},
            "Graphics/fire_HH.png": {"width": 4, "height": 4, "optional": False,
                                     "recipe": {"type": "hueshift", "base": "Graphics/fire_LC.png", "degrees": 120}},
        })
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "fire_HH.png")) as img:
            r, g, _b, a = img.getpixel((0, 0))
            self.assertEqual(a, 200)                # alpha preserved
            self.assertGreater(g, r)                # red rotated ~120deg toward green

    def test_compose_only_hueshift_builds_base_into_empty_pack(self):
        # --only fire_HH must pull the LC base through pass 1 so an empty pack
        # can still emit the derived asset.
        base = Image.new("RGBA", (4, 4), (255, 0, 0, 200))
        base.save(os.path.join(self.source, "fire.png"))
        manifest = self._manifest({
            "Graphics/fire_LC.png": {"width": 4, "height": 4, "optional": False,
                                     "recipe": {"type": "copy", "source": "fire.png"}},
            "Graphics/fire_HH.png": {"width": 4, "height": 4, "optional": False,
                                     "recipe": {"type": "hueshift", "base": "Graphics/fire_LC.png", "degrees": 120}},
            "Graphics/other.png": {"width": 2, "height": 2, "optional": False,
                                   "recipe": {"type": "copy", "source": "fire.png"}},
        })
        empty_out = os.path.join(self.tmp.name, "empty_out")
        os.makedirs(empty_out, exist_ok=True)
        skingen.compose(manifest, self.source, empty_out, only="fire_HH")
        self.assertTrue(os.path.exists(os.path.join(empty_out, "Graphics", "fire_LC.png")))
        self.assertTrue(os.path.exists(os.path.join(empty_out, "Graphics", "fire_HH.png")))
        self.assertFalse(os.path.exists(os.path.join(empty_out, "Graphics", "other.png")))

    def test_compose_skips_assets_without_recipe(self):
        manifest = self._manifest({"Graphics/todo.png": {
            "width": 4, "height": 4, "optional": False, "recipe": None}})
        skipped = skingen.compose(manifest, self.source, self.out)
        self.assertEqual(skipped, ["Graphics/todo.png"])
        self.assertFalse(os.path.exists(os.path.join(self.out, "Graphics", "todo.png")))

    def test_sheet_text_cell_renders_label_glyphs(self):
        # Text-bearing sheet cells (menu labels, judge strings) are rendered
        # procedurally by compose — the AI generator is prompted "no text" so
        # glyphs can never come from generated art.
        manifest = self._manifest({"Graphics/menu.png": {
            "width": 128, "height": 32, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"text": "EXIT", "x": 0, "y": 0, "w": 128, "h": 32}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "menu.png")) as img:
            self.assertEqual(img.size, (128, 32))
            alphas = [img.getpixel((x, y))[3] for x in range(128) for y in range(32)]
            # glyph core pixels are essentially opaque...
            self.assertGreater(max(alphas), 200)
            # ...but the cell is not a filled box: most of it stays transparent
            self.assertGreater(sum(1 for a in alphas if a < 16), len(alphas) // 2)

    def test_sheet_text_cell_honours_accent_color(self):
        manifest = self._manifest({"Graphics/judge.png": {
            "width": 96, "height": 24, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"text": "MISS", "x": 0, "y": 0, "w": 96, "h": 24, "color": "#EF4444"}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "judge.png")) as img:
            # the glow halo must carry the requested accent: some visible pixel
            # is red-dominant (default cyan accent would be blue/green-dominant)
            red_dominant = any(
                px[0] > px[2] + 20 and px[3] > 60
                for px in img.getdata())
            self.assertTrue(red_dominant)

    def test_sheet_text_cell_size_option_scales_glyph(self):
        # Digit strips (combo, rate numbers) must nearly fill their cell so the
        # renderers' fixed per-digit advance leaves no gaps; "size" raises the
        # target glyph height from the 0.6 default.
        def rows_with_ink(name, cell):
            manifest = self._manifest({f"Graphics/{name}": {
                "width": 64, "height": 64, "optional": False,
                "recipe": {"type": "sheet", "cells": [cell]}}})
            skingen.compose(manifest, self.source, self.out)
            with Image.open(os.path.join(self.out, "Graphics", name)) as img:
                return sum(
                    1 for y in range(64)
                    if any(img.getpixel((x, y))[3] > 100 for x in range(64)))

        small = rows_with_ink("d_small.png", {"text": "8", "x": 0, "y": 0, "w": 64, "h": 64})
        large = rows_with_ink("d_large.png", {"text": "8", "x": 0, "y": 0, "w": 64, "h": 64, "size": 0.9})
        self.assertGreater(large, small)

    def test_sheet_text_cell_anchor_top_moves_glyph_up(self):
        # Difficulty badges draw the level number over the badge's lower half,
        # so the tier label must sit at the top of the cell, not centered.
        manifest = self._manifest({"Graphics/badge.png": {
            "width": 60, "height": 60, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"text": "BASIC", "x": 0, "y": 0, "w": 60, "h": 60, "size": 0.25, "anchor": "top"}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "badge.png")) as img:
            top_ink = sum(1 for y in range(30) for x in range(60) if img.getpixel((x, y))[3] > 100)
            bottom_ink = sum(1 for y in range(30, 60) for x in range(60) if img.getpixel((x, y))[3] > 100)
            self.assertGreater(top_ink, 0)
            self.assertEqual(bottom_ink, 0)  # lower half stays free for the level number

    def test_sheet_combined_cursor_text_cell_renders_panel_with_label(self):
        # Pad caps combine a framed panel with a label; "inset" shrinks the
        # panel inside the cell so overlapping destination rects in-game leave
        # neighbours' labels visible through the transparent margin.
        manifest = self._manifest({"Graphics/pad.png": {
            "width": 96, "height": 96, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"cursor": True, "text": "LC", "x": 0, "y": 0, "w": 96, "h": 96,
                 "inset": 0.2, "size": 0.3}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "pad.png")) as img:
            self.assertEqual(img.getpixel((2, 2))[3], 0)          # margin transparent
            self.assertGreater(img.getpixel((48, 48))[3], 0)      # label/fill present at center
            frame_alpha = max(img.getpixel((x, 48))[3] for x in range(18, 26))
            self.assertGreater(frame_alpha, 150)                  # frame visible inside inset

    def test_sheet_cursor_cell_keeps_center_translucent(self):
        # The title menu cursor row is drawn ON TOP of the label row at the
        # same position, so its fill must stay translucent enough for the
        # label text to read through, while the frame stays clearly visible.
        manifest = self._manifest({"Graphics/cursor.png": {
            "width": 128, "height": 32, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"cursor": True, "x": 0, "y": 0, "w": 128, "h": 32}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "cursor.png")) as img:
            center_alpha = img.getpixel((64, 16))[3]
            self.assertGreater(center_alpha, 0)      # tint present
            self.assertLess(center_alpha, 160)       # label still reads through
            edge_alpha = max(img.getpixel((x, 16))[3] for x in range(6))
            self.assertGreater(edge_alpha, center_alpha)  # frame brighter than fill

    def test_sheet_panel_cell_renders_dark_body_with_accent_border(self):
        # Bar bodies and grid cells are near-opaque dark panels (unlike cursor
        # cells, whose fill must stay see-through): white titles need a solid
        # dark backdrop to read against changing backgrounds.
        manifest = self._manifest({"Graphics/bar.png": {
            "width": 128, "height": 48, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"panel": True, "x": 0, "y": 0, "w": 128, "h": 48}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "bar.png")) as img:
            r, g, b, a = img.getpixel((64, 24))
            self.assertGreater(a, 180)               # body is near-opaque...
            self.assertLess(max(r, g, b), 60)        # ...and dark
            edge = max((img.getpixel((x, 24)) for x in range(6)),
                       key=lambda px: px[3])
            self.assertGreater(max(edge[:3]), 90)    # accent frame at the edge

    def test_sheet_panel_cell_box_confines_content_to_subrect(self):
        # Selected-bar textures are drawn 30px above the bar bounds and would
        # chop the neighbouring bars; "box" confines the visible body to a
        # sub-rect of the cell, leaving the rest of the canvas transparent.
        manifest = self._manifest({"Graphics/selbar.png": {
            "width": 64, "height": 64, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"panel": True, "text": "SS", "x": 0, "y": 0, "w": 64, "h": 64,
                 "box": [0, 20, 64, 30]}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "selbar.png")) as img:
            top_ink = sum(1 for y in range(18) for x in range(64) if img.getpixel((x, y))[3] > 0)
            bottom_ink = sum(1 for y in range(52, 64) for x in range(64) if img.getpixel((x, y))[3] > 0)
            self.assertEqual(top_ink, 0)             # above the box: transparent
            self.assertEqual(bottom_ink, 0)          # below the box: transparent
            self.assertGreater(img.getpixel((32, 35))[3], 180)  # body inside the box

    def test_sheet_panel_cell_borderless_is_plain_dark_box(self):
        # The number boxes inside the BPM/skill panels are plain dark wells —
        # no accent frame — so bitmap digits sit in a quiet inset area.
        manifest = self._manifest({"Graphics/well.png": {
            "width": 64, "height": 32, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"panel": True, "border": False, "x": 0, "y": 0, "w": 64, "h": 32}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "well.png")) as img:
            self.assertGreater(img.getpixel((32, 16))[3], 180)  # dark body present
            for px in img.getdata():
                if px[3] > 0:
                    self.assertLess(max(px[:3]), 60)  # nowhere an accent-bright pixel

    def test_sheet_glyph_cell_renders_drum_icon_with_transparent_margins(self):
        # Pad indicators are drawn as icons, not text (per design feedback):
        # "glyph" cells render simple neon drum shapes. Cells overlap in-game,
        # so margins must stay transparent; a "drum" head is a filled shape.
        manifest = self._manifest({"Graphics/pad.png": {
            "width": 96, "height": 96, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"glyph": "drum", "color": "#FDE047", "x": 0, "y": 0, "w": 96, "h": 96}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "pad.png")) as img:
            self.assertEqual(img.getpixel((4, 4))[3], 0)         # corner transparent
            self.assertEqual(img.getpixel((4, 48))[3], 0)        # side margin transparent
            self.assertGreater(img.getpixel((48, 48))[3], 60)    # filled head at center
            colored = any(px[0] > 150 and px[1] > 150 and px[2] < 130 and px[3] > 150
                          for px in img.getdata())
            self.assertTrue(colored)                             # yellow accent present

    def test_sheet_glyph_cell_cymbal_is_hollow_ring(self):
        manifest = self._manifest({"Graphics/cym.png": {
            "width": 96, "height": 96, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"glyph": "cymbal", "x": 0, "y": 0, "w": 96, "h": 96}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "cym.png")) as img:
            center = img.getpixel((48, 48))[3]
            ring = max(img.getpixel((x, 48))[3] for x in range(16, 40))
            self.assertGreater(ring, 150)          # ring stroke clearly visible
            self.assertLess(center, ring)          # middle stays dimmer than the ring

    def test_sheet_text_cell_ink_option_colors_the_glyph_core(self):
        # Status-panel digit strips need visible color hierarchy (levels gold,
        # rates green). The default near-white core with a soft halo reads as
        # plain white at small sizes; "ink" tints the glyph core itself.
        manifest = self._manifest({"Graphics/gold.png": {
            "width": 40, "height": 40, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"text": "8", "x": 0, "y": 0, "w": 40, "h": 40, "size": 0.85,
                 "color": "#FACC15", "ink": True}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "gold.png")) as img:
            core = max((px for px in img.getdata() if px[3] > 200),
                       key=lambda px: sum(px[:3]))
            self.assertGreater(core[0], 180)            # bright...
            self.assertGreater(core[0] - core[2], 60)   # ...and clearly gold, not white

    def test_sheet_text_cell_fit_option_gives_uniform_digit_size(self):
        # Digit strips must render every digit at the SAME size. Without a
        # shared reference, the fitting loop shrinks wide digits ('8') to the
        # cell width while narrow '1' keeps the full size fraction — a visibly
        # oversized '1'. "fit" sizes the glyph against reference characters.
        def ink_rows(name, cell):
            manifest = self._manifest({f"Graphics/{name}": {
                "width": 12, "height": 20, "optional": False,
                "recipe": {"type": "sheet", "cells": [cell]}}})
            skingen.compose(manifest, self.source, self.out)
            with Image.open(os.path.join(self.out, "Graphics", name)) as img:
                return sum(
                    1 for y in range(20)
                    if any(img.getpixel((x, y))[3] > 100 for x in range(12)))

        digits = "0123456789"
        one = ink_rows("fit_one.png", {"text": "1", "x": 0, "y": 0, "w": 12, "h": 20,
                                       "size": 0.88, "fit": digits})
        eight = ink_rows("fit_eight.png", {"text": "8", "x": 0, "y": 0, "w": 12, "h": 20,
                                           "size": 0.88, "fit": digits})
        self.assertLessEqual(abs(one - eight), 1)

    def test_sheet_text_cell_anchor_bottom_sits_glyph_on_baseline(self):
        # The '.' glyph in digit strips must sit at the bottom of its cell —
        # centered it renders as a floating middle dot ("8·70").
        manifest = self._manifest({"Graphics/dot.png": {
            "width": 20, "height": 56, "optional": False,
            "recipe": {"type": "sheet", "cells": [
                {"text": ".", "x": 0, "y": 0, "w": 20, "h": 56, "anchor": "bottom"}]}}})
        skingen.compose(manifest, self.source, self.out)
        with Image.open(os.path.join(self.out, "Graphics", "dot.png")) as img:
            top_ink = sum(1 for y in range(28) for x in range(20) if img.getpixel((x, y))[3] > 100)
            bottom_ink = sum(1 for y in range(28, 56) for x in range(20) if img.getpixel((x, y))[3] > 100)
            self.assertEqual(top_ink, 0)             # upper half stays empty
            self.assertGreater(bottom_ink, 0)        # dot sits near the baseline


class PromptsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def _write(self, name, payload):
        path = os.path.join(self.tmp.name, name)
        with open(path, "w", encoding="utf-8") as f:
            json.dump(payload, f)
        return path

    def test_prompts_renders_style_family_and_desc(self):
        manifest = self._write("manifest.json", {"assets": {
            "Graphics/a.png": {"width": 10, "height": 5, "optional": False, "recipe": None}}})
        descriptors = self._write("descriptors.json", {
            "families": {"panel": "Panel base prompt."},
            "assets": {"Graphics/a.png": {"family": "panel", "desc": "The A panel."}}})
        out = os.path.join(self.tmp.name, "PROMPTS.md")
        missing = skingen.render_prompts(manifest, descriptors, "BASE STYLE.", out)
        self.assertEqual(missing, [])
        with open(out, encoding="utf-8") as f:
            text = f.read()
        self.assertIn("Graphics/a.png", text)
        self.assertIn("10x5", text)
        self.assertIn("BASE STYLE.", text)
        self.assertIn("Panel base prompt.", text)
        self.assertIn("The A panel.", text)

    def test_prompts_use_per_asset_base_style_override(self):
        manifest = self._write("manifest.json", {"assets": {
            "Graphics/beam.png": {"width": 4, "height": 8, "optional": False,
                                  "recipe": {"type": "copy", "source": "beam.png"}}}})
        descriptors = self._write("descriptors.json", {
            "families": {},
            "assets": {"Graphics/beam.png": {"base_style": "TRANSPARENT STYLE.", "desc": "A beam."}}})
        out = os.path.join(self.tmp.name, "PROMPTS.md")
        skingen.render_prompts(manifest, descriptors, "BASE STYLE.", out)
        with open(out, encoding="utf-8") as f:
            text = f.read()
        self.assertIn("TRANSPARENT STYLE. A beam.", text)
        self.assertNotIn("BASE STYLE.", text)

    def test_prompts_size_single_cell_sheets_by_their_cell(self):
        manifest = self._write("manifest.json", {"assets": {
            "Graphics/plate.png": {"width": 600, "height": 190, "optional": False,
                                   "recipe": {"type": "sheet", "cells": [
                                       {"source": "plate.png", "x": 40, "y": 0, "w": 520, "h": 190}]}}}})
        descriptors = self._write("descriptors.json", {
            "families": {}, "assets": {"Graphics/plate.png": {"desc": "A plate."}}})
        out = os.path.join(self.tmp.name, "PROMPTS.md")
        skingen.render_prompts(manifest, descriptors, "S", out)
        with open(out, encoding="utf-8") as f:
            text = f.read()
        self.assertIn("**Target size:** 520x190", text)

    def test_prompts_skips_hueshift_derived_assets(self):
        manifest = self._write("manifest.json", {"assets": {
            "Graphics/derived.png": {"width": 4, "height": 4, "optional": False,
                                     "recipe": {"type": "hueshift", "base": "Graphics/a.png", "degrees": 90}}}})
        descriptors = self._write("descriptors.json", {"families": {}, "assets": {}})
        out = os.path.join(self.tmp.name, "PROMPTS.md")
        missing = skingen.render_prompts(manifest, descriptors, "S", out)
        self.assertEqual(missing, [])

    def test_prompts_skips_the_art_that_code_draws(self):
        for rel in ("Graphics/1_neon_ring.png", "Graphics/4_neon_row.png", "Graphics/5_neon_header.png",
                    "Graphics/6_neon_disk.png", "Graphics/8_neon_rays.png", "Graphics/7_neon_chips.png",
                    "Graphics/drumkit_neon_badge.png"):
            with self.subTest(rel=rel):
                manifest = self._write("manifest.json", {"assets": {
                    rel: {"width": 1280, "height": 112, "optional": False,
                          "recipe": {"type": "copy", "source": rel[len("Graphics/"):]}}}})
                descriptors = self._write("descriptors.json", {"families": {}, "assets": {}})
                out = os.path.join(self.tmp.name, "PROMPTS.md")
                missing = skingen.render_prompts(manifest, descriptors, "S", out)
                self.assertEqual(missing, [])
                with open(out, encoding="utf-8") as f:
                    self.assertNotIn(rel, f.read())

    def test_prompts_reports_uncovered_required_assets(self):
        manifest = self._write("manifest.json", {"assets": {
            "Graphics/uncovered.png": {"width": 4, "height": 4, "optional": False, "recipe": None}}})
        descriptors = self._write("descriptors.json", {"families": {}, "assets": {}})
        out = os.path.join(self.tmp.name, "PROMPTS.md")
        missing = skingen.render_prompts(manifest, descriptors, "S", out)
        self.assertEqual(missing, ["Graphics/uncovered.png"])


class GenerateSourceSmokeTests(unittest.TestCase):
    """Smoke test for generate_source.py (951 lines, previously zero coverage).

    build_all() procedurally generates every CX Neon source image and writes
    them to SOURCE_ROOT. The test patches SOURCE_ROOT to a temp dir so the
    real source/ tree is untouched, then asserts the generator produces a
    non-trivial set of valid, decodable images — catching regressions where
    a refactor silently breaks a whole family of assets (e.g. a bad font
    path makes every text sheet empty, or a color helper returns None and
    every panel becomes a 0x0 image).
    """

    def test_normal_generation_preserves_authored_gameplay_sheets(self):
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as tmp, patch.object(generate_source, "SOURCE_ROOT", tmp), \
                patch.object(generate_source, "FORCE_OVERWRITE", False):
            for name in ("7_chips_drums.png", "7_longnotes.png", "7_Paret.png"):
                with self.subTest(name=name):
                    path = os.path.join(tmp, name)
                    Image.new("RGBA", (8, 8), "blue").save(path)
                    generate_source._save(Image.new("RGBA", (8, 8), "red"), "Graphics/" + name)
                    with Image.open(path) as saved:
                        self.assertEqual(saved.getpixel((0, 0)), (0, 0, 255, 255))

    def test_neon_art_is_regenerated_without_force(self):
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as tmp, patch.object(generate_source, "SOURCE_ROOT", tmp), \
                patch.object(generate_source, "FORCE_OVERWRITE", False):
            for name in ("1_neon_dial.png", "4_neon_row.png", "5_neon_keycap.png", "6_neon_disk.png",
                         "6_neon_progress_track.png", "8_neon_row.png", "drumkit_neon_row.png"):
                with self.subTest(name=name):
                    path = os.path.join(tmp, name)
                    Image.new("RGBA", (8, 8), "blue").save(path)
                    generate_source._save(Image.new("RGBA", (8, 8), "red"), "Graphics/" + name)
                    with Image.open(path) as saved:
                        self.assertEqual(saved.getpixel((0, 0)), (255, 0, 0, 255))

    def test_build_all_produces_valid_source_images(self):
        with tempfile.TemporaryDirectory() as tmp:
            original_root = generate_source.SOURCE_ROOT
            original_force = generate_source.FORCE_OVERWRITE
            generate_source.SOURCE_ROOT = tmp
            generate_source.FORCE_OVERWRITE = True
            try:
                sources = generate_source.build_all()
            finally:
                generate_source.SOURCE_ROOT = original_root
                generate_source.FORCE_OVERWRITE = original_force

            # The shipped pack has 134 Graphics assets; accept any non-trivial
            # count so the test doesn't break when new assets are added, but
            # catches a refactor that silently empties half the output.
            self.assertGreater(
                len(sources), 100,
                "build_all() produced too few sources — likely a regression "
                "in a generator branch (expected >100, got %d)" % len(sources))

            # Key stage backgrounds that must always be present:
            for key in ("Graphics/1_background.jpg",
                        "Graphics/2_background.jpg",
                        "Graphics/7_background.jpg",
                        "Graphics/8_background.jpg",
                        "Graphics/1_neon_ring.png",
                        "Graphics/4_neon_row.png",
                        "Graphics/5_neon_background.png",
                        "Graphics/5_neon_rank_ss.png",
                        "Graphics/6_neon_split.png",
                        "Graphics/6_neon_disk.png",
                        "Graphics/6_neon_progress_fill.png",
                        "Graphics/8_neon_header.png",
                        "Graphics/8_neon_rank_ss.png",
                        "Graphics/8_neon_row.png",
                        "Graphics/drumkit_neon_row.png"):
                self.assertIn(key, sources,
                              "build_all() missing key asset: %s" % key)

            # A sample of written files must exist and fully decode (not just
            # have a valid header — img.load() forces the pixel decode, same
            # standard as skingen.validate_pack uses).
            for rel, source_rel in list(sources.items())[:5]:
                path = os.path.join(tmp, source_rel)
                self.assertTrue(os.path.isfile(path),
                                "build_all() did not write %s" % source_rel)
                with Image.open(path) as img:
                    img.load()
                    self.assertGreater(img.size[0], 0)
                    self.assertGreater(img.size[1], 0)


if __name__ == "__main__":
    unittest.main()
