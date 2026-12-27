# Writes Shared/Data/stars.bin (embedded in the DLL) from the Yale Bright Star Catalogue, 5th revised edition
# (Hoffleit & Warren 1991): python -I Tools/gen_stars.py <bsc5.dat.gz> <stars.bin>
# Per star, 12 bytes little-endian: RA, Dec (J2000 radians, float32), V magnitude x 100 (int16), colour (index into the table).
# File: int32 star count, int32 colour count, colours (rgb bytes), stars sorted bright to faint.
import gzip, struct, sys
import numpy as np

def temperature(bv):                      # Ballesteros 2012, black-body fit to B-V
    return 4600.0 * (1 / (0.92 * bv + 1.7) + 1 / (0.92 * bv + 0.62))

def rgb(kelvin):                          # Planck spectrum x CIE 1931 (Wyman et al. 2013 fits) -> sRGB, brightest channel = 1
    w = np.arange(380.0, 781.0, 5.0)
    g = lambda m, a, b: np.exp(-0.5 * ((w - m) * np.where(w < m, a, b)) ** 2)
    x = 0.362 * g(442.0, 0.0624, 0.0374) + 1.056 * g(599.8, 0.0264, 0.0323) - 0.065 * g(501.1, 0.0490, 0.0382)
    y = 0.821 * g(568.8, 0.0213, 0.0247) + 0.286 * g(530.9, 0.0613, 0.0322)
    z = 1.217 * g(437.0, 0.0845, 0.0278) + 0.681 * g(459.0, 0.0385, 0.0725)
    planck = w ** -5 / (np.exp(1.4388e7 / (w * kelvin)) - 1)
    m = np.array([[3.2406, -1.5372, -0.4986], [-0.9689, 1.8758, 0.0415], [0.0557, -0.2040, 1.0570]])
    c = np.maximum(m @ np.array([(planck * v).sum() for v in (x, y, z)]), 0)
    return np.sqrt(c / c.max())           # the game's tonemapper squares dark values

bv_table = np.linspace(-0.4, 2.0, 64)
colours = np.array([rgb(temperature(b)) for b in bv_table])
stars = []
for line in gzip.open(sys.argv[1]).read().decode('ascii', 'replace').split('\n'):
    if len(line) < 107 or not line[75:77].strip() or not line[102:107].strip():
        continue                          # 14 entries are novae / removed objects without a position
    ra = np.radians(15 * (int(line[75:77]) + int(line[77:79]) / 60 + float(line[79:83]) / 3600))
    dec = np.radians(int(line[84:86]) + int(line[86:88]) / 60 + int(line[88:90]) / 3600) * (-1 if line[83] == '-' else 1)
    bv = float(line[109:114]) if line[109:114].strip() else 0.6
    stars.append((float(line[102:107]), ra, dec, int(np.clip(round((bv + 0.4) / 2.4 * 63), 0, 63))))
stars.sort()
with open(sys.argv[2], 'wb') as f:
    f.write(struct.pack('<ii', len(stars), len(colours)) + (colours * 255 + 0.5).astype(np.uint8).tobytes())
    for v, ra, dec, c in stars:
        f.write(struct.pack('<ffhh', ra, dec, round(v * 100), c))
print(len(stars), 'stars, V', stars[0][0], 'to', stars[-1][0], '| up to V 1.5 / 3 / 4.5 / 6:', [sum(s[0] <= m for s in stars) for m in (1.5, 3, 4.5, 6)])
for b in (-0.3, 0, 0.6, 1.0, 1.85):
    print('B-V', b, round(temperature(b)), 'K', rgb(temperature(b)).round(2))
