"""Draws Notch's Windows icons and writes them as .ico files.

    python3 src/Notch.App/Assets/make_icons.py

notch.ico   the app icon (Notch.exe, its windows, Notch.Setup.exe): a dark tile with the purple and teal glow
            of the site, and the island floating on it with its gradient underline.
tray.ico    the tray icon: a plain pill, black with a white edge, readable on dark and light taskbars.

Each size is drawn on its own, with less detail as it gets smaller, and supersampled for smooth edges.
Needs only numpy. With --preview it also writes PNGs of each size to /tmp/notch-icon-preview.
"""

import struct
import sys
import zlib
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
ASSETS = HERE
SS = 8  # supersampling per axis


def hexc(h):
    h = h.lstrip("#")
    return np.array([int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)])


def grid(size):
    n = size * SS
    c = (np.arange(n) + 0.5) / n
    return np.meshgrid(c, c)  # x, y in 0..1


def rounded_rect_sdf(x, y, x0, y0, x1, y1, r):
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    hx, hy = (x1 - x0) / 2 - r, (y1 - y0) / 2 - r
    qx, qy = np.abs(x - cx) - hx, np.abs(y - cy) - hy
    outside = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
    inside = np.minimum(np.maximum(qx, qy), 0)
    return outside + inside - r


def cover(sdf):
    return (sdf <= 0).astype(float)


def over(rgb, a, src_rgb, src_a):
    """Composites src over (rgb, a), both straight alpha."""
    src_a = src_a[..., None] if src_a.ndim == 2 else src_a
    a3 = a[..., None]
    out_a = src_a + a3 * (1 - src_a)
    out_rgb = (src_rgb * src_a + rgb * a3 * (1 - src_a)) / np.maximum(out_a, 1e-6)
    return out_rgb, out_a[..., 0]


def downsample(rgb, a, size):
    # Average in premultiplied space so edges do not pick up dark fringes.
    pm = rgb * a[..., None]
    pm = pm.reshape(size, SS, size, SS, 3).mean(axis=(1, 3))
    a = a.reshape(size, SS, size, SS).mean(axis=(1, 3))
    rgb = pm / np.maximum(a[..., None], 1e-6)
    return np.dstack([rgb, a])


def glow(x, y, cx, cy, r):
    return np.exp(-((x - cx) ** 2 + (y - cy) ** 2) / (r * r))


def app_icon(size):
    x, y = grid(size)
    n = x.shape[0]
    rgb = np.zeros((n, n, 3))
    a = np.zeros((n, n))

    small = size <= 24
    tiny = size <= 16

    # The tile: Windows 11 app icons leave a little room around a rounded square.
    inset = 0.0 if tiny else (0.03 if small else 0.06)
    radius = 0.2 if small else 0.22
    tile = cover(rounded_rect_sdf(x, y, inset, inset, 1 - inset, 1 - inset, radius))

    base = np.broadcast_to(hexc("#0a0a12"), (n, n, 3)).copy()
    purple, teal, magenta = hexc("#6b2fe0"), hexc("#0e95b0"), hexc("#b0206a")
    for color, cx, cy, r, k in (
        (purple, 0.18, 0.30, 0.42, 0.95),
        (teal, 0.88, 0.42, 0.40, 0.85),
        (magenta, 0.55, 1.02, 0.38, 0.70),
    ):
        g = (glow(x, y, cx, cy, r) * k)[..., None]
        base = base * (1 - g) + color * g
    # A faint sheen from the top edge.
    sheen = (np.clip(1 - y / 0.5, 0, 1) ** 2 * 0.06)[..., None]
    base = base + sheen
    rgb, a = over(rgb, a, base, tile)

    # The island.
    if tiny:
        px0, px1, py0, py1 = 0.14, 0.86, 0.30, 0.62
    elif small:
        px0, px1, py0, py1 = 0.15, 0.85, 0.32, 0.60
    else:
        px0, px1, py0, py1 = 0.17, 0.83, 0.34, 0.58

    def snap(v):
        # Whole pixels keep the small sizes sharp.
        return round(v * size) / size if size <= 32 else v

    px0, px1, py0, py1 = snap(px0), snap(px1), snap(py0), snap(py1)
    pr = (py1 - py0) / 2

    # A soft halo in the underline's colors, under and around the island.
    if not tiny:
        t = np.clip((x - px0) / (px1 - px0), 0, 1)[..., None]
        halo_col = np.where(t < 0.5, purple * (1 - 2 * t) + hexc("#d0408a") * 2 * t,
                            hexc("#d0408a") * (2 - 2 * t) + teal * (2 * t - 1))
        d = rounded_rect_sdf(x, y, px0, py0 + 0.02, px1, py1 + 0.02, pr)
        halo = np.exp(-np.maximum(d, 0) / 0.045) * 0.55 * (d > 0) * tile
        rgb, a = over(rgb, a, halo_col, halo)

    pill_sdf = rounded_rect_sdf(x, y, px0, py0, px1, py1, pr)
    rgb, a = over(rgb, a, np.broadcast_to(hexc("#000000"), (n, n, 3)), cover(pill_sdf))

    # The gradient underline, as in the hero image.
    line_w = 0.04 if small else 0.028
    gap = 0.045 if small else 0.04
    if size <= 32:
        line_w = max(1, round(line_w * size)) / size
    ly0 = snap(py1 + gap)
    lx0, lx1 = snap(px0 + pr * 0.6), snap(px1 - pr * 0.6)
    line = cover(rounded_rect_sdf(x, y, lx0, ly0, lx1, ly0 + line_w, line_w / 2)) * tile
    t = np.clip((x - lx0) / (lx1 - lx0), 0, 1)[..., None]
    pink = hexc("#ff5aa5")
    line_col = np.where(t < 0.5, hexc("#8b5cff") * (1 - 2 * t) + pink * 2 * t,
                        pink * (2 - 2 * t) + hexc("#38d3f0") * (2 * t - 1))
    rgb, a = over(rgb, a, line_col, line)

    # What the island shows: a cover on the left and music bars on the right.
    if size >= 32:
        cy = (py0 + py1) / 2
        ccx = px0 + pr
        cr = pr * 0.62
        d = np.hypot(x - ccx, y - cy)
        disc_col = (hexc("#d9d2bd") * (1 - (y - cy + cr) / (2 * cr))[..., None]
                    + hexc("#7d7663") * ((y - cy + cr) / (2 * cr))[..., None])
        rgb, a = over(rgb, a, disc_col, (d <= cr).astype(float))

        bar_w = 0.034
        heights = (0.42, 0.78, 0.56, 0.9) if size >= 48 else (0.5, 0.9, 0.6)
        step = bar_w * 1.9
        right = px1 - pr * 0.75
        bar_cols = [hexc("#9b6bff"), hexc("#c45cf0"), hexc("#ef5ab8"), hexc("#ff6fa0")]
        for i, h in enumerate(reversed(heights)):
            bx1 = right - i * step
            bx0 = bx1 - bar_w
            hh = (py1 - py0) * 0.62 * h / 2
            bar = cover(rounded_rect_sdf(x, y, bx0, cy - hh, bx1, cy + hh, bar_w / 2))
            col = bar_cols[len(heights) - 1 - i]
            rgb, a = over(rgb, a, np.broadcast_to(col, (n, n, 3)), bar)

    return downsample(rgb, a, size)


def tray_icon(size):
    x, y = grid(size)
    n = x.shape[0]
    rgb = np.zeros((n, n, 3))
    a = np.zeros((n, n))
    # The edge is about one pixel wide at every size, kept whole so it stays sharp.
    edge = max(1, round(size / 16)) / size
    h = round(size * 0.5) / size
    y0 = (1 - h) / 2
    x0, x1 = 1 / size * max(1, round(size / 32)), 1 - 1 / size * max(1, round(size / 32))
    outer = rounded_rect_sdf(x, y, x0, y0, x1, y0 + h, h / 2)
    rgb, a = over(rgb, a, np.broadcast_to(hexc("#ffffff"), (n, n, 3)), cover(outer))
    inner = rounded_rect_sdf(x, y, x0 + edge, y0 + edge, x1 - edge, y0 + h - edge, h / 2 - edge)
    rgb, a = over(rgb, a, np.broadcast_to(hexc("#000000"), (n, n, 3)), cover(inner))
    return downsample(rgb, a, size)


def png_bytes(img):
    h, w, _ = img.shape
    data = np.clip(np.round(img * 255), 0, 255).astype(np.uint8)
    raw = b"".join(b"\x00" + data[r].tobytes() for r in range(h))

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def bmp_entry(img):
    """A 32-bit DIB for an icon entry; small sizes stay BMP for the oldest readers of .ico files."""
    h, w, _ = img.shape
    data = np.clip(np.round(img * 255), 0, 255).astype(np.uint8)
    bgra = data[::-1][..., [2, 1, 0, 3]].tobytes()  # bottom-up rows
    mask_row = ((w + 31) // 32) * 4
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(bgra), 0, 0, 0, 0)
    return header + bgra + b"\x00" * (mask_row * h)


def write_ico(path, images):
    entries = []
    for img in images:
        size = img.shape[0]
        entries.append((size, png_bytes(img) if size >= 64 else bmp_entry(img)))
    out = struct.pack("<HHH", 0, 1, len(entries))
    offset = 6 + 16 * len(entries)
    blobs = b""
    for size, blob in entries:
        dim = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(blob), offset + len(blobs))
        blobs += blob
    path.write_bytes(out + blobs)


def main():
    app_sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    tray_sizes = [16, 20, 24, 32, 40, 48, 64]
    app = [app_icon(s) for s in app_sizes]
    tray = [tray_icon(s) for s in tray_sizes]
    write_ico(ASSETS / "notch.ico", app)
    write_ico(ASSETS / "tray.ico", tray)
    if "--preview" in sys.argv:
        out = Path("/tmp/notch-icon-preview")
        out.mkdir(exist_ok=True)
        for s, img in zip(app_sizes, app):
            (out / f"app-{s}.png").write_bytes(png_bytes(img))
        for s, img in zip(tray_sizes, tray):
            (out / f"tray-{s}.png").write_bytes(png_bytes(img))


if __name__ == "__main__":
    main()
