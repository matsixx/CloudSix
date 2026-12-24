# Prepares the Milky Way texture from NASA's Deep Star Maps 2020 (Goddard SVS 4851, celestial coordinates, without the
# catalogue stars): python -I Tools/gen_milkyway.py <milkyway_2020_4k.exr> <MilkyWay.exr>
# The map's empty regions are the grain of single faint stars. It is smoothed there, and kept sharp in the band. All blurs
# are round on the sphere, not on the map. Output: half float RGB, ZIP, same layout (0h in the middle, east to the left).
import struct, sys, zlib
import numpy as np

def read_exr(path):                       # scanline RGB, no compression / ZIPS / ZIP
    data = open(path, 'rb').read(); at = 8; head = {}
    while data[at]:
        end = data.index(0, at); name = data[at:end].decode(); at = data.index(0, end + 1) + 1
        size = struct.unpack('<i', data[at:at + 4])[0]; head[name] = data[at + 4:at + 4 + size]; at += 4 + size
    x0, y0, x1, y1 = struct.unpack('<4i', head['dataWindow']); width, height = x1 - x0 + 1, y1 - y0 + 1
    channels = []; table = head['channels']; q = 0
    while table[q]:
        end = table.index(0, q); channels.append((table[q:end].decode(), struct.unpack('<i', table[end + 1:end + 5])[0])); q = end + 17
    lines = {0: 1, 2: 1, 3: 16}[head['compression'][0]]; blocks = (height + lines - 1) // lines
    out = {name: np.zeros((height, width), np.float32) for name, _ in channels}
    row = sum(2 if kind == 1 else 4 for _, kind in channels) * width
    for offset in struct.unpack('<%dQ' % blocks, data[at + 1:at + 1 + 8 * blocks]):
        y, size = struct.unpack('<ii', data[offset:offset + 8]); block = data[offset + 8:offset + 8 + size]
        y -= y0; count = min(lines, height - y)
        if head['compression'][0] and size < row * count:
            a = np.frombuffer(zlib.decompress(block), np.uint8).astype(np.int64); a[1:] -= 128
            a = (np.cumsum(a) & 255).astype(np.uint8); half = (len(a) + 1) // 2
            plain = np.empty(len(a), np.uint8); plain[0::2] = a[:half]; plain[1::2] = a[half:]; block = plain.tobytes()
        q = 0
        for j in range(count):
            for name, kind in channels:
                n = (2 if kind == 1 else 4) * width
                out[name][y + j] = np.frombuffer(block[q:q + n], '<f2' if kind == 1 else '<f4'); q += n
    return np.stack([out['R'], out['G'], out['B']], -1)

def write_exr(path, image):
    height, width = image.shape[:2]; half = image[..., ::-1].astype('<f2')     # channels are stored B, G, R
    attribute = lambda name, kind, value: name + b'\0' + kind + b'\0' + struct.pack('<i', len(value)) + value
    channels = b''.join(n + b'\0' + struct.pack('<iBBBBii', 1, 0, 0, 0, 0, 1, 1) for n in (b'B', b'G', b'R')) + b'\0'
    box = struct.pack('<4i', 0, 0, width - 1, height - 1)
    head = b'\x76\x2f\x31\x01\x02\0\0\0' + attribute(b'channels', b'chlist', channels) + attribute(b'compression', b'compression', b'\x03') \
        + attribute(b'dataWindow', b'box2i', box) + attribute(b'displayWindow', b'box2i', box) + attribute(b'lineOrder', b'lineOrder', b'\0') \
        + attribute(b'pixelAspectRatio', b'float', struct.pack('<f', 1)) + attribute(b'screenWindowCenter', b'v2f', struct.pack('<2f', 0, 0)) \
        + attribute(b'screenWindowWidth', b'float', struct.pack('<f', 1)) + b'\0'
    blocks = []
    for y in range(0, height, 16):
        plain = np.frombuffer(b''.join(half[j, :, c].tobytes() for j in range(y, min(y + 16, height)) for c in range(3)), np.uint8)
        a = np.concatenate([plain[0::2], plain[1::2]]).astype(np.int64); a[1:] = a[1:] - a[:-1] + 128
        packed = zlib.compress((a & 255).astype(np.uint8).tobytes(), 9)
        if len(packed) >= len(plain): packed = plain.tobytes()
        blocks.append(struct.pack('<ii', y, len(packed)) + packed)
    offset = len(head) + 8 * len(blocks); offsets = []
    for b in blocks: offsets.append(offset); offset += len(b)
    open(path, 'wb').write(head + struct.pack('<%dQ' % len(offsets), *offsets) + b''.join(blocks))

def blur(image, degrees):                 # Gaussian, round on the sphere
    height, width = image.shape[:2]; pad = height // 4
    over = lambda rows: np.roll(rows[::-1], width // 2, axis=1)                # past a pole the map goes on at the other side
    tall = np.concatenate([over(image[:pad]), image, over(image[-pad:])])
    f = np.fft.rfftfreq(tall.shape[0]); s = degrees * height / 180
    tall = np.fft.irfft(np.fft.rfft(tall, axis=0) * np.exp(-2 * (np.pi * s * f) ** 2)[:, None, None], tall.shape[0], axis=0)
    image = tall[pad:-pad]
    dec = (0.5 - (np.arange(height) + 0.5) / height) * np.pi; f = np.fft.rfftfreq(width)
    s = degrees * width / 360 / np.maximum(np.cos(dec), 1e-4)
    return np.fft.irfft(np.fft.rfft(image, axis=1) * np.exp(-2 * (np.pi * s[:, None] * f) ** 2)[:, :, None], width, axis=1).astype(np.float32)

sky = read_exr(sys.argv[1])
sharp, soft, wide = (blur(sky, d) for d in (0.07, 0.22, 1.0))
light = blur(sky, 1.5).mean(-1, keepdims=True)
step = lambda a, b: (lambda t: t * t * (3 - 2 * t))(np.clip((light - a) / (b - a), 0, 1))
dim, band = step(0.006, 0.018), step(0.02, 0.05)
sky = np.maximum(wide + (soft - wide) * dim + (sharp - soft) * band, 0)
write_exr(sys.argv[2], sky)
print('range', sky.min(), sky.max(), 'median', np.median(sky), 'round trip', np.abs(read_exr(sys.argv[2]) - sky).max())
