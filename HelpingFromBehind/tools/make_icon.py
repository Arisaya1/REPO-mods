"""Draws icon.png (256x256) from shapes only: two round robots, one behind the other, and clap marks."""
import os
from PIL import Image, ImageDraw

S = 4
img = Image.new("RGB", (256 * S, 256 * S), (38, 30, 58))
d = ImageDraw.Draw(img)


def box(x0, y0, x1, y1):
    return [x0 * S, y0 * S, x1 * S, y1 * S]


def bot(x, y, body):
    d.rounded_rectangle(box(x, y + 58, x + 74, y + 150), radius=30 * S, fill=body)
    d.ellipse(box(x + 7, y, x + 67, y + 60), fill=body)
    for ex in (x + 22, x + 42):
        d.ellipse(box(ex, y + 20, ex + 12, y + 32), fill=(255, 255, 255))
        d.ellipse(box(ex + 5, y + 25, ex + 11, y + 31), fill=(20, 20, 30))


bot(52, 52, (255, 168, 60))
bot(132, 70, (90, 205, 150))
for a, b in (((202, 66), (226, 46)), ((212, 88), (242, 82)), ((186, 54), (192, 26))):
    d.line([a[0] * S, a[1] * S, b[0] * S, b[1] * S], fill=(255, 235, 120), width=8 * S)
img.resize((256, 256), Image.LANCZOS).save(os.path.join(os.path.dirname(__file__), "..", "icon.png"))
