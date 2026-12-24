import functools
import json
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from felt import render

FONT = r'C:\D\Onur\projects\unity\TripleCard\Assets\Fonts\EB Garamond\EBGaramond-VariableFont_wght.ttf'
OUT = r'C:\Users\onurd\AppData\Local\Temp\claude\C--D-Onur-projects-unity-TripleCard\9d09e385-3e1c-45ac-b415-f09606909c9c\scratchpad'
SS = 4                                  # supersampling for glyph coverage
CODE_RGB = np.array([0.80, 1.0, 0.80]) * 255
CODE_ALPHA = 0.55

# Box that holds the label: below the top margin, above the opponent's cards, left of the picture.
BY0, BY1, BX0, BX1 = 95, 248, 300, 800
REG = (slice(BY0, BY1), slice(BX0, BX1))


@functools.lru_cache(maxsize=None)
def font(px):
    return ImageFont.truetype(FONT, px * SS)


@functools.lru_cache(maxsize=None)
def coverage(text, px):
    """Glyph coverage at screen scale; pen origin (baseline-left) inside it; advance."""
    f = font(px)
    asc, desc = f.getmetrics()
    w = int(f.getlength(text)) + 8 * SS
    img = Image.new('L', (w, asc + desc + 8 * SS), 0)
    ImageDraw.Draw(img).text((4 * SS, 4 * SS + asc), text, font=f, fill=255, anchor='ls')
    a = np.asarray(img).astype(np.float64) / 255
    h2, w2 = a.shape[0] // SS, a.shape[1] // SS
    a = a[:h2 * SS, :w2 * SS].reshape(h2, SS, w2, SS).mean(axis=(1, 3))
    return a, 4.0, 4.0 + asc / SS, f.getlength(text) / SS


def place(dst, cov, pen_x, pen_y, ox, oy):
    tx = pen_x - ox; ty = pen_y - oy
    ix, iy = int(np.floor(tx)), int(np.floor(ty))
    fx, fy = tx - ix, ty - iy
    h, w = cov.shape
    pad = np.zeros((h + 1, w + 1))
    pad[:h, :w] += cov * (1 - fx) * (1 - fy)
    pad[:h, 1:] += cov * fx * (1 - fy)
    pad[1:, :w] += cov * (1 - fx) * fy
    pad[1:, 1:] += cov * fx * fy
    dst[iy:iy + h + 1, ix:ix + w + 1] += pad


def draw_label(shape, code, name, code_px, name_px, cx, by):
    ca, cox, coy, cadv = coverage(code, code_px)
    na, nox, noy, nadv = coverage(name, name_px)
    space = font(name_px).getlength(' ') / SS
    left = cx - (cadv + space + nadv) / 2
    a_code = np.zeros(shape); a_name = np.zeros(shape)
    place(a_code, ca, left, by, cox, coy)
    place(a_name, na, left + cadv + space, by, nox, noy)
    return np.clip(a_code, 0, 1), np.clip(a_name, 0, 1)


def composite(felt, a_code, a_name, name_rgb):
    k = (a_code * CODE_ALPHA)[..., None]
    out = felt * (1 - k) + CODE_RGB * k
    n = a_name[..., None]
    return out * (1 - n) + name_rgb * n


def felt_for(shot):
    full = render(0, BY1, 0, BX1)
    clean = np.zeros((BY1, BX1), bool)
    clean[5:BY0 - 5, BX0:BX1] = True
    clean[BY0:BY1 - 5, 0:BX0 - 30] = True
    s = shot[:BY1, :BX1][clean]; r = full[clean]
    gain = (s * r).sum(0) / (r * r).sum(0)
    return full * gain, gain


def label_image(felt, code, name, p):
    a_c, a_n = draw_label(felt.shape[:2], code, name, p['code_px'], p['name_px'], p['cx'], p['by'])
    return composite(felt, a_c, a_n, np.array(p['name_rgb']))


def err(shot, felt, code, name, p):
    return np.mean((label_image(felt, code, name, p)[REG] - shot[:BY1, :BX1][REG]) ** 2)


def fit(shot, felt, code, name):
    region = shot[REG]; fr = felt[REG]
    mask = np.abs(region - fr).max(axis=2) > 40
    ys, xs = np.nonzero(mask)
    lum = region.mean(axis=2)
    bright = mask & (lum >= np.percentile(lum[mask], 97))
    name_rgb = list(np.median(region[bright], axis=0))
    ox0, ox1, oy0 = xs.min() + BX0, xs.max() + BX0, ys.min() + BY0
    # Seed: for each size, line the rendered ink box up with the observed one (sides and top).
    p, e = None, None
    for npx in np.arange(40, 90, 1.0):
        q = dict(name_rgb=name_rgb, cx=540.0, by=200.0, name_px=npx, code_px=npx * 0.8)
        a_c, a_n = draw_label((400, 1200), code, name, q['code_px'], npx, q['cx'], q['by'])
        ink = (a_c + a_n) > 0.3
        iy, ix = np.nonzero(ink)
        if ix.max() - ix.min() == 0:
            continue
        q['cx'] += (ox0 + ox1) / 2 - (ix.min() + ix.max()) / 2
        q['by'] += oy0 - iy.min()
        eq = err(shot, felt, code, name, q)
        if e is None or eq < e:
            p, e = q, eq
    print('seed', round(p['name_px'], 1), round(p['cx'], 1), round(p['by'], 1), 'mse %.1f' % e)
    steps = dict(name_px=1.0, code_px=1.0, cx=1.0, by=1.0)
    for _ in range(40):
        improved = False
        for k in steps:
            for sgn in (1, -1):
                q = dict(p); q[k] = p[k] + sgn * steps[k]
                eq = err(shot, felt, code, name, q)
                if eq < e:
                    p, e, improved = q, eq, True
        if not improved:
            steps = {k: v / 2 for k, v in steps.items()}
            if max(steps.values()) < 0.1:
                break
    # name colour refit by least squares where the name covers fully
    return p, e


def finish(shot, felt, code, name, p, path):
    out = shot.copy()
    lab = label_image(felt, code, name, p)
    # Replace the whole box, feathered over 6 px into the original at the box edges.
    h, w = BY1 - BY0, BX1 - BX0
    yy = np.minimum(np.arange(h), np.arange(h)[::-1])[:, None]
    xx = np.minimum(np.arange(w), np.arange(w)[::-1])[None, :]
    wgt = np.clip(np.minimum(yy, xx) / 6.0, 0, 1)[..., None]
    out[REG] = lab[REG] * wgt + shot[REG] * (1 - wgt)
    Image.fromarray(np.clip(np.round(out), 0, 255).astype(np.uint8)).save(path, quality=95, subsampling=0)


if __name__ == '__main__':
    src, code, name, newcode, newname, dst = sys.argv[1:7]
    shot = np.asarray(Image.open(src).convert('RGB')).astype(np.float64)
    felt, gain = felt_for(shot)
    p, e = fit(shot, felt, code, name)
    print('gain', np.round(gain, 3), 'fit', json.dumps({k: (round(v, 2) if isinstance(v, float) else [round(x, 1) for x in v]) for k, v in p.items()}), 'mse %.1f' % e)
    print('felt-only mse in box (how much the old label differs from bare felt): %.1f'
          % np.mean((felt[REG] - shot[:BY1, :BX1][REG]) ** 2))
    finish(shot, felt, code, name, p, dst.replace('.jpg', '_recreated.jpg'))
    finish(shot, felt, newcode, newname, p, dst)
