#!/usr/bin/env python3
"""CX Neon song select art (HPA-1107), drawn from the approved mockup's CSS.

Coordinates are game pixels on the 1280x720 screen unless a piece says it is
local (rows, cards and tabs are reused at several positions). Every piece is
drawn at SUPERSAMPLE times its size and averaged down. Only what stays the same
whatever the data is drawn here; song text, jackets, bars, icons and pad pictures
are drawn by the game. generate_source.py calls build().
"""
from __future__ import annotations

import math
import os
from typing import Callable, List, Sequence, Tuple

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
WORDMARK_FONT = os.path.join(REPO_ROOT, "DTXMania.Game", "Content", "Kanit-Black.ttf")
CAPTION_FONT = os.path.join(HERE, "fonts", "Orbitron.ttf")
RANK_DIR = os.path.join(HERE, "source", "neon_ranks")

SUPERSAMPLE = 4
# Units per em of both header fonts. FreeType releases hint smaller text differently
# (Pillow 11 against 13 moves it by 2 px); at this size there is nothing to round.
EM = 1000
RANKS = ("ss", "s", "a", "b", "c", "d", "e")
TIERS = (
    ("basic", "#38b4ff"),
    ("advanced", "#ffcc36"),
    ("extreme", "#ff3f55"),
    ("master", "#cf65ff"),
    ("encore", "#4effc3"),
)
# Drum footer pad caps: left edge, lane (an index into generate_source.LANE_COLORS)
# and whether the cap sits on the strike panel.
FOOTER_CAPS = (
    (23, 0, False),    # left cymbal
    (151, 4, False),   # high tom
    (271, 6, False),   # low tom
    (393, 1, False),   # hi-hat
    (543, 7, False),   # floor tom
    (679, 7, False),   # floor tom, twice
    (831, 5, False),   # bass drum
    (1044, 8, True),   # right cymbal
    (1121, 9, True),   # ride
)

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


def drop_shadow(layer, color, sigma: float = 0, dx: float = 0, dy: float = 0) -> Image.Image:
    """CSS filter: drop-shadow() over everything drawn in layer. sigma is the
    CSS blur value itself (unlike box-shadow)."""
    shadow = _tinted(_blur(_shift(layer.getchannel("A"), dx, dy), sigma), color)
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
              tracking: float) -> Image.Image:
    """Text of a CSS font size from x on the baseline; font comes from _font."""
    scale = size * SUPERSAMPLE / EM
    advances = [font.getlength(char) + tracking * EM / size for char in text]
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


def _font(path: str, variation: str = None):
    # Basic layout keeps the output the same with or without libraqm.
    font = ImageFont.truetype(path, EM, layout_engine=ImageFont.Layout.BASIC)
    if variation:
        font.set_variation_by_name(variation)
    return font


# --- background (port of the mockup's canvas) ------------------------------

class _SpaceCanvas:
    """The mockup's 2560x1440 canvas, composited with 'lighter' (additive)."""

    SCALE = 2

    def __init__(self):
        self.image = Image.new("RGB", (1280 * self.SCALE, 720 * self.SCALE), "#03061d")
        profile = Image.new("L", (256, 256))
        profile.putdata([
            round(255 * max(0.0, 1 - math.hypot(x - 127.5, y - 127.5) / 128))
            for y in range(256) for x in range(256)])
        self._radial = profile

    def _add(self, mask: Image.Image, left: int, top: int, color, opacity: float) -> None:
        patch = Image.merge("RGB", [
            mask.point([round(v * channel * opacity / 255) for v in range(256)])
            for channel in rgba(color)[:3]])
        box = (left, top, left + mask.width, top + mask.height)
        self.image.paste(ImageChops.add(self.image.crop(box), patch), box)

    def light(self, x, y, radius, color, opacity=1.0):
        size = max(1, round(2 * radius * self.SCALE))
        mask = self._radial.resize((size, size), Image.Resampling.BILINEAR)
        self._add(mask, round((x - radius) * self.SCALE), round((y - radius) * self.SCALE),
                  color, opacity)

    def polygon(self, points, color, opacity):
        s, aa = self.SCALE, 4
        xs = [p[0] * s for p in points]
        ys = [p[1] * s for p in points]
        left, top = max(0, math.floor(min(xs))), max(0, math.floor(min(ys)))
        right = min(self.image.width, math.ceil(max(xs)) + 1)
        bottom = min(self.image.height, math.ceil(max(ys)) + 1)
        if right <= left or bottom <= top:
            return
        mask = Image.new("L", ((right - left) * aa, (bottom - top) * aa))
        ImageDraw.Draw(mask).polygon(
            [((x - left) * aa - 0.5, (y - top) * aa - 0.5) for x, y in zip(xs, ys)], fill=255)
        self._add(mask.reduce(aa), left, top, color, opacity)

    def line(self, x0, y0, x1, y1, width, color, opacity):
        length = math.hypot(x1 - x0, y1 - y0)
        if length == 0:
            return
        nx = -(y1 - y0) / length * width / 2
        ny = (x1 - x0) / length * width / 2
        self.polygon([(x0 + nx, y0 + ny), (x1 + nx, y1 + ny),
                      (x1 - nx, y1 - ny), (x0 - nx, y0 - ny)], color, opacity)

    def speck(self, x, y, size, color, opacity):
        """fillRect of a tiny square, weighted by pixel coverage."""
        s = self.SCALE
        x0, y0, x1, y1 = x * s, y * s, (x + size) * s, (y + size) * s
        for py in range(math.floor(y0), math.ceil(y1)):
            for px in range(math.floor(x0), math.ceil(x1)):
                if not (0 <= px < self.image.width and 0 <= py < self.image.height):
                    continue
                cover = (min(px + 1, x1) - max(px, x0)) * (min(py + 1, y1) - max(py, y0))
                old = self.image.getpixel((px, py))
                self.image.putpixel((px, py), tuple(
                    min(255, round(o + c * opacity * cover))
                    for o, c in zip(old, rgba(color)[:3])))

    def mist(self, layers) -> None:
        """The #mist radial gradients, screen-blended over the canvas."""
        s = self.SCALE
        mist = Image.new("RGBA", self.image.size)
        for centre_x, centre_y, stop, color in reversed(layers):
            # CSS "ellipse" reaches the farthest corner.
            rx = max(centre_x, 1280 - centre_x) * math.sqrt(2) * stop
            ry = max(centre_y, 720 - centre_y) * math.sqrt(2) * stop
            mask = self._radial.resize((round(2 * rx * s), round(2 * ry * s)),
                                       Image.Resampling.BILINEAR)
            r, g, b, a = rgba(color)
            layer = Image.new("RGBA", mist.size, (r, g, b, 0))
            alpha = Image.new("L", mist.size)
            alpha.paste(mask.point([round(v * a / 255) for v in range(256)]),
                        (round((centre_x - rx) * s), round((centre_y - ry) * s)))
            layer.putalpha(alpha)
            mist.alpha_composite(layer)
        premultiplied = Image.merge("RGB", mist.convert("RGBa").split()[:3])
        self.image = ImageChops.screen(self.image, premultiplied)


def background() -> Image.Image:
    seed = 83634

    def rnd():
        nonlocal seed
        seed = seed * 16807 % 2147483647
        return seed / 2147483647

    canvas = _SpaceCanvas()
    for x, y, radius, color, opacity in (
            (96, 158, 410, "#0c458b", .7), (522, 124, 427, "#3b0c81", .55),
            (975, 258, 529, "#22279e", .44), (0, 600, 339, "#3c0099", .62),
            (1116, 636, 380, "#5d04bf", .48)):
        canvas.light(x, y, radius, color, opacity)
    for i in range(500):
        x = rnd() * 1280
        y = 457 - x * .24 + (rnd() - .5) * 120
        radius = rnd() ** 2 * 88 + 2
        canvas.light(x, y, radius, "#20057d" if i % 2 else "#580490", .015 + .06 * rnd())

    # Light streaks: one fan on the left, the same turned half a circle on the right.
    for flipped in (False, True):
        def turned(px, py):
            return (1280 - px, 720 - py) if flipped else (px, py)

        for i in range(75):
            x = rnd() * 600 - 200
            y = rnd() * 610
            length = rnd() ** 2 * 600
            width = rnd() ** 5 * 70 + .5
            color = ("#009deb", "#7b35ff", "#2245dc", "#c51cff")[i % 4]
            canvas.polygon(
                [turned(x - length, y + length * .46), turned(x, y),
                 turned(x - length * .65, y + length * .3 + width)],
                color, .02 + .11 * rnd())
            if i % 3 == 0:
                canvas.line(*turned(x, y), *turned(x - length, y + length * .46), 1, color,
                            .45 * rnd())
    for i in range(58):
        x = rnd() * 1380
        y = 365 + rnd() * 290
        dx = 130 * rnd()
        color = "#2b72ff" if i % 4 else "#fa38dc"
        width = rnd() * 2
        canvas.line(x, y, x + dx, y - dx * .46, width, color, .13 + rnd() * .32)
        canvas.light(x + dx, y - dx * .46, 5, color, .35)
    for i in range(2000):
        x = rnd() * 1280
        y = rnd() * 720
        size = rnd() ** 6 * 1.6 + .2
        opacity = rnd() * .85
        canvas.speck(x, y, size, ("#66baff", "#ff8afb", "#ffffff")[i % 3], opacity)
        if i % 75 == 0 and (x < 343 or x > 685):
            canvas.light(x, y, 12, "#428aff", .65)
            canvas.line(x - 6, y, x + 6, y, .6, "#e0fcff", .8)
            canvas.line(x, y - 4, x, y + 4, .6, "#e0fcff", .85)
    # Perspective stage floor.
    for i in range(-47, 48):
        canvas.line(512 + i * 16, 428, 512 + i * 115, 720, 1, "#404aff", .26)
    for i in range(18):
        y = 428 + i ** 2 * 1.5
        canvas.line(0, y, 1280, y, 1, "#6237fb", .27)

    canvas.mist([(.16 * 1280, .27 * 720, .19, "#00ccff44"),
                 (.73 * 1280, .49 * 720, .33, "#00ffff31")])
    return canvas.image.reduce(canvas.SCALE).convert("RGBA")


def song_plate() -> Image.Image:
    """The soft dark plate behind a song's title, facts and graph (#meta:before).
    Its own file: a row without them must not show it."""
    plate = Art(332, 87, 364, 283)
    box = (332, 87.5, 364, 282)
    fade = plate.gradient(box, 90, [(0, "transparent"), (.06, "white"), (.88, "white"),
                                    (1, "transparent")]).getchannel("A")
    plate.paint(plate.gradient(box, 100, [(0, "#050b2c84"), (1, "#06093596")]),
                ImageChops.multiply(plate.rect(*box), fade))
    return plate.finish()


# --- header and footers ----------------------------------------------------

def _neon_line(art: Art, y: float) -> None:
    """The 2 px cyan-to-magenta rule under the header and over the footers."""
    box = (0, y, 1280, 2)
    mask = art.rect(*box)
    art.add(box_shadow(mask, "#3a84ff99", sigma=4.5))
    art.paint(art.gradient(box, 90, [
        (0, "#03dafb"), (.27, "#79faff"), (.32, "#217ef1"), (.64, "#5431c9"),
        (.94, "#fe8fff"), (1, "#251e78")]), mask)


def header() -> Image.Image:
    art = Art(0, 0, 1280, 112)
    box = (0, 0, 1280, 74)
    bar = art.rect(*box)
    art.add(box_shadow(bar, "#01022499", sigma=15, dy=5))
    art.paint(art.gradient(box, 98, [(0, "#0a2656fa"), (.44, "#0a0b2ee0"), (1, "#161049f0")]),
              bar)
    art.paint(art.stripes((0, 0, 82, 74), 115,
                          [("#62fcff", 8), ("#21c3ff", 6), ("transparent", 5)]),
              art.polygon([(0, 0), (82, 0), (82 * .57, 74), (0, 74)]))

    # "SONG SELECT", placed from the mockup's glyph boxes.
    font = _font(WORDMARK_FONT)
    top, height, baseline = 16.1, 41.8, 52.1
    words = art.layer()
    art.paint(art.gradient((77, top, 119.5, height), 180, [
        (.2, "white"), (.48, "#e1f2ff"), (.52, "#96bdff"), (.8, "white")]),
        text_mask(art, "SONG", font, 44, 79, baseline, -.25), words)
    art.paint(art.gradient((205.5, top, 152, height), 178, [
        (.05, "white"), (.38, "#69ffff"), (.52, "#17f5ff"), (.55, "#06adff"), (.78, "#57efff")]),
        text_mask(art, "SELECT", font, 44, 207.5, baseline, -.25), words)
    words = drop_shadow(words, "#132560", dy=2)
    words = drop_shadow(words, "#1d91ff", dx=-1, dy=2)
    words = drop_shadow(words, "#010335", sigma=2, dy=4)
    art.add(skew(art, words, -14, 37))

    # "| DTXManiaCX"
    mode = art.layer()
    art.paint("#607cd4", art.rect(378.5, 27.5, 2, 19), mode)
    font = _font(CAPTION_FONT, "Black")
    name = text_mask(art, "DTXMania", font, 15, 399.5, 42.5, -.4)
    art.paint("#c9dbff", name, mode)
    art.paint("#59f9ff", text_mask(art, "CX", font, 15, 480.8, 42.5, -.4), mode)
    art.add(skew(art, mode, -12, 37))

    _neon_line(art, 72)
    return art.finish()


def _pad_cap(art: Art, x: float, color: Color, on_strike: bool) -> None:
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


def footer_pads(lane_colors: Sequence[Color]) -> Image.Image:
    art = Art(0, 645, 1280, 75)
    bar = (0, 655, 1280, 65)
    art.paint(art.gradient(bar, 108, [(0, "#151f52"), (.52, "#060c26"), (1, "#14154a")]),
              art.rect(*bar))
    _neon_line(art, 655)

    # The light strike panel that holds both ride pads and the confirm icon.
    art.paint(art.gradient((1005, 655, 275, 65), 112, [
        (0, "#5fabff"), (.10, "#5fabff"), (.102, "#e2ffff"), (.23, "#61f6ff"), (.82, "#0bd6ff"),
        (.823, "#0096eb"), (.85, "#0096eb"), (.854, "#31ecff"), (.87, "#31ecff"),
        (.874, "#00aeff")]),
        art.polygon([(1030, 655), (1280, 655), (1280, 720), (1005, 720)]))
    for x, lane, on_strike in FOOTER_CAPS:
        _pad_cap(art, x, lane_colors[lane], on_strike)

    for x in (137, 379, 528, 661, 816):
        art.paint("#42528c", art.polygon(slanted_bar(x, 674, 1, 27, 9)))
    art.paint("#165787", art.polygon(slanted_bar(1110, 674, 2, 28, 15)))
    art.paint("#16689175", art.rect(1191, 665, 1, 46))

    # Up and down chevrons next to the toms (ui_icons.png has none).
    for left, color, path in (
            (215.2, "#7cddff", ((5, 15), (12, 8), (19, 15))),
            (335.2, "#7ebeff", ((5, 9), (12, 16), (19, 9)))):
        chevron = art.layer()
        stroke(art, chevron, [(left + x * 1.25, 672.5 + y * 1.25) for x, y in path], 4.25, color)
        art.add(drop_shadow(chevron, "#1580fa98", sigma=5))
    return art.finish()


def _keycap(art: Art, x: float, y: float, w: float) -> None:
    shape = art.rounded(x, y, w, 26, 5)
    art.add(box_shadow(shape, "#294798", dy=2))
    art.paint(art.gradient((x, y, w, 26), 180, [(0, "#284680"), (1, "#142256")]), shape)
    art.paint("#719de2", art.ring(x, y, w, 26, 5, 1))


def footer_keys() -> Image.Image:
    art = Art(0, 651, 1280, 69)
    bar = (0, 661, 1280, 59)
    art.paint(art.gradient(bar, 95, [(0, "#0e1749"), (1, "#080b2aec")]), art.rect(*bar))
    _neon_line(art, 661)

    # The SELECT button: plate, ENTER key outline and arrow. The words are text.
    art.paint(art.gradient((1015, 661, 265, 59), 115, [
        (0, "#60a8ff"), (.13, "#60a8ff"), (.14, "#efffff"), (.27, "#56ffff"), (.78, "#19d1ff"),
        (.78, "#0ca7ff"), (.83, "#0ca7ff"), (.83, "#19ddff"), (.86, "#19ddff"),
        (.86, "#069afd"), (.88, "#069afd"), (.88, "#19ddff")]),
        art.polygon([(1042, 661), (1280, 661), (1280, 720), (1015, 720)]))
    art.paint("#0a3e68", art.ring(1056, 679, 58, 24, 5, 1))
    arrow = art.layer()
    stroke(art, arrow, [(1224 + x * 23 / 24, 679 + y * 23 / 24)
                        for x, y in ((9, 5), (16, 12), (9, 19))], 1.82, "#08103a")
    art.add(arrow)

    # The four arrow keys never move; TAB, B and search keys are placed by the game.
    for x, path in (
            (32, ((5, 15), (12, 8), (19, 15))), (68, ((5, 9), (12, 16), (19, 9))),
            (170, ((15, 5), (8, 12), (15, 19))), (206, ((9, 5), (16, 12), (9, 19)))):
        _keycap(art, x, 678, 30)
        glyph = art.layer()
        stroke(art, glyph, [(x + 7 + px * 2 / 3, 683 + py * 2 / 3) for px, py in path],
               1.3, "white")
        art.add(glyph)
    return art.finish()


def keycap() -> Image.Image:
    art = Art(0, 0, 27, 28)
    _keycap(art, 0, 0, 27)
    return art.finish()


def help_button(on: bool) -> Image.Image:
    """The round "?" button, without the "?"."""
    art = Art(0, 0, 50, 50)
    circle = art.rounded(10, 10, 30, 30, 15)
    art.add(box_shadow(circle, "#44adff44" if on else "#05c9ff32", sigma=5 if on else 6))
    if on:
        art.paint("#69ebff", circle)
    art.paint("#71d6ff" if on else "#70ccff", art.ring(10, 10, 30, 30, 15, 2))
    return art.finish()


def hint_switch(keys: bool) -> Image.Image:
    """The pads/keyboard pill with one side lit and the keyboard glyph. The
    drum picture on the left side is drawn by the game."""
    art = Art(564, 11, 135, 52)
    art.paint("#050d2b", art.rounded(570, 17, 123, 40, 20))
    art.paint("#354887", art.ring(570, 17, 123, 40, 20, 1))
    box = (633 if keys else 574, 21, 56, 32)
    button = art.rounded(*box, 16)
    art.add(box_shadow(button, "#0786ff61", sigma=4.5))
    art.paint(art.gradient(box, 135, [(0, "#1874c9"), (1, "#133e8b")]), button)
    art.paint("#68fbff", art.ring(*box, 16, 1))

    color = "white" if keys else "#bbceff"

    def at(x, y):  # the SVG's 30x20 view box inside its 27x22 element
        return (647.5 + x * .9, 28 + y * .9)

    art.paint(color, ImageChops.subtract(
        art.rounded(*at(.1, .1), 29.8 * .9, 19.8 * .9, 3.9 * .9),
        art.rounded(*at(1.9, 1.9), 26.2 * .9, 16.2 * .9, 2.1 * .9)))
    dashes = art.layer()
    for y in (6, 10):
        for x0, x1 in ((5, 7), (9, 11), (13, 15), (17, 19), (21, 24)):
            stroke(art, dashes, [at(x0, y), at(x1, y)], 1.62, color, round_caps=False)
    stroke(art, dashes, [at(8, 14), at(21, 14)], 1.62, color, round_caps=False)
    art.add(dashes)
    return art.finish()


def tab(active: bool) -> Image.Image:
    """One slanted tab slot, local to a slot 116 wide and 74 tall. Nothing is
    drawn where the header's rule runs (y 72-73), so it shows through."""
    art = Art(-16, 0, 148, 100 if active else 74)
    box = (0, 0, 116, 74)
    visible = art.rect(0, 0, 116, 72)
    slot = art.layer()
    art.paint("#171f4f50", visible, slot)
    if active:
        art.paint(art.gradient(box, 0, [(0, "#24eeff57"), (.7, "#1676ff22"),
                                        (1, "transparent")]), visible, slot)
        for color, sigma, dy in (("#09b5ff28", 14, -15), ("#48f9ff", 0, -4)):
            shade = inset_shadow(art.rect(*box), color, sigma=sigma, dy=dy)
            art.paint(shade, visible, slot)
    else:
        art.paint(art.gradient(box, 0, [(0, "#351b8052"), (1, "#0b17303d")]), visible, slot)
    for x in (0, 115):
        art.paint("#679bff35", art.rect(x, 0, 1, 72), slot)
    if active:
        glint = (29, 71, 58, 4)
        glow = art.layer()
        glow.alpha_composite(box_shadow(art.rect(*glint), "#26efff", sigma=10))
        art.paint(art.gradient(glint, 90, [(0, "transparent"), (.5, "white"),
                                           (1, "transparent")]), art.rect(*glint), glow)
        # The header's rule lies over the glint.
        glow.paste((0, 0, 0, 0), art.rect(-16, 72, 148, 2))
        slot.alpha_composite(glow)
    art.add(skew(art, slot, -14, 37))
    return art.finish()


# --- song rows -------------------------------------------------------------

def row() -> Image.Image:
    """An unselected song row, local. Only its middle may be stretched: the
    left end holds the jacket border, the right end the sheen and dark wedge."""
    art = Art(0, 0, 505, 65)
    art.paint(art.gradient((0, 0, 505, 65), 112, [(0, "#64acff"), (.39, "#37479b"),
                                                  (1, "#6564c1")]),
              art.polygon(chamfered(0, 0, 505, 65, 10, 12)))
    box = (1, 1, 503, 63)
    inner = art.polygon(chamfered(*box, 10, 12))
    art.paint(art.gradient(box, 105, [(0, "#233871"), (.48, "#101536"), (1, "#222354")]), inner)
    art.paint(art.gradient(box, 108, [
        (.73, "transparent"), (.732, "#869fff12"), (.78, "#92c5ff03"), (.782, "#869fff0c"),
        (.80, "#869fff0c"), (.803, "#080c3b66")]), inner)
    art.paint("#aac7ff88", art.ring(6, 5, 55, 55, 0, 1))
    return art.finish()


def row_selected() -> Image.Image:
    """The selected row with its arrow cursor, in screen position."""
    art = Art(659, 311, 610, 140)
    x, y, w, h = 705, 338, 537, 86
    plate = art.layer()
    art.paint(art.gradient((x, y, w, h), 120, [(0, "#a5ffff"), (.22, "white"), (.68, "#28dfff"),
                                               (1, "white")]),
              art.polygon(chamfered(x, y, w, h, 10, 12)), plate)
    box = (x + 3, y + 3, w - 6, h - 6)
    inner = art.polygon(chamfered(*box, 10, 12))
    art.paint(art.gradient(box, 156, [(0, "#10ccff"), (.42, "#edffff"), (.67, "#40f7ff"),
                                      (1, "#1ac7ff")]), inner, plate)
    art.paint(art.gradient(box, 110, [
        (.67, "#ffffff00"), (.672, "#fff4"), (.71, "#fff4"), (.712, "transparent"),
        (.80, "transparent"), (.802, "#040b34"), (1.02, "#003484")]), inner, plate)
    art.paint(art.stripes(box, 0, [("transparent", 2), ("#fff2", 1)]), inner, plate)
    art.paint(inset_shadow(art.rect(*box), "#00ceff", sigma=5), inner, plate)
    art.paint("#073682", art.ring(x + 10, y + 8, 70, 70, 0, 1), plate)

    cursor = art.layer()
    art.paint("white", art.polygon([(689, 364), (711, 381.5), (689, 399), (694.5, 381.5)]),
              cursor)
    plate.alpha_composite(drop_shadow(cursor, "#00beff", sigma=7))
    art.add(drop_shadow(plate, "#009bffbb", sigma=10))
    return art.finish()


# --- left side -------------------------------------------------------------

def jacket_ring() -> Image.Image:
    """The spinning-record ring behind the jacket (#turntable), held still."""
    art = Art(1, 46, 356, 356)
    centre = (179, 224)

    def disc(radius):
        return art.rounded(centre[0] - radius, centre[1] - radius, 2 * radius, 2 * radius,
                           radius)

    def band(inner, outer):
        return ImageChops.subtract(disc(outer), disc(inner))

    def conic(stops, radius):
        layer = art.layer()
        draw = ImageDraw.Draw(layer)
        cx, cy = art.point(*centre)
        r = (radius + 1) * SUPERSAMPLE
        for i in range(1440):
            start = i * .25 - 90
            draw.pieslice([cx - r, cy - r, cx + r, cy + r], start, start + .35,
                          fill=color_at(stops, (i + .5) / 1440))
        return layer

    art.add(box_shadow(disc(148), "#29cdff7a", sigma=12))
    colors = ("#02041e", "#372b81", "#030423", "#1e2671", "#060a29", "#352085", "#080920",
              "#04052c", "#3a327a", "#02041e")
    art.paint(conic([(i / 9, c) for i, c in enumerate(colors)], 148), disc(148))
    grooves = art.mask()
    for inner in range(3, 146, 4):
        grooves = ImageChops.lighter(grooves, band(inner, min(146, inner + 1)))
    art.paint("#8bd7ff22", grooves)
    art.paint("#4162eb", band(146, 148))

    ticks = art.mask()
    draw = ImageDraw.Draw(ticks)
    cx, cy = art.point(*centre)
    r = 155 * SUPERSAMPLE
    for i in range(120):
        draw.pieslice([cx - r, cy - r, cx + r, cy + r], i * 3 - 90, i * 3 - 90 + .46, fill=255)
    art.paint("#69edff", ImageChops.multiply(ticks, band(149, 154)))
    art.paint(conic([
        (.04, "transparent"), (.11, "#2deeff"), (.16, "#ffffff"), (.16, "transparent"),
        (.33, "transparent"), (.33, "#4958ff"), (.36, "#4958ff"), (.36, "transparent"),
        (.41, "transparent"), (.41, "#ff4edf"), (.56, "#ff4edf"), (.56, "transparent"),
        (.66, "transparent"), (.66, "#68dcff"), (.87, "#68dcff"), (.87, "transparent")], 158),
        band(155, 158))
    return art.finish()


def jacket_frame() -> Image.Image:
    """The tilted frame drawn over the jacket; its middle is transparent."""
    art = Art(-18, 35, 389, 389)
    box = (45, 98, 263, 263)
    outer = art.rect(*box)
    frame = art.layer()
    for color, sigma, dy in (("#131dc8", 19, 0), ("#48cfff99", 9, 0), ("#010521", 6, 6)):
        frame.alpha_composite(box_shadow(outer, color, sigma=sigma, dy=dy))
    art.paint(art.gradient(box, 120, [(.06, "#f9ffff"), (.34, "#45eaff"), (.62, "#275ce9"),
                                      (.85, "#fd95ff"), (1, "white")]),
              art.ring(*box, 0, 3), frame)
    art.paint("#0d1549", art.ring(48, 101, 257, 257, 0, 3), frame)

    corners = art.layer()
    for piece in ((39, 92, 48, 3), (39, 92, 3, 48), (266, 364, 48, 3), (311, 319, 3, 48)):
        art.paint("white", art.rect(*piece), corners)
    frame.alpha_composite(drop_shadow(corners, "#4bffff", sigma=6))
    art.add(rotate(art, frame, -5, (176.5, 229.5)))
    return art.finish()


def title_swoosh() -> Image.Image:
    """The gold brush stroke under the featured title, tilted with it. The game
    stretches it to the title's width."""
    art = Art(342, 135, 256, 24)
    left, top = 342.4, 140.3  # before the tilt: 255x12, centred at (469.9, 146.3)

    def at(x, y):
        return (left + x * 255 / 280, top + y * 12 / 18)

    def curve(start, control, end):
        return [tuple((1 - t) ** 2 * a + 2 * (1 - t) * t * b + t ** 2 * c
                      for a, b, c in zip(start, control, end))
                for t in (i / 32 for i in range(33))]

    outline = (curve((1, 12), (101, -2), (279, 4)) + [(257, 6), (268, 7)]
               + curve((268, 7), (128, 5), (60, 12)) + [(85, 12), (12, 18), (24, 14)])
    mark = art.layer()
    art.paint("#ffda6f", art.polygon([at(*p) for p in outline]), mark)
    art.paint("white", art.polygon([at(*p) for p in ((32, 11), (45, 8), (172, 5), (74, 9))]),
              mark)
    art.add(rotate(art, drop_shadow(mark, "#ff5118", dy=2), -2, (469.9, 146.3)))
    return art.finish()


def facts_plate() -> Image.Image:
    """The slanted band behind BPM, duration and notes, with its dividers."""
    art = Art(342, 188, 345, 58)
    box = (347, 189, 334, 56)
    plate = art.layer()
    art.paint(art.gradient(box, 100, [(0, "#152e72b5"), (1, "#0e14479e")]), art.rect(*box),
              plate)
    for y in (189, 244):
        art.paint("#4f7ff397", art.rect(347, y, 334, 1), plate)
    for x in (452, 556):
        art.paint("#4260a6", art.rect(x, 197, 1, 39), plate)
    art.add(skew(art, plate, -9, 217))
    return art.finish()


def divider() -> Image.Image:
    """The rule above the difficulty cards with its hatched end. The game may
    start it further right (to fit a caption) by narrowing the plain part."""
    art = Art(70, 382, 619, 27)
    rule = art.layer()
    line = (78, 394.5, 552, 2)
    mask = art.rect(*line)
    rule.alpha_composite(box_shadow(mask, "#0458ff", sigma=4))
    art.paint(art.gradient(line, 90, [(0, "#49d4ffbf"), (.7, "#4768ef80"), (1, "#a567ff80")]),
              mask, rule)
    hatch = (637, 390.5, 44, 10)
    art.paint(art.stripes(hatch, 110, [("#4b8cff", 5), ("transparent", 3)]), art.rect(*hatch),
              rule)
    art.add(skew(art, rule, -10, 395.5))
    return art.finish()


def _card_outline(x, y, w, h):
    return chamfered(x, y, w, h, 11, 13)


def card(color: str) -> Image.Image:
    """An unselected difficulty card, local to a card 150x114."""
    art = Art(-10, -4, 170, 124)
    w, h = 150, 114
    body = art.layer()
    art.paint(art.gradient((0, 0, w, h), 125, [(0, "white"), (.25, color), (.67, "#2c3263"),
                                               (1, color)]),
              art.polygon(_card_outline(0, 0, w, h)), body)
    box = (2, 2, w - 4, h - 4)
    inner = art.polygon(_card_outline(*box))
    art.paint(art.gradient(box, 0, [
        (.29, "#060d2c"), (.30, mix(color, 9, "#0c1542")), (.74, mix(color, 42, "#070e37")),
        (.75, "#0c1a40"), (1, "#081638")]), inner, body)
    art.paint(art.stripes(box, 122, [("#ffffff06", 2), ("transparent", 3)]), inner, body)
    art.paint(art.gradient(box, 140, [
        (.24, "#14154555"), (.243, "transparent"), (.53, "transparent"), (.532, "#041f501a"),
        (.60, "#041f501a"), (.605, "transparent")]), inner, body)
    art.add(skew(art, drop_shadow(body, "#030c26", sigma=1, dy=3), -6, h / 2))
    return art.finish()


def card_selected(color: str) -> Image.Image:
    """The selected difficulty card, local to a card 174x135."""
    art = Art(-24, -20, 222, 175)
    w, h = 174, 135
    body = art.layer()
    art.paint(art.gradient((0, 0, w, h), 120, [
        (0, color), (.20, "white"), (.46, "white"), (.65, color), (.94, "white")]),
        art.polygon(_card_outline(0, 0, w, h)), body)
    box = (3, 3, w - 6, h - 6)
    inner = art.polygon(_card_outline(*box))
    low = mix(color, 21, "#070620")
    art.paint(art.gradient(box, 0, [
        (.23, low), (.24, color), (.26, mix(color, 56, "#100628")), (.75, color),
        (.76, "#fffb"), (.77, color), (1, mix(color, 76, "white"))]), inner, body)
    art.paint(art.stripes(box, 122, [("#ffffff0a", 2), ("transparent", 4)]), inner, body)
    art.paint(art.gradient(box, 140, [
        (.24, "#fff2"), (.243, "transparent"), (.53, "transparent"), (.532, "#ffffff17"),
        (.60, "#ffffff17"), (.605, "transparent")]), inner, body)
    art.add(skew(art, drop_shadow(body, mix(color, 75), sigma=7), -6, h / 2))
    return art.finish()


def card_single() -> Image.Image:
    """The interior of a lone wide card (650x135). The game draws it over the
    tier's stretched selected card, which supplies the border and glow."""
    art = Art(-24, -20, 698, 175)
    box = (3, 3, 644, 129)
    body = art.layer()
    art.paint(art.gradient(box, 130, [
        (.24, "#0e2059"), (.242, "#2876d1"), (.26, "#2876d1"), (.262, "#0b427e"),
        (.80, "#0b1e49")]), art.polygon(_card_outline(*box)), body)
    art.add(skew(art, body, -6, 67.5))
    return art.finish()


def card_pointer() -> Image.Image:
    """The notched triangle above the selected card, local."""
    art = Art(0, 0, 52, 37)
    mark = art.layer()
    art.paint("white", art.polygon([(12, 12), (26, 15.1), (40, 12), (26, 25)]), mark)
    art.add(drop_shadow(mark, "#ffffff66", sigma=4))
    return art.finish()


def record() -> Image.Image:
    """The personal-best strip with its three dividers and hatched end."""
    art = Art(31, 567, 650, 79)
    box = (31, 567, 650, 79)
    strip = art.rect(*box)
    art.paint(art.gradient(box, 100, [(0, "#293b73"), (.24, "#0c1747"), (.78, "#07112fe6"),
                                      (1, "#2b215a")]), strip)
    art.paint("#6183db", art.rect(31, 567, 650, 1))
    art.paint("#5767c2", art.rect(31, 645, 650, 1))
    for x in (294, 440, 564):
        art.paint("#334679", art.rect(x, 587, 1, 39))
    hatch = (664, 567, 17, 79)
    art.paint(art.stripes(hatch, 126, [("transparent", 6), ("#758af186", 4)]), art.rect(*hatch))
    return art.finish()


def rank_empty() -> Image.Image:
    """The ring shown where a chart has no rank, in a 96x96 badge box."""
    art = Art(0, 0, 96, 96)
    art.paint("#5a6fa8", art.ring(22, 22, 52, 52, 26, 5))
    return art.finish()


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


def rank_badge(rank: str) -> Image.Image:
    with Image.open(os.path.join(RANK_DIR, "rank-%s.png" % rank)) as source:
        return fit_badge(source)


# --- registry --------------------------------------------------------------

def pieces(lane_colors: Sequence[Color]) -> List[Tuple[str, Callable[[], Image.Image]]]:
    """(file name under Graphics/, builder) for every neon asset."""
    builders: List[Tuple[str, Callable[[], Image.Image]]] = [
        ("background.png", background),
        ("song_plate.png", song_plate),
        ("header.png", header),
        ("footer_pads.png", lambda: footer_pads(lane_colors)),
        ("footer_keys.png", footer_keys),
        ("keycap.png", keycap),
        ("help.png", lambda: help_button(False)),
        ("help_on.png", lambda: help_button(True)),
        ("switch_pads.png", lambda: hint_switch(False)),
        ("switch_keys.png", lambda: hint_switch(True)),
        ("tab.png", lambda: tab(False)),
        ("tab_active.png", lambda: tab(True)),
        ("row.png", row),
        ("row_selected.png", row_selected),
        ("jacket_ring.png", jacket_ring),
        ("jacket_frame.png", jacket_frame),
        ("title_swoosh.png", title_swoosh),
        ("facts.png", facts_plate),
        ("divider.png", divider),
        ("card_single.png", card_single),
        ("card_pointer.png", card_pointer),
        ("record.png", record),
        ("rank_empty.png", rank_empty),
    ]
    for name, color in TIERS:
        builders.append(("card_%s.png" % name, lambda c=color: card(c)))
        builders.append(("card_%s_selected.png" % name, lambda c=color: card_selected(c)))
    for rank in RANKS:
        builders.append(("rank_%s.png" % rank, lambda r=rank: rank_badge(r)))
    return [("Graphics/5_neon_" + name, builder) for name, builder in builders]


def build(put: Callable[[str, Image.Image], None], lane_colors: Sequence[Color]) -> None:
    for rel, builder in pieces(lane_colors):
        put(rel, builder())
