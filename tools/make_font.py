"""Crea i due pesi di Geist usati dall'app, con le istruzioni che allineano i tratti ai pixel: WPF le segue in modalità
Display, e al 100% il testo resta nitido.

pip install fonttools ttfautohint-py
python tools/make_font.py "Geist[wght].ttf"      (da github.com/google/fonts, cartella ofl/geist)
"""
import io, sys
from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
from ttfautohint import ttfautohint

FAMILY = "Geist JSound"
OUT = Path(__file__).parent.parent / "src/JSoundManager/Assets/Fonts"

for weight, style in (400, "Regular"), (500, "Medium"):
    font = instantiateVariableFont(TTFont(sys.argv[1]), {"wght": weight})
    names = font["name"]
    for i in 16, 17, 21, 22, 25:
        names.removeNames(nameID=i)
    regular = style == "Regular"
    values = {1: FAMILY if regular else f"{FAMILY} {style}", 2: "Regular", 3: f"{FAMILY}-{style}", 4: f"{FAMILY} {style}", 6: f"GeistJSound-{style}"}
    if not regular:
        values |= {16: FAMILY, 17: style}
    for i, value in values.items():
        names.setName(value, i, 3, 1, 0x409)
    font["OS/2"].usWeightClass = weight
    for table in "STAT", "gasp", "fpgm", "prep", "cvt ":
        if table in font:
            del font[table]
    data = io.BytesIO()
    font.save(data)
    (OUT / f"GeistJSound_{weight}{style}.ttf").write_bytes(ttfautohint(in_buffer=data.getvalue(), no_info=True))
