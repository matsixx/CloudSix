"""Photo 7 with its broad slope and haze divided out: every cloudlet as solid and as crisp as its neighbours.

usage: python even.py <work>        (after shape.py <work> 7; writes <work>/work/7e_flat.npz)
"""
import sys

import numpy as np

METRES_PER_PIXEL = 7.8125
SURROUNDINGS = 420.0   # metres: the local mean and contrast are taken over this


def blur(values, metres):
    pad = int(3 * metres / METRES_PER_PIXEL)
    values = np.pad(values, pad)
    down = np.fft.fftfreq(values.shape[0])[:, None]
    across = np.fft.rfftfreq(values.shape[1])[None]
    falloff = np.exp(-2 * np.pi ** 2 * (metres / METRES_PER_PIXEL) ** 2 * (down ** 2 + across ** 2))
    return np.fft.irfft2(np.fft.rfft2(values) * falloff, values.shape)[pad:-pad, pad:-pad].astype(np.float32)


work = sys.argv[1] + "/work"
photo = np.load(work + "/7_flat.npz")
depth, inside = photo["t"].astype(np.float32), photo["inside"].astype(np.float32)
rows, columns = np.nonzero(inside > 0)
crop = np.s_[rows.min():rows.max() + 1, columns.min():columns.max() + 1]
depth, inside = depth[crop], inside[crop]
seen = inside > 0

weight = np.maximum(blur(seen * 1.0, SURROUNDINGS), 0.05)
mean = blur(depth * seen, SURROUNDINGS) / weight
spread = np.sqrt(np.maximum(blur((depth - mean) ** 2 * seen, SURROUNDINGS) / weight, 1e-8))
good = seen & (mean > np.percentile(mean[seen], 95) * 0.12) & (weight > 0.3)
even = np.where(seen, np.maximum((depth - mean) / spread * 0.5 + 0.55, 0), 0)

# The bright ridge across the photo: copied, it would show as a repeating line.
row, column = np.mgrid[0:depth.shape[0], 0:depth.shape[1]] / 2.0
good &= ~((abs(column - (455 - 0.17 * (row - 200))) < 48) & (row > 205) & (row < 470))

np.savez(work + "/7e_flat.npz", t=even.astype(np.float16), inside=np.where(good, inside, 0).astype(np.float16))
