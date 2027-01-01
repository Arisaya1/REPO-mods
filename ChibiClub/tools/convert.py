"""FBX -> the mod's skinned-model files (assets/<name>/<name>_skin.json + PNGs), in headless Blender.

    blender -b --factory-startup --python tools/convert.py -- <scratch folder> [name ...]

Blender (Z up, faces -Y) -> game (Y up, faces +Z) is (-x, z, -y). That is a reflection, so every triangle's
winding is reversed here; the loader does not touch it. Bones keep identity rest rotations.
"""
import glob
import json
import os
import sys

import bpy
from mathutils import Vector

TOOLS = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.dirname(TOOLS)
sys.path.insert(0, TOOLS)
sys.dont_write_bytecode = True
import clips  # noqa: E402

CHARACTERS = {"girl": "girl", "chibi1": "natsuki", "chibi2": "sayori", "chibi3": "yuri"}
GIRL_HEIGHT = 1.53
CHIBI_SCALE = 0.60 / 1.065          # one scale for all three (same base body); about 0.6 m tall
# overlays that sit hidden inside the head until an expression pushes them out (they need alpha blending)
HIDDEN = {"girl": {"Body03", "Body04", "Glasses00", "Glasses01"}, "chibi": {"blue", "blush"}}
IRIS = {"Oh", "eye1"}               # the girl's irises: they glow when she is enraged
# the near-white lining inside her skirt shows through the pleats as slivers: tint it like the skirt
GIRL_TINTS = {"skirt2": [0.3, 0.4, 0.68]}
TWO_SIDED = ("hair", "skirt", "bow", "ribbon", "sctra", "accKami", "red")

SHAPES = {
    "girl": {
        "blink": {"Blink": 1.0},
        "stare": {"Hitomi small": 1.0, "Surprised": 0.6},
        "angry": {"anger": 1.0, "Kiri": 0.8, "Mouth corner lowering": 1.0},
        "mad": {"anger": 1.0, "Hitomi small": 1.0, "a2": 0.7, "Mouth spread": 1.0},
        "open": {"vrc.v_aa": 1.0},
        "sad": {"Be troubled": 1.0, "Mouth corner lowering": 1.0},
    },
    "chibi": {
        "blink": {"Blink": 1.0},
        "happy": {"Blink Happy": 1.0, "Cheerful": 1.0},
        "open": {"Ah": 1.0},
        "scared": {"Surprised": 1.0, "Pupil": 1.0, "Sadness 2": 1.0},
        "shut": {"Close><": 1.0, "Sadness": 1.0},
        "dead": {"XX": 1.0},
    },
}


def to_game(v):
    return Vector((-v.x, v.z, -v.y))


def load(scratch, source):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    fbx = glob.glob(os.path.join(scratch, "pkg", source, "**", "*.fbx"), recursive=True)[0]
    bpy.ops.import_scene.fbx(filepath=fbx, use_anim=False)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    rigs = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if len(meshes) != 1 or len(rigs) != 1:
        raise RuntimeError(f"{source}: expected one mesh and one armature, got {len(meshes)} and {len(rigs)}")
    return meshes[0], rigs[0]


def save_png(source, target):
    image = bpy.data.images.load(source, check_existing=False)
    if not image.size[0] or not len(image.pixels):
        raise RuntimeError(f"Blender cannot decode {source}")
    image.pixels[0]                       # loads the buffer; save() fails on an unloaded image
    image.file_format = "PNG"
    image.filepath_raw = target
    image.save()
    bpy.data.images.remove(image)


def material_info(scratch, source, mats, material, folder, written):
    """Texture (converted to PNG beside the model) and tint of one Blender material slot."""
    info = mats.get(source, {}).get(material.name, {})
    path = None
    if info.get("tex"):
        path = os.path.join(scratch, "pkg", source, *info["tex"].split("/"))
    elif source == "girl":
        for node in material.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image:
                path = bpy.path.abspath(node.image.filepath)
                break
    color = [1.0, 1.0, 1.0]
    if path:
        if not os.path.isfile(path):
            raise RuntimeError(f"texture missing for {material.name}: {path}")
        stem = os.path.splitext(os.path.basename(path))[0]
        if source == "girl":
            # her Unity materials are named after their textures; one (the underskirt) is tinted black
            color = [round(c, 4) for c in (mats["girl"].get(stem, {}).get("color") or color)]
            color = GIRL_TINTS.get(stem, color)
        name = "".join(c if c.isalnum() or c in "-_" else "_" for c in stem)[:40] + ".png"
        if name not in written:
            save_png(path, os.path.join(folder, name))
            written[name] = path
        return name, color
    if not info:
        print(f"  WARNING no .mat for material '{material.name}': plain white")
    return "", [round(c, 4) for c in (info.get("color") or color)[:3]]


def convert(scratch, name, source, mats):
    kind = "girl" if name == "girl" else "chibi"
    body, rig = load(scratch, source)
    me = body.data
    world = body.matrix_world
    turn = world.to_3x3()
    positions = [world @ v.co for v in me.vertices]
    floor = min(p.z for p in positions)
    hidden = HIDDEN[kind]
    shown = {v for p in me.polygons if body.material_slots[p.material_index].material.name not in hidden for v in p.vertices}
    height = max(positions[v].z for v in shown) - floor
    scale = GIRL_HEIGHT / height if kind == "girl" else CHIBI_SCALE

    def point(v):
        return to_game(Vector((v.x, v.y, v.z - floor))) * scale

    # ------------------------------------------------------------ skeleton, parents first
    order = [b for b in rig.data.bones if b.parent is None]
    if len(order) != 1:
        raise RuntimeError(f"{name}: expected one root bone, got {[b.name for b in order]}")
    for bone in order:
        order.extend(bone.children)
    index = {b.name: i for i, b in enumerate(order)}
    model = [point(rig.matrix_world @ b.head_local) for b in order]
    parents = [index[b.parent.name] if b.parent else -1 for b in order]
    sk = clips.Skeleton([b.name for b in order], parents, model)

    groups = {g.index: index.get(g.name) for g in body.vertex_groups}
    weights, unweighted = [], 0
    for v in me.vertices:
        w = sorted(((g.weight, groups[g.group]) for g in v.groups if groups.get(g.group) is not None and g.weight > 1e-4), reverse=True)[:4]
        if not w:
            unweighted += 1
            w = [(1.0, index["Head" if positions[v.index].z - floor > height * 0.65 else "Hips"])]
        total = sum(x for x, _ in w)
        w = [(x / total, b) for x, b in w] + [(0.0, 0)] * (4 - len(w))
        weights.append(w)

    # ------------------------------------------------------------ mesh
    folder = os.path.join(PROJECT, "assets", name)
    os.makedirs(folder, exist_ok=True)
    for old in glob.glob(os.path.join(folder, "*.png")) + glob.glob(os.path.join(folder, "*.json")):
        os.remove(old)

    me.calc_loop_triangles()
    uvs = me.uv_layers.active.uv
    normals = me.corner_normals
    out_v, out_n, out_uv, out_bi, out_bw, origin = [], [], [], [], [], []
    cache = {}
    submeshes = {}
    written = {}
    info = {}

    def vertex(loop, flip):
        vi = me.loops[loop].vertex_index
        uv = uvs[loop].vector
        n = to_game(turn @ normals[loop].vector).normalized() * (-1.0 if flip else 1.0)
        key = (vi, round(uv.x, 5), round(uv.y, 5), round(n.x, 2), round(n.y, 2), round(n.z, 2))
        found = cache.get(key)
        if found is None:
            found = cache[key] = len(origin)
            origin.append(vi)
            out_v.extend(point(positions[vi]))
            out_n.extend(n)
            out_uv.extend((uv.x, uv.y))
            out_bi.extend(b for _, b in weights[vi])
            out_bw.extend(x for x, _ in weights[vi])
        return found

    for tri in me.loop_triangles:
        material = body.material_slots[tri.material_index].material
        if material.name in hidden:
            continue
        if material.name not in info:
            tex, color = material_info(scratch, source, mats, material, folder, written)
            eye = kind == "girl" and material.name in IRIS
            double = any(k.lower() in (material.name + " " + tex).lower() for k in TWO_SIDED)
            info[material.name] = (tex, tuple(color), eye, double)
        tex, color, eye, double = info[material.name]
        faces = submeshes.setdefault((tex, color, eye), [])
        a, b, c = tri.loops
        faces.extend((vertex(a, False), vertex(c, False), vertex(b, False)))     # reflected: reverse
        if double:                                                                # sheets seen from both sides
            faces.extend((vertex(a, True), vertex(b, True), vertex(c, True)))

    # ------------------------------------------------------------ expressions
    keys = me.shape_keys.key_blocks
    basis = keys[0].data
    shapes = []
    for shape, parts in SHAPES[kind].items():
        missing = [k for k in parts if k not in keys]
        if missing:
            raise RuntimeError(f"{name}: shape keys missing for '{shape}': {missing}")
        delta = {}
        for key, amount in parts.items():
            data = keys[key].data
            for vi in range(len(me.vertices)):
                d = data[vi].co - basis[vi].co
                if d.length_squared > 1e-10:
                    delta[vi] = delta.get(vi, Vector()) + d * amount
        idx, moves = [], []
        for i, vi in enumerate(origin):
            if vi in delta:
                idx.append(i)
                moves.extend(round(x, 5) for x in to_game(turn @ delta[vi]) * scale)
        shapes.append({"name": shape, "i": idx, "d": moves})

    data = {
        "version": 1,
        "bones": [{"name": sk.names[i], "parent": parents[i], "pos": [round(x, 5) for x in sk.local[i]]} for i in range(len(order))],
        "v": [round(x, 5) for x in out_v], "n": [round(x, 4) for x in out_n], "uv": [round(x, 5) for x in out_uv],
        "bi": out_bi, "bw": [round(x, 4) for x in out_bw],
        "submeshes": [{"tex": t, "color": list(c), "eye": e, "tri": f} for (t, c, e), f in submeshes.items()],
        "shapes": shapes,
        "clips": clips.build(sk, kind),
    }
    path = os.path.join(folder, name + "_skin.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, separators=(",", ":"))
    tris = sum(len(s["tri"]) for s in data["submeshes"]) // 3
    print(f"CONVERTED {name} <- {source}: {len(order)} bones, {len(origin)} verts, {tris} tris, {len(data['submeshes'])} materials, "
          f"{len(written)} textures, {len(data['clips'])} clips, scale {scale:.4f}, unweighted verts {unweighted}, "
          f"{os.path.getsize(path) // 1024} KB")


def main():
    args = sys.argv[sys.argv.index("--") + 1:]
    scratch = os.path.abspath(args[0])
    with open(os.path.join(scratch, "mats.json"), encoding="utf-8") as f:
        mats = json.load(f)
    for name in args[1:] or CHARACTERS:
        convert(scratch, name, CHARACTERS[name], mats)


main()
