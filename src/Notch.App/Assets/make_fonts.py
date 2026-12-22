"""Makes the fonts of the Sharp & techy, Playful & bold and Ultra minimal styles, in Assets/Fonts.

WPF cannot use a variable font's weights, so each weight a style uses is cut out of it as a font of its own, with
only the Latin letters, digits and signs; the FontFamily lists in Themes/Looks fall back to Inter for the rest.

WPF cannot set text in capitals or space its letters either. The small labels on cards are set in capitals in these
styles, so there is a "Notch ... Caps" copy for each, whose small letters look like the capitals and whose letters
stand further apart. The text itself stays as written, for screen readers.

    pip install fonttools
    python make_fonts.py <folder with Geist.ttf, GeistMono.ttf, SpaceGrotesk.ttf and Doto.ttf from Google Fonts>
"""

import pathlib
import sys

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

OUT = pathlib.Path(__file__).parent / "Fonts"
WEIGHTS = {400: "Regular", 500: "Medium", 600: "SemiBold", 700: "Bold", 900: "Black"}

# Basic Latin to Latin Extended-A, then general punctuation, currency, letter-like signs, arrows and maths.
LETTERS = [*range(0x20, 0x180), *range(0x2010, 0x2060), *range(0x20A0, 0x20C0), 0x2116, 0x2122, *range(0x2190, 0x219A),
           0x2212, 0x221E, 0x2248, 0x2260, 0x2264, 0x2265, 0x25CB, 0x25CF, 0x2713]


def trim(font):
    options = subset.Options()
    options.layout_features = ["kern", "mark", "mkmk", "ccmp", "locl", "tnum", "calt", "liga"]
    options.name_IDs = ["*"]
    options.notdef_outline = True
    cut = subset.Subsetter(options)
    cut.populate(unicodes=LETTERS)
    cut.subset(font)


def name(font, family, weight):
    style = WEIGHTS[weight]
    table = font["name"]
    table.names = [n for n in table.names if n.nameID not in (1, 2, 3, 4, 6, 16, 17, 21, 22, 25)]
    plain = weight in (400, 700)
    ids = {1: family if plain else f"{family} {style}", 2: style if plain else "Regular", 3: f"{family} {style} for Notch",
           4: f"{family} {style}", 6: f"{family.replace(' ', '')}-{style}"}
    if not plain:
        ids |= {16: family, 17: style}
    for key, value in ids.items():
        table.setName(value, key, 3, 1, 0x409)
    font["OS/2"].usWeightClass = weight
    font["OS/2"].fsSelection = (font["OS/2"].fsSelection & ~0x61) | (0x20 if weight == 700 else 0x40)
    font["head"].macStyle = 1 if weight == 700 else 0
    if "STAT" in font:
        del font["STAT"]


def cut(source, file, family, weight, **axes):
    font = TTFont(source)
    instancer.instantiateVariableFont(font, {"wght": weight, **axes}, inplace=True)
    trim(font)
    name(font, family, weight)
    font.save(OUT / f"{file}-{WEIGHTS[weight]}.ttf")


def caps(source, file, family, tracking):
    font = TTFont(source)
    trim(font)
    for table in font["cmap"].tables:
        for code in list(table.cmap):
            upper = chr(code).upper()
            if len(upper) == 1 and ord(upper) in table.cmap:
                table.cmap[code] = table.cmap[ord(upper)]
    extra = round(font["head"].unitsPerEm * tracking)
    for glyph, (width, bearing) in font["hmtx"].metrics.items():
        if width:
            font["hmtx"][glyph] = (width + extra, bearing)
    name(font, family, 400)
    font.save(OUT / f"{file}-Regular.ttf")


def main(folder):
    for weight in (400, 500, 600, 700):
        cut(folder / "Geist.ttf", "Geist", "Geist", weight)
    for weight in (400, 500, 600):
        cut(folder / "GeistMono.ttf", "GeistMono", "Geist Mono", weight)
    for weight in (400, 500, 700):
        cut(folder / "SpaceGrotesk.ttf", "SpaceGrotesk", "Space Grotesk", weight)
    cut(folder / "Doto.ttf", "Doto", "Doto", 900, ROND=0)

    caps(OUT / "GeistMono-Medium.ttf", "NotchMonoCaps", "Notch Mono Caps", 0.08)
    caps(OUT / "SpaceGrotesk-Bold.ttf", "NotchGroteskCaps", "Notch Grotesk Caps", 0.06)
    caps(OUT / "Inter-Medium.ttf", "NotchSansCaps", "Notch Sans Caps", 0.12)


main(pathlib.Path(sys.argv[1]))
