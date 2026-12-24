"""The stitched altocumulus as MidCloudMap.png: 2048 px, value = depth / 1.6 (the shader multiplies it back).

usage: python altocumulus_map.py <work> <folder for the map>
"""
import sys

import numpy as np
from PIL import Image

SIZE = 2048
MARGIN = 48   # source pixels wrapped round the edge, so the resize keeps the repeat

work, folder = sys.argv[1:]
depth = np.load(work + "/work/q_alto.npy").astype(np.float32)
depth /= np.percentile(depth, 97)
full = int((depth.shape[0] + 2 * MARGIN) * SIZE / depth.shape[0])
resized = np.asarray(Image.fromarray(np.pad(depth, MARGIN, mode="wrap")).resize((full, full), Image.LANCZOS))
edge = (full - SIZE) // 2
pixels = np.round(np.clip(resized[edge:edge + SIZE, edge:edge + SIZE] / 1.6, 0, 1) * 255).astype(np.uint8)
Image.fromarray(np.dstack([pixels] * 3)).save(folder + "/MidCloudMap.png")
