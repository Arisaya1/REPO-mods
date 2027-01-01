"""Toilet Frog prop generator.
Run: blender.exe -b --python assets/build_model.py          (add `-- --wip` to also save previews/wip_NN.png,
                                                             or `-- --blockout` for an untextured geometry check)
Writes assets/toiletfrog.obj + .png and previews/*.png, then checks the OBJ the way Kit/ObjLoader reads it.
Geometry is authored in OBJ space (Y up, front +Z, metres).
The OBJ's `f` lines are written with REVERSED vertex order (vn stay outward), because the loader
mirrors X and keeps the winding.
"""
import math
import os
import struct
import sys
import zlib

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OBJ_PATH = os.path.join(ROOT, "assets", "toiletfrog.obj")
PNG_PATH = os.path.join(ROOT, "assets", "toiletfrog.png")
PREV = os.path.join(ROOT, "previews")
SIZE = 1024
PAD = 6


def nz(v):
    v = np.asarray(v, float)
    return v / np.linalg.norm(v)


# ------------------------------------------------------------------ mesh builders
PARTS = []


def add_part(name, paint, verts, tris, uvs, rect, marks=None):
    """verts (V,3), tris (T,3), uvs (T,3,2) in 0..1 local, rect = atlas pixels (x0,y0,x1,y1), v-up."""
    verts = np.asarray(verts, float)
    tris = np.asarray(tris, int)
    uvs = np.asarray(uvs, float)
    a, b, c = verts[tris[:, 0]], verts[tris[:, 1]], verts[tris[:, 2]]
    if np.einsum("ij,ij->i", a, np.cross(b, c)).sum() < 0:  # make faces CCW-outward
        tris = tris[:, [0, 2, 1]]
        uvs = uvs[:, [0, 2, 1]]
    x0, y0, x1, y1 = rect
    uvs = np.stack([(x0 + PAD + uvs[..., 0] * (x1 - x0 - 2 * PAD)) / SIZE,
                    (y0 + PAD + uvs[..., 1] * (y1 - y0 - 2 * PAD)) / SIZE], axis=-1)
    PARTS.append(dict(name=name, paint=paint, verts=verts, tris=tris, uvs=uvs,
                      normals=corner_normals(verts, tris), marks=marks, rect=rect))


def corner_normals(verts, tris, crease_deg=62.0):
    """Angle-weighted smooth normals, split where faces meet sharper than crease_deg."""
    p = verts[tris]
    fn = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0])
    ln = np.linalg.norm(fn, axis=1, keepdims=True)
    fn = fn / np.maximum(ln, 1e-12)
    ang = np.zeros((len(tris), 3))
    for k in range(3):
        e1 = p[:, (k + 1) % 3] - p[:, k]
        e2 = p[:, (k + 2) % 3] - p[:, k]
        d = np.einsum("ij,ij->i", e1, e2) / np.maximum(np.linalg.norm(e1, axis=1) * np.linalg.norm(e2, axis=1), 1e-12)
        ang[:, k] = np.arccos(np.clip(d, -1, 1))
    around = {}
    for t, tri in enumerate(tris):
        for k in range(3):
            around.setdefault(tri[k], []).append((t, k))
    cos_c = math.cos(math.radians(crease_deg))
    out = np.zeros((len(tris), 3, 3))
    for t, tri in enumerate(tris):
        for k in range(3):
            n = np.zeros(3)
            for t2, k2 in around[tri[k]]:
                if fn[t] @ fn[t2] > cos_c:
                    n += fn[t2] * ang[t2, k2]
            out[t, k] = nz(n) if np.linalg.norm(n) > 1e-9 else fn[t]
    return out


def loft(name, paint, pole_a, rings, pole_b, rect):
    """Closed surface: pole -> rings (equal point count) -> pole. Watertight by construction."""
    rings = [np.asarray(r, float) for r in rings]
    n, k = len(rings[0]), len(rings)
    verts = np.vstack([pole_a] + rings + [pole_b])
    last = len(verts) - 1
    prof = [np.tile(pole_a, (n, 1))] + rings + [np.tile(pole_b, (n, 1))]
    d = [0.0]
    for a, b in zip(prof[:-1], prof[1:]):
        d.append(d[-1] + np.linalg.norm(b - a, axis=1).mean())
    vv = np.array(d) / d[-1]

    def ix(r, i):
        return 1 + r * n + (i % n)

    tris, uvs = [], []
    for i in range(n):
        u0, u1, um = i / n, (i + 1) / n, (i + 0.5) / n
        tris.append((0, ix(0, i + 1), ix(0, i)))
        uvs.append(((um, vv[0]), (u1, vv[1]), (u0, vv[1])))
        for r in range(k - 1):
            a, b = vv[r + 1], vv[r + 2]
            tris.append((ix(r, i), ix(r, i + 1), ix(r + 1, i + 1)))
            uvs.append(((u0, a), (u1, a), (u1, b)))
            tris.append((ix(r, i), ix(r + 1, i + 1), ix(r + 1, i)))
            uvs.append(((u0, a), (u1, b), (u0, b)))
        tris.append((ix(k - 1, i), ix(k - 1, i + 1), last))
        uvs.append(((u0, vv[k]), (u1, vv[k]), (um, vv[k + 1])))
    add_part(name, paint, verts, tris, uvs, rect, marks=vv)


def rrect(hw, hh, r, nc=6, ne=4):
    """Rounded rectangle outline, always 4*(nc+ne) points so rings match."""
    r = min(r, hw, hh)
    cx, cy = hw - r, hh - r
    pts = []

    def line(a, b):
        for i in range(ne):
            t = i / ne
            pts.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))

    def arc(ox, oy, a0):
        for i in range(nc):
            a = math.radians(a0 + 90 * i / nc)
            pts.append((ox + r * math.cos(a), oy + r * math.sin(a)))

    line((hw, -cy), (hw, cy))
    arc(cx, cy, 0)
    line((cx, hh), (-cx, hh))
    arc(-cx, cy, 90)
    line((-hw, cy), (-hw, -cy))
    arc(-cx, -cy, 180)
    line((-cx, -hh), (cx, -hh))
    arc(cx, -cy, 270)
    return pts


def slab(name, paint, cy, hw, hh, r, profile, z_back, z_front, rect):
    """Upright rounded slab; profile = [(inset, z), ...] from back to front."""
    rings = [[(x, cy + y, z) for x, y in rrect(hw - ins, hh - ins, max(r - ins, r * 0.35))] for ins, z in profile]
    loft(name, paint, (0, cy, z_back), rings, (0, cy, z_front), rect)


def ellipsoid(name, paint, c, radii, rect, axis=(0, 1, 0), seg=28, rings=14):
    g = nz(axis)
    up = np.array((0, 1.0, 0)) if abs(g[1]) < 0.95 else np.array((0, 0, 1.0))
    e1 = nz(np.cross(up, g))
    e2 = np.cross(g, e1)
    c = np.asarray(c, float)
    out = []
    for j in range(1, rings):
        la = -math.pi / 2 + math.pi * j / rings
        out.append([c + e1 * radii[0] * math.cos(la) * math.cos(t) + e2 * radii[1] * math.cos(la) * math.sin(t)
                    + g * radii[2] * math.sin(la) for t in np.arange(seg) * 2 * math.pi / seg])
    loft(name, paint, c - g * radii[2], out, c + g * radii[2], rect)


def torus(name, paint, c, axis, big, small, rect, seg=36, sides=8):
    g = nz(axis)
    e1 = nz(np.cross((0, 1.0, 0), g))
    e2 = np.cross(g, e1)
    verts = []
    for i in range(seg):
        t = 2 * math.pi * i / seg
        d = e1 * math.cos(t) + e2 * math.sin(t)
        for j in range(sides):
            p = 2 * math.pi * j / sides
            verts.append(np.asarray(c) + d * (big + small * math.cos(p)) + g * small * math.sin(p))
    tris, uvs = [], []
    for i in range(seg):
        for j in range(sides):
            q = [((i + di) % seg) * sides + (j + dj) % sides for di, dj in ((0, 0), (1, 0), (1, 1), (0, 1))]
            uv = [((i + di) / seg, (j + dj) / sides) for di, dj in ((0, 0), (1, 0), (1, 1), (0, 1))]
            tris += [(q[0], q[1], q[2]), (q[0], q[2], q[3])]
            uvs += [(uv[0], uv[1], uv[2]), (uv[0], uv[2], uv[3])]
    add_part(name, paint, verts, tris, uvs, rect)


def tube(name, paint, p0, p1, p2, r0, r1, rect, seg=14, rings=14):
    p0, p1, p2 = map(np.array, (p0, p1, p2))
    out, side = [], None
    for j in range(rings):
        t = j / (rings - 1)
        p = (1 - t) ** 2 * p0 + 2 * t * (1 - t) * p1 + t * t * p2
        tan = nz(2 * (1 - t) * (p1 - p0) + 2 * t * (p2 - p1))
        side = nz(np.cross((0, 1.0, 0), tan) if side is None else side - tan * (side @ tan))
        up = np.cross(tan, side)
        r = r1 + (r0 - r1) * (1 - t) ** 0.85
        out.append([p + (side * math.cos(a) + up * math.sin(a)) * r for a in np.arange(seg) * 2 * math.pi / seg])
    start = p0 - nz(p1 - p0) * r0 * 0.6
    end = p2 + nz(p2 - p1) * r1 * 1.1
    loft(name, paint, start, out, end, rect)


# ------------------------------------------------------------------ the model
def build_toilet():
    # bowl + pedestal as one oval lathe: (y, half-width x, half-depth z, centre z)
    prof = [(0.000, .170, .192, .02), (0.025, .182, .205, .02), (0.055, .158, .180, .02), (0.125, .118, .145, .02),
            (0.200, .130, .162, .028), (0.280, .208, .228, .045), (0.360, .262, .272, .055), (0.425, .276, .278, .055),
            (0.438, .297, .291, .055), (0.468, .306, .295, .055), (0.494, .295, .284, .055), (0.508, .268, .258, .055),
            (0.499, .238, .231, .055), (0.474, .221, .215, .055), (0.405, .204, .199, .055), (0.325, .160, .160, .052),
            (0.275, .092, .096, .045)]
    n = 56
    rings = []
    for y, rx, rz, zc in prof:
        ring = []
        for i in range(n):
            t = 2 * math.pi * i / n
            egg = 1 - 0.07 * max(math.sin(t), 0) ** 2
            ring.append((rx * egg * math.cos(t), y, zc + rz * math.sin(t)))
        rings.append(ring)
    loft("bowl", "bowl", (0, 0, .02), rings, (0, .262, .042), (0, 0, 1024, 384))

    # tank / raised lid: back face at z=-0.35, top at y=1.02
    slab("tank", "tank", 0.690, 0.250, 0.330, 0.085,
         [(.09, -.350), (.022, -.350), (.006, -.344), (0, -.330), (0, -.232), (.006, -.218), (.022, -.210), (.09, -.210)],
         -.350, -.210, (0, 384, 400, 672))
    slab("lid", "lid", 0.700, 0.188, 0.285, 0.075,
         [(.05, -.232), (0, -.222), (0, -.204), (.007, -.193), (.020, -.188), (.034, -.193), (.044, -.197), (.09, -.195)],
         -.232, -.195, (400, 384, 640, 672))

    # rear trunk that carries the tank (cross-section in XZ)
    trunk = [(0.000, .118, .108), (0.030, .124, .112), (0.085, .104, .100), (0.270, .116, .102), (0.385, .165, .110),
             (0.425, .172, .112), (0.445, .150, .100)]
    rings = [[(x, y, -.226 + z) for x, z in rrect(hw, hd, .07)] for y, hw, hd in trunk]
    loft("trunk", "trunk", (0, 0, -.226), rings, (0, .450, -.226), (704, 672, 864, 928))


HEAD_N = 56
A, C, ZC = 0.212, 0.170, -0.025


def lip_y(s):
    return 0.628 + (0.100 * s if s > 0 else 0.060 * s)


def build_head():
    """Upper jaw: dome above an arched lip, with a recessed mouth wall below it."""
    top = 0.862
    ts = [2 * math.pi * i / HEAD_N for i in range(HEAD_N)]
    rings = []
    for f in (0.86, 0.72, 0.57, 0.42, 0.28, 0.16, 0.07, 0.022):  # dome, top -> lip
        phi = f * math.pi / 2
        k = math.cos(phi) ** 0.72
        bulge = 1.0 + 0.018 * math.exp(-((f - 0.06) / 0.04) ** 2)
        ring = []
        for t in ts:
            yl = lip_y(math.sin(t))
            ring.append((A * k * bulge * math.cos(t), yl + (top - yl) * math.sin(phi) ** 0.92,
                         ZC + C * k * bulge * math.sin(t)))
        rings.append(ring)
    rings.append([(A * math.cos(t), lip_y(math.sin(t)), ZC + C * math.sin(t)) for t in ts])  # lip
    lip_index = len(rings)  # index into marks (pole is 0)
    bottom = 0.492
    # (x scale, z scale, fraction of the way down to the mouth floor)
    for sx, sz, f in ((.970, .935, .015), (.935, .780, .09), (.885, .600, .22), (.830, .500, .45),
                      (.760, .470, .75), (.650, .430, 1.02)):
        ring = []
        for t in ts:
            yl = lip_y(math.sin(t))
            ring.append((A * sx * math.cos(t), yl + (bottom - yl) * f, ZC + C * sz * math.sin(t)))
        rings.append(ring)
    loft("head", "head", (0, top, ZC), rings, (0, bottom - 0.015, ZC), (640, 384, 1024, 672))
    PARTS[-1]["lip"] = PARTS[-1]["marks"][lip_index]


def build_jaw():
    """Lower jaw: wide shallow dish with a thick rim, tipped towards the viewer."""
    a, c, n = 0.226, 0.188, 56
    prof = [(.45, -.126), (.74, -.100), (.92, -.058), (1.0, -.018), (1.0, .006), (.965, .023), (.905, .027),
            (.855, .017), (.815, -.004), (.700, -.026), (.500, -.041), (.260, -.050)]
    tilt = math.radians(17)
    R = np.array([[1, 0, 0], [0, math.cos(tilt), -math.sin(tilt)], [0, math.sin(tilt), math.cos(tilt)]])
    off = np.array((0, 0.550, 0.080))

    def tf(p):
        return R @ np.array(p) + off

    rings = [[tf((a * s * math.cos(t), y, c * s * math.sin(t))) for t in np.arange(n) * 2 * math.pi / n]
             for s, y in prof]
    loft("jaw", "jaw", tf((0, -.136, 0)), rings, tf((0, -.052, 0)), (0, 672, 384, 928))
    ellipsoid("belly", "belly", (0, .385, .045), (.140, .125, .088), (864, 800, 1024, 928))


def build_arms():
    for side, x0 in ((-1, 0), (1, 256)):
        tube("armR" if side > 0 else "armL", "arm",
             (side * .214, .540, .074), (side * .298, .540, .110), (side * .3835, .476, .158),
             .033, .0060, (x0, 928, x0 + 256, 1024))


EYE_R = 0.074


def build_eyes():
    for side, k in ((-1, 0), (1, 1)):
        c = np.array((side * .106, .851, .032))
        gaze = nz((-side * .03, .34, 1.0))
        ellipsoid("eye%d" % k, "eye", c, (EYE_R, EYE_R * 1.02, EYE_R * .94), (384 + 160 * k, 672, 544 + 160 * k, 928),
                  axis=gaze, seg=32, rings=18)
        PARTS[-1]["eye"] = (c, gaze)
        torus("lid%d" % k, "socket", c - gaze * .016, gaze, EYE_R * .975, .0095, (704 + 160 * k, 928, 864 + 160 * k, 1024))
        PARTS[-1]["eye"] = (c, gaze)
        # pupil looks inward; sit it on the eye's (slightly flattened) surface
        d = nz(gaze + np.array((-side * .25, .02, 0)))
        along = d @ gaze
        rad = 1.0 / math.sqrt((1 - along ** 2) / EYE_R ** 2 + along ** 2 / (EYE_R * .94) ** 2)
        pc = c + d * (rad - .0015)
        ellipsoid("pupil%d" % k, "pupil", pc, (.0175, .0175, .0065), (512 + 64 * k, 928, 576 + 64 * k, 1024),
                  axis=d, seg=18, rings=8)
        gl = pc + d * .0058 + np.array((-.0055, .0060, 0))
        ellipsoid("glint%d" % k, "glint", gl, (.0042, .0042, .0028), (640 + 32 * k, 928, 672 + 32 * k, 1024),
                  axis=d, seg=8, rings=6)


# ------------------------------------------------------------------ export
def export_obj():
    pools = ({}, {}, {})

    def idx(pool, vals, fmt):
        key = " ".join(fmt % (x + 0.0) for x in vals)
        return pool.setdefault(key, len(pool) + 1)

    faces = []
    for part in PARTS:
        for t, tri in enumerate(part["tris"]):
            f = ["%d/%d/%d" % (idx(pools[0], part["verts"][tri[k]], "%.6f"), idx(pools[1], part["uvs"][t, k], "%.6f"),
                               idx(pools[2], part["normals"][t, k], "%.4f")) for k in range(3)]
            faces.append("f %s %s %s" % (f[0], f[2], f[1]))  # reversed winding, see module docstring
    with open(OBJ_PATH, "w", newline="\n") as fh:
        fh.write("# Toilet Frog. Y up, front +Z, metres. Face order is reversed on purpose (runtime loader mirrors X).\n")
        fh.write("o ToiletFrog\n")
        for tag, pool in zip(("v", "vt", "vn"), pools):
            fh.writelines("%s %s\n" % (tag, key) for key in pool)
        fh.writelines(line + "\n" for line in faces)


# ------------------------------------------------------------------ texture
def to_blender(p):
    """OBJ space (Y up, +Z front) -> Blender (Z up, -Y front). A proper rotation, winding unchanged."""
    p = np.asarray(p)
    return np.stack([p[..., 0], -p[..., 2], p[..., 1]], axis=-1)


def new_mesh_object(name, verts, faces, loop_uvs, loop_normals, material):
    me = bpy.data.meshes.new(name)
    me.from_pydata(to_blender(verts).tolist(), [], np.asarray(faces).tolist())
    me.polygons.foreach_set("use_smooth", np.ones(len(faces), bool))
    uvl = me.uv_layers.new(name="UVMap")
    uvl.data.foreach_set("uv", np.asarray(loop_uvs, np.float32).ravel())
    me.normals_split_custom_set(to_blender(loop_normals).reshape(-1, 3).tolist())
    me.materials.append(material)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def bake_ao():
    img = bpy.data.images.new("ao", SIZE, SIZE, float_buffer=True)
    mat = bpy.data.materials.new("bake")
    mat.use_nodes = True
    node = mat.node_tree.nodes.new("ShaderNodeTexImage")
    node.image = img
    mat.node_tree.nodes.active = node
    off, verts, faces, uvs, nrms = 0, [], [], [], []
    for p in PARTS:
        verts.append(p["verts"])
        faces.append(p["tris"] + off)
        uvs.append(p["uvs"])
        nrms.append(p["normals"])
        off += len(p["verts"])
    ob = new_mesh_object("bakemesh", np.vstack(verts), np.vstack(faces), np.vstack(uvs), np.vstack(nrms), mat)
    bpy.ops.mesh.primitive_plane_add(size=4, location=(0, 0, -0.002))  # contact shadow on the floor
    floor = bpy.context.object
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 64
    if scene.world is None:
        scene.world = bpy.data.worlds.new("w")
    scene.world.light_settings.distance = 0.11
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.bake(type="AO", margin=0, use_clear=True)
    buf = np.empty(SIZE * SIZE * 4, np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.objects.remove(ob)
    bpy.data.objects.remove(floor)
    return buf.reshape(SIZE, SIZE, 4)[..., 0]


def vnoise(p, seed):
    i = np.floor(p).astype(np.int64)
    f = p - i
    f = f * f * (3 - 2 * f)

    def h(dx, dy, dz):
        q = np.sin((i[:, 0] + dx) * 127.1 + (i[:, 1] + dy) * 311.7 + (i[:, 2] + dz) * 74.7 + seed) * 43758.5453
        return q - np.floor(q)

    def lerp(a, b, t):
        return a + (b - a) * t

    return lerp(lerp(lerp(h(0, 0, 0), h(1, 0, 0), f[:, 0]), lerp(h(0, 1, 0), h(1, 1, 0), f[:, 0]), f[:, 1]),
                lerp(lerp(h(0, 0, 1), h(1, 0, 1), f[:, 0]), lerp(h(0, 1, 1), h(1, 1, 1), f[:, 0]), f[:, 1]), f[:, 2])


def rgb(r, g, b):
    return np.array((r, g, b), float) / 255.0


def mix(a, b, t):
    t = np.clip(t, 0, 1)
    return a + (b - a) * (t[:, None] if np.ndim(t) else t)


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def band(x, centre, width):
    return np.exp(-((x - centre) / width) ** 2)


LIGHT = nz((0.22, 0.82, 0.52))
VIEW = nz((0.0, 0.55, 0.83))
HALF = nz(LIGHT + VIEW)


def paint(part, P, N, u, v):
    """Return (colour, ao strength) for texels of one part."""
    kind, m = part["paint"], part["marks"]
    n = len(P)
    base = np.zeros((n, 3))
    x, y, z = P[:, 0], P[:, 1], P[:, 2]
    spec_amt, spec_pow, ao_k, line = 0.0, 30, 0.62, np.zeros(n)
    ink = rgb(30, 24, 18)

    if kind == "bowl":
        base[:] = rgb(112, 138, 104)
        base = mix(base, rgb(80, 108, 92), smooth(.30, .08, y))
        base = mix(base, rgb(156, 174, 124), band(y, .500, .022))                 # pale rim top
        inner = smooth(m[13] - .012, m[14] + .004, v)
        depth = mix(np.tile(rgb(74, 100, 84), (n, 1)), rgb(22, 34, 32), smooth(.47, .30, y))
        base = base * (1 - inner[:, None]) + depth * inner[:, None]
        line = np.maximum.reduce([band(v, m[8], .011), .9 * band(v, m[14], .009), .8 * band(v, m[2] + .004, .012),
                                  .5 * band(v, (m[10] + m[11]) / 2 - .012, .005)])
        spec_amt, spec_pow = .22, 26
    elif kind == "tank":
        base = mix(np.tile(rgb(92, 120, 82), (n, 1)), rgb(158, 170, 106), smooth(.40, 1.02, y))
        side = smooth(.80, .35, np.abs(N[:, 2]))
        base = mix(base, rgb(84, 112, 88), side * smooth(.9, .5, N[:, 1]))
        line = np.maximum(.92 * band(N[:, 2], .68, .16) * (z > -.27), .6 * band(y, .452, .008))
        spec_amt, spec_pow = .12, 18
    elif kind == "lid":
        base = mix(np.tile(rgb(112, 134, 82), (n, 1)), rgb(176, 184, 114), smooth(.42, .98, y))
        ridge = smooth(.135, .165, np.abs(x)) * (z > -.20)
        base = mix(base, rgb(188, 196, 134), ridge * .55)
        outer = smooth(.86, .97, np.maximum(np.abs(x) / .188, np.abs(y - .700) / .285))
        line = np.maximum(outer * (z > -.215), .28 * band(v, (m[6] + m[7]) / 2, .012))
        spec_amt, spec_pow = .14, 22
    elif kind == "trunk":
        base[:] = rgb(78, 102, 82)
        line = .5 * band(y, .035, .008)
    elif kind == "head":
        lip = part["lip"]
        base[:] = rgb(140, 62, 32)
        base = mix(base, rgb(84, 40, 26), smooth(.10, .21, np.abs(x)))
        base = mix(base, rgb(170, 82, 36), smooth(.66, .80, y))
        fore = np.exp(-((x / .060) ** 2 + ((y - .820) / .085) ** 2)) * smooth(-.04, .06, z)
        base = mix(base, rgb(222, 164, 70), fore)
        base = mix(base, rgb(178, 62, 36), .7 * np.exp(-(((np.abs(x) - .12) / .05) ** 2 + ((y - .72) / .04) ** 2)))
        mouth = smooth(lip - .002, lip + .006, v)
        floor_t = smooth(.70, .57, y)
        inside = mix(np.tile(rgb(48, 22, 18), (n, 1)), rgb(70, 36, 26), floor_t)
        inside = mix(inside, rgb(40, 16, 15), band(v, lip + .06, .045))
        base = base * (1 - mouth[:, None]) + inside * mouth[:, None]
        base = mix(base, rgb(206, 120, 76), .85 * band(v, lip - .018, .0085) * smooth(-.1, .08, z))  # upper lip
        line = np.maximum(band(v, lip + .004, .012), .5 * band(v, lip - .034, .006))
        spec_amt, spec_pow = .24 * (1 - mouth), 30
        ao_k = .50
    elif kind == "jaw":
        base = mix(np.tile(rgb(96, 44, 26), (n, 1)), rgb(146, 68, 34), smooth(m[2], m[4], v))
        rim = smooth(m[4] - .02, m[4] + .01, v) * smooth(m[9] - .004, m[8], v)
        base = mix(base, rgb(168, 94, 48), rim)
        inside = smooth(m[8] - .006, m[9], v)
        r = np.sqrt((x / .18) ** 2 + ((z - .07) / .15) ** 2)
        dish = mix(np.tile(rgb(46, 26, 20), (n, 1)), rgb(76, 42, 28), smooth(.35, 1.0, r))
        base = base * (1 - inside[:, None]) + dish * inside[:, None]
        base = mix(base, rgb(208, 138, 84), .6 * band(v, m[6] - .006, .006) * smooth(.02, .2, z))
        line = np.maximum.reduce([band(v, m[9] - .006, .012), .9 * band(v, m[4] - .012, .009), .6 * band(v, m[2], .012)])
        spec_amt, spec_pow = .16 * (1 - inside), 24
        ao_k = .55
    elif kind == "belly":
        base[:] = rgb(104, 48, 28)
    elif kind == "arm":
        base = mix(np.tile(rgb(150, 66, 34), (n, 1)), rgb(98, 36, 24), smooth(.25, .95, v))
        base = mix(base, rgb(196, 110, 56), smooth(.55, .95, N[:, 1]) * .7)
        line = np.maximum(.7 * band(np.abs(x), .212, .006), .6 * smooth(-.35, -.8, N[:, 1]))
        spec_amt, spec_pow = .25, 30
        ao_k = .5
    elif kind == "eye":
        c, gaze = part["eye"]
        d = P - c
        d /= np.linalg.norm(d, axis=1, keepdims=True)
        base = mix(np.tile(rgb(182, 198, 184), (n, 1)), rgb(246, 248, 222), smooth(-.45, .55, d[:, 1] * .9 + d[:, 2] * .2))
        hi = np.exp(-np.sum((d - nz((-.30, .80, .50))) ** 2, axis=1) / .075)
        base = mix(base, rgb(255, 255, 244), hi)
        front = d @ gaze
        base = mix(base, rgb(118, 136, 122), smooth(.45, -.05, front))
        line = band(front, -.06, .15)
        shade = .93 + .09 * np.clip(N @ LIGHT, -1, 1)
        col = base * shade[:, None]
        col = mix(col, ink, line * .9)
        return col, .22
    elif kind == "socket":
        c, gaze = part["eye"]
        base[:] = rgb(62, 30, 20)
        base = mix(base, rgb(132, 68, 32), smooth(.45, .95, N[:, 1]))
        d = P - c - np.outer((P - c) @ gaze, gaze)
        inner = smooth(EYE_R * 1.05, EYE_R * .98, np.linalg.norm(d, axis=1))
        line = inner * .95
        spec_amt, ao_k = .15, .35
    elif kind == "pupil":
        base[:] = rgb(20, 24, 20)
        base = mix(base, rgb(66, 74, 52), smooth(.2, -.8, N[:, 1]) * .7)
        return base, 0.0
    elif kind == "glint":
        base[:] = rgb(208, 222, 205)
        return base, 0.0

    # painted key light: warm on top, cool shadow underneath
    d = np.clip(N @ LIGHT, -1, 1)
    shade = .84 + .25 * d
    col = base * shade[:, None]
    col = mix(col, col * np.array((.80, .90, 1.02)), smooth(.2, -.6, d))
    spec = np.clip(N @ HALF, 0, 1) ** spec_pow * spec_amt
    col = col + spec[:, None] * np.array((1.0, .95, .74))
    # brush strokes: stretched value noise, kept subtle
    stroke = vnoise(P * np.array((34.0, 11.0, 34.0)), 3.1) - .5
    broad = vnoise(P * 9.0, 11.7) - .5
    grain = vnoise(P * 95.0, 5.3) - .5
    col = col * (1 + .11 * stroke + .09 * broad + .04 * grain)[:, None]
    col = mix(col, ink, line * .88)
    return col, ao_k


def make_texture(ao):
    canvas = np.zeros((SIZE, SIZE, 3))
    cover = np.zeros((SIZE, SIZE), bool)
    for part in PARTS:
        px, py, pos, nor, atlas = [], [], [], [], []
        for t, tri in enumerate(part["tris"]):
            q = part["uvs"][t] * SIZE - 0.5
            lo = np.floor(q.min(0)).astype(int) - 1
            hi = np.ceil(q.max(0)).astype(int) + 1
            gx, gy = np.meshgrid(np.arange(lo[0], hi[0] + 1), np.arange(lo[1], hi[1] + 1))
            gx, gy = gx.ravel(), gy.ravel()
            (ax, ay), (bx, by), (cx, cy) = q
            den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(den) < 1e-9:
                continue
            l0 = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / den
            l1 = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / den
            l = np.stack([l0, l1, 1 - l0 - l1], 1)
            ok = (l.min(1) >= -1e-4) & (gx >= 0) & (gx < SIZE) & (gy >= 0) & (gy < SIZE)
            if not ok.any():
                continue
            l, gx, gy = l[ok], gx[ok], gy[ok]
            px.append(gx)
            py.append(gy)
            pos.append(l @ part["verts"][tri])
            nor.append(l @ part["normals"][t])
            # atlas uv per texel; turned back into local (0..1) surface params below
            atlas.append(l @ part["uvs"][t])
        px, py = np.concatenate(px), np.concatenate(py)
        P, N = np.vstack(pos), np.vstack(nor)
        N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-9)
        U, V = np.vstack(atlas).T
        rx0, ry0, rx1, ry1 = part["rect"]
        U = (U * SIZE - rx0 - PAD) / (rx1 - rx0 - 2 * PAD)
        V = (V * SIZE - ry0 - PAD) / (ry1 - ry0 - 2 * PAD)
        col, ao_k = paint(part, P, N, U, V)
        col *= (1 - ao_k * (1 - np.clip(ao[py, px], 0, 1)))[:, None]
        canvas[py, px] = col
        cover[py, px] = True

    # lift the darks a little so it stays readable in a dim level
    canvas = np.clip(canvas, 0, 1) ** 0.95
    canvas[~cover] = 0
    for _ in range(10):  # dilate islands to stop mip bleeding
        acc = np.zeros_like(canvas)
        cnt = np.zeros(cover.shape)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            cm = np.roll(cover, (dy, dx), (0, 1))
            acc += np.roll(canvas, (dy, dx), (0, 1)) * cm[..., None]
            cnt += cm
        new = ~cover & (cnt > 0)
        canvas[new] = acc[new] / cnt[new][:, None]
        cover |= new
    canvas[~cover] = rgb(100, 110, 80)
    write_png(PNG_PATH, (canvas * 255 + 0.5).astype(np.uint8))


def write_png(path, img_bottom_up):
    h, w, _ = img_bottom_up.shape
    raw = b"".join(b"\x00" + row.tobytes() for row in img_bottom_up[::-1])

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))

    with open(path, "wb") as fh:
        fh.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
                 + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


# ------------------------------------------------------------------ verification (reads the file back)
def read_like_loader(path):
    """Port of Kit/ObjLoader: mirror X on v and vn, keep face order, fan-triangulate."""
    v, vt, vn, tris, groups = [], [], [], [], []
    with open(path) as fh:
        for line in fh:
            p = line.split()
            if not p:
                continue
            if p[0] == "v":
                v.append([float(a) for a in p[1:4]])
            elif p[0] == "vt":
                vt.append([float(a) for a in p[1:3]])
            elif p[0] == "vn":
                vn.append([float(a) for a in p[1:4]])
            elif p[0] in ("o", "g"):
                groups.append(line[2:].strip())
            elif p[0] == "f":
                f = [tuple(int(s) - 1 for s in q.split("/")) for q in p[1:]]
                for k in range(1, len(f) - 1):
                    tris.append((f[0], f[k], f[k + 1]))
    v, vt, vn, tris = np.array(v), np.array(vt), np.array(vn), np.array(tris)
    mirror = np.array((-1.0, 1.0, 1.0))
    return v, v * mirror, vt, vn * mirror, tris, groups


def backface_hits(verts, faces, directions=120, grid=90):
    """Cast parallel rays from all round; count first hits that a backface-culling renderer would drop."""
    bvh = BVHTree.FromPolygons([Vector(p) for p in verts], faces.tolist())
    p = verts[faces]
    fn = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0])
    fn /= np.maximum(np.linalg.norm(fn, axis=1, keepdims=True), 1e-12)
    centre = (verts.max(0) + verts.min(0)) / 2
    bad = total = 0
    for k in range(directions):
        zz = 1 - 2 * (k + .5) / directions
        a = k * 2.399963
        d = np.array((math.sqrt(1 - zz * zz) * math.cos(a), zz, math.sqrt(1 - zz * zz) * math.sin(a)))
        e1 = nz(np.cross(d, (0.31, 0.9, 0.17)))
        e2 = np.cross(d, e1)
        for s in np.linspace(-.72, .72, grid):
            for t in np.linspace(-.72, .72, grid):
                o = centre - d * 3 + e1 * s + e2 * t
                hit = bvh.ray_cast(Vector(o), Vector(d))
                if hit[2] is not None:
                    total += 1
                    if fn[hit[2]] @ d > 0.02:
                        bad += 1
    return bad, total


def verify():
    vraw, u, vt, un, tris, groups = read_like_loader(OBJ_PATH)
    faces = tris[..., 0]
    p = u[faces]
    front = np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0])  # Unity front-face normal
    agree = np.einsum("ij,ij->i", front, un[tris[..., 2]].mean(1))
    # components by shared position index
    parent = list(range(len(u)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for a, b, c in faces:
        parent[find(a)] = find(b)
        parent[find(b)] = find(c)
    comp = np.array([find(f[0]) for f in faces])
    edges = {}
    for f in faces:
        for a, b in ((f[0], f[1]), (f[1], f[2]), (f[2], f[0])):
            edges[(a, b)] = edges.get((a, b), 0) + 1
    open_edges = sum(1 for (a, b), c in edges.items() if c != 1 or edges.get((b, a), 0) != 1)
    vols = [np.einsum("ij,ij->i", p[comp == c][:, 0], np.cross(p[comp == c][:, 1], p[comp == c][:, 2])).sum() / 6
            for c in np.unique(comp)]
    bad, total = backface_hits(u, faces)
    ctl_bad, ctl_total = backface_hits(u, faces[:, ::-1], directions=12, grid=40)
    lo, hi = vraw.min(0), vraw.max(0)
    used = len({tuple(c) for t in tris for c in t})
    print("=== VERIFY (file read back the loader's way) ===")
    print("groups:", groups)
    print("tris:", len(tris), "loader verts:", used, "v/vt/vn:", len(u), len(vt), len(un))
    print("bbox min:", lo.round(4).tolist(), "max:", hi.round(4).tolist(), "size XYZ:", (hi - lo).round(4).tolist())
    print("uv range:", vt.min(0).round(4).tolist(), vt.max(0).round(4).tolist())
    print("tris whose culled-front disagrees with vn:", int((agree <= 0).sum()))
    print("closed components:", len(vols), "non-manifold edges:", open_edges, "with volume <= 0:", sum(v <= 0 for v in vols))
    print("ray test: back-face first hits %d of %d" % (bad, total))
    print("negative control (winding un-reversed): back-face first hits %d of %d" % (ctl_bad, ctl_total))
    ok = (groups == ["ToiletFrog"] and (agree > 0).all() and open_edges == 0 and all(v > 0 for v in vols)
          and bad / total < 1e-4 and ctl_bad / ctl_total > 0.95)
    print("WINDING CHECK:", "PASS" if ok else "FAIL")


# ------------------------------------------------------------------ previews
def textured_material(image):
    mat = bpy.data.materials.new("toiletfrog")
    mat.use_nodes = True
    mat.use_backface_culling = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    tex.extension = "EXTEND"
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.75  # Standard shader smoothness 0.25
    bsdf.inputs["Specular IOR Level"].default_value = 0.3
    return mat


def flat_material(name, colour):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*colour, 1)
    mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    return mat


def box(name, centre, size, mat):
    bpy.ops.mesh.primitive_cube_add(size=1, location=to_blender(np.array(centre, float)).tolist())
    ob = bpy.context.object
    ob.name = name
    ob.scale = (size[0], size[2], size[1])
    ob.data.materials.append(mat)
    return ob


def aim(cam, pos, target):
    cam.location = to_blender(np.array(pos, float)).tolist()
    direction = Vector(to_blender(np.array(target, float)).tolist()) - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def previews():
    os.makedirs(PREV, exist_ok=True)
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.view_settings.view_transform = "Standard"
    scene.render.image_settings.file_format = "PNG"
    scene.world = bpy.data.worlds.new("preview")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (.16, .17, .19, 1)

    vraw, u, vt, un, tris, _ = read_like_loader(OBJ_PATH)
    mat = textured_material(bpy.data.images.load(PNG_PATH))
    uvs = vt[tris[..., 1]]
    # as authored: standard winding (file order reversed back)
    authored = new_mesh_object("authored", vraw, tris[:, ::-1, 0], uvs[:, ::-1],
                               (un * np.array((-1, 1, 1)))[tris[:, ::-1, 2]], mat)
    # exactly the loader: X mirrored, file winding kept, back faces culled
    loader = new_mesh_object("loader", u, tris[..., 0], uvs, un[tris[..., 2]], mat)

    grey = [flat_material("refA", (.22, .30, .42)), flat_material("refB", (.34, .44, .58))]
    ref = [box("ref%d" % i, (0, h0 + h / 2, 0), (.36, h, .22), grey[i % 2])
           for i, (h0, h) in enumerate(((0, .5), (.5, .5), (1.0, .5), (1.5, .2)))]
    ref_y = [ob.location.z for ob in ref]
    floor = box("floor", (0, -.026, 0), (8, .05, 8), flat_material("floor", (.055, .065, .06)))

    for name, rot, energy in (("key", (40, 0, 25), 2.6), ("fill", (65, 0, -55), 0.9), ("rim", (-50, 0, 10), 0.8)):
        light = bpy.data.lights.new(name, "SUN")
        light.energy = energy
        light.angle = math.radians(20)
        light.use_shadow = name == "key"
        light.shadow_maximum_resolution = 0.0004  # avoids shadow acne on the pedestal in EEVEE
        ob = bpy.data.objects.new(name, light)
        ob.rotation_euler = [math.radians(a) for a in rot]
        scene.collection.objects.link(ob)

    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam

    def shot(name, pos, target, ref_at, ortho=None, lens=50, res=(1000, 1000), model=authored):
        authored.hide_render = model is not authored
        loader.hide_render = model is not loader
        for ob, h in zip(ref, ref_y):
            ob.hide_render = ref_at is None
            if ref_at is not None:
                loc = to_blender(np.array((ref_at[0], 0, ref_at[1]), float))
                ob.location = (loc[0], loc[1], h)
        cam.data.type = "ORTHO" if ortho else "PERSP"
        if ortho:
            cam.data.ortho_scale = ortho
        cam.data.lens = lens
        aim(cam, pos, target)
        scene.render.resolution_x, scene.render.resolution_y = res
        scene.render.filepath = os.path.join(PREV, name)
        bpy.ops.render.render(write_still=True)

    shot("front.png", (.28, .87, 4), (.28, .87, 0), (.85, 0), ortho=1.95)
    shot("side.png", (4, .87, -.28), (0, .87, -.28), (0, -.90), ortho=1.95)
    shot("persp.png", (-1.55, 1.85, 2.75), (.25, .80, 0), (.82, -.12), lens=55)
    shot("loader_front.png", (.28, .87, 4), (.28, .87, 0), (.85, 0), ortho=1.95, model=loader)
    shot("high.png", (0, 1.95, 1.62), (0, .60, .02), None, lens=75, res=(850, 1100))
    if "--wip" in sys.argv:
        shot(next_wip(), (-.55, 1.75, 1.85), (0, .58, 0), None, lens=70, res=(900, 1000))


# ------------------------------------------------------------------ work-in-progress renders
def next_wip():
    os.makedirs(PREV, exist_ok=True)
    n = 1
    while os.path.exists(os.path.join(PREV, "wip_%02d.png" % n)):
        n += 1
    return "wip_%02d.png" % n


def blockout():
    """Flat-colour look at the raw geometry, before any texture exists."""
    colours = {"bowl": (.25, .36, .24), "tank": (.36, .44, .22), "lid": (.46, .54, .27), "trunk": (.2, .29, .22),
               "head": (.42, .12, .03), "jaw": (.33, .10, .03), "belly": (.16, .05, .02), "arm": (.5, .12, .03),
               "eye": (.82, .86, .68), "socket": (.14, .04, .02), "pupil": (0, 0, 0), "glint": (1, 1, 1)}
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.view_settings.view_transform = "Standard"
    sh = scene.display.shading
    sh.light, sh.color_type, sh.show_cavity, sh.show_object_outline = "STUDIO", "MATERIAL", True, True
    mats = {}
    for k, c in colours.items():
        mats[k] = bpy.data.materials.new(k)
        mats[k].diffuse_color = (*c, 1)
    for p in PARTS:
        uvs = p["uvs"]
        new_mesh_object(p["name"], p["verts"], p["tris"], uvs, p["normals"], mats[p["paint"]])
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam.data.lens = 70
    scene.render.resolution_x, scene.render.resolution_y = 1400, 800
    # two views side by side: render each, then stitch
    shots = []
    for pos in ((0, 2.05, 1.75), (-1.75, 1.25, 1.95)):
        aim(cam, pos, (0, .55, 0))
        scene.render.resolution_x, scene.render.resolution_y = 750, 900
        tmp = os.path.join(PREV, "_tmp%d.png" % len(shots))
        scene.render.filepath = tmp
        bpy.ops.render.render(write_still=True)
        img = bpy.data.images.load(tmp)
        buf = np.empty(750 * 900 * 4, np.float32)
        img.pixels.foreach_get(buf)
        shots.append(buf.reshape(900, 750, 4)[..., :3].copy())
        bpy.data.images.remove(img)
        os.remove(tmp)
    name = next_wip()
    write_png(os.path.join(PREV, name), (np.hstack(shots) * 255 + .5).astype(np.uint8))
    print("WIP:", name)


# ------------------------------------------------------------------ main
if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    build_toilet()
    build_head()
    build_jaw()
    build_arms()
    build_eyes()
    if "--blockout" in sys.argv:
        blockout()
    else:
        export_obj()
        make_texture(bake_ao())
        verify()
        previews()
    print("DONE")
