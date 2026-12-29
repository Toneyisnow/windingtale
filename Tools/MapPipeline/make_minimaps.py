"""
Makes the battlefield's mini maps: every chapter's original 2D map, reduced to 4 x 4 pixels
a tile the way the DOS game does it -- every sixth pixel of every sixth row, no smoothing.

    python make_minimaps.py [NN ...]        (default: every battle chapter, 01-31)

Reads   Resources/Original/Maps/NN/Chapter-NN.png   (24 x 24 pixels a tile, no debug grid)
Writes  WindingTale2/Assets/Resources/Minimaps/Minimap_NN.bytes   (a PNG)

The PNG is named .bytes so that Unity takes it as raw data: the .meta files are not in git,
and a default texture import would rescale the picture to a power of two and compress it.
MiniMapPanel decodes it, and draws the chests and creatures on top.
"""
import json
import os
import sys

from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MAPS = os.path.join(ROOT, "Resources", "Original", "Maps")
DATA = os.path.join(ROOT, "WindingTale2", "Assets", "Resources", "Data", "Chapters")
OUT = os.path.join(ROOT, "WindingTale2", "Assets", "Resources", "Minimaps")

TILE = 24
STEP = 6


def make(chapter):
    with open(os.path.join(DATA, f"Chapter_{chapter:02d}.json"), encoding="utf-8-sig") as f:
        data = json.load(f)
    source = Image.open(os.path.join(MAPS, f"{chapter:02d}", f"Chapter-{chapter:02d}.png")).convert("RGB")

    expected = (data["Width"] * TILE, data["Height"] * TILE)
    if source.size != expected:
        raise SystemExit(f"chapter {chapter:02d}: map is {source.size}, the chapter data says {expected}")

    small = Image.new("RGB", (source.width // STEP, source.height // STEP))
    small.putdata([source.getpixel((x * STEP, y * STEP))
                   for y in range(small.height) for x in range(small.width)])

    path = os.path.join(OUT, f"Minimap_{chapter:02d}.bytes")
    small.save(path, format="PNG", optimize=True)
    print(f"{chapter:02d}: {data['Width']} x {data['Height']} tiles -> {small.size}")


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for number in [int(a) for a in sys.argv[1:]] or range(1, 32):
        make(number)
