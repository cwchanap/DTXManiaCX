#!/usr/bin/env python3
"""CX Neon startup screen art (DTXCX-88).

Drawn from the approved Startup.html mockup's CSS at 1280x720, apart from the drum,
which is the mockup's own painting. The game draws the texts and the progress bar.
generate_source.py calls build().
"""
from __future__ import annotations

import math
import os
from typing import Callable, List, Tuple

from PIL import Image, ImageChops

from neon_art import (
    Art, EM, HERE, REPO_ROOT, SUPERSAMPLE, WORDMARK_FONT, _font, box_shadow, color_at,
    drop_shadow, inset_shadow, outline, rotate, skew, text_mask, tick_ring)

BRUSH_FONT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content", "PermanentMarker-Regular.ttf")
DRUM_SOURCE = os.path.join(HERE, "source", "neon_drum.png")

RING_CENTRE = (640, 319)


# --- backdrop: dimming, ring and drum ---------------------------------------

def _dimming() -> Image.Image:
    """.boot: radial-gradient(ellipse at 50% 43%, #2446be7a, #03072a66 66%). It is smooth,
    so it is worked out at a quarter of the size."""
    width, height = 320, 180
    centre_x, centre_y = 640, .43 * 720
    # A farthest-corner ellipse has the shape of the farthest-side one.
    radius_x, radius_y = 640 * math.sqrt(2), (720 - centre_y) * math.sqrt(2)
    stops = [(0, "#2446be7a"), (.66, "#03072a66")]
    image = Image.new("RGBA", (width, height))
    image.putdata([
        color_at(stops, math.hypot((4 * x + 2 - centre_x) / radius_x, (4 * y + 2 - centre_y) / radius_y))
        for y in range(height) for x in range(width)])
    return image.resize((1280, 720), Image.Resampling.BICUBIC)


def _drum(art: Art) -> Image.Image:
    """.bigDrum: the painted drum, 123 px, with its blue glow."""
    x, y, side = 578.5, 143, 123
    # The mockup's sprite cell starts 0.7 px below the top of the kept picture.
    box = (0, .7, 338, 338.7)
    layer = art.layer()
    with Image.open(DRUM_SOURCE) as source:
        drum = source.convert("RGBa").resize(
            (side * SUPERSAMPLE,) * 2, Image.Resampling.LANCZOS, box=box).convert("RGBA")
    left, top = art.point(x, y)
    layer.paste(drum, (round(left), round(top)))
    return drop_shadow(layer, "#008fff", sigma=16)


def ring() -> Image.Image:
    """The full-screen overlay under the logo: dimming, both rings' glow, ticks and drum."""
    side = 640
    cx, cy = RING_CENTRE
    art = Art(cx - side // 2, cy - side // 2, side, side)

    # .aura: 464 px with a 1 px border; its ticks sit in a box 40 px outside the border.
    aura = art.rounded(cx - 232, cy - 232, 464, 464, 232)
    inner = art.rounded(cx - 231, cy - 231, 462, 462, 231)
    art.add(box_shadow(aura, "#2967ff6e", sigma=10))
    art.add(inset_shadow(inner, "#2184fb7a", sigma=16.5))
    art.paint("#26ecff8a", ImageChops.subtract(aura, inner))
    art.paint("#61f7ff91", tick_ring(art, 542))

    # .dial: the same glow about its own 430 px circle; the arcs turn, so they are a file.
    dial_box = art.rounded(cx - 215, cy - 215, 430, 430, 215)
    art.add(box_shadow(dial_box, "#2967ff6e", sigma=10))
    art.add(inset_shadow(art.rounded(cx - 211, cy - 211, 422, 422, 211), "#2184fb7a", sigma=16.5))

    art.add(_drum(art))

    screen = _dimming()
    screen.alpha_composite(art.finish(), (cx - side // 2, 0), (0, side // 2 - cy))
    return screen


# --- the two arcs -----------------------------------------------------------

DIAL_SIZE = 434


def dial() -> Image.Image:
    """.dial's 4 px border: cyan top and violet bottom quarter, centred in the file."""
    middle = DIAL_SIZE / 2
    art = Art(0, 0, DIAL_SIZE, DIAL_SIZE)
    band = art.ring(middle - 215, middle - 215, 430, 430, 215, 4)
    for color, edge in (("#44faff", 0), ("#6778ff", DIAL_SIZE)):
        quarter = art.polygon([(0, edge), (DIAL_SIZE, edge), (middle, middle)])
        art.paint(color, ImageChops.multiply(band, quarter))
    return art.finish()


# --- wordmark ---------------------------------------------------------------

WORDMARK_ORIGIN = (192, 248)
WORDMARK_SIZE = (872, 272)

# The mockup scales .logotype about its own middle.
LOGO_SCALE = 1.36
LOGO_CENTRE = (640, 357.16)
KANIT_KERN = {"DT": -10, "TX": -25}


def _at(x: float, y: float) -> Tuple[float, float]:
    """A place in the mockup's unscaled, untilted logo, on the screen."""
    return (LOGO_CENTRE[0] + (x - LOGO_CENTRE[0]) * LOGO_SCALE,
            LOGO_CENTRE[1] + (y - LOGO_CENTRE[1]) * LOGO_SCALE)


def _box(x: float, y: float, w: float, h: float) -> Tuple[float, float, float, float]:
    return (*_at(x, y), w * LOGO_SCALE, h * LOGO_SCALE)


def _lettering(art: Art, text: str, font, size: float, x: float, tracking: float, box, stops,
               stroke_width: float, stroke_color: str, kern=None) -> Image.Image:
    """One gradient word on the shared baseline at y = 400. As in the browser, every
    letter keeps its own stroke where it overlaps the next one."""
    size, tracking = size * LOGO_SCALE, tracking * LOGO_SCALE
    pen, baseline = _at(x, 400)
    word, strokes = art.mask(), art.mask()
    for i, char in enumerate(text):
        letter = text_mask(art, char, font, size, pen, baseline, 0)
        word = ImageChops.lighter(word, letter)
        strokes = ImageChops.lighter(strokes, outline(letter, stroke_width * LOGO_SCALE))
        pen += (font.getlength(char) + (kern or {}).get(text[i:i + 2], 0)) * size / EM + tracking
    layer = art.layer()
    art.paint(art.gradient(_box(*box), 180, stops), word, layer)
    art.paint(stroke_color, strokes, layer)
    return layer


def wordmark() -> Image.Image:
    """The chrome DTXManiaCX logo with its slash and shadows."""
    art = Art(*WORDMARK_ORIGIN, *WORDMARK_SIZE)
    kanit = _font(WORDMARK_FONT)
    chrome = [(.12, "white"), (.48, "#e0f6ff"), (.51, "#81acff"), (.77, "#fcffff"), (.89, "#94b6ff")]
    logo = art.layer()
    logo.alpha_composite(_lettering(
        art, "DTX", kanit, 96, 364.61, -6, (362.61, 322, 180.8, 88.31), chrome, 1.5, "#e2f6ff",
        KANIT_KERN))
    logo.alpha_composite(_lettering(
        art, "Mania", kanit, 85, 545.41, -5, (543.41, 331, 230.09, 78.19), chrome, 1.5, "#e2f6ff"))
    cx = _lettering(
        art, "CX", _font(BRUSH_FONT), 119, 774.5, -9, (773.5, 304, 143.89, 104.77),
        [(.07, "white"), (.34, "#61ffff"), (.52, "#00faff"), (.92, "#007dfa")], 1, "#8dffff")
    logo.alpha_composite(rotate(art, cx, -6, _at(845.45, 356.38)))

    # .logotype:after, the slash
    x, y, w, h = 337.61, 405.31, 599.78, 24
    slash = [(0, .70), (.42, .26), (1, 0), (.83, .67), (.51, .70), (.28, .97), (.36, .65)]
    art.paint(
        art.gradient(_box(x, y, w, h), 90, [(0, "#0585ff"), (.61, "#b0ffff"), (1, "#00ffff")]),
        art.polygon([_at(x + px * w, y + py * h) for px, py in slash]), logo)

    for color, sigma, dx, dy in (
            ("#06235e", 0, 0, 4), ("#078be8", 0, -2, 3), ("#010522", 5, 0, 7)):
        logo = drop_shadow(
            logo, color, sigma=sigma * LOGO_SCALE, dx=dx * LOGO_SCALE, dy=dy * LOGO_SCALE)
    art.add(skew(art, rotate(art, logo, -4, LOGO_CENTRE), -14, LOGO_CENTRE[1]))
    return art.finish()


# --- registry ---------------------------------------------------------------

def pieces() -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every startup screen asset."""
    return [
        ("Graphics/1_neon_ring.png", ring),
        ("Graphics/1_neon_dial.png", dial),
        ("Graphics/1_neon_wordmark.png", wordmark),
    ]


def build(put: Callable[[str, Image.Image], None]) -> None:
    for rel, builder in pieces():
        put(rel, builder())
