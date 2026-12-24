"""Render previews from the EXPORTED files, loading them the way RepoModKit ObjLoader/RigModel does.

blender.exe -b --factory-startup --python tools/render_previews.py -- [shot names...]
No names = every shot. Raw renders + labels are written to previews/.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
MODEL = os.path.join(HERE, "..", "assets", "model")
PREV = os.path.join(HERE, "..", "previews")

BASE = ["Body", "Head", "ArmL", "ArmR", "LegL", "LegR", "SlipSkirt"]
STRIKE = {
    0: ["Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow", "FaceSweet"],
    1: ["Cardigan", "SleeveL", "SleeveR", "Apron", "Skirt", "HairBow", "FacePout"],
    2: ["Apron", "Skirt", "HairBow", "FaceSmirk"],
    3: ["Skirt", "HairBow", "FaceSmirk", "BloodLightHead", "BloodLightBody"],
    4: ["FaceUnhinged", "BloodLightHead", "BloodLightBody", "BloodHeavyHead", "BloodHeavyBody",
        "BloodHeavyArmL", "BloodHeavyArmR", "Knife"],
}


def load_like_kit():
    """returns (meshes{name: (unity verts - pivot, uvs, normals, tris)}, rig parts, stats)"""
    rig = json.load(open(os.path.join(MODEL, "yumi_rig.json")))["parts"]
    pivots = {p["name"]: Vector(p["pivot"]) for p in rig}
    V, T, N, faces, order, cur = [], [], [], {}, [], ""
    for line in open(os.path.join(MODEL, "yumi.obj")):
        p = line.split()
        if not p:
            continue
        if p[0] == "v":
            V.append(tuple(map(float, p[1:4])))
        elif p[0] == "vt":
            T.append((float(p[1]), float(p[2])))
        elif p[0] == "vn":
            N.append(tuple(map(float, p[1:4])))
        elif p[0] == "o":
            cur = p[1]
            faces[cur] = []
            order.append(cur)
        elif p[0] == "f":
            idx = [tuple(int(a) - 1 for a in s.split("/")) for s in p[1:]]
            for k in range(1, len(idx) - 1):
                faces[cur].append((idx[0], idx[k], idx[k + 1]))
    meshes = {}
    good = bad = 0
    for name in order:
        cache, verts, uvs, norms, tris = {}, [], [], [], []
        piv = pivots.get(name, Vector())
        for f in faces[name]:
            tri = []
            for key in f:
                if key not in cache:
                    cache[key] = len(verts)
                    v = V[key[0]]
                    verts.append(Vector((-v[0], v[1], v[2])) - piv)
                    uvs.append(T[key[1]])
                    n = N[key[2]]
                    norms.append(Vector((-n[0], n[1], n[2])))
                tri.append(cache[key])
            tris.append(tri)
            a, b, c = (verts[i] for i in tri)
            fn = (b - a).cross(c - a)           # Unity: this points at the viewer for a front face
            an = norms[tri[0]] + norms[tri[1]] + norms[tri[2]]
            if fn.length > 1e-9:
                if fn.dot(an) > 0:
                    good += 1
                else:
                    bad += 1
        meshes[name] = (verts, uvs, norms, tris)
    return meshes, rig, (good, bad)


def U2B(u):
    """Unity (left-handed) -> Blender (right-handed) keeping the physical shape"""
    return Vector((-u[0], -u[2], u[1]))


def make_material():
    mat = bpy.data.materials.new("yumi")
    mat.use_nodes = True
    mat.use_backface_culling = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(os.path.abspath(os.path.join(MODEL, "yumi.png")))
    tex.extension = "EXTEND"
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.78          # kit uses smoothness 0.22
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Specular IOR Level"].default_value = 0.2
    return mat


def build_objects(meshes, rig, mat):
    """same hierarchy as RigModel: localPosition = pivot - parentPivot"""
    pivots = {p["name"]: Vector(p["pivot"]) for p in rig}
    objs = {}
    todo = list(rig)
    while todo:
        for p in list(todo):
            if p["parent"] and p["parent"] not in objs:
                continue
            name = p["name"]
            verts, uvs, norms, tris = meshes[name]
            me = bpy.data.meshes.new(name)
            # Unity front = clockwise, Blender front = counter-clockwise, and U2B is a reflection
            faces = [(t[0], t[2], t[1]) for t in tris]
            me.from_pydata([U2B(v) for v in verts], [], faces)
            layer = me.uv_layers.new(name="UVMap")
            for poly in me.polygons:
                for li, vi in zip(poly.loop_indices, faces[poly.index]):
                    layer.data[li].uv = uvs[vi]
                poly.use_smooth = True
            me.normals_split_custom_set_from_vertices([U2B(n).normalized() for n in norms])
            me.materials.append(mat)
            ob = bpy.data.objects.new(name, me)
            bpy.context.collection.objects.link(ob)
            piv = pivots[name] - (pivots[p["parent"]] if p["parent"] else Vector())
            ob.location = U2B(piv)
            if p["parent"]:
                ob.parent = objs[p["parent"]]
            objs[name] = ob
            todo.remove(p)
    return objs


def flat_mat(name, color, emit=True):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Roughness"].default_value = 0.9
    if emit:
        bsdf.inputs["Emission Color"].default_value = (*color, 1)
        bsdf.inputs["Emission Strength"].default_value = 0.35
    return mat


def box(name, center, size, mat):
    x, y, z = (s / 2 for s in size)
    v = [(sx * x, sy * y, sz * z) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    f = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(v, [], f)
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    ob.location = center
    bpy.context.collection.objects.link(ob)
    return ob


def reference(x, y):
    """1.7 m measuring post"""
    grey = flat_mat("ref", (0.55, 0.55, 0.62))
    dark = flat_mat("refd", (0.10, 0.10, 0.13))
    objs = [box("post", (x, y, 0.85), (0.022, 0.022, 1.70), grey)]
    for h in (0.5, 1.0, 1.5):
        objs.append(box("tick%d" % int(h * 10), (x, y, h), (0.07, 0.03, 0.008), dark))
    objs.append(box("cap", (x, y, 1.70), (0.12, 0.03, 0.012), dark))
    txt = bpy.data.curves.new("lbl", "FONT")
    txt.body = "1.7 m"
    txt.size = 0.075
    txt.align_x = "CENTER"
    t = bpy.data.objects.new("lbl", txt)
    t.location = (x, y, 1.73)
    t.rotation_euler = (math.radians(90), 0, 0)
    txt.materials.append(flat_mat("txt", (0.9, 0.9, 0.95)))
    bpy.context.collection.objects.link(t)
    objs.append(t)
    return objs


def setup_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE"
    sc.view_settings.view_transform = "Standard"
    sc.render.film_transparent = False
    world = bpy.data.worlds.new("w")
    sc.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes["Background"]
    lp = nt.nodes.new("ShaderNodeLightPath")
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.inputs[6].default_value = (0.78, 0.72, 0.80, 1)      # ambient light colour
    mix.inputs[7].default_value = (0.105, 0.082, 0.135, 1)   # what the camera sees
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs[0])
    nt.links.new(mix.outputs[2], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.62

    def sun(name, dirv, energy, color, shadow=True):
        l = bpy.data.lights.new(name, "SUN")
        l.energy = energy
        l.color = color
        l.angle = math.radians(25)
        l.use_shadow = shadow
        o = bpy.data.objects.new(name, l)
        o.rotation_euler = (-Vector(dirv)).to_track_quat("-Z", "Y").to_euler()
        sc.collection.objects.link(o)

    sun("key", (-0.45, -1.0, 0.65), 1.85, (1.0, 0.95, 0.92))
    sun("fill", (0.9, -0.55, 0.15), 0.60, (0.85, 0.88, 1.0), False)
    sun("rim", (0.35, 1.0, 0.55), 1.3, (1.0, 0.82, 0.92), False)
    floor = flat_mat("floor", (0.075, 0.058, 0.095), False)
    box("floor", (0, 0, -0.01), (30, 30, 0.02), floor)
    return sc


def camera(sc, target, azim, elev, dist, lens, res):
    cam = bpy.data.cameras.new("c")
    cam.lens = lens
    cam.sensor_fit = "VERTICAL"
    cam.sensor_height = 24.0
    o = bpy.data.objects.new("c", cam)
    a, e = math.radians(azim), math.radians(elev)
    # azim 0 = in front of her; negative = toward her right side
    d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
    o.location = Vector(target) + d * dist
    o.rotation_euler = d.to_track_quat("Z", "Y").to_euler()
    sc.collection.objects.link(o)
    sc.camera = o
    sc.render.resolution_x, sc.render.resolution_y = res


def lens_for(height_m, dist):
    return 24.0 * dist / height_m


# name: strike, target, azimuth, elevation, distance, framed height (m), resolution, reference post position
SHOTS = {}
for s in (0, 1, 2, 3, 4):
    big = s == 4
    SHOTS["strike%d_front" % s] = (s, (0.04, 0, 1.00 if big else 0.855), 0, 3, 6.0, 2.14 if big else 1.86, (900, 1200), (0.55, 0))
    SHOTS["strike%d_34" % s] = (s, (-0.03, -0.25 if big else 0, 1.00 if big else 0.855), -36, 6, 6.0, 2.20 if big else 1.86,
                                (1100 if big else 900, 1200), (0.55, 0.05))
    SHOTS["strike%d_side" % s] = (s, (0, -0.40 if big else -0.02, 1.00 if big else 0.855), -90, 2, 6.0, 2.14 if big else 1.86,
                                  (1200 if big else 900, 1200), (0, 0.55))
for nm, s in (("sweet", 0), ("pouty", 1), ("smirk", 2), ("unhinged", 4)):
    SHOTS["face_" + nm] = (s, (0, -0.04, 1.375), 0, 0, 2.0, 0.40, (900, 900), None)
SHOTS["wip_front"] = (0, (0.04, 0, 0.855), 0, 3, 6.0, 1.86, (900, 1200), (0.55, 0))
# snapped: the knife sweeps out to her right and back, so these frame wider; side view is from her left
SHOTS["strike4_front"] = (4, (-0.24, 0, 1.00), 0, 3, 6.0, 2.14, (1150, 1200), (0.55, 0))
SHOTS["strike4_34"] = (4, (-0.30, 0.18, 1.00), -36, 6, 6.0, 2.18, (1150, 1200), (0.55, 0.05))
SHOTS["strike4_side"] = (4, (0, 0.08, 1.00), 90, 2, 6.0, 2.14, (1000, 1200), (0, -0.55))
# QA only (written to the scratch dir)
QA = os.environ.get("YUMI_QA_DIR", PREV)
for s in (0, 2, 3, 4):
    SHOTS["qa_back%d" % s] = (s, (-0.2 if s == 4 else 0, 0, 0.95), 180, 8, 6.0, 2.14, (900, 1200), None)
    SHOTS["qa_walkA%d" % s] = (s, (0, 0, 0.90), -75, 5, 6.0, 2.00, (900, 1200), None)
    SHOTS["qa_walkB%d" % s] = (s, (0, 0, 0.90), 25, 5, 6.0, 2.00, (900, 1200), None)
for s in (2, 3):
    SHOTS["qa_front%d" % s] = (s, (0, 0, 0.855), 0, 3, 6.0, 1.86, (900, 1200), None)
for nm, s in (("sweet", 0), ("unhinged", 4)):
    SHOTS["qa_3m_" + nm] = (s, (0, 0, 1.25), 0, 8, 3.0, 1.73, (1920, 1080), None)
SHOTS["qa_chest3"] = (3, (0, 0, 1.12), 0, 4, 2.5, 0.60, (900, 900), None)
SHOTS["qa_hand4"] = (4, (-0.30, -0.03, 0.72), -30, 10, 2.0, 0.42, (900, 900), None)
SHOTS["qa_hand0"] = (0, (-0.27, -0.03, 0.70), -30, 10, 2.0, 0.34, (900, 900), None)
SHOTS["qa_hand4b"] = (4, (-0.30, -0.03, 0.70), -95, 5, 2.0, 0.36, (900, 900), None)
SHOTS["qa_hand4c"] = (4, (-0.30, -0.03, 0.70), 15, 25, 2.0, 0.36, (900, 900), None)


def render(name, meshes, rig, pose=None):
    strike, target, azim, elev, dist, height, res, ref = SHOTS[name]
    sc = setup_scene()
    mat = make_material()
    objs = build_objects(meshes, rig, mat)
    visible = set(BASE + STRIKE[strike])
    for n, o in objs.items():
        o.hide_render = n not in visible
    if name.startswith("qa_walk"):          # RigidWalker extremes: legs 24 deg, arms 14 deg
        k = 1 if "walkA" in name else -1
        for part, deg in (("LegL", 24), ("LegR", -24), ("ArmL", -14), ("ArmR", 14)):
            objs[part].rotation_euler.x = math.radians(deg * k)
    if ref:
        reference(*ref)
    camera(sc, target, azim, elev, dist, lens_for(height, dist), res)
    cam = sc.camera.data
    cam.lens = lens_for(height, dist)
    sc.render.filepath = os.path.abspath(os.path.join(QA if name.startswith("qa_") else PREV, name + ".png"))
    bpy.ops.render.render(write_still=True)
    return sc.render.filepath


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    meshes, rig, (good, bad) = load_like_kit()
    print("LOADER CHECK: %d parts, %d tris front-facing vs %d back-facing w.r.t. their normals (Unity convention)"
          % (len(meshes), good, bad))
    for n, (verts, uvs, norms, tris) in meshes.items():
        b = 0
        for t in tris:
            a_, b_, c_ = (verts[i] for i in t)
            fn = (b_ - a_).cross(c_ - a_)
            if fn.length > 1e-9 and fn.dot(norms[t[0]] + norms[t[1]] + norms[t[2]]) <= 0:
                b += 1
        if b:
            print("   back-facing vs normals: %s %d/%d" % (n, b, len(tris)))
    os.makedirs(PREV, exist_ok=True)
    names = args or [n for n in SHOTS if n != "wip_front" and not n.startswith("qa_")
                     and not (n.split("_")[0] in ("strike1", "strike2", "strike3") and not n.endswith("front"))]
    for n in names:
        print("RENDERED", render(n, meshes, rig))


if __name__ == "__main__":
    main()
