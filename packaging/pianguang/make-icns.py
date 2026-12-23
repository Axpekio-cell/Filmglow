from pathlib import Path
import struct
import sys

source = Path(sys.argv[1])
destination = Path(sys.argv[2])
representations = [
    (b"icp4", "16x16"), (b"icp5", "32x32"), (b"ic07", "128x128"),
    (b"ic08", "256x256"), (b"ic09", "512x512"), (b"ic11", "16x16@2x"),
    (b"ic12", "32x32@2x"), (b"ic13", "128x128@2x"),
    (b"ic14", "256x256@2x"), (b"ic10", "512x512@2x"),
]
elements = []
for kind, size in representations:
    png = (source / f"icon_{size}.png").read_bytes()
    if not png.startswith(b"\x89PNG\r\n\x1a\n"):
        raise ValueError(f"Expected PNG for {size}")
    elements.append(struct.pack(">4sI", kind, len(png) + 8) + png)
body = b"".join(elements)
destination.write_bytes(struct.pack(">4sI", b"icns", len(body) + 8) + body)
