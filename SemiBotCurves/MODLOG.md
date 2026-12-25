# SemiBot Curves — mod log

## 1.0.0 — pair spacing above 100% size

Fixed roots let the shells intersect (chest above 106%, butt above 102% with the current meshes). Above 100% each
root now moves out by `baseline half spacing * (size - 1)`; at 100% and below, positions are unchanged. On the
torso-follow path the offset is converted to segment space once, in the build pose, so the parts still ride the torso.
Harness: `68 passed, 0 failed`; smallest rest gap over 1-200% is positive for both pairs. Not checked in game.
Side effect: changing size above 100% moves the roots, which may nudge the springs sideways while dragging.

## 1.0.0 — first implementation

Built from SPEC.md on the RepoModKit template, against the installed game (metadata only, no decompiling).
**Nothing has been run in game.**

### Build
`dotnet build --no-incremental` (game closed), deploys to `BepInEx\plugins\SemiBotCurves`:
```
Build succeeded.
    0 Warning(s)
    0 Error(s)
```
Deployed: `SemiBotCurves.dll` (91648 bytes), `manifest.json`, `README.md`, `assets\curves.obj|curves.png|curves_rig.json`
(assets byte-identical to the source folder at build time).

### Tests
Scratch harness (not in the profile; scratch entries are pruned after 24 h idle):
`<local path>`
`dotnet run -- "<mod folder>"` → `63 passed, 0 failed`. It compiles the mod's MathUtil, Spring3, MotionTracker,
CurveMath and CurveSettings files and checks the real assets.

| Area | Result |
|---|---|
| Rest at firmness 0..100 | exactly zero |
| 10 m/s² pulse, peak at 0/40/50/100% | 9.00 / 2.06 / 1.47 / 0.45 cm |
| Settling, firmness 0..100 at 30-240 fps, 200% size | < 1 mm in 6 s (worst 0.067 mm), then exact rest |
| Absurd / NaN / Infinity inputs | finite, inside offset and speed limits |
| Same pulse at 30/60/144/240 fps | 2.05 / 2.06 / 2.07 / 2.08 cm |
| Start/stop walking, jump + landing, turn (40%) | 5.5 / 5.7 / 5.7 cm peak, settles |
| 3 cm torso walk bob (40%) | 0.8 cm |
| Teleport, instant spin, hitch | reset, no kick |
| Payload validation | bad magic/version/length/actor/type/NaN rejected, ranges clamped |
| Assets | 4 groups, 1344 tris each, UVs + unit normals, winding correct after X mirror, no flipped triangles at max soft deformation |

### Choices beyond the letter of the spec
- Each part also follows its torso piece (`PlayerCosmetics.cosmeticParents`, BodyTop* / BodyBottom*), so crouching
  and leaning carry it; `meshParent` alone may not move with the animator. Falls back to the plain mount.
- When that piece's vanilla meshes are measurable, its front/back surface and centre replace the whole-body
  values, and the height is clamped onto it (feet and arms can stick out further than the torso).
- Small downward spring kicks on the vanilla footstep animation events, so level walking still jiggles.
- A remote avatar gets attachments only after its owner sends settings (players without the mod stay vanilla).
- The open window also uses `PhysGrabber.OverrideGrabDisable`, so dragging a slider doesn't grab.

### Unverified (needs the game)
- Placement, size fit, orientation, and whether the torso follow tracks crouch / tumble correctly.
- Local first person: parts are shadows-only; check that large chest sizes don't shadow your own flashlight.
- F6 window: cursor, input lock and slider dragging.
- Footstep events firing, and how strong the jiggle looks.
- Multiplayer (two modded players): settings arriving, late join, remote size changes and jiggle.

First test: join a level and read the `[SemiBotCurves]` lines in `LogOutput.log`: `Harmony patches: 4 applied,
0 skipped`, `assets loaded`, and the `first avatar measured` block (bounds, followed pieces, positions; the eye z
should be positive, otherwise the mount faces backwards). Tuning constants are at the top of `CurveAttachment.cs`.
