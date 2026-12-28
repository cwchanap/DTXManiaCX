#!/usr/bin/env python3
"""Shared drawing primitives for the CX Neon code-drawn art modules."""
from __future__ import annotations

import math
import os
from typing import Callable, List, Sequence, Tuple

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

WORDMARK_FONT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content", "Kanit-Black.ttf")
CAPTION_FONT = os.path.join(HERE, "fonts", "Orbitron.ttf")
# The painted rank badges, one rank-<rank>.png each.
RANK_DIR = os.path.join(HERE, "source", "neon_ranks")
RANKS = ("ss", "s", "a", "b", "c", "d", "e")

SUPERSAMPLE = 4
# Units per em of both header fonts. FreeType releases hint smaller text differently
# (Pillow 11 against 13 moves it by 2 px); at this size there is nothing to round.
EM = 1000


Color = Tuple[int, int, int, int]
Stops = Sequence[Tuple[float, object]]
Point = Tuple[float, float]


# --- colour ---------------------------------------------------------------

def rgba(spec) -> Color:
    """CSS hex colour, "transparent", "white" or an RGBA tuple."""
    if isinstance(spec, tuple):
        return spec
    if spec == "transparent":
        return (0, 0, 0, 0)
    if spec == "white":
        return (255, 255, 255, 255)
    digits = spec[1:]
    if len(digits) in (3, 4):
        digits = "".join(c * 2 for c in digits)
    if len(digits) == 6:
        digits += "ff"
    return tuple(int(digits[i:i + 2], 16) for i in (0, 2, 4, 6))


def mix(first, percent: float, second="transparent") -> Color:
    """CSS color-mix(in srgb, first percent%, second)."""
    a, b, p = rgba(first), rgba(second), percent / 100.0
    alpha = a[3] * p + b[3] * (1 - p)
    if alpha <= 0:
        return (0, 0, 0, 0)
    return tuple(round((a[i] * a[3] * p + b[i] * b[3] * (1 - p)) / alpha)
                 for i in range(3)) + (round(alpha),)


def color_at(stops: Stops, t: float) -> Color:
    """Colour at t along a gradient, interpolated premultiplied as CSS does."""
    if t <= stops[0][0]:
        return rgba(stops[0][1])
    for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
        if t < p1:
            return mix(rgba(c1), 100.0 * (t - p0) / (p1 - p0), rgba(c0))
    return rgba(stops[-1][1])


# --- layers ---------------------------------------------------------------

class Art:
    """One art file whose top-left pixel sits at (left, top)."""

    def __init__(self, left: float, top: float, width: int, height: int):
        self.left, self.top = left, top
        self.width, self.height = width, height
        self.image = self.layer()

    def layer(self) -> Image.Image:
        return Image.new("RGBA", (self.width * SUPERSAMPLE, self.height * SUPERSAMPLE))

    def point(self, x: float, y: float) -> Point:
        return ((x - self.left) * SUPERSAMPLE, (y - self.top) * SUPERSAMPLE)

    def mask(self) -> Image.Image:
        return Image.new("L", self.image.size)

    def polygon(self, points: Sequence[Point]) -> Image.Image:
        width, height = self.image.size
        wide = Image.new("L", (width + 1, height + 1))
        ImageDraw.Draw(wide).polygon(
            [(round(x), round(y)) for x, y in (self.point(*p) for p in points)], fill=255)
        # Pillow fills the far edge too: trim it by overlapping a shifted copy.
        return ImageChops.darker(wide.crop((0, 0, width, height)),
                                 wide.crop((1, 1, width + 1, height + 1)))

    def rect(self, x: float, y: float, w: float, h: float) -> Image.Image:
        return self.rounded(x, y, w, h, 0)

    def rounded(self, x: float, y: float, w: float, h: float, radius: float) -> Image.Image:
        mask = self.mask()
        x0, y0 = self.point(x, y)
        x1, y1 = self.point(x + w, y + h)
        ImageDraw.Draw(mask).rounded_rectangle(
            [round(x0), round(y0), round(x1) - 1, round(y1) - 1],
            radius=radius * SUPERSAMPLE, fill=255)
        return mask

    def ring(self, x: float, y: float, w: float, h: float, radius: float, stroke: float):
        """A border of the given width inside a rounded rectangle."""
        return ImageChops.subtract(
            self.rounded(x, y, w, h, radius),
            self.rounded(x + stroke, y + stroke, w - 2 * stroke, h - 2 * stroke,
                         max(0, radius - stroke)))

    def gradient(self, box, angle: float, stops: Stops) -> Image.Image:
        """CSS linear-gradient(angle, stops) over box = (x, y, width, height)."""
        x, y, w, h = box
        dx, dy = math.sin(math.radians(angle)), -math.cos(math.radians(angle))
        length = abs(w * dx) + abs(h * dy)
        steps = 1024
        # A lookup strip covering t = -2..3, sampled along the gradient line.
        strip = Image.new("RGBa", (5 * steps, 1))
        strip.putdata([_premultiplied(color_at(stops, -2 + (i + 0.5) / steps))
                       for i in range(5 * steps)])
        scale = steps / length / SUPERSAMPLE
        offset = steps * (2.5 + ((self.left - x - w / 2) * dx
                                 + (self.top - y - h / 2) * dy) / length)
        return strip.transform(
            self.image.size, Image.Transform.AFFINE,
            (dx * scale, dy * scale, offset, 0, 0, 0.5),
            resample=Image.Resampling.NEAREST).convert("RGBA")

    def stripes(self, box, angle: float, bands) -> Image.Image:
        """CSS repeating-linear-gradient from (colour, width in px) bands."""
        _, _, w, h = box
        length = (abs(w * math.sin(math.radians(angle)))
                  + abs(h * math.cos(math.radians(angle))))
        stops: List[Tuple[float, object]] = []
        at = 0.0
        while at < length:
            for color, width in bands:
                stops += [(at / length, color), ((at + width) / length, color)]
                at += width
        return self.gradient(box, angle, stops)

    def paint(self, fill, mask: Image.Image, onto: Image.Image = None) -> None:
        """Composites a colour or layer through a mask onto the art or a layer."""
        layer = fill.copy() if isinstance(fill, Image.Image) else Image.new(
            "RGBA", mask.size, rgba(fill))
        layer.putalpha(ImageChops.multiply(layer.getchannel("A"), mask))
        (self.image if onto is None else onto).alpha_composite(layer)

    def add(self, layer: Image.Image) -> None:
        self.image.alpha_composite(layer)

    def finish(self) -> Image.Image:
        return self.image.convert("RGBa").reduce(SUPERSAMPLE).convert("RGBA")


def _premultiplied(color: Color) -> Color:
    r, g, b, a = color
    return (round(r * a / 255), round(g * a / 255), round(b * a / 255), a)


def _shift(mask: Image.Image, dx: float, dy: float, outside: int = 0) -> Image.Image:
    shifted = Image.new("L", mask.size, outside)
    shifted.paste(mask, (round(dx * SUPERSAMPLE), round(dy * SUPERSAMPLE)))
    return shifted


def _blur(mask: Image.Image, sigma: float) -> Image.Image:
    return mask.filter(ImageFilter.GaussianBlur(sigma * SUPERSAMPLE)) if sigma else mask


def _tinted(alpha: Image.Image, color) -> Image.Image:
    r, g, b, a = rgba(color)
    layer = Image.new("RGBA", alpha.size, (r, g, b, 0))
    layer.putalpha(alpha.point([round(v * a / 255) for v in range(256)]))
    return layer


def box_shadow(mask, color, sigma: float = 0, dy: float = 0) -> Image.Image:
    """CSS box-shadow of the mask's shape: visible outside the shape only.
    sigma is half the CSS blur radius."""
    alpha = _blur(_shift(mask, 0, dy), sigma)
    return _tinted(ImageChops.multiply(alpha, ImageChops.invert(mask)), color)


def inset_shadow(mask, color, sigma: float = 0, dy: float = 0) -> Image.Image:
    """CSS inset box-shadow inside the mask's shape."""
    pad = int(3 * sigma * SUPERSAMPLE) + 4 * SUPERSAMPLE
    outside = Image.new("L", (mask.width + 2 * pad, mask.height + 2 * pad), 255)
    outside.paste(ImageChops.invert(mask), (pad, pad))
    alpha = _blur(_shift(outside, 0, dy, outside=255), sigma)
    alpha = alpha.crop((pad, pad, pad + mask.width, pad + mask.height))
    return _tinted(ImageChops.multiply(alpha, mask), color)


def cast_shadow(layer, color, sigma: float = 0, dx: float = 0, dy: float = 0) -> Image.Image:
    """The shadow that layer's shape throws, without the shape itself."""
    return _tinted(_blur(_shift(layer.getchannel("A"), dx, dy), sigma), color)


def drop_shadow(layer, color, sigma: float = 0, dx: float = 0, dy: float = 0) -> Image.Image:
    """CSS filter: drop-shadow() over everything drawn in layer. sigma is the
    CSS blur value itself (unlike box-shadow)."""
    shadow = cast_shadow(layer, color, sigma=sigma, dx=dx, dy=dy)
    shadow.alpha_composite(layer)
    return shadow


def skew(art: Art, layer: Image.Image, degrees: float, centre_y: float) -> Image.Image:
    """CSS skewX(degrees) about the horizontal line through centre_y."""
    t = math.tan(math.radians(degrees))
    cy = (centre_y - art.top) * SUPERSAMPLE
    return layer.convert("RGBa").transform(
        layer.size, Image.Transform.AFFINE, (1, -t, t * cy, 0, 1, 0),
        resample=Image.Resampling.BILINEAR).convert("RGBA")


def rotate(art: Art, layer: Image.Image, degrees: float, centre: Point) -> Image.Image:
    """CSS rotate(degrees): positive is clockwise."""
    return layer.convert("RGBa").rotate(
        -degrees, resample=Image.Resampling.BILINEAR, center=art.point(*centre)).convert("RGBA")


def stroke(art: Art, layer: Image.Image, points: Sequence[Point], width: float, color,
           round_caps: bool = True) -> None:
    draw = ImageDraw.Draw(layer)
    path = [art.point(*p) for p in points]
    px = width * SUPERSAMPLE
    draw.line(path, fill=rgba(color), width=round(px), joint="curve")
    if round_caps:
        for x, y in (path[0], path[-1]):
            draw.ellipse([x - px / 2, y - px / 2, x + px / 2, y + px / 2], fill=rgba(color))


def chamfered(x: float, y: float, w: float, h: float, top_left: float,
              bottom_right: float) -> List[Point]:
    """The mockup's clip-path: top-left and bottom-right corners cut off."""
    return [(x + top_left, y), (x + w, y), (x + w, y + h - bottom_right),
            (x + w - bottom_right, y + h), (x, y + h), (x, y + top_left)]


def slanted_bar(x: float, y: float, w: float, h: float, degrees: float) -> List[Point]:
    """A thin vertical divider under CSS skewX(-degrees) about its own centre."""
    lean = math.tan(math.radians(degrees)) * h / 2
    return [(x + lean, y), (x + w + lean, y), (x + w - lean, y + h), (x - lean, y + h)]


def text_mask(art: Art, text: str, font, size: float, x: float, baseline: float,
              tracking: float, kern: dict = None) -> Image.Image:
    """Text of a CSS font size from x on the baseline; font comes from _font.
    kern maps a pair of letters to its adjustment in 1/EM, which the basic
    layout does not apply."""
    scale = size * SUPERSAMPLE / EM
    advances = [font.getlength(char) + tracking * EM / size for char in text]
    if kern:
        for i in range(len(text) - 1):
            advances[i] += kern.get(text[i:i + 2], 0)
    line = Image.new("L", (math.ceil(sum(advances)) + 2 * EM, 2 * EM))
    draw = ImageDraw.Draw(line)
    pen, line_baseline = EM, 1.5 * EM
    for char, advance in zip(text, advances):
        draw.text((pen, line_baseline), char, font=font, fill=255, anchor="ls")
        pen += advance
    small = line.resize((round(line.width * scale), round(line.height * scale)),
                        Image.Resampling.LANCZOS)
    left, bottom = art.point(x, baseline)
    mask = art.mask()
    mask.paste(small, (round(left - EM * scale), round(bottom - line_baseline * scale)))
    return mask


def outline(mask: Image.Image, width: float) -> Image.Image:
    """CSS -webkit-text-stroke: a band of that width astride the glyph's edge."""
    size = 2 * round(width / 2 * SUPERSAMPLE) + 1
    return ImageChops.subtract(mask.filter(ImageFilter.MaxFilter(size)),
                               mask.filter(ImageFilter.MinFilter(size)))


def _font(path: str, variation: str = None):
    # Basic layout keeps the output the same with or without libraqm.
    font = ImageFont.truetype(path, EM, layout_engine=ImageFont.Layout.BASIC)
    if variation:
        font.set_variation_by_name(variation)
    return font


# --- pieces shared by the startup and loading art ---------------------------

def tick_ring(art: Art, box: float) -> Image.Image:
    """The mockup's ring of 120 ticks about the middle of a square art. box is the side
    of the CSS pseudo-element, which is masked to 60-69% of its farthest corner."""
    size = art.image.size
    n = 512
    profile = Image.new("L", (n, n))
    pixels = profile.load()
    box_half = box / 2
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
    cx, cy = aw / 2 * SUPERSAMPLE, ah / 2 * SUPERSAMPLE
    r = 265 / 533 * box * SUPERSAMPLE
    for i in range(120):
        start = i * 3 - 90
        draw.pieslice([cx - r, cy - r, cx + r, cy + r], start, start + 0.45, fill=255)
    return ImageChops.multiply(ticks, ring)


# --- pieces shared by the header and footer art ----------------------------

# The pads footer: its dark bar (at 108deg) and the light strike panel (at 112deg).
FOOTER_BAR = [(0, "#151f52"), (.52, "#060c26"), (1, "#14154a")]
FOOTER_STRIKE = [
    (0, "#5fabff"), (.10, "#5fabff"), (.102, "#e2ffff"), (.23, "#61f6ff"), (.82, "#0bd6ff"),
    (.823, "#0096eb"), (.85, "#0096eb"), (.854, "#31ecff"), (.87, "#31ecff"),
    (.874, "#00aeff")]


def neon_line(art: Art, y: float) -> None:
    """The 2 px cyan-to-magenta rule under the header and over the footers."""
    box = (0, y, 1280, 2)
    mask = art.rect(*box)
    art.add(box_shadow(mask, "#3a84ff99", sigma=4.5))
    art.paint(art.gradient(box, 90, [
        (0, "#03dafb"), (.27, "#79faff"), (.32, "#217ef1"), (.64, "#5431c9"),
        (.94, "#fe8fff"), (1, "#251e78")]), mask)


def pad_cap(art: Art, x: float, color: Color, on_strike: bool) -> None:
    """The slanted key behind a footer pad picture (.cap:before)."""
    box = (x, 665, 57, 45)
    shape = art.rounded(*box, 7)
    cap = art.layer()
    if on_strike:
        cap.alpha_composite(box_shadow(shape, "#d5fcff", dy=1))
        fill = art.gradient(box, 150, [(0, mix(color, 33, "#10183b")), (1, "#080f2e")])
        edge, shade = "#082354", mix(color, 55, "#091a39")
    else:
        cap.alpha_composite(box_shadow(shape, mix(color, 24), sigma=5))
        fill = art.gradient(box, 150, [(0, mix(color, 32, "#10173d")), (.83, "#060a24")])
        edge, shade = mix(color, 67, "#ced9ff"), mix(color, 53, "#14244a")
    art.paint(fill, shape, cap)
    cap.alpha_composite(inset_shadow(art.rounded(x + 1, 666, 55, 43, 6), shade, dy=-3))
    art.paint(edge, art.ring(*box, 7, 1), cap)
    art.add(skew(art, cap, -10, 687.5))


def header(first, second, divider_x: float, wordmark, divider_color: str,
           name_color: str, kern: dict = None) -> Image.Image:
    """The top bar of a neon screen: two words as (text, left edge), then
    "| DTXManiaCX". The wordmark is (x of DTXMania, x of CX, size, baseline,
    tracking)."""
    art = Art(0, 0, 1280, 112)
    box = (0, 0, 1280, 74)
    bar = art.rect(*box)
    art.add(box_shadow(bar, "#01022499", sigma=15, dy=5))
    art.paint(art.gradient(box, 98, [(0, "#0a2656fa"), (.44, "#0a0b2ee0"), (1, "#161049f0")]),
              bar)
    art.paint(art.stripes((0, 0, 82, 74), 115,
                          [("#62fcff", 8), ("#21c3ff", 6), ("transparent", 5)]),
              art.polygon([(0, 0), (82, 0), (82 * .57, 74), (0, 74)]))

    # The two words, placed from the mockup's glyph boxes.
    font = _font(WORDMARK_FONT)
    top, height, baseline = 16.1, 41.8, 52.1
    words = art.layer()
    (first_text, first_x), (second_text, second_x) = first, second
    art.paint(art.gradient((first_x - 2, top, 119.5, height), 180, [
        (.2, "white"), (.48, "#e1f2ff"), (.52, "#96bdff"), (.8, "white")]),
        text_mask(art, first_text, font, 44, first_x, baseline, -.25, kern), words)
    art.paint(art.gradient((second_x - 2, top, 152, height), 178, [
        (.05, "white"), (.38, "#69ffff"), (.52, "#17f5ff"), (.55, "#06adff"), (.78, "#57efff")]),
        text_mask(art, second_text, font, 44, second_x, baseline, -.25, kern), words)
    words = drop_shadow(words, "#132560", dy=2)
    words = drop_shadow(words, "#1d91ff", dx=-1, dy=2)
    words = drop_shadow(words, "#010335", sigma=2, dy=4)
    art.add(skew(art, words, -14, 37))

    # "| DTXManiaCX"
    mode = art.layer()
    art.paint(divider_color, art.rect(divider_x, 27.5, 2, 19), mode)
    font = _font(CAPTION_FONT, "Black")
    name_x, cx_x, size, baseline, tracking = wordmark
    name = text_mask(art, "DTXMania", font, size, name_x, baseline, tracking)
    art.paint(name_color, name, mode)
    art.paint("#59f9ff", text_mask(art, "CX", font, size, cx_x, baseline, tracking), mode)
    art.add(skew(art, mode, -12, 37))

    neon_line(art, 72)
    return art.finish()


# --- rank badges -----------------------------------------------------------

def fit_badge(source: Image.Image, box: int = 96) -> Image.Image:
    """Scales a painted badge to fit a transparent box, centred. Premultiplied
    so that transparent pixels' colour cannot fringe the edge."""
    image = source.convert("RGBA")
    scale = box / max(image.size)
    size = (round(image.width * scale), round(image.height * scale))
    small = image.convert("RGBa").resize(size, Image.Resampling.LANCZOS).convert("RGBA")
    fitted = Image.new("RGBA", (box, box))
    fitted.paste(small, ((box - size[0]) // 2, (box - size[1]) // 2))
    return fitted
