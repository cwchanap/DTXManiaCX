#!/usr/bin/env python3
"""CX Neon drum mapping screen art (DTXCX-90).

Drawn at 1280x720 from the CSS of the approved Mapping-States.html mockup and the
binding, listening, unbound and reset states added to the ticket. Names, chips'
texts, pad pictures and icons are drawn by the game. generate_source.py calls
build(). White parts are tinted by the game in the pad's colour.
"""
from __future__ import annotations

import os
from typing import Callable, List, Sequence, Tuple

from PIL import Image

from neon_art import (
    Art, Color, FOOTER_BAR, FOOTER_STRIKE, HERE, SUPERSAMPLE, box_shadow, cast_shadow,
    header as header_bar, neon_line, pad_cap, skew, slanted_bar, stroke,
)

PREFIX = "Graphics/drumkit_neon_"


# --- header and footer -----------------------------------------------------

def header() -> Image.Image:
    """(0, 0). "DRUM MAPPING | DTXManiaCX" and the gear's empty button."""
    art = Art(0, 0, 1280, 112)
    bar = header_bar(
        ("DRUM", 76), ("MAPPING", 212), divider_x=434,
        wordmark=(454.6, 540.5, 16, 43.2, -.6),
        divider_color="#5368af", name_color="#c6dafc")
    button = art.layer()
    art.paint("#0d1538", art.rounded(1141, 16, 46, 41, 4), button)
    art.paint("#6d86c9", art.ring(1141, 16, 46, 41, 4, 1), button)
    art.add(skew(art, button, -8, 36.5))
    bar.alpha_composite(art.finish())
    return bar


# Footer pad caps: left edge, lane and whether the cap sits on the strike panel.
FOOTER_CAPS = ((37, 0, False), (210, 4, False), (330, 6, False), (1040, 8, True), (1117, 9, True))


def footer(lane_colors: Sequence[Color]) -> Image.Image:
    """(0, 645). Crash and toms at the left, the two cymbals on the strike panel."""
    art = Art(0, 645, 1280, 75)
    bar = (0, 655, 1280, 65)
    art.paint(art.gradient(bar, 108, FOOTER_BAR), art.rect(*bar))
    neon_line(art, 655)
    art.paint(art.gradient((1000, 655, 280, 65), 112, FOOTER_STRIKE),
              art.polygon([(1025, 655), (1280, 655), (1280, 720), (1000, 720)]))
    for x, lane, on_strike in FOOTER_CAPS:
        pad_cap(art, x, lane_colors[lane], on_strike)
    art.paint("#40548c", art.polygon(slanted_bar(172, 674, 2, 26, 10)))
    art.paint("#165787", art.polygon(slanted_bar(1106, 674, 2, 28, 15)))
    for points in ([(279, 693), (289, 683), (299, 693)], [(399, 683), (409, 693), (419, 683)]):
        stroke(art, art.image, points, 4, "#7ff6ff", round_caps=False)
    return art.finish()


# --- rows ------------------------------------------------------------------

# A row's box is 553x45, skewed -5 degrees about its middle, so the file has
# 4 px to each side: draw it at (679, row top).
ROW_BOX = (4, 0, 553, 45)
ROW_SIZE = (561, 45)


def _row_shape() -> List[Tuple[float, float]]:
    x, y, w, h = ROW_BOX
    return [(x + 14, y), (x + w, y), (x + w, y + .7 * h), (x + w - 15, y + h), (x, y + h),
            (x, y + 14)]


def row(fill, edge, left_edge) -> Image.Image:
    """fill is a colour or (angle, stops); the edges end where the corners are cut."""
    art = Art(0, 0, *ROW_SIZE)
    x, y, w, h = ROW_BOX
    whole = art.layer()
    if isinstance(fill, tuple):
        fill = art.gradient(ROW_BOX, *fill)
    art.paint(fill, art.rect(*ROW_BOX), whole)
    art.paint(edge, art.ring(*ROW_BOX, 0, 1), whole)
    art.paint(left_edge, art.rect(x, y, 2, h), whole)
    cut = art.layer()
    art.paint(whole, art.polygon(_row_shape()), cut)
    art.add(skew(art, cut, -5, h / 2))
    return art.finish()


def row_plain() -> Image.Image:
    return row((105, [(0, "#17296d"), (.45, "#0b1338"), (1, "#0c1440e0")]), "#4a63b8", "#7f9cf0")


def row_selected() -> Image.Image:
    return row((100, [(0, "#2fe4fb"), (.4, "#a5fbff"), (.7, "#4deeff"), (1, "#7ff6ff")]),
               "#ffffff", "#ffffff")


def row_unbound() -> Image.Image:
    return row("#52133a", "#ff6e94", "#ff6e94")


def row_flash() -> Image.Image:
    """White: strong at the left, gone before the right end, with the whole edge."""
    return row((105, [(0, (255, 255, 255, 153)), (.85, (255, 255, 255, 0))]), "#ffffff", "#ffffff")


# --- badge and pad glow ----------------------------------------------------

# Three 150x150 cells, each centred on the pad: the selected pad's dark disk with
# its white ring, the white glow around it, and the finished ring of the reset arrow.
BADGE_CELL = 150
BADGE_DISK = 65
FLASH_SIZE = 180


def badge() -> Image.Image:
    art = Art(0, 0, 3 * BADGE_CELL, BADGE_CELL)

    def disk(cell: int, size: float):
        left = cell * BADGE_CELL + (BADGE_CELL - size) / 2
        return art.rounded(left, (BADGE_CELL - size) / 2, size, size, size / 2)

    def ring(cell: int, size: float, stroke_width: float):
        left = cell * BADGE_CELL + (BADGE_CELL - size) / 2
        return art.ring(left, (BADGE_CELL - size) / 2, size, size, size / 2, stroke_width)

    art.paint("#030427cc", disk(0, BADGE_DISK))
    art.paint("white", ring(0, BADGE_DISK, 2))
    art.add(box_shadow(disk(1, BADGE_DISK), "white", sigma=12))
    art.paint("white", ring(1, BADGE_DISK + 6, 3))
    art.add(box_shadow(disk(2, 38), "#ff6e94", sigma=9))
    art.paint("#030427cc", disk(2, 38))
    art.paint("white", ring(2, 42, 2))
    art.paint("#ff6e94", ring(2, 48, 3))
    return art.finish()


def pad_flash() -> Image.Image:
    """White glow around a hit pad: 12 px wider than the badge, then fading."""
    art = Art(0, 0, FLASH_SIZE, FLASH_SIZE)
    middle = FLASH_SIZE / 2
    wide = BADGE_DISK + 24
    shape = art.rounded(middle - wide / 2, middle - wide / 2, wide, wide, wide / 2)
    solid = art.layer()
    art.paint("white", shape, solid)
    glow = cast_shadow(solid, "white", sigma=13)
    hole = art.rounded(middle - BADGE_DISK / 2, middle - BADGE_DISK / 2, BADGE_DISK, BADGE_DISK,
                       BADGE_DISK / 2)
    glow.paste((255, 255, 255, 0), mask=hole)
    art.add(glow)
    return art.finish()


# Ten 90x90 cells in lane order: the soft light behind each pad picture of the kit,
# from the pad sheet's own pictures. The sheet has 4x3 cells (column, row).
HALO_CELL = 90
PAD_SHEET = os.path.join(HERE, "source", "7_pads.png")
PAD_SHEET_CELLS = ((0, 0), (1, 0), (0, 2), (0, 1), (1, 1), (1, 2), (2, 1), (3, 1), (2, 0), (3, 0))


def pad_halo() -> Image.Image:
    art = Art(0, 0, len(PAD_SHEET_CELLS) * HALO_CELL, HALO_CELL)
    shapes = art.layer()
    with Image.open(PAD_SHEET) as sheet:
        pads = sheet.convert("RGBA")
    width, height = pads.width // 4, pads.height // 3
    for lane, (column, row) in enumerate(PAD_SHEET_CELLS):
        left, top = column * width, row * height
        pad = pads.crop((left, top, left + width, top + height))
        pad = pad.crop(pad.getbbox())
        scale = 50 * SUPERSAMPLE / max(pad.size)
        pad = pad.resize((round(pad.width * scale), round(pad.height * scale)),
                         Image.Resampling.LANCZOS)
        middle = (lane * HALO_CELL + HALO_CELL / 2) * SUPERSAMPLE
        shapes.paste(pad, (round(middle - pad.width / 2),
                           round((HALO_CELL * SUPERSAMPLE - pad.height) / 2)))
    art.add(cast_shadow(shapes, (255, 255, 255, 153), sigma=5))
    return art.finish()


# --- plate -----------------------------------------------------------------

# The plate's box is 510x96, skewed -7 degrees, with 10 px to each side. The
# dark picture is on top, the white one below it from PLATE_TINT_TOP.
PLATE_SIZE = (530, 196)
PLATE_TINT_TOP = 100


def plate() -> Image.Image:
    art = Art(0, 0, *PLATE_SIZE)
    dark = art.layer()
    box = (10, 0, 510, 96)
    art.paint(art.gradient(box, 90, [(0, "#0a1133"), (1, "#0b163a")]), art.rect(*box), dark)
    art.add(skew(art, dark, -7, 48))
    tint = art.layer()
    box = (10, PLATE_TINT_TOP, 510, 96)
    art.paint(art.gradient(box, 90, [(0, (255, 255, 255, 77)), (1, (255, 255, 255, 0))]),
              art.rect(*box), tint)
    for y in (PLATE_TINT_TOP, PLATE_TINT_TOP + 95):
        art.paint("white", art.rect(10, y, 510, 1), tint)
    art.add(skew(art, tint, -7, PLATE_TINT_TOP + 48))
    return art.finish()


# --- chips and buttons -----------------------------------------------------

# Eight 72x56 cells, each shape centred on its cell. The first four and the wash
# are 40 px wide and stretched between CHIP_END px at each end; the three control
# buttons are 20x20 and never stretched. The 27 px key cap starts at a whole pixel.
CHIP_CELL = (72, 56)
CHIP_END = 32
CHIP_CELLS = ("key_cap", "chip", "focused", "unbound", "minus", "plus", "remove", "wash")


def chips() -> Image.Image:
    width, height = CHIP_CELL
    art = Art(0, 0, width * len(CHIP_CELLS), height)

    def box(name: str, w: float, h: float):
        return (CHIP_CELLS.index(name) * width + (width - w) / 2, (height - h) // 2, w, h)

    def shape(name, w, h, radius, fill, edge, lean, border=1, shadow=None):
        place = box(name, w, h)
        outline = art.rounded(*place, radius)
        layer = art.layer()
        if shadow:
            layer.alpha_composite(shadow(outline))
        if isinstance(fill, list):
            fill = art.gradient(place, 180, fill)
        art.paint(fill, outline, layer)
        if edge:
            art.paint(edge, art.ring(*place, radius, border), layer)
        art.add(skew(art, layer, lean, height / 2))

    shape("key_cap", 40, 27, 5, [(0, "#284680"), (1, "#142256")], "#719de2", -5,
          shadow=lambda mask: box_shadow(mask, "#294798", dy=2))
    shape("chip", 40, 28, 5, [(0, "#22396f"), (1, "#131f4e")], "#5b7fc4", -7)
    shape("focused", 40, 28, 5, [(0, "#0f5a8a"), (1, "#0b2f63")], "#7ff6ff", -7, border=2,
          shadow=lambda mask: box_shadow(mask, "#2be8ff99", sigma=5))
    shape("unbound", 40, 28, 5, "#52133a", "#ff6e94", -7)
    for name, fill, edge in (("minus", "#213b78", "#8db4ff"), ("plus", "#213b78", "#8db4ff"),
                             ("remove", "#6b1740", "#ff7fa3")):
        shape(name, 20, 20, 4, fill, edge, -7)
        x = CHIP_CELLS.index(name) * width + width / 2
        y = height / 2
        if name == "remove":
            strokes = ([(x - 3, y - 3), (x + 3, y + 3)], [(x - 3, y + 3), (x + 3, y - 3)])
        else:
            strokes = ([(x - 4, y), (x + 4, y)],) + (
                ([(x, y - 4), (x, y + 4)],) if name == "plus" else ())
        for points in strokes:
            stroke(art, art.image, points, 2.2, "white")
    shape("wash", 40, 50, 7, "#060a24b8", None, -10)
    return art.finish()


# --- reset prompt ----------------------------------------------------------

# The 560x224 panel with DIALOG_PAD px for its glow, and below it four 194x78
# cells of a 150x34 button: plain, plain red, focused, focused red.
DIALOG_PAD = 70
DIALOG_PANEL = (700, 364)
BUTTON_CELL = (194, 78)
DIALOG_SIZE = (776, DIALOG_PANEL[1] + BUTTON_CELL[1])


def dialog() -> Image.Image:
    art = Art(0, 0, *DIALOG_SIZE)
    box = (DIALOG_PAD, DIALOG_PAD, 560, 224)
    panel = art.rect(*box)
    art.add(box_shadow(panel, "#ff6e9455", sigma=22))
    art.paint(art.gradient(box, 145, [(0, "#1b2a67"), (1, "#0e0a2b")]), panel)
    art.paint("#ff6e94", art.ring(*box, 0, 1))

    width, height = BUTTON_CELL
    looks = (("#101a44", "#6d86c9", None), ("#101a44", "#ff6e94", None),
             ([(0, "#2fe4fb"), (1, "#a5fbff")], "#ffffff", "#2be8ff"),
             ([(0, "#ff4f7d"), (1, "#ffb3c8")], "#ffffff", "#ff6e94"))
    for i, (fill, edge, glow) in enumerate(looks):
        place = (i * width + 22, DIALOG_PANEL[1] + 22, 150, 34)
        shape = art.rect(*place)
        layer = art.layer()
        if glow:
            layer.alpha_composite(box_shadow(shape, glow, sigma=6))
        art.paint(art.gradient(place, 100, fill) if isinstance(fill, list) else fill, shape, layer)
        art.paint(edge, art.ring(*place, 0, 1), layer)
        art.add(skew(art, layer, -7, DIALOG_PANEL[1] + height / 2))
    return art.finish()


# --- registry --------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every drum mapping asset."""
    return [(PREFIX + name + ".png", builder) for name, builder in (
        ("header", header),
        ("footer", lambda: footer(lane_colors)),
        ("row", row_plain),
        ("row_selected", row_selected),
        ("row_unbound", row_unbound),
        ("row_flash", row_flash),
        ("pad_flash", pad_flash),
        ("pad_halo", pad_halo),
        ("plate", plate),
        ("badge", badge),
        ("chips", chips),
        ("dialog", dialog),
    )]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
