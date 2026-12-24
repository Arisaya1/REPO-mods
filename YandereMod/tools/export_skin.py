"""Export assets/model/yumi_skin.json: skeleton, skinned meshes and every animation clip.

blender.exe -b --factory-startup --python tools/export_skin.py              (everything)
blender.exe -b --factory-startup --python tools/export_skin.py -- wave nod  (re-bake those clips into the existing file)

Format: SPEC_V3.md "Skinned model". Unity space (x = her right, y up, z forward), feet at the origin, clockwise front
faces, identity rest rotations, one quaternion [x,y,z,w] per bone per frame. Looping clips hold exactly one period
(wrap from the last frame to the first). Locomotion clips also carry "speed": the ground speed in m/s they were
animated at, for playback-rate matching.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import anim
import build_yumi as by
import clips
from skin import Rig, U

OUT = os.path.join(HERE, "..", "assets", "model", "yumi_skin.json")


def mesh_data(rig, name):
    m = by.PARTS[name]
    v, n, uv, bi, bw, tri = [], [], [], [], [], []
    for p, normal, t, spec in zip(m.v, m.n, m.t, m.s):
        v += [round(c, 5) for c in U(p)]
        n += [round(c, 4) for c in U(normal).normalized()]
        uv += [round(t[0], 5), round(t[1], 5)]
        i, w = rig.weights(name, p, spec)
        bi += i
        bw += w
    for a, b, c in m.f:             # the axis swap is a reflection: reversing gives Unity's clockwise fronts
        tri += [a, c, b]
    assert len(m.s) == len(m.v), name
    return {"name": name, "v": v, "n": n, "uv": uv, "tri": tri, "bi": bi, "bw": bw}


def main():
    only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    by.assemble()
    rig = Rig()
    bones = []
    for name, parent in rig.bones:
        pos = rig.J[name] - (rig.J[parent] if parent else U((0, 0, 0)))
        bones.append({"name": name, "parent": rig.index[parent] if parent else -1, "pos": [round(c, 5) for c in pos]})
    meshes = [mesh_data(rig, name) for name, _, _ in by.ORDER]

    baker = anim.Baker(rig)
    every = clips.all_clips()
    names = [c.name for c in every]
    assert len(set(names)) == len(names)
    old = {}
    if only:
        with open(OUT) as f:
            old = {c["name"]: c for c in json.load(f)["clips"]}
    baked = []
    for c in every:
        if only and c.name not in only and c.name in old:
            baked.append(old[c.name])
        else:
            baked.append(baker.bake(c))
            print("baked %-20s %3d frames %s" % (c.name, len(baked[-1]["rootPos"]) // 3, "loop" if c.loop else ""))
    missing = [n for n in only if n not in names]
    if missing:
        print("UNKNOWN CLIPS:", missing)

    with open(OUT, "w", newline="\n") as f:
        json.dump({"version": 1, "bones": bones, "meshes": meshes, "clips": baked}, f, separators=(",", ":"))
    print("bones %d, meshes %d, verts %d, tris %d, clips %d -> %s (%.2f MB)" % (
        len(bones), len(meshes), sum(len(m["v"]) // 3 for m in meshes), sum(len(m["tri"]) // 3 for m in meshes),
        len(baked), OUT, os.path.getsize(OUT) / 1e6))


main()
