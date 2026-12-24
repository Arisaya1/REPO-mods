"""Tiny mesh toolkit for the Yumi build (runs inside Blender).

Authoring space: Blender Z-up, she faces -Y, +X = HER left, metres. Triangles are CCW seen from outside.
"""
import math
import random

from mathutils import Matrix, Vector

from atlas_layout import REGIONS, SIZE_H, SIZE_W

PAD = 6.0


def uv(region, u, v):
    """u left->right, v bottom->top inside an atlas region -> OBJ uv"""
    x0, y0, x1, y1 = REGIONS[region]
    u = min(1.0, max(0.0, u))
    v = min(1.0, max(0.0, v))
    px = x0 + PAD + u * (x1 - x0 - 2 * PAD)
    py = y1 - PAD - v * (y1 - y0 - 2 * PAD)
    return (px / SIZE_W, 1.0 - py / SIZE_H)


class Mesh:
    """s = per-vertex skin tag for the skinned export (see skin.py): None = the part's default rule,
    a str = a named rule, a dict = explicit {bone: weight}."""

    def __init__(self):
        self.v, self.n, self.t, self.f, self.s = [], [], [], [], []

    def add(self, other):
        off = len(self.v)
        self.v += other.v
        self.n += other.n
        self.t += other.t
        self.s += other.s
        self.f += [(a + off, b + off, c + off) for a, b, c in other.f]
        return self

    def tris(self):
        return len(self.f)

    def skin(self, spec):
        self.s = [spec] * len(self.v)
        return self


def _key(p):
    return (round(p[0], 5), round(p[1], 5), round(p[2], 5))


def smooth_normals(m):
    acc = {}
    for a, b, c in m.f:
        fn = (m.v[b] - m.v[a]).cross(m.v[c] - m.v[a])
        for i in (a, b, c):
            k = _key(m.v[i])
            acc[k] = acc.get(k, Vector()) + fn
    m.n = []
    for p in m.v:
        n = acc.get(_key(p), Vector((0, 0, 1)))
        m.n.append(n.normalized() if n.length > 1e-12 else Vector((0, 0, 1)))


def grid(pts, uvf, inside=None, flip=False, outward=None):
    """pts[row][col] -> mesh. inside(row, col) gives a point behind the surface (used to orient outward);
    outward(p) gives a desired normal direction instead. uvf(row, col) -> (u, v) atlas uv."""
    m = Mesh()
    rows, cols = len(pts), len(pts[0])
    for r in range(rows):
        for c in range(cols):
            m.v.append(Vector(pts[r][c]))
            m.t.append(uvf(r, c))
    m.s = [None] * len(m.v)
    where = []
    for r in range(rows - 1):
        for c in range(cols - 1):
            a, b = r * cols + c, r * cols + c + 1
            d, e = a + cols, b + cols
            for tri in ((a, b, e), (a, e, d)):
                p0, p1, p2 = (m.v[i] for i in tri)
                if (p1 - p0).cross(p2 - p0).length < 1e-10:
                    continue
                m.f.append(tri)
                where.append((r, c))
    if inside is not None or outward is not None:
        s = 0.0
        for tri, (r, c) in zip(m.f, where):
            p0, p1, p2 = (m.v[i] for i in tri)
            fn = (p1 - p0).cross(p2 - p0)
            ctr = (p0 + p1 + p2) / 3
            ref = Vector(outward(ctr)) if outward is not None else ctr - Vector(inside(r, c))
            if ref.length > 1e-9:
                s += fn.length * (1 if fn.dot(ref) > 0 else -1)
        if s < 0:
            flip = not flip
    if flip:
        m.f = [(a, c, b) for a, b, c in m.f]
    smooth_normals(m)
    return m


def backface(m, thickness):
    """inner copy of a surface, pushed against its normals, facing the other way"""
    o = Mesh()
    o.v = [p - n * thickness for p, n in zip(m.v, m.n)]
    o.n = [-n for n in m.n]
    o.t = list(m.t)
    o.s = list(m.s)
    o.f = [(a, c, b) for a, b, c in m.f]
    return o


def two_sided(m, thickness=0.0015):
    out = Mesh().add(m)
    out.add(backface(m, thickness))
    return out


def catmull(ctrl, n):
    """n points along a Catmull-Rom spline through ctrl"""
    P = [Vector(p) for p in ctrl]
    P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]
    segs = len(P) - 3
    out = []
    for i in range(n):
        x = i / (n - 1) * segs
        k = min(int(x), segs - 1)
        t = x - k
        p0, p1, p2, p3 = P[k:k + 4]
        out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t +
                          (-p0 + 3 * p1 - 3 * p2 + p3) * t * t * t))
    return out


def tube(path, ra, rb, sides, region, *, hint=(0, -1, 0), uspan=(0.0, 1.0), vspan=(1.0, 0.0), sidev=None, cap=True):
    """elliptical tube. ra = radius along the 'side' axis, rb = along the 'hint' axis (lists or floats).
    v runs vspan[0] at the path start to vspan[1] at the end."""
    path = [Vector(p) for p in path]
    n = len(path)
    ra = ra if isinstance(ra, (list, tuple)) else [ra] * n
    rb = rb if isinstance(rb, (list, tuple)) else [rb] * n
    tang = []
    for i in range(n):
        t = path[min(n - 1, i + 1)] - path[max(0, i - 1)]
        tang.append(t.normalized())
    nrm = []
    h = Vector(hint)
    prev = None
    for i in range(n):
        base = h if prev is None else prev
        if callable(sidev):
            base = Vector(sidev(i / (n - 1), path[i]))
        v = base - tang[i] * base.dot(tang[i])
        if v.length < 1e-6:
            v = Vector((1, 0, 0)) - tang[i] * tang[i].x
        v.normalize()
        nrm.append(v)
        prev = v
    rows = []
    centers = []
    params = []

    def ring(c, t, nv, a, b):
        s = t.cross(nv).normalized()
        return [c + s * (math.cos(2 * math.pi * k / sides) * a) + nv * (math.sin(2 * math.pi * k / sides) * b)
                for k in range(sides + 1)]

    if cap:
        rows.append([path[0] - tang[0] * min(ra[0], rb[0]) * 0.6] * (sides + 1))
        centers.append(path[0]); params.append(0.0)
    for i in range(n):
        rows.append(ring(path[i], tang[i], nrm[i], ra[i], rb[i]))
        centers.append(path[i]); params.append(i / (n - 1))
    if cap:
        rows.append([path[-1] + tang[-1] * min(ra[-1], rb[-1]) * 0.8] * (sides + 1))
        centers.append(path[-1]); params.append(1.0)

    def uvf(r, c):
        u = uspan[0] + (uspan[1] - uspan[0]) * c / sides
        v = vspan[0] + (vspan[1] - vspan[0]) * params[r]
        return uv(region, u, v)

    return grid(rows, uvf, inside=lambda r, c: (centers[r] + centers[r + 1]) / 2)


def ellipsoid(center, radii, region, *, seg=12, rings=8, rot=None, uvc=(0.5, 0.5), uvs=(1.0, 1.0)):
    c = Vector(center)
    rot = rot or Matrix.Identity(3)
    pts = []
    for r in range(rings + 1):
        phi = -math.pi / 2 + math.pi * r / rings
        row = []
        for k in range(seg + 1):
            th = -math.pi + 2 * math.pi * k / seg
            p = Vector((radii[0] * math.cos(phi) * math.sin(th), -radii[1] * math.cos(phi) * math.cos(th), radii[2] * math.sin(phi)))
            row.append(c + rot @ p)
        pts.append(row)

    def uvf(r, k):
        return uv(region, uvc[0] + (k / seg - 0.5) * uvs[0], uvc[1] + (r / rings - 0.5) * uvs[1])

    return grid(pts, uvf, inside=lambda r, k: c)


def frame_from(forward, up=(0, 0, 1)):
    """rotation whose local x/y/z = (right, forward-ish, up)"""
    y = Vector(forward).normalized()
    z = Vector(up)
    z = (z - y * z.dot(y)).normalized()
    x = y.cross(z).normalized()
    return Matrix((x, y, z)).transposed()


def interp(table, z):
    """smooth (monotone cubic) interpolation of rows (z, a, b, ...) sorted by z"""
    n = len(table)
    if z <= table[0][0]:
        return list(table[0][1:])
    if z >= table[-1][0]:
        return list(table[-1][1:])
    i = 0
    while table[i + 1][0] < z:
        i += 1
    z0, z1 = table[i][0], table[i + 1][0]
    h = z1 - z0
    t = (z - z0) / h
    out = []
    for k in range(1, len(table[0])):
        def slope(j):
            if j <= 0:
                return (table[1][k] - table[0][k]) / (table[1][0] - table[0][0])
            if j >= n - 1:
                return (table[-1][k] - table[-2][k]) / (table[-1][0] - table[-2][0])
            d0 = (table[j][k] - table[j - 1][k]) / (table[j][0] - table[j - 1][0])
            d1 = (table[j + 1][k] - table[j][k]) / (table[j + 1][0] - table[j][0])
            if d0 * d1 <= 0:
                return 0.0
            return 2 * d0 * d1 / (d0 + d1)
        p0, p1 = table[i][k], table[i + 1][k]
        m0, m1 = slope(i) * h, slope(i + 1) * h
        t2, t3 = t * t, t * t * t
        out.append((2 * t3 - 3 * t2 + 1) * p0 + (t3 - 2 * t2 + t) * m0 + (-2 * t3 + 3 * t2) * p1 + (t3 - t2) * m1)
    return out


def superxy(theta, a, df, db, cy=0.0, n=2.2):
    """superellipse cross-section: theta 0 = front (-y), +90deg = her left (+x)"""
    s, c = math.sin(theta), math.cos(theta)
    e = 2.0 / n
    x = a * math.copysign(abs(s) ** e, s)
    d = df if c >= 0 else db
    y = cy - d * math.copysign(abs(c) ** e, c)
    return x, y


def seeded(n):
    return random.Random(n)
