#!/usr/bin/env python3
"""CX Neon Tab gameplay art (DTXCX-102).

Drawn from the Tab part of the approved Performance-Counts.html mockup's CSS at
1280x720. Only what never moves is drawn here; notes, texts, pad pictures, shared
icons and the jacket are drawn by the game. generate_source.py calls build().

Screen-sized pieces are drawn 1:1 with their top-left at the game position named
beside them; sheets hold cells that TabNeonLayout names.
"""
from __future__ import annotations

import math
import os
from typing import Callable, Dict, List, Optional, Sequence, Tuple

from PIL import Image, ImageChops

from neon_art import (
    Art, Color, REPO_ROOT, _font, box_shadow, cast_shadow, color_at, drop_shadow, inset_shadow, mix,
    rgba, rotate, skew, slanted_bar, stroke, text_mask,
)
from neon_gameplay import WORD_COLORS, WordStyle, judgements

CONTENT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content")
DIGIT_FONT = os.path.join(CONTENT, "Tomorrow-Bold.ttf")
LABEL_FONT = os.path.join(CONTENT, "SairaCondensed-Bold.ttf")

SCREEN = (0, 0, 1280, 720)
HEADER = (0, 0, 1280, 233)
Box = Tuple[int, int, int, int]


# --- background, cover and shade --------------------------------------------

def _base() -> Art:
    art = Art(*SCREEN)
    art.add(art.gradient(SCREEN, 106, [(0, "#080c2a"), (.55, "#0a1639"), (1, "#130b32")]))
    return art


def _horizon() -> Image.Image:
    """The header's veil over the cover, clear in the middle of its upper half."""
    art = Art(*HEADER)
    art.add(art.gradient(HEADER, 90, [
        (0, "#0a163a"), (.28, "#0b103eb0"), (.42, "transparent"), (.48, "transparent"),
        (.56, "#0d123967"), (.67, "#0c0f31ec"), (1, "#100929")]))
    art.add(art.gradient(HEADER, 0, [
        (0, "#081032"), (.22, "#080f32f0"), (.35, "#10114090"), (.61, "transparent")]))
    lines = art.gradient(HEADER, 130, [
        (0, "#4149e63d"), (.16, "transparent"), (.84, "transparent"), (1, "#b837f636")])
    lines.alpha_composite(art.stripes(HEADER, 115, [("#8788ff15", 2), ("transparent", 28)]))
    sides = art.gradient(HEADER, 90, [
        (0, "white"), (.30, "transparent"), (.72, "transparent"), (1, "white")])
    art.paint(lines, sides.getchannel("A"))
    return art.finish()


def background() -> Image.Image:
    """(0, 0). The screen without a cover: base, veil and the counts' row."""
    art = _base()
    row = (0, 630, 1280, 90)
    art.paint(art.gradient(row, 90, [
        (0, "#0c1f4c99"), (.43, "#0a0e2c"), (.76, "#101032"), (1, "#3f206659")]), art.rect(*row))
    rule = (0, 630, 1280, 1)
    art.paint(art.gradient(rule, 90, [
        (0, "transparent"), (.30, "#506ea9aa"), (.70, "#5856a37a"), (1, "transparent")]),
        art.rect(*rule))
    image = art.finish()
    image.alpha_composite(_horizon())
    image.putalpha(255)
    return image


COVER_LEFT, COVER_WIDTH = 342, 454
# The cover's own fade to both sides, as (share of its width, how much of it shows).
COVER_FADE = ((0, 0), (.14, .533), (.30, 1), (.70, 1), (.87, .533), (1, 0))
# How dark the shade is where no cover shows.
SHADE = .82


def _cover_share(x: float) -> float:
    t = (x - COVER_LEFT) / COVER_WIDTH
    if not 0 < t < 1:
        return 0
    for (t0, v0), (t1, v1) in zip(COVER_FADE, COVER_FADE[1:]):
        if t <= t1:
            return v0 + (v1 - v0) * (t - t0) / (t1 - t0)
    return 0


def _cover_light(x: float, y: float) -> Color:
    """The red light round the cover: an ellipse of 390x213 at (560, 58)."""
    distance = math.hypot((x - 560) / 390, (y - 58) / 213)
    return color_at([(0, "#a33562"), (.62, "#892e6580"), (1, "transparent")], distance)


def _cover_pictures() -> Tuple[Image.Image, Image.Image]:
    """The cover's overlay and the shade.

    They belong together: the game draws cover, overlay, video and shade in this order.
    Without a video the result is the mockup's header, and the shade over the plain
    background changes nothing. The shade is therefore clear where the cover shows.
    """
    plain = background()
    veil = _horizon()
    base = _base().finish()
    fade = Image.new("RGBA", HEADER[2:])
    shade = plain.copy()
    dark = Image.new("L", SCREEN[2:], round(255 * SHADE))
    dark.paste(0, (0, 233, 1280, 569))
    columns = [_cover_share(x + .5) for x in range(1280)]
    for y in range(HEADER[3]):
        for x in range(1280):
            cover = columns[x]
            light = _cover_light(x + .5, y + .5)
            lit, over = light[3] / 255, veil.getpixel((x, y))
            veiled = over[3] / 255
            seen = (1 - veiled) * cover
            shaded = round(255 * SHADE * (1 - seen)) / 255
            dark.putpixel((x, y), round(255 * shaded))
            opaque = 1 - seen / (1 - shaded)
            color = []
            for channel in range(3):
                behind = light[channel] * lit + base.getpixel((x, y))[channel] * (1 - lit)
                wanted = over[channel] * veiled + (1 - veiled) * (1 - cover) * behind
                left = (wanted - shaded * plain.getpixel((x, y))[channel]) / (1 - shaded)
                color.append(min(255, max(0, round(left / opaque))) if opaque > .002 else 0)
            fade.putpixel((x, y), (*color, round(255 * opaque)))
    shade.putalpha(dark)
    return fade, shade


_cover_cache: List[Tuple[Image.Image, Image.Image]] = []


def _covers() -> Tuple[Image.Image, Image.Image]:
    if not _cover_cache:
        _cover_cache.append(_cover_pictures())
    return _cover_cache[0]


def cover_fade() -> Image.Image:
    """(0, 0). Lies over the large cover."""
    return _covers()[0].copy()


def shade() -> Image.Image:
    """(0, 0). Darkens a chart video behind the header and the footer."""
    return _covers()[1].copy()


# --- record -----------------------------------------------------------------

RECORD_BOX: Box = (4, -10, 160, 164)
RECORD_CENTRE = (84, 70.5)


def _angular(art: Art, centre, stops) -> Image.Image:
    """CSS conic-gradient: stops run clockwise from the top."""
    colors = [color_at(stops, i / 720) for i in range(720)]
    cx, cy = art.point(*centre)
    width, height = art.image.size
    layer = art.layer()
    layer.putdata([
        colors[int(math.degrees(math.atan2(x + .5 - cx, cy - y - .5)) * 2) % 720]
        for y in range(height) for x in range(width)])
    return layer


def _disc(art: Art, radius: float) -> Image.Image:
    x, y = RECORD_CENTRE
    return art.rounded(x - radius, y - radius, 2 * radius, 2 * radius, radius)


def _circle(art: Art, outer: float, width: float) -> Image.Image:
    return ImageChops.subtract(_disc(art, outer), _disc(art, outer - width))


def record() -> Image.Image:
    """(4, -10). The vinyl, open in the middle for the 76 px jacket below it."""
    art = Art(*RECORD_BOX)
    disc = _disc(art, 56)
    art.add(box_shadow(disc, "#020518", sigma=6, dy=6))
    art.add(box_shadow(disc, "#219bff73", sigma=9))
    vinyl = art.layer()
    art.paint(_angular(art, RECORD_CENTRE, [
        (0, "#030414"), (.115, "#434593"), (.23, "#02061e"), (.41, "#02041b"), (.50, "#43417f"),
        (.59, "#0a0c24"), (.727, "#151538"), (.863, "#3b5198"), (1, "#07071d")]), disc, vinyl)
    for groove in range(38, 55, 4):
        art.paint("#89a3d433", _circle(art, groove + 3.5, 1), vinyl)
    art.paint("#749cff", _circle(art, 56, 1), vinyl)
    art.paint(_angular(art, RECORD_CENTRE, [
        (0, "#a0f4ff"), (.16, "#a0f4ff"), (.16, "transparent"), (.34, "transparent"),
        (.34, "#ff958a"), (.46, "#ff958a"), (.46, "transparent"), (.49, "transparent"),
        (.49, "#fc79ce"), (.55, "#fc79ce"), (.55, "transparent"), (.66, "transparent"),
        (.66, "#47eaff"), (.96, "#47eaff"), (.96, "transparent"), (1, "transparent")]),
        _circle(art, 61, 2.8), vinyl)
    vinyl.putalpha(ImageChops.subtract(vinyl.getchannel("A"), _disc(art, 37.5)))
    art.image.putalpha(ImageChops.subtract(art.image.getchannel("A"), _disc(art, 37.5)))
    art.paint("#ffe3ce", _circle(art, 38, 1), vinyl)
    art.paint("#050a28", _disc(art, 4), vinyl)
    art.paint("#b9ceff", _circle(art, 4, 1), vinyl)
    art.add(rotate(art, vinyl, -9, RECORD_CENTRE))
    return art.finish()


# --- strip and legend -------------------------------------------------------

STRIP_TOP, STRIP_BOTTOM = 232, 569
STRIP_BOX: Box = (0, 196, 1280, 410)
STAFF_BOTTOM, STAFF_STEP = 501, 14
LEGEND_WIDTH = 195
LEGEND_TOP, LEGEND_HEIGHT = 235, 332


def strip() -> Image.Image:
    """(0, 196). The dark band with its two edge lines and the five staff lines."""
    art = Art(*STRIP_BOX)
    box = (0, STRIP_TOP, 1280, STRIP_BOTTOM - STRIP_TOP)
    body = art.rect(*box)
    art.add(box_shadow(body, "#1c59ff44", sigma=12))
    art.paint(art.gradient(box, 105, [
        (.16, "#03081c"), (.32, "#081534"), (.57, "#060b22"), (1, "#100b2b")]), body)
    art.add(inset_shadow(body, "#245be530", sigma=12))
    lines = [art.rect(0, y, 1280, 3) for y in (STRIP_TOP, STRIP_BOTTOM - 3)]
    for line in lines:
        art.add(box_shadow(line, "#4084ff", sigma=6.5))
    for line in lines:
        art.paint(art.gradient(box, 90, [
            (0, "#4368d3"), (.18, "#67ffff"), (.42, "#276ae0"), (.77, "#885dfc"),
            (1, "#ed73ff")]), line)
    for step in range(0, 10, 2):
        y = STAFF_BOTTOM - step * STAFF_STEP
        art.paint("#b8d5ff9e", art.rect(LEGEND_WIDTH, y - .75, 1280 - LEGEND_WIDTH, 1.5))
    return art.finish()


# Pads in lane order: colour, place on the staff in steps above its bottom line, and name.
# TabNeonLayout and DrumStaffMapping hold the same values.
PADS = (
    ("#ff85b8", 11, "LC"), ("#52cfff", 9, "HH"), ("#ff77c0", -1, "LP"), ("#fff371", 5, "SN"),
    ("#61ed81", 7, "HT"), ("#c7a5ff", 1, "BD"), ("#ff706c", 6, "LT"), ("#ffb44f", 3, "FT"),
    ("#5edaff", 10, "CY"), ("#35f5b4", 8, "RD"),
)
NAME_SIZE = 19
NAME_RIGHT = 60  # from the plate's left edge
PLATE_CELL = (100, 52)
LIT_TOP = LEGEND_HEIGHT + 2


def pad_y(step: int) -> int:
    return STAFF_BOTTOM - step * STAFF_STEP


def legend_columns() -> Tuple[Box, Box]:
    """The column with pictures alone and the one with room for names."""
    return ((0, 0, LEGEND_WIDTH, LEGEND_HEIGHT),
            (LEGEND_WIDTH + 2, 0, LEGEND_WIDTH, LEGEND_HEIGHT))


def plate_box(step: int, named: bool) -> Tuple[int, int, int, int]:
    """A pad's plate on the screen. Lines of the staff use the outer row of plates."""
    outer = step % 2 == 0
    if named:
        return (16 if outer else 109), pad_y(step) - 13, 72, 26
    return (34 if outer else 120), pad_y(step) - 12, 58, 24


def _plate(art: Art, box, color, name: Optional[str], lit: bool) -> None:
    """One plate, with the pad's name on it when it has one."""
    x, y, w, h = box
    named = name is not None
    layer = art.layer()
    shape = art.rect(*box) if named else art.rounded(*box, 3)
    if named:
        art.paint(mix(color, 62, "#12174d") if lit else art.gradient(
            box, 90, [(0, "#0b1434"), (1, mix(color, 15, "#060b20"))]), shape, layer)
        art.paint(mix(color, 58, "#101832"), art.ring(*box, 0, 1), layer)
        art.paint(color, art.rect(x + w - 4, y, 4, h), layer)
    else:
        art.paint(art.gradient(
            box, 90, [(0, "transparent"), (1, mix(color, 60 if lit else 21))]), shape, layer)
        art.paint(color, ImageChops.multiply(shape, art.rect(x + w - 3, y, 3, h)), layer)
    if lit:
        layer.alpha_composite(box_shadow(shape, mix(color, 49), sigma=7))
    if named:
        font = _font(LABEL_FONT)
        left = x + NAME_RIGHT - font.getlength(name) * NAME_SIZE / 1000
        text = art.layer()
        art.paint("white" if lit else color,
                  text_mask(art, name, font, NAME_SIZE, left, y + h / 2 + 6.6, 0), text)
        layer.alpha_composite(drop_shadow(text, "#090e2c", sigma=2, dy=1))
    art.add(skew(art, layer, -9, y + h / 2))


def _legend_column(named: bool) -> Image.Image:
    art = Art(0, LEGEND_TOP, LEGEND_WIDTH, LEGEND_HEIGHT)
    box = (0, LEGEND_TOP, LEGEND_WIDTH, LEGEND_HEIGHT)
    art.add(art.gradient(box, 120, [(0, "#081433"), (.8, "#0b1031"), (1, "#081638")]))
    art.paint("#2d509e", art.rect(LEGEND_WIDTH - 1, LEGEND_TOP, 1, LEGEND_HEIGHT))
    for color, step, _ in PADS:
        start = 87 if step % 2 == 0 else 179
        art.paint(mix(color, 48), art.rect(start, pad_y(step), LEGEND_WIDTH - start, 1))
    for color, step, name in PADS:
        _plate(art, plate_box(step, named), color, name if named else None, lit=False)
    return art.finish()


def legend() -> Image.Image:
    """Both columns, then a row of the ten lit plates for each, in lane order."""
    sheet = Image.new("RGBA", (PLATE_CELL[0] * len(PADS), LIT_TOP + 2 * PLATE_CELL[1]))
    for named, (x, y, _, _) in enumerate(legend_columns()):
        sheet.paste(_legend_column(bool(named)), (x, y))
    for named in (False, True):
        for lane, (color, _, name) in enumerate(PADS):
            art = Art(0, 0, *PLATE_CELL)
            w, h = (72, 26) if named else (58, 24)
            _plate(art, ((PLATE_CELL[0] - w) / 2, (PLATE_CELL[1] - h) / 2, w, h),
                   color, name if named else None, lit=True)
            sheet.paste(art.finish(), (lane * PLATE_CELL[0], LIT_TOP + named * PLATE_CELL[1]))
    return sheet


MARKER_BOX: Box = (160, 200, 120, 402)


def marker() -> Image.Image:
    """(160, 200). The hit marker: a white line at x 220 with its glow and two arrows."""
    art = Art(*MARKER_BOX)
    line = art.rect(218, LEGEND_TOP, 4, LEGEND_HEIGHT)
    for spread, sigma, color in ((7, 18, "#5654fe"), (5, 8.5, "#008efe"), (3, 2.5, "#50feff")):
        wide = art.rect(218 - spread, LEGEND_TOP - spread,
                        4 + 2 * spread, LEGEND_HEIGHT + 2 * spread)
        glow = Image.new("RGBA", wide.size, rgba(color))
        glow.putalpha(wide)
        art.add(cast_shadow(glow, color, sigma=sigma))
    art.paint("white", line)
    bottom = LEGEND_TOP + LEGEND_HEIGHT
    for points in (((207, LEGEND_TOP), (233, LEGEND_TOP), (220, LEGEND_TOP + 14)),
                   ((207, bottom), (233, bottom), (220, bottom - 14))):
        art.paint("#81ffff", art.polygon(points))
    # The glow's far end would stop at the picture's edge: let it run out instead.
    sides = art.gradient((160, 0, 120, 1), 90, [
        (0, "transparent"), (.12, "white"), (.88, "white"), (1, "transparent")])
    ends = art.gradient((0, 200, 1, 402), 180, [
        (0, "transparent"), (.07, "white"), (.93, "white"), (1, "transparent")])
    art.image.putalpha(ImageChops.multiply(art.image.getchannel("A"), ImageChops.multiply(
        sides.getchannel("A"), ends.getchannel("A"))))
    return art.finish()


# --- judgment and combo -----------------------------------------------------

# The mockup's 197x51 word, which grows to 115% at the moment of the hit.
WORD = WordStyle((197, 51), 2.12, 3.8, 2, 3.4, 5, round_corners=True)

# A digit cell's pen starts COMBO_PEN_X in; the baseline is y 197 on the screen.
# Digits and label lean about the block's middle, so parts placed side by side line up.
COMBO_CELL = (72, 84)
COMBO_PEN_X = 14
COMBO_TOP = 134
COMBO_BASELINE = 196.7
COMBO_SLANT = -6
COMBO_SLANT_Y = 174
COMBO_SIZE = 57
COMBO_LABEL = (120, 56)
COMBO_LABEL_PEN_X = 24
COMBO_LABEL_TOP = 160


def combo_advances() -> List[int]:
    """Pen step after each digit, in px."""
    font = _font(DIGIT_FONT)
    return [round(font.getlength(str(d)) * COMBO_SIZE / 1000) for d in range(10)]


def combo_digit(digit: int) -> Tuple[Image.Image, Image.Image]:
    """(soft orange glow, gold face on its hard shadow) of one digit."""
    art = Art(0, COMBO_TOP, *COMBO_CELL)
    mask = text_mask(art, str(digit), _font(DIGIT_FONT), COMBO_SIZE, COMBO_PEN_X,
                     COMBO_BASELINE, 0)
    face = art.layer()
    art.paint(art.gradient((0, 143, COMBO_CELL[0], 63), 180, [
        (.12, "white"), (.32, "#fff6b2"), (.75, "#ffce3a")]), mask, face)
    face = drop_shadow(face, "#b95113", dy=2)
    face = skew(art, face, COMBO_SLANT, COMBO_SLANT_Y)
    glow = cast_shadow(face, "#ffae003d", sigma=5.5)
    finished = []
    for layer in (glow, face):
        art.image = layer
        finished.append(art.finish())
    return finished[0], finished[1]


def combo() -> Image.Image:
    """Row 0 the ten glows, row 1 the ten faces, row 2 the "COMBO" label."""
    sheet = Image.new("RGBA", (10 * COMBO_CELL[0], 2 * COMBO_CELL[1] + COMBO_LABEL[1]))
    for digit in range(10):
        for row, image in enumerate(combo_digit(digit)):
            sheet.paste(image, (digit * COMBO_CELL[0], row * COMBO_CELL[1]))
    art = Art(0, COMBO_LABEL_TOP, *COMBO_LABEL)
    label = art.layer()
    art.paint("#57fcff", text_mask(art, "COMBO", _font(LABEL_FONT), 24, COMBO_LABEL_PEN_X,
                              COMBO_BASELINE, 2),
              label)
    label = drop_shadow(label, "#2b6bddad", sigma=7)
    art.add(skew(art, label, COMBO_SLANT, COMBO_SLANT_Y))
    sheet.paste(art.finish(), (0, 2 * COMBO_CELL[1]))
    return sheet


# --- parts ------------------------------------------------------------------

LIFE_SEGMENTS = 48
LIFE_PITCH = 11.076
LIFE_SEGMENT = (8.076, 14)
LIFE_PAD = 10  # glow round the 48 segments
LIFE_BOX = (552, 34)  # with the pad; segment 0 starts at LIFE_PAD
WAVE_BARS = 258
WAVE_BOX = (1053, 40)
ACCENT_BOX = (73, 26)  # 49x2 with its glow, for each judgment
UNDERLINE_BOX = (232, 9)

PARTS = (
    ("wave", WAVE_BOX),
    ("life_lit", LIFE_BOX),
    ("life_unlit", LIFE_BOX),
    ("accents", (ACCENT_BOX[0] * len(WORD_COLORS), ACCENT_BOX[1])),
    ("underline", UNDERLINE_BOX),
    ("heart", (56, 52)),
    ("playhead", (23, 58)),
    ("divider", (14, 54)),
)


def part_rects() -> Dict[str, Box]:
    """Name -> (x, y, width, height) in parts.png: the wide ones stacked, with a 2 px gap,
    and the small ones beside the life bar."""
    rects: Dict[str, Box] = {}
    y = 0
    for name, (width, height) in PARTS[:5]:
        rects[name] = (0, y, width, height)
        y += height + 2
    x = LIFE_BOX[0] + 2
    for name, (width, height) in PARTS[5:]:
        rects[name] = (x, WAVE_BOX[1] + 2, width, height)
        x += width + 2
    return rects


def _hue_rotated(color, degrees: float) -> Color:
    """CSS filter: hue-rotate()."""
    r, g, b, a = rgba(color)
    c, s = math.cos(math.radians(degrees)), math.sin(math.radians(degrees))
    rows = (
        (.213 + .787 * c - .213 * s, .715 - .715 * c - .715 * s, .072 - .072 * c + .928 * s),
        (.213 - .213 * c + .143 * s, .715 + .285 * c + .140 * s, .072 - .072 * c - .283 * s),
        (.213 - .213 * c - .787 * s, .715 - .715 * c + .715 * s, .072 + .928 * c + .072 * s))
    return tuple(min(255, max(0, round(k0 * r + k1 * g + k2 * b))) for k0, k1, k2 in rows) + (a,)


def _life(lit: bool) -> Image.Image:
    art = Art(0, 0, *LIFE_BOX)
    row, glow = art.layer(), art.layer()
    for i in range(LIFE_SEGMENTS):
        box = (LIFE_PAD + i * LIFE_PITCH, LIFE_PAD, *LIFE_SEGMENT)
        shape = art.rounded(*box, 1)
        if not lit:
            art.paint("#253461", shape, row)
            continue
        turn = 69 if i < 8 else 38 if i < 18 else 0
        stops = [(at, _hue_rotated(color, turn))
                 for at, color in ((0, "white"), (.24, "#64faff"), (1, "#19caff"))]
        glow.alpha_composite(box_shadow(shape, _hue_rotated("#15cfff77", turn), sigma=4))
        art.paint(art.gradient(box, 180, stops), shape, row)
    art.add(skew(art, glow, -13, LIFE_BOX[1] / 2))
    art.add(skew(art, row, -13, LIFE_BOX[1] / 2))
    return art.finish()


def _wave() -> Image.Image:
    """White: the game colours the played part and the rest."""
    art = Art(0, 0, *WAVE_BOX)
    pitch = WAVE_BOX[0] / WAVE_BARS
    for i in range(WAVE_BARS):
        volume = ((.67 + .28 * math.sin(i * .08) + .17 * math.sin(i * .22))
                  * (.42 + .58 * abs(math.sin(i * 7.47 + math.cos(i * .7)))))
        height = (3 + volume * 35) * WAVE_BOX[1] / 42
        width = 2.5
        art.paint("white", art.rounded((i + .5) * pitch - width / 2,
                                       (WAVE_BOX[1] - height) / 2, width, height, width / 2))
    return art.finish()


def _accents() -> Image.Image:
    row = Image.new("RGBA", (ACCENT_BOX[0] * len(WORD_COLORS), ACCENT_BOX[1]))
    for i, color in enumerate(WORD_COLORS):
        art = Art(0, 0, *ACCENT_BOX)
        layer, line = art.layer(), art.rect(12, 12, 49, 2)
        layer.alpha_composite(box_shadow(line, mix(color, 70), sigma=4.5))
        art.paint(color, line, layer)
        art.add(skew(art, layer, -25, 13))
        row.paste(art.finish(), (i * ACCENT_BOX[0], 0))
    return row


def _underline() -> Image.Image:
    """The brush line under the title; the game stretches it to the title's width."""
    art = Art(0, 0, *UNDERLINE_BOX)
    x, y, w, h = 1, 1, 229, 6
    shape = art.polygon([(x + w * u, y + h * v) for u, v in (
        (0, .78), (.26, .28), (.87, 0), (1, .52), (.89, .43), (.53, .62), (.08, 1))])
    layer = art.layer()
    art.paint(art.gradient((x, y, w, h), 90, [
        (.05, "#ff588d"), (.60, "#ffb674"), (1, "#fffee6")]), shape, layer)
    art.add(drop_shadow(layer, "#b11f6c", dx=1, dy=2))
    return art.finish()


def _quadratic(start, control, end) -> List[Tuple[float, float]]:
    return [tuple((1 - t) ** 2 * a + 2 * t * (1 - t) * b + t * t * c
                  for a, b, c in zip(start, control, end)) for t in (i / 24 for i in range(1, 25))]


def _heart() -> Image.Image:
    art = Art(0, 0, 56, 52)
    scale = 23 / 32
    left, top = (56 - 34 * scale) / 2, (52 - 32 * scale) / 2

    def at(point):
        return left + point[0] * scale, top + point[1] * scale

    # M17 29 3 15Q-1 9 4 5T17 7Q25-1 30 5T31 15Z
    outline = [(17, 29), (3, 15)]
    for control, end in (((-1, 9), (4, 5)), ((9, 1), (17, 7)), ((25, -1), (30, 5)),
                         ((35, 11), (31, 15))):
        outline += _quadratic(outline[-1], control, end)
    layer = art.layer()
    shape = art.polygon([at(p) for p in outline])
    art.paint(art.gradient((left, top + 2 * scale, 34 * scale, 27 * scale), 180, [
        (0, "#ffbde4"), (.42, "#ff528f"), (1, "#ea186a")]), shape, layer)
    stroke(art, layer, [at(p) for p in outline + outline[:2]], 1.2 * scale, "#ffbfdc")
    pulse = [(2, 15), (11, 15), (14, 9), (18, 21), (21, 15), (31, 15)]
    stroke(art, layer, [at(p) for p in pulse], 2.2 * scale, "white", round_caps=False)
    art.add(drop_shadow(layer, "#ff277b78", sigma=8))
    return art.finish()


def _playhead() -> Image.Image:
    art = Art(0, 0, 23, 58)
    line = art.rounded(10, 10, 3, 38, 1.5)
    glow = art.layer()
    art.paint("#67ffff", art.rounded(9, 9, 5, 40, 2.5), glow)
    art.add(cast_shadow(glow, "#67ffff", sigma=4))
    art.paint("white", line)
    return art.finish()


def _divider() -> Image.Image:
    art = Art(0, 0, 14, 54)
    art.paint(art.gradient((0, 1, 14, 52), 180, [
        (0, "transparent"), (.5, "#6c88d1"), (1, "transparent")]),
        art.polygon(slanted_bar(6.5, 1, 1, 52, 10)))
    return art.finish()


def parts() -> Image.Image:
    rects = part_rects()
    sheet = Image.new("RGBA", (max(x + w for x, _, w, _ in rects.values()),
                               max(y + h for _, y, _, h in rects.values())))
    images = {
        "wave": _wave(), "life_lit": _life(True), "life_unlit": _life(False),
        "accents": _accents(), "underline": _underline(), "heart": _heart(),
        "playhead": _playhead(), "divider": _divider(),
    }
    for name, image in images.items():
        sheet.paste(image, rects[name][:2])
    return sheet


# --- registry ---------------------------------------------------------------

def pieces() -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every Tab asset."""
    builders: Sequence[Tuple[str, Callable[[], Image.Image]]] = (
        ("background.png", background),
        ("shade.png", shade),
        ("cover_fade.png", cover_fade),
        ("record.png", record),
        ("strip.png", strip),
        ("legend.png", legend),
        ("marker.png", marker),
        ("judgements.png", lambda: judgements(WORD)),
        ("combo.png", combo),
        ("parts.png", parts),
    )
    return [("Graphics/7_neon_tab_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None]) -> None:
    for rel, builder in pieces():
        put(rel, builder())
