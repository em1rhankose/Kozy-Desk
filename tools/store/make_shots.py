"""Store ekran görüntüleri: shots.ps1'in yakaladığı gerçek pencereleri 1920x1080 zemine, başlıkla yerleştirir.

Kullanım: python make_shots.py <shots-raw klasörü> <çıktı klasörü>
Gizleme sayfasındaki masaüstü listesi kullanıcının gerçek dosya adlarını gösterdiği için bulanıklaştırılır.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

W, H = 1920, 1080
FONT = r"C:\Windows\Fonts\segoeuib.ttf"

SHOTS = [
    ("light-hide", {"en": "One click hides every desktop icon", "tr": "Tek tıkla bütün masaüstü simgeleri gizlenir"}),
    ("light-tidy", {"en": "Tidy your desktop, Downloads and folders", "tr": "Masaüstünü, İndirilenler'i ve klasörleri topla"}),
    ("light-rules", {"en": "Your own rules for where files go", "tr": "Dosyaların nereye gideceğine sen karar ver"}),
    ("light-layouts", {"en": "Save layouts, recover scrambled icons", "tr": "Düzenlerini kaydet, karışan simgeleri kurtar"}),
    ("dark-tidy", {"en": "Light and dark theme, 10 languages", "tr": "Açık ve koyu tema, 10 dil"}),
]

# Gizleme sayfasında masaüstü listesinin kapladığı alan (pencere koordinatı, 100% ölçek).
HIDE_LIST = (302, 300, 1045, 666)


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def background():
    bg = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(bg)
    top, bottom = (20, 26, 52), (38, 50, 110)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(top, bottom, y / (H - 1)))
    glow = Image.new("L", (W, H), 0)
    ImageDraw.Draw(glow).ellipse((W / 2 - 700, 620 - 420, W / 2 + 700, 620 + 420), fill=90)
    glow = glow.filter(ImageFilter.GaussianBlur(180))
    bg.paste(Image.new("RGB", (W, H), (90, 130, 255)), (0, 0), glow)
    return bg


def window(path, blur_list):
    img = Image.open(path).convert("RGB")
    if blur_list:
        region = img.crop(HIDE_LIST).filter(ImageFilter.GaussianBlur(9))
        img.paste(region, HIDE_LIST[:2])
    return img


def compose(win, caption):
    bg = background()
    d = ImageDraw.Draw(bg)
    font = ImageFont.truetype(FONT, 62)
    box = d.textbbox((0, 0), caption, font=font)
    d.text(((W - (box[2] - box[0])) / 2 - box[0], 62), caption, font=font, fill=(255, 255, 255))

    # Pencere: başlığın altına sığacak kadar büyütülür, köşeleri yuvarlatılır, altına gölge.
    max_w, max_h = 1500, H - 190 - 40
    scale = min(max_w / win.width, max_h / win.height)
    win = win.resize((round(win.width * scale), round(win.height * scale)), Image.LANCZOS)
    x, y = (W - win.width) // 2, 190
    radius = 14
    mask = Image.new("L", win.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, win.width - 1, win.height - 1), radius=radius, fill=255)
    shadow = Image.new("L", (W, H), 0)
    ImageDraw.Draw(shadow).rounded_rectangle((x, y + 18, x + win.width, y + win.height + 18), radius=radius, fill=150)
    shadow = shadow.filter(ImageFilter.GaussianBlur(28))
    bg.paste(Image.new("RGB", (W, H), (5, 8, 20)), (0, 0), shadow)
    bg.paste(win, (x, y), mask)
    return bg


def main(src, out):
    os.makedirs(out, exist_ok=True)
    for lang in ("en", "tr"):
        for i, (key, captions) in enumerate(SHOTS, 1):
            path = os.path.join(src, f"{lang}-{key}.png")
            img = compose(window(path, key.endswith("hide")), captions[lang])
            target = os.path.join(out, f"{lang}-{i}-{key}.png")
            img.save(target, "PNG", optimize=True)
            print("ok", target)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
