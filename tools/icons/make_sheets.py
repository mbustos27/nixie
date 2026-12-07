"""The logo's contact sheet, the owner's previews and the two social previews (called by make_icons.py)."""
import os

from PIL import Image, ImageDraw, ImageFilter, ImageFont

import make_icons as mi

DARK_BAR = (32, 32, 32)       # Windows 11's dark taskbar
LIGHT_BAR = (243, 243, 243)   # and its light one
TV_HOME = (32, 33, 36)        # a TV launcher's background
SEGOE = r"C:\Windows\Fonts\SegUIVar.ttf"


def font(size, weight="Regular"):
    """Segoe UI Variable at an optical size that suits size (weight: Regular, Semibold, ...)."""
    try:
        f = ImageFont.truetype(SEGOE, size)
        optical = "Display" if size >= 30 else "Text" if size >= 13 else "Small"
        for name in (f"{weight} {optical}", weight):
            try:
                f.set_variation_by_name(name)
                break
            except (OSError, ValueError):
                continue
        return f
    except OSError:
        return ImageFont.load_default(size)


def label(img, xy, text, size=15, fill=(220, 220, 220), weight="Regular"):
    ImageDraw.Draw(img).text(xy, text, font=font(size, weight), fill=fill)


def zoom(img, k):
    return img.resize((img.width * k, img.height * k), Image.NEAREST)


def masked(img, kind):
    """An adaptive icon as a launcher shows it: a circle, or a rounded square."""
    n = img.width
    ss = 4
    m = Image.new("L", (n * ss, n * ss), 0)
    d = ImageDraw.Draw(m)
    if kind == "circle":
        d.ellipse((0, 0, n * ss - 1, n * ss - 1), fill=255)
    else:
        d.rounded_rectangle((0, 0, n * ss - 1, n * ss - 1), radius=n * ss * 0.22, fill=255)
    out = img.copy()
    out.putalpha(m.reduce(ss))
    return out


def tv_icon(tv, px):
    # the launcher shows the middle 72 of the 108 dp (adaptive icons are cut from the centre)
    full = Image.alpha_composite(tv["background"].resize((216, 216), Image.LANCZOS), tv["foreground"])
    crop = full.crop((36, 36, 180, 180))
    return crop.resize((px, px), Image.LANCZOS)


def contact_sheet(made, tv, path):
    W = 1640
    rows = []

    def strip(bg, items, height, title, title_fill):
        img = Image.new("RGBA", (W, height), bg + (255,))
        label(img, (16, 8), title, fill=title_fill)
        x = 16
        for im, caption in items:
            img.alpha_composite(im, (x, 34 + (height - 70 - im.height) // 2 + 4))
            label(img, (x, height - 26), caption, size=13, fill=title_fill)
            x += max(im.width, 44) + 24
        return img

    for bg, fg, name in [(DARK_BAR, (225, 225, 225), "dark"), (LIGHT_BAR, (40, 40, 40), "light")]:
        rows.append(strip(bg, [(made[s], f"{s}") for s in mi.ICON_SIZES], 330,
                          f"Every size at 1x on a {name} taskbar ({'#%02X%02X%02X' % bg})", fg))
        rows.append(strip(bg, [(zoom(made[s], 4), f"{s} px at 4x") for s in (16, 20, 24, 32)]
                          + [(zoom(made[s], 2), f"{s} px at 2x") for s in (40, 48, 64)], 200,
                          f"16-32 at 4x (drawn on the pixel grid), 40-64 at 2x (from the master), {name}", fg))
    manifest = [(mi.icon(s), f"{s}") for s in sorted(set(mi.MANIFEST.values()))]
    rows.append(strip(DARK_BAR, manifest, 130, "The package manifest's sizes (Square44x44Logo, StoreLogo)", (225, 225, 225)))
    if tv:
        tvrow = Image.new("RGBA", (W, 300), TV_HOME + (255,))
        label(tvrow, (16, 8), "TV: the adaptive icon as a circle and a rounded square (144 px), the foreground alone, "
                              "the banner at 1x (320 x 180, xhdpi) and 2x", fill=(225, 225, 225))
        x = 16
        icon = tv_icon(tv, 144)
        for kind in ("circle", "square"):
            tvrow.alpha_composite(masked(icon, kind), (x, 60))
            x += 168
        check = Image.new("RGBA", (216, 216), (90, 90, 90, 255))
        cd = ImageDraw.Draw(check)
        for yy in range(0, 216, 12):
            for xx in range(0, 216, 12):
                if (xx + yy) // 12 % 2:
                    cd.rectangle((xx, yy, xx + 11, yy + 11), fill=(120, 120, 120, 255))
        cd.ellipse((108 - 66, 108 - 66, 108 + 66, 108 + 66), outline=(80, 200, 255, 255))
        check.alpha_composite(tv["foreground"])
        tvrow.alpha_composite(check, (x, 50))
        x += 240
        tvrow.alpha_composite(tv["banner"].convert("RGBA"), (x, 60))
        x += 344
        tvrow.alpha_composite(tv["banner2"].convert("RGBA").resize((480, 270), Image.LANCZOS), (x, 20))
        rows.append(tvrow)
    H = sum(r.height for r in rows)
    sheet = Image.new("RGBA", (W, H))
    y = 0
    for r in rows:
        sheet.alpha_composite(r, (0, y))
        y += r.height
    os.makedirs(os.path.dirname(path), exist_ok=True)
    sheet.convert("RGB").save(path, optimize=True)


# --- the owner's previews ----------------------------------------------------------------------------------------------
def taskbar(bg, icon24):
    """A Windows 11 style taskbar at 100%: grey placeholders for other apps, Nixie open and focused."""
    w, h = 560, 48
    img = Image.new("RGBA", (w, h), bg + (255,))
    d = ImageDraw.Draw(img)
    light = bg[0] > 128
    ph = (200, 200, 200) if light else (90, 90, 90)
    hover = (255, 255, 255, 255) if light else (60, 60, 60, 255)
    x = 152
    for i in range(6):
        if i == 3:
            d.rounded_rectangle((x - 8, 4, x + 32, 44), radius=4, fill=hover)
            img.alpha_composite(icon24, (x, 12))
            d.rounded_rectangle((x + 4, 41, x + 20, 44), radius=2, fill=(0, 103, 192) if light else (76, 194, 255))
        else:
            d.rounded_rectangle((x + 2, 14, x + 22, 34), radius=5, fill=ph)
            if i in (1, 4):
                d.rounded_rectangle((x + 9, 41, x + 15, 44), radius=2, fill=(140, 140, 140))
        x += 44
    return img


def start_menu(bg, panel, fg, icon, size):
    w, h = 560, 250
    img = Image.new("RGBA", (w, h), bg + (255,))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((10, 10, w - 10, h - 10), radius=8, fill=panel + (255,),
                        outline=(200, 200, 200) if bg[0] > 128 else (70, 70, 70))
    label(img, (34, 26), "Pinned", size=14, fill=fg, weight="Semibold")
    light = bg[0] > 128
    ph = (205, 205, 205) if light else (88, 88, 88)
    names = ["App", "App", "Nixie", "App", "App"]
    x0 = 40
    for i, name in enumerate(names):
        cx = x0 + i * 98 + 49
        top = 70
        if name == "Nixie":
            d.rounded_rectangle((cx - 44, top - 12, cx + 44, top + size + 40), radius=4,
                                fill=(255, 255, 255, 255) if light else (62, 62, 62, 255))
            img.alpha_composite(icon, (cx - size // 2, top))
        else:
            d.rounded_rectangle((cx - size // 2 + 3, top + 3, cx + size // 2 - 3, top + size - 3), radius=7, fill=ph)
        f = font(12)
        tw = d.textlength(name, font=f)
        d.text((cx - tw / 2, top + size + 10), name, font=f, fill=fg)
    return img


def previews(made, tv, folder):
    os.makedirs(folder, exist_ok=True)
    made[256].save(os.path.join(folder, "preview-256.png"), optimize=True)
    if tv:
        tv["banner2"].convert("RGB").save(os.path.join(folder, "preview-tv-banner.png"), optimize=True)
    blocks = []
    for bg, panel, fg, name in [(DARK_BAR, (44, 44, 44), (240, 240, 240), "Dark"),
                                (LIGHT_BAR, (249, 249, 249), (20, 20, 20), "Light")]:
        bar = taskbar(bg, made[24])
        start = start_menu(bg, panel, fg, made[32], 32)
        start48 = start_menu(bg, panel, fg, made[48], 48)
        block = Image.new("RGBA", (1180, 40 + 48 + 20 + 48 * 3 + 30 + 250 + 20), bg + (255,))
        label(block, (20, 10), f"{name} taskbar at 100% (the 24 px icon, actual size), then 3x larger:", size=15, fill=fg)
        block.alpha_composite(bar, (20, 40))
        block.alpha_composite(zoom(bar.crop((140, 0, 420, 48)), 3), (20, 40 + 48 + 20))
        y = 40 + 48 + 20 + 144 + 30
        label(block, (20, y - 26), "Start menu, pinned: at 100% (32 px) and at 150% (48 px)", size=15, fill=fg)
        block.alpha_composite(start, (20, y))
        block.alpha_composite(start48, (600, y))
        blocks.append(block)
    out = Image.new("RGBA", (1180, sum(b.height for b in blocks)))
    y = 0
    for b in blocks:
        out.alpha_composite(b, (0, y))
        y += b.height
    out.convert("RGB").save(os.path.join(folder, "preview-in-place.png"), optimize=True)


# --- the social previews -------------------------------------------------------------------------------------------------
def neon_word(size, text, xy, height):
    """NIXIE in Monoton (the app's wordmark font), lit like the tube: a wide orange glow, a pale core."""
    w, h = size
    f = ImageFont.truetype(mi.MONOTON, 100)
    box = f.getbbox(text)
    f = ImageFont.truetype(mi.MONOTON, round(100 * height / (box[3] - box[1])))
    box = f.getbbox(text)
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).text((xy[0] - box[0], xy[1] - box[1]), text, font=f, fill=255)
    layers = [(m.filter(ImageFilter.GaussianBlur(height * 0.16)), mi.GLOW, 0.75),
              (m.filter(ImageFilter.GaussianBlur(height * 0.035)), mi.ORANGE, 0.9),
              (m, (255, 206, 140), 1.0)]
    return layers, box[2] - box[0]


def social_one(lines, path):
    w, h = 1280, 640
    tube_h = 470
    k = tube_h / (mi.TUBE_BOTTOM - mi.TUBE_TOP)
    tube_cx = 300
    img = mi.frame((w, h), mi.CX + (w / 2 - tube_cx) / k, mi.MID_Y, h / k)

    def to_px(x, y):
        return tube_cx + (x - mi.CX) * k, h / 2 + (y - mi.MID_Y) * k

    img = mi.over(img, mi.RIM_RGB, mi.rim_mask((w, h), to_px, 2.6, 0.55))
    word_h = 128
    text_x = 540
    top = 320 - (word_h + 40 + len(lines) * 58) // 2
    layers, _ = neon_word((w, h), "NIXIE", (text_x, top), word_h)
    for m, rgb, a in layers:
        img = mi.over(img, rgb, m, a)
    d = ImageDraw.Draw(img)
    f = font(43, "Semibold")
    y = top + word_h + 40
    for line in lines:
        d.text((text_x, y), line, font=f, fill=(240, 230, 220))
        y += 58
    img.convert("RGB").save(path, optimize=True)


def social(folder):
    os.makedirs(folder, exist_ok=True)
    social_one(["A Windows Jellyfin and Silo client"], os.path.join(folder, "social-preview-nixie.png"))
    social_one(["A Jellyfin and Silo app", "for Android TV and Google TV"],
               os.path.join(folder, "social-preview-nixie-tv.png"))
