"""Compares two folders of shots taken by shots.py, pixel by pixel.

usage: python tests/RenderLook/compare.py BASELINE_DIR NEW_DIR

A retake of the same shot is never bit-identical: clouds, water and wind in the trees move, models stream in.
Measured on retakes of the baseline: the median per-pixel difference is 0, the mean colour moves by < 0.2 of 255,
up to ~5% of the pixels differ. A real change of colour or light moves the median and the means, so a shot passes
when: median difference == 0, every channel mean moved by <= 0.5, and <= 8% of the pixels differ by more than 1.
Exit code 1 when any shot is missing, has another size, or fails.
"""
import os
import sys

import numpy as np
from PIL import Image


MAX_MEAN_SHIFT = 0.5
MAX_PERCENT = 8.0


def measure(a_path, b_path):
    """(percent of pixels differing by > 1, median of the per-pixel max difference, largest channel mean shift)"""
    a = np.asarray(Image.open(a_path).convert("RGB"), dtype=np.int16)
    b = np.asarray(Image.open(b_path).convert("RGB"), dtype=np.int16)
    if a.shape != b.shape:
        return None
    d = np.abs(a - b).max(axis=2)
    shift = np.abs(b.mean(axis=(0, 1)) - a.mean(axis=(0, 1))).max()
    return 100.0 * (d > 1).mean(), float(np.median(d)), float(shift)


def main():
    base, new = sys.argv[1], sys.argv[2]
    ok = True
    for name in sorted(os.listdir(base)):
        if not name.endswith(".png"):
            continue
        other = os.path.join(new, name)
        if not os.path.exists(other):
            print("MISSING", name)
            ok = False
            continue
        m = measure(os.path.join(base, name), other)
        if m is None:
            print("SIZE   ", name)
            ok = False
            continue
        pct, med, shift = m
        good = (med == 0) and (shift <= MAX_MEAN_SHIFT) and (pct <= MAX_PERCENT)
        ok &= good
        print("%s %-20s differ %.2f%%  median %.0f  mean shift %.3f" % ("OK  " if good else "FAIL", name, pct, med, shift))
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
