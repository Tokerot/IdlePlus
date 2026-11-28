"""Draws a themed wallpaper for every Idle Clans screen: layered, stylised landscapes.

Everything is drawn by this script (no pictures from anywhere else), so the results are free to share.
usage: python make_skill_wallpapers.py <output pack folder> [preview.png]
"""
import math, os, random, sys
from PIL import Image, ImageDraw, ImageFilter, ImageChops

W, H = 1920, 1080
S = 2  # drawn at twice the size, then shrunk, for smooth edges
SW, SH = W * S, H * S


def mix(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def hexc(s):
    s = s.lstrip('#')
    return tuple(int(s[i:i + 2], 16) for i in (0, 2, 4))


class Scene:
    def __init__(self, seed, sky_top, sky_bottom):
        self.r = random.Random(seed)
        top, bottom = hexc(sky_top), hexc(sky_bottom)
        grad = Image.linear_gradient('L').resize((SW, SH))
        self.img = Image.composite(Image.new('RGB', (SW, SH), bottom), Image.new('RGB', (SW, SH), top), grad)
        self.d = ImageDraw.Draw(self.img, 'RGBA')

    # --- light
    def glow(self, x, y, radius, color, strength=0.9):
        """A soft light: sun, moon, forge, magic."""
        layer = Image.new('L', (SW // 8, SH // 8), 0)
        d = ImageDraw.Draw(layer)
        cx, cy, rr = x * SW / 8, y * SH / 8, radius * SH / 8
        d.ellipse([cx - rr, cy - rr, cx + rr, cy + rr], fill=int(255 * strength))
        layer = layer.filter(ImageFilter.GaussianBlur(rr * 0.6)).resize((SW, SH))
        self.img = Image.composite(Image.new('RGB', (SW, SH), hexc(color)), self.img, layer)
        self.d = ImageDraw.Draw(self.img, 'RGBA')

    def disc(self, x, y, radius, color):
        cx, cy, rr = x * SW, y * SH, radius * SH
        self.d.ellipse([cx - rr, cy - rr, cx + rr, cy + rr], fill=hexc(color))

    def stars(self, count, color='#ffffff', max_y=0.6):
        c = hexc(color)
        for _ in range(count):
            x, y = self.r.random() * SW, self.r.random() * SH * max_y
            rr = self.r.choice([1, 1, 1.5, 2, 3]) * S / 2
            self.d.ellipse([x - rr, y - rr, x + rr, y + rr], fill=c + (self.r.randint(90, 230),))

    def motes(self, count, color, min_y=0.2, max_y=0.9, size=5):
        """Floating sparks, bubbles, fireflies."""
        c = hexc(color)
        for _ in range(count):
            x, y = self.r.random() * SW, (min_y + self.r.random() * (max_y - min_y)) * SH
            rr = (0.4 + self.r.random()) * size * S
            self.d.ellipse([x - rr, y - rr, x + rr, y + rr], fill=c + (self.r.randint(40, 150),))

    # --- land
    def heights(self, base, rough, detail=7):
        """A wavy line across the picture (fractions of the height), by repeated halving."""
        pts = [base + (self.r.random() - 0.5) * rough, base + (self.r.random() - 0.5) * rough]
        amp = rough
        for _ in range(detail):
            new = []
            for i in range(len(pts) - 1):
                new += [pts[i], (pts[i] + pts[i + 1]) / 2 + (self.r.random() - 0.5) * amp]
            pts = new + [pts[-1]]
            amp *= 0.55
        return pts

    def ridge(self, base, rough, color, detail=7):
        pts = self.heights(base, rough, detail)
        n = len(pts) - 1
        poly = [(i / n * SW, p * SH) for i, p in enumerate(pts)] + [(SW, SH), (0, SH)]
        self.d.polygon(poly, fill=hexc(color))
        return pts

    def y_at(self, pts, x):
        f = min(max(x, 0), 0.9999) * (len(pts) - 1)
        i = int(f)
        return pts[i] + (pts[i + 1] - pts[i]) * (f - i)

    def peaks(self, base, height, count, color, snow=None):
        """Sharp mountains, optionally with snow caps."""
        c = hexc(color)
        for i in range(count):
            cx = (i + 0.5 + (self.r.random() - 0.5) * 0.6) / count
            h = height * (0.6 + self.r.random() * 0.6)
            half = h * (0.7 + self.r.random() * 0.5) * H / W
            top = (cx * SW, (base - h) * SH)
            self.d.polygon([top, ((cx - half) * SW, base * SH + 4), ((cx + half) * SW, base * SH + 4)], fill=c)
            if snow:
                k = 0.28
                self.d.polygon([top, ((cx - half * k) * SW, (base - h * (1 - k)) * SH),
                                ((cx - half * k * 0.3) * SW, (base - h * (1 - k * 0.7)) * SH),
                                ((cx + half * k * 0.2) * SW, (base - h * (1 - k * 1.1)) * SH),
                                ((cx + half * k) * SW, (base - h * (1 - k)) * SH)], fill=hexc(snow))

    def water(self, top, color, shine='#ffffff'):
        self.d.rectangle([0, top * SH, SW, SH], fill=hexc(color))
        c = hexc(shine)
        for _ in range(140):
            y = top + self.r.random() ** 1.5 * (1 - top)
            x = self.r.random()
            length = (0.01 + self.r.random() * 0.05) * (0.4 + (y - top) * 2)
            self.d.line([(x * SW, y * SH), ((x + length) * SW, y * SH)], fill=c + (self.r.randint(15, 60),), width=S * 2)

    # --- things (x, y are where the thing stands; size is a fraction of the height)
    def pine(self, x, y, size, color):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.03, by - h * 0.15, cx + h * 0.03, by + 2], fill=mix(c, (0, 0, 0), 0.4))
        for k in range(4):
            w = h * (0.30 - k * 0.055)
            top = by - h * (0.42 + k * 0.19)
            self.d.polygon([(cx, top), (cx - w, top + h * 0.34), (cx + w, top + h * 0.34)], fill=c)

    def tree(self, x, y, size, color, trunk='#3b2a1e'):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.04, by - h * 0.5, cx + h * 0.04, by + 2], fill=hexc(trunk))
        for dx, dy, rr in [(0, -0.72, 0.30), (-0.2, -0.58, 0.22), (0.2, -0.58, 0.22), (0, -0.5, 0.24)]:
            self.d.ellipse([cx + (dx - rr) * h, by + (dy - rr) * h, cx + (dx + rr) * h, by + (dy + rr) * h], fill=c)

    def forest(self, pts, count, size, color, kind='pine', jitter=0.25):
        xs = sorted(self.r.random() for _ in range(count))
        for x in xs:
            s = size * (1 - jitter + self.r.random() * jitter * 2)
            (self.pine if kind == 'pine' else self.tree)(x, self.y_at(pts, x) + 0.01, s, color)

    def crystal(self, x, y, size, color):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        for dx, hh, w in [(0, 1.0, 0.16), (-0.2, 0.62, 0.12), (0.2, 0.72, 0.12), (-0.38, 0.36, 0.09)]:
            px, top = cx + dx * h, by - hh * h
            self.d.polygon([(px, top), (px - w * h, top + h * 0.18), (px - w * h, by), (px + w * h, by), (px + w * h, top + h * 0.18)], fill=c)
            self.d.polygon([(px, top), (px, by), (px + w * h, by), (px + w * h, top + h * 0.18)], fill=mix(c, (0, 0, 0), 0.25))

    def house(self, x, y, size, wall, roof, light=None):
        cx, by, h = x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.5, by - h * 0.55, cx + h * 0.5, by + 2], fill=hexc(wall))
        self.d.polygon([(cx - h * 0.62, by - h * 0.55), (cx, by - h), (cx + h * 0.62, by - h * 0.55)], fill=hexc(roof))
        if light:
            self.d.rectangle([cx - h * 0.12, by - h * 0.38, cx + h * 0.12, by - h * 0.12], fill=hexc(light))

    def tower(self, x, y, size, color, light=None):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        w = h * 0.16
        self.d.rectangle([cx - w, by - h, cx + w, by + 2], fill=c)
        for k in range(-2, 3, 2):
            self.d.rectangle([cx + k * w * 0.5 - w * 0.22, by - h * 1.07, cx + k * w * 0.5 + w * 0.22, by - h], fill=c)
        if light:
            self.d.rectangle([cx - w * 0.2, by - h * 0.8, cx + w * 0.2, by - h * 0.66], fill=hexc(light))

    def wall(self, x0, x1, y, size, color):
        c, h = hexc(color), size * SH
        self.d.rectangle([x0 * SW, y * SH - h, x1 * SW, y * SH + 2], fill=c)
        step = h * 0.5
        x = x0 * SW
        while x < x1 * SW:
            self.d.rectangle([x, y * SH - h * 1.25, x + step * 0.55, y * SH - h], fill=c)
            x += step

    def boat(self, x, y, size, color, sail=None):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.polygon([(cx - h, by - h * 0.25), (cx + h, by - h * 0.25), (cx + h * 0.7, by), (cx - h * 0.7, by)], fill=c)
        self.d.rectangle([cx - h * 0.03, by - h * 1.5, cx + h * 0.03, by - h * 0.25], fill=c)
        if sail:
            self.d.polygon([(cx + h * 0.06, by - h * 1.45), (cx + h * 0.8, by - h * 0.4), (cx + h * 0.06, by - h * 0.4)], fill=hexc(sail))

    def post(self, x, y, size, color, width=0.012):
        self.d.rectangle([(x - width / 2) * SW, (y - size) * SH, (x + width / 2) * SW, y * SH + 2], fill=hexc(color))

    def rope(self, x0, y0, x1, y1, sag, color, width=3):
        pts = []
        for i in range(25):
            t = i / 24
            pts.append(((x0 + (x1 - x0) * t) * SW, (y0 + (y1 - y0) * t + math.sin(t * math.pi) * sag) * SH))
        self.d.line(pts, fill=hexc(color), width=width * S)

    def rows(self, top, color, count=16):
        """Field furrows running to a vanishing point."""
        c = hexc(color)
        vx, vy = SW * 0.5, top * SH
        for i in range(count + 1):
            x = (i / count * 3 - 1) * SW
            self.d.line([(vx + (x - vx) * 0.02, vy), (x, SH)], fill=c + (150,), width=S * 5)

    def bottle(self, x, y, size, glass, liquid):
        cx, by, h = x * SW, y * SH, size * SH
        self.d.ellipse([cx - h * 0.35, by - h * 0.7, cx + h * 0.35, by], fill=hexc(glass))
        self.d.rectangle([cx - h * 0.1, by - h, cx + h * 0.1, by - h * 0.6], fill=hexc(glass))
        self.d.pieslice([cx - h * 0.3, by - h * 0.64, cx + h * 0.3, by - h * 0.04], 0, 180, fill=hexc(liquid))
        self.d.rectangle([cx - h * 0.14, by - h * 1.06, cx + h * 0.14, by - h * 0.97], fill=mix(hexc(glass), (0, 0, 0), 0.4))

    def cauldron(self, x, y, size, color, brew):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.pieslice([cx - h * 0.6, by - h * 1.1, cx + h * 0.6, by + h * 0.1], 0, 180, fill=c)
        self.d.ellipse([cx - h * 0.62, by - h * 0.62, cx + h * 0.62, by - h * 0.4], fill=hexc(brew))
        self.d.rectangle([cx - h * 0.66, by - h * 0.56, cx + h * 0.66, by - h * 0.48], fill=c)

    def anvil(self, x, y, size, color):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.polygon([(cx - h * 0.9, by - h), (cx + h * 0.6, by - h), (cx + h * 0.6, by - h * 0.72), (cx + h * 0.22, by - h * 0.62),
                        (cx + h * 0.22, by - h * 0.3), (cx + h * 0.5, by), (cx - h * 0.5, by), (cx - h * 0.22, by - h * 0.3),
                        (cx - h * 0.22, by - h * 0.62), (cx - h * 0.45, by - h * 0.74)], fill=c)

    def furnace(self, x, y, size, color, fire):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.polygon([(cx - h * 0.5, by), (cx - h * 0.38, by - h * 0.8), (cx - h * 0.2, by - h * 1.25), (cx + h * 0.2, by - h * 1.25),
                        (cx + h * 0.38, by - h * 0.8), (cx + h * 0.5, by)], fill=c)
        self.d.pieslice([cx - h * 0.24, by - h * 0.5, cx + h * 0.24, by + h * 0.1], 180, 360, fill=hexc(fire))

    def stall(self, x, y, size, wood, cloth_a, cloth_b):
        cx, by, h = x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.6, by - h * 0.4, cx + h * 0.6, by + 2], fill=hexc(wood))
        self.d.rectangle([cx - h * 0.62, by - h, cx - h * 0.56, by], fill=hexc(wood))
        self.d.rectangle([cx + h * 0.56, by - h, cx + h * 0.62, by], fill=hexc(wood))
        for k in range(6):
            x0 = cx - h * 0.72 + k * h * 0.24
            self.d.polygon([(x0, by - h * 1.05), (x0 + h * 0.24, by - h * 1.05), (x0 + h * 0.2, by - h * 0.78), (x0 + h * 0.04, by - h * 0.78)],
                           fill=hexc(cloth_a if k % 2 == 0 else cloth_b))

    def chest(self, x, y, size, wood, metal, gold):
        cx, by, h = x * SW, y * SH, size * SH
        self.d.ellipse([cx - h * 0.9, by - h * 0.3, cx + h * 0.9, by + h * 0.15], fill=hexc(gold))
        self.d.rectangle([cx - h * 0.6, by - h * 0.55, cx + h * 0.6, by], fill=hexc(wood))
        self.d.pieslice([cx - h * 0.6, by - h * 0.95, cx + h * 0.6, by - h * 0.15], 180, 360, fill=hexc(wood))
        for k in (-0.6, -0.06, 0.48):
            self.d.rectangle([cx + k * h, by - h * 0.86, cx + (k + 0.12) * h, by], fill=hexc(metal))

    def stump(self, x, y, size, color):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.4, by - h * 0.6, cx + h * 0.4, by + 2], fill=c)
        self.d.ellipse([cx - h * 0.4, by - h * 0.72, cx + h * 0.4, by - h * 0.48], fill=mix(c, (255, 230, 190), 0.35))

    def planks(self, x, y, size, color, count=5):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        for k in range(count):
            self.d.rectangle([cx - h * (1.2 - k * 0.05), by - h * (0.22 * (k + 1)), cx + h * (1.2 - k * 0.08), by - h * (0.22 * k) - 3], fill=mix(c, (0, 0, 0), 0.08 * (k % 2)))

    def mushroom(self, x, y, size, cap, stem='#e9dcc3'):
        cx, by, h = x * SW, y * SH, size * SH
        self.d.rectangle([cx - h * 0.12, by - h * 0.6, cx + h * 0.12, by + 2], fill=hexc(stem))
        self.d.pieslice([cx - h * 0.5, by - h, cx + h * 0.5, by - h * 0.2], 180, 360, fill=hexc(cap))

    def ring(self, x, y, radius, color, width=4, squash=0.3):
        cx, cy, rr = x * SW, y * SH, radius * SH
        self.d.ellipse([cx - rr, cy - rr * squash, cx + rr, cy + rr * squash], outline=hexc(color), width=width * S)

    def monolith(self, x, y, size, color, rune=None):
        c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
        self.d.polygon([(cx - h * 0.16, by), (cx - h * 0.12, by - h * 0.9), (cx, by - h), (cx + h * 0.13, by - h * 0.88), (cx + h * 0.17, by)], fill=c)
        if rune:
            self.d.line([(cx, by - h * 0.75), (cx, by - h * 0.35)], fill=hexc(rune), width=S * 4)
            self.d.line([(cx - h * 0.06, by - h * 0.6), (cx + h * 0.06, by - h * 0.5)], fill=hexc(rune), width=S * 4)

    def smoke(self, x, y, color, height=0.35):
        c = hexc(color)
        for k in range(14):
            t = k / 13
            rr = (0.012 + t * 0.035) * SH
            cx = (x + math.sin(t * 5 + x * 20) * 0.015 * (1 + t)) * SW
            cy = (y - t * height) * SH
            self.d.ellipse([cx - rr, cy - rr, cx + rr, cy + rr], fill=c + (int(70 * (1 - t)) + 8,))

    def haze(self, y0, y1, color, alpha=70):
        """A band of mist, to push the far layers back."""
        layer = Image.new('RGBA', (SW, SH), (0, 0, 0, 0))
        d = ImageDraw.Draw(layer)
        c = hexc(color)
        steps = 30
        for i in range(steps):
            t = i / (steps - 1)
            a = int(alpha * math.sin(t * math.pi))
            d.rectangle([0, (y0 + (y1 - y0) * t) * SH, SW, (y0 + (y1 - y0) * (t + 1 / steps)) * SH + 1], fill=c + (a,))
        self.img = Image.alpha_composite(self.img.convert('RGBA'), layer).convert('RGB')
        self.d = ImageDraw.Draw(self.img, 'RGBA')

    def finish(self, darken=0.80):
        """Shrink, darken the edges and tone down, so the game's text stays readable on top."""
        img = self.img.resize((W, H), Image.LANCZOS)
        mask = Image.new('L', (W // 8, H // 8), 0)
        ImageDraw.Draw(mask).ellipse([-W // 40, -H // 40, W // 8 + W // 40, H // 8 + H // 40], fill=255)
        mask = mask.filter(ImageFilter.GaussianBlur(26)).resize((W, H))
        dark = Image.eval(img, lambda v: int(v * 0.45))
        img = Image.composite(img, dark, mask)
        return Image.eval(img, lambda v: int(v * darken))


# ---------------------------------------------------------------- the scenes

def woodcutting(s):
    s.glow(0.72, 0.30, 0.20, '#ffd9a0', 0.8); s.disc(0.72, 0.30, 0.045, '#ffe9c4')
    a = s.ridge(0.55, 0.16, '#3d6b5c'); s.forest(a, 46, 0.11, '#2f5a4c')
    s.haze(0.45, 0.72, '#cfe6d0', 60)
    b = s.ridge(0.70, 0.12, '#24493a'); s.forest(b, 30, 0.19, '#1b3a2d')
    c = s.ridge(0.86, 0.06, '#152c22')
    for x in (0.12, 0.3, 0.52, 0.8): s.stump(x, s.y_at(c, x) + 0.02, 0.07, '#5b4130')
    s.pine(0.93, 0.98, 0.5, '#0e2019'); s.pine(0.04, 1.0, 0.6, '#0e2019')

def foraging(s):
    s.glow(0.3, 0.2, 0.3, '#f6f3b0', 0.6)
    a = s.ridge(0.5, 0.14, '#5f8f5a'); s.forest(a, 30, 0.14, '#4c7a4a', 'round')
    s.haze(0.4, 0.7, '#e8f4c8', 55)
    b = s.ridge(0.68, 0.1, '#3c6a3c'); s.forest(b, 16, 0.24, '#2d5630', 'round')
    c = s.ridge(0.85, 0.05, '#1f3d24')
    for x in (0.1, 0.2, 0.26, 0.47, 0.6, 0.66, 0.84, 0.9):
        s.mushroom(x, s.y_at(c, x) + 0.02, 0.05 + s.r.random() * 0.04, s.r.choice(['#c94f3d', '#d9893a', '#b8457a']))
    s.motes(60, '#f8ffb0', 0.35, 0.9, 3)

def mining(s):
    s.stars(160, '#d8e4ff', 0.5)
    s.peaks(0.62, 0.42, 5, '#3c465e', '#aeb9cf')
    s.haze(0.45, 0.7, '#8b98b8', 50)
    s.peaks(0.74, 0.3, 7, '#2a3246')
    a = s.ridge(0.84, 0.07, '#181d2b')
    for x, col in ((0.14, '#58c7e8'), (0.33, '#9b7bf0'), (0.56, '#58e8b0'), (0.78, '#f0c35a'), (0.92, '#58c7e8')):
        s.glow(x, s.y_at(a, x) - 0.04, 0.09, col, 0.35); s.crystal(x, s.y_at(a, x) + 0.02, 0.11 + s.r.random() * 0.05, col)

def fishing(s):
    s.glow(0.5, 0.52, 0.34, '#ffb37a', 0.85); s.disc(0.5, 0.5, 0.06, '#ffe2b8')
    a = s.ridge(0.5, 0.08, '#4a5d7e')
    s.water(0.56, '#2b5878', '#ffd9b0')
    s.boat(0.3, 0.66, 0.05, '#1c2433', '#e6e0d0'); s.boat(0.74, 0.6, 0.03, '#1c2433', '#d8c8b8')
    s.d.rectangle([0, 0.9 * SH, 0.34 * SW, 0.93 * SH], fill=hexc('#2a1f18'))
    for x in (0.05, 0.16, 0.27, 0.33): s.post(x, 1.0, 0.12, '#2a1f18', 0.012)
    s.rope(0.3, 0.84, 0.44, 0.74, -0.03, '#1c1410', 2); s.post(0.3, 0.9, 0.07, '#1c1410', 0.004)

def farming(s):
    s.glow(0.2, 0.25, 0.28, '#fff1b0', 0.8); s.disc(0.2, 0.25, 0.05, '#fff6d6')
    a = s.ridge(0.5, 0.08, '#7c9d58'); s.forest(a, 14, 0.09, '#5b7d47', 'round')
    s.house(0.76, s.y_at(a, 0.76) + 0.01, 0.13, '#8a3f33', '#5a2a24', '#ffe9a0')
    s.tower(0.86, s.y_at(a, 0.86) + 0.01, 0.17, '#b9b3a4')
    s.ridge(0.6, 0.03, '#c7a544')
    s.rows(0.6, '#8a6f2a', 18)
    for x in [i / 12 for i in range(13)]: s.post(x, 0.97, 0.06, '#4a3423', 0.006)
    s.rope(0, 0.93, 1, 0.93, 0, '#4a3423', 3)

def carpentry(s):
    s.glow(0.5, 0.28, 0.3, '#ffd7a0', 0.7)
    a = s.ridge(0.52, 0.1, '#6b7f5e'); s.forest(a, 30, 0.12, '#55694c')
    b = s.ridge(0.7, 0.06, '#7a5a3c')
    s.house(0.24, s.y_at(b, 0.24) + 0.01, 0.26, '#9a7448', '#5e3f26', '#ffe2a0')
    cx = 0.66; by = s.y_at(b, cx) + 0.01
    for dx in (-0.12, -0.04, 0.04, 0.12): s.post(cx + dx, by, 0.22, '#c79a62', 0.008)
    s.rope(cx - 0.13, by - 0.22, cx + 0.13, by - 0.22, 0, '#c79a62', 5)
    s.d.polygon([((cx - 0.15) * SW, (by - 0.22) * SH), (cx * SW, (by - 0.34) * SH), ((cx + 0.15) * SW, (by - 0.22) * SH)], outline=hexc('#c79a62'), width=S * 5)
    c = s.ridge(0.88, 0.04, '#4a3423')
    s.planks(0.44, 0.9, 0.07, '#c79a62'); s.planks(0.86, 0.94, 0.06, '#b0854f', 4); s.stump(0.08, 0.93, 0.07, '#6b4a30')

def smelting(s):
    a = s.ridge(0.5, 0.12, '#40303a'); s.peaks(0.6, 0.25, 6, '#33262f')
    b = s.ridge(0.74, 0.06, '#241a20')
    for x, k in ((0.25, 0.3), (0.55, 0.36), (0.8, 0.26)):
        by = s.y_at(b, x) + 0.01
        s.glow(x, by - 0.05, 0.16, '#ff8a2a', 0.75); s.furnace(x, by, k, '#17110f', '#ffb347'); s.smoke(x, by - k * 1.2, '#b9a8a0', 0.4)
    s.ridge(0.92, 0.03, '#120d0d'); s.motes(80, '#ffb347', 0.3, 0.95, 3)

def smithing(s):
    s.glow(0.5, 0.72, 0.42, '#ff6a1a', 0.8)
    a = s.ridge(0.55, 0.05, '#3a2620')
    s.wall(0, 1, 0.56, 0.1, '#2a1b17')
    b = s.ridge(0.8, 0.03, '#1c1210')
    s.glow(0.5, 0.74, 0.12, '#ffd08a', 0.7)
    s.anvil(0.5, 0.82, 0.16, '#0f0a09')
    s.furnace(0.16, 0.82, 0.3, '#120c0a', '#ffb347'); s.smoke(0.16, 0.5, '#8a7a72', 0.35)
    for x in (0.78, 0.84, 0.9): s.post(x, 0.82, 0.3, '#120c0a', 0.006)
    s.rope(0.75, 0.52, 0.93, 0.52, 0, '#120c0a', 4)
    s.motes(110, '#ffc56a', 0.35, 0.85, 3)

def cooking(s):
    s.glow(0.5, 0.75, 0.4, '#ffb060', 0.75)
    a = s.ridge(0.48, 0.1, '#5a3f38'); s.forest(a, 20, 0.12, '#46302c', 'round')
    s.house(0.2, 0.74, 0.3, '#7a4a38', '#3f2620', '#ffe2a0'); s.smoke(0.26, 0.42, '#e8d8c8', 0.3)
    b = s.ridge(0.8, 0.03, '#2c1c18')
    s.glow(0.6, 0.8, 0.1, '#ffd08a', 0.8)
    s.post(0.5, 0.82, 0.24, '#150e0c', 0.008); s.post(0.7, 0.82, 0.24, '#150e0c', 0.008); s.rope(0.5, 0.58, 0.7, 0.58, 0, '#150e0c', 5)
    s.cauldron(0.6, 0.8, 0.12, '#150e0c', '#e8a04a'); s.smoke(0.6, 0.68, '#f0e0d0', 0.3)
    s.motes(50, '#ffd08a', 0.4, 0.8, 3)

def crafting(s):
    s.glow(0.72, 0.3, 0.26, '#f4d8ff', 0.6)
    a = s.ridge(0.5, 0.1, '#5a4e7c'); s.forest(a, 22, 0.1, '#473d66')
    b = s.ridge(0.68, 0.06, '#3d3358')
    for x, c1, c2 in ((0.2, '#c0564a', '#e8dcc0'), (0.5, '#4a8ac0', '#e8dcc0'), (0.8, '#5aa86a', '#e8dcc0')):
        s.stall(x, s.y_at(b, x) + 0.04, 0.2, '#2a2038', c1, c2)
    s.ridge(0.9, 0.03, '#1c1628'); s.motes(50, '#f4d8ff', 0.3, 0.9, 3)

def brewing(s):
    s.stars(90, '#d6ffe6', 0.45); s.glow(0.5, 0.7, 0.38, '#46e09a', 0.6)
    a = s.ridge(0.5, 0.12, '#2c4a4a'); s.forest(a, 26, 0.13, '#213a3c')
    b = s.ridge(0.8, 0.03, '#122022')
    s.glow(0.5, 0.76, 0.12, '#b6ffd0', 0.7)
    s.cauldron(0.5, 0.84, 0.2, '#0b1415', '#5cf0a8'); s.smoke(0.5, 0.66, '#9af0c0', 0.4)
    for x, col in ((0.2, '#e85a8a'), (0.28, '#5ac8e8'), (0.72, '#e8c85a'), (0.8, '#b05ae8'), (0.87, '#5ae88a')):
        s.bottle(x, 0.9, 0.09 + s.r.random() * 0.04, '#cfe8e8', col)
    s.motes(90, '#8affc0', 0.2, 0.85, 4)

def enchanting(s):
    s.stars(260, '#e6dcff', 0.75); s.glow(0.5, 0.42, 0.34, '#8a5cf0', 0.6)
    a = s.ridge(0.6, 0.12, '#2a1f52')
    b = s.ridge(0.8, 0.04, '#170f33')
    for x, k in ((0.26, 0.3), (0.38, 0.38), (0.62, 0.38), (0.74, 0.3)):
        s.monolith(x, s.y_at(b, x) + 0.02, k, '#0e0922', '#c9a8ff')
    s.glow(0.5, 0.78, 0.1, '#d9c2ff', 0.8)
    for rr in (0.1, 0.17, 0.24): s.ring(0.5, 0.82, rr, '#b594ff', 3)
    s.motes(120, '#d9c2ff', 0.2, 0.85, 3)

def agility(s):
    s.glow(0.8, 0.2, 0.24, '#fff0c0', 0.7); s.disc(0.8, 0.2, 0.04, '#fff7de')
    s.peaks(0.6, 0.3, 5, '#6d8fb0', '#e8f0f8')
    s.haze(0.42, 0.7, '#d6e8f4', 60)
    a = s.ridge(0.72, 0.1, '#3f6f5c')
    xs = [0.08, 0.24, 0.4, 0.56, 0.72, 0.9]
    tops = []
    for x in xs:
        by = s.y_at(a, x) + 0.02; h = 0.2 + s.r.random() * 0.14
        s.post(x, by, h, '#3a2a1e', 0.012); tops.append((x, by - h))
        s.d.rectangle([(x - 0.03) * SW, (by - h) * SH, (x + 0.03) * SW, (by - h + 0.015) * SH], fill=hexc('#4a3626'))
    for (x0, y0), (x1, y1) in zip(tops, tops[1:]): s.rope(x0, y0, x1, y1, 0.05, '#2a1e16', 3)
    s.ridge(0.9, 0.04, '#1f3a30')

def plundering(s):
    s.stars(200, '#dfe8ff', 0.6); s.glow(0.78, 0.2, 0.2, '#cfe0ff', 0.7); s.disc(0.78, 0.2, 0.05, '#eef4ff')
    a = s.ridge(0.6, 0.06, '#232c4a')
    for x, k in ((0.1, 0.3), (0.3, 0.42), (0.52, 0.34), (0.9, 0.3)): s.tower(x, s.y_at(a, x) + 0.02, k, '#161c33', '#ffd98a')
    s.wall(0, 1, 0.66, 0.1, '#161c33')
    for x in (0.18, 0.42, 0.62, 0.8): s.house(x, 0.7, 0.14, '#111628', '#0c1020', '#ffd98a')
    s.ridge(0.84, 0.03, '#0a0d18')
    s.glow(0.7, 0.86, 0.1, '#ffd060', 0.6); s.chest(0.7, 0.93, 0.1, '#3a2618', '#8a8a92', '#f0c040')
    s.motes(30, '#ffe08a', 0.75, 0.95, 3)

def invocation(s):
    s.stars(180, '#ffe0d0', 0.6); s.glow(0.5, 0.36, 0.3, '#d8402a', 0.7); s.disc(0.5, 0.36, 0.07, '#ffd8c0')
    s.peaks(0.66, 0.34, 6, '#3a1820')
    a = s.ridge(0.78, 0.05, '#1f0c12')
    for x, k in ((0.18, 0.26), (0.32, 0.34), (0.68, 0.34), (0.82, 0.26)): s.monolith(x, s.y_at(a, x) + 0.02, k, '#120609', '#ff8a5a')
    s.glow(0.5, 0.82, 0.14, '#ff6a3a', 0.7)
    for rr in (0.09, 0.16): s.ring(0.5, 0.86, rr, '#ffb090', 3)
    s.motes(100, '#ffb090', 0.25, 0.9, 3)

def itemcreation(s):
    s.glow(0.5, 0.5, 0.4, '#ffd27a', 0.55)
    a = s.ridge(0.55, 0.08, '#4a4660')
    s.wall(0, 1, 0.6, 0.12, '#38344c')
    b = s.ridge(0.8, 0.03, '#221f30')
    s.d.rectangle([0.2 * SW, 0.72 * SH, 0.8 * SW, 0.76 * SH], fill=hexc('#5a4030'))
    for x in (0.23, 0.77): s.post(x, 0.9, 0.16, '#3a281c', 0.014)
    for x, col in ((0.3, '#e85a5a'), (0.38, '#5ab0e8')): s.bottle(x, 0.72, 0.08, '#d8e8e8', col)
    s.crystal(0.5, 0.72, 0.1, '#f0c35a'); s.glow(0.5, 0.66, 0.08, '#ffe9a0', 0.6)
    s.anvil(0.66, 0.72, 0.08, '#15131c')
    s.motes(70, '#ffe2a0', 0.3, 0.8, 3)

def combat(s):
    s.glow(0.5, 0.45, 0.36, '#e0503a', 0.75); s.disc(0.5, 0.44, 0.08, '#ffc09a')
    s.peaks(0.64, 0.3, 6, '#4a2428')
    a = s.ridge(0.74, 0.06, '#2c1418')
    for x, k in ((0.14, 0.24), (0.86, 0.24)): s.tower(x, s.y_at(a, x) + 0.02, k, '#1a0b0e')
    b = s.ridge(0.86, 0.04, '#140809')
    for x in (0.22, 0.3, 0.44, 0.58, 0.7, 0.78):   # banners and spears
        by = s.y_at(b, x) + 0.02; h = 0.2 + s.r.random() * 0.1
        s.post(x, by, h, '#0c0405', 0.004)
        if s.r.random() < 0.6:
            s.d.polygon([(x * SW, (by - h) * SH), ((x + 0.035) * SW, (by - h + 0.02) * SH), (x * SW, (by - h + 0.05) * SH)], fill=hexc('#a8322a'))
    s.motes(80, '#ffb090', 0.3, 0.9, 3)

def raids(s):
    s.stars(220, '#d8f0ff', 0.7); s.glow(0.5, 0.5, 0.32, '#38c8d8', 0.6)
    s.peaks(0.7, 0.4, 5, '#16304a')
    a = s.ridge(0.78, 0.05, '#0d1e30')
    s.glow(0.5, 0.56, 0.14, '#b8f4ff', 0.85)
    s.ring(0.5, 0.56, 0.2, '#0a1522', 14, 1.25); s.ring(0.5, 0.56, 0.18, '#7ae8f8', 4, 1.25)
    for x in (0.34, 0.66): s.monolith(x, s.y_at(a, x) + 0.02, 0.34, '#0a1522', '#7ae8f8')
    s.ridge(0.92, 0.03, '#060e18'); s.motes(110, '#b8f4ff', 0.2, 0.9, 3)

def exterminating(s):
    s.stars(120, '#e8ffe0', 0.5); s.glow(0.24, 0.24, 0.2, '#d8ffb0', 0.6); s.disc(0.24, 0.24, 0.055, '#f0ffd8')
    a = s.ridge(0.55, 0.12, '#2a4034'); s.forest(a, 30, 0.13, '#20332a')
    s.haze(0.45, 0.75, '#9ac8a0', 55)
    b = s.ridge(0.74, 0.08, '#16261e'); s.forest(b, 12, 0.3, '#0f1c16')
    c = s.ridge(0.9, 0.04, '#09120e')
    for x in (0.2, 0.26, 0.6, 0.64, 0.82):   # eyes in the dark
        y = 0.8 + s.r.random() * 0.06
        for dx in (-0.008, 0.008): s.disc(x + dx, y, 0.006, '#e8ff6a')
    s.motes(50, '#c8ff90', 0.4, 0.9, 3)

def homepage(s):
    s.glow(0.5, 0.42, 0.36, '#ffcf8a', 0.75); s.disc(0.5, 0.42, 0.065, '#fff0d0')
    s.peaks(0.6, 0.3, 6, '#5a6a94', '#e0e6f4')
    s.haze(0.42, 0.7, '#f4d8c0', 60)
    a = s.ridge(0.68, 0.08, '#3d5a6a'); s.forest(a, 30, 0.1, '#2f4856')
    b = s.ridge(0.8, 0.05, '#243845')
    for x, k in ((0.4, 0.24), (0.6, 0.24), (0.5, 0.32)): s.tower(x, s.y_at(b, 0.5) + 0.02, k, '#16232c', '#ffe2a0')
    s.wall(0.36, 0.64, s.y_at(b, 0.5) + 0.02, 0.1, '#16232c')
    s.ridge(0.92, 0.03, '#0f1a20')

def inventory(s):
    s.glow(0.5, 0.8, 0.4, '#f0b040', 0.6)
    a = s.ridge(0.5, 0.06, '#4a3a2c'); s.wall(0, 1, 0.56, 0.14, '#3a2c22')
    b = s.ridge(0.82, 0.03, '#221812')
    for x, k in ((0.2, 0.09), (0.5, 0.13), (0.8, 0.09)):
        s.glow(x, 0.84, 0.08, '#ffd060', 0.55); s.chest(x, 0.9, k, '#4a3020', '#9a9aa2', '#f0c040')
    for x in (0.1, 0.34, 0.66, 0.9): s.post(x, 0.84, 0.36, '#1a120d', 0.016)
    s.motes(60, '#ffe08a', 0.4, 0.95, 3)

def guild(s):
    s.glow(0.3, 0.3, 0.28, '#ffd8a0', 0.7); s.disc(0.3, 0.3, 0.05, '#fff0d8')
    s.peaks(0.62, 0.26, 6, '#4f5f86', '#dfe6f4')
    a = s.ridge(0.7, 0.06, '#34506a'); s.forest(a, 24, 0.09, '#2a4156')
    b = s.ridge(0.8, 0.04, '#20303f')
    by = s.y_at(b, 0.6) + 0.02
    s.house(0.6, by, 0.34, '#1a2630', '#131c24', '#ffe2a0')
    for x in (0.46, 0.74): s.tower(x, by, 0.34, '#1a2630', '#ffe2a0')
    for x, col in ((0.46, '#c04a3a'), (0.74, '#3a7ac0'), (0.6, '#d0a83a')):   # banners
        top = by - (0.37 if x != 0.6 else 0.36)
        s.post(x, top + 0.02, 0.09, '#131c24', 0.004)
        s.d.polygon([(x * SW, (top - 0.07) * SH), ((x + 0.045) * SW, (top - 0.05) * SH), (x * SW, (top - 0.02) * SH)], fill=hexc(col))
    s.ridge(0.92, 0.03, '#0e161d')

def localmarket(s):
    s.glow(0.7, 0.26, 0.26, '#fff0c0', 0.7); s.disc(0.7, 0.26, 0.045, '#fff8e0')
    a = s.ridge(0.52, 0.08, '#7a8f6a')
    for x in (0.1, 0.24, 0.42, 0.6, 0.78, 0.92): s.house(x, s.y_at(a, x) + 0.03, 0.14 + s.r.random() * 0.05, '#b08a66', '#7a4a3a', '#ffe9a0')
    b = s.ridge(0.72, 0.03, '#8a6a4a')
    for x, c1 in ((0.18, '#c04a3a'), (0.5, '#3a8a5a'), (0.82, '#c0903a')): s.stall(x, 0.84, 0.22, '#3a2a1e', c1, '#f0e6d0')
    s.ridge(0.93, 0.02, '#4a3626')

def playermarket(s):
    s.stars(140, '#ffe8c0', 0.5); s.glow(0.5, 0.6, 0.4, '#f0a040', 0.6)
    a = s.ridge(0.5, 0.06, '#3a3050')
    for x in (0.08, 0.2, 0.34, 0.5, 0.66, 0.8, 0.92): s.house(x, s.y_at(a, x) + 0.04, 0.16 + s.r.random() * 0.08, '#2a2238', '#1c1626', '#ffd98a')
    b = s.ridge(0.74, 0.03, '#221a2e')
    for x, c1 in ((0.14, '#a8323a'), (0.38, '#3a6aa8'), (0.62, '#a8823a'), (0.86, '#3a9a6a')):
        s.glow(x, 0.78, 0.07, '#ffd98a', 0.5); s.stall(x, 0.88, 0.19, '#140f1c', c1, '#e8dcc8')
    s.rope(0, 0.56, 1, 0.56, 0.04, '#140f1c', 2)
    for i in range(1, 16): s.disc(i / 16, 0.56 + math.sin(i / 16 * math.pi) * 0.04 + 0.008, 0.006, '#ffe08a')
    s.ridge(0.95, 0.02, '#0e0a14')

def leaderboards(s):
    s.stars(260, '#fff4d0', 0.8); s.glow(0.5, 0.3, 0.3, '#f0c040', 0.6)
    s.peaks(0.86, 0.6, 3, '#3a3a5e', '#e8e8f8')
    s.haze(0.5, 0.8, '#8a8ab8', 50)
    a = s.ridge(0.84, 0.05, '#1c1c30')
    for x, k, col in ((0.38, 0.14, '#b8c0d0'), (0.5, 0.22, '#f0c040'), (0.62, 0.09, '#c08050')):   # a podium
        s.d.rectangle([(x - 0.06) * SW, (0.86 - k) * SH, (x + 0.06) * SW, 0.9 * SH], fill=hexc('#10101c'))
        s.glow(x, 0.84 - k, 0.05, col, 0.6); s.disc(x, 0.83 - k, 0.018, col)
    s.ridge(0.94, 0.02, '#0a0a12')

def housing(s):
    s.glow(0.76, 0.28, 0.26, '#ffcf90', 0.75); s.disc(0.76, 0.28, 0.05, '#ffeccc')
    a = s.ridge(0.52, 0.1, '#587a6a'); s.forest(a, 30, 0.1, '#45645a')
    s.haze(0.42, 0.7, '#f0d8b8', 55)
    b = s.ridge(0.72, 0.05, '#365043')
    s.house(0.36, s.y_at(b, 0.36) + 0.02, 0.34, '#8a5a3c', '#4a2c22', '#ffe2a0'); s.smoke(0.44, 0.4, '#f0e4d8', 0.26)
    s.house(0.62, s.y_at(b, 0.62) + 0.02, 0.2, '#7a5238', '#42281e', '#ffe2a0')
    s.tree(0.14, 0.8, 0.3, '#2d4a3a'); s.tree(0.86, 0.82, 0.34, '#2d4a3a')
    c = s.ridge(0.9, 0.03, '#1c2c24')
    for x in [i / 14 for i in range(15)]: s.post(x, 0.96, 0.05, '#3a2a1e', 0.006)
    s.rope(0, 0.925, 1, 0.925, 0, '#3a2a1e', 3)

def default(s):
    s.stars(180, '#e0ecff', 0.6); s.glow(0.5, 0.5, 0.36, '#5a7ad0', 0.5)
    s.peaks(0.64, 0.3, 6, '#33406a', '#c8d4f0')
    s.haze(0.45, 0.72, '#7a8ac0', 50)
    a = s.ridge(0.72, 0.08, '#24304e'); s.forest(a, 34, 0.1, '#1b253e')
    b = s.ridge(0.86, 0.05, '#121a2c'); s.forest(b, 10, 0.24, '#0c1220')


SCENES = [  # screen, sky top, sky bottom, painter
    ('default', '#101a3a', '#3a4a80', default), ('homepage', '#3a4a80', '#f0b890', homepage),
    ('inventory', '#2a1e18', '#6a4a30', inventory), ('guild', '#3a5a8a', '#f0c8a0', guild),
    ('localmarket', '#6aa8d8', '#f4e0b8', localmarket), ('playermarket', '#1a1430', '#6a3a50', playermarket),
    ('leaderboards', '#0c0c20', '#3a3060', leaderboards), ('housing', '#5a80a8', '#f4c8a0', housing),
    ('woodcutting', '#5a8aa0', '#f0d8a8', woodcutting), ('fishing', '#3a4a7a', '#f09a70', fishing),
    ('mining', '#0c1024', '#34406a', mining), ('foraging', '#7ab0a0', '#e8f0b8', foraging),
    ('farming', '#6ab0e0', '#f4e8c0', farming), ('carpentry', '#6a94a8', '#f0d0a0', carpentry),
    ('smelting', '#1c1218', '#7a3a2a', smelting), ('smithing', '#140c0c', '#5a2414', smithing),
    ('cooking', '#2a1c24', '#8a4a34', cooking), ('crafting', '#3a3060', '#c090b0', crafting),
    ('brewing', '#0a1a1c', '#1f4a44', brewing), ('enchanting', '#0c0824', '#3a2470', enchanting),
    ('agility', '#4a90c8', '#d8ecf4', agility), ('plundering', '#0a0e22', '#2a3460', plundering),
    ('invocation', '#140608', '#5a1a1c', invocation), ('itemcreation', '#1c1a2c', '#5a4a5c', itemcreation),
    ('combat', '#1c0a10', '#8a3028', combat), ('raids', '#040a16', '#123a52', raids),
    ('exterminating', '#0a1612', '#2a4a3a', exterminating),
]

if __name__ == '__main__':
    out = sys.argv[1]
    os.makedirs(os.path.join(out, 'backgrounds'), exist_ok=True)
    thumbs = []
    for index, (name, top, bottom, paint) in enumerate(SCENES):
        scene = Scene(1000 + index, top, bottom)
        paint(scene)
        image = scene.finish()
        image.save(os.path.join(out, 'backgrounds', name + '.jpg'), quality=88)
        thumbs.append((name, image.resize((480, 270), Image.LANCZOS)))
        print('drew', name)

    with open(os.path.join(out, 'texturepack.txt'), 'w') as f:
        f.write('# A drawn landscape for every screen, themed to its skill.\n'
                'name=Skill Wallpapers\nauthor=Idle Plus\npack-version=1\n')
    with open(os.path.join(out, 'backgrounds', 'info.txt'), 'w') as f:
        f.write('One wallpaper per screen, drawn by make_skill_wallpapers.py (no outside pictures).\n'
                'Replace any of them with your own picture, keeping the file name. PNG and JPG both work.\n'
                'default is used for every screen that has no picture of its own.\n')

    if len(sys.argv) > 2:
        columns = 4
        rows = (len(thumbs) + columns - 1) // columns
        sheet = Image.new('RGB', (columns * 490 + 10, rows * 304 + 10), (18, 18, 22))
        d = ImageDraw.Draw(sheet)
        for i, (name, thumb) in enumerate(thumbs):
            x, y = 10 + (i % columns) * 490, 10 + (i // columns) * 304
            sheet.paste(thumb, (x, y))
            d.text((x + 4, y + 274), name, fill=(230, 230, 230))
        sheet.save(sys.argv[2])
        print('preview', sys.argv[2])
