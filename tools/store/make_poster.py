"""Microsoft Store 9:16 poster görseli (1440x2160): koyu lacivert zemin, ortada logo, altında "Kozy Desk".

Kullanım: python make_poster.py <çıktı.png>
Metin dile bağlı olmasın diye yalnızca uygulamanın adı yazılır (poster her dilde aynı görünür).
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_icons import master  # noqa: E402  (logo aynı çizimden gelsin)

W, H = 1440, 2160


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def main(out):
    # Zemin: yukarıdan aşağı lacivertten çivit mavisine.
    bg = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(bg)
    top, bottom = (20, 26, 52), (38, 50, 110)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(top, bottom, y / (H - 1)))

    # Logonun arkasında yumuşak bir ışık.
    glow = Image.new("L", (W, H), 0)
    ImageDraw.Draw(glow).ellipse((W / 2 - 520, 860 - 520, W / 2 + 520, 860 + 520), fill=120)
    glow = glow.filter(ImageFilter.GaussianBlur(160))
    bg.paste(Image.new("RGB", (W, H), (90, 130, 255)), (0, 0), glow)

    # Logo
    size = 820
    logo = master().resize((size, size), Image.LANCZOS)
    bg.paste(logo, ((W - size) // 2, 860 - size // 2), logo)

    # Başlık
    font = ImageFont.truetype(r"C:\Windows\Fonts\segoeuib.ttf", 190)
    text = "Kozy Desk"
    d = ImageDraw.Draw(bg)
    box = d.textbbox((0, 0), text, font=font)
    tw = box[2] - box[0]
    d.text(((W - tw) / 2 - box[0], 1430), text, font=font, fill=(255, 255, 255))

    bg.save(out, "PNG", optimize=True)
    print("ok", out)


if __name__ == "__main__":
    main(sys.argv[1])
