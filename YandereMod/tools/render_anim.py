"""Verify yumi_skin.json: re-read it, skin it the way Unity does, and render a contact sheet per clip.

blender.exe -b --factory-startup --python tools/render_anim.py -- [options] [clip names...]
  no names        every clip
  --check         numbers only (floor, pops, loop seams, winding), no rendering
  --yaw D         view angle, degrees (default 32 = three-quarter from her right; 0 front; 90 her right side)
  --frames a,b,c  exact frame numbers instead of 10 evenly spaced ones
  --cols N        frames per row
  --focus H,S     close-up: centre height H metres, S metres tall (one row)
  --out DIR       default previews/anim
The peek clips get a ghost wall showing the corner they are meant to hide behind.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import render_previews as rp

DATA = os.path.join(HERE, "..", "assets", "model", "yumi_skin.json")
BASE = rp.BASE
LOOK = {"idle_pout": 1, "idle_angry": 2, "run_unhinged": 4, "swing_knife": 4, "stomp": 2, "cross_arms": 1}


def quat_matrix(q):
    x, y, z, w = q / np.linalg.norm(q)
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


class Model:
    def __init__(self, path):
        d = json.load(open(path))
        assert d["version"] == 1
        self.bones = d["bones"]
        self.clips = {c["name"]: c for c in d["clips"]}
        self.rest = []
        for i, b in enumerate(self.bones):
            assert b["parent"] < i, "parents must come first"
            self.rest.append(np.array(b["pos"]) + (self.rest[b["parent"]] if b["parent"] >= 0 else 0))
        self.meshes = {}
        for m in d["meshes"]:
            v = np.array(m["v"]).reshape(-1, 3)
            bi = np.array(m["bi"]).reshape(-1, 4)
            bw = np.array(m["bw"]).reshape(-1, 4)
            assert np.allclose(bw.sum(1), 1, atol=2e-3), m["name"]
            assert bi.max() < len(self.bones) and len(bi) == len(v)
            self.meshes[m["name"]] = {"v": v, "n": np.array(m["n"]).reshape(-1, 3), "uv": np.array(m["uv"]).reshape(-1, 2),
                                      "tri": np.array(m["tri"]).reshape(-1, 3), "bi": bi, "bw": bw}

    def frames(self, clip):
        return len(next(iter(clip["rot"].values()))) // 4

    def matrices(self, clip, f):
        """per bone: (rotation, translation) taking rest-space points to posed space"""
        world_r, world_p, out = [], [], []
        for i, b in enumerate(self.bones):
            q = clip["rot"].get(b["name"])
            local = quat_matrix(np.array(q[f * 4:f * 4 + 4])) if q else np.eye(3)
            pos = np.array(b["pos"])
            if b["parent"] < 0:
                if "rootPos" in clip:
                    pos = np.array(clip["rootPos"][f * 3:f * 3 + 3])
                world_r.append(local)
                world_p.append(pos)
            else:
                p = b["parent"]
                world_r.append(world_r[p] @ local)
                world_p.append(world_p[p] + world_r[p] @ pos)
            out.append((world_r[i], world_p[i] - world_r[i] @ self.rest[i]))
        return out, world_p

    def skin(self, mesh, mats):
        R = np.stack([m[0] for m in mats])
        T = np.stack([m[1] for m in mats])
        v, n, bi, bw = mesh["v"], mesh["n"], mesh["bi"], mesh["bw"]
        pv = np.zeros_like(v)
        pn = np.zeros_like(n)
        for k in range(4):
            w = bw[:, k:k + 1]
            pv += w * (np.einsum("vij,vj->vi", R[bi[:, k]], v) + T[bi[:, k]])
            pn += w * np.einsum("vij,vj->vi", R[bi[:, k]], n)
        pn /= np.maximum(1e-9, np.linalg.norm(pn, axis=1, keepdims=True))
        return pv, pn


def check(model, clip):
    n = model.frames(clip)
    lo, hi, lo_frame = 9.0, -9.0, 0
    names = [b["name"] for b in model.bones]
    worst, worst_at = 0.0, ("", 0)
    seam = 0.0
    for name in names:
        q = np.array(clip["rot"][name]).reshape(n, 4)
        q /= np.linalg.norm(q, axis=1, keepdims=True)
        pairs = [(i, (i + 1) % n) for i in range(n if clip["loop"] else n - 1)]
        steps = [math.degrees(2 * math.acos(min(1.0, abs(float(q[a] @ q[b]))))) for a, b in pairs]
        for i, s in enumerate(steps):
            if s > worst and not name.startswith(("Fingers", "Index", "Thumb")):
                worst, worst_at = s, (name, i)
        if clip["loop"]:
            seam = max(seam, steps[-1] - max(steps[:-1]))
    for f in range(n):
        mats, _ = model.matrices(clip, f)
        for part in ("LegL", "LegR"):
            pv, _ = model.skin(model.meshes[part], mats)
            y = float(pv[:, 1].min())
            if y < lo:
                lo, lo_frame = y, f
            hi = max(hi, y)
    print("CHECK %-20s n=%3d lowest foot %+.3f (f%d) highest-low %+.3f  fastest %5.1f deg/frame %s@%d  seam excess %.1f" % (
        clip["name"], n, lo, lo_frame, hi, worst, worst_at[0], worst_at[1], max(0.0, seam)))


def render(model, clip, args):
    n = model.frames(clip)
    name = clip["name"]
    if args["frames"]:
        frames = [min(n - 1, f) for f in args["frames"]]
    elif clip["loop"]:
        frames = [round(i * n / 10) % n for i in range(10)]
    else:
        frames = [round(x) for x in np.linspace(0, n - 1, 12)[1:-1]]
    look = LOOK.get(name, 0)
    visible = BASE + rp.STRIKE[look]
    wide = look == 4
    cols = args["cols"] or min(5, len(frames))
    cw, ch = (2.6 if wide else 1.2), 2.18
    focus = args["focus"]
    if focus:
        cols, wide = len(frames), False
        cw, ch = focus[1] * 0.85, focus[1]
    rows = (len(frames) + cols - 1) // cols
    sc = rp.setup_scene()
    bpy.data.objects.remove(bpy.data.objects["floor"])
    mat = rp.make_material()
    floor = rp.flat_mat("floorline", (0.30, 0.24, 0.36), False)
    txt_mat = rp.flat_mat("lbl", (0.95, 0.93, 1.0))
    yaw, el = math.radians(args["yaw"]), math.radians(7)
    cz, sz, ce, se = math.cos(yaw), math.sin(yaw), math.cos(el), math.sin(el)
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    Rx = np.array([[1, 0, 0], [0, ce, -se], [0, se, ce]])
    view = Rx @ Rz

    def text(body, pos, size=0.075):
        cu = bpy.data.curves.new("t", "FONT")
        cu.body, cu.size, cu.align_x = body, size, "CENTER"
        cu.materials.append(txt_mat)
        o = bpy.data.objects.new("t", cu)
        o.location = pos
        o.rotation_euler = (math.radians(90), 0, 0)
        sc.collection.objects.link(o)

    for k, f in enumerate(frames):
        col, row = k % cols, k // cols
        origin = np.array([(col - (cols - 1) / 2) * cw + (0.55 if wide else 0.0), 0.0, (rows - 1 - row) * ch])
        if focus:
            origin[2] -= focus[0] - focus[1] / 2
        mats, _ = model.matrices(clip, f)
        for part in visible:
            m = model.meshes[part]
            pv, pn = model.skin(m, mats)
            # Unity -> Blender: (-x, -z, y)
            bv = np.stack([-pv[:, 0], -pv[:, 2], pv[:, 1]], 1) @ view.T + origin
            bn = np.stack([-pn[:, 0], -pn[:, 2], pn[:, 1]], 1) @ view.T
            faces = m["tri"][:, [0, 2, 1]].tolist()
            me = bpy.data.meshes.new(part)
            me.from_pydata(bv.tolist(), [], faces)
            layer = me.uv_layers.new(name="UVMap")
            loop_vi = np.array([i for face in faces for i in face])
            layer.data.foreach_set("uv", m["uv"][loop_vi].astype(np.float32).ravel())
            me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
            me.normals_split_custom_set_from_vertices([Vector(x).normalized() for x in bn.tolist()])
            me.materials.append(mat)
            sc.collection.objects.link(bpy.data.objects.new(part, me))
        text("f%d  %.2fs" % (f, f / clip["fps"]), (origin[0], -0.6, -0.115 if focus else origin[2] - 0.115))
        if name.startswith("peek"):
            # corner: wall plane 0.24 m in front of her, covering everything past x = -+0.19 (Unity) on her hidden side
            s = -1 if name == "peek_left" else 1
            edge = s * 0.19
            corners = [(edge, 0.0), (edge - s * 0.55, 0.0), (edge - s * 0.55, 1.8), (edge, 1.8)]
            wv = np.array([(-x, -0.24, y) for x, y in corners]) @ view.T + origin
            me = bpy.data.meshes.new("wall")
            me.from_pydata(wv.tolist(), [(0, 1), (1, 2), (2, 3), (3, 0), (0, 2)], [])
            wall = bpy.data.objects.new("wall", me)
            sc.collection.objects.link(wall)
            for a_, b_ in me.edge_keys:
                p, q = wv[a_], wv[b_]
                mid, d = (p + q) / 2, q - p
                o = rp.box("we", tuple(mid), (0.008, 0.008, float(np.linalg.norm(d))), txt_mat)
                o.rotation_euler = Vector(d.tolist()).to_track_quat("Z", "Y").to_euler()
    for row in range(rows):
        rp.box("fl%d" % row, (0, 0.0, row * ch - 0.004), (cols * cw, 0.02, 0.006), floor)
    width, height = cols * cw, rows * ch + 0.16
    text(name, (-width / 2 + 0.05 + len(name) * 0.033, -0.6, height - 0.27), 0.13)
    cam = bpy.data.cameras.new("c")
    cam.type = "ORTHO"
    cam.ortho_scale = max(width, height)
    o = bpy.data.objects.new("c", cam)
    o.location = (0, -10, height / 2 - 0.16)
    o.rotation_euler = (math.radians(90), 0, 0)
    sc.collection.objects.link(o)
    sc.camera = o
    ppm = min(900.0 if focus else 330.0, 1900.0 / width, 1500.0 / height)
    sc.render.resolution_x, sc.render.resolution_y = int(width * ppm), int(height * ppm)
    sc.render.image_settings.file_format = "JPEG"
    sc.render.image_settings.quality = 87
    sc.render.filepath = os.path.abspath(os.path.join(args["out"], name + ("_close" if focus else "") + ".jpg"))
    bpy.ops.render.render(write_still=True)
    print("RENDERED", sc.render.filepath)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = {"check": False, "yaw": 32.0, "frames": None, "cols": 0, "focus": None, "out": os.path.join(HERE, "..", "previews", "anim")}
    names = []
    it = iter(argv)
    for a in it:
        if a == "--check":
            args["check"] = True
        elif a == "--yaw":
            args["yaw"] = float(next(it))
        elif a == "--frames":
            args["frames"] = [int(x) for x in next(it).split(",")]
        elif a == "--cols":
            args["cols"] = int(next(it))
        elif a == "--focus":
            args["focus"] = [float(x) for x in next(it).split(",")]
        elif a == "--out":
            args["out"] = next(it)
        else:
            names.append(a)
    model = Model(DATA)
    os.makedirs(args["out"], exist_ok=True)
    for name in names or list(model.clips):
        if args["check"]:
            check(model, model.clips[name])
        else:
            render(model, model.clips[name], args)


main()
