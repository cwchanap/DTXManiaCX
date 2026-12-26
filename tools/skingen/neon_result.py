#!/usr/bin/env python3
"""CX Neon results screen art (DTXCX-92).

Drawn from the approved Results-States.html mockup's CSS and, where they differ,
its pictures, at 1280x720. Only what stays the same whatever the run is drawn
here; the score, counts, song text, jacket, icons, bars and pad pictures are
drawn by the game. generate_source.py calls build().

Every file is drawn 1:1 with its top-left at the game position named beside it.
"""
from __future__ import annotations

import math
import os
from typing import Callable, List, Sequence, Tuple

from PIL import Image, ImageChops, ImageDraw, ImageFilter

from neon_art import (
    Art, Color, EM, FOOTER_BAR, FOOTER_STRIKE, RANK_DIR, RANKS, REPO_ROOT, SUPERSAMPLE,
    _font, box_shadow, cast_shadow, color_at, fit_badge, header as header_bar, neon_line,
    pad_cap, rotate, skew, slanted_bar, text_mask,
)

CONTENT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content")
MARKER_FONT = os.path.join(CONTENT, "PermanentMarker-Regular.ttf")
BLACK_FONT = os.path.join(CONTENT, "Kanit-Black.ttf")
BOLD_FONT = os.path.join(CONTENT, "Kanit-Bold.ttf")

# The mockup's left column is 555 wide; badge, lettering and banners are centred in it.
COLUMN_CENTRE = 277.5

# Pair kerning of the fixed texts in 1/EM, which the basic layout does not apply.
WORD_KERN = {"TA": -85, "AG": -55, "LT": -70}


# --- header and footer -----------------------------------------------------

def header() -> Image.Image:
    """(0, 0). "STAGE RESULT | DTXManiaCX"; the difficulty badge is drawn by the game."""
    return header_bar(
        ("STAGE", 78.9), ("RESULT", 223.0), divider_x=398,
        wordmark=(417.8, 503.3, 16, 43.2, -.6), kern=WORD_KERN,
        divider_color="#5368af", name_color="#c6dafc")


# Footer pad caps: left edge, lane and whether the cap sits on the strike panel.
FOOTER_CAPS = ((37, 0, False), (1040, 8, True), (1117, 9, True))


def footer(lane_colors: Sequence[Color]) -> Image.Image:
    """(0, 645). Crash pad at the left, the two cymbals on the strike panel."""
    art = Art(0, 645, 1280, 75)
    bar = (0, 655, 1280, 65)
    art.paint(art.gradient(bar, 108, FOOTER_BAR), art.rect(*bar))
    neon_line(art, 655)

    art.paint(art.gradient((1000, 655, 280, 65), 112, FOOTER_STRIKE),
              art.polygon([(1025, 655), (1280, 655), (1280, 720), (1000, 720)]))
    for x, lane, on_strike in FOOTER_CAPS:
        pad_cap(art, x, lane_colors[lane], on_strike)
    art.paint("#165787", art.polygon(slanted_bar(1106, 674, 2, 28, 15)))
    art.paint("#16689175", art.polygon(slanted_bar(1187, 665, 1, 46, 9)))
    return art.finish()


# --- rank badges -----------------------------------------------------------

# The mockup fits each painted badge into a 243 px square; the file keeps a
# margin around it for the glow and the shadows. Draw at (100, 81): the square
# is at (156, 137), centred on (277.5, 258.5).
BADGE_BOX = 243
BADGE_PAD = 56
RANK_SIZE = (BADGE_BOX + 2 * BADGE_PAD, BADGE_BOX + 2 * BADGE_PAD)

# The CSS drop-shadow(0 0 28px #30a2ff99), at the strength the pictures show:
# faint under S, where the CSS leaves it out, and fainter still under E.
BADGE_GLOW = "#30a2ff66"
BADGE_GLOWS = {"s": "#30a2ff26", "e": "#30a2ff1a"}

# SS also stands on a hard slate shelf, seen below the hexagon's lower edges but
# not under the wings: (left, top, width, height) in the badge square.
SS_SHELF = (43, 163, 157, 86)


def rank_badge(rank: str) -> Image.Image:
    with Image.open(os.path.join(RANK_DIR, "rank-%s.png" % rank)) as source:
        fitted = fit_badge(source, BADGE_BOX)
    art = Art(0, 0, *RANK_SIZE)
    badge = art.layer()
    side = BADGE_BOX * SUPERSAMPLE
    # Nearest, so that finish() gives the fitted pixels back unchanged.
    badge.paste(fitted.resize((side, side), Image.Resampling.NEAREST),
                (BADGE_PAD * SUPERSAMPLE, BADGE_PAD * SUPERSAMPLE))
    # From the bottom up: the blue glow, a soft dark halo, then the badge.
    art.add(cast_shadow(badge, BADGE_GLOWS.get(rank, BADGE_GLOW), sigma=24))
    art.add(cast_shadow(badge, "#05082ab8", sigma=8, dy=8))
    if rank == "ss":
        shelf = cast_shadow(badge, "#282a3a80", dy=6)
        left, top, width, height = SS_SHELF
        window = art.rect(BADGE_PAD + left, BADGE_PAD + top, width, height)
        shelf.putalpha(ImageChops.multiply(shelf.getchannel("A"), window))
        art.add(shelf)
    art.add(badge)
    return art.finish()


# --- rays ------------------------------------------------------------------

# Draw at (277.5, 279) with the origin at the file's centre; it turns there.
RAYS_SIZE = 640
_RADIUS = 325 * math.sqrt(2)  # the farthest corner of the mockup's 650 px square


def _radial(size: int, level: Callable[[float], float]) -> Image.Image:
    """An alpha image whose value depends on the distance from its centre."""
    centre = size / 2
    mask = Image.new("L", (size, size))
    mask.putdata([round(level(math.hypot(x + .5 - centre, y + .5 - centre)))
                  for y in range(size) for x in range(size)])
    return mask


def rays() -> Image.Image:
    """The sunburst and its centre glow, white; the game tints and turns it."""
    big = RAYS_SIZE * SUPERSAMPLE
    thin, wide = (255, 255, 255, 0x42), (255, 255, 255, 0x36)
    clear = (255, 255, 255, 0)
    # repeating-conic-gradient(from 3deg, ...), one period of 23 degrees.
    period = [(0, thin), (1, thin), (1.5, clear), (10, clear), (11, wide), (14, wide),
              (14, clear), (23, clear)]
    conic = Image.new("L", (big, big))
    draw = ImageDraw.Draw(conic)
    step = .25
    for i in range(int(360 / step)):
        turned = (i + .5) * step
        start = turned + 3 - 90  # CSS starts at twelve o'clock, Pillow at three
        draw.pieslice([0, 0, big, big], start - step / 2, start + step / 2 + .1,
                      fill=color_at(period, turned % 23)[3])
    conic = conic.reduce(SUPERSAMPLE)

    glow = _radial(RAYS_SIZE, lambda r: 0xbf * max(0.0, 1 - r / (.57 * _RADIUS)))
    inner, outer = .30 * _RADIUS, .69 * _RADIUS
    fade = _radial(RAYS_SIZE, lambda r: 255 * min(1.0, max(0.0, (outer - r) / (outer - inner))))
    alpha = ImageChops.add(glow, ImageChops.multiply(conic, ImageChops.invert(glow)))
    image = Image.new("RGBA", (RAYS_SIZE, RAYS_SIZE), "white")
    image.putalpha(ImageChops.multiply(alpha, fade))
    return image


# --- outcome lettering -----------------------------------------------------

# All four share one canvas, drawn at (28, 335).
OUTCOME_ORIGIN = (28, 335)
OUTCOME_SIZE = (500, 170)


def _outline(mask: Image.Image, width: float) -> Image.Image:
    """CSS -webkit-text-stroke: a band of that width astride the glyph's edge."""
    size = 2 * round(width / 2 * SUPERSAMPLE) + 1
    return ImageChops.subtract(mask.filter(ImageFilter.MaxFilter(size)),
                               mask.filter(ImageFilter.MinFilter(size)))


def _text_shadows(layer: Image.Image, shadows) -> Image.Image:
    """CSS text-shadow: (colour, sigma, dx, dy) listed from the bottom one up."""
    result = Image.new("RGBA", layer.size)
    for color, sigma, dx, dy in shadows:
        result.alpha_composite(cast_shadow(layer, color, sigma=sigma, dx=dx, dy=dy))
    result.alpha_composite(layer)
    return result


def _advance(font, text: str, size: float, tracking: float, kern) -> float:
    """The CSS width of a line, which includes the spacing after its last letter."""
    units = sum(font.getlength(char) for char in text)
    units += sum((kern or {}).get(text[i:i + 2], 0) for i in range(len(text) - 1))
    return units * size / EM + tracking * len(text)


def marker_lettering(text: str, kern=None) -> Image.Image:
    """STAGE CLEAR! and its two siblings: white marker, tilted, orange glow."""
    art = Art(*OUTCOME_ORIGIN, *OUTCOME_SIZE)
    font = _font(MARKER_FONT)
    centre = (COLUMN_CENTRE + .5, 420.5)
    mask = text_mask(art, text, font, 65, centre[0] - _advance(font, text, 65, 0, kern) / 2,
                     444.0, 0, kern)
    words = art.layer()
    art.paint("#f2f7ff", mask, words)
    art.paint("#ffdb74", _outline(mask, 1), words)
    words = _text_shadows(words, [("#ff5c20", 7.5, 0, 0), ("#962050", 0, -3, 4)])
    art.add(rotate(art, words, -6, centre))
    return art.finish()


def failed() -> Image.Image:
    art = Art(*OUTCOME_ORIGIN, *OUTCOME_SIZE)
    font = _font(BLACK_FONT)
    kern = {"FA": -60}
    left = COLUMN_CENTRE - .7 - _advance(font, "FAILED", 70, 4, kern) / 2
    mask = text_mask(art, "FAILED", font, 70, left, 443.3, 4, kern)
    words = art.layer()
    art.paint("#ff839c", mask, words)
    art.paint("#ffe6ed", _outline(mask, 2), words)
    words = _text_shadows(words, [("#f00642", 12, 0, 0), ("#97092e", 0, 0, 5)])
    art.add(skew(art, words, -12, 420.5))
    return art.finish()


# --- banners ---------------------------------------------------------------

def new_record() -> Image.Image:
    """(155, 562). The banner box is (179, 582, 197, 33) before its skew."""
    art = Art(155, 562, 245, 73)
    box = (178.9, 582, 197.2, 33)
    shape = art.rect(*box)
    banner = art.layer()
    banner.alpha_composite(box_shadow(shape, "#ffc43975", sigma=6.5))
    art.paint(art.gradient(box, 115, [(0, "#ffa62b"), (.5, "#fff6a5"), (1, "#ffb700")]),
              shape, banner)
    art.paint("#261333", text_mask(art, "NEW RECORD", _font(BLACK_FONT), 19, 202.9, 605.6, 3),
              banner)
    art.add(skew(art, banner, -12, 598.5))
    return art.finish()


def save_error() -> Image.Image:
    """(103, 558). The banner box is (131, 582, 293, 42) before its skew."""
    art = Art(103, 558, 350, 90)
    box = (131.25, 582, 292.5, 42)
    shape = art.rect(*box)
    banner = art.layer()
    banner.alpha_composite(box_shadow(shape, "#ff325544", sigma=7.5))
    art.paint("#580d31", shape, banner)
    art.paint("#fb6682", art.ring(*box, 0, 1), banner)
    art.paint("#fff2f2", text_mask(art, "Score could not be saved", _font(BOLD_FONT), 20, 156.25,
                                   610.2, .5, {"re": -20, "no": -6, "sa": -15, "av": -45,
                                               "ve": -55}), banner)
    art.add(skew(art, banner, -12, 603))
    return art.finish()


# --- right side ------------------------------------------------------------

JACKET_CENTRE = (614, 149)


def jacket_frame() -> Image.Image:
    """(520, 55). Tilted -5 degrees about (614, 149); open for the 90x90 picture."""
    art = Art(520, 55, 188, 188)
    x, y = JACKET_CENTRE[0] - 51, JACKET_CENTRE[1] - 51
    outer = art.rect(x, y, 102, 102)
    frame = art.layer()
    art.paint("#0a194e", ImageChops.subtract(art.rect(x + 6, y + 8, 102, 102), outer), frame)
    frame.alpha_composite(box_shadow(outer, "#00bfff88", sigma=12))
    art.paint("#82f4ff", art.ring(x, y, 102, 102, 0, 2), frame)
    art.paint("#030829", art.ring(x + 2, y + 2, 98, 98, 0, 4), frame)
    art.add(rotate(art, frame, -5, JACKET_CENTRE))
    return art.finish()


# A judgment row is 669x50, skewed -7 degrees about its middle, so the file has
# 4 px to each side. It holds two pictures, both drawn at (551, row top): the
# neutral row with its bar track as it is, then the white one tinted with the
# judgment's colour. One tinted picture could not keep the dark end neutral.
ROW_SIZE = (677, 102)
ROW_HALF = 52  # top of the white half
BAR_TRACK = (182, 20.5, 250, 9)  # from the row's left edge and top: game x 737


def row() -> Image.Image:
    art = Art(-4, 0, *ROW_SIZE)
    neutral = art.layer()
    # CSS places the gradient over the box inside the left border.
    art.paint(art.gradient((5, 0, 664, 50), 100,
                           [(0, "#060f2f"), (.54, "#0a1539"), (1, "#18214c")]),
              art.rect(4, 0, 665, 50), neutral)
    art.paint("#34406c", art.rect(*BAR_TRACK), neutral)
    art.add(skew(art, neutral, -7, 25))

    # Over the neutral half this is color-mix(colour 19%, #060f2f) fading out at 54%.
    tint = art.layer()
    art.paint(art.gradient((5, ROW_HALF, 664, 50), 100,
                           [(0, (255, 255, 255, 48)), (.54, (255, 255, 255, 0))]),
              art.rect(5, ROW_HALF, 664, 50), tint)
    x, y, w, h = BAR_TRACK
    tint.paste((255, 255, 255, 0), mask=art.rect(x, ROW_HALF + y, w, h))
    art.paint("white", art.rect(0, ROW_HALF, 5, 50), tint)
    art.add(skew(art, tint, -7, ROW_HALF + 25))
    return art.finish()


# box-shadow 0 0 8px around the 9 px bar, cut into two ends and a middle that the
# game stretches. The bar's own left edge and top are GLOW_PAD inside.
GLOW_PAD = 12
GLOW_END = 24
GLOW_MIDDLE = 4
BAR_HEIGHT = 9


def bar_glow() -> Image.Image:
    height = BAR_HEIGHT + 2 * GLOW_PAD
    long = 200
    art = Art(0, 0, long, height)
    bar = art.rect(GLOW_PAD, GLOW_PAD, long - 2 * GLOW_PAD, BAR_HEIGHT)
    glow = art.layer()
    glow.alpha_composite(box_shadow(bar, "white", sigma=4))
    art.add(skew(art, glow, -8, height / 2))
    full = art.finish()

    image = Image.new("RGBA", (2 * GLOW_END + GLOW_MIDDLE, height))
    image.paste(full.crop((0, 0, GLOW_END, height)), (0, 0))
    column = full.crop((long // 2, 0, long // 2 + 1, height))
    for x in range(GLOW_MIDDLE):
        image.paste(column, (GLOW_END + x, 0))
    image.paste(full.crop((long - GLOW_END, 0, long, height)), (GLOW_END + GLOW_MIDDLE, 0))
    return image


def facts() -> Image.Image:
    """(555, 535). The panel behind combo, skill and notes."""
    art = Art(555, 535, 669, 66)
    art.paint("#0b123edd", art.rect(555, 535, 669, 66))
    for y in (535, 600):
        art.paint("#425caa", art.rect(555, y, 669, 1))
    return art.finish()


# --- registry --------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every results screen asset."""
    builders: List[Tuple[str, Callable[[], Image.Image]]] = [
        ("header.png", header),
        ("footer.png", lambda: footer(lane_colors)),
        ("rays.png", rays),
        ("clear.png", lambda: marker_lettering("Stage Clear!", {"ta": -50})),
        ("full_combo.png", lambda: marker_lettering("Full Combo!")),
        ("excellent.png", lambda: marker_lettering("Excellent!", {"ce": -10})),
        ("failed.png", failed),
        ("new_record.png", new_record),
        ("save_error.png", save_error),
        ("jacket_frame.png", jacket_frame),
        ("row.png", row),
        ("bar_glow.png", bar_glow),
        ("facts.png", facts),
    ]
    for rank in RANKS:
        builders.append(("rank_%s.png" % rank, lambda r=rank: rank_badge(r)))
    return [("Graphics/8_neon_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
