#!/usr/bin/env python3
"""一瞬 Yisun 图标生成器：蓝色 squircle + 3×3 糖果玻璃方块 + 中央闪电。

按尺寸渲染（不靠一张大图统一缩），小尺寸自动切简化版（去掉闪电与高光、加大间隙），
保证 16/24px 下还能看出「九宫格」而不是一坨糊。

用法：
    python tools/make-icon.py                # 输出 Assets/app.ico + tools/icon/*.png
"""
import os
import sys
from PIL import Image, ImageDraw, ImageFilter

SS = 4                      # 超采样倍数：先画 4 倍再 LANCZOS 缩，边缘才干净
HERE = os.path.dirname(os.path.abspath(__file__))
APP_DIR = os.path.join(HERE, "..", "wpf", "LaunchDeck.App")
ICO_OUT = os.path.join(APP_DIR, "Assets", "app.ico")
PNG_DIR = os.path.join(HERE, "icon")

SIZES = [16, 24, 32, 48, 64, 128, 256]

# 蓝底渐变（左上亮 → 右下深）
BG_TOP = (77, 141, 255)
BG_BOTTOM = (23, 74, 205)

# 3×3 糖果色（中心格改用深蓝玻璃托闪电）
TILE_COLORS = [
    (255, 156, 105),   # 珊瑚
    (255, 208, 102),   # 蜜黄
    (105, 227, 160),   # 薄荷
    (110, 198, 255),   # 天蓝
    (14, 40, 104),     # 中心：深蓝玻璃
    (179, 157, 255),   # 薰衣草
    (255, 143, 177),   # 海棠
    (255, 184, 106),   # 琥珀
    (89, 216, 232),    # 湖水
]

BOLT = [(0.60, 0.00), (0.10, 0.55), (0.42, 0.55),
        (0.30, 1.00), (0.90, 0.42), (0.55, 0.42)]


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def squircle_points(cx, cy, r, n=5.0, steps=720):
    """超椭圆 |x|^n + |y|^n = 1，n=5 接近 iOS 圆角方。"""
    pts = []
    for i in range(steps):
        t = 2 * 3.141592653589793 * i / steps
        c, s = __import__("math").cos(t), __import__("math").sin(t)
        x = cx + r * (abs(c) ** (2.0 / n)) * (1 if c >= 0 else -1)
        y = cy + r * (abs(s) ** (2.0 / n)) * (1 if s >= 0 else -1)
        pts.append((x, y))
    return pts


def gradient(size, top, bottom):
    img = Image.new("RGB", (1, size))
    d = ImageDraw.Draw(img)
    for y in range(size):
        d.point((0, y), lerp(top, bottom, y / max(1, size - 1)))
    return img.resize((size, size), Image.BILINEAR)


def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m


def render(size, detail=True):
    S = size * SS
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # ---------- 1. 蓝底 squircle ----------
    pad = S * 0.045
    r = (S - 2 * pad) / 2
    cx = cy = S / 2
    sq = squircle_points(cx, cy, r)
    body = gradient(S, BG_TOP, BG_BOTTOM).convert("RGBA")
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).polygon(sq, fill=255)
    canvas.paste(body, (0, 0), mask)

    # 顶部柔光（玻璃感）
    if detail:
        gloss = Image.new("L", (S, S), 0)
        gd = ImageDraw.Draw(gloss)
        gd.ellipse([S * 0.06, -S * 0.42, S * 0.94, S * 0.46], fill=64)
        gloss = gloss.filter(ImageFilter.GaussianBlur(S * 0.05))
        canvas.paste(Image.new("RGBA", (S, S), (255, 255, 255, 255)), (0, 0),
                     Image.composite(gloss, Image.new("L", (S, S), 0), mask))

    # 底部内阴影，让 squircle 有厚度
    shade = Image.new("L", (S, S), 0)
    sd = ImageDraw.Draw(shade)
    sd.ellipse([-S * 0.15, S * 0.62, S * 1.15, S * 1.30], fill=52)
    shade = shade.filter(ImageFilter.GaussianBlur(S * 0.06))
    canvas.paste(Image.new("RGBA", (S, S), (3, 18, 58, 255)), (0, 0),
                 Image.composite(shade, Image.new("L", (S, S), 0), mask))

    # ---------- 2. 3×3 糖果方块 ----------
    # 小尺寸放大间隙、缩小圆角，避免糊成一片
    gap_ratio = 0.085 if detail else (0.20 if size <= 24 else 0.15)
    inset = S * (0.175 if detail else (0.145 if size <= 24 else 0.16))
    area = S - 2 * inset
    gap = area * gap_ratio / 3.0
    cell = (area - 2 * gap) / 3.0
    radius = cell * (0.30 if detail else (0.24 if size <= 24 else 0.30))

    for idx, color in enumerate(TILE_COLORS):
        row, col = divmod(idx, 3)
        x = inset + col * (cell + gap)
        y = inset + row * (cell + gap)

        if detail:
            # 每块自身做竖向渐变（上亮下深）= 糖果体积感
            base = gradient(int(cell), lerp(color, (255, 255, 255), 0.22),
                            lerp(color, (0, 0, 0), 0.12)).convert("RGBA")
            tile_mask = rounded_mask(int(cell), radius)
            tile = Image.new("RGBA", (int(cell), int(cell)), (0, 0, 0, 0))
            tile.paste(base, (0, 0), tile_mask)

            # 左上镜面高光（小椭圆 + 大模糊 = 玻璃反光，不是斜向脏渐变）
            if idx != 4:
                hl = Image.new("L", (int(cell), int(cell)), 0)
                ImageDraw.Draw(hl).ellipse(
                    [-cell * 0.12, -cell * 0.70, cell * 0.70, cell * 0.16], fill=104)
                hl = hl.filter(ImageFilter.GaussianBlur(cell * 0.09))
                hl = Image.composite(hl, Image.new("L", hl.size, 0), tile_mask)
                tile.paste(Image.new("RGBA", tile.size, (255, 255, 255, 255)), (0, 0), hl)

            # 1px 内描边提亮
            edge = Image.new("RGBA", tile.size, (0, 0, 0, 0))
            ImageDraw.Draw(edge).rounded_rectangle(
                [0, 0, cell - 1, cell - 1], radius=radius,
                outline=(255, 255, 255, 70), width=max(1, int(S * 0.0018)))
            edge.putalpha(Image.composite(edge.getchannel("A"), Image.new("L", tile.size, 0), tile_mask))
            tile = Image.alpha_composite(tile, edge)

            canvas.alpha_composite(tile, (int(x), int(y)))
        else:
            d = ImageDraw.Draw(canvas)
            d.rounded_rectangle([x, y, x + cell, y + cell], radius=radius, fill=color + (255,))

    # ---------- 3. 中央闪电 ----------
    if detail:
        # 闪电占中心格 1.05 倍：完整落在深蓝格里，不啃到上下相邻的彩块
        bw = cell * 1.05
        bx = cx - bw / 2
        by = cy - bw / 2
        pts = [(bx + px * bw, by + py * bw) for px, py in BOLT]

        glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        ImageDraw.Draw(glow).polygon(pts, fill=(120, 200, 255, 190))
        glow = glow.filter(ImageFilter.GaussianBlur(S * 0.022))
        canvas.alpha_composite(glow)

        bolt = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        ImageDraw.Draw(bolt).polygon(pts, fill=(255, 255, 255, 255))
        canvas.alpha_composite(bolt)

    # ---------- 4. 外描边（深色 1px，贴在深色壁纸上也分得开）----------
    if detail:
        ring = Image.new("RGBA", (S, S), (0, 0, 0, 0))
        ImageDraw.Draw(ring).polygon(sq, outline=(8, 30, 90, 90), width=max(1, int(S * 0.003)))
        canvas.alpha_composite(ring)

    return canvas.resize((size, size), Image.LANCZOS)


def write_ico(path, images):
    """手写 ICO：每帧用独立渲染的 PNG（Vista+ 支持 PNG 压缩帧）。
    PIL 的 sizes= 会从同一张图重采样，拿不到「每尺寸单独优化」的效果。"""
    import struct
    blobs = []
    for img in images:
        import io
        buf = io.BytesIO()
        img.save(buf, format="PNG", optimize=True)
        blobs.append(buf.getvalue())

    n = len(images)
    header = struct.pack("<HHH", 0, 1, n)
    offset = 6 + 16 * n
    entries = b""
    for img, blob in zip(images, blobs):
        w = 0 if img.width >= 256 else img.width
        h = 0 if img.height >= 256 else img.height
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)

    with open(path, "wb") as f:
        f.write(header + entries + b"".join(blobs))


def main():
    os.makedirs(PNG_DIR, exist_ok=True)
    os.makedirs(os.path.dirname(ICO_OUT), exist_ok=True)

    frames = []
    for s in SIZES:
        detail = s >= 32          # ≤24 用简化版：无闪电/高光，只留九宫格
        img = render(s, detail)
        img.save(os.path.join(PNG_DIR, f"yisun-{s}.png"))
        frames.append(img)

    # 1024 预览大图（README / 商店用，不进 ICO）
    render(1024, True).save(os.path.join(PNG_DIR, "yisun-1024.png"))

    write_ico(ICO_OUT, frames)
    print("ICO:", ICO_OUT, os.path.getsize(ICO_OUT), "bytes")
    print("PNG:", PNG_DIR)


if __name__ == "__main__":
    main()
