"""Generate the Fushi Study Bridge extension icons (simple PNGs) with Pillow.

Run from the extension directory:
    python tools/generate-icons.py

Design: indigo→blue rounded tile, white bridge (deck + arch) with an upward
"send" arrow above it. Rendered at 1024 px and downscaled with Lanczos.
"""
from pathlib import Path

from PIL import Image, ImageDraw

SIZE = 1024
OUT_DIR = Path(__file__).resolve().parent.parent / "assets" / "icons"
SIZES = (16, 32, 48, 128)


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def build_master() -> Image.Image:
    top = (79, 70, 229)      # indigo-600
    bottom = (29, 78, 216)   # blue-700
    gradient = Image.new("RGB", (SIZE, SIZE))
    gd = ImageDraw.Draw(gradient)
    for y in range(SIZE):
        gd.line([(0, y), (SIZE, y)], fill=lerp(top, bottom, y / (SIZE - 1)))

    mask = Image.new("L", (SIZE, SIZE), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, SIZE - 1, SIZE - 1], radius=232, fill=255)

    image = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    image.paste(gradient, (0, 0), mask)

    # soft top-left sheen
    sheen = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    ImageDraw.Draw(sheen).ellipse([-260, -360, 760, 480], fill=(255, 255, 255, 26))
    sheen.putalpha(Image.composite(sheen.getchannel("A"), Image.new("L", (SIZE, SIZE), 0), mask))
    image.alpha_composite(sheen)

    d = ImageDraw.Draw(image)
    white = (255, 255, 255, 255)
    stroke = 56

    # bridge deck
    d.line([(214, 342), (810, 342)], fill=white, width=stroke)
    for cx in (214, 810):
        d.ellipse([cx - stroke // 2, 342 - stroke // 2, cx + stroke // 2, 342 + stroke // 2], fill=white)

    # arch below the deck (bottom half of a circle centred at the deck)
    d.arc([212, 30, 812, 630], start=0, end=180, fill=white, width=stroke)
    for cx in (212, 812):
        d.ellipse([cx - stroke // 2, 342 - stroke // 2, cx + stroke // 2, 342 + stroke // 2], fill=white)

    # upward "send" arrow above the deck
    d.line([(512, 268), (512, 132)], fill=white, width=stroke)
    d.line([(420, 212), (512, 120), (604, 212)], fill=white, width=stroke, joint="curve")
    for cx, cy in ((512, 268), (420, 212), (512, 120), (604, 212)):
        d.ellipse([cx - stroke // 2, cy - stroke // 2, cx + stroke // 2, cy + stroke // 2], fill=white)

    return image


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    master = build_master()
    master.save(OUT_DIR / "icon-1024.png")
    for size in SIZES:
        resized = master.resize((size, size), Image.Resampling.LANCZOS)
        resized.save(OUT_DIR / f"icon{size}.png", optimize=True)
    print("icons written to", OUT_DIR)


if __name__ == "__main__":
    main()
