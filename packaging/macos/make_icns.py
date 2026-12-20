#!/usr/bin/env python3
"""Build a modern macOS .icns container (PNG-based chunks) from a PNG image.

Used by the release workflow so macOS app bundles can be cross-packaged on Linux.
Requires Pillow (python3-pil).
"""
import io
import struct
import sys

from PIL import Image

CHUNKS = [
    ("ic07", 128),
    ("ic08", 256),
    ("ic09", 512),
    ("ic10", 1024),
    ("ic11", 32),   # 16x16@2x
    ("ic12", 64),   # 32x32@2x
    ("ic13", 256),  # 128x128@2x
    ("ic14", 512),  # 256x256@2x
]


def main(src: str, dst: str) -> None:
    image = Image.open(src).convert("RGBA")
    body = bytearray()
    for kind, size in CHUNKS:
        resized = image.resize((size, size), Image.LANCZOS)
        buffer = io.BytesIO()
        resized.save(buffer, format="PNG")
        data = buffer.getvalue()
        body += kind.encode("ascii") + struct.pack(">I", 8 + len(data)) + data
    payload = b"icns" + struct.pack(">I", 8 + len(body)) + bytes(body)
    with open(dst, "wb") as handle:
        handle.write(payload)
    print(f"Wrote {dst} ({len(payload)} bytes)")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("usage: make_icns.py <source.png> <output.icns>")
    main(sys.argv[1], sys.argv[2])
