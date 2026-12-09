"""Crea l'icona a più risoluzioni da logo.jpg. Richiede Pillow.

    python tools/make_icon.py [anteprima.png]

Da 64 px in su c'è l'immagine intera, ritagliata a quadrato. Sotto, la figura intera diventerebbe
illeggibile e resta la testa: la sagoma chiara sul blu si riconosce anche a 16 px, il solo volto no.
Nessuna deformazione né ritocco ai colori. Se cambi logo.jpg, ricontrolla HEAD.
"""
import sys
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "Streamturn" / "Assets" / "streamturn.ico"
HEAD = (130, 2, 526, 398)  # sinistra, alto, destra, basso, in pixel di logo.jpg
SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)

logo = Image.open(ROOT / "logo.jpg").convert("RGB")
side = min(logo.size)
left = (logo.width - side) // 2
whole = (left, 0, left + side, side)


def frame(size):
    box = HEAD if size <= 48 else whole
    return logo.crop(box).resize((size, size), Image.Resampling.LANCZOS).convert("RGBA")


frames = [frame(s) for s in SIZES]
frames[-1].save(OUT, format="ICO", sizes=[(s, s) for s in SIZES], append_images=frames[:-1], bitmap_format="bmp")
print(f"{OUT} ({OUT.stat().st_size} byte)")

if len(sys.argv) > 1:  # ogni misura a grandezza reale e ingrandita, su fondo scuro e chiaro
    sheet = Image.new("RGB", (1040, 420), "#1c1c1c")
    sheet.paste("#eeeeee", (0, 210, 1040, 420))
    for y in (10, 220):
        x = 10
        for f in frames[:6]:
            sheet.paste(f, (x, y))
            big = f.resize((128, 128), Image.Resampling.NEAREST)
            sheet.paste(big, (x, y + 60))
            x += 140
    sheet.paste(frames[7], (860, 10))
    sheet.save(sys.argv[1])
