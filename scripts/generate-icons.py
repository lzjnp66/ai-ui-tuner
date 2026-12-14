import os
import struct
import zlib


def write_png(path: str, size: int) -> None:
    pixels = bytearray()
    cx = (size - 1) / 2.0
    cy = (size - 1) / 2.0
    outer_r = size * 0.45
    inner_r = size * 0.22

    for y in range(size):
        pixels.append(0)  # filter type 0
        for x in range(size):
            # Rounded square background (#0d1322 -> #141e33) with cyan-indigo accent ring
            nx = abs(x - cx) / (size * 0.46)
            ny = abs(y - cy) / (size * 0.46)
            corner_dist = ((max(nx - 0.55, 0.0)) ** 2 + (max(ny - 0.55, 0.0)) ** 2) ** 0.5

            if nx > 1.0 or ny > 1.0 or corner_dist > 0.45:
                pixels.extend((0, 0, 0, 0))
                continue

            dx = x - cx
            dy = y - cy
            dist = (dx * dx + dy * dy) ** 0.5
            t = (x + y) / max(1.0, (2.0 * (size - 1)))

            # Gradient cyan (#22d3ee) -> indigo (#6366f1)
            r_acc = int(34 + (99 - 34) * t)
            g_acc = int(211 + (102 - 211) * t)
            b_acc = int(238 + (241 - 238) * t)

            if abs(dist - outer_r * 0.72) <= max(1.1, size * 0.08):
                pixels.extend((r_acc, g_acc, b_acc, 255))
            elif dist <= inner_r * 0.65:
                pixels.extend((34, 211, 238, 255))
            else:
                bg_r = int(13 + 12 * t)
                bg_g = int(18 + 14 * t)
                bg_b = int(32 + 22 * t)
                pixels.extend((bg_r, bg_g, bg_b, 255))

    def chunk(tag: bytes, data: bytes) -> bytes:
        crc = zlib.crc32(tag + data) & 0xFFFFFFFF
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", crc)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(pixels), level=9)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", idat) + chunk(b"IEND", b"")

    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(png)


def main() -> None:
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    icons_dir = os.path.join(root, "extension", "icons")
    for sz in (16, 48, 128):
        out = os.path.join(icons_dir, f"icon-{sz}.png")
        write_png(out, sz)
        print(f"Generated {out} ({sz}x{sz})")


if __name__ == "__main__":
    main()
