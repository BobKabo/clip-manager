# Erzeugt alle Bilder mit dem Logo von eyt.to: Programm-Icon, Einblendung, README und Installations-Assistent.
# Aufruf (einmalig, Ergebnis liegt im Repo): python installer/bilder-erzeugen.py
import random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

root = Path(__file__).resolve().parent
repo = root.parent
assets = repo / "src/ClipManager/Assets"
FONT = assets / "Fonts/Nozzle-900.ttf"

INK, SIDE, SIGNAL = (17, 18, 20), (80, 99, 13), (200, 255, 0)

# Wie eyt.to/favicon.svg, Feld 16 x 16: (x, y, Breite, Höhe). Auch in EytLogo.cs und SiteStyles.xaml.
PIXELS = [(4, 1, 4, 2), (2, 3, 2, 4), (8, 3, 2, 4), (4, 7, 4, 2), (2, 9, 2, 4), (8, 9, 2, 4), (4, 13, 4, 2), (12, 13, 3, 2)]
TILE = [(0, 0), (13, 0), (16, 3), (16, 16), (0, 16)]


def tile(size, edge=0):
    """Kachel mit Acht. edge = Rand in Logo-Pixeln, damit sie sich auch von Dunklem abhebt."""
    k = 64
    img = Image.new("RGBA", (16 * k, 16 * k), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.polygon([(x * k, y * k) for x, y in TILE], fill=(SIDE if edge else INK) + (255,))
    if edge:
        # Innere Kachel gleichmäßig eingerückt, an der Schräge um edge * (2 - Wurzel 2)
        e, s = edge, edge * (2 - 2 ** 0.5)
        inner = [(e, e), (13 - e + s, e), (16 - e, 3 + e - s), (16 - e, 16 - e), (e, 16 - e)]
        d.polygon([(x * k, y * k) for x, y in inner], fill=INK + (255,))
    digit(d, 0, 0, k)
    return img.resize((size, size), Image.BOX if size <= 16 * k else Image.NEAREST)


def dotted(size, color):
    """Kachel mit Punkt unten rechts, dort wo im Logo der Punkt der „8.“ sitzt."""
    img, k = tile(size * 8), size * 8 / 16
    d = ImageDraw.Draw(img)
    d.ellipse((9 * k, 9 * k, 16 * k - 1, 16 * k - 1), fill=INK + (255,))
    d.ellipse((9.8 * k, 9.8 * k, 15.6 * k, 15.6 * k), fill=color + (255,))
    return img.resize((size, size), Image.LANCZOS)


def digit(d, left, top, k):
    for x, y, w, h in PIXELS:
        d.rectangle((left + x * k, top + y * k, left + (x + w) * k - 1, top + (y + h) * k - 1), fill=SIGNAL)


def side(w, h):
    """Hohes Bild links im Assistenten: Zeichen-Raster wie auf der Webseite, Logo und Name."""
    img = Image.new("RGB", (w, h), INK)
    d = ImageDraw.Draw(img)
    rnd = random.Random(8)
    cell = w / 12
    for row in range(int(h / cell) + 1):
        for column in range(12):
            y = (row + 0.5) * cell / h
            if 0.22 < y < 0.75:
                continue
            level = rnd.random() ** 3
            r = cell * (0.06 + 0.22 * level)
            color = tuple(round(a + (b - a) * (0.18 + 0.3 * level)) for a, b in zip(INK, SIGNAL))
            cx, cy = (column + 0.5) * cell, (row + 0.5) * cell
            d.rectangle((cx - r, cy - r, cx + r, cy + r), fill=color)
    k = max(1, round(w * 0.6 / 14))
    digit(d, round((w - 13 * k) / 2) - 2 * k, round(h * 0.26), k)
    font = ImageFont.truetype(str(FONT), round(w * 0.17))
    d.text((w / 2, h * 0.67), "CLIPPY", font=font, fill=(236, 234, 226), anchor="mm")
    return img


sizes = [16, 20, 24, 32, 48, 64, 128, 256]
icons = [tile(s) for s in sizes]
icons[-1].save(assets / "eyt.ico", sizes=[(s, s) for s in sizes], append_images=icons[:-1])
tile(256).save(assets / "eyt.png", optimize=True)
tile(512).save(repo / "docs/logo.png", optimize=True)
tile(416, edge=0.5).save(repo / "src/ClippyMini/logo.png", optimize=True)

# Symbol neben der Uhr, solange die eingebaute Aufnahme läuft (roter Punkt) oder ruht (gelber Punkt)
for name, color in (("aufnahme", (255, 77, 82)), ("pause", (245, 184, 61))):
    for size in (16, 20, 24, 32, 40, 48):
        dotted(size, color).save(repo / f"src/ClippyMini/symbole/{name}-{size}.png", optimize=True)

# Inno Setup wählt die passende Größe selbst (100 %, 150 %, 200 %)
for scale in (100, 150, 200):
    side(round(164 * scale / 100), round(314 * scale / 100)).save(root / f"seite-{scale}.png", optimize=True)
    tile(round(55 * scale / 100), edge=0.5).save(root / f"logo-{scale}.png", optimize=True)
print("fertig")
