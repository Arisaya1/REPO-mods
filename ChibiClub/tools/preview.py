"""Re-read the exported model files the way the game does and look at them.

    blender -b --factory-startup --python tools/preview.py -- <mode> [scratch folder]
      wip     previews/wip_front.png (the girl, rest pose)
      check   winding / UV / weight checks, with a reversed-winding control
      final   front + side of all four, a walk frame of each, a line-up with a 1.7 m bar
      sheets  one contact sheet of frames per clip, into the scratch folder

Skinning is linear blend with bindpose = minus the bone's rest position, as in Unity; faces are backface culled.
"""
import json
import math
import os
import random
import sys

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PREVIEWS = os.path.join(PROJECT, "previews")
NAMES = ["girl", "chibi1", "chibi2", "chibi3"]


class Model:
    def __init__(self, name):
        self.name = name
        self.folder = os.path.join(PROJECT, "assets", name)
        with open(os.path.join(self.folder, name + "_skin.json"), encoding="utf-8") as f:
            d = self.data = json.load(f)
        self.v = np.array(d["v"], dtype=np.float64).reshape(-1, 3)
        self.n = np.array(d["n"], dtype=np.float64).reshape(-1, 3)
        self.uv = np.array(d["uv"], dtype=np.float64).reshape(-1, 2)
        self.bi = np.array(d["bi"], dtype=np.int64).reshape(-1, 4)
        self.bw = np.array(d["bw"], dtype=np.float64).reshape(-1, 4)
        self.bones = d["bones"]
        self.index = {b["name"]: i for i, b in enumerate(self.bones)}
        rest = []
        for b in self.bones:
            p = Vector(b["pos"])
            rest.append(p if b["parent"] < 0 else rest[b["parent"]] + p)
        self.rest = rest
        self.clips = {c["name"]: c for c in d["clips"]}
        self.shapes = {s["name"]: s for s in d["shapes"]}

    def pose(self, clip=None, time=0.0, shapes=None):
        """Vertices and normals in game space."""
        v = self.v.copy()
        for shape, weight in (shapes or {}).items():
            s = self.shapes[shape]
            v[np.array(s["i"], dtype=np.int64)] += np.array(s["d"]).reshape(-1, 3) * weight
        rot = [Quaternion() for _ in self.bones]
        hips = Vector(self.bones[0]["pos"])
        if clip:
            c = self.clips[clip]
            frames = len(c["pos"]) // 3
            f = int(round(time * c["fps"]))
            f = f % frames if c["loop"] else min(f, frames - 1)
            hips = Vector(c["pos"][f * 3:f * 3 + 3])
            for bone, q in c["rot"].items():
                x, y, z, w = q[f * 4:f * 4 + 4]
                rot[self.index[bone]] = Quaternion((w, x, y, z)).normalized()
        world, matrices = [], np.zeros((len(self.bones), 3, 4))
        for i, b in enumerate(self.bones):
            p = b["parent"]
            if p < 0:
                pos, r = hips, rot[i]
            else:
                ppos, prot = world[p]
                pos, r = ppos + prot @ Vector(b["pos"]), prot @ rot[i]
            world.append((pos, r))
            m = Matrix.Translation(pos) @ r.to_matrix().to_4x4() @ Matrix.Translation(-self.rest[i])
            matrices[i] = np.array(m)[:3, :]
        per = matrices[self.bi]                                       # n x 4 x 3 x 4
        blend = (per * self.bw[:, :, None, None]).sum(axis=1)         # n x 3 x 4
        out = np.einsum("nij,nj->ni", blend[:, :, :3], v) + blend[:, :, 3]
        normals = np.einsum("nij,nj->ni", blend[:, :, :3], self.n)
        normals /= np.maximum(1e-9, np.linalg.norm(normals, axis=1))[:, None]
        return out, normals

    def triangles(self):
        return np.array([i for s in self.data["submeshes"] for i in s["tri"]], dtype=np.int64).reshape(-1, 3)


# ---------------------------------------------------------------------- checks
def check(model):
    v, n = model.pose()
    t = model.triangles()
    a, b, c = v[t[:, 0]], v[t[:, 1]], v[t[:, 2]]
    owner = [k for k, s in enumerate(model.data["submeshes"]) for _ in range(len(s["tri"]) // 3)]
    face = np.cross(b - a, c - a)                                     # Unity's front normal
    agree = np.einsum("ij,ij->i", face, n[t].mean(axis=1)) > 0
    control = np.einsum("ij,ij->i", -face, n[t].mean(axis=1)) > 0
    tree = BVHTree.FromPolygons([Vector(p) for p in v], [list(x) for x in t], all_triangles=True)
    lo, hi = v.min(axis=0), v.max(axis=0)
    centre, radius = Vector((lo + hi) / 2), float(np.linalg.norm(hi - lo))
    rng = random.Random(1)
    hits = back = back_control = 0
    # sheets exported two-sided: both windings share their corner positions
    corners = [frozenset(tuple(np.round(v[i], 5)) for i in tri) for tri in t]
    copies = {}
    for key, normal in zip(corners, face):
        copies.setdefault(key, []).append(normal)
    two_sided = [any(np.dot(normal, other) < 0 for other in copies[key]) for key, normal in zip(corners, face)]
    culled = {}
    for _ in range(6000):
        a_, h = rng.random() * math.tau, rng.uniform(-0.1, 0.7)     # level and from above, as players look
        d = Vector((math.cos(a_) * math.cos(h), math.sin(h), math.sin(a_) * math.cos(h)))
        target = Vector([rng.uniform(lo[k], hi[k]) for k in range(3)])
        ray = -d
        _, _, i, _ = tree.ray_cast(target + d * radius, ray)
        if i is None:
            continue
        hits += 1
        if two_sided[i]:
            continue
        if Vector(face[i]).dot(ray) > 0:
            back += 1
            culled[owner[i]] = culled.get(owner[i], 0) + 1
        else:
            back_control += 1
    uv_ok = np.isfinite(model.uv).all()
    textures = [s["tex"] for s in model.data["submeshes"] if s["tex"]]
    missing = [x for x in textures if not os.path.isfile(os.path.join(model.folder, x))]
    sums = model.bw.sum(axis=1)
    print(f"CHECK {model.name}: {len(v)} verts {len(t)} tris | winding agrees with normals {agree.mean():.1%} (reversed control {control.mean():.1%}) "
          f"| one-sided surfaces seen from behind {back / hits:.2%} of {hits} rays (reversed control {back_control / hits:.2%}) "
          f"| uv finite {uv_ok}, range {model.uv.min(0).round(2)}..{model.uv.max(0).round(2)}, missing textures {missing} "
          f"| weight sums {sums.min():.3f}..{sums.max():.3f} | height {v[:, 1].max() - v[:, 1].min():.3f} m, floor {v[:, 1].min():.3f}")
    for k, count in sorted(culled.items(), key=lambda x: -x[1])[:5]:
        s = model.data["submeshes"][k]
        print(f"   behind: {count} rays on submesh {k} tex '{s['tex']}' color {s['color']}")
    for name, clip in model.clips.items():
        frames = len(clip["pos"]) // 3
        low = min(model.pose(name, f / clip["fps"])[0][:, 1].min() for f in range(0, frames, max(1, frames // 12)))
        print(f"   clip {name:12} {frames:3} frames {clip['fps']:6.2f} fps speed {clip['speed']:.1f} lowest point {low:+.3f} m")


# ---------------------------------------------------------------------- rendering
def display(p):
    """Game space -> Blender (faces -Y). A reflection again, so triangles are reversed with it."""
    return (-p[0], -p[2], p[1])


def material(model, sub, cache):
    key = (model.name, sub["tex"], tuple(sub["color"]))
    if key in cache:
        return cache[key]
    m = bpy.data.materials.new(str(len(cache)))
    m.use_nodes = True
    m.use_backface_culling = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    geometry = nodes.new("ShaderNodeNewGeometry")
    dot = nodes.new("ShaderNodeVectorMath")
    dot.operation = "DOT_PRODUCT"
    dot.inputs[1].default_value = Vector((-0.35, -0.75, 0.56)).normalized()
    shade = nodes.new("ShaderNodeMapRange")
    for i, value in ((1, -1.0), (2, 1.0), (3, 0.55), (4, 1.08)):
        shade.inputs[i].default_value = value
    scale = nodes.new("ShaderNodeVectorMath")
    scale.operation = "SCALE"
    links.new(geometry.outputs["Normal"], dot.inputs[0])
    links.new(dot.outputs["Value"], shade.inputs[0])
    links.new(shade.outputs[0], scale.inputs["Scale"])
    if sub["tex"]:
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(os.path.join(model.folder, sub["tex"]), check_existing=True)
        tex.image.alpha_mode = "NONE"
        tint = nodes.new("ShaderNodeVectorMath")
        tint.operation = "MULTIPLY"
        tint.inputs[1].default_value = [c ** 2.2 for c in sub["color"]]
        links.new(tex.outputs["Color"], tint.inputs[0])
        links.new(tint.outputs[0], scale.inputs[0])
    else:
        rgb = nodes.new("ShaderNodeRGB")
        rgb.outputs[0].default_value = [c ** 2.2 for c in sub["color"]] + [1.0]
        links.new(rgb.outputs[0], scale.inputs[0])
    links.new(scale.outputs[0], emit.inputs["Color"])
    links.new(emit.outputs[0], out.inputs["Surface"])
    cache[key] = m
    return m


def add(model, verts, offset=(0.0, 0.0, 0.0), cache={}):
    mesh = bpy.data.meshes.new(model.name)
    faces, mats, slots = [], [], []
    for k, sub in enumerate(model.data["submeshes"]):
        slots.append(material(model, sub, cache))
        t = sub["tri"]
        for i in range(0, len(t), 3):
            faces.append((t[i], t[i + 2], t[i + 1]))
            mats.append(k)
    mesh.from_pydata([tuple(np.add(display(p), offset)) for p in verts], [], faces)
    for m in slots:
        mesh.materials.append(m)
    uv = mesh.uv_layers.new(name="uv")
    loops = [i for f in faces for i in f]
    uv.uv.foreach_set("vector", model.uv[loops].astype(np.float32).ravel())
    mesh.polygons.foreach_set("material_index", np.array(mats, dtype=np.int32))
    mesh.update()
    obj = bpy.data.objects.new(model.name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def scene(width, height):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    s.render.engine = "BLENDER_EEVEE"
    s.render.resolution_x, s.render.resolution_y = width, height
    s.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.09, 0.10, 0.12, 1.0)
    s.world = world
    cam = bpy.data.cameras.new("c")
    cam.type = "ORTHO"
    obj = bpy.data.objects.new("c", cam)
    s.collection.objects.link(obj)
    s.camera = obj
    return s, obj, cam


def box(x, y, z, sx, sy, sz, color):
    mesh = bpy.data.meshes.new("box")
    pts = [(x + dx * sx / 2, y + dy * sy / 2, z + dz * sz / 2) for dx in (-1, 1) for dy in (-1, 1) for dz in (-1, 1)]
    faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    mesh.from_pydata(pts, [], faces)
    m = bpy.data.materials.new("flat")
    m.use_nodes = True
    nodes = m.node_tree.nodes
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = color
    m.node_tree.links.new(emit.outputs[0], nodes["Material Output"].inputs["Surface"])
    mesh.materials.append(m)
    obj = bpy.data.objects.new("box", mesh)
    bpy.context.scene.collection.objects.link(obj)


def aim(cam_obj, cam, centre, size, angle):
    cam.ortho_scale = size
    d = Vector((math.sin(angle), -math.cos(angle), 0.0))
    cam_obj.location = Vector(centre) + d * 10
    cam_obj.rotation_euler = (math.pi / 2, 0.0, angle)


def shot(path, names_and_poses, centre, size, angle=0.0, width=800, height=1000, bar=None):
    s, obj, cam = scene(width, height)
    cache = {}
    for model, pose, offset in names_and_poses:
        verts, _ = model.pose(**pose)
        add(model, verts, offset, cache)
    tall = max(model.rest[0][1] for model, _, _ in names_and_poses)
    box(0.0, 0.0, -0.005, 6.0, 1.2, 0.01, (0.03, 0.035, 0.04, 1.0))
    if bar is not None:
        box(bar, 0.0, 0.85, 0.05, 0.05, 1.7, (0.8, 0.6, 0.05, 1.0))
    aim(obj, cam, centre, size, angle)
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED", path, tall and "")


def final():
    for name in NAMES:
        m = Model(name)
        tall = 1.62 if name == "girl" else 0.70
        centre = (0.0, 0.0, tall * 0.49)
        rest = {"clip": "idle", "time": 0.0}
        shot(os.path.join(PREVIEWS, name + "_front.png"), [(m, rest, (0, 0, 0))], centre, tall * 1.06)
        shot(os.path.join(PREVIEWS, name + "_side.png"), [(m, rest, (0, 0, 0))], centre, tall * 1.06, math.pi / 2)
        clip = m.clips["walk"]
        period = len(clip["pos"]) / 3 / clip["fps"]
        shot(os.path.join(PREVIEWS, name + "_walk.png"), [(m, {"clip": "walk", "time": period * 0.04}, (0, 0, 0))],
             centre, tall * 1.06, math.pi * 0.38)
    models = [Model(n) for n in NAMES]
    offsets = [-0.55, 0.15, 0.65, 1.15]
    shot(os.path.join(PREVIEWS, "lineup.png"), [(m, {"clip": "idle"}, (x, 0, 0)) for m, x in zip(models, offsets)],
         (0.2, 0.0, 0.85), 2.6, width=1300, height=1000, bar=-1.05)


def sheets(scratch):
    """One row of evenly spaced frames per clip, three-quarter view."""
    out = os.path.join(scratch, "sheets")
    os.makedirs(out, exist_ok=True)
    faces = {"stare": {"stare": 1}, "huff": {"angry": 1}, "glow": {"angry": 1, "stare": 1}, "lunge": {"mad": 1}, "smash": {"mad": 1},
             "menace_idle": {"mad": 1}, "menace_walk": {"mad": 1}, "menace_run": {"mad": 1}, "leave": {"sad": 1},
             "happy": {"happy": 1, "open": 1}, "alarm": {"scared": 1, "open": 1}, "cower": {"shut": 1}, "death": {"dead": 1, "open": 1},
             "gift": {"happy": 1}, "point": {"open": 1}, "carry": {"shut": 1}}
    for name in ("girl", "chibi1", "chibi2", "chibi3"):
        m = Model(name)
        girl = name == "girl"
        step = 1.15 if girl else 0.62
        clip_names = list(m.clips) if name in ("girl", "chibi1") else ["idle", "walk", "point", "death"]
        for clip in clip_names:
            c = m.clips[clip]
            length = len(c["pos"]) / 3 / c["fps"]
            count = 7
            poses = []
            for k in range(count):
                t = length * (k / count if c["loop"] else k / (count - 1) * 0.999)
                shapes = {s: w for s, w in faces.get(clip, {}).items() if s in m.shapes}
                poses.append((m, {"clip": clip, "time": t, "shapes": shapes}, ((k - 3) * step, 0.0, 0.0)))
            tall = 1.9 if girl else 1.0
            shot(os.path.join(out, f"{name}_{clip}.png"), poses, (0.0, 0.0, tall * 0.45), step * count, math.radians(35),
                 width=1400, height=int(1400 * tall / (step * count)) + 40)


def main():
    args = sys.argv[sys.argv.index("--") + 1:]
    mode = args[0]
    os.makedirs(PREVIEWS, exist_ok=True)
    if mode == "wip":
        shot(os.path.join(PREVIEWS, "wip_front.png"), [(Model("girl"), {}, (0, 0, 0))], (0, 0, 0.79), 1.72)
    elif mode == "check":
        for name in NAMES:
            check(Model(name))
    elif mode == "final":
        final()
    else:
        sheets(args[1])


if __name__ == "__main__":
    main()
