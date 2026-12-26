"""Regenerate the Titan illustration or Enceladus source for the shared map pack."""
import argparse
import hashlib
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "assets" / "atlas"


def titan():
    """Bake the approved illustrative haze with the Titan tint."""
    seed = 42 + 3 * 317

    def random():
        nonlocal seed
        seed = (seed * 1664525 + 1013904223) % 2**32
        return seed / 2**32

    y, x = np.indices((256, 512))
    noise = np.zeros_like(x, dtype=float)
    for count, weight in [(8, 100), (24, 66), (64, 45)]:
        rows = count // 2 + 1
        grid = np.array([random() for _ in range(rows * count)], dtype=np.float32).reshape(rows, count)
        u, v = x * count / 512, y * count / 512
        i, j = u.astype(int), v.astype(int)
        f, g = u - i, v - j
        right = (i + 1) % count
        top = grid[j, i] * (1-f) + grid[j, right] * f
        bottom = grid[j+1, i] * (1-f) + grid[j+1, right] * f
        noise += (top * (1-g) + bottom * g - .5) * weight
    haze = np.rint(153 + noise * .19 + np.sin(y / 256 * np.pi) * 17)
    haze = np.roll(haze, -round(sum(map(ord, "Titan")) % 97 / 97 * 512), axis=1)
    rgb = haze[:, :, None] * [0xef, 0xc4, 0x84] / 165
    return Image.fromarray(np.rint(rgb).clip(0, 255).astype(np.uint8))


def enceladus(source):
    """Build the Orrery map from the same USGS Cassini ISS grid as the approved cache."""
    import tifffile

    if hashlib.sha256(source.read_bytes()).hexdigest() != "c9d29292141dd986e52b2a24b692df34701d1dabaee69bcb9fb64ebc6baba335":
        raise ValueError("Expected the verified February 2010 Enceladus 110 m TIFF")
    # The original grid already centres 0° east. Drop the padded east and south
    # edges. Ignore zero (no data) when downsampling, without inventing detail.
    grid = tifffile.memmap(source, mode="r")[:7200, :14400]
    image = Image.fromarray(grid)
    image.putalpha(image.point([0] + [255] * 255))
    small = image.resize((1024, 512), Image.Resampling.BILINEAR)
    if small.getchannel("A").getextrema()[0] == 0:
        raise ValueError("Uncovered output pixels in Cassini mosaic")
    return small.convert("RGB")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--enceladus-source", type=Path, help="Verified Cassini TIFF")
    args = parser.parse_args()
    if args.enceladus_source:
        name, image = "enceladus", enceladus(args.enceladus_source)
    else:
        name, image = "titan", titan()
    image.save(OUT / (name + ".jpg"), quality=92, optimize=True)
    print("Regenerate the common pack with build/Build-SharedMaps.ps1 -OutputDirectory tools/orrery")


if __name__ == "__main__":
    main()
