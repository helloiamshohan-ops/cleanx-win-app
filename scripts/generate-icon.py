#!/usr/bin/env python3
"""Generates the CleanX WIN application icon and branding asset.

The artwork is produced procedurally (no third-party image library, no binary blobs in the
repository) so the branding can be regenerated deterministically:

    python3 scripts/generate-icon.py

Outputs:
    src/CleanXWIN.App/Assets/app.ico   (multi-size Windows icon)
    assets/branding/logo-1024.png      (marketing/preview logo)
"""

from __future__ import annotations

import math
import os
import struct

SIZE = 1024
SS = 2  # supersampling factor

BACKGROUND_TOP = (11, 17, 32)
BACKGROUND_BOTTOM = (16, 24, 39)
ACCENT = (34, 211, 238)
ACCENT_DARK = (14, 165, 183)
WHITE = (248, 250, 252)


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def rounded_square_alpha(x, y, size, radius):
    """Coverage of a rounded square at (x, y) in a size x size box."""
    inset = size * 0.045
    left, top = inset, inset
    right, bottom = size - inset, size - inset
    r = radius
    cx = min(max(x, left + r), right - r)
    cy = min(max(y, top + r), bottom - r)
    dist = math.hypot(x - cx, y - cy)
    if dist <= r:
        if left <= x <= right and top <= y <= bottom:
            return 1.0
    # Feather the edge slightly for anti-aliasing.
    return max(0.0, min(1.0, (r - dist) * 1.0))


def sparkle(x, y, cx, cy, arm, thickness):
    """Four-point star coverage."""
    dx, dy = abs(x - cx), abs(y - cy)
    if dx + dy > arm:
        return 0.0
    width = thickness * (1.0 - (dx + dy) / arm)
    if width <= 0:
        return 0.0
    # Star arms: horizontal, vertical and two diagonals.
    horizontal = dy <= width
    vertical = dx <= width
    diagonal = abs(dx - dy) <= width * 0.75
    return 1.0 if (horizontal or vertical or diagonal) else 0.0


def render(size: int) -> bytes:
    hi = size * SS
    pixels = [[(0, 0, 0, 0)] * size for _ in range(size)]
    radius = hi * 0.235
    ring_outer = hi * 0.335
    ring_inner = hi * 0.268
    center = hi / 2.0

    for py in range(size):
        for px in range(size):
            acc = [0.0, 0.0, 0.0, 0.0]
            for sy in range(SS):
                for sx in range(SS):
                    x = (px * SS + sx + 0.5)
                    y = (py * SS + sy + 0.5)

                    alpha = rounded_square_alpha(x, y, hi, radius)
                    if alpha <= 0:
                        continue

                    t = y / hi
                    color = lerp(BACKGROUND_TOP, BACKGROUND_BOTTOM, t)

                    d = math.hypot(x - center, y - center)
                    if ring_inner <= d <= ring_outer:
                        edge = min(d - ring_inner, ring_outer - d)
                        mix = min(1.0, edge / (hi * 0.012))
                        ring = lerp(ACCENT_DARK, ACCENT, min(1.0, 0.35 + 0.65 * (1.0 - abs(d - (ring_inner + ring_outer) / 2) / ((ring_outer - ring_inner) / 2))))
                        color = lerp(color, ring, mix)

                    # A stylised sparkle at the centre-left and a smaller one top-right.
                    s1 = sparkle(x, y, center, center * 1.02, hi * 0.185, hi * 0.028)
                    s2 = sparkle(x, y, center * 1.52, center * 0.62, hi * 0.085, hi * 0.016)

                    if s1 > 0:
                        color = lerp(color, ACCENT, min(1.0, s1))
                    if s2 > 0:
                        color = lerp(color, WHITE, 0.85)

                    acc[0] += color[0] * alpha
                    acc[1] += color[1] * alpha
                    acc[2] += color[2] * alpha
                    acc[3] += alpha

            total = SS * SS
            if acc[3] <= 0:
                pixels[py][px] = (0, 0, 0, 0)
            else:
                pixels[py][px] = (
                    int(acc[0] / acc[3]),
                    int(acc[1] / acc[3]),
                    int(acc[2] / acc[3]),
                    int(255 * min(1.0, acc[3] / total)),
                )

    # Returns RGBA rows (PNG byte order). write_ico converts to BGRA for the DIB payload.
    raw = bytearray()
    for py in range(size):
        for px in range(size):
            r, g, b, a = pixels[py][px]
            raw.extend((r, g, b, a))
    return bytes(raw)


def write_png(path, size):
    """Writes an uncompressed (stored) PNG - dependency free."""
    import binascii
    import zlib

    rows = render(size)
    stride = size * 4
    raw = bytearray()
    for y in range(size):
        raw.append(0)  # PNG filter type: none
        raw.extend(rows[y * stride:(y + 1) * stride])

    def chunk(tag, data):
        return (
            struct.pack(">I", len(data))
            + tag
            + data
            + struct.pack(">I", binascii.crc32(tag + data) & 0xFFFFFFFF)
        )

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(raw), 9)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(png)
    return png


def write_ico(path, sizes):
    images = []
    for size in sizes:
        rgba = render(size)
        data = bytearray()
        for index in range(0, len(rgba), 4):
            r, g, b, a = rgba[index], rgba[index + 1], rgba[index + 2], rgba[index + 3]
            data.extend((b, g, r, a))
        data = bytes(data)
        header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(data), 0, 0, 0, 0)
        mask_stride = ((size + 31) // 32) * 4
        mask = b"\x00" * (mask_stride * size)
        images.append((size, header + data + mask))

    count = len(images)
    directory = bytearray()
    offset = 6 + 16 * count
    payload = bytearray()
    for size, blob in images:
        directory.extend(
            struct.pack(
                "<BBBBHHII",
                0 if size >= 256 else size,
                0 if size >= 256 else size,
                0,
                0,
                1,
                32,
                len(blob),
                offset,
            )
        )
        payload.extend(blob)
        offset += len(blob)

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(struct.pack("<HHH", 0, 1, count) + directory + payload)
    return path


if __name__ == "__main__":
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    ico_path = os.path.join(root, "src", "CleanXWIN.App", "Assets", "app.ico")
    logo_path = os.path.join(root, "assets", "branding", "logo-1024.png")
    os.makedirs(os.path.dirname(ico_path), exist_ok=True)

    write_ico(ico_path, [16, 24, 32, 48, 64, 128, 256])
    write_png(logo_path, 512)
    print("icon:", ico_path, os.path.getsize(ico_path), "bytes")
    print("logo:", logo_path, os.path.getsize(logo_path), "bytes")
