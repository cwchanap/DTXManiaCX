#!/usr/bin/env python3
"""CX Neon config screen art (DTXCX-91).

Drawn from the approved Config-Edit.html mockup's CSS and, where they differ, its
two pictures, at 1280x720. Names, values, icons and pad pictures are drawn by the
game. generate_source.py calls build().
"""
from __future__ import annotations

import os
from typing import Callable, List, Sequence, Tuple

from PIL import Image, ImageChops

from neon_art import (
    Art, Color, FOOTER_BAR, FOOTER_STRIKE, HERE, SUPERSAMPLE, box_shadow, cast_shadow, chamfered,
    drop_shadow, header as header_bar, inset_shadow, neon_line, pad_cap, rotate, skew,
    slanted_bar, stroke,
)

ICON_SHEET = os.path.join(HERE, "source", "ui_icons.png")
ICON_CELL = 96


def header() -> Image.Image:
    """(0, 0). "GAME CONFIG | DTXManiaCX"."""
    return header_bar(
        ("GAME", 78.9), ("CONFIG", 214.1), divider_x=392,
        wordmark=(411.8, 497.3, 16, 43.2, -.6), divider_color="#5368af", name_color="#c6dafc")


# --- plates ----------------------------------------------------------------

# Category buttons and setting rows are the same plate: (width, height, lean) before
# the skew, which needs PLATE_PAD beside it.
CATEGORY = (355, 65, -9)
ROW = (725, 57, -6)
PLATE_PAD = 6


def plate(size: Tuple[int, int, float], lit: bool) -> Image.Image:
    """A plate whose own left edge, before it leans, is PLATE_PAD inside the file."""
    width, height, lean = size
    art = Art(-PLATE_PAD, 0, width + 2 * PLATE_PAD, height)
    box = (0, 0, width, height)
    # Inside the 4 px left border and the 1 px border elsewhere.
    inner = (4, 1, width - 5, height - 2)
    layer = art.layer()
    if lit:
        art.paint(art.gradient(inner, 110, [
            (0, "#18dfff"), (.27, "#bcffff"), (.73, "#5dfaff"), (1, "#00c7ff")]),
            art.rect(*box), layer)
        art.paint(art.stripes(inner, 0, [("#ffffff21", 1), ("transparent", 3)]),
                  art.rect(*box), layer)
        layer.alpha_composite(inset_shadow(art.rect(*inner), "white", sigma=11.5))
        art.paint("#01eaff", art.ring(*inner, 0, 3), layer)
        edge, side = "#c9ffff", "#c9ffff"
    else:
        art.paint(art.gradient(inner, 109, [
            (0, "#162965fb"), (.56, "#0b1237ef"), (1, "#16184df5")]), art.rect(*box), layer)
        edge, side = "#5662bf", "#647efc"
    art.paint(edge, art.ring(*box, 0, 1), layer)
    art.paint(side, art.rect(0, 0, 4, height), layer)
    layer.putalpha(ImageChops.multiply(
        layer.getchannel("A"), art.polygon(chamfered(*box, 14, 14))))
    art.add(skew(art, layer, lean, height / 2))
    return art.finish()


# The framed value of an edited setting. The game stretches the middle, so the glow
# and both leaning sides are in the ends.
VALUE_HEIGHT = 43
VALUE_PAD = 16
VALUE_END = 42
VALUE_MIDDLE = 8


def value() -> Image.Image:
    width = 2 * VALUE_END + VALUE_MIDDLE
    art = Art(0, 0, width, VALUE_HEIGHT + 2 * VALUE_PAD)
    box = (VALUE_PAD, VALUE_PAD, width - 2 * VALUE_PAD, VALUE_HEIGHT)
    shape = art.rect(*box)
    layer = art.layer()
    layer.alpha_composite(box_shadow(shape, "#339effcc", sigma=6))
    art.paint("#101e50", shape, layer)
    art.paint("white", art.ring(*box, 0, 2), layer)
    art.add(skew(art, layer, -6, VALUE_PAD + VALUE_HEIGHT / 2))
    return art.finish()


# Two cells: the arrow beside a value, leaning like its row, and the one of an edited
# value. White, for the game to tint and to turn half around.
ARROW_CELL = 24
ARROWS = (((-2.2, -6.7), (3.9, 0), (-3.7, 6.7)), ((-6.7, 3.3), (0, -3.3), (6.7, 3.3)))


def arrows() -> Image.Image:
    art = Art(0, 0, ARROW_CELL * len(ARROWS), ARROW_CELL)
    for index, path in enumerate(ARROWS):
        middle = ARROW_CELL * (index + .5)
        stroke(art, art.image, [(middle + x, ARROW_CELL / 2 + y) for x, y in path], 3.2, "white")
    return art.finish()


# --- category pictures -----------------------------------------------------

PICTURE_SIZE = 256
# Cell in ui_icons.png and drawn size.
PICTURES = {"system": (16, 140), "drums": (7, 156), "exit": (12, 140)}


def picture(name: str) -> Image.Image:
    """The large tilted icon on its glow, centred on (242, 252) in the game."""
    cell, size = PICTURES[name]
    art = Art(0, 0, PICTURE_SIZE, PICTURE_SIZE)
    middle = PICTURE_SIZE / 2
    level = Image.radial_gradient("L").resize(art.image.size, Image.Resampling.BICUBIC)
    # 255 is at the corner; the glow ends 126 px from the centre.
    glow = Image.new("RGBA", art.image.size, "#00dfff")
    glow.putalpha(level.point([round(0x78 * max(0, 1 - v / 178)) for v in range(256)]))
    art.add(glow)

    column, row = cell % 4 * ICON_CELL, cell // 4 * ICON_CELL
    with Image.open(ICON_SHEET) as sheet:
        icon = sheet.convert("RGBa").crop((column, row, column + ICON_CELL, row + ICON_CELL))
    side = size * SUPERSAMPLE
    icon = icon.resize((side, side), Image.Resampling.LANCZOS).convert("RGBA")
    layer = art.layer()
    at = round(middle * SUPERSAMPLE - side / 2)
    layer.paste(icon, (at, at))
    layer = rotate(art, layer, -9, (middle, middle))
    layer = drop_shadow(layer, "#102960", dy=7)
    art.add(cast_shadow(layer, "#4adfff", sigma=12))
    art.add(layer)
    return art.finish()


# --- footers ---------------------------------------------------------------

def footer(lane_colors: Sequence[Color], editing: bool) -> Image.Image:
    """(0, 645). Pads that work here: back, up, down and the two confirm cymbals. While
    editing, the game writes a word after each tom's arrow."""
    art = Art(0, 645, 1280, 75)
    bar = (0, 655, 1280, 65)
    art.paint(art.gradient(bar, 108, FOOTER_BAR), art.rect(*bar))
    neon_line(art, 655)

    art.paint(art.gradient((1005, 655, 275, 65), 112, FOOTER_STRIKE),
              art.polygon([(1030, 655), (1280, 655), (1280, 720), (1005, 720)]))
    low_tom = 433 if editing else 330
    for x, lane, on_strike in ((37, 0, False), (210, 4, False), (low_tom, 6, False),
                               (1044, 8, True), (1121, 9, True)):
        pad_cap(art, x, lane_colors[lane], on_strike)
    art.paint("#42528c", art.polygon(slanted_bar(173, 674, 1, 27, 9)))
    art.paint("#165787", art.polygon(slanted_bar(1110, 674, 2, 28, 15)))
    art.paint("#16689175", art.polygon(slanted_bar(1191, 665, 1, 46, 9)))

    down = "#e3edff" if editing else "#7ebeff"
    for left, color, path in (
            (274.2, "#7cddff", ((5, 15), (12, 8), (19, 15))),
            (low_tom + 64.2, down, ((5, 9), (12, 16), (19, 9)))):
        chevron = art.layer()
        stroke(art, chevron, [(left + x * 1.25, 672.5 + y * 1.25) for x, y in path], 4.25, color)
        art.add(drop_shadow(chevron, "#1580fa98", sigma=5))
    return art.finish()


# --- registry --------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every config screen asset."""
    builders: List[Tuple[str, Callable[[], Image.Image]]] = [
        ("header.png", header),
        ("category.png", lambda: plate(CATEGORY, lit=False)),
        ("category_on.png", lambda: plate(CATEGORY, lit=True)),
        ("row.png", lambda: plate(ROW, lit=False)),
        ("row_on.png", lambda: plate(ROW, lit=True)),
        ("value.png", value),
        ("arrows.png", arrows),
        ("footer.png", lambda: footer(lane_colors, editing=False)),
        ("footer_edit.png", lambda: footer(lane_colors, editing=True)),
    ]
    for name in PICTURES:
        builders.append(("picture_%s.png" % name, lambda n=name: picture(n)))
    return [("Graphics/4_neon_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
