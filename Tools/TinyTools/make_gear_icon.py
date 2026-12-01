"""
Draws the field / village settings button's gear: a white eight-tooth gear with a round
hole, on transparency, 128 x 128, anti-aliased by drawing 8x larger and scaling down.

    python make_gear_icon.py [out.png]

Default output: WindingTale2/Assets/Resources/Others/SettingsGear.png (loaded in code by
GameSettingsMenu as Resources "Others/SettingsGear").
"""
import math
import os
import sys

from PIL import Image, ImageDraw

SIZE = 128
SUPER = 8
TEETH = 8

# Radii as fractions of half the icon.
OUTER = 0.92      # tooth tips
ROOT = 0.70       # between the teeth
HOLE = 0.30       # the hole in the middle
TOOTH_TIP = 0.40  # tip width, as a share of one tooth's pitch
TOOTH_BASE = 0.58  # base width, as a share of one tooth's pitch


def gear_outline(cx, cy, half):
    points = []
    pitch = 2 * math.pi / TEETH
    for i in range(TEETH):
        centre = i * pitch - math.pi / 2
        base_half = pitch * TOOTH_BASE / 2
        tip_half = pitch * TOOTH_TIP / 2
        # Root arc from the end of the last tooth to the start of this one.
        prev_end = centre - pitch + base_half
        start = centre - base_half
        for k in range(8):
            a = prev_end + (start - prev_end) * k / 7
            points.append((cx + math.cos(a) * half * ROOT, cy + math.sin(a) * half * ROOT))
        # The tooth: up its left flank, across the tip, down the right flank.
        points.append((cx + math.cos(centre - tip_half) * half * OUTER, cy + math.sin(centre - tip_half) * half * OUTER))
        points.append((cx + math.cos(centre + tip_half) * half * OUTER, cy + math.sin(centre + tip_half) * half * OUTER))
        points.append((cx + math.cos(centre + base_half) * half * ROOT, cy + math.sin(centre + base_half) * half * ROOT))
    return points


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    default_out = os.path.join(here, "..", "..", "WindingTale2", "Assets", "Resources", "Others", "SettingsGear.png")
    out = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else default_out)

    big = SIZE * SUPER
    half = big / 2
    mask = Image.new("L", (big, big), 0)
    draw = ImageDraw.Draw(mask)
    draw.polygon(gear_outline(half, half, half), fill=255)
    r = half * HOLE
    draw.ellipse((half - r, half - r, half + r, half + r), fill=0)

    mask = mask.resize((SIZE, SIZE), Image.LANCZOS)
    icon = Image.new("RGBA", (SIZE, SIZE), (255, 255, 255, 0))
    icon.putalpha(mask)
    icon.save(out)
    print("Wrote", out)


if __name__ == "__main__":
    main()
