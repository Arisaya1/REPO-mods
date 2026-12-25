"""SemiBot Curves: deterministic asset + preview builder (Blender 5.x CLI).

    blender -b --factory-startup --python tools/build_curves.py            # assets + all previews
    blender -b --factory-startup --python tools/build_curves.py -- --wip   # previews/wip_front.png only

Geometry is authored in the FINAL UNITY space of SPEC.md (+Z out of the body, +Y up, pivot 0).
The OBJ stores X negated, with `vn` outward and `f` winding reversed versus a normal OBJ, so that
RepoModKit.ObjLoader (mirrors X, keeps winding) yields outward-facing meshes.  A normal OBJ viewer
will therefore show the file inside-out; that is intentional.  Previews re-read the file the way the
loader does and render with backface culling.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "assets")
PREVIEWS = os.path.join(ROOT, "previews")
OBJ_PATH = os.path.join(ASSETS, "curves.obj")
PNG_PATH = os.path.join(ASSETS, "curves.png")
RIG_PATH = os.path.join(ASSETS, "curves_rig.json")
WIP = "--wip" in sys.argv

GROUPS = ("BreastL", "BreastR", "ButtL", "ButtR")
SEG = 32            # around each shell; divisible by 4 so top/bottom/sides have vertex columns
DOME_RINGS = 14     # evenly spaced by arc length between the collar and the tip

# Root collar ("gasket") shared by all shells: (radius multiplier, z metres, texture v)
COLLAR = [
    (0.600, -0.034, 0.040),   # flat back cap, sunk into the torso to hide gaps on a curved body
    (0.900, -0.029, 0.080),
    (1.085, -0.014, 0.120),
    (1.155, -0.002, 0.150),   # flange: wider than the shell root, so it reads as a rim head-on
    (1.155,  0.011, 0.210),
    (1.105,  0.021, 0.240),
    (0.950,  0.018, 0.270),   # shadow groove between flange and shell
]
V_DOME = 0.300

# Shells are authored once (lat = +1 means "outer side is local +X") and mirrored for the partner.
BREAST = dict(
    depth=0.220, rx=0.102, ry=0.101, power=2.45, z0=0.024,
    tip=(0.014, -0.028),                  # teardrop: apex sits low and slightly outward
    a_top=1.02, a_bot=0.76, a_in=0.86, a_out=0.82, a_tip=0.86,   # <1 = fuller curve
    swell_top=0.015, swell_bot=0.250, swell_in=0.075, swell_out=0.140, shift_pow=1.5,
)
BUTT = dict(
    depth=0.250, rx=0.114, ry=0.121, power=2.50, z0=0.024,
    tip=(0.008, -0.022),
    a_top=0.90, a_bot=0.70, a_in=0.76, a_out=0.80, a_tip=0.80,
    swell_top=0.110, swell_bot=0.270, swell_in=0.140, swell_out=0.190, shift_pow=1.4,
)
# name -> (shape, mirrored).  SPEC mounts butts with yaw 180, which flips which local side is outer.
PARTS = {
    "BreastL": (BREAST, True),    # outer side = local -X
    "BreastR": (BREAST, False),   # outer side = local +X
    "ButtL":   (BUTT, False),     # outer side = local +X (world -X after yaw 180)
    "ButtR":   (BUTT, True),
}


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def outline(theta, shape, scale=1.0):
    """Superellipse root outline: a soft molded shape rather than a circle."""
    c, s, n = math.cos(theta), math.sin(theta), shape["power"]
    k = (abs(c) ** n + abs(s) ** n) ** (-1.0 / n)
    return shape["rx"] * c * k * scale, shape["ry"] * s * k * scale


def dome_point(shape, theta, t):
    c, s = math.cos(theta), math.sin(theta)
    vertical = lerp(shape["a_bot"], shape["a_top"], smooth((s + 1.0) * 0.5))
    side = shape["a_out"] if c > 0 else shape["a_in"]
    exponent = lerp(vertical, side, c * c)
    exponent = lerp(exponent, shape["a_tip"], t * t)
    phi = t * math.pi * 0.5
    radial = lerp(0.965, 1.0, smooth(t * 4.0)) * max(0.0, math.cos(phi)) ** exponent
    # ball-in-socket swell: the shell rolls out past its gasket, most strongly underneath
    vert = shape["swell_top"] if s > 0 else shape["swell_bot"]
    swell = lerp(0.0, vert, s * s) + lerp(0.0, shape["swell_out"] if c > 0 else shape["swell_in"], c * c)
    radial *= 1.0 + swell * math.sin(math.pi * t ** 0.72) ** 2
    x, y = outline(theta, shape, radial)
    shift = math.sin(phi) ** shape["shift_pow"]
    z = shape["z0"] + (shape["depth"] - shape["z0"]) * math.sin(phi)
    return (x + shape["tip"][0] * shift, y + shape["tip"][1] * shift, z)


def ring_parameters(shape):
    """t values giving roughly even ring spacing along the surface."""
    ts = np.linspace(0.0, 1.0, 1200)
    thetas = [2.0 * math.pi * j / 8 for j in range(8)]
    pts = np.array([[dome_point(shape, th, float(t)) for th in thetas] for t in ts])
    step = np.linalg.norm(np.diff(pts, axis=0), axis=2).mean(axis=1)
    arc = np.concatenate([[0.0], np.cumsum(step)])
    arc /= arc[-1]
    return [float(np.interp(i / DOME_RINGS, arc, ts)) for i in range(DOME_RINGS)]


def build_shell(shape, mirrored):
    """Closed mesh in Unity space: one UV per vertex, so there are no split seams or split poles.
    cross(b - a, c - a) of every triangle points outward (Unity's front-face convention)."""
    thetas = [-math.pi * 0.5 + 2.0 * math.pi * j / SEG for j in range(SEG)]
    us = [min(j, SEG - j) / (SEG * 0.5) for j in range(SEG)]   # 0 bottom .. 1 top, mirrored
    rings = []
    for scale, z, v in COLLAR:
        rings.append([((*outline(th, shape, scale), z), (us[j], v)) for j, th in enumerate(thetas)])
    for i, t in enumerate(ring_parameters(shape)):
        v = V_DOME + (1.0 - V_DOME) * i / DOME_RINGS
        rings.append([(dome_point(shape, th, t), (us[j], v)) for j, th in enumerate(thetas)])

    verts, uvs = [(0.0, 0.0, COLLAR[0][1])], [(0.5, 0.0)]
    for ring in rings:
        for p, uv in ring:
            verts.append(p)
            uvs.append(uv)
    tip = len(verts)
    verts.append((shape["tip"][0], shape["tip"][1], shape["depth"]))
    uvs.append((0.5, 1.0))

    idx = lambda k, j: 1 + k * SEG + (j % SEG)
    tris = [(0, idx(0, j + 1), idx(0, j)) for j in range(SEG)]
    for k in range(len(rings) - 1):
        for j in range(SEG):
            a, b, c, d = idx(k, j), idx(k, j + 1), idx(k + 1, j + 1), idx(k + 1, j)
            tris += [(a, b, c), (a, c, d)]
    last = len(rings) - 1
    tris += [(idx(last, j), idx(last, j + 1), tip) for j in range(SEG)]

    verts = np.array(verts, dtype=float)
    if mirrored:
        verts[:, 0] *= -1.0
        tris = [(a, c, b) for a, b, c in tris]

    normals = np.zeros_like(verts)
    for a, b, c in tris:
        n = np.cross(verts[b] - verts[a], verts[c] - verts[a])
        for i in (a, b, c):
            normals[i] += n
    normals /= np.linalg.norm(normals, axis=1)[:, None]
    return verts, np.array(uvs), normals, tris


def export_obj(meshes):
    lines = [
        "# SemiBot Curves - generated by tools/build_curves.py",
        "# For RepoModKit.ObjLoader: X negated, vn outward, face winding reversed vs. a normal OBJ.",
    ]
    base = 1
    for name in GROUPS:
        verts, uvs, normals, tris = meshes[name]
        lines.append("o " + name)
        lines += ["v %.6f %.6f %.6f" % (-p[0] + 0.0, p[1], p[2]) for p in verts]
        lines += ["vt %.6f %.6f" % (uv[0], uv[1]) for uv in uvs]
        lines += ["vn %.6f %.6f %.6f" % (-n[0] + 0.0, n[1], n[2]) for n in normals]
        lines += ["f " + " ".join("%d/%d/%d" % ((i + base,) * 3) for i in tri) for tri in tris]
        base += len(verts)
    with open(OBJ_PATH, "w", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    rig = {"parts": [{"name": n, "parent": "", "pivot": [0, 0, 0]} for n in GROUPS]}
    with open(RIG_PATH, "w", newline="\n") as f:
        json.dump(rig, f, separators=(",", ":"))


def load_like_kit(path):
    """Mirror of RepoModKit.ObjLoader.LoadObjGroups (X mirrored, winding untouched)."""
    v, vt, vn, groups, current = [], [], [], {}, ""
    with open(path) as f:
        for line in f:
            p = line.split()
            if not p or p[0].startswith("#"):
                continue
            if p[0] == "v":
                v.append((-float(p[1]), float(p[2]), float(p[3])))
            elif p[0] == "vt":
                vt.append((float(p[1]), float(p[2])))
            elif p[0] == "vn":
                vn.append((-float(p[1]), float(p[2]), float(p[3])))
            elif p[0] in ("o", "g"):
                current = line[2:].strip()
                groups.setdefault(current, [])
            elif p[0] == "f":
                c = [tuple(int(s) - 1 for s in item.split("/")) for item in p[1:]]
                for k in range(1, len(c) - 1):
                    groups[current].append((c[0], c[k], c[k + 1]))
    out = {}
    for name, faces in groups.items():
        cache, verts, uvs, normals, tris = {}, [], [], [], []
        for face in faces:
            tri = []
            for key in face:
                if key not in cache:
                    cache[key] = len(verts)
                    verts.append(v[key[0]])
                    uvs.append(vt[key[1]])
                    normals.append(vn[key[2]])
                tri.append(cache[key])
            tris.append(tuple(tri))
        out[name] = (np.array(verts), np.array(uvs), np.array(normals), tris)
    return out


def validate(loaded):
    """Checks on the data exactly as Unity will receive it."""
    assert tuple(loaded) == GROUPS, "groups: %s" % list(loaded)
    for name, (verts, uvs, normals, tris) in loaded.items():
        t = np.array(tris)
        a, b, c = verts[t[:, 0]], verts[t[:, 1]], verts[t[:, 2]]
        cross = np.cross(b - a, c - a)
        area = np.linalg.norm(cross, axis=1) * 0.5
        facing = np.einsum("ij,ij->i", cross, normals[t].sum(axis=1))
        volume = np.einsum("ij,ij->i", a, np.cross(b, c)).sum() / 6.0
        edges = {}
        for tri in tris:
            for i in range(3):
                e = (tri[i], tri[(i + 1) % 3])
                edges[e] = edges.get(e, 0) + 1
        closed = all(n == 1 and edges.get((e[1], e[0])) == 1 for e, n in edges.items())
        lo, hi = verts.min(axis=0), verts.max(axis=0)
        print("CHECK %-8s verts=%d tris=%d volume=%+.6f m3 minArea=%.2e inwardTris=%d closed=%s"
              % (name, len(verts), len(tris), volume, area.min(), int((facing <= 0).sum()), closed))
        print("      %-8s x[%+.3f,%+.3f] y[%+.3f,%+.3f] z[%+.3f,%+.3f] uv[%.2f,%.2f] |n|[%.4f,%.4f]"
              % ("", lo[0], hi[0], lo[1], hi[1], lo[2], hi[2], uvs.min(), uvs.max(),
                 np.linalg.norm(normals, axis=1).min(), np.linalg.norm(normals, axis=1).max()))
        assert len(tris) < 1500 and volume > 0 and area.min() > 1e-8 and closed
        assert (facing > 0).all(), name + ": inside-out triangles"


# ------------------------------------------------------------------ texture
def value_noise(rng, size, cells_x, cells_y):
    grid = rng.random((cells_y, cells_x))
    x = np.arange(size) * cells_x / size
    y = np.arange(size) * cells_y / size
    x0, y0 = x.astype(int), y.astype(int)
    fx, fy = x - x0, y - y0
    fx, fy = fx * fx * (3 - 2 * fx), (fy * fy * (3 - 2 * fy))[:, None]
    x1, y1 = (x0 + 1) % cells_x, (y0 + 1) % cells_y
    top = grid[y0][:, x0] * (1 - fx) + grid[y0][:, x1] * fx
    bot = grid[y1][:, x0] * (1 - fx) + grid[y1][:, x1] * fx
    return top * (1 - fy) + bot * fy - 0.5


def rounded_box(x, y, half_w, half_h, radius):
    """Signed distance (pixels) to a rounded rectangle."""
    qx, qy = np.abs(x) - half_w + radius, np.abs(y) - half_h + radius
    return (np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
            + np.minimum(np.maximum(qx, qy), 0) - radius)


def make_texture():
    """Warm medium-brown molded rubber.  Row 0 = v 0 (back), top row = v 1 (shell apex).
    u is mirrored on the mesh, so every mark appears symmetrically left and right."""
    size = 1024
    rng = np.random.default_rng(164)
    u = (np.arange(size) + 0.5) / size
    U, V = np.meshgrid(u, u)
    base = np.array([146.0, 93.0, 60.0])
    img = np.ones((size, size, 3)) * base

    fade = np.clip((0.96 - V) / 0.10, 0.0, 1.0)          # keep the apex plain (pole UVs)
    grain = value_noise(rng, size, 256, 256) * 7.0 + value_noise(rng, size, 96, 96) * 4.0
    mottle = value_noise(rng, size, 7, 7) * 7.0
    img += ((grain + mottle) * fade)[..., None] * np.array([1.0, 0.82, 0.68])

    def paint(mask, colour, strength=1.0):
        m = np.clip(mask * strength, 0.0, 1.0)[..., None]
        img[:] = img * (1 - m) + np.array(colour, dtype=float) * m

    def line_v(v0, width_px):                              # horizontal seam (a ring on the shell)
        return np.clip(width_px * 0.5 + 0.5 - np.abs(V - v0) * size, 0.0, 1.0)

    def band(lo, hi):
        return np.clip((V - lo) * size + 0.5, 0, 1) * np.clip((hi - V) * size + 0.5, 0, 1)

    # gasket collar: darker, with two bright machined edges and rivets
    paint(band(0.098, 0.285), (86, 55, 40))
    paint(line_v(0.150, 9), (190, 143, 106), 0.75)
    paint(line_v(0.232, 8), (171, 126, 93), 0.70)
    paint(line_v(0.100, 7), (64, 40, 30))
    paint(line_v(0.282, 9), (58, 36, 27))
    for k in range(5):
        cu = (k + 0.5) / 5
        d = np.hypot((U - cu) * size / 15.0, (V - 0.180) * size / 24.0)
        paint(np.clip((1.45 - d) * 8, 0, 1), (48, 31, 24))
        paint(np.clip((1.00 - d) * 10, 0, 1), (184, 148, 118))
        d2 = np.hypot((U - cu + 0.003) * size / 6.0, (V - 0.187) * size / 9.0)
        paint(np.clip((1.0 - d2) * 4, 0, 1), (226, 199, 170))

    # molded panel seam low on the shell (well away from the apex), plus side parting lines
    seam = 0.455 + 0.030 * np.cos(U * math.pi * 2.0)
    seam_dist = np.abs(V - seam) * size
    paint(np.clip(4.0 - seam_dist, 0, 1), (88, 54, 37), 0.90)
    paint(np.clip(3.0 - np.abs(V - seam - 0.008) * size, 0, 1), (184, 128, 88), 0.55)
    side = np.clip(3.5 - np.abs(U - 0.5) * size, 0, 1) * band(0.290, 0.425)
    paint(side, (90, 56, 38), 0.85)
    side_hi = np.clip(2.5 - np.abs(U - 0.5 - 0.007) * size, 0, 1) * band(0.290, 0.425)
    paint(side_hi, (182, 127, 88), 0.50)

    # access hatch with vent slots on the upper slope (u = 1 is the top; mirroring completes it)
    px, py = (1.0 - U) * size, (V - 0.630) * size
    hatch = rounded_box(px, py, 150.0, 108.0, 52.0)
    paint(np.clip(0.5 - hatch, 0, 1), (120, 74, 47), 0.28)
    paint(np.clip(4.0 - np.abs(hatch), 0, 1), (80, 49, 33), 0.95)
    paint(np.clip(3.0 - np.abs(hatch + 7.0), 0, 1), (189, 134, 94), 0.55)
    for row in (-38.0, 0.0, 38.0):
        slot = rounded_box(px, py - row, 78.0, 8.0, 8.0)
        paint(np.clip(0.5 - (rounded_box(px, py - row + 6.0, 80.0, 9.0, 9.0)), 0, 1), (190, 136, 96), 0.65)
        paint(np.clip(0.5 - slot, 0, 1), (58, 35, 25))
    for row in (-70.0, 70.0):
        d = np.hypot((px - 112.0) / 13.0, (py - row) / 13.0)
        paint(np.clip((1.35 - d) * 8, 0, 1), (64, 40, 28))
        paint(np.clip((0.85 - d) * 10, 0, 1), (184, 146, 114))

    rgba = np.ones((size, size, 4), dtype=np.float32)
    rgba[..., :3] = np.clip(img, 0, 255) / 255.0
    save_png(rgba, PNG_PATH)


def save_png(rgba, path):
    h, w = rgba.shape[:2]
    im = bpy.data.images.new("out", w, h, alpha=True)
    im.pixels.foreach_set(np.ascontiguousarray(rgba, dtype=np.float32).ravel())
    im.filepath_raw = path
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)


# ------------------------------------------------------------------ preview scene
def to_blender(p):
    """Unity (left-handed, faces +Z) -> Blender (faces -Y).  A reflection: reverse winding too."""
    return (-p[0], -p[2], p[1])


def material(name, colour=None, texture=None, rough=0.55):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.use_backface_culling = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = rough
    if texture:
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = bpy.data.images.load(texture)
        node.extension = "EXTEND"
        mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        lin = [(c / 255.0) ** 2.2 for c in colour]
        bsdf.inputs["Base Color"].default_value = (*lin, 1.0)
    return mat


def add_part(name, data, mat, mount=(0.0, 0.0, 0.0), yaw180=False):
    verts, uvs, normals, tris = data
    sign = np.array([-1.0, 1.0, -1.0]) if yaw180 else np.ones(3)
    pos = [to_blender(p * sign + np.array(mount)) for p in verts]
    faces = [(a, c, b) for a, b, c in tris]
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(pos, [], faces)
    layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        poly.use_smooth = True
        for li in poly.loop_indices:
            layer.data[li].uv = uvs[mesh.loops[li].vertex_index]
    mesh.normals_split_custom_set_from_vertices([to_blender(n * sign) for n in normals])
    mesh.materials.append(mat)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def rounded_block(name, centre, half, exponent, mat, segments=48, rings=32):
    """Preview-only stand-in body piece (superellipsoid). Unity-space centre/half sizes."""
    def p(v, e):
        return math.copysign(abs(v) ** e, v)
    verts, faces = [], []
    for i in range(rings + 1):
        la = -math.pi / 2 + math.pi * i / rings
        for j in range(segments):
            lo = 2 * math.pi * j / segments
            u = (centre[0] + half[0] * p(math.cos(la), exponent[0]) * p(math.cos(lo), exponent[1]),
                 centre[1] + half[1] * p(math.sin(la), exponent[0]),
                 centre[2] + half[2] * p(math.cos(la), exponent[0]) * p(math.sin(lo), exponent[1]))
            verts.append(to_blender(u))
    for i in range(rings):
        for j in range(segments):
            a, b = i * segments + j, i * segments + (j + 1) % segments
            faces.append((a, b, b + segments, a + segments))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.validate()
    for poly in mesh.polygons:
        poly.use_smooth = True
    mat.use_backface_culling = False
    mesh.materials.append(mat)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    return obj


def assemble(loaded, mat):
    """SPEC.md mount positions on a 1.70 m stand-in whose torso front/back are at z = +-0.19."""
    body = material("body", (92, 108, 128), rough=0.6)
    dark = material("dark", (44, 50, 62), rough=0.5)
    eye = material("eye", (226, 232, 236), rough=0.3)
    rounded_block("torso", (0, 0.985, 0), (0.275, 0.445, 0.190), (0.35, 0.55), body)
    rounded_block("head", (0, 1.55, 0), (0.175, 0.150, 0.165), (0.8, 0.9), body)
    for s in (-1, 1):
        rounded_block("eye", (s * 0.065, 1.575, 0.155), (0.045, 0.045, 0.022), (1, 1), eye)
        rounded_block("pupil", (s * 0.065, 1.575, 0.178), (0.018, 0.018, 0.008), (1, 1), dark)
        rounded_block("leg", (s * 0.125, 0.30, 0), (0.055, 0.29, 0.055), (0.3, 1), dark)
        rounded_block("foot", (s * 0.125, 0.035, 0.035), (0.085, 0.035, 0.120), (0.5, 0.6), dark)
        rounded_block("arm", (s * 0.345, 0.99, 0), (0.042, 0.27, 0.042), (0.3, 1), dark)
    y_chest, y_butt = 1.70 * 0.70, 1.70 * 0.43
    add_part("BreastL", loaded["BreastL"], mat, (-0.125, y_chest, 0.195))
    add_part("BreastR", loaded["BreastR"], mat, (0.125, y_chest, 0.195))
    add_part("ButtL", loaded["ButtL"], mat, (-0.135, y_butt, -0.195), True)
    add_part("ButtR", loaded["ButtR"], mat, (0.135, y_butt, -0.195), True)


def new_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.view_settings.view_transform = "Standard"
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.055, 0.062, 0.078, 1.0)
    bg.inputs["Strength"].default_value = 1.0
    cam = bpy.data.cameras.new("cam")
    cam.type = "ORTHO"
    scene.camera = bpy.data.objects.new("cam", cam)
    scene.collection.objects.link(scene.camera)
    return scene


def set_lights(view_dir):
    """Three-point rig that follows the camera, so every view shows form equally well."""
    for o in [o for o in bpy.data.objects if o.type == "LIGHT"]:
        bpy.data.objects.remove(o)
    forward = Vector(view_dir).normalized()            # from subject towards camera
    right = Vector((0, 0, 1)).cross(forward).normalized()
    up = forward.cross(right).normalized()
    for name, direction, energy, colour in (
            ("key", forward * 0.55 - right * 0.65 + up * 0.62, 3.1, (1.0, 0.95, 0.88)),
            ("fill", forward * 0.80 + right * 0.70 - up * 0.10, 0.75, (0.80, 0.86, 1.0)),
            ("rim", -forward * 0.45 + right * 0.80 + up * 0.55, 2.4, (0.86, 0.91, 1.0))):
        light = bpy.data.lights.new(name, "SUN")
        light.energy, light.color, light.angle = energy, colour, math.radians(12)
        obj = bpy.data.objects.new(name, light)
        obj.rotation_euler = direction.normalized().to_track_quat("Z", "Y").to_euler()
        bpy.context.collection.objects.link(obj)


def render(path, target_unity, view_unity, scale, res):
    """view_unity = direction from the subject to the camera, in Unity space."""
    scene = bpy.context.scene
    target = Vector(to_blender(target_unity))
    direction = Vector(to_blender(view_unity)).normalized()
    cam = scene.camera
    cam.location = target + direction * 4.0
    cam.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()
    cam.data.ortho_scale = scale
    scene.render.resolution_x, scene.render.resolution_y = res
    set_lights(direction)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def read_png(path):
    im = bpy.data.images.load(path)
    w, h = im.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    im.pixels.foreach_get(buf)
    bpy.data.images.remove(im)
    return buf.reshape(h, w, 4)


def contact_sheet(loaded):
    """Rows: the four parts, then the assembled pairs. Columns: straight on, 3/4, outer side, above."""
    tile = 360
    tmp = os.path.join(PREVIEWS, "_tile.png")
    rows = []
    for name in GROUPS:
        new_scene()
        mat = material("curves", texture=PNG_PATH)
        add_part(name, loaded[name], mat)
        outer = {"BreastL": -1, "BreastR": 1, "ButtL": 1, "ButtR": -1}[name]
        row = []
        for view in ((0, 0, 1), (outer * 0.75, 0.30, 0.65), (outer, 0, 0.001), (0, 1, 0.001)):
            render(tmp, (0, 0, 0.095), view, 0.34, (tile, tile))
            row.append(read_png(tmp))
        rows.append(np.concatenate(row, axis=1))
    new_scene()
    assemble(loaded, material("curves", texture=PNG_PATH))
    row = []
    for view, height in (((0.7, 0.12, 0.7), 1.0), ((-0.7, 0.12, -0.7), 1.0),
                         ((0.5, 0.75, 0.6), 1.0), ((0.001, -0.5, -0.85), 1.0)):
        render(tmp, (0, 0.96, 0), view, height, (tile, tile))
        row.append(read_png(tmp))
    rows.append(np.concatenate(row, axis=1))
    sheet = np.concatenate(rows[::-1], axis=0).copy()   # pixel rows are bottom-up
    sheet[::tile, :, :3] = 0.42                         # tile dividers
    sheet[:, ::tile, :3] = 0.42
    save_png(sheet, os.path.join(PREVIEWS, "contact.png"))
    os.remove(tmp)


def main():
    os.makedirs(ASSETS, exist_ok=True)
    os.makedirs(PREVIEWS, exist_ok=True)
    meshes = {name: build_shell(*PARTS[name]) for name in GROUPS}

    if WIP:
        new_scene()
        clay = material("clay", (146, 93, 60))
        assemble(meshes, clay)
        render(os.path.join(PREVIEWS, "wip_front.png"), (0, 0.96, 0), (0.45, 0.12, 0.88), 1.45, (900, 1000))
        print("WIP preview written")
        return

    export_obj(meshes)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    make_texture()
    loaded = load_like_kit(OBJ_PATH)
    validate(loaded)

    new_scene()
    assemble(loaded, material("curves", texture=PNG_PATH))
    mid = (0, 0.96, 0)
    render(os.path.join(PREVIEWS, "front.png"), mid, (0, 0.02, 1), 1.35, (1000, 1100))
    render(os.path.join(PREVIEWS, "back.png"), mid, (0, 0.02, -1), 1.35, (1000, 1100))
    render(os.path.join(PREVIEWS, "side.png"), mid, (-1, 0.02, 0), 1.35, (1000, 1100))
    contact_sheet(loaded)
    print("BUILD OK")


main()
