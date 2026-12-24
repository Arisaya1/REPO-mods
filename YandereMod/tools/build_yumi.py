"""Build Yumi and export assets/model/yumi.obj + yumi_rig.json.

blender.exe -b --factory-startup --python tools/build_yumi.py

Export convention matches RepoModKit ObjLoader/RigModel exactly:
  * OBJ is Y-up; the loader mirrors X (Unity x = -obj x) and keeps the winding.
    Unity fronts need cross(b-a, c-a) outward, so faces are written CLOCKWISE seen from outside in the
    OBJ file (REVERSE_WINDING). vn stay outward (the loader mirrors them with the positions).
  * rig pivots are in Unity space (already mirrored).
  * blender (x, y, z) -> obj (x, z, -y) -> unity (-x, z, -y): her right hand ends up at Unity +X.
"""
import json
import math
import os
import random
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

from atlas_layout import *  # noqa: F401,F403
from geo import *  # noqa: F401,F403

OUT = os.path.join(HERE, "..", "assets", "model")
REVERSE_WINDING = True

PARTS = {}          # name -> Mesh
ORDER = []          # (name, parent, pivot in blender space)


def part(name, parent, pivot):
    m = Mesh()
    PARTS[name] = m
    ORDER.append((name, parent, Vector(pivot)))
    return m


def rad(d):
    return math.radians(d)


def lerp(a, b, t):
    return a + (b - a) * t


def pl(table, x):
    """piecewise linear"""
    if x <= table[0][0]:
        return table[0][1]
    for (x0, y0), (x1, y1) in zip(table, table[1:]):
        if x <= x1:
            return lerp(y0, y1, (x - x0) / (x1 - x0))
    return table[-1][1]


# ============================================================================================ head
# z, half width, front y, back y
HEAD = [
    (1.2715, 0.006, -0.066, -0.048), (1.2755, 0.017, -0.073, -0.034), (1.283, 0.031, -0.079, -0.014),
    (1.296, 0.050, -0.084, 0.022), (1.315, 0.069, -0.089, 0.055), (1.340, 0.083, -0.092, 0.078),
    (1.365, 0.090, -0.093, 0.090), (1.390, 0.092, -0.094, 0.096), (1.420, 0.092, -0.094, 0.099),
    (1.450, 0.087, -0.089, 0.095), (1.474, 0.075, -0.076, 0.083), (1.490, 0.060, -0.060, 0.066),
    (1.500, 0.042, -0.043, 0.049), (1.506, 0.022, -0.023, 0.030),
]
HEAD_TOP = 1.5085
NF, NB = 2.35, 2.05


def nose_bump(x, z):
    return 0.0065 * math.exp(-((x / 0.0065) ** 2 + ((z - 1.3325) / 0.0075) ** 2))


def head_dims(z):
    w, yf, yb = interp(HEAD, z)
    return w, (yf + yb) / 2, (yb - yf) / 2


def head_point(theta, z):
    if z >= HEAD_TOP - 1e-6:
        return Vector((0, 0.003, HEAD_TOP))
    w, cy, d = head_dims(z)
    n = NB + (NF - NB) * max(0.0, math.cos(theta))
    x, y = superxy(theta, w, d, d, cy, n)
    if math.cos(theta) > 0:
        y -= nose_bump(x, z)
    return Vector((x, y, z))


def head_normal(theta, z):
    if z >= HEAD_TOP - 0.002:
        return Vector((0, 0, 1))
    e = 1e-3
    dt = head_point(theta + e, z) - head_point(theta - e, z)
    dz = head_point(theta, min(HEAD_TOP, z + e)) - head_point(theta, max(HEAD[0][0], z - e))
    n = dt.cross(dz)
    w, cy, d = head_dims(z)
    ref = head_point(theta, z) - Vector((0, cy, 1.38))
    if n.length < 1e-12:
        return ref.normalized()
    n.normalize()
    if n.dot(ref) < 0:
        n = -n
    return n


def head_front_y(x, z):
    w, cy, d = head_dims(z)
    k = min(0.999, abs(x) / w)
    return cy - d * (1 - k ** NF) ** (1 / NF) - nose_bump(x, z)


def face_surface(x, z, off):
    e = 5e-4
    y = head_front_y(x, z)
    w = head_dims(z)[0]
    xa, xb = max(-w * 0.99, x - e), min(w * 0.99, x + e)
    dfdx = (head_front_y(xb, z) - head_front_y(xa, z)) / (xb - xa)
    dfdz = (head_front_y(x, z + e) - head_front_y(x, z - e)) / (2 * e)
    n = Vector((dfdx, -1, dfdz)).normalized()
    return Vector((x, y, z)) + n * off, n


def build_head_skin(m):
    zs = [1.2715, 1.276, 1.284, 1.296, 1.310, 1.324, 1.333, 1.342, 1.357, 1.375, 1.395, 1.418, 1.442,
          1.465, 1.484, 1.498, 1.505, HEAD_TOP]
    seg = 28
    pts = [[head_point(-math.pi + 2 * math.pi * k / seg, z) for k in range(seg + 1)] for z in zs]
    pts.insert(0, [Vector((0, -0.057, 1.2708))] * (seg + 1))
    g = grid(pts, lambda r, c: uv("skin", 0.5, 0.5), inside=lambda r, c: (0, head_dims(min(zs[min(r, len(zs) - 1)], 1.50))[1], 1.37))
    # analytic normals so the face decal shades identically
    zz = [zs[0]] + zs
    g.n = []
    for r in range(len(pts)):
        for c in range(seg + 1):
            if r == 0:
                g.n.append(Vector((0, -0.2, -1)).normalized())
            else:
                g.n.append(head_normal(-math.pi + 2 * math.pi * c / seg, zz[r]))
    m.add(g)


def face_uv(x, z, region):
    return uv(region, (x - FACE_X0) / (FACE_X1 - FACE_X0), (z - FACE_Z0) / (FACE_Z1 - FACE_Z0))


def face_patch(region, off=0.0015):
    cols, rows = 16, 15
    zs = [1.279 + (1.464 - 1.279) * (r / rows) for r in range(rows + 1)]
    zs = [1.279, 1.2835, 1.289] + [z for z in zs if z > 1.293]
    pts, norms, uvs = [], [], []
    for z in zs:
        w = head_dims(z)[0]
        row, nr, ur = [], [], []
        for c in range(cols + 1):
            s = -1 + 2 * c / cols
            s = math.sin(s * math.pi / 2) * 0.45 + s * 0.55
            x = s * w * 0.93
            p, n = face_surface(x, z, off)
            row.append(p)
            nr.append(n)
            ur.append(face_uv(x, z, region))
        pts.append(row)
        norms.append(nr)
        uvs.append(ur)
    g = grid(pts, lambda r, c: uvs[r][c], outward=lambda p: (0, -1, 0))
    g.n = [n for row in norms for n in row]
    return g


# ============================================================================================ hair
HAIRLINE = [(0, 1.450), (30, 1.447), (50, 1.437), (68, 1.400), (82, 1.352), (100, 1.322), (130, 1.298), (180, 1.292)]


def cap_offset(z):
    return 0.0125 + 0.0065 * min(1.0, max(0.0, (z - 1.40) / 0.1))


def hair_surf(theta, z, extra=0.0):
    off = cap_offset(z) + extra
    return head_point(theta, z) + head_normal(theta, z) * off


def build_hair_cap(m):
    seg, rows = 32, 8
    pts, vs = [], []
    for r in range(-1, rows + 1):
        row, vr = [], []
        for k in range(seg + 1):
            th = -math.pi + 2 * math.pi * k / seg
            z0 = pl(HAIRLINE, abs(math.degrees(th)))
            if r < 0:
                row.append(head_point(th, z0 + 0.004) + head_normal(th, z0) * 0.0012)
                vr.append(0.55)
                continue
            t = r / rows
            t = 1 - (1 - t) ** 1.15
            z = lerp(z0, HEAD_TOP, t)
            p = hair_surf(th, z) if r < rows else Vector((0, 0.003, HEAD_TOP + 0.019))
            # gentle locks in the silhouette
            if 0 < r < rows:
                p = p + head_normal(th, z) * (0.0022 * math.sin(th * 8) * (1 - t))
            row.append(p)
            vr.append(0.56 + 0.44 * t)
        pts.append(row)
        vs.append(vr)
    m.add(grid(pts, lambda r, c: uv("hair", c / seg, vs[r][c]), inside=lambda r, c: (0, 0.0, 1.37)))


HAIR_GORE_PIECES = []      # fringe + front side locks get a bloodied overlay


def lock(m, path, widths, thick, *, sides=8, vtop=0.98, vbot=0.45, u0=0.0, u1=1.0, around=(0, 0, 1.37), skin=None):
    """flattened tapered hair lock; thin axis points away from 'around'"""
    c = Vector(around)

    def away(t, p):
        v = p - Vector((c.x, c.y, min(p.z, c.z)))
        return v if v.length > 1e-4 else Vector((0, -1, 0))

    g = tube(path, widths, thick, sides, "hair", sidev=away, hint=away(0, Vector(path[0])), vspan=(vtop, vbot), uspan=(u0, u1))
    if callable(skin):          # skin(t along the lock 0..1) -> weights; tube rows are cap, rings..., cap
        n = len(path)
        g.s = [skin(min(1.0, max(0.0, (i // (sides + 1) - 1) / (n - 1)))) for i in range(len(g.v))]
    elif skin is not None:
        g.skin(skin)
    m.add(g)
    return g


def taper(n, root, mid, tip, peak=0.3):
    out = []
    for i in range(n):
        t = i / (n - 1)
        if t < peak:
            out.append(lerp(root, mid, math.sin(t / peak * math.pi / 2)))
        else:
            k = (t - peak) / (1 - peak)
            out.append(lerp(mid, tip, k ** 1.6))
    return out


def build_bangs(m):
    # theta root, theta tip, z tip, width, extra offset
    specs = [(-12, -4, 1.412, 0.017, 0.0035), (-24, -21, 1.421, 0.019, 0.0010), (-38, -40, 1.409, 0.019, 0.0028),
             (-50, -57, 1.398, 0.017, 0.0005), (6, 12, 1.416, 0.018, 0.0022), (22, 29, 1.405, 0.019, 0.0004),
             (37, 45, 1.414, 0.019, 0.0030), (50, 61, 1.396, 0.017, 0.0008), (0, -15, 1.427, 0.015, 0.0000)]
    n = 8
    for i, (t0, t1, zt, w, ex) in enumerate(specs):
        path = []
        for k in range(n):
            t = k / (n - 1)
            th = rad(lerp(t0 * 0.45, t1, t ** 0.8))
            z = lerp(1.499, zt, t)
            off = lerp(cap_offset(z) - 0.002, 0.0065, t ** 2) + ex + 0.003 * math.sin(math.pi * t) + 0.004 * t ** 4
            path.append(head_point(th, z) + head_normal(th, z) * off)
        HAIR_GORE_PIECES.append(lock(m, path, taper(n, w * 0.6, w, 0.0008, 0.45), taper(n, 0.004, 0.0062, 0.0008, 0.4), sides=6,
                                     vtop=0.99, vbot=0.50, u0=i * 0.09, u1=i * 0.09 + 0.35))


def mir(pts, s):
    return [(s * p[0], p[1], p[2]) for p in pts]


def build_side_locks(m):
    for s in (-1, 1):
        a = [(0.070, -0.066, 1.478), (0.093, -0.072, 1.430), (0.101, -0.066, 1.370), (0.097, -0.070, 1.305),
             (0.099, -0.078, 1.245), (0.090, -0.086, 1.205), (0.079, -0.087, 1.203)]
        p = catmull(mir(a, s), 11)
        HAIR_GORE_PIECES.append(lock(m, p, taper(11, 0.010, 0.0155, 0.001, 0.35), taper(11, 0.006, 0.009, 0.001, 0.35),
                                     sides=6, vtop=0.95, vbot=0.25, u0=0.0 if s < 0 else 0.4, u1=0.6 if s < 0 else 1.0,
                                     skin="hairlow"))
        b = [(0.080, -0.040, 1.470), (0.104, -0.038, 1.410), (0.103, -0.040, 1.330), (0.112, -0.046, 1.262), (0.124, -0.055, 1.243)]
        p = catmull(mir(b, s), 8)
        lock(m, p, taper(8, 0.012, 0.015, 0.001), taper(8, 0.006, 0.008, 0.001), sides=5, vtop=0.9, vbot=0.25, u0=0.3, u1=0.9,
             skin="hairlow")


def build_back_hair(m):
    for i, th in enumerate([112, 138, 164, 196, 222, 248]):
        t = rad(th)
        path = [hair_surf(t, 1.485, -0.004), hair_surf(t, 1.42, 0.001), hair_surf(t, 1.355, 0.004)]
        q = hair_surf(t, 1.31, 0.004)
        sx = math.sin(t)
        cyb = -math.cos(t)
        path.append(Vector((q.x * 1.0, q.y + 0.006 * max(0, cyb), 1.29)))
        path.append(Vector((sx * 0.070, 0.050 + 0.062 * max(0, cyb), 1.225)))
        path.append(Vector((sx * 0.082, 0.062 + 0.060 * max(0, cyb), 1.150 - 0.02 * (i % 2))))
        p = catmull(path, 9)
        lock(m, p, taper(9, 0.020, 0.032, 0.0015, 0.45), taper(9, 0.006, 0.011, 0.001, 0.45), sides=6, vtop=0.98, vbot=0.2,
             u0=i * 0.15, u1=i * 0.15 + 0.6, skin="hairlow")


def torus(center, axis, R, r, region, *, seg=10, sides=5, uvv=0.5):
    c = Vector(center)
    f = Vector(axis).normalized()
    a = f.orthogonal().normalized()
    b = f.cross(a)
    pts, ctr = [], []
    for i in range(seg + 1):
        t = 2 * math.pi * i / seg
        d = a * math.cos(t) + b * math.sin(t)
        ctr.append(c + d * R)
        pts.append([c + d * (R + r * math.cos(2 * math.pi * k / sides)) + f * (r * math.sin(2 * math.pi * k / sides))
                    for k in range(sides + 1)])
    return grid(pts, lambda i, k: uv(region, i / seg, uvv + 0.3 * math.sin(2 * math.pi * k / sides)),
                inside=lambda i, k: (ctr[i] + ctr[i + 1]) / 2)


TAIL_ROOT = (0.098, 0.022, 1.462)


def tail_weights(side):
    """+x = her left. Head -> TwinTail?1 -> TwinTail?2 along the strand."""
    a, b = "TwinTail%s1" % side, "TwinTail%s2" % side

    def w(t):
        if t < 0.30:
            k = min(1.0, max(0.0, (t - 0.07) / 0.23))
            return {"Head": 1 - k, a: k}
        k = min(1.0, max(0.0, (t - 0.38) / 0.26))
        return {a: 1 - k, b: k}

    return w


def build_tails(m):
    strands = [
        # control points (her left), mid radius, v offset
        ([TAIL_ROOT, (0.150, 0.040, 1.468), (0.197, 0.056, 1.412), (0.205, 0.072, 1.305), (0.214, 0.086, 1.185),
          (0.248, 0.090, 1.070), (0.265, 0.074, 0.960), (0.241, 0.060, 0.878), (0.213, 0.052, 0.884)], 0.041),
        ([TAIL_ROOT, (0.158, 0.030, 1.452), (0.214, 0.040, 1.378), (0.236, 0.058, 1.265), (0.258, 0.066, 1.150),
          (0.288, 0.058, 1.050), (0.318, 0.044, 1.005), (0.338, 0.034, 1.030)], 0.027),
        ([TAIL_ROOT, (0.135, 0.070, 1.462), (0.168, 0.102, 1.385), (0.178, 0.115, 1.265), (0.196, 0.122, 1.130),
          (0.214, 0.116, 1.000), (0.203, 0.100, 0.890), (0.176, 0.086, 0.832), (0.150, 0.080, 0.842)], 0.030),
        ([TAIL_ROOT, (0.146, 0.015, 1.458), (0.188, 0.022, 1.385), (0.196, 0.040, 1.290), (0.230, 0.052, 1.215),
          (0.262, 0.050, 1.195)], 0.017),
    ]
    for s in (-1, 1):
        for j, (ctrl, r) in enumerate(strands):
            n = 15 if j < 3 else 8
            p = catmull(mir(ctrl, s), n)
            wa = taper(n, 0.017, r, 0.0016, 0.38)
            wb = [w * 0.68 for w in wa]
            lock(m, p, wa, wb, sides=7 if j < 3 else 5, vtop=0.97, vbot=0.05, u0=j * 0.23, u1=j * 0.23 + 0.75,
                 around=(s * 0.05, 0.0, 1.37), skin=tail_weights("L" if s > 0 else "R"))
        d = Vector((s * 0.052, 0.018, 0.006))
        root = Vector((s * TAIL_ROOT[0], TAIL_ROOT[1], TAIL_ROOT[2]))
        m.add(torus(root + d * 0.22, d, 0.0185, 0.0062, "tie"))
    # ahoge
    p = catmull([(0.000, -0.012, 1.520), (0.006, -0.030, 1.548), (0.030, -0.050, 1.552), (0.050, -0.058, 1.534)], 8)
    lock(m, p, taper(8, 0.0045, 0.006, 0.0006), taper(8, 0.0025, 0.0028, 0.0005), sides=5, vtop=0.9, vbot=0.6)


# ============================================================================================ torso
# z, half width, front y, back y
TORSO = [
    (0.760, 0.098, -0.068, 0.068), (0.800, 0.124, -0.078, 0.088), (0.850, 0.128, -0.078, 0.092),
    (0.900, 0.109, -0.068, 0.073), (0.970, 0.086, -0.059, 0.056), (1.030, 0.095, -0.069, 0.061),
    (1.090, 0.109, -0.089, 0.068), (1.130, 0.114, -0.083, 0.071), (1.170, 0.127, -0.064, 0.067),
    (1.200, 0.126, -0.051, 0.059), (1.220, 0.096, -0.042, 0.049), (1.236, 0.044, -0.031, 0.036),
]
NT = 2.25


def torso_dims(z):
    a, yf, yb = interp(TORSO, z)
    return a, -yf, yb


def torso_point(theta, z, off=0.0):
    a, df, db = torso_dims(z)
    x, y = superxy(theta, a + off, df + off, db + off, 0.0, NT)
    return Vector((x, y, z))


def torso_front_y(x, z, off=0.0):
    a, df, db = torso_dims(z)
    a += off
    df += off
    k = min(0.995, abs(x) / a)
    return -df * (1 - k ** NT) ** (1 / NT)


def torso_back_y(x, z, off=0.0):
    a, df, db = torso_dims(z)
    a += off
    db += off
    k = min(0.995, abs(x) / a)
    return db * (1 - k ** NT) ** (1 / NT)


def loft(zs, fn, seg, uvf, th0=-math.pi, th1=math.pi):
    pts = [[fn(lerp(th0, th1, k / seg), z) for k in range(seg + 1)] for z in zs]
    return grid(pts, uvf, inside=lambda r, c: (0, 0, (zs[r] + zs[r + 1]) / 2))


def bow(center, right, up, region, *, size=1.0, puff=1.0, tails=True, tail_len=0.11, tail_spread=0.04, rows=5, cols=4):
    """puffy ribbon bow. right/up span the bow plane; it faces cross(right, up)"""
    m = Mesh()
    c = Vector(center)
    R = Vector(right).normalized()
    U = Vector(up)
    U = (U - R * U.dot(R)).normalized()
    N = R.cross(U).normalized()
    L, H = 0.070 * size, 0.032 * size
    for side in (-1, 1):
        for face in (1, -1):
            pts = []
            for i in range(rows + 1):
                s = i / rows
                half = (0.22 + 0.78 * math.sin(math.pi * min(1.0, s * 0.64)) ** 0.8) * H
                if s > 0.8:
                    half *= math.sqrt(max(0.0, 1 - ((s - 0.8) / 0.21) ** 2))
                row = []
                for j in range(cols + 1):
                    v = -1 + 2 * j / cols
                    bulge = 0.0125 * size * puff * math.sin(math.pi * min(1.0, s * 0.9 + 0.05)) * (1 - v * v)
                    crease = 1.0 - 0.45 * math.exp(-(v / 0.22) ** 2) * (1 - s)
                    d = face * (bulge * crease + 0.0006) if face > 0 else -(bulge * 0.55 + 0.0006)
                    p = c + R * (side * s * L) + U * (v * half + 0.004 * size * s) + N * d
                    row.append(p)
                pts.append(row)
            m.add(grid(pts, lambda r, k: uv(region, r / rows, 0.08 + 0.84 * k / cols), outward=lambda p, f=face: N * f))
    m.add(ellipsoid(c + N * 0.004 * size, (0.0135 * size, 0.0125 * size, 0.0165 * size), region, seg=8, rings=4,
                    rot=Matrix((R, -N, U)).transposed(), uvc=(0.5, 0.5), uvs=(0.5, 0.4)))
    if tails:
        for side in (-1, 1):
            path = [c - U * 0.006 * size + R * side * 0.006 * size,
                    c - U * tail_len * 0.5 + R * side * tail_spread * 0.55 + N * 0.006,
                    c - U * tail_len + R * side * tail_spread + N * 0.002]
            p = catmull(path, 4)
            pts = []
            for i, q in enumerate(p):
                t = i / (len(p) - 1)
                half = (0.008 + 0.012 * t) * size
                row = []
                for j in range(3):
                    v = -1 + j
                    notch = U * (0.018 * size * (1 - abs(v))) if i == len(p) - 1 else Vector()
                    row.append(q + R * (v * half) + notch + N * (0.003 * (1 - v * v)))
                pts.append(row)
            g = grid(pts, lambda r, k: uv(region, k / 2, 0.9 - 0.8 * r / 3), outward=lambda p: N)
            m.add(two_sided(g, 0.0012))
    return m


def build_body(m):
    zs = [0.760, 0.800, 0.830, 0.850, 0.880, 0.905, 0.940, 0.970, 0.995, 1.015, 1.038, 1.060, 1.090, 1.112, 1.135, 1.170,
          1.195, 1.214, 1.226, 1.236]
    seg = 28

    def uvf(r, c):
        z = zs[min(len(zs) - 1, max(0, r - 1))]
        return uv("bodice", c / seg, (z - BODY_Z0) / (BODY_Z1 - BODY_Z0))

    zz = [0.752] + zs
    pts = [[torso_point(-math.pi + 2 * math.pi * k / seg, z) if z > 0.755 else Vector((0, 0, 0.752)) for k in range(seg + 1)] for z in zz]
    global BODICE_LOFT
    BODICE_LOFT = grid(pts, uvf, inside=lambda r, c: (0, 0, (zz[r] + zz[r + 1]) / 2))
    m.add(BODICE_LOFT)
    # neck
    path = [(0, 0.008, 1.200), (0, 0.008, 1.235), (0, 0.006, 1.265), (0, 0.004, 1.295), (0, 0.002, 1.320)]
    m.add(tube(path, [0.040, 0.0335, 0.0305, 0.031, 0.033], [0.036, 0.031, 0.029, 0.030, 0.032], 12, "skin", cap=False))
    # lace trim along the neckline
    path = []
    n = 32
    for i in range(n + 1):
        th = -math.pi + 2 * math.pi * i / n
        z = neckline_z(th) - 0.004
        path.append(torso_point(th, z, 0.0018 + (0.0010 if i % 2 else 0)))
    m.add(tube(path, [0.0036 if i % 2 else 0.0050 for i in range(n + 1)], 0.0022, 4, "lace",
               sidev=lambda t, p: Vector((p.x, p.y, 0)), cap=False))
    z = neckline_z(0) - 0.008
    m.add(bow((0, torso_front_y(0, z) - 0.008, z), (1, 0, 0), (0, 0, 1), "ribbon", size=0.42, tail_len=0.045, tail_spread=0.016, rows=3, cols=3))


# ============================================================================================ arms
def arm_path(s):
    """her left s=+1, right s=-1: shoulder, elbow, wrist"""
    return Vector((s * 0.132, 0.000, 1.188)), Vector((s * 0.196, 0.008, 0.962)), Vector((s * 0.256, -0.016, 0.750))


def arm_point(s, u):
    """u: 0 shoulder, 1 elbow, 2 wrist"""
    S, E, W = arm_path(s)
    pts = catmull([S, E, W], 41)
    if u < 0:
        return S + (S - E) * (-u)
    if u > 2:
        return W + (W - E).normalized() * (u - 2) * 0.22
    return pts[int(round(u * 20))]


ARM_R = [(-0.12, 0.016), (-0.07, 0.031), (0.0, 0.039), (0.25, 0.034), (0.6, 0.031), (1.0, 0.0265), (1.3, 0.0295),
         (1.7, 0.0235), (2.0, 0.0185), (2.06, 0.018)]
ARM_U = [-0.12, -0.05, 0.05, 0.15, 0.25, 0.4, 0.55, 0.7, 0.8, 0.9, 1.0, 1.1, 1.2, 1.3, 1.45, 1.65, 1.85, 1.95, 2.08]

def grip_local(s):
    return Vector((s * 0.250, -0.040, 0.690))


def hand_axis(s):
    """axis the relaxed fist is curled around (before the right wrist is turned)"""
    return Vector((-0.11, -0.655, 0.748)).normalized() if s < 0 else Vector((0.11, -0.80, 0.59)).normalized()


def _wrist_twist():
    """turn the right wrist about the forearm so the gripped hilt points out to her side and back"""
    S, E, W = arm_path(-1)
    a = (W - E).normalized()
    h = hand_axis(-1)
    want = Vector((-0.52, 0.45, 0.73)).normalized()
    hp = h - a * h.dot(a)
    angle = math.atan2(want.dot(a.cross(hp)), want.dot(hp))
    return Matrix.Rotation(angle, 3, a), W


R_TWIST, R_WRIST = _wrist_twist()
KNIFE_DIR = (R_TWIST @ hand_axis(-1)).normalized()


def turned(s, p):
    return R_WRIST + R_TWIST @ (p - R_WRIST) if s < 0 else p


def grip_point(s):
    return turned(s, grip_local(s))


def palm_point(s):
    return turned(s, arm_path(s)[2] + Vector((s * 0.009, -0.008, -0.034)))


HAND_RIG = {}       # side +1 (her left) / -1 -> finger joints for the skinned export


def hand_mesh(s, grow=0.0):
    m = Mesh()
    side = "L" if s > 0 else "R"
    S, E, W = arm_path(s)
    palm = W + Vector((s * 0.009, -0.008, -0.034))
    G = grip_local(s)
    d = hand_axis(s)
    down = (palm - W).normalized()
    rot = frame_from((0, -1, 0), -down)
    m.add(ellipsoid(palm, (0.0145 + grow, 0.024 + grow, 0.031 + grow), "skin", seg=8, rings=6, rot=rot, uvs=(0.1, 0.1))
          .skin({"Hand" + side: 1.0}))
    wrist = tube([W + (W - E).normalized() * -0.006, palm.lerp(W, 0.45)], 0.018 + grow, 0.0145 + grow, 8, "skin",
                 hint=(1, 0, 0), cap=False)
    wrist.s = [{"Forearm" + side: 0.5, "Hand" + side: 0.5}] * 9 + [{"Hand" + side: 1.0}] * 9
    m.add(wrist)
    e1 = palm - G
    e1 = (e1 - d * e1.dot(d)).normalized()
    e2 = d.cross(e1).normalized()
    if e2.z > 0:
        e2 = -e2
    joints, chords = {}, {}
    for i in range(4):
        ax = d * ((1.5 - i) * 0.0128)
        R = 0.0232 - 0.001 * abs(i - 1.2)
        arc = 205 - (25 if i == 3 else 0)
        path = [palm + ax * 0.9]
        for k in range(7):          # half steps of the old 4-point arc: same fist, enough rings to straighten
            a = rad(arc * (k * 0.5 + 0.35) / 3.35)
            path.append(G + ax + (e1 * math.cos(a) + e2 * math.sin(a)) * R)
        r = [0.0080, 0.0082, 0.0079, 0.0075, 0.0072, 0.0068, 0.0063, 0.0058]
        r = [x * (0.9 if i == 3 else 1.0) + grow for x in r]
        g = tube(path, r, r, 6, "skin", hint=d)
        name = ("Index" if i == 0 else "Fingers") + side
        h, f1, f2, f3 = "Hand" + side, name, name + "2", name + "3"
        rows = [{h: 1}, {h: 1}, {h: 0.5, f1: 0.5}, {f1: 1}, {f1: 0.5, f2: 0.5}, {f2: 1}, {f2: 0.5, f3: 0.5}] + [{f3: 1}] * 3
        g.s = [rows[j // 7] for j in range(len(g.v))]
        m.add(g)
        joints.setdefault(name, []).append(path[1])
        joints.setdefault(name + "2", []).append(path[3])
        joints.setdefault(name + "3", []).append(path[5])
        chords.setdefault(name, []).append(path[3] - path[1])
    # thumb over the top
    ax = d * 0.026
    path = [palm + d * 0.008 - down * 0.006]
    for k in range(3):
        a = rad(-14 - 46 * k)
        path.append(G + ax + (e1 * math.cos(a) + e2 * math.sin(a)) * 0.0235)
    r = [x + grow for x in (0.0098, 0.0090, 0.0078, 0.0064)]
    g = tube(path, r, r, 6, "skin", hint=d)
    h, th = "Hand" + side, "Thumb" + side
    rows = [{h: 1}, {h: 1}, {h: 0.5, th: 0.5}, {th: 1}, {th: 1}, {th: 1}]
    g.s = [rows[j // 7] for j in range(len(g.v))]
    m.add(g)
    joints["Thumb" + side] = [path[1]]
    chords["Thumb" + side] = [path[3] - path[1]]
    if grow == 0.0:
        piv = {n: sum(ps, Vector()) / len(ps) for n, ps in joints.items()}
        axis = e1.cross(e2).normalized()
        chord = {n: sum(cs, Vector()).normalized() for n, cs in chords.items()}
        if s < 0:
            piv = {n: turned(s, p) for n, p in piv.items()}
            axis = R_TWIST @ axis
            chord = {n: R_TWIST @ c for n, c in chord.items()}
        HAND_RIG[s] = {"pivots": piv, "axis": axis, "chord": chord}
    if s < 0:
        m.v = [turned(s, p) for p in m.v]
        m.n = [R_TWIST @ n for n in m.n]
    return m


def build_arm(m, s):
    path = [arm_point(s, u) for u in ARM_U]
    r = [pl(ARM_R, u) for u in ARM_U]
    m.add(tube(path, r, r, 10, "skin", hint=(0, -1, 0), uspan=(0.4, 0.6), vspan=(0.6, 0.4)))
    m.add(hand_mesh(s))


SLEEVE_R = [(-0.17, 0.018), (-0.11, 0.038), (0.0, 0.0485), (0.22, 0.046), (0.55, 0.0405), (0.95, 0.0375), (1.25, 0.043),
            (1.55, 0.0465), (1.74, 0.041), (1.83, 0.030), (2.0, 0.0275), (2.045, 0.028)]
SLEEVE_U = [-0.17, -0.11, -0.05, 0.05, 0.15, 0.3, 0.5, 0.7, 0.8, 0.9, 1.0, 1.1, 1.2, 1.35, 1.55, 1.72, 1.83, 1.95, 2.045]
# v along the sleeve: the ribbed cuff occupies the bottom 14 % of the region
SLEEVE_V = [(-0.17, 1.0), (-0.11, 0.97), (0.0, 0.92), (0.25, 0.81), (0.6, 0.65), (0.95, 0.50), (1.25, 0.38), (1.55, 0.25),
            (1.72, 0.18), (1.83, 0.135), (2.045, 0.0)]


def build_sleeve(m, s):
    path = [arm_point(s, u) for u in SLEEVE_U]
    r = [pl(SLEEVE_R, u) for u in SLEEVE_U]
    vs = [pl(SLEEVE_V, u) for u in SLEEVE_U]
    g = tube(path, r, r, 12, "sleeve", hint=(0, -1, 0), cap=False, uspan=(0, 1), vspan=(0, 1))
    n = len(path)
    for row in range(n):
        for c in range(13):
            g.t[row * 13 + c] = uv("sleeve", c / 12, vs[row])
    m.add(g)
    # cuff lip turning inward
    end = arm_point(s, 2.045)
    d = (end - arm_point(s, 1.9)).normalized()
    m.add(tube([end - d * 0.012, end, ], [0.020, 0.0285], [0.020, 0.0285], 12, "trim", cap=False, hint=(0, -1, 0)))
    m.add(torus(end, d, 0.0255, 0.0036, "trim", seg=12, sides=4))


# ============================================================================================ legs
LEG_Z = [0.070, 0.090, 0.110, 0.140, 0.180, 0.270, 0.330, 0.360, 0.385, 0.408, 0.430, 0.452, 0.475, 0.500, 0.570, 0.660,
         0.715, 0.750, 0.778, 0.805, 0.825]
LEG_R = [(0.070, 0.0285), (0.10, 0.025), (0.15, 0.0275), (0.22, 0.035), (0.29, 0.042), (0.34, 0.042), (0.39, 0.0375),
         (0.43, 0.037), (0.47, 0.040), (0.52, 0.045), (0.57, 0.050), (0.64, 0.056), (0.71, 0.062), (0.765, 0.062),
         (0.805, 0.052), (0.825, 0.030)]


def leg_center(s, z):
    x = pl([(0.07, 0.060), (0.43, 0.062), (0.80, 0.066)], z)
    y = pl([(0.07, 0.008), (0.22, 0.009), (0.33, 0.009), (0.43, -0.001), (0.6, 0.001), (0.82, 0.004)], z)
    return Vector((s * x, y, z))


def build_leg(m, s):
    path = [leg_center(s, z) for z in LEG_Z]
    r = [pl(LEG_R, z) for z in LEG_Z]
    g = tube(path, r, r, 12, "leg", hint=(0, -1, 0), cap=False)
    for i, z in enumerate(LEG_Z):
        for c in range(13):
            g.t[i * 13 + c] = uv("leg", c / 12, z / LEG_Z1)
    m.add(g)
    # sock trim + little bow on the outer side
    c = leg_center(s, SOCK_TOP)
    r0 = pl(LEG_R, SOCK_TOP)
    m.add(torus(c, (0, 0, 1), r0 + 0.0008, 0.0042, "lace", seg=14, sides=4))
    z = SOCK_TOP - 0.018
    c = leg_center(s, z)
    n = Vector((s * 0.72, -0.70, 0)).normalized()
    right = Vector((0, 0, 1)).cross(n)
    m.add(bow(c + n * (pl(LEG_R, z) + 0.006), right, (0, 0, 1), "ribbon", size=0.40, tail_len=0.04, tail_spread=0.014, rows=3, cols=2))

    # sock foot
    x = s * 0.060

    def shoe_loft(stations, region, seg=16, flat_bottom=True):
        pts = []
        for (y, hw, zb, zt) in stations:
            mid = (zb + zt) / 2
            hh = (zt - zb) / 2
            row = []
            for k in range(seg + 1):
                a = -math.pi + 2 * math.pi * k / seg
                ca, sa = math.cos(a), math.sin(a)
                px = x + hw * math.copysign(abs(sa) ** 0.85, sa)
                ez = 0.45 if (ca < 0 and flat_bottom) else 0.85
                pz = mid + hh * math.copysign(abs(ca) ** ez, ca)
                row.append(Vector((px, y, pz)))
            pts.append(row)
        ctr = [Vector((x, st[0], (st[2] + st[3]) / 2)) for st in stations]
        return grid(pts, lambda r, k: uv(region, k / seg, 0.15 + 0.7 * r / max(1, len(stations) - 1)),
                    inside=lambda r, k: (ctr[r] + ctr[r + 1]) / 2)

    foot = [(0.036, 0.004, 0.030, 0.040), (0.030, 0.024, 0.014, 0.075), (0.004, 0.030, 0.014, 0.090),
            (-0.022, 0.031, 0.014, 0.068), (-0.050, 0.032, 0.014, 0.052), (-0.075, 0.028, 0.014, 0.040), (-0.090, 0.004, 0.022, 0.030)]
    g = shoe_loft(foot, "leg", 10)
    g.t = [uv("leg", 0.3, 0.25)] * len(g.v)
    m.add(g)
    body = [(0.047, 0.004, 0.026, 0.040), (0.043, 0.024, 0.016, 0.066), (0.026, 0.035, 0.012, 0.070),
            (-0.004, 0.036, 0.012, 0.048), (-0.032, 0.038, 0.010, 0.040), (-0.060, 0.041, 0.010, 0.056),
            (-0.090, 0.040, 0.010, 0.060), (-0.110, 0.031, 0.011, 0.050), (-0.121, 0.016, 0.014, 0.038), (-0.124, 0.002, 0.022, 0.028)]
    foot_w = {"Foot" + ("L" if s > 0 else "R"): 1.0}
    m.add(shoe_loft(body, "shoe", 14).skin(foot_w))
    sole = [(0.050, 0.004, 0.006, 0.016), (0.044, 0.028, 0.000, 0.019), (0.020, 0.037, 0.000, 0.017), (-0.015, 0.037, 0.006, 0.016),
            (-0.055, 0.043, 0.000, 0.015), (-0.095, 0.041, 0.000, 0.015), (-0.118, 0.026, 0.001, 0.016), (-0.127, 0.003, 0.006, 0.014)]
    g = shoe_loft(sole, "sole", 10)
    m.add(g.skin(foot_w))
    # mary-jane strap
    path = []
    for i in range(7):
        a = rad(-92 + 184 * i / 6)
        path.append(Vector((x + 0.0375 * math.sin(a), -0.020, 0.030 + 0.047 * math.cos(a) if abs(a) < rad(89) else 0.028)))
    m.add(tube(path, 0.0085, 0.0032, 5, "shoe", sidev=lambda t, p: Vector((p.x - x, 0, p.z - 0.03)), cap=False).skin(foot_w))
    m.add(ellipsoid((x + s * 0.036, -0.022, 0.054), (0.0055, 0.008, 0.008), "pearl", seg=6, rings=4).skin(foot_w))


# ============================================================================================ skirts
SK_W, SK_H = 0.968, 0.572
NPLEAT = 22


def skirt_dims(z):
    t = min(1.0, max(0.0, (SK_W - z) / (SK_W - SK_H)))
    k = t ** 0.70
    a0, f0, b0 = torso_dims(SK_W)
    a0 += 0.007
    f0 += 0.007
    b0 += 0.007
    return lerp(a0, 0.232, k), lerp(f0, 0.190, k), lerp(b0, 0.188, k), t


def skirt_point(theta, z, grow=0.0, mul=1.0):
    a, f, b, t = skirt_dims(z)
    x, y = superxy(theta, a * mul + grow, f * mul + grow, b * mul + grow, 0.0, 2.15)
    return Vector((x, y, z))


def build_skirt(m):
    zs = [0.972, 0.945, 0.915, 0.875, 0.825, 0.772, 0.718, 0.665, 0.618, 0.572]
    amp = 0.085
    uvf_v = lambda z: (z - SK_H) / (SK_W - SK_H)

    def pt(theta, z, f, shrink=1.0):
        t = skirt_dims(z)[3]
        return skirt_point(theta, z, 0.0, (1.0 + amp * f * t ** 0.8) * shrink)

    def wav(theta, z):
        return 0.0 if z > 0.6 else 0.004 * math.sin(theta * 5)

    for i in range(NPLEAT):
        t0 = -math.pi + 2 * math.pi * i / NPLEAT
        dt = 2 * math.pi / NPLEAT
        for (a, fa, b, fb) in ((0.0, 0.0, 0.76, 1.0), (0.76, 1.0, 1.0, 0.0)):
            ths = [t0 + dt * a, t0 + dt * (a + b) / 2, t0 + dt * b] if b - a > 0.5 else [t0 + dt * a, t0 + dt * b]
            fs = [fa, (fa + fb) / 2, fb] if b - a > 0.5 else [fa, fb]
            pts = [[pt(th, z, f) + Vector((0, 0, wav(th, z))) for th, f in zip(ths, fs)] for z in zs]
            us = [(th + math.pi) / (2 * math.pi) for th in ths]
            m.add(grid(pts, lambda r, c, us=us: uv("skirt", us[c], uvf_v(zs[r])), outward=lambda p: (p.x, p.y, 0.05)))
    # lining near the hem
    seg = NPLEAT * 2
    lz = [0.700, 0.640, 0.573]
    pts = [[pt(-math.pi + 2 * math.pi * k / seg, z, 0.0, 0.988) + Vector((0, 0, wav(-math.pi + 2 * math.pi * k / seg, z))) for k in range(seg + 1)] for z in lz]
    g = grid(pts, lambda r, c: uv("waist", c / seg, 0.5), outward=lambda p: (-p.x, -p.y, 0))
    m.add(g)
    # waistband
    wz = [0.950, 0.956, 0.980, 0.986]
    wo = [0.0005, 0.0045, 0.0045, 0.0005]

    def wp(theta, i):
        p = torso_point(theta, wz[i], 0.0)
        q = skirt_point(theta, max(wz[i], 0.0), wo[i])
        return Vector((q.x, q.y, wz[i]))

    pts = [[wp(-math.pi + 2 * math.pi * k / 28, i) for k in range(29)] for i in range(4)]
    m.add(grid(pts, lambda r, c: uv("waist", c / 28, r / 3), inside=lambda r, c: (0, 0, 0.968)))


SLIP_H = 0.545


def slip_point(theta, z, grow=0.0):
    a, f, b, t = skirt_dims(z)
    sh = 0.004 + 0.015 * t
    x, y = superxy(theta, a - sh + grow, f - sh + grow, b - sh + grow, 0.0, 2.15)
    return Vector((x, y, z))


def build_slip(m):
    seg = 42
    zs = [0.975, 0.945, 0.915, 0.875, 0.825, 0.772, 0.715, 0.660, 0.590, SLIP_H]

    def hz(theta, z):
        if z == SLIP_H:
            return SLIP_H - 0.011 * abs(math.sin(theta * 7))
        return z

    def pt(k, z):
        th = -math.pi + 2 * math.pi * k / seg
        zz = hz(th, z)
        p = slip_point(th, zz)
        t = skirt_dims(zz)[3]
        rip = 1.0 + 0.012 * t * math.sin(th * 13)
        return Vector((p.x * rip, p.y * rip, zz))

    pts = [[pt(k, z) for k in range(seg + 1)] for z in zs]
    v = lambda z: (z - 0.535) / (0.975 - 0.535)
    global SLIP_LOFT
    SLIP_LOFT = grid(pts, lambda r, c: uv("slip", c / seg, v(zs[r])), outward=lambda p: (p.x, p.y, 0.05))
    SLIP_LOFT.skin("skirt")
    m.add(SLIP_LOFT)
    lz = [0.700, 0.620, SLIP_H]
    pts = [[pt(k, z) * 1.0 for k in range(seg + 1)] for z in lz]
    pts = [[Vector((p.x * 0.985, p.y * 0.985, p.z + 0.001)) for p in row] for row in pts]
    m.add(grid(pts, lambda r, c: uv("slip", c / seg, 0.3), outward=lambda p: (-p.x, -p.y, 0)))


# ============================================================================================ apron
AP_OFF = 0.0085


def apron_surface(theta, z, off=AP_OFF):
    """just outside the skirt pleats (above the waist: just outside the torso)"""
    a, f, b, t = skirt_dims(z)
    p = skirt_point(theta, z, off, 1.0 + 0.085 * t ** 0.8)
    return p


def apron_front_y(x, z, off=AP_OFF):
    a, f, b, t = skirt_dims(z)
    mul = 1.0 + 0.085 * t ** 0.8
    a = a * mul + off
    f = f * mul + off
    k = min(0.99, abs(x) / a)
    return -f * (1 - k ** 2.15) ** (1 / 2.15)


def ruffle(path, out_dirs, normals, width, waves, region="white", depth=0.0055):
    """wavy frill hanging from 'path' toward out_dirs"""
    n = len(path)
    pts = [[], [], []]
    for i in range(n):
        ph = math.sin(i / (n - 1) * waves * 2 * math.pi)
        p, o, nm = Vector(path[i]), Vector(out_dirs[i]).normalized(), Vector(normals[i]).normalized()
        pts[0].append(p)
        pts[1].append(p + o * width * 0.55 + nm * (depth * 0.6 * ph + 0.002))
        pts[2].append(p + o * width * (1.0 + 0.16 * abs(ph)) + nm * (depth * ph + 0.002))
    g = grid(pts, lambda r, c: uv(region if r < 2 else "lace", c / (n - 1), 0.2 + 0.3 * r), outward=lambda p: (0, 0, 0))
    ref = Vector(normals[n // 2])
    if sum(v.dot(ref) for v in g.n) < 0:
        g.f = [(a, c, b) for a, b, c in g.f]
        smooth_normals(g)
    return two_sided(g, 0.0012)


def build_apron(m):
    A = rad(58)
    cols, rows = 12, 10

    def zbot(th):
        return 0.672 + 0.075 * (abs(th) / A) ** 4

    def pt(k, r):
        th = -A + 2 * A * k / cols
        z = lerp(0.962, zbot(th), r / rows)
        return apron_surface(th, z)

    pts = [[pt(k, r) for k in range(cols + 1)] for r in range(rows + 1)]
    g = grid(pts, lambda r, c: uv("apron", c / cols, 1 - r / rows), outward=lambda p: (p.x, p.y, 0.1))
    m.add(two_sided(g, 0.0025))
    # frill: left side, bottom, right side
    path, out, nrm = [], [], []
    n = 46
    edge = [(0, r) for r in range(rows + 1)] + [(k, rows) for k in range(1, cols + 1)] + [(cols, r) for r in range(rows - 1, -1, -1)]
    ep = [pt(k, r) for k, r in edge]
    lens = [0.0]
    for a, b in zip(ep, ep[1:]):
        lens.append(lens[-1] + (b - a).length)
    total = lens[-1]
    for i in range(n + 1):
        s = total * i / n
        j = 0
        while j < len(lens) - 2 and lens[j + 1] < s:
            j += 1
        t = (s - lens[j]) / max(1e-9, lens[j + 1] - lens[j])
        p = ep[j].lerp(ep[j + 1], t)
        tang = (ep[j + 1] - ep[j]).normalized()
        nm = Vector((p.x, p.y, 0.0)).normalized()
        o = nm.cross(tang)
        ctr = apron_surface(0, 0.85)
        if o.dot(p - ctr) < 0:
            o = -o
        path.append(p - o * 0.003)
        out.append(o)
        nrm.append(nm)
    m.add(ruffle(path, out, nrm, 0.027, 11))
    # pink ribbon along the lower edge
    band = [apron_surface(th, zbot(th) + 0.022, AP_OFF + 0.0012) for th in [-A * 0.97 + 1.94 * A * i / 16 for i in range(17)]]
    m.add(tube(band, 0.0045, 0.0015, 4, "tie", sidev=lambda t, p: Vector((p.x, p.y, 0)), cap=False))
    # waist tie, all round
    wz = [0.944, 0.950, 0.972, 0.978]
    wo = [0.004, 0.0095, 0.0095, 0.004]
    pts = [[Vector((skirt_point(th, wz[i], wo[i]).x, skirt_point(th, wz[i], wo[i]).y, wz[i]))
            for th in [-math.pi + 2 * math.pi * k / 24 for k in range(25)]] for i in range(4)]
    m.add(grid(pts, lambda r, c: uv("white", c / 24, r / 3), inside=lambda r, c: (0, 0, 0.961)))
    # back bow
    z = 0.955
    y = skirt_dims(z)[2] + 0.015
    m.add(bow((0, y, z), (-1, 0, 0), (0, 0, 1), "white", size=1.0, tail_len=0.16, tail_spread=0.055, rows=4, cols=3))

    # bib
    boff = 0.0075
    bz = [0.970, 1.000, 1.030, 1.060, 1.085, 1.108]
    bw = [0.060, 0.054, 0.052, 0.056, 0.058, 0.055]
    bc = 6
    pts = []
    for z, w in zip(bz, bw):
        row = []
        for k in range(bc + 1):
            x = -w + 2 * w * k / bc
            row.append(Vector((x, torso_front_y(x, z, boff), z)))
        pts.append(row)
    g = grid(pts, lambda r, c: uv("apron", 0.15 + 0.7 * c / bc, 0.25 + 0.5 * r / 5), outward=lambda p: (0, -1, 0))
    m.add(two_sided(g, 0.002))
    top = [Vector((x, torso_front_y(x, 1.107, boff + 0.001), 1.106)) for x in [-0.055 + 0.11 * i / 16 for i in range(17)]]
    m.add(ruffle(top, [(0, -0.15, 1)] * 17, [(p.x * 4, -1, 0) for p in top], 0.017, 4))
    # straps over the shoulders, down to the back of the waist, with shoulder frills
    for s in (-1, 1):
        front = [Vector((s * x, torso_front_y(x, z, boff), z)) for x, z in ((0.046, 1.104), (0.060, 1.140), (0.074, 1.175), (0.083, 1.200))]
        over = [Vector((s * 0.084, torso_front_y(0.084, 1.212, boff) * 0.45, 1.224)), Vector((s * 0.082, 0.018, 1.228))]
        back = [Vector((s * x, torso_back_y(x, z, boff), z)) for x, z in ((0.074, 1.190), (0.056, 1.120), (0.035, 1.040), (0.022, 0.975))]
        path = catmull(front + over + back, 20)
        m.add(tube(path, 0.0095, 0.0022, 4, "white", sidev=lambda t, p: Vector((p.x * 0.3, p.y, max(0.0, p.z - 1.17) * 3)), cap=False))
        sub = path[2:13]
        n = len(sub)
        outs = [Vector((s * 1.0, 0, 0.45)) for _ in sub]
        nrms = [Vector((0, p.y, max(0.0, p.z - 1.16) * 4 + 0.001)) for p in sub]
        widths = [math.sin(math.pi * (i + 0.6) / (n + 0.2)) for i in range(n)]
        dense = catmull(sub, 21)
        o2, n2 = catmull(outs, 21), catmull(nrms, 21)
        pts = [[], [], []]
        for i, p in enumerate(dense):
            w = 0.030 * max(0.12, math.sin(math.pi * (i + 1) / 22))
            ph = math.sin(i / 20 * 5 * 2 * math.pi)
            o = o2[i].normalized()
            nm = n2[i].normalized()
            pts[0].append(p + o * 0.004)
            pts[1].append(p + o * w * 0.55 + nm * (0.0025 * ph))
            pts[2].append(p + o * w + nm * (0.0055 * ph))
        g = grid(pts, lambda r, c: uv("white" if r < 2 else "lace", c / 20, 0.2 + 0.3 * r), outward=lambda p: (0, p.y, 1))
        m.add(two_sided(g, 0.0012))
    # hearts
    heart_on(m, 0.0, 0.815, 0.040, lambda x, z: apron_front_y(x, z, AP_OFF + 0.0075), lambda x, z: apron_front_y(x, z, AP_OFF - 0.001))
    heart_on(m, 0.0, 1.048, 0.0185, lambda x, z: torso_front_y(x, z, boff + 0.005), lambda x, z: torso_front_y(x, z, boff - 0.001))


def heart_on(m, cx, cz, r, yfront, yback):
    """padded heart sitting on a surface given by y(x, z)"""
    n = 18
    outline = []
    for i in range(n + 1):
        t = 2 * math.pi * i / n
        x = 16 * math.sin(t) ** 3 / 16
        z = (13 * math.cos(t) - 5 * math.cos(2 * t) - 2 * math.cos(3 * t) - math.cos(4 * t)) / 16
        outline.append((x * r, z * r))
    rings = [(0.0, 1.0), (0.55, 1.0), (0.90, 0.68), (1.0, 0.0)]
    pts = []
    for s, h in rings:
        row = []
        for x, z in outline:
            X, Z = cx + x * s, cz + z * s + (1 - s) * r * 0.05
            y = lerp(yback(X, Z), yfront(X, Z), h)
            row.append(Vector((X, y, Z)))
        pts.append(row)
    m.add(grid(pts, lambda a, b: uv("heart", 0.5 + (pts[a][b].x - cx) / (2.3 * r), 0.5 + (pts[a][b].z - cz) / (2.3 * r)),
               outward=lambda p: (0, -1, 0)))


# ============================================================================================ cardigan
CZ = [0.987, 1.020, 1.060, 1.095, 1.130, 1.170, 1.198, 1.220, 1.237]


def card_off(z):
    return pl([(0.98, 0.0165), (1.06, 0.0170), (1.13, 0.0165), (1.20, 0.0135), (1.24, 0.0090)], z)


def card_point(theta, z, extra=0.0):
    a, df, db = torso_dims(z)
    o = card_off(z) + extra
    x, y = superxy(theta, a + o, df + o, db + o, 0.0, NT)
    return Vector((x, y, z))


def card_open(z):
    """angle of the front edge"""
    x = pl([(0.98, 0.066), (1.05, 0.062), (1.11, 0.068), (1.16, 0.060), (1.20, 0.048), (1.237, 0.035)], z)
    a = torso_dims(z)[0] + card_off(z)
    k = min(0.97, x / a)
    return math.asin(k ** (NT / 2))


def build_cardigan(m):
    seg = 26
    rows = []
    for z in CZ:
        o = card_open(z)
        rows.append([card_point(o + (2 * math.pi - 2 * o) * k / seg, z) for k in range(seg + 1)])
    v = lambda z: (z - 0.985) / (1.24 - 0.985)
    g = grid(rows, lambda r, c: uv("cardigan", c / seg, v(CZ[r])), inside=lambda r, c: (0, 0, CZ[r]))
    m.add(g)
    m.add(backface(g, 0.0035))

    def side(p):
        return Vector((p.x, p.y, 0))

    n = 14
    for s in (0, 1):
        path = []
        for i in range(n + 1):
            z = lerp(CZ[0], CZ[-1], i / n)
            o = card_open(z)
            path.append(card_point(o if s == 0 else -o, z, 0.001))
        m.add(tube(path, 0.0085, 0.0038, 5, "trim", sidev=lambda t, p: side(p), vspan=(0, 1), uspan=(0, 1)))
    for z, rr in ((CZ[0], 0.0095), (CZ[-1], 0.0070)):
        o = card_open(z)
        path = [card_point(o + (2 * math.pi - 2 * o) * k / 26, z, 0.0012) for k in range(27)]
        m.add(tube(path, rr, 0.0040, 5, "trim", sidev=lambda t, p: side(p), hint=(0, 0, 1)))
    # pearl buttons on her left edge
    for z in (1.022, 1.058, 1.094):
        o = card_open(z)
        p = card_point(o, z, 0.0058)
        m.add(ellipsoid(p, (0.0085, 0.0048, 0.0085), "pearl", seg=8, rings=4))


# ============================================================================================ hair bows
def build_hair_bows(m):
    for s in (-1, 1):
        c = Vector((s * 0.128, -0.030, 1.474))
        a = Vector((s * 0.83, 0.0, -0.55))
        u = Vector((s * 0.55, 0.0, 0.83))
        right = a if s > 0 else -a          # keeps the bow facing forward on both sides
        m.add(bow(c, right, u, "ribbon", size=1.04, puff=1.15, tail_len=0.125, tail_spread=0.036))


# ============================================================================================ knife
def build_knife(m):
    G = grip_point(-1)
    d = KNIFE_DIR
    e = Vector((-0.83, 0.0, -0.56))
    e = (e - d * e.dot(d)).normalized()         # cutting edge: away from her, flat of the blade faces front
    side = d.cross(e).normalized()
    # s along blade, spine offset, edge offset (both along e), half thickness
    st = [(0.115, -0.050, 0.150, 0.0085), (0.135, -0.052, 0.188, 0.0085), (0.30, -0.055, 0.196, 0.0085),
          (0.55, -0.055, 0.200, 0.0083), (0.80, -0.055, 0.199, 0.0080), (1.02, -0.055, 0.186, 0.0076),
          (1.20, -0.053, 0.160, 0.0070), (1.35, -0.048, 0.120, 0.0062), (1.46, -0.040, 0.076, 0.0050),
          (1.55, -0.030, 0.032, 0.0034), (1.63, -0.014, -0.008, 0.0012)]
    tmin, tmax = -0.056, 0.205

    def P(s, t, x):
        return G + d * s + e * t + side * x

    def U(s, t):
        return uv("blade", (s - 0.115) / 1.49, (t - tmin) / (tmax - tmin))

    def profile(sp, ed, h):
        bevel = ed - (ed - sp) * 0.24
        return [(sp, h), (bevel, h * 0.92), (ed, 0.0005), (bevel, -h * 0.92), (sp, -h)]

    for j in range(5):
        pts, uvs = [], []
        for s, sp, ed, h in st:
            pr = profile(sp, ed, h)
            a, b = pr[j], pr[(j + 1) % 5]
            pts.append([P(s, a[0], a[1]), P(s, b[0], b[1])])
            uvs.append([U(s, a[0]), U(s, b[0])])

        def inside(r, c, pts=pts):
            s = (st[r][0] + st[r + 1][0]) / 2
            t = (st[r][1] + st[r][2] + st[r + 1][1] + st[r + 1][2]) / 4
            return P(s, t, 0)

        m.add(grid(pts, lambda r, c, uvs=uvs: uvs[r][c], inside=inside))
    for i, nrm in ((0, -d), (len(st) - 1, d)):
        s, sp, ed, h = st[i]
        pr = profile(sp, ed, h)
        cen = P(s, (sp + ed) / 2, 0)
        for j in range(5):
            a, b = pr[j], pr[(j + 1) % 5]
            g = grid([[cen, cen], [P(s, a[0], a[1]), P(s, b[0], b[1])]], lambda r, c: uv("steel", 0.5, 0.5), outward=lambda p, n=nrm: n)
            m.add(g)
    # spine highlight rail
    # bolster
    bpath = [G + d * s + e * 0.010 for s in (0.070, 0.085, 0.112, 0.124)]
    m.add(tube(bpath, [0.014, 0.019, 0.019, 0.015], [0.034, 0.052, 0.066, 0.050], 12, "steel", sidev=lambda t, p: e, hint=e))
    # handle
    hs = [-0.150, -0.135, -0.105, -0.060, -0.010, 0.040, 0.075]
    hpath = [G + d * s + e * (0.006 if s < -0.12 else 0.0) for s in hs]
    hpath[-1] = G + d * hs[-1] + e * 0.006
    ra = [0.015, 0.019, 0.0135, 0.0118, 0.0120, 0.0128, 0.0170]     # slim where the fist closes on it
    rb = [0.022, 0.031, 0.0180, 0.0140, 0.0142, 0.0165, 0.0290]
    m.add(tube(hpath, ra, rb, 12, "handle", sidev=lambda t, p: e, hint=e, uspan=(0, 1), vspan=(0, 1)))
    for s_, t_, L in ((0.36, 0.196, 0.060), (0.72, 0.199, 0.036), (1.05, 0.183, 0.075)):
        teardrop(m, P(s_, t_, 0), L, 0.0085)


# ============================================================================================ blood
# Splatter is painted (soft, round, streaked) into overlay copies of the surfaces: same shape pushed out a
# hair, same texture underneath, so the only visible difference is the blood itself.
class Surface:
    def __init__(self, meshes):
        verts, polys = [], []
        for m in meshes:
            off = len(verts)
            verts += m.v
            polys += [(a + off, b + off, c + off) for a, b, c in m.f]
        self.bvh = BVHTree.FromPolygons(verts, polys)

    def project(self, p, d, off, reach=0.10):
        """cast from outside (p + d*reach) back along -d; returns (point, normal) lifted by off"""
        hit, n, idx, dist = self.bvh.ray_cast(p + d * reach, -d, reach * 2.2)
        if hit is None:
            hit, n, idx, dist = self.bvh.find_nearest(p)
        if n.dot(d) < 0:
            n = -n
        return hit + n * off, n


def shell(src, off, source_region, target_region):
    """copy of src pushed along its normals, its uvs moved from one atlas region to the same spot in another"""
    sx, sy = REGIONS[source_region][:2]
    tx, ty = REGIONS[target_region][:2]
    m = Mesh()
    m.v = [p + n * off for p, n in zip(src.v, src.n)]
    m.n = list(src.n)
    m.t = [(u + (tx - sx) / SIZE_W, v - (ty - sy) / SIZE_H) for u, v in src.t]
    m.f = list(src.f)
    m.s = list(src.s)
    return m


def teardrop(m, top, length, radius, skin=None):
    """a round bead of blood hanging on a short neck"""
    top = Vector(top)
    zs = (0.0, 0.45, 0.72, 0.90, 1.0)
    rs = (0.32, 0.24, 0.85, 0.90, 0.20)
    path = [top - Vector((0, 0, length * z)) for z in zs]
    r = [radius * x for x in rs]
    g = tube(path, r, r, 5, "blood", hint=(0, -1, 0), uspan=(0.3, 0.6), vspan=(0.6, 0.4), cap=False)
    if skin is not None:
        g.skin(skin)
    m.add(g)


def face_drop(m, x, z, r, *, tail=0.0, off=0.0036, n=14):
    """a round droplet on the face, optionally running down into a bead (for BloodLightHead)"""
    ring, mid = [], []
    for i in range(n + 1):
        a = 2 * math.pi * (i % n) / n
        k = r * (1.0 + 0.10 * math.sin(2 * a + x * 900) + 0.07 * math.sin(3 * a + z * 700))
        ring.append(face_surface(x + math.cos(a) * k, z + math.sin(a) * k, off)[0])
        mid.append(face_surface(x + math.cos(a) * k * 0.55, z + math.sin(a) * k * 0.55, off + 0.0003)[0])
    c = face_surface(x, z, off + 0.0005)[0]
    pts = [[c] * (n + 1), mid, ring]
    m.add(grid(pts, lambda a, b: uv("blood", 0.3 + 0.02 * a, 0.5 + 0.01 * a), outward=lambda p: (0, -1, 0)))
    if tail:
        steps = 8
        rows = [[], [], []]
        for i in range(steps + 1):
            f = i / steps
            w = r * (0.55 - 0.30 * f)
            xx = x + 0.0012 * math.sin(f * 4.5)
            zz = z - tail * f
            for j, k in enumerate((-1, 0, 1)):
                rows[j].append(face_surface(xx + k * w, zz, off + (0.0008 if k == 0 else 0))[0])
        m.add(grid(rows, lambda a, b: uv("blood", 0.5 + 0.02 * a, 0.5 - 0.01 * b), outward=lambda p: (0, -1, 0)))
        face_drop(m, x + 0.0012 * math.sin(4.5), z - tail - r * 0.2, r * 0.48, off=off + 0.0003, n=10)


def arm_overlay(s):
    off = 0.0013
    m = Mesh()
    path = [arm_point(s, u) for u in ARM_U]
    r = [pl(ARM_R, u) + off for u in ARM_U]
    g = tube(path, r, r, 10, "skin", hint=(0, -1, 0), cap=False)
    for i, u in enumerate(ARM_U):
        v = 1.0 - 0.68 * min(1.0, max(0.0, u / 2.0))
        for c in range(11):
            g.t[i * 11 + c] = uv("arm_bl", c / 10, v)
    m.add(g)
    hand = hand_mesh(s, off)
    W = arm_path(s)[2]
    palm = palm_point(s)
    ax = (palm - W).normalized()
    side = ax.orthogonal().normalized()
    other = ax.cross(side)
    uvs = []
    for p in hand.v:
        q = p - palm
        ang = math.atan2(q.dot(other), q.dot(side)) / (2 * math.pi) + 0.5
        dist = min(1.0, max(0.0, (p - W).dot(ax) / 0.09))
        uvs.append(uv("arm_bl", 0.15 + 0.7 * ang, 0.13 - 0.10 * dist))
    hand.t = uvs
    m.add(hand)
    return m


def build_blood():
    PARTS["BloodLightBody"].add(shell(BODICE_LOFT, 0.0012, "bodice", "bodice_bl1"))
    PARTS["BloodHeavyBody"].add(shell(BODICE_LOFT, 0.0026, "bodice", "bodice_bl2"))
    PARTS["BloodHeavyBody"].add(shell(SLIP_LOFT, 0.0022, "slip", "slip_bl"))
    # round drops clinging to the soaked hem and under the chest splash
    for th, L in ((0.10, 0.028), (-0.42, 0.018), (0.55, 0.022), (-0.95, 0.030), (1.30, 0.020)):
        p = slip_point(th, SLIP_H, 0.003)
        teardrop(PARTS["BloodHeavyBody"], (p.x, p.y, SLIP_H - 0.008), L, 0.0062, skin="skirt")

    # light (cruel): a flick across her left cheek
    m = PARTS["BloodLightHead"]
    face_drop(m, 0.047, 1.331, 0.0058, tail=0.018)
    for x, z, r in ((0.036, 1.341, 0.0024), (0.059, 1.341, 0.0019), (0.060, 1.321, 0.0026), (0.033, 1.318, 0.0016),
                    (-0.048, 1.320, 0.0018)):
        face_drop(m, x, z, r, n=10)

    # heavy (snapped): the face splatter is painted into FaceUnhinged; the fringe and side locks get soaked here
    for piece in HAIR_GORE_PIECES:
        PARTS["BloodHeavyHead"].add(shell(piece, 0.0009, "hair", "hair_bl"))

    for s, name in ((1, "BloodHeavyArmL"), (-1, "BloodHeavyArmR")):
        m = PARTS[name]
        m.add(arm_overlay(s))
        palm = palm_point(s)
        for k, off_ in enumerate([Vector((-s * 0.010, -0.020, -0.030)), Vector((s * 0.004, 0.006, -0.028))]):
            teardrop(m, palm + off_, 0.040 + 0.022 * k, 0.0062, skin={"Hand" + ("L" if s > 0 else "R"): 1.0})


def stray_strands(m):
    """dishevelled locks across the face for the snapped state"""
    for i, (ctrl, w) in enumerate([
            ([(0.020, 1.474), (0.004, 1.428), (-0.010, 1.385), (-0.012, 1.345), (-0.028, 1.315), (-0.050, 1.303)], 0.0038),
            ([(0.038, 1.468), (0.070, 1.425), (0.071, 1.372), (0.064, 1.330), (0.046, 1.308), (0.034, 1.312)], 0.0033),
            ([(-0.050, 1.460), (-0.072, 1.410), (-0.066, 1.385), (-0.076, 1.350)], 0.0028)]):
        n = 16
        flat = catmull([(x, 0, z) for x, z in ctrl], n)
        path = []
        for k, p in enumerate(flat):
            t = k / (n - 1)
            off = lerp(0.020, 0.0065, min(1.0, t * 3)) + 0.004 * t ** 3
            path.append(face_surface(p.x, p.z, off)[0])
        lock(m, path, taper(n, w * 0.8, w, 0.0005, 0.35), taper(n, 0.0016, 0.0018, 0.0004), sides=6, vtop=0.9, vbot=0.35, u0=0.1 * i, u1=0.1 * i + 0.3)


# ============================================================================================ assemble
def assemble():
    global HAIR_ONLY
    body = part("Body", "", (0, 0, 0.80))
    head = part("Head", "Body", (0, 0.008, 1.268))
    armL = part("ArmL", "Body", arm_path(1)[0])
    armR = part("ArmR", "Body", arm_path(-1)[0])
    legL = part("LegL", "Body", (0.066, 0.004, 0.80))
    legR = part("LegR", "Body", (-0.066, 0.004, 0.80))
    slip = part("SlipSkirt", "Body", (0, 0, 0.965))
    skirt = part("Skirt", "Body", (0, 0, 0.965))
    apron = part("Apron", "Body", (0, -0.08, 0.93))
    cardigan = part("Cardigan", "Body", (0, 0, 1.11))
    sleeveL = part("SleeveL", "ArmL", arm_path(1)[0])
    sleeveR = part("SleeveR", "ArmR", arm_path(-1)[0])
    hairbow = part("HairBow", "Head", (0, -0.02, 1.47))
    faces = {n: part(n, "Head", (0, -0.09, 1.36)) for n in ("FaceSweet", "FacePout", "FaceSmirk", "FaceUnhinged")}
    part("BloodLightHead", "Head", (0, 0.008, 1.268))
    part("BloodLightBody", "Body", (0, 0, 0.80))
    part("BloodHeavyHead", "Head", (0, 0.008, 1.268))
    part("BloodHeavyBody", "Body", (0, 0, 0.80))
    part("BloodHeavyArmL", "ArmL", arm_path(1)[0])
    part("BloodHeavyArmR", "ArmR", arm_path(-1)[0])
    knife = part("Knife", "ArmR", grip_point(-1))

    build_head_skin(head)
    HAIR_ONLY = Mesh()
    build_hair_cap(HAIR_ONLY)
    build_bangs(HAIR_ONLY)
    build_side_locks(HAIR_ONLY)
    head.add(HAIR_ONLY)
    build_back_hair(head)
    build_tails(head)

    build_body(body)
    build_arm(armL, 1)
    build_arm(armR, -1)
    build_leg(legL, 1)
    build_leg(legR, -1)
    build_slip(slip)
    build_skirt(skirt)
    build_apron(apron)
    build_cardigan(cardigan)
    build_sleeve(sleeveL, 1)
    build_sleeve(sleeveR, -1)
    build_hair_bows(hairbow)
    for name, region in (("FaceSweet", "face_sweet"), ("FacePout", "face_pout"), ("FaceSmirk", "face_smirk"),
                         ("FaceUnhinged", "face_unhinged")):
        faces[name].add(face_patch(region))
    stray_strands(faces["FaceUnhinged"])
    build_knife(knife)
    build_blood()


def to_obj(v):
    return (v.x, v.z, -v.y)


def export():
    os.makedirs(OUT, exist_ok=True)
    lines = ["# Yumi - RepoModKit rig. Y-up, metres, faces +Z. Winding is CW-outward ON PURPOSE:",
             "# ObjLoader mirrors X and keeps the order, which makes these front faces in Unity."]
    base = 1
    for name, parent, pivot in ORDER:
        m = PARTS[name]
        lines.append("o " + name)
        for p in m.v:
            lines.append("v %.5f %.5f %.5f" % to_obj(p))
        for t in m.t:
            lines.append("vt %.5f %.5f" % t)
        for n in m.n:
            lines.append("vn %.4f %.4f %.4f" % to_obj(n))
        for a, b, c in m.f:
            tri = (a, c, b) if REVERSE_WINDING else (a, b, c)
            lines.append("f " + " ".join("%d/%d/%d" % (i + base, i + base, i + base) for i in tri))
        base += len(m.v)
    with open(os.path.join(OUT, "yumi.obj"), "w", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    parts = []
    for name, parent, p in ORDER:
        parts.append({"name": name, "parent": parent,
                      "pivot": [round(-p.x, 5) + 0.0, round(p.z, 5) + 0.0, round(-p.y, 5) + 0.0]})
    with open(os.path.join(OUT, "yumi_rig.json"), "w", newline="\n") as f:
        f.write('{"parts":[\n' + ",\n".join(json.dumps(p, separators=(",", ":")) for p in parts) + "\n]}\n")


def report():
    total = 0
    for name, _, _ in ORDER:
        m = PARTS[name]
        total += m.tris()
        print(f"  {name:16s} tris {m.tris():6d} verts {len(m.v):6d}")
    allv = [p for n, _, _ in ORDER for p in PARTS[n].v]
    base = [p for n, _, _ in ORDER if n != "Knife" for p in PARTS[n].v]
    print("TOTAL tris", total)
    print("z range all %.4f..%.4f   without knife top %.4f" % (min(p.z for p in allv), max(p.z for p in allv), max(p.z for p in base)))


def clearances():
    d = KNIFE_DIR
    G = grip_point(-1)
    print("knife dir", tuple(round(v, 3) for v in d), "grip", tuple(round(v, 3) for v in G))
    pommel = G - d * 0.15
    q = slip_point(math.atan2(pommel.x, -pommel.y), pommel.z)
    print("pommel", tuple(round(v, 3) for v in pommel), "radial clearance to slip", round(math.hypot(pommel.x, pommel.y) - math.hypot(q.x, q.y), 3))
    kv = PARTS["Knife"].v
    print("knife x %.2f..%.2f  y %.2f..%.2f  z %.2f..%.2f" % tuple(f(p[i] for p in kv) for i in range(3) for f in (min, max)))
    hi = [p for p in kv if p.x > -0.24]
    print("knife verts inboard of x=-0.24:", len(hi), "z", (round(min(p.z for p in hi), 3), round(max(p.z for p in hi), 3)) if hi else None)


if __name__ == "__main__":
    assemble()
    export()
    report()
    clearances()
