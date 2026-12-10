# Nixie's brand files

## The logo (from 1.12.2)

The owner's art of 2026-12-06: an orange two-line neon N in a glass nixie tube on a black stand, on a dark navy plate.
From 1.14 the plate is warm charcoal (`#221B17` at the top to `#17110E` at the foot): `make_icons.py` swaps the
master's navy for it in linear light, keeping the tube's glow, and the tube's own orange, `#FF801C`, is Nixie's
default accent color.
The master is `tools/icons/nixie-master.webp` (2000 × 2000), and `tools/icons/make_icons.py` makes every size from it
(Pillow only; run it with `backend\.venv\Scripts\python.exe -I tools\icons\make_icons.py`):

- **40 px and up** (40, 48, 64, 128, 256 and the package manifest's 55, 63, 66, 75): the master cropped so the tube
  fills 80% of the icon's height, sharpened for the size, with a brighter glass edge so the outline still reads at 48
  and 64 px, on a rounded plate with see-through corners.
- **16, 20, 24 and 32 px** are drawn on the pixel grid (`SMALL` in the script; `tools/icons/small-<size>.svg` are the
  same shapes as SVG): one thicker N, orange with a bright core at 24 and 32, and the tube as a one-pixel dome and a
  stand of one or two rows. The tube is what keeps it from reading as any other orange or red N.
- **`Nixie.ico`** holds 16, 20, 24, 32, 40, 48, 64 and 256.
- **The installer's pictures** (`--installer`, on by default) are `tools/release/installer/panel-dialog.png` (164 × 312:
  the charcoal plate with the tube, an amber glow behind it and one thin amber horizon line) and `panel-banner.png`
  (80 × 58); `make-installer-art.ps1` puts them on a plain white page, the size WiX wants.
- **The tube inside the app follows the accent color** (1.14): the window's icon (Alt+Tab, and the taskbar button
  when Nixie isn't pinned) and About's logo are these files recolored at run time
  (`ui/FluentFin.Core/Theming/TubeTint.cs`: only pixels with more color than the plate, OKLCH chroma 0.014 and up,
  change, so the plate must stay below it; the script checks). With Theme's own, they glow in the theme's own dark
  accent. The exe's icon, the Start menu, a pinned taskbar button (its shortcut keeps the installed icon) and the
  installer keep `#FF801C`.
- **Nixie for TV** gets its launcher icon (the tube on transparent over the plate as a vector) and its 320 × 180
  banner (the tube and NIXIE in the N's neon) with `--tv-res <nixie-tv>\app\src\nixie\res`.
- `--sheet`, `--previews` and `--social` write a contact sheet of every size, the owner's previews, and 1280 × 640
  social previews for both repositories with the logo.

The files below are the README banners and the earlier dusk social preview.

- `banner-dark.svg`: the README banner at dusk, for GitHub's dark mode (1280 × 320).
- `banner-light.svg`: the same banner at noon, for the light mode.
- `social-preview.svg`: the repository's link preview (1280 × 640), dusk.
- `social-preview.png`: that preview rendered, for GitHub's Settings › General › Social preview (it takes PNG, JPG
  or GIF, not SVG).

All of it is drawn by hand from the app's own shapes and colours, with no stock art:

- **The dusk scene** follows `ui/FluentFin.Core/Theming/DuskScene.cs`: the sky's colours, the striped sun with its
  three rings, the curved four-point sparkles, and the hills and saguaro from
  `ui/FluentFin/Controls/AmbientBackdropView.xaml`. The app paints the sky in flat bands; here it is one smooth
  gradient, because at link-card size the bands read as banding. The social preview has no scanlines for the same
  reason: three-pixel lines shimmer when a card scales the image down.
- **The wordmark** is "NIXIE" in [Monoton](https://fonts.google.com/specimen/Monoton) (SIL Open Font License 1.1;
  the font and its licence ship in `ui/FluentFin/Assets/Fonts`), turned into outlines and letter-spaced 0.06 em as
  `ui/FluentFin/Controls/AppWordmark.cs` sets it. Lit like the sign-in card's: the tube `#FFC4A6` with a hot-pink
  glow `#F96985` and a wide nixie-orange halo `#FF7A50` at dusk, crimson `#BC1E47` with one faint crimson glow at
  noon.
- **The glass card** uses the panel colours in `ui/FluentFin/Styles/Glass.xaml`: the plum tint `#34181D` (noon:
  `#FFF3F1`), a lit top edge, and the text colours `#F8EFF0` / `#D3BFC1` (noon: `#2D0F16` / `#633A41`).
- **The text** is real text in Segoe UI Variable, with system fonts after it on other systems. The banners say "A
  Windows Jellyfin and Silo client / with mpv playback and four themes"; the social preview only "A Windows Jellyfin
  and Silo client", at 43 px so it ends under the wordmark's E, which still reads when a chat app shows the card about
  400 px wide. Check a new version at that size before uploading it. Silo is named in plain text only, never with its
  logo.

## The palette

- **Sky, top to horizon:** dusk `#500723` `#BC1E47` `#E6385F` `#EC6A79` `#F96985` `#F7AA9C`; noon `#FFF4EE`
  `#F9C9BF` `#F5A8A5` `#F7AA9C` `#F38C7D` `#EC6A79`.
- **Sun, top to bottom:** dusk `#F5A8A5` to `#F96985`; noon `#FFF4EE` to `#EC6A79`.
- **Hills, far to near:** dusk `#C73153` `#BC1E47` `#500723`; noon `#F0849A` `#BC1E47` `#500723`.
- **Accent:** Nixie (the default, from 1.14): the tube's glow `#FF801C` on dark, `#A54D00` on light. The themes' own
  ("Theme's own"): dusk `#F96985`; noon `#BC1E47`.
- **The logo's plate:** warm charcoal `#221B17` to `#17110E` (navy until 1.12.5).

## Changing them

The SVGs are plain text: edit the tagline in its `<text>` elements, and keep the dark and light banners in step. The
wordmark's letters are Monoton's own outlines; to set other letters, export them from the font (WPF's
`GlyphTypeface.GetGlyphOutline` gives the path data).

To render `social-preview.png` again, use Edge's headless mode, off-screen inside the repository's job-object
runner, from the repository folder (msedge.exe is in `C:\Program Files (x86)\Microsoft\EdgeCore\<version>` when the
Edge browser itself is not installed):

```powershell
backend\.venv\Scripts\python.exe -I tools\backend-bench\hidden_run.py --timeout 60 -- `
  <path to msedge.exe> --headless --disable-gpu --no-first-run --hide-scrollbars --force-device-scale-factor=1 `
  --user-data-dir=<a scratch folder> --window-size=1280,640 --screenshot=<scratch>\social-preview.png `
  file:///<repository>/docs/brand/social-preview.svg
```

Then save it over `docs/brand/social-preview.png` (keep it under 1 MB; it is about 300 KB) and upload it again on
GitHub: **Settings › General › Social preview › Edit › Upload an image**.
