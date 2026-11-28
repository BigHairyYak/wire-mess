"""Draws the Wire Mess app icon (assets/wire-mess.ico) with Pillow."""
import sys

from PIL import Image, ImageDraw

S = 1024


def draw():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((40, 40, S - 40, S - 40), radius=200, fill=(36, 40, 45, 255))
    # two port panels: top (monitor) and bottom (PC)
    d.rounded_rectangle((150, 150, S - 150, 300), radius=40, fill=(22, 25, 29, 255))
    d.rounded_rectangle((150, S - 300, S - 150, S - 150), radius=40, fill=(22, 25, 29, 255))
    w = 46
    # every cable has its own socket at both ends; they cross but never share a run
    cables = [((47, 111, 224), 270, 670, 0.42), ((224, 127, 0), 512, 310, 0.58), ((124, 92, 255), 750, 490, 0.69)]
    for color, top_x, bottom_x, mid in cables:
        my = int(S * mid)
        pts = [(top_x, 225), (top_x, my), (bottom_x, my), (bottom_x, S - 225)]
        d.line(pts, fill=color, width=w, joint="curve")
        for x, y in (pts[0], pts[-1]):
            d.rounded_rectangle((x - 58, y - 30, x + 58, y + 30), radius=10, fill=(201, 206, 214, 255))
            d.rectangle((x - 40, y - 8, x + 40, y + 8), fill=color)
    return img


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "wire-mess.ico"
    draw().save(out, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    print("wrote", out)
