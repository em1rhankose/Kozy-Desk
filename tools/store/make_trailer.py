"""Store trailer'ı (30 sn, 1920x1080, 30 fps, sessiz MP4) ve yanındaki görselleri üretir.

Kullanım: python make_trailer.py <screenshots klasörü> <çıktı klasörü>
Gerekenler: pip install imageio-ffmpeg arabic-reshaper python-bidi
Çıktılar: kozydesk-trailer.mp4, trailer-thumbnail-1920x1080.png, super-hero-art-1920x1080.png
Müzik sonradan Clipchamp'te eklenir.
"""
import math
import os
import subprocess
import sys

import arabic_reshaper
import imageio_ffmpeg
from bidi.algorithm import get_display
from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_icons import master  # noqa: E402

W, H, FPS, DURATION = 1920, 1080, 30, 30.0
F = r"C:\Windows\Fonts"
BOLD = os.path.join(F, "segoeuib.ttf")
SEMI = os.path.join(F, "seguisb.ttf")
WORD_FONTS = {"中文": "msyhbd.ttc", "日本語": "YuGothB.ttc", "한국어": "malgunbd.ttf"}
LANGS = ["English", "Türkçe", "Deutsch", "Français", "Español", "Русский", "中文", "日本語", "한국어", "العربية"]

# Ekran görüntüleri: (başlangıç, bitiş) saniye. Aralarda 0.6 sn geçiş.
SHOTS = [(3.0, 8.3), (7.7, 13.3), (12.7, 18.3), (17.7, 23.3), (22.7, 26.3)]
FADE = 0.6


def ease(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3 - 2 * t)


def ease_out(t):
    t = max(0.0, min(1.0, t))
    return 1 - (1 - t) ** 3


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def background():
    bg = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(bg)
    top, bottom = (20, 26, 52), (38, 50, 110)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(top, bottom, y / (H - 1)))
    glow = Image.new("L", (W, H), 0)
    ImageDraw.Draw(glow).ellipse((W / 2 - 650, H / 2 - 450, W / 2 + 650, H / 2 + 450), fill=95)
    glow = glow.filter(ImageFilter.GaussianBlur(190))
    bg.paste(Image.new("RGB", (W, H), (90, 130, 255)), (0, 0), glow)
    return bg


BG = background()
LOGO = master()


def text_layer(text, font, fill=(255, 255, 255)):
    """Metni kendi boyutunda, şeffaf bir katman olarak çizer."""
    box = ImageDraw.Draw(Image.new("L", (1, 1))).textbbox((0, 0), text, font=font)
    layer = Image.new("RGBA", (box[2] - box[0] + 8, box[3] - box[1] + 8), (0, 0, 0, 0))
    ImageDraw.Draw(layer).text((4 - box[0], 4 - box[1]), text, font=font, fill=fill + (255,))
    return layer


def paste(frame, layer, cx, cy, alpha=1.0, scale=1.0):
    if alpha <= 0:
        return
    if scale != 1.0:
        layer = layer.resize((max(1, round(layer.width * scale)), max(1, round(layer.height * scale))), Image.LANCZOS)
    if alpha < 1.0:
        a = layer.getchannel("A").point(lambda v: round(v * alpha))
        layer = layer.copy()
        layer.putalpha(a)
    frame.alpha_composite(layer, (round(cx - layer.width / 2), round(cy - layer.height / 2)))


TITLE = text_layer("Kozy Desk", ImageFont.truetype(BOLD, 120))
TAGLINE = text_layer("A calm desktop, one click away", ImageFont.truetype(SEMI, 52), (200, 214, 255))
SPEAKS = text_layer("Speaks your language", ImageFont.truetype(BOLD, 84))
FREE = text_layer("Free on Microsoft Store", ImageFont.truetype(SEMI, 56), (200, 214, 255))


def word_layer(word):
    font = ImageFont.truetype(os.path.join(F, WORD_FONTS.get(word, "segoeuib.ttf")), 60)
    if word == "العربية":
        word = get_display(arabic_reshaper.reshape(word))
    # Bütün kelimeler aynı taban çizgisinde dursun: katman yüksekliği yazıdan değil sabit ölçüden gelir.
    width = ImageDraw.Draw(Image.new("L", (1, 1))).textbbox((0, 0), word, font=font, anchor="ls")
    layer = Image.new("RGBA", (width[2] - width[0] + 8, 110), (0, 0, 0, 0))
    ImageDraw.Draw(layer).text((4 - width[0], 78), word, font=font, fill=(255, 255, 255, 255), anchor="ls")
    return layer


WORDS = [word_layer(w) for w in LANGS]
LOGO_BIG = LOGO.resize((360, 360), Image.LANCZOS)


def title_card(frame, t, appear):
    """Logo + başlık + alt satır; appear: kartın görünmeye başladığı an."""
    k = t - appear
    paste(frame, LOGO_BIG, W / 2, 380, ease(k / 0.8), 0.85 + 0.15 * ease_out(k / 0.9))
    paste(frame, TITLE, W / 2, 640, ease((k - 0.6) / 0.6))


def frame_at(t, shots):
    frame = BG.copy().convert("RGBA")
    if t < SHOTS[0][0] + FADE:
        out = 1 - ease((t - SHOTS[0][0]) / FADE)
        layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        title_card(layer, t, 0.2)
        paste(layer, TAGLINE, W / 2, 760, ease((t - 1.3) / 0.6))
        paste(frame, layer, W / 2, H / 2, out)
    for i, (start, end) in enumerate(SHOTS):
        if start <= t <= end:
            # Sonraki görüntü öncekinin üstüne belirir (arada zemin görünmesin); yalnızca sonuncu kaybolur.
            a = ease((t - start) / FADE)
            if i == len(SHOTS) - 1:
                a = min(a, 1 - ease((t - (end - FADE)) / FADE))
            zoom = 1.0 + 0.035 * ((t - start) / (end - start))
            rise = 30 * (1 - ease_out((t - start) / 0.9))
            paste(frame, shots[i], W / 2, H / 2 + rise, a, zoom)
    # Dil kartı
    if 26.0 <= t < 28.8:
        k = t - 26.0
        card_a = min(ease(k / 0.5), 1 - ease((t - 28.3) / 0.5))
        layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        paste(layer, SPEAKS, W / 2, 380, 1.0)
        rows = [WORDS[:5], WORDS[5:]]
        for r, row in enumerate(rows):
            gap = 70
            total = sum(w.width for w in row) + gap * (len(row) - 1)
            x = W / 2 - total / 2
            for j, w in enumerate(row):
                n = r * 5 + j
                wa = ease((k - 0.35 - n * 0.14) / 0.35)
                paste(layer, w, x + w.width / 2, 560 + r * 120 + 14 * (1 - wa), wa)
                x += w.width + gap
        paste(frame, layer, W / 2, H / 2, card_a)
    # Kapanış kartı
    if t >= 28.5:
        layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        title_card(layer, t, 28.5)
        paste(layer, FREE, W / 2, 760, ease((t - 29.0) / 0.5))
        paste(frame, layer, W / 2, H / 2, 1.0)
    return frame.convert("RGB")


def main(src, out):
    os.makedirs(out, exist_ok=True)
    names = sorted(n for n in os.listdir(src) if n.startswith("en-") and n.endswith(".png"))
    shots = [Image.open(os.path.join(src, n)).convert("RGBA") for n in names[:5]]
    if len(shots) < 5:
        raise SystemExit("5 İngilizce ekran görüntüsü gerekli (en-1 … en-5)")

    video = os.path.join(out, "kozydesk-trailer.mp4")
    cmd = [imageio_ffmpeg.get_ffmpeg_exe(), "-y", "-loglevel", "error",
           "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-",
           "-c:v", "libx264", "-preset", "slow", "-crf", "16", "-pix_fmt", "yuv420p", "-movflags", "+faststart", video]
    proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
    total = int(DURATION * FPS)
    for n in range(total):
        proc.stdin.write(frame_at(n / FPS, shots).tobytes())
        if n % 150 == 0:
            print(f"  {n}/{total}")
    proc.stdin.close()
    if proc.wait():
        raise SystemExit("ffmpeg hata verdi")
    print("ok", video)

    frame_at(29.9, shots).save(os.path.join(out, "trailer-thumbnail-1920x1080.png"), "PNG", optimize=True)
    # Super hero art: ürün adı yazılmamalı. Zemin + büyük logo.
    hero = BG.copy().convert("RGBA")
    paste(hero, LOGO.resize((620, 620), Image.LANCZOS), W / 2, H / 2)
    hero.convert("RGB").save(os.path.join(out, "super-hero-art-1920x1080.png"), "PNG", optimize=True)
    print("ok görseller")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
