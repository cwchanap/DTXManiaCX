#!/usr/bin/env python3
"""CX Neon Lanes gameplay art (DTXCX-93).

Drawn from the approved Performance-HUD.html mockup's CSS at 1280x720. Only what
stays the same during a song is drawn here; notes are placed, and the score,
counts, names, times, jacket, pad pictures and shared icons are drawn, by the
game. generate_source.py calls build().

Every screen-sized piece is drawn 1:1 with its top-left at the game position
named beside it; sheets hold cells that PerformanceNeonLayout names.
"""
from __future__ import annotations

import math
import os
import re
from typing import Callable, List, NamedTuple, Sequence, Tuple

from PIL import Image, ImageChops, ImageFilter

from neon_art import (
    Art, Color, Point, REPO_ROOT, SUPERSAMPLE, _blur, _font, _shift, _tinted, box_shadow,
    cast_shadow, drop_shadow, mix, rotate, skew, stroke, text_mask,
)

BLACK_FONT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content", "Kanit-Black.ttf")

# --- playfield geometry (the mockup's .runway) ------------------------------

LANES_LEFT, LANES_RIGHT = 289, 991
LANE_COUNT = 10
BASS_LANE = 5
# Lane edges on whole pixels, from the mockup's ten lanes of 70.2 px.
LANE_EDGES = [LANES_LEFT + round((LANES_RIGHT - LANES_LEFT) / LANE_COUNT * i)
              for i in range(LANE_COUNT + 1)]
SEPARATOR = "#6374bb30"
HIT_LINE_Y = 581


def lanes() -> Image.Image:
    """(258, 0). Glow, the two frame lines and the floor with its separators."""
    art = Art(258, 0, 764, 720)
    outer = art.rect(283, -40, 714, 800)
    art.add(box_shadow(outer, "#149bf28a", sigma=12.5))
    for left, width, color in ((283, 2, "#96fcff"), (995, 2, "#96fcff"),
                               (285, 4, "#327eea"), (991, 4, "#327eea")):
        art.paint(color, art.rect(left, 0, width, 720))
    art.paint("#050819", art.rect(LANES_LEFT, 0, LANES_RIGHT - LANES_LEFT, 720))
    for lane, (left, right) in enumerate(zip(LANE_EDGES, LANE_EDGES[1:])):
        if lane % 2:
            art.paint("#11142a", art.rect(left, 0, right - left, 720))
        for x in (left, right - 1):
            art.paint(SEPARATOR, art.rect(x, 0, 1, 720))
    return art.finish()


def lane_tint(lane_colors: Sequence[Color]) -> Image.Image:
    """(289, 439). Each lane's colour from the bottom, gone at 39% of the height."""
    art = Art(LANES_LEFT, 439, LANES_RIGHT - LANES_LEFT, 281)
    for color, left, right in zip(lane_colors, LANE_EDGES, LANE_EDGES[1:]):
        tint = mix(color, 33, "#040721")
        box = (left, 0, right - left, 720)
        lane = art.rect(left, 439, right - left, 281)
        art.paint(art.gradient(box, 0, [(0, tint), (.39, (*tint[:3], 0))]), lane)
        # A separator lies over its lane's tint, so it shows again as far as the tint reaches.
        for x in (left, right - 1):
            art.paint(SEPARATOR, ImageChops.multiply(art.rect(x, 439, 1, 281),
                                                     art.image.getchannel("A")))
    return art.finish()


def pad_strip(lane_colors: Sequence[Color]) -> Image.Image:
    """(289, 609). The ten pad boxes with their 6 px lane-coloured bottom edge."""
    art = Art(LANES_LEFT, 609, LANES_RIGHT - LANES_LEFT, 111)
    for color, left, right in zip(lane_colors, LANE_EDGES, LANE_EDGES[1:]):
        x, w = left + 1, right - left - 2
        art.paint(art.gradient((x, 609, w, 105), 180,
                               [(0, "#091330ed"), (.83, "#060921"), (1.48, color)]),
                  art.rect(x, 609, w, 105))
        art.paint(color, art.rect(x, 714, w, 6))
    return art.finish()


def hit_line() -> Image.Image:
    """(289, 561). The 3 px line on rows 580-582 and its cyan glow."""
    art = Art(LANES_LEFT, HIT_LINE_Y - 20, LANES_RIGHT - LANES_LEFT, 41)
    x, w, top = LANES_LEFT, LANES_RIGHT - LANES_LEFT, HIT_LINE_Y - 1
    for color, spread, sigma in (("#04dcff99", 3, 7.5), ("#37f5ff", 2, 2.5)):
        art.add(_tinted(_blur(art.rect(x, top - spread, w, 3 + 2 * spread), sigma), color))
    art.paint("white", art.rect(x, top, w, 3))
    return art.finish()


# --- chips ------------------------------------------------------------------

CHIP_BODY = (62, 15)
CHIP_MARGIN = 9
CHIP_CELL = (CHIP_BODY[0] + 2 * CHIP_MARGIN, CHIP_BODY[1] + 2 * CHIP_MARGIN)


def chip(color: Color) -> Image.Image:
    art = Art(0, 0, *CHIP_CELL)
    x = y = CHIP_MARGIN
    w, h = CHIP_BODY
    shape = art.rounded(x, y, w, h, 3)
    art.add(box_shadow(shape, mix(color, 65), sigma=4))
    art.paint(art.gradient((x, y + 1, w, h - 2), 180, [
        (0, mix("white", 55, color)), (.38, color), (.46, "white"), (.56, "white"),
        (.64, color), (1, mix("#000000", 28, color))]), shape)
    art.paint("#ffffff99", art.ring(x, y, w, h, 3, 1))
    return art.finish()


def chips(lane_colors: Sequence[Color]) -> Image.Image:
    """Eleven cells in a row: the ten lanes, then the bass colour for the left pedal."""
    colors = list(lane_colors) + [lane_colors[BASS_LANE]]
    sheet = Image.new("RGBA", (CHIP_CELL[0] * len(colors), CHIP_CELL[1]))
    for i, color in enumerate(colors):
        sheet.paste(chip(color), (i * CHIP_CELL[0], 0))
    return sheet


# --- hit effect -------------------------------------------------------------

# The spark is drawn at 154 px at most and shrinks to a third, a star at 10 to 19 px. Both
# are drawn here at their largest size, in solid colour and without glow, to stay crisp.
# A hit adds two sparks over each other, so each holds a bit over half of its colour.
SPARK_CELL = 160
STAR_CELL = 20
STAR_PITCH = STAR_CELL + 4


def _spikes(cx: float, cy: float, radii: Sequence[float], waist: float,
            turn: float = 0) -> List[Point]:
    """A star with one point per radius and its sides drawn in to the waist."""
    step = math.pi / len(radii)
    points = []
    for i, radius in enumerate(radii):
        for r, angle in ((radius, 2 * i * step), (waist, (2 * i + 1) * step)):
            angle += turn - math.pi / 2
            points.append((cx + r * math.cos(angle), cy + r * math.sin(angle)))
    return points


def _bright(color: Color) -> Color:
    """The lane's colour at full strength, as the effect is added to a dark screen."""
    top = max(color[:3])
    return tuple(round(c * 255 / top) for c in color[:3]) + (255,)


def spark(color: Color) -> Image.Image:
    art, mid = Art(0, 0, SPARK_CELL, SPARK_CELL), SPARK_CELL / 2
    color = mix(_bright(color), 58)
    for i in range(16):
        # Rays outside the ring: long to the sides and corners, short in between.
        angle, far = i * math.pi / 8, 66 if i % 4 == 0 else 60 if i % 2 == 0 else 52
        across, along = (-math.sin(angle), math.cos(angle)), (math.cos(angle), math.sin(angle))
        art.paint(color, art.polygon([
            (mid + along[0] * r + across[0] * w, mid + along[1] * r + across[1] * w)
            for r, w in ((43, 0), (47, 1.6), (far, 0), (47, -1.6))]))
    art.paint(color, art.ring(mid - 38, mid - 38, 76, 76, 38, 3))
    art.paint(color, art.polygon(_spikes(mid, mid, (34, 30, 34, 30), 6)))
    art.paint("white", art.polygon(_spikes(mid, mid, (24, 20, 24, 20), 3.5)))
    return art.finish()


def hit_star(color: Color) -> Image.Image:
    art, mid = Art(0, 0, STAR_CELL, STAR_CELL), STAR_CELL / 2
    art.paint(_bright(color), art.polygon(_spikes(mid, mid, (9,) * 4, 2.8)))
    return art.finish()


def hits(lane_colors: Sequence[Color]) -> Image.Image:
    """The ten lanes' sparks in a row, and their stars below."""
    sheet = Image.new("RGBA", (SPARK_CELL * len(lane_colors), SPARK_CELL + STAR_PITCH))
    for i, color in enumerate(lane_colors):
        sheet.paste(spark(color), (i * SPARK_CELL, 0))
        sheet.paste(hit_star(color), (i * STAR_PITCH + 2, SPARK_CELL + 2))
    return sheet


# --- judgment words ---------------------------------------------------------

# The mockup's block letters: 10x16 units on a pitch of 12, holes cut even-odd.
GLYPHS = {
    "P": "M0 0H8L10 2V8L8 10H3.5V16H0ZM3.5 3V7H6.5V3Z",
    "E": "M0 0H10V3.4H3.5V6.4H8.5V9.5H3.5V12.6H10V16H0Z",
    "R": "M0 0H8L10 2V8L8 10L10.7 16H6.7L4.4 10H3.5V16H0ZM3.5 3V7H6.5V3Z",
    "F": "M0 0H10V3.5H3.5V6.7H8.5V10H3.5V16H0Z",
    "C": "M2 0H8L10 2V5.5H6.5V3.3H3.5V12.7H6.5V10.6H10V14L8 16H2L0 14V2Z",
    "T": "M0 0H10V3.5H6.8V16H3.2V3.5H0Z",
    "G": "M2 0H8L10 2V5H6.5V3.3H3.5V12.8H6.6V10H5V7H10V14L8 16H2L0 14V2Z",
    "A": "M0 16L2.6 0H7.4L10 16H6.5L6.1 13H3.9L3.5 16ZM4 10H6L5 3Z",
    "O": "M2 0H8L10 2V14L8 16H2L0 14V2ZM3.5 3.3V12.7H6.5V3.3Z",
    "D": "M0 0H7.5L10 2.5V13.5L7.5 16H0ZM3.5 3.3V12.7H6.5V3.3Z",
    "M": "M0 0H3.2L5 5.7L6.8 0H10V16H7V7.6L5 13L3 7.6V16H0Z",
    "I": "M0 0H10V3.2H6.8V12.8H10V16H0V12.8H3.2V3.2H0Z",
    "S": "M2 0H8L10 2V5H6.5V3.2H3.5V6L8.5 7.3L10 9V14L8 16H2L0 14V11H3.5V12.8H6.5V10L1.5 8.7L0 7V2Z",
}
WORDS = ("PERFECT", "GREAT", "GOOD", "POOR", "MISS")
# The judgment colours of DTXManiaNX's words (NeonPalette.ResultJudgement).
WORD_COLORS = ("#ffd21e", "#3df252", "#3fb4ff", "#bd5cff", "#ff4057")


class WordStyle(NamedTuple):
    """The size of a judgment word: one cell holds any word with outline and glow."""
    cell: Tuple[int, int]
    letter_scale: float  # screen px per glyph unit
    outline: float
    drop: float
    glow_sigma: float
    glow_fade: float
    round_corners: bool = False  # of the outline

    @property
    def pitch(self) -> Tuple[int, int]:
        return self.cell[0] + 2, self.cell[1] + 2


# 100x26 at the 125% of the hit: PERFECT with outline and glow fills the cell.
LANES_WORD = WordStyle((80, 21), .82, 1.5, 1, 1.4, 3)
WORD_CELL, WORD_PITCH = LANES_WORD.cell, LANES_WORD.pitch
WORD_SLANT = -10
# Glyph units taken out before a T, whose narrow stem otherwise leaves a gap.
KERNING = {"CT": -1, "AT": -1.8}


def _subpaths(data: str) -> List[List[Tuple[float, float]]]:
    """The polygons of an SVG path made of absolute M, H, V, L and Z."""
    paths: List[List[Tuple[float, float]]] = []
    for part in data.split("Z")[:-1]:
        points: List[Tuple[float, float]] = []
        x = y = 0.0
        for command, args in re.findall(r"([MHVL])([^MHVL]*)", part):
            values = [float(v) for v in args.split()]
            if command == "H":
                x = values[0]
            elif command == "V":
                y = values[0]
            else:
                x, y = values
            points.append((x, y))
        paths.append(points)
    return paths


def _letter_offsets(word: str) -> List[float]:
    """Each letter's left edge in glyph units: a pitch of 12, less the kerning."""
    offsets = [0.0]
    for pair in zip(word, word[1:]):
        offsets.append(offsets[-1] + 12 + KERNING.get("".join(pair), 0))
    return offsets


def _word_mask(art: Art, word: str, left: float, top: float, scale: float) -> Image.Image:
    mask = art.mask()
    for offset, letter in zip(_letter_offsets(word), word):
        for path in _subpaths(GLYPHS[letter]):
            polygon = art.polygon([(left + (offset + u) * scale, top + v * scale)
                                   for u, v in path])
            mask = ImageChops.difference(mask, polygon)  # even-odd
    return mask


def _grow(mask: Image.Image, width: float, round_corners: bool) -> Image.Image:
    if not round_corners:
        return mask.filter(ImageFilter.MaxFilter(2 * round(width * SUPERSAMPLE) + 1))
    grown = mask
    for i in range(32):
        angle = math.radians(360 * i / 32)
        grown = ImageChops.lighter(
            grown, _shift(mask, width * math.cos(angle), width * math.sin(angle)))
    return grown


def _edge_fade(art: Art, reach: float) -> Image.Image:
    """White, falling to black over the outer reach px of the cell."""
    width, height = art.mask().size
    fade = reach * SUPERSAMPLE

    def ramp(length: int) -> Image.Image:
        line = Image.new("L", (length, 1))
        line.putdata([min(255, round(255 * min(i + .5, length - i - .5) / fade))
                      for i in range(length)])
        return line

    across = ramp(width).resize((width, height))
    down = ramp(height).transpose(Image.Transpose.ROTATE_90).resize((width, height))
    return ImageChops.multiply(across, down)


def judgement_word(rank: int, glow: bool, style: WordStyle = LANES_WORD) -> Image.Image:
    art = Art(0, 0, *style.cell)
    word, color = WORDS[rank], WORD_COLORS[rank]
    height = 16 * style.letter_scale
    width = (_letter_offsets(word)[-1] + 10) * style.letter_scale
    left = (style.cell[0] - width) / 2
    top = (style.cell[1] - height - style.drop) / 2  # room for the drop below
    middle = top + height / 2
    letters = _word_mask(art, word, left, top, style.letter_scale)
    dropped = _word_mask(art, word, left, top + style.drop, style.letter_scale)
    dark = ImageChops.lighter(*(_grow(mask, style.outline, style.round_corners)
                                for mask in (letters, dropped)))
    under, stops = mix(color, 35, "#02041a"), [(0, color), (1, color)]
    if rank == 0:
        stops = [(0, "#fff9c8"), (.4, "#ffe95c"), (1, "#ffb400")]

    layer = art.layer()
    art.paint("#02041a", dark, layer)
    art.paint(under, dropped, layer)
    art.paint(art.gradient((left, top, width, height), 180, stops), letters, layer)
    layer = skew(art, layer, WORD_SLANT, middle)

    if glow:
        halo = _blur(layer.getchannel("A"), style.glow_sigma)
        art.add(_tinted(ImageChops.multiply(halo, _edge_fade(art, style.glow_fade)), color))
    art.add(layer)
    return art.finish()


def judgements(style: WordStyle = LANES_WORD) -> Image.Image:
    """The five words plain, then with glow, with 2 px between the cells."""
    across, down = style.pitch
    sheet = Image.new("RGBA", (across * len(WORDS), down * 2))
    for rank in range(len(WORDS)):
        for row, glow in enumerate((False, True)):
            sheet.paste(judgement_word(rank, glow, style), (rank * across, row * down))
    return sheet


# --- combo ------------------------------------------------------------------

# A digit cell's pen starts COMBO_PEN_X in and its top row is at screen y 202;
# the face baseline is y 293 and the label baseline y 329. Both are slanted
# about the mockup block's middle, so digits placed side by side still line up.
COMBO_CELL = (100, 120)
COMBO_PEN_X = 20
COMBO_TOP = 202
COMBO_SLANT = -9
COMBO_SLANT_Y = 276
COMBO_SIZE = 88
COMBO_TRACKING = -2
# Screen box of the "COMBO" label and its place in the sheet.
COMBO_LABEL = (74, 304, 122, 32)
COMBO_LABEL_Y = 2 * COMBO_CELL[1]


def combo_advances() -> List[int]:
    """Pen step after each digit, in px."""
    font = _font(BLACK_FONT)
    return [round(font.getlength(str(d)) * COMBO_SIZE / 1000 + COMBO_TRACKING)
            for d in range(10)]


def combo_digit(digit: int) -> Tuple[Image.Image, Image.Image]:
    """(soft orange glow, gold face on its hard shadow) of one digit."""
    art = Art(0, COMBO_TOP, *COMBO_CELL)
    mask = text_mask(art, str(digit), _font(BLACK_FONT), COMBO_SIZE, COMBO_PEN_X, 293, 0)
    face = art.layer()
    art.paint(art.gradient((0, 218, COMBO_CELL[0], 88), 180, [
        (.2, "white"), (.4, "#fff7ca"), (.52, "#ffc133"), (.73, "#fff28a"),
        (.93, "#ff9809")]), mask, face)
    face = drop_shadow(face, "#bd5207", dy=3)
    face = skew(art, face, COMBO_SLANT, COMBO_SLANT_Y)
    glow = cast_shadow(face, "#ed850071", sigma=8, dy=3)
    finished = []
    for layer in (glow, face):
        art.image = layer
        finished.append(art.finish())
    return finished[0], finished[1]


def combo() -> Image.Image:
    """Row 0 the ten glows, row 1 the ten faces, row 2 the "COMBO" label."""
    sheet = Image.new("RGBA", (10 * COMBO_CELL[0], COMBO_LABEL_Y + COMBO_LABEL[3]))
    for digit in range(10):
        for row, image in enumerate(combo_digit(digit)):
            sheet.paste(image, (digit * COMBO_CELL[0], row * COMBO_CELL[1]))

    art = Art(*COMBO_LABEL)
    font = _font(BLACK_FONT)
    width = sum(font.getlength(c) for c in "COMBO") * 26 / 1000 + 4 * 3
    words = art.layer()
    art.paint("#59f9ff", text_mask(art, "COMBO", font, 26, 141 - width / 2, 329, 3), words)
    art.add(skew(art, words, COMBO_SLANT, COMBO_SLANT_Y))
    sheet.paste(art.finish(), (0, COMBO_LABEL_Y))
    return sheet


# --- columns ----------------------------------------------------------------

def _shade(art: Art) -> None:
    """The mockup's dark wash over the screen, of which a panel holds its column."""
    art.paint(art.gradient((0, 0, 1280, 720), 90, [
        (0, "#060a2a38"), (.2, "#040726b5"), (.8, "#040726b5"), (1, "#13073450")]),
        art.rect(art.left, 0, art.width, 720))


COUNT_ROW_TOPS = (371, 412, 453, 494, 535)


def left_panel() -> Image.Image:
    """(0, 0). Shade, the score box with "SCORE" and the five count rows."""
    art = Art(0, 0, 285, 720)
    _shade(art)
    box = (19, 82, 248, 105)
    art.paint(art.gradient(box, 95, [(0, "#1a378a52"), (1, "#0a143ded")]), art.rect(*box))
    for y in (82, 186):
        art.paint("#4a6cc9", art.rect(19, y, 248, 1))

    font = _font(BLACK_FONT)
    width = sum(font.getlength(c) for c in "SCORE") * 21 / 1000 + 4 * 3
    # Upright: the mockup's skew sits on an inline element, where CSS ignores it.
    art.paint("#59f9ff", text_mask(art, "SCORE", font, 21, 141 - width / 2, 118, 3))

    for color, top in zip(WORD_COLORS, COUNT_ROW_TOPS):
        row = art.layer()
        box = (33.5, top, 218, 37)
        art.paint(art.gradient(box, 90, [(0, mix(color, 11, "#080c2e")), (1, "#070c2ccd")]),
                  art.rect(*box), row)
        art.paint(color, art.rect(33.5, top, 3, 37), row)
        art.add(skew(art, row, -7, top + 18.5))
    return art.finish()


def right_panel() -> Image.Image:
    """(995, 0). Shade, the section strip's faint fill and the rules of the fact grid."""
    art = Art(995, 0, 285, 720)
    _shade(art)
    art.paint("#070d2480", art.rect(1007, 28, 20, 548))
    art.paint("#080c2d99", art.rect(1041, 419, 215, 92))
    for y in (419, 510):
        art.paint("#4d6fcaa8", art.rect(1041, y, 215, 1))
    return art.finish()


# --- icons ------------------------------------------------------------------

ICON_CELL = 28


def _svg_art(box_width: float, box_height: float, width: float):
    """An icon cell that shows a viewBox at the given drawn width, centred; returns
    the art and its unit converter."""
    art = Art(0, 0, ICON_CELL, ICON_CELL)
    scale = width / box_width
    left, top = (ICON_CELL - width) / 2, (ICON_CELL - box_height * scale) / 2
    return art, scale, lambda x, y: (left + x * scale, top + y * scale)


def _arc(centre, radius: float, start: float, end: float) -> List[Tuple[float, float]]:
    steps = 40
    return [(centre[0] + radius * math.cos(math.radians(start + (end - start) * i / steps)),
             centre[1] + radius * math.sin(math.radians(start + (end - start) * i / steps)))
            for i in range(steps + 1)]


def _lines(art: Art, at, scale: float, points, width: float, color) -> None:
    stroke(art, art.image, [at(*p) for p in points], width * scale, color)


def icon_player() -> Image.Image:
    art, scale, at = _svg_art(24, 24, 22)
    head = [at(x, y) for x, y in _arc((12, 7), 4, 0, 360)]
    # M3 21v-2c0-9 18-9 18 0v2Z
    curve = [(3 * t * t * (1 - t) * 18 + t ** 3 * 18 + 3,
              19 - 27 * t * (1 - t)) for t in (i / 40 for i in range(41))]
    body = [at(3, 21)] + [at(*p) for p in curve] + [at(21, 21)]
    for shape in (head, body):
        art.paint("#50efff", art.polygon(shape))
    return art.finish()


def icon_fast_slow() -> Image.Image:
    art, scale, at = _svg_art(38, 33, 23)
    centre = (19, 18)
    _lines(art, at, scale, [(4, 24)] + _arc(centre, 15, 186, 270)[1:], 3.2, "#66ecff")
    _lines(art, at, scale, _arc(centre, 15, 270, 354)[:-1] + [(34, 24)], 3.2, "#ff82c4")
    _lines(art, at, scale, [(19, 18), (14, 8)], 3.2, "white")
    art.paint("white", art.polygon([at(x, y) for x, y in _arc(centre, 2.5, 0, 360)]))
    _lines(art, at, scale, [(10, 21), (5, 26), (0, 21)], 3.2, "#66ecff")
    _lines(art, at, scale, [(28, 21), (33, 26), (38, 21)], 3.2, "#ff82c4")
    return art.finish()


def icon_achievement() -> Image.Image:
    art, scale, at = _svg_art(36, 36, 22)
    centre = (17, 19)
    for radius, color in ((14, "#32f4c2"), (8, "#9affd8")):
        _lines(art, at, scale, _arc(centre, radius, 0, 360), 2.4, color)
    art.paint("white", art.polygon([at(x, y) for x, y in _arc(centre, 2.5, 0, 360)]))
    _lines(art, at, scale, [centre, (32, 4)], 2.4, "white")
    art.paint("white", art.polygon(
        [at(*p) for p in ((25, 12), (26, 6), (32, 1), (31, 6), (35, 5), (30, 11))]))
    return art.finish()


def icons() -> Image.Image:
    """Three 28x28 cells: player, FAST / SLOW and achievement rate."""
    sheet = Image.new("RGBA", (3 * ICON_CELL, ICON_CELL))
    for i, builder in enumerate((icon_player, icon_fast_slow, icon_achievement)):
        sheet.paste(builder(), (i * ICON_CELL, 0))
    return sheet


# --- jacket frame -----------------------------------------------------------

JACKET_CENTRE = (1148.5, 151.5)


def jacket_frame() -> Image.Image:
    """(1039, 42). Tilted 4 degrees, open for the 137x137 picture."""
    art = Art(1039, 42, 220, 220)
    x, y = JACKET_CENTRE[0] - 75.5, JACKET_CENTRE[1] - 75.5
    outer = art.rect(x, y, 151, 151)
    frame = art.layer()
    art.paint("#0a194e", ImageChops.subtract(art.rect(x + 6, y + 8, 151, 151), outer), frame)
    frame.alpha_composite(box_shadow(outer, "#00bfff88", sigma=12))
    art.paint("#82f4ff", art.ring(x, y, 151, 151, 0, 3), frame)
    art.paint("#030829", art.ring(x + 3, y + 3, 145, 145, 0, 4), frame)
    art.add(rotate(art, frame, 4, JACKET_CENTRE))
    return art.finish()


# --- bars -------------------------------------------------------------------

# Every piece is upright; the game leans it (-12 degrees life, -16 song time). For
# a share of a bar, the fill (a smooth gradient) is stretched to that width and the
# stripes are cut to it by source width, so the segments keep their size. An edge
# is cut into two ends and a middle that stretches.
LIFE_SIZE = (198, 22)  # the mockup's bar, x 33-236 once it leans
SONG_SIZE = (205, 16)
SONG_FILL_SIZE = (199, 10)
EDGE_END = 4    # of the bar inside each end of an edge piece
EDGE_MIDDLE = 4
LIFE_EDGE_PAD = 12
SONG_EDGE_PAD = 14


def _edge_size(pad: int, height: int) -> Tuple[int, int]:
    return (2 * (pad + EDGE_END) + EDGE_MIDDLE, height + 2 * pad)


BAR_PIECES = (
    ("life_track", LIFE_SIZE),
    ("life_fill", LIFE_SIZE),
    ("life_stripes", LIFE_SIZE),
    ("life_edge", _edge_size(LIFE_EDGE_PAD, LIFE_SIZE[1])),
    ("song_track", SONG_SIZE),
    ("song_fill", SONG_FILL_SIZE),
    ("song_stripes", SONG_FILL_SIZE),
    ("song_edge", _edge_size(SONG_EDGE_PAD, SONG_FILL_SIZE[1])),
)


def bar_rects() -> dict:
    """Name -> (x, y, width, height) in bars.png, stacked with a 2 px gap."""
    rects, y = {}, 0
    for name, (width, height) in BAR_PIECES:
        rects[name] = (0, y, width, height)
        y += height + 2
    return rects


def _bar_fill(width: int, height: int) -> Image.Image:
    art = Art(0, 0, width, height)
    art.paint(art.gradient((0, 0, width, height), 90, [
        (0, "#6051ff"), (.455, "#13afff"), (.91, "#45fffa"), (1, "white")]),
        art.rect(0, 0, width, height))
    return art.finish()


def _bar_stripes(width: int, height: int) -> Image.Image:
    art = Art(0, 0, width, height)
    art.paint(art.stripes((0, 0, width, height), 90,
                          [("transparent", 10), ("#050c48bf", 2)]),
              art.rect(0, 0, width, height))
    return art.finish()


def _bar_edge(pad: int, height: int, glow, sigma: float, border=None) -> Image.Image:
    """The glow (and border) round a filled bar, cut from a long one."""
    long = 100
    art = Art(0, 0, long + 2 * pad, height + 2 * pad)
    shape = art.rect(pad, pad, long, height)
    art.add(box_shadow(shape, glow, sigma=sigma))
    if border:
        art.paint(border, art.ring(pad, pad, long, height, 0, 2))
    full = art.finish()
    width = _edge_size(pad, height)[0]
    end = pad + EDGE_END
    image = Image.new("RGBA", (width, full.height))
    image.paste(full.crop((0, 0, end, full.height)), (0, 0))
    column = full.crop((full.width // 2, 0, full.width // 2 + 1, full.height))
    for x in range(EDGE_MIDDLE):
        image.paste(column, (end + x, 0))
    image.paste(full.crop((full.width - end, 0, full.width, full.height)), (width - end, 0))
    return image


def bars() -> Image.Image:
    rects = bar_rects()
    sheet = Image.new("RGBA", (max(r[2] for r in rects.values()),
                               max(r[1] + r[3] for r in rects.values())))

    track = Art(0, 0, *LIFE_SIZE)
    track.paint("#172357", track.rect(0, 0, *LIFE_SIZE))
    song = Art(0, 0, *SONG_SIZE)
    song.paint("#172357", song.rect(0, 0, *SONG_SIZE))
    song.paint("#3d5598", song.ring(0, 0, *SONG_SIZE, 0, 1))
    pieces_by_name = {
        "life_track": track.finish(),
        "life_fill": _bar_fill(*LIFE_SIZE),
        "life_stripes": _bar_stripes(*LIFE_SIZE),
        "life_edge": _bar_edge(LIFE_EDGE_PAD, LIFE_SIZE[1], "#39ecff66", 5, "#62ffff"),
        "song_track": song.finish(),
        "song_fill": _bar_fill(*SONG_FILL_SIZE),
        "song_stripes": _bar_stripes(*SONG_FILL_SIZE),
        "song_edge": _bar_edge(SONG_EDGE_PAD, SONG_FILL_SIZE[1], "#00eeff75", 6),
    }
    for name, image in pieces_by_name.items():
        sheet.paste(image, rects[name][:2])
    return sheet


# --- registry ---------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every gameplay asset."""
    builders: List[Tuple[str, Callable[[], Image.Image]]] = [
        ("lanes.png", lanes),
        ("lane_tint.png", lambda: lane_tint(lane_colors)),
        ("pad_strip.png", lambda: pad_strip(lane_colors)),
        ("hit_line.png", hit_line),
        ("chips.png", lambda: chips(lane_colors)),
        ("hits.png", lambda: hits(lane_colors)),
        ("judgements.png", judgements),
        ("combo.png", combo),
        ("left_panel.png", left_panel),
        ("right_panel.png", right_panel),
        ("icons.png", icons),
        ("jacket_frame.png", jacket_frame),
        ("bars.png", bars),
    ]
    return [("Graphics/7_neon_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
