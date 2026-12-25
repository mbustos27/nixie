"""Reads offscreen/then-overlap.ps1's captures (<Out>/overlap/*.png and *.json) and flags what is drawn over what.

    python -B overlap_analyze.py <Out>/overlap [more folders] --report flags.json [--crops folder]

Needs Pillow (the backend's venv has it). The run's art is the fake server's "detail" (imagegen.render_detail): a checker whose hue is
the picture's kind (backdrop magenta, poster green, still or thumb cyan, chapter yellow), so what is under a word is read from the
pixels, whatever element or brush drew it. A flag is a candidate: look at its crop before calling it a finding.

    straddle   a word crosses a picture's edge (picture under part of its rectangle only)
    picture    a word on a poster, a still or a chapter picture, with its worst contrast
    contrast   a word over a backdrop below 4.5:1 (3:1 when its line is 30 px or taller)
    covered    a word whose ink is not to be seen, on a picture (the picture is over it)
    texts      two texts' rectangles meet
    button     a text's rectangle meets a button it is not in
    cut        a text's ink runs into its rectangle's bottom or right edge, or the rectangle leaves the window
    focus      a page opened with the keyboard on a button that changes something (or on nothing)
"""

import argparse
import glob
import json
import os
import re

from PIL import Image

KINDS = {"backdrop": (0, 2, 1), "poster": (1, None, None), "still": (1, 2, 0), "chapter": (0, 1, 2)}
COLUMNS = 12
CHROMA = 14            # how far the hue's channels stand over the others before a pixel counts as picture
CHANGES = re.compile(r"^(add|mark|remove|hide|delete|reset|clear|not interested)\b|favou?ritebutton|watchedbutton", re.I)
BAR = 48                # the top bar: a page scrolls under it
INTERACTIVE = {"Button", "CheckBox", "Hyperlink", "ComboBox", "Edit", "Slider", "SplitButton", "RadioButton"}


def lin(v):
    c = v / 255.0
    return c / 12.92 if c <= 0.03928 else ((c + 0.055) / 1.055) ** 2.4


LIN = [lin(v) for v in range(256)]


def lum(p):
    return 0.2126 * LIN[p[0]] + 0.7152 * LIN[p[1]] + 0.0722 * LIN[p[2]]


def ratio(a, b):
    return (max(a, b) + 0.05) / (min(a, b) + 0.05)


def chroma(p):
    """The picture kind whose hue this pixel has, or None."""
    r, g, b = p
    if min(r, b) - g > CHROMA:
        return "backdrop"
    if g - max(r, b) > CHROMA:
        return "poster"
    if min(g, b) - r > CHROMA:
        return "still"
    if min(r, g) - b > CHROMA and abs(r - g) < 12:
        return "chapter"
    return None


def words(name):
    """The name without icon glyphs (the private use area)."""
    return "".join(ch for ch in name if not 0xE000 <= ord(ch) <= 0xF8FF).strip()


def pixels(img):
    raw = img.tobytes()
    return list(zip(raw[0::3], raw[1::3], raw[2::3]))


def measure(img, rect):
    x0, y0 = max(0, int(rect[0])), max(0, int(rect[1]))
    x1, y1 = min(img.width, int(rect[0] + rect[2] + 0.99)), min(img.height, int(rect[1] + rect[3] + 0.99))
    w, h = x1 - x0, y1 - y0
    if w < 6 or h < 6:
        return None
    px = pixels(img.crop((x0, y0, x1, y1)))
    pad = img.crop((max(0, x0 - 3), max(0, y0 - 3), min(img.width, x1 + 3), min(img.height, y1 + 3)))
    pw, ph = pad.size
    pp = pixels(pad)
    ring = [pp[j * pw + i] for j in range(ph) for i in range(pw) if i < 2 or j < 2 or i >= pw - 2 or j >= ph - 2]
    rl = sorted(lum(p) for p in ring)
    ground = rl[len(rl) // 2]
    ls = [lum(p) for p in px]
    srt = sorted(ls)
    k = max(0, len(srt) // 200)
    ink = max((srt[k], srt[-1 - k]), key=lambda v: ratio(v, ground))
    # the ground where the ink is: in each slice of the word that has ink, the rows just over and under it; "ratio" is the worst
    # slice against its light (or, for dark ink, its dark) cells, which is what a plain white (black) picture would give there;
    # "average" is the same slice against the mean of its cells
    side, wide = ink > ground, max(12, h)
    worst, mean = None, None
    for a in range(0, w, wide):
        b = min(w, a + wide)
        cut = [ls[j * w + i] for j in range(h) for i in range(a, b)]
        off = x0 - max(0, x0 - 3)
        around = sorted(lum(pp[j * pw + i]) for j in (0, 1, ph - 2, ph - 1) for i in range(a + off, min(pw, b + off)))
        near = around[int(len(around) * 0.9)] if side else around[int(len(around) * 0.1)]
        inky = sum(ratio(v, ink) < 1.25 for v in cut) / len(cut)
        # a white cell of the art looks like ink: without letters half the slice is colored cells
        if inky < 0.03 or ratio(ink, near) < 1.3 and sum(chroma(px[j * w + i]) is not None for j in range(h) for i in range(a, b)) > 0.4 * len(cut):
            continue
        if worst is None or ratio(ink, near) < worst:
            worst, mean = ratio(ink, near), ratio(ink, sum(around) / len(around))
    out = {"ratio": round(worst or 1, 2), "average": round(mean or 1, 2), "median": round(ratio(ink, ground), 2)}
    # which picture is under each column and each third of the rows
    kinds = {}
    cols = [[0, {}] for _ in range(COLUMNS)]
    rows = [[0, {}] for _ in range(3)]
    for n, p in enumerate(px):
        i, j = n % w, n // w
        c, r = cols[i * COLUMNS // w], rows[j * 3 // h]
        c[0] += 1
        r[0] += 1
        kind = chroma(p)
        if kind:
            kinds[kind] = kinds.get(kind, 0) + 1
            c[1][kind] = c[1].get(kind, 0) + 1
            r[1][kind] = r[1].get(kind, 0) + 1
    out["kinds"] = {k: round(v / len(px), 2) for k, v in kinds.items() if v / len(px) >= 0.04}
    top = max(kinds, key=kinds.get) if kinds else None
    if top:
        out["cols"] = [round(c[1].get(top, 0) / max(1, c[0]), 2) for c in cols]
        out["rows"] = [round(r[1].get(top, 0) / max(1, r[0]), 2) for r in rows]
    half = (ink + ground) / 2
    inked = [(v > half) if ink > ground else (v < half) for v in ls]
    out["bottom"] = round(sum(inked[(h - 1) * w:]) / w, 2)
    out["right"] = round(sum(inked[w - 1::w]) / h, 2)
    return out


def meet(a, b):
    w = min(a[0] + a[2], b[0] + b[2]) - max(a[0], b[0])
    h = min(a[1] + a[3], b[1] + b[3]) - max(a[1], b[1])
    return (w, h) if w > 0 and h > 0 else (0, 0)


POPUPS = re.compile(r"^(MenuFlyoutPresenter|MenuFlyout|FlyoutPresenter|ContentDialog|ToolTip|Popup.*|CommandBarFlyout.*|TeachingTip.*)$")


def analyze(path, crops=None):
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    img = Image.open(path[:-5] + ".png").convert("RGB")
    tree = d["tree"]
    where = {"theme": d["theme"], "mode": d["mode"], "size": d["size"], "page": d["page"], "file": path[:-5] + ".png"}
    flags = []

    def flag(kind, node, text, **more):
        flags.append(dict(where, flag=kind, text=text[:110], id=node.get("id"), cls=node.get("c"), rect=node.get("r"), **more))

    def ancestors(i):
        while i >= 0:
            yield i
            i = tree[i]["p"]

    # an open menu, flyout or dialog: what it covers is not looked at, and nothing in it is compared with the page
    popup, open_ = {}, []
    for n in tree:
        up = popup.get(n["p"])
        if up is None and (POPUPS.match(n["c"] or "") or n["t"] in ("Menu", "ToolTip")) and n["r"] and not n["o"] and n["r"][2] > 8:
            up = n["i"]
            open_.append((up, [0, 0, img.width, img.height] if n["c"] == "ContentDialog" or n["n"] and n["t"] == "Window" else n["r"]))
        popup[n["i"]] = up

    def beneath(n):
        return any(popup[n["i"]] != up and max(meet(n["r"], r)) > 0 for up, r in open_)

    # a menu is a window of its own, over the page's: its pixels are in its own capture ("-popup1"), not in the page's
    away = {n["i"] for n in tree if (n["c"] or "").endswith("PopupWindowSiteBridge") and "-popup" not in d["page"]}

    def scrolled(n):
        """Partly under the top bar: the page's own scrolling, not two things laid out over each other."""
        return any((tree[i]["c"] or "").endswith(("ScrollViewer", "Page")) for i in ancestors(n["i"]))

    texts, buttons = [], []
    for n in tree:
        r = n["r"]
        if not r or n["o"] or r[2] < 2 or r[3] < 2 or (n["c"] or "").endswith("PersonPicture") or r[1] < BAR and r[1] + r[3] > 2 and n["r"][0] > 0 and scrolled(n) or beneath(n) or away.intersection(ancestors(n["i"])):
            continue
        if n["t"] == "Text" and words(n["n"]):
            texts.append(n)
        elif n["t"] in INTERACTIVE and r[3] < 90:
            buttons.append(n)
    images = [n for n in tree if n["r"] and not n["o"] and n["t"] == "Image" and n["r"][2] >= 40 and n["r"][3] >= 40]
    for n in texts:
        r, name = n["r"], words(n["n"])
        if re.fullmatch(r"[^\W\d]{1,2}", name):   # a person's initials under their picture are meant to be covered
            continue
        m = measure(img, r)
        if r[0] < -1 or r[1] < -1 or r[0] + r[2] > img.width + 1:
            flag("cut", n, name, why="outside the window")
        if not m:
            continue
        # the framed pictures of the tree the word is partly in
        edges = []
        for i in images:
            w, h = meet(r, i["r"])
            if w > 6 and h > 4 and (w < r[2] - 6 or h < r[3] - 4) and i["i"] not in ancestors(n["i"]):
                edges.append({"id": i["id"], "n": i["n"][:40], "r": i["r"]})
        share = m["kinds"]
        top = max(share, key=share.get) if share else None
        if top and m["median"] < 1.5 and m["ratio"] < 1.5:
            flag("covered", n, name, under=top, m=m, images=edges[:3])
        elif top:
            on, off = sum(c > 0.2 for c in m["cols"]), sum(c < 0.03 for c in m["cols"])
            ron, roff = sum(c > 0.2 for c in m["rows"]), sum(c < 0.03 for c in m["rows"])
            if (on >= 2 and off >= 2) or (ron and roff):
                flag("straddle", n, name, under=top, m=m, images=edges[:3])
            elif top != "backdrop" and share[top] > 0.15:
                flag("picture", n, name, under=top, m=m, images=edges[:3])
            if share[top] > 0.1 and m["ratio"] < (3 if r[3] >= 30 and r[3] < 90 else 4.5):
                flag("contrast", n, name, under=top, m=m)
        elif m["median"] < 4.5:
            flag("dim", n, name, m=m)
        if m["median"] > 2 and not share:
            if m["bottom"] > 0.06 and r[3] > 13:   # (a tight line box, the tabs', ends at the baseline)
                flag("cut", n, name, why="ink at the bottom edge", m=m)
            if m["right"] > 0.12 and len(name) > 3:
                flag("cut", n, name, why="ink at the right edge", m=m)
    for k, a in enumerate(texts):
        for b in texts[k + 1:]:
            w, h = meet(a["r"], b["r"])
            if w > 6 and h > 5 and popup[a["i"]] == popup[b["i"]] and w * h > 0.15 * min(a["r"][2] * a["r"][3], b["r"][2] * b["r"][3]) \
                    and a["i"] not in ancestors(b["i"]) and b["i"] not in ancestors(a["i"]) and words(a["n"]) != words(b["n"]):
                flag("texts", a, words(a["n"]), other=words(b["n"])[:110], otherRect=b["r"], otherId=b["id"])
        for b in buttons:
            w, h = meet(a["r"], b["r"])
            if w > 8 and h > 6 and popup[a["i"]] == popup[b["i"]] and b["i"] not in ancestors(a["i"]) and a["i"] not in ancestors(b["i"]):
                flag("button", a, words(a["n"]), other=b["n"][:110], otherRect=b["r"], otherId=b["id"])
    if d["page"].startswith("arrive-") and "-popup" not in d["page"] and not re.search(r"-s\d+$", d["page"]):
        f = d.get("focus")
        name = (f or {}).get("name") or ""
        where_ = "nothing" if not f else "%s '%s' #%s" % (f["type"], name, f["automationId"])
        bad = not f or f["type"] in ("Button", "CheckBox", "MenuItem") and (CHANGES.search(name) or CHANGES.search(f["automationId"] or ""))
        flags.append(dict(where, flag="focus" if bad else "focus-ok", text=where_, id=None, cls=None, rect=(f or {}).get("rect")))
    if crops:
        for k, fl in enumerate(flags):
            if fl["flag"] in ("focus", "focus-ok", "dim") or not fl["rect"]:
                continue
            r = fl["rect"]
            box = (max(0, int(r[0]) - 60), max(0, int(r[1]) - 40), min(img.width, int(r[0] + r[2]) + 60), min(img.height, int(r[1] + r[3]) + 40))
            if box[2] > box[0] and box[3] > box[1]:
                fl["crop"] = os.path.join(crops, "%s-%s-%03d.png" % (fl["flag"], os.path.basename(path)[:-5][:60], k))
                img.crop(box).save(fl["crop"])
    return flags


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("folders", nargs="+")
    ap.add_argument("--report", required=True)
    ap.add_argument("--crops")
    a = ap.parse_args()
    if a.crops:
        os.makedirs(a.crops, exist_ok=True)
    flags = []
    for folder in a.folders:
        for path in sorted(glob.glob(os.path.join(folder, "*.json"))):
            flags += analyze(path, a.crops)
    with open(a.report, "w", encoding="utf-8") as f:
        json.dump(flags, f, indent=1)
    counts = {}
    for fl in flags:
        counts[(fl["theme"], fl["flag"])] = counts.get((fl["theme"], fl["flag"]), 0) + 1
    for key in sorted(counts):
        print("%-10s %-9s %d" % (key + (counts[key],)))


if __name__ == "__main__":
    main()
