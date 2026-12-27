"""Draws the tray icons (the app icon: make-icon.swift) (no dependencies). Usage: python3 tools/make-icon.py"""
import struct, zlib, pathlib

OUT = pathlib.Path(__file__).parent.parent / "src/V2Go.App/Assets"

def png(n, rgba):
    raw = b"".join(b"\0" + rgba[y * n * 4:(y + 1) * n * 4] for y in range(n))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", n, n, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

def segment(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    t = max(0, min(1, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)))
    return ((px - ax - t * dx) ** 2 + (py - ay - t * dy) ** 2) ** .5

def draw(n, top, bottom, margin=0):
    out = bytearray()
    for y in range(n):
        for x in range(n):
            u, v = (((c + .5) / n - .5) / (1 - 2 * margin) + .5 for c in (x, y))
            shade = max(0, min(1, v))
            qx, qy = max(abs(u - .5) - .24, 0), max(abs(v - .5) - .24, 0)
            box = min(1, max(0, (.22 - (qx * qx + qy * qy) ** .5) * n + .5))
            d = min(segment(u, v, .29, .32, .5, .70), segment(u, v, .5, .70, .71, .32))
            mark = min(1, max(0, (.065 - d) * n + .5))
            out += bytes(round((a + (b - a) * shade) * (1 - mark) + 255 * mark) for a, b in zip(top, bottom)) + bytes([round(255 * box)])
    return png(n, bytes(out))

def ico(name, top, bottom, sizes):
    images = [draw(n, top, bottom) for n in sizes]
    offset, head = 6 + 16 * len(sizes), struct.pack("<HHH", 0, 1, len(sizes))
    for n, d in zip(sizes, images):
        head += struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(d), offset)
        offset += len(d)
    (OUT / name).write_bytes(head + b"".join(images))

ico("tray-on.ico", (64, 196, 110), (14, 128, 60), (16, 20, 24, 32))
ico("tray-off.ico", (150, 150, 155), (100, 100, 106), (16, 20, 24, 32))

