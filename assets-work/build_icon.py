"""Generates src/Namaz.App/Assets/namaz.ico (PNG-compressed multi-size icon) with no dependencies."""
import math, os, struct, zlib

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Namaz.App", "Assets", "namaz.ico")

def rounded_rect_alpha(x, y, w, h, r):
    dx = max(abs(x - w / 2) - (w / 2 - r), 0)
    dy = max(abs(y - h / 2) - (h / 2 - r), 0)
    d = math.hypot(dx, dy) - r
    return min(max(0.5 - d, 0.0), 1.0)

def circle_alpha(x, y, cx, cy, r):
    d = math.hypot(x - cx, y - cy) - r
    return min(max(0.5 - d, 0.0), 1.0)

def star_alpha(x, y, cx, cy, outer, inner, rot=-math.pi / 2):
    pts = []
    for i in range(10):
        ang = rot + i * math.pi / 5
        rad = outer if i % 2 == 0 else inner
        pts.append((cx + math.cos(ang) * rad, cy + math.sin(ang) * rad))
    inside = False
    j = len(pts) - 1
    for i in range(len(pts)):
        xi, yi = pts[i]
        xj, yj = pts[j]
        if ((yi > y) != (yj > y)) and (x < (xj - xi) * (y - yi) / (yj - yi) + xi):
            inside = not inside
        j = i
    return 1.0 if inside else 0.0

def lerp(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(3))

def render(size):
    S = 4
    W = size * S
    top = (16, 122, 110)
    bottom = (10, 61, 98)
    cx, cy = W * 0.46, W * 0.50
    r_outer = W * 0.30
    r_inner = W * 0.255
    inner_dx, inner_dy = W * 0.105, -W * 0.075
    star_cx, star_cy = W * 0.735, W * 0.315
    rows = []
    for py in range(size):
        row = bytearray([0])
        for px in range(size):
            acc = [0.0, 0.0, 0.0, 0.0]
            for sy in range(S):
                for sx in range(S):
                    x = px * S + sx + 0.5
                    y = py * S + sy + 0.5
                    shape = rounded_rect_alpha(x, y, W, W, W * 0.225)
                    if shape <= 0:
                        continue
                    t = (y / W) * 0.85 + (x / W) * 0.15
                    bg = lerp(top, bottom, min(max(t, 0), 1))
                    r, g, b = bg
                    # soft radial sheen in upper left
                    sheen = max(0.0, 1.0 - math.hypot(x - W * 0.26, y - W * 0.18) / (W * 0.62)) * 0.16
                    r, g, b = r + (255 - r) * sheen, g + (255 - g) * sheen, b + (255 - b) * sheen

                    outer = circle_alpha(x, y, cx, cy, r_outer)
                    inner = circle_alpha(x, y, cx + inner_dx, cy + inner_dy, r_inner)
                    crescent = max(0.0, outer - inner)
                    star = star_alpha(x, y, star_cx, star_cy, W * 0.085, W * 0.036)
                    moon = min(1.0, crescent + star)
                    if moon > 0:
                        r = r + (255 - r) * moon
                        g = g + (252 - g) * moon
                        b = b + (240 - b) * moon
                    acc[0] += r * shape
                    acc[1] += g * shape
                    acc[2] += b * shape
                    acc[3] += shape
            n = S * S
            a = acc[3] / n
            if a <= 0:
                row += bytes((0, 0, 0, 0))
            else:
                row += bytes((min(255, round(acc[0] / acc[3])), min(255, round(acc[1] / acc[3])),
                              min(255, round(acc[2] / acc[3])), min(255, round(a * 255))))
        rows.append(bytes(row))
    raw = b"".join(rows)
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) \
        + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [render(s) for s in sizes]
header = struct.pack("<HHH", 0, 1, len(images))
offset = 6 + 16 * len(images)
entries = b""
for s, png in zip(sizes, images):
    dim = 0 if s >= 256 else s
    entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(png), offset)
    offset += len(png)
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "wb") as f:
    f.write(header + entries + b"".join(images))
print(f"wrote {OUT} ({os.path.getsize(OUT)/1024:.1f} KB)")
