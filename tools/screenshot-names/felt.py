import numpy as np
from PIL import Image

TEX = np.asarray(Image.open(r'C:\D\Onur\projects\unity\TripleCard\Assets\Resources\cuha.jpeg').convert('RGB')).astype(np.float64)
TH, TW, _ = TEX.shape
PX_PER_UNIT = 2340 / (2 * 5.05)      # screen pixels per world unit
SCALE = PX_PER_UNIT / 100.0          # screen pixels per texel


def bilinear(u, v):
    u = np.clip(u, 0, TW - 1.001)
    v = np.clip(v, 0, TH - 1.001)
    u0 = np.floor(u).astype(int); v0 = np.floor(v).astype(int)
    fu = (u - u0)[..., None]; fv = (v - v0)[..., None]
    a = TEX[v0, u0]; b = TEX[v0, u0 + 1]; c = TEX[v0 + 1, u0]; d = TEX[v0 + 1, u0 + 1]
    return (a * (1 - fu) + b * fu) * (1 - fv) + (c * (1 - fu) + d * fu) * fv


def render(y0, y1, x0, x1, ox=0.0, oy=0.0, gain=0.7):
    ys, xs = np.mgrid[y0:y1, x0:x1].astype(np.float64)
    u = (xs + 0.5 - 540 + ox) / SCALE + TW / 2 - 0.5
    v = (ys + 0.5 - 1170 + oy) / SCALE + TH / 2 - 0.5
    return bilinear(u, v) * gain


if __name__ == '__main__':
    shot = np.asarray(Image.open(r'C:\D\download\onur.jpg').convert('RGB')).astype(np.float64)
    # Clean regions: above the name, and the empty table right of the deck.
    regions = [(5, 100, 0, 800), (705, 1630, 505, 1075)]
    best = None
    for ox in np.arange(-4, 4.01, 0.5):
        for oy in np.arange(-4, 4.01, 0.5):
            err = 0; n = 0
            for (a, b, c, d) in regions[1:]:
                r = render(a, b, c, d, ox, oy)
                err += np.sum((r - shot[a:b, c:d]) ** 2); n += r.size
            e = err / n
            if best is None or e < best[0]:
                best = (e, ox, oy)
    print('best offset', best)
    e, ox, oy = best
    for (a, b, c, d) in regions:
        r = render(a, b, c, d, ox, oy)
        s = shot[a:b, c:d]
        g = np.sum(r * s, axis=(0, 1)) / np.sum(r * r, axis=(0, 1))
        print('region', (a, b, c, d), 'mse %.1f' % np.mean((r - s) ** 2),
              'per-channel gain to match', np.round(g, 3), 'mse after gain %.1f' % np.mean((r * g - s) ** 2))
