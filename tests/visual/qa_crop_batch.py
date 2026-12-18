"""Batch crop helper for visual QA region inspection.

Usage from the repo root:
    python -c "import sys; sys.path.insert(0,'tests/visual'); import qa_crop_batch as q; [q.crop(*r) for r in q.REQUESTED]"
"""

import os
from PIL import Image

ROOT = os.path.join("artifacts", "visual-qa")
BEFORE = os.path.join(ROOT, "before")
AFTER = os.path.join(ROOT, "after")
CROPS = os.path.join(ROOT, "_crops")
os.makedirs(CROPS, exist_ok=True)

# (base, relative image path, left, top, right, bottom, output name, zoom)
REQUESTED = [
    ("before", "uninstaller/uninstaller_dark_en_1240x780.png", 330, 145, 1230, 215, "uni_toolbar_en", 2),
    ("before", "disk-analyzer/disk-analyzer_dark_en_1240x780.png", 330, 40, 1230, 160, "disk_toolbar_en", 2),
    ("before", "uninstaller/uninstaller_dark_en_1240x780.png", 330, 210, 820, 640, "uni_grid_en", 2),
]


def crop(base, rel_path, left, top, right, bottom, name, zoom=2):
    if base == "after":
        root = AFTER
    else:
        root = BEFORE
    src = os.path.join(root, rel_path)
    im = Image.open(src)
    box = (left, top, min(right, im.width), min(bottom, im.height))
    region = im.crop(box)
    region = region.resize((region.width * zoom, region.height * zoom), Image.LANCZOS)
    out = os.path.join(CROPS, name + ".png")
    region.save(out)
    print("wrote", out, region.size)
    return out
