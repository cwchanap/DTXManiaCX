#!/usr/bin/env python3
"""CX Neon title screen art (DTXCX-89).

Drawn from the approved Title.html mockup's CSS and, where they differ, its
picture, at 1280x720. Backdrop, drummer and wordmark are 2_arcade.jpg; labels,
drum and gear icons, pad pictures, check mark and version are drawn by the game.
generate_source.py calls build().

Every file is drawn 1:1 with its top-left at the game position named beside it.
"""
from __future__ import annotations

import math
from typing import Callable, List, Sequence, Tuple

from PIL import Image, ImageChops

from neon_art import (
    Art, Color, FOOTER_BAR, FOOTER_STRIKE, chamfered, drop_shadow, inset_shadow, neon_line,
    pad_cap, skew, slanted_bar, stroke,
)

# A row's box before the 10 degree lean, inside art 7 px wider at each side.
ROW_BOX = (7, 0, 425, 71)
ROW_ART = (439, 71)
ROW_CHAMFER = 14


# --- menu rows -------------------------------------------------------------

def _row(border, left_border, fill: Callable, glow: Callable, chevron) -> Image.Image:
    x, y, w, h = ROW_BOX
    art = Art(0, 0, *ROW_ART)
    button = art.layer()
    box = art.rect(*ROW_BOX)
    inside = (x + 4, y + 1, w - 5, h - 2)
    fill(art, button, box, inside)
    glow(art, button, inside)
    art.paint(border, ImageChops.subtract(box, art.rect(*inside)), button)
    art.paint(left_border, art.rect(x, y, 4, h), button)
    # The clip path cuts two corners off, border and all.
    button.putalpha(ImageChops.multiply(
        button.getchannel("A"), art.polygon(chamfered(x, y, w, h, ROW_CHAMFER, ROW_CHAMFER))))
    left, top, unit, width, color = chevron
    stroke(art, button, [(left + px * unit, top + py * unit) for px, py in ((9, 5), (16, 12), (9, 19))],
           width, color)
    art.add(skew(art, button, -10, y + h / 2))
    return art.finish()


def row() -> Image.Image:
    """(86, 326), (86, 407), (86, 488): a row that is not chosen; the backdrop shows through."""
    def fill(art, layer, box, inside):
        art.paint(art.gradient(inside, 109, [
            (0, "#162965fb"), (.56, "#0b1237ef"), (1, "#16184df5")]), box, layer)

    def glow(art, layer, inside):
        layer.alpha_composite(inset_shadow(art.rect(*inside), "#3450aa6b", sigma=7))

    return _row("#5662bf", "#647efc", fill, glow, (389.5, 23.5, 1, 3.5, "#f2f7ff"))


def row_focused() -> Image.Image:
    """The chosen row, 26 px further left."""
    def fill(art, layer, box, inside):
        art.paint(art.gradient(inside, 110, [
            (0, "#18dfff"), (.27, "#bcffff"), (.73, "#5dfaff"), (1, "#00c7ff")]), box, layer)
        art.paint(art.stripes(inside, 0, [("#ffffff21", 1), ("transparent", 3)]),
                  art.rect(*inside), layer)

    def glow(art, layer, inside):
        mask = art.rect(*inside)
        layer.alpha_composite(inset_shadow(mask, "#fff", sigma=11.5))
        art.paint("#01eaff", art.ring(*inside, 0, 3), layer)
        right = inside[0] + inside[2]
        stripes = art.layer()
        box = (right - 94, inside[1], 49, inside[3])
        art.paint(art.stripes(box, 90, [("#fff7", 8), ("transparent", 7)]), art.rect(*box), stripes)
        layer.alpha_composite(skew(art, stripes, -9, inside[1] + inside[3] / 2))

    return _row("#c9ffff", "#c9ffff", fill, glow, (389.5, 23.5, 1, 3.5, "#041534"))


def power() -> Image.Image:
    """EXIT's icon, 36x36, white: the game tints it."""
    art = Art(0, 0, 36, 36)
    unit, left, top = 33 / 24, 2, 1.5
    ring = [(12 + 9 * math.sin(math.radians(a)), 13 - 9 * math.cos(math.radians(a)))
            for a in range(37, 324, 2)]
    for path in (ring, [(12, 2.8), (12, 13.6)]):
        stroke(art, art.image, [(left + x * unit, top + y * unit) for x, y in path], 4, "white")
    return art.finish()


# --- footer ----------------------------------------------------------------

# Pad caps: left edge, lane (an index into generate_source.LANE_COLORS) and whether
# the cap sits on the strike panel.
FOOTER_CAPS = (
    (156, 4, False),   # high tom
    (276, 6, False),   # low tom
    (1044, 8, True),   # right cymbal
    (1121, 9, True),   # ride
)


def footer(lane_colors: Sequence[Color]) -> Image.Image:
    """(0, 645). The two toms with their arrows, the two cymbals on the strike panel."""
    art = Art(0, 645, 1280, 75)
    bar = (0, 655, 1280, 65)
    art.paint(art.gradient(bar, 108, FOOTER_BAR), art.rect(*bar))
    neon_line(art, 655)

    art.paint(art.gradient((1005, 655, 275, 65), 112, FOOTER_STRIKE),
              art.polygon([(1030, 655), (1280, 655), (1280, 720), (1005, 720)]))
    for x, lane, on_strike in FOOTER_CAPS:
        pad_cap(art, x, lane_colors[lane], on_strike)
    art.paint("#165787", art.polygon(slanted_bar(1110, 674, 2, 28, 15)))
    art.paint("#16689175", art.polygon(slanted_bar(1191, 665, 1, 46, 8)))

    for left, color, path in (
            (220.0, "#7cddff", ((5, 15), (12, 8), (19, 15))),
            (340.0, "#7ebeff", ((5, 9), (12, 16), (19, 9)))):
        chevron = art.layer()
        stroke(art, chevron, [(left + x * 1.25, 672.5 + y * 1.25) for x, y in path], 4.25, color)
        art.add(drop_shadow(chevron, "#1580fa98", sigma=5))
    return art.finish()


# --- registry ----------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """Every file this module owns, as (path, builder)."""
    return [
        ("Graphics/2_neon_row.png", row),
        ("Graphics/2_neon_row_focused.png", row_focused),
        ("Graphics/2_neon_power.png", power),
        ("Graphics/2_neon_footer.png", lambda: footer(lane_colors)),
    ]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
