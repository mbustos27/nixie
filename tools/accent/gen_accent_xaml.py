"""Nixie 1.13: writes ui/FluentFin/Styles/Accent.xaml from WinUI's generic.xaml and App.xaml's accent ramp.

Accent.xaml holds WinUI's accent brushes as the app's own, so Settings > Appearance > Accent color (Services/AccentTheme.cs)
can recolour them in place. Run it after a WinUI update (AccentXamlTests fails with "regenerate it" when generic.xaml has an
accent brush Accent.xaml lacks):

    python tools/accent/gen_accent_xaml.py <generic.xaml> [--check]

<generic.xaml>: %USERPROFILE%/.nuget/packages/microsoft.windowsappsdk.winui/<version>/lib/native/Microsoft.UI/Themes/generic.xaml
(the version the app restores: ui/FluentFin/obj/project.assets.json). --check compares instead of writing (exit 1 if they
differ). Reads only those two files and writes only Accent.xaml.
"""
import re
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
APP_XAML = REPO / 'ui' / 'FluentFin' / 'App.xaml'
OUT = REPO / 'ui' / 'FluentFin' / 'Styles' / 'Accent.xaml'
RAMP_KEYS = ['SystemAccentColor', 'SystemAccentColorLight1', 'SystemAccentColorLight2', 'SystemAccentColorLight3',
             'SystemAccentColorDark1', 'SystemAccentColorDark2', 'SystemAccentColorDark3']


def theme_dictionary(text, name):
    m = re.search(r'<ResourceDictionary x:Key="%s">(.*?)</ResourceDictionary>' % name, text, re.S)
    if not m:
        sys.exit(f'no "{name}" theme dictionary')
    return m.group(1)


def ramp(side):
    body = theme_dictionary(APP_XAML.read_text(encoding='utf-8-sig'), side)
    return {k: re.search(r'<Color x:Key="%s">(#[0-9A-Fa-f]{6})</Color>' % k, body).group(1) for k in RAMP_KEYS}


def side(generic, generic_side, app_side):
    body = theme_dictionary(generic, generic_side)
    steps = ramp(app_side)
    bases = []
    # (generic.xaml writes the reveal brushes as media:SolidColorBrush: the same brush)
    for m in re.finditer(r'<(?:media:)?SolidColorBrush x:Key="(\w+)"([^>]*)/>', body):
        cm =re.search(r'Color="\{ThemeResource (SystemAccentColor\w*)\}"', m.group(2))
        if cm:
            om = re.search(r'Opacity="([\d.]+)"', m.group(2))
            bases.append((m.group(1), steps[cm.group(1)], om.group(1) if om else None))
    # the gradients with an accent stop (a focused text box's underline: TextControlElevationBorderFocusedBrush), each stop's
    # colour written out: the accent's as App.xaml's ramp has it, the others as the same generic.xaml dictionary has them
    gradients = []
    for m in re.finditer(r'<LinearGradientBrush x:Key="(\w+)"[^>]*>.*?</LinearGradientBrush>', body, re.S):
        if 'SystemAccentColor' not in m.group(0):
            continue

        def colour(ref):
            name = ref.group(2)
            if name in steps:
                return steps[name]
            found = re.search(r'<Color x:Key="%s">(#[0-9A-Fa-f]{6,8})</Color>' % name, body)
            if not found:
                sys.exit(f'{m.group(1)}: no colour for {name} in generic.xaml\'s {generic_side}')
            return found.group(1)

        text = re.sub(r'\{(ThemeResource|StaticResource) (\w+)\}', colour, m.group(0))
        lines = text.split('\n')
        indent = min(len(l) - len(l.lstrip()) for l in lines[1:] if l.strip())
        lines = [lines[0].strip()] + [l[indent:].rstrip() if l.strip() else '' for l in lines[1:]]
        gradients.append((m.group(1), lines))
    # every control key that aliases one (at any depth), as a brush of its own with that brush's colour and opacity: no
    # StaticResource here, as WinUI resolves an alias of a theme dictionary against the theme shown when it is first read (the
    # other side's aliases came out in this side's colours: 1.13's log)
    known = {k: ('solid', c, o) for k, c, o in bases}
    known.update({k: ('gradient', lines, None) for k, lines in gradients})
    aliases = re.findall(r'<StaticResource x:Key="(\w+)" ResourceKey="(\w+)"', body)
    chosen = []
    changed = True
    while changed:
        changed = False
        for k, r in aliases:
            if r in known and k not in known:
                known[k] = known[r]
                chosen.append((k, r) + known[r])
                changed = True
    return bases, gradients, chosen


def high_contrast(generic, keys):
    body = theme_dictionary(generic, 'HighContrast')
    entries = {}
    for m in re.finditer(r'<([\w:]+) x:Key="(\w+)"[^>]*?(/>|>.*?</\1>)', body, re.S):
        entries.setdefault(m.group(2), re.sub(r'\s+', ' ', m.group(0)).replace('<media:', '<'))
    need, seen, out = list(keys), set(), []
    while need:
        k = need.pop(0)
        if k in seen:
            continue
        seen.add(k)
        if k not in entries:
            sys.exit(f'generic.xaml has no high contrast value for {k}')
        # the two WinUI gives the accent ramp's SystemAccentColor: the system's highlight (never a colour of the theme's)
        e = entries[k].replace('{ThemeResource SystemAccentColor}', '{ThemeResource SystemColorHighlightColor}')
        # a gradient (the focused underline): high contrast draws a text box's focused border in SystemControlHighlightAccentBrush
        # (generic.xaml's TextControlBorderBrushFocused there), all of it the user's highlight colour
        if e.startswith('<LinearGradientBrush'):
            e = f'<StaticResource x:Key="{k}" ResourceKey="SystemControlHighlightAccentBrush" />'
        out.append(e)
        for r in re.findall(r'ResourceKey="(\w+)"', e) + re.findall(r'\{(?:Static|Theme)Resource (\w+)\}', e):
            if not r.startswith('SystemColor'):
                need.append(r)
    brushes = [e for e in out if not e.startswith('<StaticResource')]
    if any(not e.startswith('<SolidColorBrush') for e in brushes):
        sys.exit('a high contrast value that is not a SolidColorBrush or an alias')
    done = {re.search(r'x:Key="(\w+)"', e).group(1) for e in brushes}
    pending = [e for e in out if e.startswith('<StaticResource')]
    ordered = []
    while pending:
        ready = [e for e in pending if re.search(r'ResourceKey="(\w+)"', e).group(1) in done
                 or re.search(r'ResourceKey="(\w+)"', e).group(1).startswith('SystemColor')]
        if not ready:
            sys.exit('high contrast aliases that name each other')
        for e in ready:
            ordered.append(e)
            pending.remove(e)
            done.add(re.search(r'x:Key="(\w+)"', e).group(1))
    return brushes + ordered


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if len(args) != 1:
        sys.exit(__doc__)
    generic_path = Path(args[0])
    generic = generic_path.read_text(encoding='utf-8')
    version = re.search(r'microsoft\.windowsappsdk\.winui[\\/]+([\d.]+)', str(generic_path), re.I)
    version = version.group(1) if version else '?'
    sides = {'Dark': side(generic, 'Default', 'Dark'), 'Light': side(generic, 'Light', 'Light')}
    keys = []
    for bases, gradients, chosen in sides.values():
        for k in [b[0] for b in bases] + [g[0] for g in gradients] + [c[0] for c in chosen]:
            if k not in keys:
                keys.append(k)

    lines = [
        '<?xml version="1.0" encoding="utf-8" ?>',
        '<!--',
        "    Nixie 1.13: the accent of WinUI's own controls (toggle switches, links, combo boxes, sliders, check boxes, progress rings,",
        "    selection), as brushes the app owns, so Settings > Appearance > Accent color can recolour them in place (AccentTheme). WinUI's",
        f"    generic.xaml (Microsoft.WindowsAppSDK.WinUI {version}) fills each from a SystemAccentColor step through a brush of its own and",
        "    aliases its control keys to those with StaticResource, which resolves inside generic.xaml: overriding the colours alone",
        "    reaches no control already drawn, and writing a theme dictionary's entry at run time breaks RequestedTheme=\"Dark\" parts of",
        "    a light window (GlassSolidInPlaceTests). So: every SolidColorBrush of generic.xaml's Dark (\"Default\") and Light dictionaries",
        "    that takes its colour from a SystemAccentColor step, with that step's colour as App.xaml's ramp has it today (so the theme's",
        "    own look is unchanged), every gradient with such a stop (a focused text box's underline) with its stops' colours written",
        "    out, and every control key that aliases one of them, as a brush of its own in the same colour and opacity (no",
        "    StaticResource: an alias in a theme dictionary resolves against the theme shown when it is first read, so the other",
        "    side's came out in this side's colours). Merged in App.xaml right after XamlControlsResources, so the app's own",
        "    dictionaries (merged after it) still win for any key they define.",
        "    Its HighContrast dictionary is generic.xaml's own for the same keys (system colours; never recoloured; a gradient is",
        "    the focused border high contrast draws), and it has no Default dictionary.",
        "    Generated by tools/accent/gen_accent_xaml.py from generic.xaml; AccentXamlTests checks it against App.xaml's ramp.",
        '-->',
        '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        '    <ResourceDictionary.ThemeDictionaries>',
    ]
    def gradient(key, body, alias_of=None):
        first = re.sub(r'x:Key="\w+"', f'x:Key="{key}"', body[0], count=1)
        out = ['            ' + first + (f'<!--  {alias_of}  -->' if alias_of else '')]
        out += [('            ' + l) if l else '' for l in body[1:]]
        return out

    for name, (bases, gradients, chosen) in sides.items():
        lines.append(f'        <ResourceDictionary x:Key="{name}">')
        lines.append(f"            <!--  the brushes (each: the ramp step generic.xaml gives it, in {name})  -->")
        for key, color, opacity in bases:
            lines.append(f'            <SolidColorBrush x:Key="{key}" Color="{color}"' + (f' Opacity="{opacity}"' if opacity else '') + ' />')
        lines.append("            <!--  the gradients with an accent stop (a focused text box's underline), every stop's colour written out  -->")
        for key, body in gradients:
            lines += gradient(key, body)
        lines.append('            <!--  the control keys that alias them, each a brush of its own in its colour (the comment: the one it aliases)  -->')
        for k, r, kind, value, opacity in chosen:
            if kind == 'gradient':
                lines += gradient(k, value, r)
            else:
                lines.append(f'            <SolidColorBrush x:Key="{k}" Color="{value}"' + (f' Opacity="{opacity}"' if opacity else '') + f' /><!--  {r}  -->')
        lines.append('        </ResourceDictionary>')
    lines += [
        '        <!--',
        "            high contrast: WinUI's own values (generic.xaml's HighContrast), so the system colours win here too; but for the two",
        "            WinUI gives the accent ramp's SystemAccentColor, which are the highlight colour here (never a colour of the theme's)",
        '        -->',
        '        <ResourceDictionary x:Key="HighContrast">',
    ]
    lines += ['            ' + e for e in high_contrast(generic, keys)]
    lines += ['        </ResourceDictionary>', '    </ResourceDictionary.ThemeDictionaries>', '</ResourceDictionary>']
    text = '\r\n'.join(lines) + '\r\n'

    if '--check' in sys.argv:
        current = OUT.read_bytes().decode('utf-8-sig').replace('\r\n', '\n')
        same = current == text.replace('\r\n', '\n')
        print('Accent.xaml is up to date' if same else 'Accent.xaml differs: run without --check to regenerate it')
        sys.exit(0 if same else 1)
    OUT.write_bytes(text.encode('utf-8'))
    print(f'wrote {OUT} ({len(keys)} keys, WinUI {version})')


if __name__ == '__main__':
    main()
