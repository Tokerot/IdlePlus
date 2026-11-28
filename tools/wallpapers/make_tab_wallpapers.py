"""Draws a wallpaper for every tab inside a screen (combat areas, smithing materials, raids...).

Adds to the pack made by make_skill_wallpapers.py. File names are <screen>_<tab>, where tab is the
tab's English name or "tabN"; some pictures are saved under both so either way of naming finds them.
usage: python make_tab_wallpapers.py <pack folder> [preview.png]
"""
import math, os, shutil, sys
from PIL import Image, ImageDraw
from make_skill_wallpapers import Scene, hexc, mix, SW, SH, S, W, H


# ---------------------------------------------------------------- a few more things to draw

def tombstone(s, x, y, size, color):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    s.d.rectangle([cx - h * 0.3, by - h * 0.7, cx + h * 0.3, by + 2], fill=c)
    s.d.pieslice([cx - h * 0.3, by - h, cx + h * 0.3, by - h * 0.4], 180, 360, fill=c)


def cross(s, x, y, size, color):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    s.d.rectangle([cx - h * 0.07, by - h, cx + h * 0.07, by + 2], fill=c)
    s.d.rectangle([cx - h * 0.3, by - h * 0.75, cx + h * 0.3, by - h * 0.62], fill=c)


def dead_tree(s, x, y, size, color):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    w = max(2, int(h * 0.05))
    s.d.line([(cx, by), (cx + h * 0.04, by - h * 0.6)], fill=c, width=w * 2)
    for dx, y0, y1 in ((-0.3, 0.45, 0.8), (0.32, 0.55, 0.95), (-0.18, 0.6, 1.0), (0.14, 0.35, 0.62), (-0.34, 0.3, 0.5)):
        s.d.line([(cx + h * 0.04 * y0, by - h * y0), (cx + h * dx, by - h * y1)], fill=c, width=w)


def column(s, x, y, size, color, width=0.022):
    c, cx, by, h, w = hexc(color), x * SW, y * SH, size * SH, width * SW
    s.d.rectangle([cx - w / 2, by - h, cx + w / 2, by + 2], fill=c)
    s.d.rectangle([cx - w * 0.8, by - h * 1.04, cx + w * 0.8, by - h], fill=c)
    s.d.rectangle([cx - w * 0.8, by - h * 0.04, cx + w * 0.8, by + 2], fill=c)


def temple(s, x, y, size, color, columns=6):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    half = h * 0.9
    for i in range(columns):
        column(s, x + (i / (columns - 1) - 0.5) * 2 * half * 0.88 / SW, y, size * 0.62, color, half * 0.11 / SW)
    s.d.rectangle([cx - half, by - h * 0.74, cx + half, by - h * 0.64], fill=c)
    s.d.polygon([(cx - half * 1.05, by - h * 0.74), (cx, by - h), (cx + half * 1.05, by - h * 0.74)], fill=c)
    s.d.rectangle([cx - half * 1.1, by - h * 0.05, cx + half * 1.1, by + 2], fill=c)


def spikes(s, color, count, length, from_top=True):
    """Stalactites from the top, or stalagmites from the bottom."""
    c = hexc(color)
    for i in range(count):
        x = (i + s.r.random()) / count * SW
        w = (0.012 + s.r.random() * 0.03) * SW
        l = length * (0.35 + s.r.random() * 0.9) * SH
        if from_top: s.d.polygon([(x - w, 0), (x + w, 0), (x, l)], fill=c)
        else: s.d.polygon([(x - w, SH), (x + w, SH), (x, SH - l)], fill=c)


def ingots(s, x, y, size, color, rows=3):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    for row in range(rows):
        count = rows - row
        for i in range(count):
            px = cx + (i - (count - 1) / 2) * h * 1.05
            top = by - h * 0.5 * (row + 1)
            s.d.polygon([(px - h * 0.5, top + h * 0.46), (px - h * 0.36, top), (px + h * 0.36, top), (px + h * 0.5, top + h * 0.46)],
                        fill=mix(c, (0, 0, 0), 0.12 * ((i + row) % 2)))
            s.d.line([(px - h * 0.34, top + 3), (px + h * 0.34, top + 3)], fill=mix(c, (255, 255, 255), 0.5), width=S * 2)


def shield(s, x, y, size, color):
    c, cx, cy, h = hexc(color), x * SW, y * SH, size * SH
    s.d.polygon([(cx - h * 0.4, cy - h * 0.5), (cx + h * 0.4, cy - h * 0.5), (cx + h * 0.4, cy + h * 0.05), (cx, cy + h * 0.5), (cx - h * 0.4, cy + h * 0.05)], fill=c)
    s.d.polygon([(cx, cy - h * 0.5), (cx + h * 0.4, cy - h * 0.5), (cx + h * 0.4, cy + h * 0.05), (cx, cy + h * 0.5)], fill=mix(c, (0, 0, 0), 0.22))


def bolt(s, x, y0, y1, color):
    c = hexc(color)
    pts, x0 = [], x
    for i in range(9):
        t = i / 8
        pts.append(((x0 + (s.r.random() - 0.5) * 0.05) * SW, (y0 + (y1 - y0) * t) * SH))
    s.d.line(pts, fill=c, width=S * 4)


def campfire(s, x, y, size):
    cx, by, h = x * SW, y * SH, size * SH
    s.glow(x, y - size * 0.4, size * 1.6, '#ff9a3a', 0.7)
    s.d.polygon([(cx - h * 0.3, by), (cx, by - h), (cx + h * 0.3, by)], fill=hexc('#ff8a2a'))
    s.d.polygon([(cx - h * 0.16, by), (cx, by - h * 0.6), (cx + h * 0.16, by)], fill=hexc('#ffe08a'))
    s.d.line([(cx - h * 0.5, by), (cx + h * 0.5, by - h * 0.12)], fill=hexc('#2a1a12'), width=S * 6)
    s.d.line([(cx - h * 0.5, by - h * 0.12), (cx + h * 0.5, by)], fill=hexc('#2a1a12'), width=S * 6)


def fish_shape(s, x, y, size, color):
    c, cx, cy, h = hexc(color), x * SW, y * SH, size * SH
    s.d.ellipse([cx - h, cy - h * 0.4, cx + h * 0.6, cy + h * 0.4], fill=c)
    s.d.polygon([(cx + h * 0.4, cy), (cx + h, cy - h * 0.4), (cx + h, cy + h * 0.4)], fill=c)


def bow_rack(s, x, y, size, color):
    c, cx, by, h = hexc(color), x * SW, y * SH, size * SH
    s.d.arc([cx - h * 0.5, by - h, cx + h * 0.1, by], 270, 90, fill=c, width=S * 5)
    s.d.line([(cx - h * 0.2, by - h), (cx - h * 0.2, by)], fill=c, width=S * 2)
    for k in (0.3, 0.42, 0.54):
        s.d.line([(cx + h * k, by), (cx + h * k, by - h * 0.9)], fill=c, width=S * 3)
        s.d.polygon([(cx + h * k - h * 0.05, by - h * 0.86), (cx + h * k, by - h), (cx + h * k + h * 0.05, by - h * 0.86)], fill=c)


def sword(s, x, y, size, blade, hilt='#5a4030'):
    cx, by, h = x * SW, y * SH, size * SH
    s.d.polygon([(cx - h * 0.05, by - h * 0.25), (cx - h * 0.05, by - h * 0.9), (cx, by - h), (cx + h * 0.05, by - h * 0.9), (cx + h * 0.05, by - h * 0.25)], fill=hexc(blade))
    s.d.rectangle([cx - h * 0.2, by - h * 0.27, cx + h * 0.2, by - h * 0.21], fill=hexc(hilt))
    s.d.rectangle([cx - h * 0.035, by - h * 0.21, cx + h * 0.035, by], fill=hexc(hilt))


# ---------------------------------------------------------------- combat areas

def woods(s):
    s.glow(0.3, 0.25, 0.26, '#f0f0b0', 0.6)
    a = s.ridge(0.5, 0.12, '#567d55'); s.forest(a, 40, 0.12, '#44674a')
    s.haze(0.42, 0.7, '#dcefc0', 55)
    b = s.ridge(0.66, 0.1, '#33533a'); s.forest(b, 22, 0.2, '#28432f', 'round')
    c = s.ridge(0.86, 0.05, '#1a2d20')
    s.tree(0.06, 1.0, 0.7, '#122017', '#0c140e'); s.tree(0.95, 1.02, 0.8, '#122017', '#0c140e')
    for x in (0.34, 0.37, 0.62):
        s.mushroom(x, s.y_at(c, x) + 0.02, 0.04, '#c9553f')

def cave(s):
    s.glow(0.5, 0.6, 0.3, '#ff9a4a', 0.5)
    a = s.ridge(0.7, 0.1, '#2c2620')
    spikes(s, '#1c1814', 16, 0.42, True)
    b = s.ridge(0.86, 0.06, '#15120f')
    spikes(s, '#0e0c0a', 12, 0.2, False)
    for x in (0.3, 0.7):
        s.post(x, 0.78, 0.14, '#3a2a1e', 0.006); s.glow(x, 0.62, 0.07, '#ffc070', 0.8); s.disc(x, 0.63, 0.012, '#fff0c0')
    s.motes(40, '#ffc070', 0.3, 0.9, 2)

def wilderness(s):
    s.glow(0.76, 0.3, 0.26, '#ffd9a0', 0.75); s.disc(0.76, 0.3, 0.05, '#fff0d0')
    for x, w, h in ((0.16, 0.12, 0.26), (0.5, 0.2, 0.2), (0.86, 0.1, 0.3)):   # flat-topped rocks
        s.d.polygon([((x - w) * SW, 0.62 * SH), ((x - w * 0.7) * SW, (0.62 - h) * SH), ((x + w * 0.7) * SW, (0.62 - h) * SH), ((x + w) * SW, 0.62 * SH)], fill=hexc('#9a6a4a'))
    s.haze(0.42, 0.66, '#f4d8b0', 60)
    a = s.ridge(0.62, 0.05, '#b08a52')
    b = s.ridge(0.76, 0.06, '#8a6a3c')
    for x in (0.1, 0.34, 0.58, 0.9): dead_tree(s, x, s.y_at(b, x) + 0.01, 0.16, '#3a2a1c')
    s.ridge(0.9, 0.04, '#4a3622')

def haunted_graveyard(s):
    s.stars(120, '#dfe8ff', 0.5); s.glow(0.7, 0.24, 0.22, '#cfe0ff', 0.7); s.disc(0.7, 0.24, 0.06, '#eef4ff')
    a = s.ridge(0.6, 0.08, '#27304a')
    for x in (0.08, 0.3, 0.9): dead_tree(s, x, s.y_at(a, x) + 0.02, 0.36, '#141a2c')
    s.house(0.52, s.y_at(a, 0.52) + 0.02, 0.2, '#161c30', '#101526'); cross(s, 0.52, s.y_at(a, 0.52) - 0.17, 0.08, '#101526')
    s.haze(0.55, 0.85, '#9ab0d8', 70)
    b = s.ridge(0.8, 0.04, '#111728')
    for x in (0.12, 0.2, 0.36, 0.44, 0.62, 0.72, 0.84):
        (tombstone if s.r.random() < 0.7 else cross)(s, x, s.y_at(b, x) + 0.02, 0.09 + s.r.random() * 0.04, '#090d18')
    s.ridge(0.93, 0.02, '#060810'); s.motes(40, '#bcd0ff', 0.5, 0.9, 4)

def uncharted_grounds(s):
    s.stars(160, '#f0d8ff', 0.6); s.glow(0.4, 0.3, 0.3, '#b04ad0', 0.55)
    s.peaks(0.64, 0.36, 7, '#3a2452')
    s.haze(0.45, 0.72, '#b080d0', 60)
    a = s.ridge(0.72, 0.08, '#261638')
    for x, k in ((0.2, 0.3), (0.78, 0.38)): s.tower(x, s.y_at(a, x) + 0.02, k, '#150b22', '#e0a0ff')
    for x in (0.08, 0.5, 0.62, 0.92): dead_tree(s, x, s.y_at(a, x) + 0.02, 0.26, '#150b22')
    s.water(0.86, '#1c1030', '#d090ff'); s.motes(60, '#e0a0ff', 0.3, 0.9, 3)

def lair_of_beasts(s):
    s.glow(0.5, 0.86, 0.5, '#ff5a1a', 0.75)
    s.peaks(0.7, 0.4, 5, '#3a1810')
    spikes(s, '#1c0c08', 14, 0.34, True)
    a = s.ridge(0.8, 0.05, '#200e0a')
    s.water(0.88, '#ff7a1a', '#ffe08a')
    spikes(s, '#120705', 10, 0.2, False)
    for x in (0.3, 0.68):   # ribs
        for k in range(5):
            s.d.arc([(x + k * 0.012 - 0.03) * SW, 0.6 * SH, (x + k * 0.012 + 0.03) * SW, 0.84 * SH], 180, 300, fill=hexc('#d8c8b0'), width=S * 4)
    s.motes(100, '#ffb060', 0.3, 0.95, 3)

def valley_of_gods(s):
    s.glow(0.5, 0.36, 0.42, '#ffe9a0', 0.85); s.disc(0.5, 0.34, 0.07, '#fffbe6')
    s.peaks(0.66, 0.34, 5, '#c9b48a', '#fffbe6')
    s.haze(0.4, 0.7, '#fff2c8', 80)
    a = s.ridge(0.7, 0.04, '#b89a62')
    temple(s, 0.5, 0.7, 0.3, '#f0e2bc', 7); temple(s, 0.16, 0.72, 0.17, '#d8c69c', 4); temple(s, 0.84, 0.72, 0.17, '#d8c69c', 4)
    s.ridge(0.82, 0.03, '#8a7244')
    for x in (0.3, 0.7): column(s, x, 0.93, 0.3, '#5a4a2c', 0.026)
    s.ridge(0.94, 0.02, '#4a3c22'); s.motes(60, '#fff2c8', 0.2, 0.9, 3)


# ---------------------------------------------------------------- raids

def reckoning_of_the_gods(s):
    s.stars(100, '#fff0c8', 0.4); s.glow(0.5, 0.3, 0.4, '#e8b040', 0.6)
    for x in (0.24, 0.5, 0.78): bolt(s, x, 0.0, 0.52, '#fff4c0')
    s.peaks(0.66, 0.36, 5, '#3a3350')
    s.haze(0.42, 0.7, '#c8a868', 60)
    a = s.ridge(0.72, 0.04, '#2a2438')
    temple(s, 0.5, 0.72, 0.36, '#15111f', 8)
    s.glow(0.5, 0.6, 0.1, '#ffe08a', 0.8)
    for x in (0.14, 0.86): column(s, x, 0.9, 0.42, '#0c0914', 0.03)
    s.ridge(0.92, 0.02, '#07050c'); s.motes(80, '#ffe08a', 0.2, 0.9, 3)

def guardians_of_the_citadel(s):
    s.glow(0.5, 0.5, 0.4, '#f08a3a', 0.6)
    s.peaks(0.64, 0.3, 6, '#3c3a52')
    a = s.ridge(0.7, 0.04, '#2a2a3e')
    for x, k in ((0.14, 0.42), (0.38, 0.5), (0.62, 0.5), (0.86, 0.42)): s.tower(x, 0.74, k, '#171726', '#ffd08a')
    s.wall(0, 1, 0.74, 0.2, '#171726')
    s.d.pieslice([0.44 * SW, 0.6 * SH, 0.56 * SW, 0.88 * SH], 180, 360, fill=hexc('#0a0a12'))
    s.d.rectangle([0.44 * SW, 0.74 * SH, 0.56 * SW, 0.76 * SH], fill=hexc('#0a0a12'))
    b = s.ridge(0.86, 0.03, '#0e0e18')
    for x in (0.08, 0.2, 0.3, 0.7, 0.8, 0.92):   # the attackers' banners
        s.post(x, 0.92, 0.2, '#07070c', 0.004)
        s.d.polygon([(x * SW, 0.72 * SH), ((x + 0.03) * SW, 0.74 * SH), (x * SW, 0.77 * SH)], fill=hexc('#b03a2a'))
    s.motes(80, '#ffb070', 0.2, 0.9, 3)

def bloodmoon_massacre(s):
    s.stars(80, '#ffd0c8', 0.5); s.glow(0.5, 0.32, 0.36, '#d81a1a', 0.75); s.disc(0.5, 0.32, 0.11, '#e84a3a'); s.disc(0.47, 0.3, 0.02, '#c83a2c')
    s.peaks(0.66, 0.26, 7, '#3a0c12')
    a = s.ridge(0.72, 0.05, '#24070b')
    for x in (0.12, 0.3, 0.7, 0.88): s.house(x, s.y_at(a, x) + 0.03, 0.15, '#150406', '#0c0203', '#ff7a4a')
    s.haze(0.6, 0.9, '#8a1a1a', 70)
    b = s.ridge(0.86, 0.04, '#0e0304')
    for x in (0.2, 0.4, 0.5, 0.6, 0.8): dead_tree(s, x, s.y_at(b, x) + 0.02, 0.22, '#060102')
    s.motes(90, '#ff6a4a', 0.2, 0.95, 3)


# ---------------------------------------------------------------- smithing, one forge per metal

def forge(metal, glow, sky_note=None):
    def paint(s):
        if sky_note == 'meteor':
            s.stars(140, '#e8dcff', 0.4)
            for x, y in ((0.2, 0.08), (0.62, 0.04), (0.84, 0.16)):
                s.d.line([(x * SW, y * SH), ((x - 0.1) * SW, (y + 0.12) * SH)], fill=hexc('#ffd0a0'), width=S * 3); s.disc(x - 0.1, y + 0.12, 0.008, '#fff0d0')
        elif sky_note == 'stars': s.stars(320, '#dfe6ff', 0.5); s.glow(0.5, 0.2, 0.3, '#3a4ae0', 0.5)
        elif sky_note == 'rift':
            s.stars(160, '#f0d0ff', 0.5); s.glow(0.5, 0.24, 0.2, '#c04ae8', 0.8); s.ring(0.5, 0.24, 0.12, '#f0b0ff', 4, 1.0)
        s.glow(0.5, 0.74, 0.4, glow, 0.6)
        a = s.ridge(0.55, 0.05, '#2c2530'); s.wall(0, 1, 0.56, 0.1, '#221c26')
        s.ridge(0.8, 0.03, '#141017')
        s.furnace(0.14, 0.82, 0.3, '#0e0b10', '#ffb347'); s.smoke(0.14, 0.5, '#8a7f8a', 0.34)
        s.glow(0.42, 0.76, 0.1, glow, 0.7); s.anvil(0.42, 0.82, 0.13, '#0b090d')
        s.glow(0.7, 0.76, 0.13, metal, 0.45); ingots(s, 0.7, 0.82, 0.07, metal, 4)
        shield(s, 0.9, 0.5, 0.2, metal); sword(s, 0.82, 0.6, 0.3, metal)
        s.motes(90, glow, 0.35, 0.85, 3)
    return paint


# ---------------------------------------------------------------- tabs of the other skills

def carpentry_planks(s):
    s.glow(0.3, 0.28, 0.3, '#ffe0a8', 0.7)
    a = s.ridge(0.5, 0.1, '#5f7f5a'); s.forest(a, 36, 0.13, '#4a6a4a')
    b = s.ridge(0.7, 0.05, '#7a5a3c')
    s.house(0.8, s.y_at(b, 0.8) + 0.02, 0.26, '#8a6a44', '#523a24', '#ffe2a0')
    for x in (0.16, 0.36, 0.56): s.planks(x, 0.86, 0.09, '#c79a62', 6)
    s.ridge(0.9, 0.03, '#4a3423'); s.stump(0.68, 0.94, 0.07, '#6b4a30')

def carpentry_storages(s):
    s.glow(0.5, 0.6, 0.4, '#f0b050', 0.55)
    a = s.ridge(0.52, 0.05, '#4a3a2c'); s.wall(0, 1, 0.56, 0.12, '#3a2c22')
    s.ridge(0.82, 0.03, '#221812')
    for x, k in ((0.14, 0.2), (0.3, 0.14), (0.46, 0.22), (0.64, 0.16), (0.82, 0.2)):   # crates and barrels
        cx, by, h = x * SW, 0.84 * SH, k * SH
        s.d.rectangle([cx - h * 0.45, by - h, cx + h * 0.45, by], fill=hexc('#8a6238'))
        s.d.rectangle([cx - h * 0.45, by - h, cx + h * 0.45, by], outline=hexc('#4a3220'), width=S * 5)
        s.d.line([(cx - h * 0.45, by - h), (cx + h * 0.45, by)], fill=hexc('#4a3220'), width=S * 4)
    s.motes(40, '#ffe0a0', 0.3, 0.9, 3)

def crafting_weapons(s):
    s.glow(0.5, 0.5, 0.4, '#d0a0f0', 0.5)
    a = s.ridge(0.55, 0.05, '#40365c'); s.wall(0, 1, 0.56, 0.1, '#332b4a')
    s.ridge(0.82, 0.03, '#1c172a')
    for x, col in ((0.2, '#b8c0d0'), (0.32, '#d8b060'), (0.44, '#8ad0e8'), (0.56, '#c080e8'), (0.68, '#e87a6a'), (0.8, '#e8e8f0')):
        s.glow(x, 0.6, 0.06, col, 0.35); sword(s, x, 0.82, 0.4, col)
    s.motes(60, '#e0c8ff', 0.3, 0.85, 3)

def crafting_leather(s):
    s.glow(0.7, 0.3, 0.28, '#ffd8a0', 0.7)
    a = s.ridge(0.52, 0.1, '#7a6a4a'); s.forest(a, 16, 0.12, '#5f5438', 'round')
    b = s.ridge(0.74, 0.04, '#5a4630')
    for x in (0.2, 0.5, 0.8):   # hides stretched on frames
        for dx in (-0.07, 0.07): s.post(x + dx, 0.84, 0.3, '#2a1c12', 0.008)
        s.rope(x - 0.07, 0.54, x + 0.07, 0.54, 0, '#2a1c12', 4)
        s.d.polygon([((x - 0.055) * SW, 0.57 * SH), ((x + 0.055) * SW, 0.57 * SH), ((x + 0.045) * SW, 0.76 * SH), (x * SW, 0.8 * SH), ((x - 0.045) * SW, 0.76 * SH)],
                    fill=hexc(s.r.choice(['#b07a44', '#c08a3a', '#8a5a34'])))
    s.ridge(0.9, 0.03, '#2a1c12')

def crafting_ammunition(s):
    s.glow(0.24, 0.26, 0.26, '#fff0c0', 0.7); s.disc(0.24, 0.26, 0.045, '#fff8e0')
    a = s.ridge(0.52, 0.1, '#6a8f5a'); s.forest(a, 30, 0.11, '#527548')
    b = s.ridge(0.72, 0.05, '#4a6a40')
    for x in (0.66, 0.84):   # targets
        cx, cy = x * SW, 0.6 * SH
        for rr, col in ((0.07, '#f0e8d8'), (0.05, '#c04a3a'), (0.03, '#f0e8d8'), (0.012, '#c04a3a')):
            s.d.ellipse([cx - rr * SH, cy - rr * SH, cx + rr * SH, cy + rr * SH], fill=hexc(col))
        s.post(x, 0.76, 0.1, '#3a2a1c', 0.006)
    for x in (0.14, 0.26, 0.38): bow_rack(s, x, 0.88, 0.26, '#2a1c12')
    s.ridge(0.92, 0.03, '#22331e')

def crafting_fabric(s):
    s.stars(120, '#f0e0ff', 0.5); s.glow(0.5, 0.4, 0.34, '#a070e0', 0.55)
    a = s.ridge(0.56, 0.08, '#3a2c5c'); s.forest(a, 20, 0.1, '#2c2148')
    b = s.ridge(0.76, 0.04, '#22183a')
    s.rope(0.08, 0.5, 0.92, 0.5, 0.05, '#120c20', 3)
    for i, col in enumerate(('#b85ac0', '#5a7ac8', '#c85a7a', '#5ab8a0', '#c8a05a', '#8a5ac8')):   # robes on a line
        x = 0.16 + i * 0.136; y = 0.5 + math.sin((x - 0.08) / 0.84 * math.pi) * 0.05
        s.d.polygon([((x - 0.03) * SW, y * SH), ((x + 0.03) * SW, y * SH), ((x + 0.045) * SW, (y + 0.2) * SH), ((x - 0.045) * SW, (y + 0.2) * SH)], fill=hexc(col))
    for x in (0.08, 0.92): s.post(x, 0.86, 0.38, '#120c20', 0.008)
    s.ridge(0.9, 0.03, '#120c20'); s.motes(60, '#e0c0ff', 0.2, 0.9, 3)

def crafting_ingredients(s):
    s.glow(0.5, 0.7, 0.4, '#5ad0c0', 0.5)
    a = s.ridge(0.55, 0.06, '#2c4650'); s.wall(0, 1, 0.56, 0.1, '#223840')
    s.ridge(0.82, 0.03, '#12222a')
    s.d.rectangle([0.14 * SW, 0.7 * SH, 0.86 * SW, 0.74 * SH], fill=hexc('#4a3626'))
    for x in (0.17, 0.83): s.post(x, 0.9, 0.18, '#2c1f14', 0.014)
    for x, col in ((0.26, '#2a2a34'), (0.4, '#58c7e8'), (0.6, '#3ad0a0')): s.glow(x, 0.64, 0.06, col, 0.4); s.crystal(x, 0.7, 0.09, col)
    for x, col in ((0.5, '#8a8a9a'), (0.72, '#5ae8c0')): s.bottle(x, 0.7, 0.08, '#d0e8e8', col)
    s.motes(60, '#a0f0e0', 0.3, 0.85, 3)

def brewing_potions(s):
    s.stars(90, '#d6ffe6', 0.45); s.glow(0.5, 0.7, 0.38, '#46e09a', 0.6)
    a = s.ridge(0.5, 0.12, '#2c4a4a'); s.forest(a, 26, 0.13, '#213a3c')
    s.ridge(0.8, 0.03, '#122022')
    s.cauldron(0.5, 0.84, 0.2, '#0b1415', '#5cf0a8'); s.smoke(0.5, 0.66, '#9af0c0', 0.4)
    for i, col in enumerate(('#e85a8a', '#5ac8e8', '#e8c85a', '#b05ae8', '#5ae88a', '#e88a5a', '#5a8ae8', '#e85ad0')):
        s.bottle(0.1 + i * 0.045 if i < 4 else 0.58 + i * 0.045, 0.9, 0.08 + (i % 3) * 0.02, '#cfe8e8', col)
    s.motes(90, '#8affc0', 0.2, 0.85, 4)

def brewing_raid(s):
    s.stars(140, '#ffe0e0', 0.5); s.glow(0.5, 0.66, 0.4, '#e04a6a', 0.55)
    s.peaks(0.64, 0.3, 6, '#3a1c34')
    a = s.ridge(0.72, 0.05, '#28122a')
    for x in (0.2, 0.8): s.monolith(x, s.y_at(a, x) + 0.02, 0.3, '#12070f', '#ff9ab0')
    s.ridge(0.82, 0.03, '#170a18')
    s.cauldron(0.5, 0.86, 0.2, '#0c0509', '#ff6a8a'); s.smoke(0.5, 0.68, '#ffa0b8', 0.4)
    for x, col in ((0.3, '#e85a5a'), (0.36, '#5ae87a'), (0.64, '#5a8ae8'), (0.7, '#e8c85a')): shield(s, x, 0.84, 0.1, col)
    s.motes(90, '#ff9ab0', 0.2, 0.85, 4)

def cooking_fish(s):
    s.glow(0.5, 0.5, 0.34, '#ffb37a', 0.8); s.disc(0.5, 0.48, 0.05, '#ffe2b8')
    a = s.ridge(0.5, 0.07, '#4a5d7e'); s.water(0.56, '#2b5878', '#ffd9b0')
    b = s.ridge(0.8, 0.04, '#2a2018')
    campfire(s, 0.5, 0.86, 0.1)
    for x in (0.4, 0.6): s.post(x, 0.86, 0.14, '#1a120c', 0.006)
    s.rope(0.4, 0.72, 0.6, 0.72, 0, '#1a120c', 3)
    for x in (0.45, 0.5, 0.55): fish_shape(s, x, 0.745, 0.022, '#d8b890')
    s.boat(0.82, 0.62, 0.035, '#1c2433', '#e6e0d0')

def cooking_meat(s):
    s.glow(0.5, 0.8, 0.4, '#ff8a3a', 0.7)
    a = s.ridge(0.5, 0.1, '#4a342c'); s.forest(a, 22, 0.13, '#3a2822')
    s.house(0.8, 0.76, 0.26, '#5a3a2c', '#2c1a14', '#ffd08a'); s.smoke(0.86, 0.48, '#d8c8b8', 0.3)
    b = s.ridge(0.8, 0.03, '#221612')
    campfire(s, 0.4, 0.88, 0.12)
    for x in (0.28, 0.52): s.post(x, 0.88, 0.2, '#120c08', 0.008)
    s.rope(0.28, 0.69, 0.52, 0.69, 0, '#120c08', 4)
    s.d.ellipse([0.35 * SW, 0.66 * SH, 0.45 * SW, 0.73 * SH], fill=hexc('#8a4a2c'))
    s.motes(50, '#ffc080', 0.4, 0.85, 3)

def cooking_dishes(s):
    s.glow(0.5, 0.56, 0.44, '#ffc070', 0.6)
    a = s.ridge(0.5, 0.04, '#5a4034'); s.wall(0, 1, 0.52, 0.08, '#4a3228')
    for x in (0.12, 0.34, 0.66, 0.88):   # warm windows
        s.glow(x, 0.34, 0.06, '#ffe2a0', 0.5); s.d.rectangle([(x - 0.03) * SW, 0.28 * SH, (x + 0.03) * SW, 0.4 * SH], fill=hexc('#ffe2a0'))
    s.ridge(0.8, 0.02, '#2a1c16')
    s.d.rectangle([0.1 * SW, 0.72 * SH, 0.9 * SW, 0.76 * SH], fill=hexc('#6a4a32'))
    for x in (0.14, 0.86): s.post(x, 0.92, 0.18, '#3a281c', 0.016)
    for x, col in ((0.24, '#e8a04a'), (0.42, '#c0563a'), (0.6, '#8ac05a'), (0.78, '#e8d08a')):   # dishes
        s.d.ellipse([(x - 0.05) * SW, 0.69 * SH, (x + 0.05) * SW, 0.73 * SH], fill=hexc('#e8e0d0'))
        s.d.pieslice([(x - 0.038) * SW, 0.64 * SH, (x + 0.038) * SW, 0.75 * SH], 180, 360, fill=hexc(col)); s.smoke(x, 0.63, '#f0e8e0', 0.14)

def foraging_wild(s):
    s.glow(0.3, 0.2, 0.3, '#f6f3b0', 0.6)
    a = s.ridge(0.5, 0.14, '#5f8f5a'); s.forest(a, 30, 0.14, '#4c7a4a', 'round')
    s.haze(0.4, 0.7, '#e8f4c8', 55)
    b = s.ridge(0.68, 0.1, '#3c6a3c'); s.forest(b, 16, 0.24, '#2d5630', 'round')
    c = s.ridge(0.85, 0.05, '#1f3d24')
    for x in (0.08, 0.16, 0.3, 0.44, 0.58, 0.7, 0.86):
        y = s.y_at(c, x) + 0.02
        if s.r.random() < 0.5: s.mushroom(x, y, 0.06, s.r.choice(['#c94f3d', '#d9893a', '#b8457a']))
        else:
            s.disc(x, y - 0.03, 0.03, '#2a5a2c')
            for dx, dy in ((-0.012, -0.03), (0.01, -0.04), (0.0, -0.018)): s.disc(x + dx, y + dy, 0.007, s.r.choice(['#5a6ae8', '#e85a7a']))
    s.motes(60, '#f8ffb0', 0.35, 0.9, 3)

def foraging_raid(s):
    s.stars(120, '#e0ffe8', 0.5); s.glow(0.5, 0.5, 0.36, '#3ad08a', 0.5)
    a = s.ridge(0.54, 0.12, '#244a44'); s.forest(a, 28, 0.14, '#1b3a36')
    s.haze(0.45, 0.75, '#7ad0b0', 55)
    b = s.ridge(0.74, 0.06, '#143028')
    for x in (0.3, 0.7): s.monolith(x, s.y_at(b, x) + 0.02, 0.3, '#0a1a16', '#8affc8')
    c = s.ridge(0.88, 0.04, '#0a1814')
    for x, col in ((0.14, '#e85a5a'), (0.4, '#5ae87a'), (0.5, '#5a8ae8'), (0.6, '#e8c85a'), (0.86, '#c05ae8')):   # glowing seeds
        s.glow(x, 0.86, 0.05, col, 0.5); s.disc(x, 0.87, 0.012, col)
    s.motes(80, '#a0ffd0', 0.3, 0.9, 3)

def farming_crops(s):
    s.glow(0.2, 0.25, 0.28, '#fff1b0', 0.8); s.disc(0.2, 0.25, 0.05, '#fff6d6')
    a = s.ridge(0.5, 0.08, '#7c9d58'); s.forest(a, 14, 0.09, '#5b7d47', 'round')
    s.house(0.76, s.y_at(a, 0.76) + 0.01, 0.13, '#8a3f33', '#5a2a24', '#ffe9a0')
    s.ridge(0.6, 0.03, '#6a8a3c'); s.rows(0.6, '#3f5a26', 18)
    for i in range(40):   # crops along the rows
        t = s.r.random(); y = 0.64 + t * 0.3; x = 0.5 + (s.r.random() - 0.5) * (0.3 + t * 1.2)
        s.disc(x, y, 0.006 + t * 0.012, s.r.choice(['#e85a3a', '#f0a030', '#8ad04a', '#d04a6a']))
    for x in [i / 12 for i in range(13)]: s.post(x, 0.98, 0.05, '#4a3423', 0.006)

def farming_raid(s):
    s.stars(120, '#ffe8f0', 0.5); s.glow(0.76, 0.24, 0.22, '#e0c0ff', 0.6); s.disc(0.76, 0.24, 0.05, '#f4e8ff')
    a = s.ridge(0.52, 0.08, '#3a3a66'); s.forest(a, 16, 0.1, '#2c2c52', 'round')
    s.ridge(0.6, 0.03, '#2a3a4a'); s.rows(0.6, '#161e2a', 18)
    for i in range(46):   # glowing herbs
        t = s.r.random(); y = 0.64 + t * 0.3; x = 0.5 + (s.r.random() - 0.5) * (0.3 + t * 1.2)
        col = s.r.choice(['#e85a5a', '#5ae87a', '#5a8ae8', '#e8c85a'])
        s.glow(x, y, 0.02 + t * 0.02, col, 0.3); s.disc(x, y, 0.004 + t * 0.008, col)
    for x in (0.1, 0.9): s.monolith(x, 0.7, 0.26, '#10101e', '#c0a0ff')

def invocation_sites(s):
    s.glow(0.7, 0.3, 0.3, '#ffd090', 0.75); s.disc(0.7, 0.3, 0.055, '#fff0d0')
    for x, w, h in ((0.24, 0.2, 0.3), (0.62, 0.12, 0.18)):   # pyramids
        s.d.polygon([((x - w) * SW, 0.64 * SH), (x * SW, (0.64 - h) * SH), ((x + w) * SW, 0.64 * SH)], fill=hexc('#c09a5a'))
        s.d.polygon([(x * SW, (0.64 - h) * SH), ((x + w) * SW, 0.64 * SH), ((x + w * 0.2) * SW, 0.64 * SH)], fill=hexc('#9a7840'))
    s.haze(0.44, 0.68, '#f4dcb0', 60)
    a = s.ridge(0.64, 0.04, '#b08a4a')
    b = s.ridge(0.78, 0.05, '#8a6a36')
    for x in (0.4, 0.5, 0.86): column(s, x, s.y_at(b, x) + 0.02, 0.2 + s.r.random() * 0.1, '#5a4424', 0.02)
    s.d.rectangle([0.6 * SW, 0.84 * SH, 0.78 * SW, 0.9 * SH], fill=hexc('#2a1e10'))   # the dig
    for x in (0.6, 0.78): s.post(x, 0.84, 0.1, '#3a2a18', 0.006)
    s.rope(0.6, 0.74, 0.78, 0.74, 0.01, '#3a2a18', 3); s.ridge(0.93, 0.02, '#4a3820')

def invocation_rituals(s):
    s.stars(180, '#ffe0d0', 0.6); s.glow(0.5, 0.36, 0.3, '#d8402a', 0.7); s.disc(0.5, 0.36, 0.07, '#ffd8c0')
    s.peaks(0.66, 0.34, 6, '#3a1820')
    a = s.ridge(0.78, 0.05, '#1f0c12')
    for x, k in ((0.14, 0.24), (0.28, 0.32), (0.72, 0.32), (0.86, 0.24)): s.monolith(x, s.y_at(a, x) + 0.02, k, '#120609', '#ff8a5a')
    s.glow(0.5, 0.82, 0.14, '#ff6a3a', 0.7)
    for rr in (0.07, 0.13, 0.19): s.ring(0.5, 0.86, rr, '#ffb090', 3)
    campfire(s, 0.5, 0.86, 0.07); s.motes(110, '#ffb090', 0.25, 0.9, 3)

def itemcreation_equipment(s):
    s.glow(0.5, 0.5, 0.4, '#ffd27a', 0.55)
    a = s.ridge(0.55, 0.08, '#4a4660'); s.wall(0, 1, 0.6, 0.12, '#38344c')
    s.ridge(0.82, 0.03, '#221f30')
    for x, col in ((0.2, '#e85a5a'), (0.4, '#5ab0e8'), (0.6, '#e8c85a'), (0.8, '#8ae85a')):
        s.glow(x, 0.56, 0.08, col, 0.35); shield(s, x, 0.56, 0.2, col)
    for x in (0.3, 0.5, 0.7): sword(s, x, 0.84, 0.3, '#d8dde6')
    s.motes(70, '#ffe2a0', 0.3, 0.85, 3)

def itemcreation_invocation(s):
    s.stars(140, '#ffe0d0', 0.5); s.glow(0.5, 0.5, 0.4, '#e0603a', 0.55)
    a = s.ridge(0.56, 0.08, '#3a2028'); s.wall(0, 1, 0.6, 0.12, '#2c161c')
    s.ridge(0.82, 0.03, '#180a0e')
    for x, col in ((0.24, '#f0c040'), (0.5, '#ff8a5a'), (0.76, '#f0c040')):
        s.glow(x, 0.56, 0.09, col, 0.4); shield(s, x, 0.56, 0.22, col)
    for x in (0.12, 0.88): s.monolith(x, 0.86, 0.34, '#0c0406', '#ff8a5a')
    for rr in (0.08, 0.14): s.ring(0.5, 0.88, rr, '#ffb090', 3)
    s.motes(90, '#ffb090', 0.3, 0.9, 3)


# file names (first is the main one, the rest are other names the same tab may have), sky top, sky bottom, painter
TABS = [
    (['combat_woods', 'combat_tab1'], '#6aa0b8', '#e8f0b8', woods),
    (['combat_cave', 'combat_tab2'], '#0e0c0a', '#3a2a1c', cave),
    (['combat_wilderness', 'combat_tab3'], '#6a9ac8', '#f4d8a8', wilderness),
    (['combat_haunted_graveyard', 'combat_tab4'], '#0a0e22', '#2a3460', haunted_graveyard),
    (['combat_uncharted_grounds', 'combat_tab5'], '#120a24', '#4a2a6a', uncharted_grounds),
    (['combat_lair_of_beasts', 'combat_tab6'], '#140806', '#6a2010', lair_of_beasts),
    (['combat_valley_of_gods', 'combat_tab7'], '#7ab0d8', '#fff0c8', valley_of_gods),
    (['raids_reckoningofthegods', 'raids_tab1'], '#141026', '#6a5030', reckoning_of_the_gods),
    (['raids_guardiansofthecitadel', 'raids_tab2'], '#14121e', '#7a3a24', guardians_of_the_citadel),
    (['raids_bloodmoonmassacre', 'raids_tab3'], '#0e0204', '#5a0c10', bloodmoon_massacre),
    (['smithing_bronze'], '#140c0c', '#4a2a18', forge('#cd7f32', '#ff8a3a')),
    (['smithing_iron'], '#101014', '#3a3a44', forge('#8a8f98', '#ff9a4a')),
    (['smithing_silver'], '#0e1016', '#3c4658', forge('#d8dde6', '#cfe0ff')),
    (['smithing_steel'], '#0c1018', '#2c3c50', forge('#9fb0c4', '#8ac0ff')),
    (['smithing_gold'], '#161006', '#5a4014', forge('#f0c040', '#ffd060')),
    (['smithing_platinum'], '#0c1416', '#2c4a4e', forge('#cfe8e8', '#a0f0f0')),
    (['smithing_meteorite'], '#0c0818', '#3a2460', forge('#8a6ad0', '#c0a0ff', 'meteor')),
    (['smithing_diamond'], '#06121a', '#124a60', forge('#8ae8ff', '#b0f4ff')),
    (['smithing_titanium'], '#0a0e16', '#26384e', forge('#6f8faf', '#70b0f0')),
    (['smithing_astronomical'], '#04061a', '#141e60', forge('#5a6cff', '#8a9aff', 'stars')),
    (['smithing_otherworldly'], '#0c0416', '#3c1456', forge('#c04ae8', '#e090ff', 'rift')),
    (['carpentry_planks', 'carpentry_tab1'], '#6a94a8', '#f0d0a0', carpentry_planks),
    (['carpentry_storages', 'carpentry_tab2'], '#2a1e18', '#6a4a30', carpentry_storages),
    (['crafting_tab1', 'crafting_weapons', 'crafting_weapon'], '#1c1830', '#5a4a7a', crafting_weapons),
    (['crafting_tab2', 'crafting_leather'], '#6a94a8', '#f0d0a0', crafting_leather),
    (['crafting_tab3', 'crafting_ammunition'], '#6ab0e0', '#f4e8c0', crafting_ammunition),
    (['crafting_tab4', 'crafting_fabric'], '#140c2a', '#4a2a70', crafting_fabric),
    (['crafting_tab5', 'crafting_ingredients'], '#0c1a20', '#1f4a50', crafting_ingredients),
    (['brewing_tab1', 'brewing_potions'], '#0a1a1c', '#1f4a44', brewing_potions),
    (['brewing_tab2'], '#160a16', '#5a1c3a', brewing_raid),
    (['cooking_tab1', 'cooking_fish'], '#3a4a7a', '#f09a70', cooking_fish),
    (['cooking_tab2', 'cooking_meat'], '#2a1c24', '#8a4a34', cooking_meat),
    (['cooking_tab3', 'cooking_dishes'], '#2c1c18', '#7a4a30', cooking_dishes),
    (['foraging_tab1'], '#7ab0a0', '#e8f0b8', foraging_wild),
    (['foraging_tab2'], '#081a18', '#1c4a40', foraging_raid),
    (['farming_tab1'], '#6ab0e0', '#f4e8c0', farming_crops),
    (['farming_tab2'], '#0e0e2a', '#3a2a66', farming_raid),
    (['invocation_tab1', 'invocation_archaeological_sites'], '#6a9ac8', '#f4d8a8', invocation_sites),
    (['invocation_tab2', 'invocation_rituals'], '#140608', '#5a1a1c', invocation_rituals),
    (['itemcreation_tab1'], '#1c1a2c', '#5a4a5c', itemcreation_equipment),
    (['itemcreation_tab2', 'itemcreation_invocation'], '#160a0e', '#5a2420', itemcreation_invocation),
]

if __name__ == '__main__':
    out = os.path.join(sys.argv[1], 'backgrounds')
    os.makedirs(out, exist_ok=True)
    thumbs = []
    for index, (names, top, bottom, paint) in enumerate(TABS):
        scene = Scene(5000 + index, top, bottom)
        paint(scene)
        image = scene.finish()
        first = os.path.join(out, names[0] + '.jpg')
        image.save(first, quality=88)
        for other in names[1:]: shutil.copyfile(first, os.path.join(out, other + '.jpg'))
        thumbs.append((names[0], image.resize((480, 270), Image.LANCZOS)))
        print('drew', names[0])

    # The smelting tab inside smithing uses the smelting screen's picture.
    smelting = os.path.join(out, 'smelting.jpg')
    if os.path.exists(smelting): shutil.copyfile(smelting, os.path.join(out, 'smithing_smelting.jpg'))

    with open(os.path.join(out, 'info.txt'), 'w') as f:
        f.write('A wallpaper per screen and, where a screen has tabs, per tab. All drawn by the scripts\n'
                'make_skill_wallpapers.py and make_tab_wallpapers.py (no outside pictures).\n\n'
                'Screens: <screen>.jpg, for example woodcutting.jpg. default.jpg is used when a screen has none.\n'
                "Tabs: <screen>_<tab>.jpg, where <tab> is the tab's English name in lower case with _ for\n"
                'spaces (combat_haunted_graveyard.jpg, smithing_bronze.jpg) or tabN for the Nth tab\n'
                '(cooking_tab2.jpg). Some pictures are here under both names. A tab without a picture uses\n'
                "its screen's. The game's log says which names each tab answers to the first time you open it.\n\n"
                'Replace any picture with your own, keeping the file name. PNG and JPG both work.\n')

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
