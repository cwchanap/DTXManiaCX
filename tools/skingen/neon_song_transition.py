#!/usr/bin/env python3
"""CX Neon loading screen (SongTransition) art (DTXCX-97).

Drawn from the approved Loading.html mockup's CSS at 1280x720. The seven
pictures are simple shapes; text, jackets and icons are drawn by the game.
generate_source.py calls build().
"""
from __future__ import annotations

import math
from typing import Callable, List, Tuple

from PIL import Image, ImageChops, ImageDraw

from neon_art import Art, Color, SUPERSAMPLE, box_shadow, inset_shadow, rgba, rotate, skew


# --- split overlay ---------------------------------------------------------


def _repeating_line_stops(length: float, bands) -> List[Tuple[float, object]]:
    """CSS repeating-linear-gradient stops over a gradient line of ``length`` px.

    ``bands`` is (offset in px, colour) pairs; adjacent pairs interpolate as CSS does.
    """
    stops: List[Tuple[float, object]] = []
    at = 0.0
    period = bands[-1][0]
    while at < length + period:
        for offset, color in bands:
            stops.append(((at + offset) / length, color))
        at += period
    return stops


def split() -> Image.Image:
    """The full-screen crosslines overlay: angled dark panel, bright edge, fine lines."""
    art = Art(0, 0, 1280, 720)
    box = (0, 0, 1280, 720)
    dx, dy = math.sin(math.radians(-36)), -math.cos(math.radians(-36))
    length = abs(box[2] * dx) + abs(box[3] * dy)
    lines = art.gradient(box, -36, _repeating_line_stops(
        length, [(0, "transparent"), (35, "transparent"), (36, "#6248d343"),
                 (37, "#6248d343")]))
    art.add(lines)
    panel = art.gradient(box, 109, [
        (0, "#01073242"), (.42, "#01073242"), (.421, "#83faffb0"),
        (.424, "#070d39fc"), (.87, "#070e3fde"), (.872, "#2911479c"), (1, "#2911479c"),
    ])
    art.add(panel)
    return art.finish()


# --- disk ------------------------------------------------------------------

DISK_CENTRE = (300, 320)
DISK_SIZE = 536


def _radial_rings(art: Art, centre: Tuple[float, float], radius: float, period: float,
                  low: Color, high: Color) -> Image.Image:
    """Repeating radial gradient inside radius, rendered at 2x then scaled up."""
    scale = 2
    width, height = art.width * scale, art.height * scale
    cx = (centre[0] - art.left) * scale
    cy = (centre[1] - art.top) * scale
    rmax = radius * scale
    low_r, low_g, low_b, _ = rgba(low)
    high_r, high_g, high_b, _ = rgba(high)
    buf = bytearray(width * height * 4)
    i = 0
    for py in range(height):
        dy2 = (py + 0.5 - cy) ** 2
        for px in range(width):
            dx2 = (px + 0.5 - cx) ** 2
            r2 = dx2 + dy2
            if r2 <= rmax * rmax:
                phase = (math.sqrt(r2) / scale) % period
                if phase < 3:
                    r, g, b = low_r, low_g, low_b
                elif phase < 4:
                    t = phase - 3
                    r = round(low_r + (high_r - low_r) * t)
                    g = round(low_g + (high_g - low_g) * t)
                    b = round(low_b + (high_b - low_b) * t)
                else:
                    r, g, b = high_r, high_g, high_b
                buf[i:i + 4] = bytes((r, g, b, 255))
            i += 4
    layer = Image.frombytes("RGBA", (width, height), bytes(buf))
    return layer.resize(art.image.size, Image.Resampling.NEAREST)


def _tick_ring_mask(art: Art) -> Image.Image:
    """The 120-tick ring of .disk:before, masked to 60-69% of farthest corner."""
    size = art.image.size
    n = 512
    profile = Image.new("L", (n, n))
    pixels = profile.load()
    # The CSS pseudo-element box is 533x533 (455 + 2 * 40 inset minus its border).
    box_half = 533 / 2
    aw, ah = art.width, art.height

    for y in range(n):
        ny = ((y + 0.5) / n * ah - ah / 2) / box_half
        for x in range(n):
            nx = ((x + 0.5) / n * aw - aw / 2) / box_half
            d = math.hypot(nx, ny) / math.sqrt(2)
            if d <= 0.60 or d >= 0.69:
                value = 0
            elif d < 0.61:
                value = (d - 0.60) / 0.01
            elif d <= 0.68:
                value = 1
            else:
                value = (0.69 - d) / 0.01
            pixels[x, y] = round(255 * value)
    ring = profile.resize(size, Image.Resampling.LANCZOS)

    ticks = Image.new("L", size)
    draw = ImageDraw.Draw(ticks)
    cx = (DISK_CENTRE[0] - art.left) * SUPERSAMPLE
    cy = (DISK_CENTRE[1] - art.top) * SUPERSAMPLE
    r = 265 * SUPERSAMPLE
    for i in range(120):
        start = i * 3 - 90
        draw.pieslice([cx - r, cy - r, cx + r, cy + r], start, start + 0.45, fill=255)
    return ImageChops.multiply(ticks, ring)


def disk() -> Image.Image:
    """The record disk with its ring of ticks behind the tilted jacket."""
    art = Art(DISK_CENTRE[0] - DISK_SIZE // 2, DISK_CENTRE[1] - DISK_SIZE // 2,
              DISK_SIZE, DISK_SIZE)
    cx, cy = DISK_CENTRE
    body = art.rounded(cx - 227.5, cy - 227.5, 455, 455, 227.5)
    art.add(box_shadow(body, "#2967ff6e", sigma=10))

    rings = _radial_rings(art, DISK_CENTRE, 227.5, 5, "#11152c", "#0c2349")
    rings.putalpha(ImageChops.multiply(rings.getchannel("A"), body))
    art.add(rings)

    inner = art.rounded(cx - 226.5, cy - 226.5, 453, 453, 226.5)
    art.add(inset_shadow(inner, "#2184fb7a", sigma=16.5))
    art.paint("#26ecff8a", ImageChops.subtract(body, inner))
    art.paint("#61f7ff91", _tick_ring_mask(art))
    return art.finish()


# --- jacket frame ----------------------------------------------------------

# The 380x380 jacket is centred on (300, 320). This canvas leaves room for the
# 6 px outer rings and the 40 px blur glow after the -6 degree tilt.
JACKET_FRAME_ORIGIN = (10, 30)
JACKET_FRAME_SIZE = 580
JACKET_BOX = (110, 130, 380, 380)
JACKET_INNER = (117, 137, 366, 366)


def jacket_frame() -> Image.Image:
    """The tilted frame and glow drawn over the jacket; open for the 366 px picture."""
    art = Art(JACKET_FRAME_ORIGIN[0], JACKET_FRAME_ORIGIN[1],
              JACKET_FRAME_SIZE, JACKET_FRAME_SIZE)
    x, y, w, h = JACKET_BOX
    outer = art.rect(x, y, w, h)
    layer = art.layer()
    layer.alpha_composite(box_shadow(outer, "#51dbff9c", sigma=20))
    for spread, color in ((6, "#7095ea"), (4, "#151440")):
        ring = ImageChops.subtract(
            art.rect(x - spread, y - spread, w + 2 * spread, h + 2 * spread), outer)
        art.paint(color, ring, layer)
    ix, iy, iw, ih = x + 3, y + 3, w - 6, h - 6
    border = ImageChops.subtract(art.rect(x, y, w, h), art.rect(ix, iy, iw, ih))
    art.paint("#82f4ff", border, layer)
    padding = ImageChops.subtract(art.rect(ix, iy, iw, ih),
                                  art.rect(JACKET_INNER[0], JACKET_INNER[1],
                                           JACKET_INNER[2], JACKET_INNER[3]))
    art.paint("#030829", padding, layer)
    art.add(rotate(art, layer, -6, (300, 320)))
    return art.finish()


# --- difficulty badge ------------------------------------------------------

# The 214x42 badge box is skewed -10 degrees about its centre. The texture adds
# 32 px of glow margin on every side.
CHIP_BOX = (214, 42)
CHIP_MARGIN = 32
CHIP_SIZE = (CHIP_BOX[0] + 2 * CHIP_MARGIN, CHIP_BOX[1] + 2 * CHIP_MARGIN)


def _chip_art() -> Tuple[Art, Tuple[int, int, int, int]]:
    art = Art(0, 0, CHIP_SIZE[0], CHIP_SIZE[1])
    box = (CHIP_MARGIN, CHIP_MARGIN, CHIP_BOX[0], CHIP_BOX[1])
    return art, box


def chip() -> Image.Image:
    """White badge silhouette + glow, tinted with the tier colour by the game."""
    art, (bx, by, bw, bh) = _chip_art()
    shape = art.rect(bx, by, bw, bh)
    layer = art.layer()
    layer.alpha_composite(box_shadow(shape, "#ffffff6e", sigma=8.5))
    art.paint("white", shape, layer)
    art.add(skew(art, layer, -10, by + bh / 2))
    return art.finish()


def chip_shade() -> Image.Image:
    """The badge's gradient shade, 1 px border and white edge, drawn untinted on top."""
    art, (bx, by, bw, bh) = _chip_art()
    inner = (bx + 1, by + 1, bw - 2, bh - 2)
    layer = art.layer()
    shade = art.gradient(inner, 135, [(0, "#1c124400"), (1, "#1c12447a")])
    art.paint(shade, art.rect(*inner), layer)
    border = ImageChops.subtract(art.rect(bx, by, bw, bh), art.rect(*inner))
    art.paint("#ffffff80", border, layer)
    art.add(skew(art, layer, -10, by + bh / 2))
    return art.finish()


# --- progress bar ----------------------------------------------------------

# Unskewed pieces: the game draws them in pre-skew coordinates under one SpriteBatch
# transform, skewX(-16deg) about screen (640, 660)= the track's middle row. The
# gradient and stripes then scale/clip horizontally while keeping the same shear.
TRACK_BOX = (68, 652, 1144, 16)

FILL_ORIGIN = (40, 630)
FILL_SIZE = (1200, 60)
FILL_BOX = (71, 655, 1138, 10)

STRIPES_BOX = (71, 655, 1138, 10)


def progress_track() -> Image.Image:
    """The unskewed empty progress bar: 1144x16 body with its 1 px border."""
    x, y, w, h = TRACK_BOX
    art = Art(x, y, w, h)
    layer = art.layer()
    art.paint("#172357", art.rect(x, y, w, h), layer)
    border = ImageChops.subtract(art.rect(x, y, w, h), art.rect(x + 1, y + 1, w - 2, h - 2))
    art.paint("#3d5598", border, layer)
    art.add(layer)
    return art.finish()


def progress_fill() -> Image.Image:
    """The unskewed full-width progress gradient with its glow, without stripes.

    Its content box is 1138x10 at local (31, 25) inside a 1200x60 transparent glow
    margin. Scale it horizontally by the filled share (keeping the content left edge
    at screen x=71) and draw it under the shared skew matrix.
    """
    art = Art(FILL_ORIGIN[0], FILL_ORIGIN[1], FILL_SIZE[0], FILL_SIZE[1])
    x, y, w, h = FILL_BOX
    shape = art.rect(x, y, w, h)
    layer = art.layer()
    layer.alpha_composite(box_shadow(shape, "#00eeff75", sigma=6))
    base = art.gradient((x, y, w, h), 90, [
        (0, "#6051ff"), (.5, "#13afff"), (.91, "#45fffa"), (1, "white"),
    ])
    art.paint(base, shape, layer)
    art.add(layer)
    return art.finish()


def progress_stripes() -> Image.Image:
    """The unskewed 12 px stripe overlay: 10 px transparent, 2 px #050c48bf.

    Draw it at pre-skew (71, 655) with a source width equal to the current fill
    width (clipped from the left) under the shared skew matrix. Drawn on the
    exact pixel grid so every period starts at x = 10 + 12k with no resampling.
    """
    width, height = 1138, 10
    image = Image.new("RGBA", (width, height))
    pixels = image.load()
    for x in range(width):
        if x % 12 in (10, 11):
            for y in range(height):
                pixels[x, y] = (0x05, 0x0c, 0x48, 0xbf)
    return image


# --- registry --------------------------------------------------------------

def pieces() -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every loading screen asset."""
    builders = [
        ("split.png", split),
        ("disk.png", disk),
        ("jacket_frame.png", jacket_frame),
        ("chip.png", chip),
        ("chip_shade.png", chip_shade),
        ("progress_track.png", progress_track),
        ("progress_fill.png", progress_fill),
        ("progress_stripes.png", progress_stripes),
    ]
    return [("Graphics/6_neon_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None]) -> None:
    for rel, builder in pieces():
        put(rel, builder())
