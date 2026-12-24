"""Paint assets/model/yumi.png (single 2048px atlas). Run with system Python: python paint_atlas.py"""
import math
import os
import random
import sys

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from atlas_layout import *  # noqa: F401,F403

OUT = os.path.join(HERE, "..", "assets", "model", "yumi.png")
SS = 4          # supersample for small regions
rng = random.Random(7)


def hexc(h, a=None):
    h = h.lstrip("#")
    c = tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))
    return c if a is None else c + (a,)


def vgrad(w, h, stops):
    """stops: list of (pos 0=top..1=bottom, color)"""
    ys = np.linspace(0, 1, h)
    cols = np.array([hexc(c) for _, c in stops], float)
    pos = np.array([p for p, _ in stops], float)
    arr = np.stack([np.interp(ys, pos, cols[:, i]) for i in range(3)], axis=1)
    arr = np.repeat(arr[:, None, :], w, axis=1)
    return Image.fromarray(arr.round().astype(np.uint8), "RGB")


def overlay(img, color, alpha_mask):
    """paint solid color through an L mask"""
    layer = Image.new("RGB", img.size, hexc(color) if isinstance(color, str) else color)
    img.paste(layer, (0, 0), alpha_mask)


def soft_ellipse(img, cx, cy, rx, ry, color, alpha=255, blur=0):
    m = Image.new("L", img.size, 0)
    ImageDraw.Draw(m).ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=alpha)
    if blur:
        m = m.filter(ImageFilter.GaussianBlur(blur))
    overlay(img, color, m)


def noise(img, amount, scale=8, seed=1):
    w, h = img.size
    r = np.random.RandomState(seed)
    small = r.rand(h // scale + 2, w // scale + 2)
    n = np.asarray(Image.fromarray((small * 255).astype(np.uint8)).resize((w, h), Image.BICUBIC), float) / 255.0 - 0.5
    a = np.asarray(img, float) + n[..., None] * amount
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGB")


def bez(p0, p1, p2, p3, n=40):
    out = []
    for i in range(n + 1):
        t = i / n
        u = 1 - t
        out.append((u ** 3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t ** 3 * p3[0],
                    u ** 3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t ** 3 * p3[1]))
    return out


# --------------------------------------------------------------------------------------- gore
class Gore:
    """Organic splatter: round lumpy pools, thrown droplets with tails, drips ending in beads.
    Shapes go into a mask that is blurred and re-thresholded (they merge like liquid), then composited
    with a dark core, a thinner brighter rim and soft edges. a/b are surface coordinates, radii in metres."""

    def __init__(self, base, to_px, sx, sy, k, seed, wrap=None):
        self.base, self.to_px, self.sx, self.sy, self.k, self.wrap = base, to_px, sx, sy, k, wrap
        self.mask = Image.new("L", base.size, 0)
        self.d = ImageDraw.Draw(self.mask)
        self.r = random.Random(seed)

    def _dot(self, x, y, rx, ry):
        lo = 1.7 * self.k
        rx, ry = max(rx, lo), max(ry, lo)
        self.d.ellipse([x - rx, y - ry, x + rx, y + ry], fill=255)

    def _at(self, a, b):
        offs = (0,) if self.wrap is None else (-self.wrap, 0, self.wrap)
        for o in offs:
            x, y = self.to_px(a + o, b)
            yield x, y, self.sx(b), self.sy

    def pool(self, a, b, rad, lumps=9):
        r = self.r
        spots = [(0.0, 0.0, 0.78)]
        for i in range(lumps):
            t = 2 * math.pi * (i + r.uniform(-0.3, 0.3)) / lumps
            q = r.uniform(0.22, 0.42)
            dist = r.uniform(0.55, 0.85)
            spots.append((math.cos(t) * dist, math.sin(t) * dist, q))
        for x, y, sx, sy in self._at(a, b):
            for dx, dy, q in spots:
                self._dot(x + dx * rad * sx, y - dy * rad * sy, q * rad * sx, q * rad * sy)

    def spray(self, a, b, rad, n=22, reach=2.8, up=0.0):
        """droplets thrown outward from a hit, smaller the farther they fly, some with a tail"""
        r = self.r
        for _ in range(n):
            t = r.uniform(0, 2 * math.pi)
            if up and r.random() < up:
                t = r.uniform(0.25, 0.75) * math.pi
            dist = r.uniform(1.15, reach)
            q = rad * r.uniform(0.07, 0.19) * (1.0 - 0.5 * (dist - 1.15) / max(0.1, reach - 1.15))
            cx, cy = math.cos(t) * dist * rad, math.sin(t) * dist * rad
            tail = r.random() < 0.45
            L = r.uniform(2.0, 5.0) * q
            for x, y, sx, sy in self._at(a, b):
                self._dot(x + cx * sx, y - cy * sy, q * sx, q * sy)
                if tail:
                    for j in range(1, 7):
                        f = j / 6
                        qq = q * (1 - 0.65 * f)
                        self._dot(x + (cx - math.cos(t) * L * f) * sx, y - (cy - math.sin(t) * L * f) * sy, qq * sx, qq * sy)

    def drip(self, a, b, length, width, wiggle=0.35):
        """runs straight down, thinning, with a fat round bead at the end"""
        r = self.r
        n = max(8, int(length / (width * 0.22)))
        ph = r.uniform(0, 6)
        for i in range(n + 1):
            f = i / n
            w = width * 0.5 * (1.0 - 0.45 * f)
            off = math.sin(ph + f * 5.0) * width * wiggle * f
            for x, y, sx, sy in self._at(a, b - length * f):
                self._dot(x + off * sx, y, w * sx, w * sy)
        for x, y, sx, sy in self._at(a, b - length):
            off = math.sin(ph + 5.0) * width * wiggle
            self._dot(x + off * sx, y, width * 0.50 * sx, width * 0.68 * sy)

    def streak(self, p0, p1, w0, w1):
        """a flung line: wide where it hits, tapering away"""
        L = math.hypot((p1[0] - p0[0]) * self.sx(p0[1]), (p1[1] - p0[1]) * self.sy)
        n = max(10, int(L / (2.0 * self.k)))
        for i in range(n + 1):
            f = i / n
            w = (w0 + (w1 - w0) * f) * 0.5
            for x, y, sx, sy in self._at(p0[0] + (p1[0] - p0[0]) * f, p0[1] + (p1[1] - p0[1]) * f):
                self._dot(x, y, w * sx, w * sy)

    def mist(self, a, b, spread, n, size=0.0016):
        r = self.r
        for _ in range(n):
            dx, dy = r.gauss(0, spread * 0.5), r.gauss(0, spread * 0.5)
            q = size * r.uniform(0.5, 1.5)
            for x, y, sx, sy in self._at(a, b):
                self._dot(x + dx * sx, y - dy * sy, q * sx, q * sy)

    def render(self, halo=0.20, seed=3):
        k = self.k
        m = np.asarray(self.mask.filter(ImageFilter.GaussianBlur(1.5 * k)), float) / 255.0

        def smooth(x, lo, hi):
            t = np.clip((x - lo) / (hi - lo), 0, 1)
            return t * t * (3 - 2 * t)

        cover = smooth(m, 0.36, 0.60)
        cimg = Image.fromarray((cover * 255).astype(np.uint8))
        thick = np.asarray(cimg.filter(ImageFilter.GaussianBlur(5 * k)), float) / 255.0
        stain = np.asarray(cimg.filter(ImageFilter.GaussianBlur(4 * k)), float) / 255.0
        w, h = self.base.size
        rs = np.random.RandomState(seed)
        nz = np.asarray(Image.fromarray((rs.rand(h // (14 * k) + 2, w // (14 * k) + 2) * 255).astype(np.uint8))
                        .resize((w, h), Image.BICUBIC), float) / 255.0 - 0.5
        core = smooth(thick + nz * 0.35, 0.45, 0.95)
        rim, deep = np.array(hexc("#b30f1d"), float), np.array(hexc("#640009"), float)
        col = rim[None, None, :] * (1 - core[..., None]) + deep[None, None, :] * core[..., None]
        col += nz[..., None] * 34
        out = np.asarray(self.base, float).copy()
        s = (stain * halo * (1 - cover))[..., None]
        out = out * (1 - s) + np.array(hexc("#b8323f"), float) * s
        al = (cover * (0.84 + 0.16 * thick))[..., None]
        out = out * (1 - al) + col * al
        return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8))


def _surface_gore(base, z0, z1, perim, seed, k=2):
    """gore on a loft region: a = angle in degrees (0 front, + her left), b = height in metres"""
    base = base.resize((512 * k, 512 * k), Image.LANCZOS)

    def to_px(a, b):
        u = a / 360.0 + 0.5
        v = (b - z0) / (z1 - z0)
        return (6 + u * 500) * k, (506 - v * 500) * k

    return Gore(base, to_px, lambda b: 500 * k / perim(b), 500 * k / (z1 - z0), k, seed, wrap=360.0)


def _torso_perim(z):
    return 0.60


def _slip_perim(z):
    t = min(1.0, max(0.0, (0.968 - z) / 0.396)) ** 0.7
    a, b = 0.095 + 0.12 * t, 0.070 + 0.102 * t
    return 2 * math.pi * math.sqrt((a * a + b * b) / 2)


def bodice_light():
    g = _surface_gore(bodice(), BODY_Z0, BODY_Z1, _torso_perim, 41)
    g.pool(-24, 1.112, 0.021)
    g.spray(-24, 1.112, 0.022, 26, 2.9)
    g.drip(-22, 1.100, 0.070, 0.0085)
    g.drip(-30, 1.102, 0.038, 0.0065)
    g.pool(30, 1.040, 0.011)
    g.spray(30, 1.040, 0.012, 14, 2.8)
    g.drip(31, 1.034, 0.030, 0.0050)
    g.streak((22, 1.150), (50, 1.195), 0.0095, 0.0024)
    g.mist(36, 1.175, 0.030, 16)
    g.mist(-6, 1.190, 0.035, 10)
    return g.render()


def bodice_heavy():
    g = _surface_gore(bodice_light(), BODY_Z0, BODY_Z1, _torso_perim, 42)
    g.pool(10, 1.090, 0.043, 12)
    g.pool(-8, 1.065, 0.026)
    g.spray(10, 1.090, 0.046, 44, 2.5, up=0.3)
    for a, z, L, w in ((2, 1.070, 0.110, 0.015), (18, 1.062, 0.070, 0.011), (-12, 1.050, 0.085, 0.010), (27, 1.085, 0.050, 0.008)):
        g.drip(a, z, L, w)
    g.pool(-46, 1.160, 0.022)
    g.spray(-46, 1.160, 0.024, 20, 2.6)
    g.drip(-48, 1.150, 0.095, 0.0095)
    g.pool(-22, 0.995, 0.024)
    g.drip(-18, 0.995, 0.075, 0.012)
    g.streak((-40, 1.050), (6, 1.150), 0.016, 0.004)
    g.streak((-30, 1.030), (-2, 1.120), 0.008, 0.002)
    g.pool(40, 0.985, 0.018)
    g.mist(0, 1.195, 0.050, 40)
    g.mist(5, 1.050, 0.110, 70)
    g.pool(72, 1.110, 0.018)
    g.drip(72, 1.100, 0.060, 0.008)
    g.pool(170, 1.110, 0.034)
    g.spray(170, 1.110, 0.036, 26, 2.6)
    g.drip(165, 1.095, 0.085, 0.011)
    g.pool(-145, 1.020, 0.022)
    return g.render(seed=5)


def slip_heavy():
    g = _surface_gore(slip(), 0.535, 0.975, _slip_perim, 43)
    g.pool(8, 0.868, 0.054, 13)
    g.pool(-10, 0.905, 0.034)
    g.pool(20, 0.835, 0.026)
    g.spray(6, 0.868, 0.062, 50, 2.4)
    for a, z, L, w in ((-4, 0.835, 0.205, 0.022), (15, 0.825, 0.135, 0.017), (27, 0.855, 0.235, 0.012),
                       (-17, 0.885, 0.130, 0.013), (6, 0.830, 0.090, 0.010)):
        g.drip(a, z, L, w)
    g.pool(-52, 0.735, 0.038)
    g.spray(-52, 0.735, 0.040, 30, 2.6)
    g.drip(-50, 0.715, 0.110, 0.014)
    g.drip(-60, 0.720, 0.070, 0.010)
    g.pool(56, 0.665, 0.030)
    g.spray(56, 0.665, 0.032, 24, 2.7)
    g.drip(54, 0.650, 0.070, 0.011)
    g.pool(-14, 0.650, 0.017)
    g.spray(-14, 0.650, 0.019, 16, 3.0)
    g.streak((30, 0.690), (-8, 0.790), 0.016, 0.003)
    g.streak((48, 0.780), (78, 0.885), 0.012, 0.003)
    g.pool(-168, 0.760, 0.048, 12)
    g.spray(-168, 0.760, 0.052, 30, 2.4)
    g.drip(-170, 0.735, 0.140, 0.018)
    g.drip(-155, 0.750, 0.090, 0.012)
    g.pool(105, 0.800, 0.028)
    g.drip(105, 0.790, 0.090, 0.012)
    # hem soaking up blood
    r = random.Random(77)
    a = -180.0
    while a < 180.0:
        rad = r.choice([0.008, 0.012, 0.018, 0.027])
        g.pool(a, 0.549 + r.uniform(-0.004, 0.008), rad, 7)
        if r.random() < 0.4:
            g.drip(a + 3, 0.57 + r.uniform(0.02, 0.06), r.uniform(0.02, 0.05), 0.008)
        a += r.uniform(9, 26)
    g.mist(0, 0.730, 0.180, 130, 0.0020)
    g.mist(100, 0.680, 0.100, 40, 0.0018)
    g.mist(-100, 0.700, 0.100, 40, 0.0018)
    return g.render(seed=6)


def hair_gore():
    k = 2
    base = hair().resize((512 * k, 512 * k), Image.LANCZOS)
    g = Gore(base, lambda a, b: ((6 + a * 500) * k, (506 - b * 500) * k), lambda b: 500 * k / 0.13, 500 * k / 0.18, k, 44)
    r = random.Random(12)
    # locks share this sheet: v is root (1) to tip; bang tips sit near v 0.5-0.62, side-lock tips near 0.25-0.4
    for u, v, rad in ((0.12, 0.56, 0.010), (0.47, 0.54, 0.008), (0.80, 0.60, 0.011), (0.30, 0.80, 0.008),
                      (0.63, 0.74, 0.010), (0.20, 0.36, 0.012), (0.58, 0.33, 0.010), (0.90, 0.40, 0.011)):
        g.pool(u, v, rad)
        g.spray(u, v, rad, 12, 2.6)
        g.drip(u, v - 0.01, r.uniform(0.014, 0.030), 0.0048)
    for i in range(22):
        g.drip(r.random(), r.uniform(0.30, 0.66), r.uniform(0.008, 0.022), r.uniform(0.0030, 0.0050))
    for i in range(14):
        g.pool(i / 14 + r.uniform(-0.03, 0.03), 0.27 + r.uniform(-0.03, 0.04), r.uniform(0.008, 0.013))
    g.mist(0.5, 0.65, 0.09, 120, 0.0012)
    return g.render(halo=0.12, seed=8)


def arm_gore():
    """u around the arm, v from shoulder (1) down to the fingertips (0): hands drenched"""
    k = 2
    base = Image.new("RGB", (256 * k, 512 * k), SKIN_RGB)
    g = Gore(base, lambda a, b: ((6 + a * 244) * k, (506 - b * 500) * k), lambda b: 244 * k / 0.17, 500 * k / 0.72, k, 45, wrap=1.0)
    r = random.Random(13)
    for i in range(14):
        g.pool(i / 14, 0.10 + r.uniform(-0.02, 0.03), 0.030)
        g.pool(i / 14 + 0.03, 0.02, 0.032)
    for i in range(16):
        u = i / 16 + r.uniform(-0.02, 0.02)
        g.drip(u, r.uniform(0.33, 0.52), r.uniform(0.09, 0.17), r.uniform(0.008, 0.017), 0.2)
    for i in range(7):
        g.pool(i / 7 + r.uniform(-0.05, 0.05), r.uniform(0.22, 0.34), r.uniform(0.014, 0.024))
    for u, v, rad in ((0.45, 0.66, 0.016), (0.70, 0.50, 0.020), (0.30, 0.80, 0.010), (0.05, 0.56, 0.014)):
        g.pool(u, v, rad)
        g.spray(u, v, rad, 16, 2.7)
        g.drip(u, v, r.uniform(0.04, 0.09), 0.0075, 0.2)
    g.mist(0.5, 0.62, 0.11, 70, 0.0016)
    return g.render(halo=0.14, seed=9)


# --------------------------------------------------------------------------------------- faces
FS = 2048
PXM = FS / (FACE_X1 - FACE_X0)


def P(x_mm, z_m):
    """x in mm from face centre (positive = her left / image right), z in metres"""
    return ((x_mm / 1000.0 - FACE_X0) * PXM, (FACE_Z1 - z_m) * PXM)


def E(side, cx, cz, dx, dz):
    """eye-local mm (dx toward the outer corner) -> pixel. side=+1 her left"""
    return P(side * (cx + dx), cz + dz / 1000.0)


def mm(v):
    return v / 1000.0 * PXM


def stroke(d, pts, widths, color):
    """variable width polyline with round joints"""
    n = len(pts)
    for i in range(n - 1):
        w0 = widths(i / (n - 1))
        w1 = widths((i + 1) / (n - 1))
        (x0, y0), (x1, y1) = pts[i], pts[i + 1]
        dx, dy = x1 - x0, y1 - y0
        L = math.hypot(dx, dy) or 1
        nx, ny = -dy / L, dx / L
        d.polygon([(x0 + nx * w0 / 2, y0 + ny * w0 / 2), (x1 + nx * w1 / 2, y1 + ny * w1 / 2),
                   (x1 - nx * w1 / 2, y1 - ny * w1 / 2), (x0 - nx * w0 / 2, y0 - ny * w0 / 2)], fill=color)
        d.ellipse([x1 - w1 / 2, y1 - w1 / 2, x1 + w1 / 2, y1 + w1 / 2], fill=color)
    w = widths(0)
    x, y = pts[0]
    d.ellipse([x - w / 2, y - w / 2, x + w / 2, y + w / 2], fill=color)


def eye(img, side, *, cz=1.362, cx=40, top=1.0, bot=1.0, wide=1.0,
        iris=(17.0, 23.0), iris_off=(0.0, -1.0), iris_cols=("#3a0d45", "#a32e7e", "#ff8cc0"),
        pupil=(7.5, 11.0), pupil_col="#2a0630", lash=6.0, gloss=True, lash_col="#3b1231",
        sclera="#fffaf8", ring="#43104a", crease=True, lid_drop=0.0):
    W = wide

    def e(dx, dz):
        return E(side, cx, cz, dx * W, dz * (top if dz > 4 else bot))

    up = bez(e(-22, 5), e(-18, 28 - lid_drop), e(10, 33 - lid_drop), e(24, 12 - lid_drop * 0.3))
    low = bez(e(24, 12 - lid_drop * 0.3), e(23, -14), e(14, -23), e(0, -23)) + \
        bez(e(0, -23), e(-13, -23), e(-21, -12), e(-22, 5))
    outline = up + low
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).polygon(outline, fill=255)

    inner = Image.new("RGB", img.size, hexc(sclera))
    di = ImageDraw.Draw(inner)
    # lid shadow on sclera
    sh = Image.new("L", img.size, 0)
    ImageDraw.Draw(sh).line(up, fill=170, width=int(mm(13)), joint="curve")
    sh = sh.filter(ImageFilter.GaussianBlur(mm(2.5)))
    overlay(inner, "#c9a6cc", sh)

    # iris (the offset is in image space so both eyes look the same way)
    icx, icy = E(side, cx, cz, 0, iris_off[1])
    icx += mm(iris_off[0])
    rx, ry = mm(iris[0]), mm(iris[1])
    box = [icx - rx, icy - ry, icx + rx, icy + ry]
    im = Image.new("L", img.size, 0)
    ImageDraw.Draw(im).ellipse(box, fill=255)
    gh = int(box[3] - box[1]) + 1
    g = vgrad(img.size[0], gh, [(0, iris_cols[0]), (0.42, iris_cols[1]), (1, iris_cols[2])])
    gl = Image.new("RGB", img.size, hexc(iris_cols[2]))
    gl.paste(g, (0, int(box[1])))
    inner.paste(gl, (0, 0), im)
    di = ImageDraw.Draw(inner)
    di.ellipse(box, outline=hexc(ring), width=int(mm(2.2)))
    if gloss:
        soft_ellipse(inner, icx, icy + ry * 0.52, rx * 0.62, ry * 0.28, "#ffc4e2", 210, mm(1.6))
        di = ImageDraw.Draw(inner)
    px, py = mm(pupil[0]), mm(pupil[1])
    di.ellipse([icx - px, icy - py - mm(1), icx + px, icy + py - mm(1)], fill=hexc(pupil_col))
    if gloss:
        # big highlight up-left on both eyes, small one down-right, tiny heart
        hx, hy = icx - rx * 0.42, icy - ry * 0.42
        di.ellipse([hx - mm(6.4), hy - mm(7.2), hx + mm(6.4), hy + mm(7.2)], fill=(255, 255, 255))
        hx, hy = icx + rx * 0.42, icy + ry * 0.45
        di.ellipse([hx - mm(3.0), hy - mm(3.0), hx + mm(3.0), hy + mm(3.0)], fill=(255, 255, 255))
        heart(di, icx + rx * 0.45, icy + ry * 0.02, mm(2.6), (255, 214, 236))
    else:
        hx, hy = icx - rx * 0.45, icy - ry * 0.45
        di.ellipse([hx - mm(1.5), hy - mm(1.5), hx + mm(1.5), hy + mm(1.5)], fill=(255, 255, 255))
    img.paste(inner, (0, 0), mask)

    d = ImageDraw.Draw(img)
    # upper lash
    stroke(d, up, lambda t: mm(lash * (0.45 + 0.75 * math.sin(math.pi * min(1, t * 0.72)) + 0.25 * t)), hexc(lash_col))
    # wing + little lashes
    end = up[-1]
    stroke(d, [end, e(29, 15 - lid_drop * 0.3), e(31, 19 - lid_drop * 0.3)], lambda t: mm(lash * (1.0 - 0.85 * t)), hexc(lash_col))
    k = up[int(len(up) * 0.82)]
    stroke(d, [k, (k[0] + side * mm(4.5), k[1] - mm(6))], lambda t: mm(3.2 * (1 - 0.8 * t)), hexc(lash_col))
    # lower lash, outer half only
    lows = bez(e(22.5, -1), e(21, -14), e(14, -22), e(5, -22.8))
    stroke(d, lows, lambda t: mm(2.0 * (1 - 0.6 * t)), hexc(lash_col))
    if crease:
        cr = bez(e(-13, 29 - lid_drop), e(-4, 36 - lid_drop), e(10, 36 - lid_drop), e(19, 28 - lid_drop))
        stroke(d, cr, lambda t: mm(1.5 * math.sin(math.pi * (0.15 + 0.7 * t))), hexc("#d8877f"))


def heart_pts(cx, cy, r, n=40):
    pts = []
    for i in range(n):
        t = 2 * math.pi * i / n
        x = 16 * math.sin(t) ** 3
        y = 13 * math.cos(t) - 5 * math.cos(2 * t) - 2 * math.cos(3 * t) - math.cos(4 * t)
        pts.append((cx + x / 16 * r, cy - y / 16 * r))
    return pts


def heart(d, cx, cy, r, color):
    d.polygon(heart_pts(cx, cy, r), fill=color)


def brow(img, side, pts_mm, width=2.8, color="#b0537a", cz=1.362, cx=40):
    d = ImageDraw.Draw(img)
    p = [E(side, cx, cz, a, b) for a, b in pts_mm]
    curve = bez(p[0], p[1], p[2], p[3])
    stroke(d, curve, lambda t: mm(width * (0.55 + 0.6 * math.sin(math.pi * min(1, 0.15 + t * 0.8)))), hexc(color))


def blush(img, strength=150, color="#ff7f98", rz=9.5, rx=19, z=1.327, hatch=True, x=58, hcol="#ee6682"):
    for s in (-1, 1):
        cx, cy = P(s * x, z)
        soft_ellipse(img, cx, cy, mm(rx), mm(rz), color, strength, mm(3.6))
        if hatch:
            d = ImageDraw.Draw(img)
            for k in (-1, 0, 1):
                a = P(s * x + k * 6.5 + 1.8, z + 0.0042)
                b = P(s * x + k * 6.5 - 1.8, z - 0.0042)
                stroke(d, [a, b], lambda t: mm(1.35), hexc(hcol))


def nose(img):
    d = ImageDraw.Draw(img)
    stroke(d, [P(0.5, 1.3345), P(2.4, 1.3318), P(0.8, 1.3305)], lambda t: mm(1.7), hexc("#dc8f86"))


def face_base():
    return Image.new("RGB", (FS, FS), SKIN_RGB)


def face_sweet():
    img = face_base()
    blush(img, 165)
    for s in (-1, 1):
        eye(img, s)
        brow(img, s, [(-16, 39), (-6, 45.5), (8, 46.5), (18, 41)])
    nose(img)
    # open happy cat mouth
    top = bez(P(-21, 1.3150), P(-14, 1.3070), P(-5, 1.3070), P(0, 1.3142)) + \
        bez(P(0, 1.3142), P(5, 1.3070), P(14, 1.3070), P(21, 1.3150))
    bot = bez(P(21, 1.3150), P(15, 1.2880), P(-15, 1.2880), P(-21, 1.3150))
    m = Image.new("L", img.size, 0)
    ImageDraw.Draw(m).polygon(top + bot, fill=255)
    inside = Image.new("RGB", img.size, hexc("#8f1f45"))
    soft_ellipse(inside, *P(0, 1.2925), mm(13), mm(7.5), "#ff7d96", 255, mm(0.6))
    img.paste(inside, (0, 0), m)
    d = ImageDraw.Draw(img)
    stroke(d, top, lambda t: mm(2.3), hexc("#8a2444"))
    stroke(d, bot, lambda t: mm(2.1), hexc("#a63a55"))
    soft_ellipse(img, *P(0, 1.2860), mm(7), mm(1.6), "#f3a5a0", 200, mm(1))
    return img


def face_pout():
    img = face_base()
    blush(img, 215, color="#ff6c86", rx=23, rz=12, z=1.324)
    for s in (-1, 1):
        eye(img, s, top=0.86, lid_drop=4.0, iris_off=(7.0, -3.0), iris=(15.5, 20.5),
            iris_cols=("#330a3d", "#8f2a72", "#f579b0"))
        brow(img, s, [(-18, 33), (-6, 38), (8, 45), (19, 45)], width=3.8, color="#93395f")
        # puffed-cheek line
        d = ImageDraw.Draw(img)
        arc = bez(P(s * 44, 1.3180), P(s * 51, 1.3130), P(s * 52, 1.3040), P(s * 46, 1.2985))
        stroke(d, arc, lambda t: mm(2.0 * math.sin(math.pi * (0.1 + 0.8 * t))), hexc("#d97c80"))
    nose(img)
    d = ImageDraw.Draw(img)
    # small pouting "he" mouth with a fat lower lip
    m = bez(P(-13, 1.3015), P(-8, 1.3125), P(-3, 1.3125), P(0, 1.3082)) + \
        bez(P(0, 1.3082), P(3, 1.3125), P(8, 1.3125), P(13, 1.3015))
    stroke(d, m, lambda t: mm(3.3), hexc("#8a2444"))
    soft_ellipse(img, *P(0, 1.2980), mm(8), mm(3.4), "#f0808a", 235, mm(0.8))
    d = ImageDraw.Draw(img)
    stroke(d, bez(P(-6, 1.2940), P(-2, 1.2915), P(2, 1.2915), P(6, 1.2940)), lambda t: mm(1.6), hexc("#c85e68"))
    # tear beads
    for s in (-1, 1):
        cx, cy = P(s * 61, 1.3465)
        d.ellipse([cx - mm(3.6), cy - mm(4.2), cx + mm(3.6), cy + mm(4.2)], fill=hexc("#cdeeff"), outline=hexc("#7fb8e0"), width=int(mm(0.9)))
        d.ellipse([cx - mm(2), cy - mm(2.6), cx - mm(0.2), cy - mm(0.6)], fill=(255, 255, 255))
    return img


def face_smirk():
    img = face_base()
    # shade creeping down from the fringe
    g = Image.new("L", img.size, 0)
    a = np.zeros((FS, FS), float)
    yy, xx = np.mgrid[0:FS, 0:FS]
    z = FACE_Z1 - yy / PXM
    x = xx / PXM + FACE_X0
    a = np.clip((z - 1.375) / 0.045, 0, 1) * np.clip((0.084 - np.abs(x)) / 0.025, 0, 1)
    g = Image.fromarray((a * 110).astype(np.uint8))
    overlay(img, "#8c3a6c", g)
    blush(img, 85, rx=15, rz=7, hatch=False)
    for s in (-1, 1):
        eye(img, s, top=0.62, bot=0.82, lid_drop=6.0, iris=(14.5, 19), iris_off=(-6.5, 0.0),
            iris_cols=("#2c0420", "#a80f48", "#ff5678"), pupil=(4.0, 10.5), pupil_col="#1c0012",
            lash=7.0, crease=True)
    # one brow cocked, the other low
    brow(img, 1, [(-15, 35), (-5, 47), (10, 52), (20, 43)], width=3.4, color="#7e2a50")
    brow(img, -1, [(-18, 24), (-8, 31), (8, 35), (19, 34)], width=3.6, color="#7e2a50")
    nose(img)
    # lopsided grin with fang
    top = bez(P(-22, 1.3075), P(-9, 1.3030), P(12, 1.3060), P(31, 1.3240))
    bot = bez(P(31, 1.3240), P(22, 1.2940), P(-4, 1.2900), P(-22, 1.3075))
    m = Image.new("L", img.size, 0)
    ImageDraw.Draw(m).polygon(top + bot, fill=255)
    inside = Image.new("RGB", img.size, hexc("#6d0f30"))
    di = ImageDraw.Draw(inside)
    di.polygon(top + [P(29, 1.3160), P(10, 1.2995), P(-8, 1.2980), P(-20, 1.3045)], fill=hexc("#fff8f4"))
    di.polygon([P(12, 1.3060), P(16.5, 1.2958), P(21, 1.3100)], fill=hexc("#fff8f4"))
    soft_ellipse(inside, *P(4, 1.2918), mm(12), mm(4.5), "#e0607c", 255, mm(0.6))
    img.paste(inside, (0, 0), m)
    d = ImageDraw.Draw(img)
    stroke(d, top, lambda t: mm(2.5), hexc("#701a38"))
    stroke(d, bot, lambda t: mm(2.3), hexc("#701a38"))
    stroke(d, [P(30, 1.3215), P(35.5, 1.3280)], lambda t: mm(2.2 * (1 - 0.5 * t)), hexc("#701a38"))
    return img


def face_unhinged():
    img = face_base()
    yy, xx = np.mgrid[0:FS, 0:FS]
    z = FACE_Z1 - yy / PXM
    x = xx / PXM + FACE_X0
    side = np.clip((0.088 - np.abs(x)) / 0.022, 0, 1)
    a = np.clip((z - 1.335) / 0.055, 0, 1) ** 0.8 * side
    overlay(img, "#3a0626", Image.fromarray((a * 232).astype(np.uint8)))
    # manic flush + scratchy blush
    blush(img, 200, color="#e8325a", rx=22, rz=11, z=1.327, x=61, hatch=False)
    d = ImageDraw.Draw(img)
    for s in (-1, 1):
        for k in range(6):
            bx = s * (46 + k * 6.0)
            stroke(d, [P(bx + 3, 1.3345), P(bx - 3, 1.3205)], lambda t: mm(1.3), hexc("#b4143c"))
    # gloom lines falling from the shadow
    for bx, z0, z1 in [(-6, 1.425, 1.385), (0, 1.43, 1.378), (6, 1.425, 1.388), (-69, 1.405, 1.362),
                       (-75, 1.40, 1.368), (69, 1.405, 1.362), (75, 1.40, 1.368), (-13, 1.428, 1.405), (13, 1.428, 1.405)]:
        stroke(d, [P(bx, z0), P(bx, z1)], lambda t: mm(1.8 * (1 - 0.8 * t)), hexc("#3a0626"))
    for s in (-1, 1):
        eye(img, s, top=1.08, bot=1.1, wide=1.04, iris=(10.5, 11.5), iris_off=(-s * 1.5, 0.5),
            iris_cols=("#8c0018", "#e00022", "#ff3b3b"), pupil=(2.7, 2.9), pupil_col="#090003",
            gloss=False, lash=6.2, lash_col="#22020f", sclera="#fff6f6", ring="#33000a", crease=False)
        d = ImageDraw.Draw(img)
        # spiral ring round the pinprick pupil
        icx, icy = E(s, 40, 1.362, 0, 0.5)
        icx += mm(-s * 1.5)
        d.ellipse([icx - mm(6.3), icy - mm(6.9), icx + mm(6.3), icy + mm(6.9)], outline=hexc("#5c0010"), width=int(mm(1.0)))
        for k, (a0, a1) in enumerate([(30, 70), (52, 74)]):
            stroke(d, bez(P(s * (22 + k * 5), 1.3345), P(s * (31 + k * 6), 1.3300), P(s * (44 + k * 5), 1.3305), P(s * (52 + k * 5), 1.3345)),
                   lambda t: mm(1.6 - 0.7 * k), hexc("#8b2247"))
        brow(img, s, [(-17, 31), (-6, 40), (8, 47), (21, 45)], width=2.6, color="#20010f", cz=1.366)
    nose(img)
    # huge grin
    top = bez(P(-52, 1.3290), P(-36, 1.3085), P(-16, 1.3150), P(0, 1.3150)) + \
        bez(P(0, 1.3150), P(16, 1.3150), P(36, 1.3085), P(52, 1.3290))
    bot = bez(P(52, 1.3290), P(40, 1.2760), P(-40, 1.2760), P(-52, 1.3290))
    m = Image.new("L", img.size, 0)
    ImageDraw.Draw(m).polygon(top + bot, fill=255)
    inside = Image.new("RGB", img.size, hexc("#3c0010"))
    di = ImageDraw.Draw(inside)
    soft_ellipse(inside, *P(2, 1.2945), mm(20), mm(8), "#c51f40", 255, mm(0.7))
    di = ImageDraw.Draw(inside)
    topz = [(p[0], p[1] + mm(9.0)) for p in top]
    di.polygon(top + topz[::-1], fill=hexc("#fffdf5"))
    botz = [(p[0], p[1] - mm(7.0)) for p in bot]
    di.polygon(bot + botz[::-1], fill=hexc("#f8ecdf"))
    for k in range(-5, 6):
        bx = k * 8.6
        di.line([P(bx, 1.325), P(bx + 0.6, 1.3000)], fill=hexc("#7b2a3c"), width=int(mm(1.1)))
        di.line([P(bx + 4.2, 1.2975), P(bx + 4.0, 1.2780)], fill=hexc("#7b2a3c"), width=int(mm(1.0)))
    for s in (-1, 1):
        di.polygon([P(s * 22, 1.3120), P(s * 28.5, 1.2975), P(s * 34, 1.3120)], fill=hexc("#fffdf5"))
    img.paste(inside, (0, 0), m)
    d = ImageDraw.Draw(img)
    stroke(d, top, lambda t: mm(2.8), hexc("#3c0014"))
    stroke(d, bot, lambda t: mm(2.8), hexc("#3c0014"))
    for s in (-1, 1):
        stroke(d, [P(s * 48, 1.3345), P(s * 55, 1.3260), P(s * 56, 1.3195)], lambda t: mm(1.9), hexc("#3c0014"))
    return face_gore(img)


def face_gore(img):
    """a = x metres (+ her left), b = height; keeps the eyes and grin readable"""
    k = 4
    g = Gore(img, lambda a, b: ((a - FACE_X0) * PXM, (FACE_Z1 - b) * PXM), lambda b: PXM, PXM, k, 46)
    # her right cheek: hit, spray, two runs to the jaw
    g.pool(-0.064, 1.322, 0.0095)
    g.spray(-0.064, 1.322, 0.0105, 22, 2.7)
    g.drip(-0.066, 1.317, 0.026, 0.0046)
    g.drip(-0.058, 1.318, 0.015, 0.0034)
    g.streak((-0.052, 1.332), (-0.084, 1.352), 0.0050, 0.0014)
    # down the left side of the face from the hairline, outside the eye
    g.pool(0.064, 1.424, 0.0090)
    g.drip(0.069, 1.422, 0.072, 0.0055, 0.25)
    g.drip(0.060, 1.420, 0.020, 0.0040)
    g.spray(0.062, 1.424, 0.0095, 14, 2.5)
    # forehead and nose bridge
    g.pool(-0.034, 1.420, 0.0075)
    g.drip(-0.036, 1.418, 0.022, 0.0040)
    g.mist(0.004, 1.352, 0.014, 14, 0.0010)
    g.mist(-0.050, 1.318, 0.030, 24, 0.0011)
    g.mist(0.052, 1.322, 0.024, 18, 0.0011)
    # from the corners of the grin
    g.drip(0.035, 1.297, 0.015, 0.0042)
    g.drip(-0.020, 1.291, 0.010, 0.0034)
    return g.render(halo=0.10, seed=10)


# --------------------------------------------------------------------------------------- materials
def region_size(name):
    x0, y0, x1, y1 = REGIONS[name]
    return x1 - x0, y1 - y0


def flat(name, color, noise_amt=0, seed=2):
    w, h = region_size(name)
    img = Image.new("RGB", (w, h), hexc(color) if isinstance(color, str) else color)
    return noise(img, noise_amt, 12, seed) if noise_amt else img


def hair():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#f290b8"), (0.30, "#f9a9ca"), (0.62, "#f7a0c4"), (1.0, "#d96aa8")])
    d = ImageDraw.Draw(img, "RGBA")
    r = random.Random(3)
    for _ in range(420):
        x = r.uniform(0, w)
        y0 = r.uniform(-200, h)
        L = r.uniform(140, 520)
        col = r.choice([(255, 224, 238, 80), (214, 92, 150, 75), (255, 196, 222, 95), (196, 76, 138, 55)])
        d.line([(x, y0), (x + r.uniform(-14, 14), y0 + L)], fill=col, width=r.randint(2, 6))
    # angel-ring highlight
    ring = Image.new("L", (w, h), 0)
    dr = ImageDraw.Draw(ring)
    base = 0.24 * h
    x = 0
    while x < w:
        bw = r.uniform(14, 34)
        yy = base + 16 * math.sin(x / w * math.pi * 14) + r.uniform(-10, 10)
        dr.polygon([(x, yy), (x + bw * 0.5, yy - r.uniform(26, 50)), (x + bw, yy), (x + bw * 0.5, yy + r.uniform(30, 70))], fill=235)
        x += bw * 0.8
    overlay(img, "#ffe6f1", ring.filter(ImageFilter.GaussianBlur(3)))
    return img


def skirt():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#d9557f"), (0.35, "#ec729a"), (1.0, "#f48fb0")])
    a = np.asarray(img, float)
    n = 24
    u = (np.arange(w) + 0.5) / w
    ph = (u * n) % 1.0
    shade = np.where(ph < 0.75, 0.86 + 0.22 * (ph / 0.75), 1.08 - 0.22 * ((ph - 0.75) / 0.25))
    a = a * shade[None, :, None]
    img = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))
    d = ImageDraw.Draw(img)
    # ribbon stripes above the hem (v measured from hem = bottom of the image)
    d.rectangle([0, h - 150, w, h - 120], fill=hexc("#fff0f5"))
    d.rectangle([0, h - 100, w, h - 88], fill=hexc("#fff0f5"))
    d.rectangle([0, h - 30, w, h], fill=hexc("#c8456f"))
    for i in range(n):
        cx = (i + 0.4) / n * w
        heart(d, cx, h - 195, 13, hexc("#fff0f5"))
    return img


def knit(w, h, base, dark, light, step=22):
    img = Image.new("RGB", (w, h), hexc(base))
    d = ImageDraw.Draw(img)
    for gy in range(-1, h // step + 2):
        for gx in range(0, w // step + 1):
            x, y = gx * step, gy * step
            d.line([(x + 3, y + 3), (x + step / 2, y + step - 4)], fill=hexc(dark), width=4)
            d.line([(x + step - 3, y + 3), (x + step / 2, y + step - 4)], fill=hexc(light), width=4)
    return img.filter(ImageFilter.GaussianBlur(1.2))


def cardigan():
    w, h = 1024, 1024
    img = knit(w, h, "#c9b2f2", "#b398e4", "#dccbfb")
    d = ImageDraw.Draw(img)
    r = random.Random(5)
    for gy in range(6):
        for gx in range(12):
            heart(d, (gx + 0.5 * (gy % 2)) * w / 12 + 30, gy * h / 6 + 80, 11, hexc("#fbe4f2"))
    return img


def ribbed(w, h, base, dark, n):
    a = np.zeros((h, w, 3), float)
    u = np.arange(w) / w * n
    s = (0.5 + 0.5 * np.cos(u * 2 * math.pi))
    a[:] = np.array(hexc(dark), float)[None, None, :] + (np.array(hexc(base), float) - hexc(dark))[None, None, :] * s[None, :, None]
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def sleeve():
    w, h = 512, 1024
    img = knit(w, h, "#c9b2f2", "#b398e4", "#dccbfb", 30)
    # cuff = bottom 14 %
    cuff = ribbed(w, int(h * 0.14), "#e2d3ff", "#a98ddd", 22)
    img.paste(cuff, (0, h - cuff.size[1]))
    d = ImageDraw.Draw(img)
    d.rectangle([0, h - cuff.size[1] - 14, w, h - cuff.size[1]], fill=hexc("#fbe4f2"))
    return img


def slip():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#f6e3e0"), (0.4, "#fdf1ec"), (1.0, "#fff6f1")])
    a = np.asarray(img, float)
    u = np.arange(w) / w
    fold = 1.0 - 0.055 * np.clip(np.sin(u * 2 * math.pi * 13), 0, 1) ** 2
    ys = np.linspace(0, 1, h)
    a = a * (1 - (1 - fold)[None, :, None] * ys[:, None, None])
    img = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))
    d = ImageDraw.Draw(img)
    # lace hem (bottom)
    d.rectangle([0, h - 110, w, h], fill=hexc("#fffaf8"))
    d.line([(0, h - 110), (w, h - 110)], fill=hexc("#f3a6bd"), width=10)
    for i in range(64):
        x = (i + 0.5) * w / 64
        d.ellipse([x - 7, h - 80, x + 7, h - 66], fill=hexc("#e4c4c6"))
        d.ellipse([x - 4, h - 52, x + 4, h - 44], fill=hexc("#e4c4c6"))
        d.arc([x - 9, h - 40, x + 9, h - 8], 0, 180, fill=hexc("#dcb6bb"), width=4)
    d.line([(0, 20), (w, 20)], fill=hexc("#eccfcf"), width=6)
    return img


def bodice():
    w, h = 1024, 1024
    img = Image.new("RGB", (w, h), hexc("#fbede9"))
    u = (np.arange(w) + 0.5) / w
    th = (u - 0.5) * 2 * math.pi
    zs = BODY_Z1 - (np.arange(h) + 0.5) / h * (BODY_Z1 - BODY_Z0)
    a = np.asarray(img, float).copy()
    # gentle side shading + waist shading
    sh = 1.0 - 0.07 * np.abs(np.sin(th)) ** 3
    wa = 1.0 - 0.05 * np.exp(-((zs - 0.985) / 0.03) ** 2)
    a = a * sh[None, :, None] * wa[:, None, None]
    neck = np.array([neckline_z(t) for t in th])
    skin = zs[:, None] > neck[None, :]
    a[skin] = SKIN_RGB
    trim = (~skin) & (zs[:, None] > neck[None, :] - 0.011)
    a[trim] = hexc("#f2a3bd")
    img = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))
    d = ImageDraw.Draw(img)

    def px(theta_deg, z):
        return ((math.radians(theta_deg) / (2 * math.pi) + 0.5) * w, (BODY_Z1 - z) / (BODY_Z1 - BODY_Z0) * h)

    for s in (-1, 1):
        d.line([px(s * 30, 1.17), px(s * 27, 1.09), px(s * 22, 0.99), px(s * 28, 0.80)], fill=hexc("#e8cbcc"), width=5)
    d.line([px(0, 1.14), px(0, 0.99)], fill=hexc("#ecd2d3"), width=4)
    for z in (1.125, 1.075, 1.025):
        x, y = px(0, z)
        d.ellipse([x - 9, y - 9, x + 9, y + 9], fill=hexc("#f7b9cc"), outline=hexc("#d98ba4"), width=3)
    d.rectangle([0, px(0, 0.992)[1], w, px(0, 0.968)[1]], fill=hexc("#f2a3bd"))
    return img


def apron():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#fff2f6"), (0.3, "#ffffff"), (1.0, "#fbf0f5")])
    d = ImageDraw.Draw(img)
    for i in range(0, w, 34):
        d.line([(i, h - 62), (i + 18, h - 62)], fill=hexc("#f39ab8"), width=7)
    for x in (44, w - 44):
        for j in range(0, h, 34):
            d.line([(x, j), (x, j + 18)], fill=hexc("#f39ab8"), width=7)
    a = np.asarray(img, float)
    u = np.arange(w) / w
    a = a * (1.0 - 0.04 * np.clip(np.sin(u * 2 * math.pi * 7), 0, 1))[None, :, None]
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def leg():
    w, h = 512, 1024
    img = Image.new("RGB", (w, h), SKIN_RGB)
    d = ImageDraw.Draw(img)

    def y(z):
        return (LEG_Z1 - z) / LEG_Z1 * h

    sock = ribbed(w, int(h - y(SOCK_TOP)), "#fffafc", "#ecdde6", 36)
    img.paste(sock, (0, int(y(SOCK_TOP))))
    d = ImageDraw.Draw(img)
    d.rectangle([0, y(SOCK_TOP), w, y(SOCK_TOP - 0.014)], fill=hexc("#f083a8"))
    d.rectangle([0, y(SOCK_TOP - 0.022), w, y(SOCK_TOP - 0.030)], fill=hexc("#f083a8"))
    return img


def ribbon():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#ff7aa5"), (0.45, "#ec3f74"), (1.0, "#c9245c")])
    soft_ellipse(img, w * 0.32, h * 0.32, w * 0.16, h * 0.10, "#ffc1d6", 200, 34)
    soft_ellipse(img, w * 0.7, h * 0.45, w * 0.10, h * 0.20, "#ff86ae", 200, 40)
    d = ImageDraw.Draw(img)
    for yy in (h * 0.07, h * 0.93):
        d.line([(0, yy), (w, yy)], fill=hexc("#ffe3ec"), width=26)
    return img


def heart_tex():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#ff6f96"), (0.6, "#ef3a68"), (1.0, "#d92658")])
    soft_ellipse(img, w * 0.30, h * 0.30, w * 0.09, h * 0.07, "#ffffff", 235, 14)
    soft_ellipse(img, w * 0.23, h * 0.43, w * 0.03, h * 0.03, "#ffffff", 210, 8)
    return img


def blood():
    w, h = 1024, 1024
    img = Image.new("RGB", (w, h), hexc("#8a0710"))
    img = noise(img, 90, 60, 11)
    img = noise(img, 40, 14, 12)
    r = random.Random(9)
    for _ in range(90):
        soft_ellipse(img, r.uniform(0, w), r.uniform(0, h), r.uniform(10, 60), r.uniform(10, 60),
                     r.choice(["#4c0006", "#5e0009", "#b3111b"]), 170, 8)
    d = ImageDraw.Draw(img)
    for _ in range(70):
        x, y = r.uniform(0, w), r.uniform(0, h)
        rr = r.uniform(2, 7)
        d.ellipse([x, y, x + rr * 1.8, y + rr], fill=hexc("#e4555c"))
    return img


def blade():
    w, h = 2048, 1024   # u along the blade, v: top row = edge (v=1), bottom = spine
    img = vgrad(w, h, [(0, "#f4f8ff"), (0.14, "#eef2f8"), (0.17, "#98a2b0"), (0.42, "#d9dfe8"),
                       (0.62, "#aab3c0"), (1.0, "#868f9d")])
    d = ImageDraw.Draw(img, "RGBA")
    r = random.Random(21)
    for _ in range(260):
        x, y = r.uniform(0, w), r.uniform(h * 0.18, h)
        d.line([(x, y), (x + r.uniform(60, 300), y)], fill=(255, 255, 255, r.randint(20, 70)), width=2)
    d.polygon([(w * 0.15, h), (w * 0.33, 0), (w * 0.40, 0), (w * 0.22, h)], fill=(255, 255, 255, 60))

    # a = metres along the blade, b = metres from the spine toward the edge
    k = 4
    lo, hi = -0.056, 0.205
    sx, sy = 500 * k / 1.49, 244 * k / (hi - lo)
    g = Gore(img, lambda a, b: ((6 + (a - 0.115) / 1.49 * 500) * k, (250 - (b - lo) / (hi - lo) * 244) * k),
             lambda b: sx, sy, k, 47)
    # pooled along the cutting edge and over the tip
    a = 0.16
    while a < 1.6:
        edge = 0.19 if a < 1.0 else 0.19 - (a - 1.0) * 0.30
        g.pool(a, edge + r.uniform(-0.008, 0.012), r.uniform(0.016, 0.034))
        a += r.uniform(0.035, 0.075)
    for a, b, rad in ((1.48, 0.02, 0.060), (1.36, 0.06, 0.045), (1.58, -0.01, 0.040)):
        g.pool(a, b, rad)
        g.spray(a, b, rad, 24, 2.6)
    for a, b, rad in ((0.34, 0.040, 0.038), (0.68, 0.085, 0.048), (0.98, 0.010, 0.032)):
        g.pool(a, b, rad)
        g.spray(a, b, rad, 26, 2.7)
    # splash clusters: a fat hit, droplets thrown off it, a broken chain of flecks from the swing, short sags
    for a0, b0, rad in ((0.32, 0.045, 0.050), (0.74, 0.085, 0.056), (1.08, 0.000, 0.040)):
        g.pool(a0, b0, rad, 11)
        g.pool(a0 + rad * 0.9, b0 + rad * 0.35, rad * 0.55)
        g.spray(a0, b0, rad, 40, 3.2)
        d = 1.5
        for i in range(7):
            q = rad * 0.36 * (1.0 - i / 9) * r.uniform(0.7, 1.2)
            g.pool(a0 + rad * d * 1.5, b0 - rad * d * 0.28 + r.uniform(-0.008, 0.008), q, 6)
            d += r.uniform(0.45, 0.75)
        for dx, L in ((-0.35, 0.050), (0.30, 0.032)):
            n = 24
            for i in range(n + 1):
                f = i / n
                g.pool(a0 + dx * rad, b0 + rad * 0.5 + L * f, 0.010 * (1.0 - 0.45 * f), 4)
            g.pool(a0 + dx * rad, b0 + rad * 0.5 + L, 0.0125, 5)
    g.mist(0.7, 0.07, 0.55, 150, 0.0035)
    return g.render(halo=0.10, seed=4).resize((w, h), Image.LANCZOS)


def handle():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#4a2c30"), (0.5, "#2a1519"), (1.0, "#160a0d")])
    d = ImageDraw.Draw(img)
    for x in (w * 0.28, w * 0.52, w * 0.76):
        for y in (h * 0.25, h * 0.75):
            d.ellipse([x - 40, y - 60, x + 40, y + 60], fill=hexc("#c9ced8"), outline=hexc("#6b717d"), width=8)
    soft_ellipse(img, w * 0.3, h * 0.6, w * 0.28, h * 0.14, "#8c0610", 230, 14)
    return img


def shoe():
    w, h = 1024, 1024
    img = vgrad(w, h, [(0, "#d23a69"), (0.5, "#b0264f"), (1.0, "#7e1638")])
    soft_ellipse(img, w * 0.50, h * 0.22, w * 0.07, h * 0.09, "#ffb6cc", 240, 20)
    soft_ellipse(img, w * 0.34, h * 0.40, w * 0.03, h * 0.05, "#ff8fb0", 220, 16)
    return img


def lace():
    w, h = 1024, 1024
    img = Image.new("RGB", (w, h), hexc("#fffafc"))
    d = ImageDraw.Draw(img)
    for gy in range(5):
        for gx in range(12):
            x = (gx + 0.5 * (gy % 2)) * w / 12
            y = (gy + 0.5) * h / 5
            d.ellipse([x - 16, y - 16, x + 16, y + 16], fill=hexc("#f4d3df"))
    return img


def fit(img, name):
    w, h = region_size(name)
    return img.resize((w, h), Image.LANCZOS)


def main():
    atlas = Image.new("RGB", (SIZE_W, SIZE_H), hexc("#e8a0bc"))

    def put(name, img):
        x0, y0, _, _ = REGIONS[name]
        atlas.paste(fit(img, name), (x0, y0))

    put("face_sweet", face_sweet())
    put("face_pout", face_pout())
    put("face_smirk", face_smirk())
    put("face_unhinged", face_unhinged())
    put("hair", hair())
    put("skirt", skirt())
    put("cardigan", cardigan())
    put("blade", blade())
    put("handle", handle())
    put("steel", vgrad(256, 256, [(0, "#eef1f7"), (0.5, "#8f97a5"), (1.0, "#c9cfda")]))
    put("slip", slip())
    put("bodice", bodice())
    put("apron", apron())
    put("leg", leg())
    put("sleeve", sleeve())
    put("skin", flat("skin", SKIN_RGB))
    put("white", vgrad(256, 256, [(0, "#ffffff"), (1.0, "#f6e9f0")]))
    put("ribbon", ribbon())
    put("heart", heart_tex())
    put("blood", blood())
    put("shoe", shoe())
    put("waist", ribbed(256, 256, "#e46890", "#c84a76", 18))
    put("sole", flat("sole", "#4a1a2a", 14))
    put("pearl", vgrad(256, 256, [(0, "#ffffff"), (0.55, "#ffe1ee"), (1.0, "#e9a9c4")]))
    put("tie", vgrad(256, 256, [(0, "#f15b8b"), (1.0, "#b7245a")]))
    put("lace", lace())
    put("trim", ribbed(256, 256, "#e6d9ff", "#a98ddd", 40))
    put("blush", flat("blush", "#ff9fb4"))
    put("bodice_bl1", bodice_light())
    put("bodice_bl2", bodice_heavy())
    put("slip_bl", slip_heavy())
    put("hair_bl", hair_gore())
    put("arm_bl", arm_gore())

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    atlas.save(OUT, optimize=True)
    print("wrote", os.path.abspath(OUT), atlas.size)


if __name__ == "__main__":
    main()
