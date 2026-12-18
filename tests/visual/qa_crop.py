"""Crop helper for visual QA inspection."""
from __future__ import annotations

import os
import sys

from PIL import Image

BASE = os.path.join(os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")), "artifacts", "visual-qa")
OUT = os.path.join(BASE, "_crops")


def crop(rel_path: str, box: tuple[int, int, int, int], name: str, scale: int = 2) -> None:
    src = os.path.join(BASE, rel_path)
    os.makedirs(OUT, exist_ok=True)
    image = Image.open(src).convert("RGB")
    piece = image.crop(box)
    piece = piece.resize((piece.width * scale, piece.height * scale), Image.LANCZOS)
    dest = os.path.join(OUT, name)
    piece.save(dest)
    print(f"{name}: source={image.size} crop={piece.size}")


if __name__ == "__main__":
    args = sys.argv[1:]
    if len(args) < 4:
        print("usage: crop.py <rel_path> <name> <scale> <l,t,r,b>")
        raise SystemExit(2)
    rel, name, scale = args[0], args[1], int(args[2])
    box = tuple(int(v) for v in args[3].split(","))  # type: ignore[assignment]
    crop(rel, box, name, scale)
