# DivaDanceOff asset files

Everything here is optional. A missing or broken file logs a warning and the built-in placeholder is used
(primitive humanoid; 32 procedural emotes; drawn stick-figure previews; synthesised splat sound).

## Where files go

`<mod project>/assets/...` (deployed to `BepInEx/plugins/DivaDanceOff/assets/`), or copy them straight into the
plugin folder. Subfolders don't matter: files are found by name. Assets load at game launch (models: at first spawn).

**Every player needs the same files.** Emote ids are positions in the sorted file list; the `emotes: ... signature`
line in `LogOutput.log` must match between players.

| File | What |
|---|---|
| `miku.model.json`, `teto.model.json` | skinned model: bones, meshes, weights |
| the PNG named in the model json | opaque colour texture |
| `<name>.emote.json` | one emote clip |
| `<name>.emote.png` | optional preview sprite sheet |
| `<name>.emote.wav` | optional sound, loops while she dances |
| `_idle.emote.json`, `_walk.emote.json`, `_kill.emote.json` | optional locomotion / kill clips (not in the grid) |
| `gore.wav` | optional kill sound |

With **25 or more** emote clips the placeholders disappear; with fewer, placeholders fill the list up to 32.
Emotes are ordered by file name. The grid shows the clip's `name` (default: the file name).

## Space and units

Metres. **Y up, the character faces +Z, her right is +X** (Unity, left-handed). Feet on y = 0, origin between
them. Aim for about 1.7 m tall. From Blender (Z up, character facing -Y): position `(x,y,z) -> (-x, z, -y)`,
quaternion `(w,x,y,z) -> [x, -z, y, w]`, and reverse triangle winding (the conversion is a mirror).
All quaternions in the files are `[x, y, z, w]`.

## Standard bone set

Names are matched ignoring case, `.`, `_` and spaces; ValveBiped (`ValveBiped.Bip01_...`) and Mixamo names are
accepted too. **Required** for a model: Hips, Head, UpperArm L/R, LowerArm L/R, UpperLeg L/R, LowerLeg L/R.

| Canonical | ValveBiped | Canonical | ValveBiped |
|---|---|---|---|
| Hips | Pelvis | ShoulderL / R | L_Clavicle / R_Clavicle |
| Spine | Spine | UpperArmL / R | L_UpperArm / R_UpperArm |
| Chest | Spine1 | LowerArmL / R | L_Forearm / R_Forearm |
| UpperChest | Spine4 (or Spine2) | HandL / R | L_Hand / R_Hand |
| Neck | Neck1 | UpperLegL / R | L_Thigh / R_Thigh |
| Head | Head1 | LowerLegL / R | L_Calf / R_Calf |
| FootL / R | L_Foot / R_Foot | ToesL / R | L_Toe0 / R_Toe0 |

Other bones (fingers, hair, skirt) may exist in a model and can be weighted; they follow their parent rigidly.
Clips animate only the standard set.

## Model: `miku.model.json` / `teto.model.json`

```json
{ "texture": "miku.png", "scale": 1.0,
  "bones":  [ {"name":"Hips", "parent":-1, "pos":[0,0.92,0]}, {"name":"Spine", "parent":0, "pos":[0,1.02,0]} ],
  "meshes": [ {"name":"body", "texture":"miku.png",
               "verts":[x,y,z,...], "normals":[x,y,z,...], "uvs":[u,v,...], "tris":[a,b,c,...],
               "bi":[i,i,i,i,...], "bw":[w,w,w,w,...]} ] }
```
- `bones`: parents before children; `pos` is the joint's rest position in model space. Bones have no rest rotation.
- Any rest pose works (A-pose or T-pose): limbs are corrected at load from the joint positions.
- `bi` / `bw`: 4 bone indices and 4 weights per vertex (weights are renormalised).
- `normals` and `uvs` optional. UV origin is bottom-left. Over 65535 vertices is fine.
- One opaque `Standard` material per mesh: no alpha cut-outs, so model hair and lashes as geometry.

## Emote clip: `<name>.emote.json`

```json
{ "name": "Triple Baka", "fps": 30, "loop": true,
  "bones": ["Hips", "Spine", "UpperArmL"],
  "rot":   [ [qx,qy,qz,qw, qx,qy,qz,qw, ...], [...], [...] ],
  "hips":  [x,y,z, x,y,z, ...],
  "preview": {"cols": 5, "rows": 4, "frames": 20, "fps": 10} }
```
- `rot`: one flat array per entry of `bones`, 4 numbers per frame.
- Each quaternion is the bone's **model-space rotation from the canonical T-pose** (not local to its parent):
  arms straight out sideways, legs straight down, torso and head upright, facing +Z. In the T-pose every
  quaternion is identity.
- A bone left out follows its parent.
- `hips`: per frame, the hips' offset from rest **divided by rest hips height** (so clips fit any body size).
  `y = -0.25` is a quarter-height crouch. Keep horizontal travel small: she dances on the spot.
- Source rig not in a T-pose: `W = R_pose * R_rest^-1 * FromTo(canonicalDir, restDir)` for limbs
  (hands use the forearm's correction), `W = R_pose * R_rest^-1` for everything else. The script below does this.
- Special clips: `_walk` needs `"speed"` (m/s covered by one loop at normal playback); `_kill` plays once, the
  blow should land at **0.8 s** (default length 1.9 s); `_idle` loops.

## Preview sprite sheet: `<name>.emote.png`

Grid of equal (square looks best) frames, frame 0 top-left, row by row, transparent background allowed, front view.
Layout goes in the clip's `"preview"` block. An unhovered cell holds the frame at 30% of the clip's length;
hover plays the sheet from frame 0 at its `fps`.

## Sound

PCM WAV (8/16/24/32-bit) or 32-bit float. Mono recommended: it is positional. Convert with
`ffmpeg -i in.mp3 -vn -ac 1 out.wav`.

## Blender headless export

Save as `export_diva.py`. Works on a ValveBiped or canonical-named armature whose feet rest at z = 0, facing -Y,
with armature and mesh transforms applied and scale in metres (Source units x 0.01905).

```
blender -b miku.blend  --python export_diva.py -- model miku.model.json miku.png
blender -b dance.blend --python export_diva.py -- clip  "dance.emote.json"      # add "once" for no loop
```
`clip` exports the armature's active action over its frame range.

```python
import bpy, json, sys
from mathutils import Vector

# canonical name -> ValveBiped bone (first one that exists wins)
MAP = {"Hips": ["Pelvis"], "Spine": ["Spine"], "Chest": ["Spine1"], "UpperChest": ["Spine4", "Spine2"],
       "Neck": ["Neck1"], "Head": ["Head1"]}
for s in "LR":
    MAP.update({"Shoulder" + s: [s + "_Clavicle"], "UpperArm" + s: [s + "_UpperArm"], "LowerArm" + s: [s + "_Forearm"],
                "Hand" + s: [s + "_Hand"], "UpperLeg" + s: [s + "_Thigh"], "LowerLeg" + s: [s + "_Calf"],
                "Foot" + s: [s + "_Foot"], "Toes" + s: [s + "_Toe0"]})
PREFIX = "ValveBiped.Bip01_"

arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
names = {}                                    # canonical -> source bone name
for canon, options in MAP.items():
    for src in [PREFIX + o for o in options] + [canon]:
        if src in arm.data.bones:
            names[canon] = src
            break

def pos(v):                                   # Blender (Z up, faces -Y) -> Unity (Y up, faces +Z)
    return [round(-v.x, 5), round(v.z, 5), round(-v.y, 5)]

def quat(q):                                  # same mirror applied to a rotation
    return [round(q.x, 5), round(-q.z, 5), round(q.y, 5), round(q.w, 5)]

def head(b):                                  # rest head of a bone, world space
    return arm.matrix_world @ arm.data.bones[b].head_local

# canonical T-pose limb directions, Blender space (character's left is +X)
LIMBS = {}
for s, x in (("L", 1), ("R", -1)):
    LIMBS["UpperArm" + s] = ("LowerArm" + s, Vector((x, 0, 0)))
    LIMBS["LowerArm" + s] = ("Hand" + s, Vector((x, 0, 0)))
    LIMBS["UpperLeg" + s] = ("LowerLeg" + s, Vector((0, 0, -1)))
    LIMBS["LowerLeg" + s] = ("Foot" + s, Vector((0, 0, -1)))

def export_clip(path, loop=True):
    scene = bpy.context.scene
    start, end = (int(round(v)) for v in arm.animation_data.action.frame_range)
    fix, rest = {}, {}
    for canon, src in names.items():
        rest[canon] = (arm.matrix_world @ arm.data.bones[src].matrix_local).to_quaternion()
    for canon in names:
        key = canon.replace("Hand", "LowerArm")          # hands use the forearm's correction
        if key in LIMBS and LIMBS[key][0] in names and key in names:
            child, axis = LIMBS[key]
            fix[canon] = axis.rotation_difference((head(names[child]) - head(names[key])).normalized())
    hip_height = head(names["Hips"]).z                  # the floor is z = 0
    order = list(names)
    rot, hips = [[] for _ in order], []
    for f in range(start, end + 1):
        scene.frame_set(f)
        for i, canon in enumerate(order):
            posed = (arm.matrix_world @ arm.pose.bones[names[canon]].matrix).to_quaternion()
            w = posed @ rest[canon].inverted()           # rotation applied to the rest geometry
            if canon in fix:
                w = w @ fix[canon]                       # ... expressed from the canonical T-pose
            w.normalize()
            rot[i] += quat(w)
        d = arm.matrix_world @ arm.pose.bones[names["Hips"]].head - head(names["Hips"])
        hips += pos(d / hip_height)
    with open(path, "w") as out:
        json.dump({"fps": scene.render.fps / scene.render.fps_base, "loop": loop, "bones": order,
                   "rot": rot, "hips": hips}, out)

def export_model(path, texture):
    back = {src: canon for canon, src in names.items()}
    bones = []
    def add(bone):                                       # parents first
        parent = next((i for i, b in enumerate(bones) if bone.parent and b["src"] == bone.parent.name), -1)
        bones.append({"src": bone.name, "name": back.get(bone.name, bone.name), "parent": parent,
                      "pos": pos(arm.matrix_world @ bone.head_local)})
        for child in bone.children:
            add(child)
    for b in arm.data.bones:
        if b.parent is None:
            add(b)
    index = {b["src"]: i for i, b in enumerate(bones)}

    arm.data.pose_position = "REST"
    bpy.context.view_layer.update()
    meshes = []
    for obj in bpy.data.objects:
        if obj.type != "MESH" or not obj.vertex_groups:
            continue
        me = obj.data
        me.calc_loop_triangles()
        m = obj.matrix_world
        nm = m.to_3x3().inverted().transposed()
        uv = me.uv_layers.active
        out = {"name": obj.name, "verts": [], "normals": [], "uvs": [], "tris": [], "bi": [], "bw": []}
        seen = {}
        for tri in me.loop_triangles:
            corner = []
            for li, vi, n in zip(tri.loops, tri.vertices, tri.split_normals):
                t = tuple(round(c, 5) for c in uv.data[li].uv) if uv else (0.0, 0.0)
                n = (nm @ Vector(n)).normalized()
                key = (vi, t, tuple(round(c, 3) for c in n))
                if key not in seen:
                    seen[key] = len(seen)
                    v = me.vertices[vi]
                    w = [(index[obj.vertex_groups[g.group].name], g.weight) for g in v.groups
                         if obj.vertex_groups[g.group].name in index and g.weight > 0]
                    w = sorted(w, key=lambda p: -p[1])[:4] or [(index[names["Hips"]], 1.0)]
                    total = sum(p[1] for p in w)
                    w += [(0, 0.0)] * (4 - len(w))
                    out["verts"] += pos(m @ v.co)
                    out["normals"] += pos(n)
                    out["uvs"] += list(t)
                    out["bi"] += [p[0] for p in w]
                    out["bw"] += [round(p[1] / total, 5) for p in w]
                corner.append(seen[key])
            out["tris"] += [corner[0], corner[2], corner[1]]   # the mirror flips the winding
        meshes.append(out)
    for b in bones:
        del b["src"]
    with open(path, "w") as f:
        json.dump({"texture": texture, "bones": bones, "meshes": meshes}, f)
    arm.data.pose_position = "POSE"

args = sys.argv[sys.argv.index("--") + 1:]
if args[0] == "clip":            # clip out.emote.json [once]
    export_clip(args[1], loop="once" not in args)
else:                            # model out.model.json texture.png
    export_model(args[1], args[2])
```

From a Garry's Mod addon: unpack the `.gma` (`gmad.exe extract`), decompile the `.mdl` with Crowbar, import the
reference SMD and then each animation SMD with Blender Source Tools (the reference SMD is the rest pose). Check
one clip first: "delta" / "subtract" sequences need adding onto their base pose before export.
