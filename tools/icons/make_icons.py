"""Makes every Nixie icon from the master image and the drawn small-size glyph (Pillow only).

    backend\\.venv\\Scripts\\python.exe -I tools\\icons\\make_icons.py
        [--tv-res <nixie-tv>\\app\\src\\nixie\\res] [--sheet <file.png>] [--previews <folder>] [--social <folder>]
        [--out <folder>] [--installer <folder>]

Writes, into this checkout (with --out elsewhere, a preview: the icons, the small SVGs and the installer's panels all go
under --out, and nothing committed is touched; --installer names the panels' folder outright):
  ui/FluentFin/Assets/Nixie-<size>.png   16 20 24 32 40 48 64 128 256
  ui/FluentFin/Assets/Nixie.ico          16 20 24 32 40 48 64 256 (PNG entries)
  ui/FluentFin/Assets/Square44x44Logo*.png and StoreLogo*.png   the package manifest's logos (names and sizes unchanged)
  tools/icons/small-<size>.svg           the 16, 20, 24 and 32 px designs as SVG: the same shapes this script draws
  tools/release/installer/panel-dialog.png  164 x 312   the installer's side panel (make-installer-art.ps1 lays it on
                                                       the welcome and finish pages)
  tools/release/installer/panel-banner.png  80 x 58     the tube's block at the right of the installer's banner
With --tv-res (the TV repository's app/src/nixie/res): the launcher icon's foreground (mipmap-*dpi/
ic_launcher_foreground.png), its background (drawable/ic_launcher_background.xml, a vector) and the banner
(drawable-xhdpi/nixie_banner.png). --sheet writes the contact sheet; --previews the owner's previews; --social the two
1280 x 640 social previews.

The master (nixie-master.webp, 2000 x 2000, the owner's art of 2026-12-06): an orange two-line neon N in a glass nixie
tube on a black stand, on a dark navy radial background. The review's fixes (briefs\\1122-logo-brief.md):
  1. cropped so the tube (dome to stand) fills 80% of the icon's height, centred;
  2. on a rounded plate (the master's own background and glow) with see-through corners;
  3. a brighter glass rim, so the outline still reads at 48 and 64 px (lit from the upper left, soft, never white);
  4. 16, 20, 24 and 32 px drawn on the pixel grid (SMALL below): one thicker N, orange with a bright core, and the
     tube as one-pixel lines (the dome) and one or two rows (the stand);
  5. 40, 48, 64, 128 and 256 px (and the manifest's in-between sizes) from the cropped master, sharpened for their size.
Every drawn shape is drawn 8x larger and box-filtered down, so an edge on a pixel boundary stays sharp.

1.13 brand (the owner's "3 plus 4", 2026-12-09): the plate is warm charcoal, the app's dark surface family, #221B17 at the
icon's top to #17110E at its foot (PLATE_TOP, PLATE_BOTTOM), no longer the master's navy. The master keeps its glow: its
navy background is taken out row by row and the plate put in, the glow added back on top in linear light (warm_master),
and the black stand is kept as drawn. The N's glow (ORANGE) is Nixie's default accent, and the app recolors the tube to the
accent a user picks (ui/FluentFin.Core/Theming/TubeTint.cs: hue and chroma moved where a pixel has color, the plate left
alone), so the plate holds almost no color of its own: its OKLCH chroma stays under TubeTint's threshold, TINT_FROM (main
checks it). The installer's side panel and banner block are drawn here too, from the same master (installer_panels).
"""
import argparse
import io
import math
import os
import struct

from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
MASTER = os.path.join(HERE, "nixie-master.webp")
ASSETS = os.path.join(REPO, "ui", "FluentFin", "Assets")
MONOTON = os.path.join(ASSETS, "Fonts", "Monoton-Regular.ttf")

# --- the master's tube, in its pixels (measured on the 2026-12-06 master) -----------------------------------------------
CX = 1000.0                      # the tube's axis
TUBE_TOP, TUBE_BOTTOM = 323.0, 1666.0  # the dome's outer edge, the stand's foot
RIM_HALF, RIM_TOP = 376.75, 328.0  # the glass edge's centre line: its distance from the axis, its top
DOME_CY = RIM_TOP + RIM_HALF     # the centre of the dome's half circle
GLASS_FOOT = 1548.0              # where the glass meets the stand
GLASS_OUT = RIM_HALF + 5.0       # the glass edge's outer side
STAND = [(617.0, 1515.0, 1383.0, 1600.0, 36.0), (693.0, 1590.0, 1307.0, 1666.0, 30.0)]  # x0 y0 x1 y1 corner radius
MID_Y = (TUBE_TOP + TUBE_BOTTOM) / 2
# the icon's crop: the tube fills 80% of the icon's height
SPAN = (TUBE_BOTTOM - TUBE_TOP) / 0.80
CROP = (CX - SPAN / 2, MID_Y - SPAN / 2, CX + SPAN / 2, MID_Y + SPAN / 2)
# the master's own background, top to bottom (its left edge, away from the glow): what warm_master takes out
NAVY = [(0.0, (18, 21, 29)), (0.10, (15, 19, 27)), (0.25, (13, 16, 24)), (0.45, (11, 13, 17)), (0.65, (9, 11, 15)),
        (0.80, (5, 7, 11)), (0.90, (2, 4, 6)), (1.0, (1, 2, 3))]
# 1.13 brand: the plate, warm charcoal, from the icon's top edge to its foot (held beyond them), by the master's rows (0..1)
PLATE_TOP = (0x22, 0x1B, 0x17)
PLATE_BOTTOM = (0x17, 0x11, 0x0E)
PLATE = [(0.0, PLATE_TOP), (CROP[1] / 2000, PLATE_TOP), (CROP[3] / 2000, PLATE_BOTTOM), (1.0, PLATE_BOTTOM)]

RIM_RGB = (255, 236, 214)        # the brighter glass edge: a warm white, always partly transparent
LIP_RGB = (176, 160, 146)        # the plate's lit inner edge (it separates the plate from a dark taskbar); 1.13: warm grey
ORANGE = (255, 128, 28)          # the N's tube, from the master
CORE = (255, 228, 160)           # the N's bright core
GLOW = (255, 112, 20)

SS = 8  # supersampling for drawn shapes

# 1.13 brand: TubeTint.cs leaves a pixel whose OKLCH chroma is under this alone (the plate); keep the two in step
TINT_FROM = 0.014
INSTALLER = os.path.join(REPO, "tools", "release", "installer")

ICON_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
MANIFEST = {
    "Square44x44Logo.altform-lightunplated_targetsize-24.png": 24,
    "Square44x44Logo.altform-lightunplated_targetsize-32.png": 32,
    "Square44x44Logo.altform-unplated_targetsize-24.png": 24,
    "Square44x44Logo.altform-unplated_targetsize-32.png": 32,
    "Square44x44Logo.scale-125.png": 55,
    "Square44x44Logo.scale-150.png": 66,
    "Square44x44Logo.targetsize-24.png": 24,
    "Square44x44Logo.targetsize-32.png": 32,
    "StoreLogo.scale-125.png": 63,
    "StoreLogo.scale-150.png": 75,
}


# --- helpers -------------------------------------------------------------------------------------------------------------
def down(img, factor):
    """Box-filters an RGBA image down (premultiplied, so transparent edges keep their colour)."""
    return img.convert("RGBa").reduce(factor).convert("RGBA")


def scale_mask(mask, k):
    return mask.point(lambda v: min(255, round(v * k)))


def over(base, rgb, mask, opacity=1.0):
    """Paints rgb over base through mask (L) at opacity."""
    layer = Image.new("RGBA", base.size, rgb + (0,))
    layer.putalpha(mask if opacity == 1.0 else scale_mask(mask, opacity))
    return Image.alpha_composite(base, layer)


def ramp(size, a0, a1, vertical=True):
    """An L mask going from a0 to a1 (0..1) top to bottom (or left to right)."""
    g = Image.linear_gradient("L")
    if not vertical:
        g = g.rotate(90, expand=True).transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    g = g.resize(size, Image.BILINEAR)
    return g.point(lambda v: round(255 * (a0 + (a1 - a0) * v / 255)))


def radial(size, cx, cy, rx, ry, stops):
    """An L mask with alpha by distance from (cx, cy), stops = [(r 0..1, alpha 0..1)], r relative to (rx, ry)."""
    w, h = size
    out = Image.new("L", size, 0)
    px = out.load()
    for y in range(h):
        dy = (y + 0.5 - cy) / ry
        for x in range(w):
            dx = (x + 0.5 - cx) / rx
            px[x, y] = round(255 * interp(stops, math.hypot(dx, dy)))
    return out


def interp(stops, t):
    if t <= stops[0][0]:
        return stops[0][1]
    for (t0, v0), (t1, v1) in zip(stops, stops[1:]):
        if t <= t1:
            return v0 + (v1 - v0) * (t - t0) / (t1 - t0)
    return stops[-1][1]


def interp_rgb(stops, t):
    return tuple(round(interp([(s, c[i]) for s, c in stops], t)) for i in range(3))


def plate_field(size, top=0.0, bottom=1.0):
    """The plate (PLATE): rows from top to bottom of the master's height (0..1)."""
    w, h = size
    col = Image.new("RGB", (1, h))
    for y in range(h):
        col.putpixel((0, y), interp_rgb(PLATE, top + (bottom - top) * (y + 0.5) / h))
    return col.resize((w, h), Image.NEAREST).convert("RGBA")


def _lin(v):
    v /= 255.0
    return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4


def _enc(x):
    x = min(1.0, max(0.0, x))
    v = 12.92 * x if x <= 0.0031308 else 1.055 * x ** (1 / 2.4) - 0.055
    return round(v * 255)


def warm_master(master):
    """1.13 brand: the master on the warm plate. Each row's navy (the mean of the master's two edges, away from the glow,
    smoothed over 49 rows) is taken out and that row's plate put in, in linear light; what the master has beyond its navy
    (the glow, the glass's light, the N) is added back on top, so the glow keeps its shape and strength. The stand is black
    and opaque, not lit background: it stays as the master drew it."""
    master = master.convert("RGB")
    w, h = master.size
    lin = [_lin(v) for v in range(256)]
    px = master.load()
    edges = list(range(0, 80)) + list(range(w - 80, w))
    raw = []
    for y in range(h):
        raw.append([sum(lin[px[x, y][i]] for x in edges) / len(edges) for i in range(3)])
    k = 24
    out = Image.new("RGB", (w, h))
    for y in range(h):
        lo, hi = max(0, y - k), min(h, y + k + 1)
        bg = [sum(raw[j][i] for j in range(lo, hi)) / (hi - lo) for i in range(3)]
        plate = [lin[c] for c in interp_rgb(PLATE, (y + 0.5) / h)]
        luts = []
        for i in range(3):
            luts += [_enc(plate[i] + max(0.0, lin[v] - bg[i])) for v in range(256)]
        out.paste(master.crop((0, y, w, y + 1)).point(luts), (0, y))
    stand = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(stand)
    for x0, y0, x1, y1, r in STAND:
        d.rounded_rectangle((x0, y0, x1, y1), radius=r, fill=255)
    return Image.composite(master, out, stand.filter(ImageFilter.GaussianBlur(2))).convert("RGBA")


def rounded_mask(size, inset, radius, ss=SS):
    n = size * ss
    m = Image.new("L", (n, n), 0)
    ImageDraw.Draw(m).rounded_rectangle((inset * ss, inset * ss, n - inset * ss - 1, n - inset * ss - 1),
                                        radius=radius * ss, fill=255)
    return m.reduce(ss)


def png_bytes(img):
    buf = io.BytesIO()
    img.save(buf, "PNG", optimize=True)
    return buf.getvalue()


# --- framing: the master on a plate field as large as a framing needs (a banner is wider than the master) ---------------
_MASTER = None


def master_image():
    """The master on the warm plate (warm_master), made once."""
    global _MASTER
    if _MASTER is None:
        _MASTER = warm_master(Image.open(MASTER))
    return _MASTER


def frame(size, cx, cy, span_y):
    """The master resized so that span_y master pixels fill the height, centred on (cx, cy) master pixels; beyond the
    master's edges, its own plate continues (its edge is that plate, and a feather hides the seam)."""
    w, h = size
    k = h / span_y
    bx0, by0 = cx - (w / 2) / k, cy - (h / 2) / k
    bx1, by1 = bx0 + w / k, by0 + h / k
    master = master_image()
    mw, mh = master.size
    if bx0 >= 0 and by0 >= 0 and bx1 <= mw and by1 <= mh:
        return master.resize(size, Image.LANCZOS, box=(bx0, by0, bx1, by1))
    fx0, fy0 = math.floor(min(0, bx0)) - 2, math.floor(min(0, by0)) - 2
    fx1, fy1 = math.ceil(max(mw, bx1)) + 2, math.ceil(max(mh, by1)) + 2
    field = plate_field((fx1 - fx0, fy1 - fy0), top=fy0 / mh, bottom=fy1 / mh)
    feather = Image.new("L", (mw, mh), 0)
    d = ImageDraw.Draw(feather)
    steps = 120
    for i in range(steps):
        d.rectangle((i, i, mw - 1 - i, mh - 1 - i), fill=round(255 * (i + 1) / steps))
    field.paste(master, (-fx0, -fy0), feather)
    return field.resize(size, Image.LANCZOS, box=(bx0 - fx0, by0 - fy0, bx1 - fx0, by1 - fy0))


# --- the tube's outline and silhouette, in master pixels -----------------------------------------------------------------
def rim_points(steps=96):
    pts = [(CX - RIM_HALF, GLASS_FOOT), (CX - RIM_HALF, DOME_CY)]
    for i in range(1, steps):
        a = math.pi + math.pi * i / steps
        pts.append((CX + RIM_HALF * math.cos(a), DOME_CY + RIM_HALF * math.sin(a)))
    pts += [(CX + RIM_HALF, DOME_CY), (CX + RIM_HALF, GLASS_FOOT)]
    return pts


def rim_mask(size, to_px, width_px, peak, ss=4):
    """The brighter glass edge for one size: a soft stroke along the glass's edge, strongest on the left and the dome
    (where the master's light catches it), weaker on the right, fading toward the stand."""
    w, h = size
    m = Image.new("L", (w * ss, h * ss), 0)
    pts = [(to_px(x, y)[0] * ss, to_px(x, y)[1] * ss) for x, y in rim_points()]
    ImageDraw.Draw(m).line(pts, fill=255, width=max(1, round(width_px * ss)), joint="curve")
    m = m.filter(ImageFilter.GaussianBlur(0.3 * ss)).reduce(ss)
    left = to_px(CX - RIM_HALF, 0)[0]
    right = to_px(CX + RIM_HALF, 0)[0]
    top = to_px(0, RIM_TOP)[1]
    foot = to_px(0, GLASS_FOOT)[1]
    shade = Image.new("L", size, 0)
    px = shade.load()
    for y in range(h):
        tv = min(1.0, max(0.0, (y + 0.5 - top) / max(1.0, foot - top)))
        for x in range(w):
            th = min(1.0, max(0.0, (x + 0.5 - left) / max(1.0, right - left)))
            px[x, y] = round(255 * peak * (1.0 - 0.45 * th) * (1.0 - 0.55 * tv))
    return ImageChops.multiply(m, shade)


def silhouette_mask(size, to_px, ss=4):
    """The tube's outline filled (glass and stand), for cutting it out of the master."""
    w, h = size
    m = Image.new("L", (w * ss, h * ss), 0)
    d = ImageDraw.Draw(m)

    def p(x, y):
        q = to_px(x, y)
        return q[0] * ss, q[1] * ss

    r = GLASS_OUT
    x0, y0 = p(CX - r, DOME_CY - r)
    x1, y1 = p(CX + r, DOME_CY + r)
    d.ellipse((x0, y0, x1, y1), fill=255)
    a = p(CX - r, DOME_CY)
    b = p(CX + r, GLASS_FOOT + 10)
    d.rectangle((a[0], a[1], b[0], b[1]), fill=255)
    for sx0, sy0, sx1, sy1, sr in STAND:
        a = p(sx0, sy0)
        b = p(sx1, sy1)
        d.rounded_rectangle((a[0], a[1], b[0], b[1]), radius=sr * (b[0] - a[0]) / (sx1 - sx0), fill=255)
    return m.reduce(ss)


# --- 40 px and up: the cropped master -------------------------------------------------------------------------------------
# inset of the plate in px, sharpening (radius, percent), rim (width px, peak alpha), lip width px
LARGE = {
    40: (2, (0.5, 40), (1.0, 0.80), 1),
    48: (2, (0.5, 45), (1.05, 0.80), 1),
    55: (2, (0.6, 65), (1.1, 0.75), 1),
    63: (3, (0.6, 65), (1.15, 0.72), 1),
    64: (3, (0.6, 65), (1.15, 0.72), 1),
    66: (3, (0.6, 65), (1.2, 0.70), 1),
    75: (3, (0.7, 60), (1.25, 0.68), 1),
    128: (6, (0.8, 55), (1.6, 0.60), 1.5),
    256: (12, (1.0, 45), (2.4, 0.55), 2),
}


def large_icon(size):
    inset, (sr, sp), (rw, rp), lip = LARGE[size]
    k = size / SPAN

    def to_px(x, y):
        return (x - CROP[0]) * k, (y - CROP[1]) * k

    img = frame((size, size), CX, MID_Y, SPAN)
    img = img.filter(ImageFilter.UnsharpMask(radius=sr, percent=sp, threshold=1))
    img = over(img, RIM_RGB, rim_mask((size, size), to_px, rw, rp))
    return plate(img, size, inset, lip)


def plate_radius(size, inset):
    return 0.19 * (size - 2 * inset)


def plate(img, size, inset, lip):
    """Cuts img to the rounded plate (see-through corners) and lights its inner edge."""
    radius = plate_radius(size, inset)
    if lip:
        n = size * SS
        ring = Image.new("L", (n, n), 0)
        d = ImageDraw.Draw(ring)
        d.rounded_rectangle((inset * SS, inset * SS, n - inset * SS - 1, n - inset * SS - 1), radius=radius * SS, fill=255)
        li = (inset + lip) * SS
        d.rounded_rectangle((li, li, n - li - 1, n - li - 1), radius=max(0, radius - lip) * SS, fill=0)
        ring = ring.reduce(SS)
        img = over(img, LIP_RGB, ImageChops.multiply(ring, ramp((size, size), 0.34, 0.10)))
    img.putalpha(ImageChops.multiply(img.getchannel("A"), rounded_mask(size, inset, radius)))
    return img


# --- 16, 20, 24 and 32 px: drawn on the pixel grid ---------------------------------------------------------------------
# All coordinates are pixel edges: (x0, x1) covers pixels x0 .. x1 - 1.
#   r      the plate's corner radius (the plate fills the icon)
#   glass  x0, x1, top, foot: the dome's outer box; the glass's edge is the one-pixel ring inside it, down to foot
#   stand  rows (y, x0, x1, kind): 'lit' the glass's lit foot, 'body' the stand, 'foot' its narrower base
#   n      x0, x1, y0, y1, bar: the N's box and its stroke width; bar 3 has a one-pixel core, bar 2 is all core with
#          a one-pixel orange glow around it
#   halo   the radius of the N's glow inside the glass (0: none)
SMALL = {
    32: dict(r=6, glass=(8, 24, 3, 25), n=(11, 21, 9, 23, 3), halo=8,
             stand=[(25, 7, 25, "lit"), (26, 7, 25, "body"), (27, 7, 25, "body"), (28, 9, 23, "foot")]),
    24: dict(r=4.5, glass=(5, 19, 2, 18), n=(7, 17, 7, 17, 3), halo=6,
             stand=[(18, 4, 20, "lit"), (19, 4, 20, "body"), (20, 6, 18, "foot")]),
    20: dict(r=4, glass=(4, 16, 2, 15), n=(6, 14, 5, 14, 2), halo=5,
             stand=[(15, 3, 17, "lit"), (16, 3, 17, "body"), (17, 5, 15, "foot")]),
    16: dict(r=3, glass=(2, 14, 1, 13), n=(4, 12, 4, 12, 2), halo=0,
             stand=[(13, 1, 15, "lit"), (14, 2, 14, "body")]),
}
# 1.13 brand: the plate and the stand warm (the plate PLATE_TOP to PLATE_BOTTOM, the stand warm greys), the rest as 1.12.2
SMALL_COLORS = {
    "plate_top": PLATE_TOP, "plate_bottom": PLATE_BOTTOM,
    "plate_glow": (GLOW, 0.16), "inside": ((18, 12, 9), 0.92), "halo": (GLOW, 0.26),
    "rim": ((214, 200, 186), 0.88), "rim_right": 0.62,
    "lit": ((222, 168, 116), 0.95), "body": ((78, 70, 64), 1.0), "foot": ((54, 48, 44), 1.0),
    "n": ORANGE, "core": CORE, "n2": (255, 176, 76), "n2_glow": (GLOW, 0.0),
}


def n_polygons(x0, x1, y0, y1, bar):
    """The N as three polygons: two bars and a diagonal as thick (measured square to it) as the bars."""
    travel_x = (x1 - bar) - x0
    travel_y = y1 - y0
    dw = bar * math.hypot(travel_x, travel_y) / travel_y  # the diagonal's horizontal width
    return [
        [(x0, y0), (x0 + bar, y0), (x0 + bar, y1), (x0, y1)],
        [(x1 - bar, y0), (x1, y0), (x1, y1), (x1 - bar, y1)],
        [(x0, y0), (x0 + dw, y0), (x1, y1), (x1 - dw, y1)],
    ]


def small_shapes(size):
    """The design for one small size as a list of shapes (shared by the drawing and the SVG)."""
    s = SMALL[size]
    c = SMALL_COLORS
    gx0, gx1, gtop, gfoot = s["glass"]
    gr = (gx1 - gx0) / 2
    gcx, gcy = gx0 + gr, gtop + gr
    nx0, nx1, ny0, ny1, bar = s["n"]
    shapes = [("plate", s["r"]),
              ("glow", size / 2, (ny0 + ny1) / 2, size * 0.55, c["plate_glow"]),
              ("inside", gcx, gcy, gr - 1, gx0 + 1, gx1 - 1, gfoot, c["inside"])]
    if s["halo"]:
        shapes.append(("glow", (nx0 + nx1) / 2, (ny0 + ny1) / 2, s["halo"], c["halo"]))
    shapes.append(("ring", gcx, gcy, gr, gx0, gx1, gfoot, c["rim"], c["rim_right"]))
    for y, x0, x1, kind in s["stand"]:
        shapes.append(("rect", x0, y, x1, y + 1, c[kind]))
    if bar >= 3:
        shapes.append(("n", n_polygons(nx0, nx1, ny0, ny1, bar), (c["n"], 1.0)))
        shapes.append(("n", n_polygons(nx0 + 1, nx1 - 1, ny0 + 1, ny1 - 1, 1), (c["core"], 0.95)))
    else:
        if c["n2_glow"][1]:
            shapes.append(("n_glow", n_polygons(nx0, nx1, ny0, ny1, bar), c["n2_glow"]))
        shapes.append(("n", n_polygons(nx0, nx1, ny0, ny1, bar), (c["n2"], 1.0)))
    return shapes


def draw_small(size):
    n = size * SS
    img = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    c = SMALL_COLORS
    for shape in small_shapes(size):
        kind = shape[0]
        m = Image.new("L", (n, n), 0)
        d = ImageDraw.Draw(m)
        if kind == "plate":
            grad = ramp((n, n), 0, 1)
            base = Image.composite(Image.new("RGBA", (n, n), c["plate_bottom"] + (255,)),
                                   Image.new("RGBA", (n, n), c["plate_top"] + (255,)), grad)
            d.rounded_rectangle((0, 0, n - 1, n - 1), radius=shape[1] * SS, fill=255)
            base.putalpha(m)
            img = Image.alpha_composite(img, base)
            plate_alpha = m
            continue
        if kind == "glow":
            _, cx, cy, r, (rgb, a) = shape
            m = radial((n, n), cx * SS, cy * SS, r * SS, r * SS, [(0, a), (0.45, a * 0.6), (1, 0)])
            img = over(img, rgb, ImageChops.multiply(m, plate_alpha))
        elif kind == "inside":
            _, cx, cy, r, x0, x1, foot, (rgb, a) = shape
            d.ellipse(((cx - r) * SS, (cy - r) * SS, (cx + r) * SS - 1, (cy + r) * SS - 1), fill=255)
            d.rectangle((x0 * SS, cy * SS, x1 * SS - 1, foot * SS - 1), fill=255)
            img = over(img, rgb, m, a)
        elif kind == "ring":
            _, cx, cy, r, x0, x1, foot, (rgb, a), a_right = shape
            d.ellipse(((cx - r) * SS, (cy - r) * SS, (cx + r) * SS - 1, (cy + r) * SS - 1), fill=255)
            d.ellipse(((cx - r + 1) * SS, (cy - r + 1) * SS, (cx + r - 1) * SS - 1, (cy + r - 1) * SS - 1), fill=0)
            d.rectangle((0, cy * SS, n - 1, n - 1), fill=0)
            d.rectangle((x0 * SS, cy * SS, (x0 + 1) * SS - 1, foot * SS - 1), fill=255)
            d.rectangle(((x1 - 1) * SS, cy * SS, x1 * SS - 1, foot * SS - 1), fill=255)
            img = over(img, rgb, ImageChops.multiply(m, ramp((n, n), a, a_right, vertical=False)))
        elif kind == "rect":
            _, x0, y0, x1, y1, (rgb, a) = shape
            d.rectangle((x0 * SS, y0 * SS, x1 * SS - 1, y1 * SS - 1), fill=255)
            img = over(img, rgb, m, a)
        elif kind in ("n", "n_glow"):
            _, polys, (rgb, a) = shape
            for poly in polys:
                d.polygon([(x * SS, y * SS) for x, y in poly], fill=255)
            if kind == "n_glow":
                m = m.filter(ImageFilter.MaxFilter(2 * SS + 1))
            img = over(img, rgb, m, a)
    return down(img, SS)


def hexa(rgb, a=1.0):
    return "#%02X%02X%02X" % rgb, round(a, 3)


def small_svg(size):
    """The small design as SVG, shape for shape (the drawing above is the reference: it box-filters an 8x drawing)."""
    c = SMALL_COLORS
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 {size} {size}">',
           f"<!-- Nixie's {size} px icon, drawn on the pixel grid by tools/icons/make_icons.py (SMALL[{size}]). -->",
           "<defs>",
           f'<linearGradient id="plate" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{hexa(c["plate_top"])[0]}"/>'
           f'<stop offset="1" stop-color="{hexa(c["plate_bottom"])[0]}"/></linearGradient>']
    body = []
    glows = 0
    for shape in small_shapes(size):
        kind = shape[0]
        if kind == "plate":
            body.append(f'<rect width="{size}" height="{size}" rx="{shape[1]}" fill="url(#plate)"/>')
        elif kind == "glow":
            _, cx, cy, r, (rgb, a) = shape
            glows += 1
            col = hexa(rgb)[0]
            out.append(f'<radialGradient id="g{glows}"><stop offset="0" stop-color="{col}" stop-opacity="{a}"/>'
                       f'<stop offset="0.45" stop-color="{col}" stop-opacity="{round(a * 0.6, 3)}"/>'
                       f'<stop offset="1" stop-color="{col}" stop-opacity="0"/></radialGradient>')
            body.append(f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="url(#g{glows})"/>')
        elif kind == "inside":
            _, cx, cy, r, x0, x1, foot, (rgb, a) = shape
            body.append(f'<path d="M{x0},{foot} V{cy} A{r},{r} 0 0 1 {x1},{cy} V{foot} Z" '
                        f'fill="{hexa(rgb)[0]}" fill-opacity="{a}"/>')
        elif kind == "ring":
            _, cx, cy, r, x0, x1, foot, (rgb, a), a_right = shape
            out.append(f'<linearGradient id="rim" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="{hexa(rgb)[0]}" '
                       f'stop-opacity="{a}"/><stop offset="1" stop-color="{hexa(rgb)[0]}" stop-opacity="{a_right}"/>'
                       "</linearGradient>")
            body.append(f'<path d="M{x0 + 0.5},{foot} V{cy} A{r - 0.5},{r - 0.5} 0 0 1 {x1 - 0.5},{cy} V{foot}" '
                        'fill="none" stroke="url(#rim)" stroke-width="1"/>')
        elif kind == "rect":
            _, x0, y0, x1, y1, (rgb, a) = shape
            body.append(f'<rect x="{x0}" y="{y0}" width="{x1 - x0}" height="{y1 - y0}" fill="{hexa(rgb)[0]}" '
                        f'fill-opacity="{a}"/>')
        elif kind in ("n", "n_glow"):
            _, polys, (rgb, a) = shape
            d = " ".join("M" + " L".join(f"{round(x, 3)},{round(y, 3)}" for x, y in poly) + " Z" for poly in polys)
            if kind == "n_glow":
                body.append(f'<path d="{d}" fill="none" stroke="{hexa(rgb)[0]}" stroke-opacity="{a}" stroke-width="2" '
                            'stroke-linejoin="round"/>')
            else:
                body.append(f'<path d="{d}" fill="{hexa(rgb)[0]}" fill-opacity="{a}"/>')
    out.append("</defs>")
    return "\n".join(out + body + ["</svg>", ""])


def icon(size):
    return draw_small(size) if size in SMALL else large_icon(size)


# --- 1.13 brand: the installer's pictures (make-installer-art.ps1 lays them on a plain white page) ------------------------
def oklch(rgb):
    """OKLCH lightness, chroma and hue (radians) of an sRGB color, as ui/FluentFin.Core/Theming/OkLab.cs computes it."""
    r, g, b = (_lin(c) for c in rgb)
    l_ = (0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b) ** (1 / 3)
    m_ = (0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b) ** (1 / 3)
    s_ = (0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b) ** (1 / 3)
    L = 0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_
    a = 1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_
    bb = 0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_
    return L, math.hypot(a, bb), math.atan2(bb, a)


def tube_on_plate(size, tube_h, tube_top, sharpen=(0.6, 50), rim=(1.3, 0.6)):
    """The master on its plate, the tube tube_h px tall with its dome's top at tube_top, centred across; returns the image
    and the row of the stand's foot (where the horizon goes)."""
    w, h = size
    k = tube_h / (TUBE_BOTTOM - TUBE_TOP)
    cy = MID_Y + (h / 2 - (tube_top + tube_h / 2)) / k

    def to_px(x, y):
        return w / 2 + (x - CX) * k, h / 2 + (y - cy) * k

    img = frame(size, CX, cy, h / k)
    img = img.filter(ImageFilter.UnsharpMask(radius=sharpen[0], percent=sharpen[1], threshold=1))
    # the amber glow behind the tube, a little stronger than the master's own at this size (outside the glass only)
    gx, gy = to_px(CX, 1000.0)
    glow = radial(size, gx, gy, 0.62 * tube_h, 0.70 * tube_h, [(0, 0.30), (0.5, 0.14), (1, 0)])
    glow = ImageChops.multiply(glow, ImageChops.invert(silhouette_mask(size, to_px)))
    img = over(img, GLOW, glow)
    img = over(img, RIM_RGB, rim_mask(size, to_px, rim[0], rim[1]))
    return img, to_px(0, TUBE_BOTTOM)[1]


def horizon(img, y, x0=0, x1=None):
    """One thin amber horizon line (1 px, the N's orange), with a faint glow a pixel or two above and below it."""
    w, h = img.size
    x1 = w if x1 is None else x1
    n = SS
    line = Image.new("L", (w * n, h * n), 0)
    ImageDraw.Draw(line).rectangle((x0 * n, round((y - 0.5) * n), x1 * n - 1, round((y + 0.5) * n) - 1), fill=255)
    line = line.reduce(n)
    glow = line.filter(ImageFilter.GaussianBlur(2.2))
    img = over(img, GLOW, glow, 0.55)
    return over(img, ORANGE, line, 0.95)


def installer_panels():
    """The installer's side panel (164 x 312: the welcome and finish pages' left side) and the banner's block (80 x 58,
    at the right of the strip over the middle pages): the tube on its warm charcoal plate in its own amber glow, standing
    on one thin amber horizon line. No sunset."""
    dialog, foot = tube_on_plate((164, 312), 150, 46)
    dialog = horizon(dialog, foot + 1)
    banner, bfoot = tube_on_plate((80, 58), 44, 5, sharpen=(0.5, 45), rim=(1.0, 0.7))
    banner = horizon(banner, min(57, bfoot + 1))
    return dialog.convert("RGB"), banner.convert("RGB")


def check_plate():
    """The plate holds almost no color: TubeTint leaves it as it is (its chroma under TINT_FROM)."""
    for name, rgb in (("PLATE_TOP", PLATE_TOP), ("PLATE_BOTTOM", PLATE_BOTTOM)):
        chroma = oklch(rgb)[1]
        if chroma >= TINT_FROM:
            raise SystemExit(f"{name} {rgb} has OKLCH chroma {chroma:.4f}, at or over TINT_FROM {TINT_FROM}: the app's "
                             "accent would tint the plate")


def ico_bytes(pngs):
    head = struct.pack("<HHH", 0, 1, len(pngs))
    offset = 6 + 16 * len(pngs)
    entries = b""
    for size, data in pngs:
        dim = 0 if size >= 256 else size
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    return head + entries + b"".join(d for _, d in pngs)


# --- main ----------------------------------------------------------------------------------------------------------------
def destinations(out, installer=None):
    """Where a run writes: (the desktop icons, the small SVGs, the installer's panels). A run into this checkout's Assets
    (the default) writes the small SVGs and the panels into the checkout too; a preview run (--out elsewhere) keeps all of
    it under --out, so it never overwrites a committed file (the review of wip/113-brand). --installer names the panels'
    folder outright."""
    into_checkout = os.path.normcase(os.path.abspath(out)) == os.path.normcase(os.path.abspath(ASSETS))
    small = HERE if into_checkout else out
    panels = installer or (INSTALLER if into_checkout else out)
    return out, small, panels


def write_desktop(out, small_folder=HERE):
    os.makedirs(out, exist_ok=True)
    made = {}
    for size in ICON_SIZES:
        made[size] = icon(size)
        with open(os.path.join(out, f"Nixie-{size}.png"), "wb") as f:
            f.write(png_bytes(made[size]))
    with open(os.path.join(out, "Nixie.ico"), "wb") as f:
        f.write(ico_bytes([(s, png_bytes(made[s])) for s in ICO_SIZES]))
    for name, size in MANIFEST.items():
        img = made.get(size) or icon(size)
        with open(os.path.join(out, name), "wb") as f:
            f.write(png_bytes(img))
    for size in SMALL:
        with open(os.path.join(small_folder, f"small-{size}.svg"), "w", encoding="utf-8", newline="\n") as f:
            f.write(small_svg(size))
    return made


def write_installer(folder=INSTALLER):
    os.makedirs(folder, exist_ok=True)
    dialog, banner = installer_panels()
    with open(os.path.join(folder, "panel-dialog.png"), "wb") as f:
        f.write(png_bytes(dialog))
    with open(os.path.join(folder, "panel-banner.png"), "wb") as f:
        f.write(png_bytes(banner))


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--out", default=ASSETS, help="where the desktop icons go (default: ui/FluentFin/Assets)")
    ap.add_argument("--tv-res", help="the TV repository's app/src/nixie/res")
    ap.add_argument("--sheet", help="write the contact sheet here")
    ap.add_argument("--previews", help="write the owner's previews into this folder")
    ap.add_argument("--social", help="write the two social previews into this folder")
    ap.add_argument("--installer", help="where the installer's two panels go (default: tools/release/installer, or --out "
                                        "when --out is elsewhere)")
    args = ap.parse_args()
    check_plate()
    out, small, panels = destinations(args.out, args.installer)
    made = write_desktop(out, small)
    print(f"wrote the desktop icons into {out} and the small SVGs into {small}")
    write_installer(panels)
    print(f"wrote the installer's panels into {panels}")
    import sys
    sys.path.insert(0, HERE)  # make_tv.py and make_sheets.py sit beside this script (python -I leaves it off the path)
    tv = None
    if args.tv_res:
        import make_tv  # noqa: E402  (beside this script)
        tv = make_tv.write(args.tv_res)
        print(f"wrote the TV icon and banner into {args.tv_res}")
    if args.sheet or args.previews or args.social:
        import make_sheets  # noqa: E402
        if args.sheet:
            make_sheets.contact_sheet(made, tv, args.sheet)
            print(f"wrote {args.sheet}")
        if args.previews:
            make_sheets.previews(made, tv, args.previews)
            print(f"wrote the previews into {args.previews}")
        if args.social:
            make_sheets.social(args.social)
            print(f"wrote the social previews into {args.social}")


if __name__ == "__main__":
    main()
