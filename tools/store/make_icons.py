"""TidyDesk logosunu vektör olarak (büyük çözünürlükte) yeniden çizer ve Store paketinin istediği bütün
logo boyutlarını üretir. Kullanım: python make_icons.py <Assets klasörü> [mağaza için 2160 px kare logo dosyası]

assets/icon.png 256 piksel; Store 1240 piksele kadar istediği için büyütmek bulanık olurdu. Logo basit
şekillerden oluştuğu için aynı şekiller burada çiziliyor (renkler ve oranlar icon.png'den alındı).
"""
import os
import sys

from PIL import Image, ImageDraw

S = 4096  # ana çizim; küçültürken kenarlar yumuşak olur


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def master():
    k = S / 256  # icon.png koordinatlarından ana çizime (ölçüler icon.png'nin piksellerinden okundu)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # Mavi şekiller (ekran, boyun, ayak) tek bir maskede; üstten alta maviden çivit mavisine geçiş.
    mask = Image.new("L", (S, S), 0)
    m = ImageDraw.Draw(mask)
    m.rounded_rectangle((12 * k, 28 * k, 243 * k, 187 * k), radius=32 * k, fill=255)  # ekran
    m.rectangle((108 * k, 180 * k, 147 * k, 214 * k), fill=255)  # boyun
    m.rounded_rectangle((68 * k, 210 * k, 187 * k, 235 * k), radius=12.5 * k, fill=255)  # ayak
    grad = Image.new("RGBA", (S, S))
    top, bottom = (72, 146, 255), (88, 112, 255)
    gd = ImageDraw.Draw(grad)
    for y in range(int(28 * k), int(235 * k) + 1):
        t = (y - 28 * k) / (207 * k)
        gd.line([(0, y), (S, y)], fill=lerp(top, bottom, t) + (255,))
    img.paste(grad, (0, 0), mask)

    d = ImageDraw.Draw(img)
    for x, y in ((56, 64), (104, 64), (56, 112), (104, 112)):
        d.rounded_rectangle((x * k, y * k, (x + 36) * k, (y + 36) * k), radius=8 * k, fill=(255, 255, 255, 255))

    # Dört köşeli yıldız: uçlar 34 birim, iç köşeler 45 derecede 13,3 birim (icon.png'den ölçüldü).
    import math
    cx, cy = 187.5 * k, 108 * k
    pts = []
    for i in range(8):
        a = math.pi / 4 * i - math.pi / 2
        r = (34 if i % 2 == 0 else 13.3) * k
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    d.polygon(pts, fill=(255, 214, 90, 255))

    # Görselin boş kenarlarını kırp: logo kare tuvalin ortasına sığdırılabilsin.
    return img.crop(img.getbbox())


def place(logo, width, height, fill):
    """Logoyu width×height tuvalin ortasına, kısa kenarın 'fill' oranında yerleştirir."""
    canvas = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    side = round(min(width, height) * fill)
    w, h = logo.size
    scale = side / max(w, h)
    small = logo.resize((max(1, round(w * scale)), max(1, round(h * scale))), Image.LANCZOS)
    canvas.paste(small, ((width - small.width) // 2, (height - small.height) // 2), small)
    return canvas


def main(out, store_logo=None):
    os.makedirs(out, exist_ok=True)
    logo = master()
    # (dosya adı, 100% genişlik, yükseklik, logonun dolulugu)
    tiles = [
        ("Square44x44Logo", 44, 44, 0.92),
        ("Square150x150Logo", 150, 150, 0.62),
        ("Wide310x150Logo", 310, 150, 0.62),
        ("SmallTile", 71, 71, 0.70),
        ("LargeTile", 310, 310, 0.55),
        ("StoreLogo", 50, 50, 0.92),
    ]
    for name, w, h, fill in tiles:
        for scale in (100, 125, 150, 200, 400):
            img = place(logo, round(w * scale / 100), round(h * scale / 100), fill)
            img.save(os.path.join(out, f"{name}.scale-{scale}.png"))
    # Görev çubuğu ve Başlat için tam boyutlar (arka plansız).
    for size in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        img = place(logo, size, size, 0.95)
        img.save(os.path.join(out, f"Square44x44Logo.targetsize-{size}.png"))
        img.save(os.path.join(out, f"Square44x44Logo.targetsize-{size}_altform-unplated.png"))
        img.save(os.path.join(out, f"Square44x44Logo.targetsize-{size}_altform-lightunplated.png"))
    # Mağaza sayfası için büyük kare logo (Partner Center "1:1 kutu resmi" 2160×2160).
    if store_logo:
        place(logo, 2160, 2160, 0.70).save(store_logo)
    print("ok", out)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None)
