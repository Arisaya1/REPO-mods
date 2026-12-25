# SemiBot Curves — build specification

Target profile: `<local path>`
Project folder: `<profile>\SemiBotCurves`
Deploy folder: `<profile>\BepInEx\plugins\SemiBotCurves`
Game: installed R.E.P.O., Unity Mono, BepInEx 5, Photon PUN2.
Plugin GUID: `com.arisaya.semibotcurves`

## Goal

Add stylized, medium-brown, smoothly shaded Semi-Bot chest and rear attachments. Chest and butt have independent size sliders and independent firmness sliders. Walking, jumping, falling, landing, turning and tumbling drive visible spring deformation. The effect runs on local and remote avatars. Only settings are networked; physics is simulated independently from each avatar's observed motion.

Everyone who should see the attachments must install this mod and its assets. Players without it keep the vanilla appearance.

## Files and shared contract

Model agent owns:
- `tools/build_curves.py` — deterministic Blender Python source, run with the installed Blender CLI.
- `assets/curves.obj`
- `assets/curves.png`
- `assets/curves_rig.json`
- `previews/wip_front.png` as soon as rough geometry exists.
- `previews/front.png`, `back.png`, `side.png`, and `contact.png` when finished.

Coder owns all C# files, csproj/props/manifest/README/MODLOG and tests. Copy the RepoModKit Template and Kit first from:
`<local path>`
The Kit namespace required by the loader is `RepoModKit`.

### Asset format

`assets/curves.obj` contains exactly four object groups:

- `BreastL`
- `BreastR`
- `ButtL`
- `ButtR`

All four use the same canonical local orientation, with each object's root at local `(0,0,0)`:
- `+Z` = outward from the avatar body.
- `+Y` = up.
- `X` = left/right across the body.
- Root ring lies near `Z=0`, with a broad, flattened attachment surface. The visible volume extends toward `+Z`.
- Toward the tip, axial coordinate is positive Z. Reach defaults: breast about 0.22 m and butt about 0.25 m before sliders.
- Mesh coordinates are already in the space expected after the kit loader's X mirror. Reverse OBJ face winding in the custom exporter, while preserving outward normals, so the kit's mirrored X and unchanged winding render correctly.
- Include UVs and smooth normals. Keep each part comfortably below 1,500 triangles.
- Write explicit `o` group lines. No material-library dependency.

`assets/curves_rig.json` uses the kit field shape but all four pivots are zero:
```json
{"parts":[{"name":"BreastL","parent":"","pivot":[0,0,0]},{"name":"BreastR","parent":"","pivot":[0,0,0]},{"name":"ButtL","parent":"","pivot":[0,0,0]},{"name":"ButtR","parent":"","pivot":[0,0,0]}]}
```

`assets/curves.png` is a tileable/seamless warm medium-brown material texture with subtle molded-rubber/panel detail, not photographic skin and no explicit anatomy. UDIMs are not needed. UVs may be simple axial/circumferential mapping.

## Runtime architecture

### Assets

Use `Kit.PluginDir` plus `assets\curves.obj` and `assets\curves.png`. `RepoModKit.ObjLoader.LoadObjGroups` supplies named meshes and `CreateTexturedMaterial` supplies a lit `Standard` material. Never bundle game assets. Clone the loaded mesh for each avatar part because each part deforms independently. Call `MarkDynamic()` on clones.

If assets are absent, log the exact missing path once and leave vanilla visuals untouched. The C# project must still compile before the model arrives.

### Avatar attachment

Patch `PlayerAvatarVisuals.LateUpdate` individually through `SafePatcher`, postfix. Create one `CurveAttachment` only for real avatars (`playerAvatar != null`, not menu/preview avatar). Parent its mount beneath `PlayerAvatarVisuals.meshParent.transform` so the existing avatar animation carries the whole assembly. Do not alter vanilla meshes, colliders, rigidbodies, health, movement or animator state.

Measure the vanilla renderer bounds once before adding mod meshes, in mount-local coordinates. Derive a fit multiplier from measured height / 1.70 m, clamped generously for unusual poses. Use these baseline positions in that local space, scaled to fit:

- BreastL: `(-0.125, bottomY + height*0.70, frontZ + 0.005)`; rotation identity.
- BreastR: `(0.125, bottomY + height*0.70, frontZ + 0.005)`; rotation identity.
- ButtL: `(-0.135, bottomY + height*0.43, backZ - 0.005)`; yaw 180 degrees.
- ButtR: `(0.135, bottomY + height*0.43, backZ - 0.005)`; yaw 180 degrees.

Those values are calibration defaults, not claims about exact model landmarks. Put tweakable mount offsets/scales in clearly named private constants so testing can adjust them without changing physics. Explicitly log the first measured avatar bounds and actual mount names.

Keep local first-person visibility consistent with the vanilla body: local attachments use `ShadowCastingMode.ShadowsOnly` while `PlayerAvatarVisuals.ShowSelfCheck()` is false; remote attachments use `On`. Respect disabled/inactive visuals. Clean up all spawned renderers/meshes in `OnDestroy`; never leave attachments behind on scene/level changes.

### Settings and UI

Persistent BepInEx config, all values shown as percentages:

- `Shape.ChestSize`: 0–200, default 100.
- `Shape.ButtSize`: 0–200, default 100.
- `Physics.ChestFirmness`: 0–100, default 40.
- `Physics.ButtFirmness`: 0–100, default 50.
- `UI.ToggleKey`: default `F6`, configurable. Never F8.

Size 0 disables that pair's renderers. Otherwise size = slider / 100 and scales each pair uniformly around its root. Keep baseline attachment roots unchanged at or below 100%. Above 100%, move each left/right root farther from the center in proportion to size, so 200% shells have twice the baseline center spacing instead of growing into one another.

An IMGUI window contains all four labeled sliders, 0–200% sizes and 0–100% firmness, plus a one-line statement that other players need the mod. Changes apply immediately to the local avatar and are persisted. In gameplay, F6 releases the cursor and uses short timed `InputManager.DisableMovement` / `DisableAiming` while open. Closing restores the cursor lock and lets timed input locks expire.

### Motion-driven spring deformation

Create a small `Spring3` type with position/velocity only. It integrates a damped spring toward zero with a forcing acceleration. Use stable substeps (about 1/120 s, capped catch-up), finite-value guards and maximum offsets.

For every real avatar, derive world linear acceleration from successive mount-root positions each LateUpdate. For the local avatar, prefer `PlayerController.Velocity` when available, falling back to observed motion. Transform acceleration into mount-local space. Add a bounded angular-motion impulse from successive mount rotations. Do not use a cosmetic sine-wave walk cycle.

Firmness `f = slider/100` controls both softness and settling:
- low firmness: soft spring, low damping ratio, larger maximum displacement;
- high firmness: stiff spring, high damping ratio, very small displacement;
- zero motion: acceleration forcing disappears and existing jiggle decays to rest;
- large teleport: reset previous transforms/spring state to avoid explosive impulses.

Per part, precompute an axial weight from canonical Z: `w = pow(clamp01(z / outwardDepth), 1.5)`. Root vertices remain planted. Every active LateUpdate, displace vertices by `spring.Position * w`, with a small size-scaled squash in X/Y if useful. Recalculate normals and bounds only on frames whose deformation changed. Clamp final displacement and reject NaN/Infinity. A size of 0 skips all deformation work.

Remote attachment components use the same firmness/size values received for that avatar and the same locally observed avatar motion. No bone positions or mesh vertices go over Photon.

### Networking

Use event code **164** (163 is used by HelpingFromBehind; 171–174, 181, 191–199 are also taken). Add 164 to the copied Kit's used-code comment.

Register one `NetEvents` handler with `anyTime: true`. Payload:
```text
["SemiBotCurves", 1, ownerActorNumber, chestSize, buttSize, chestFirmness, buttFirmness]
```
- Local and single-player actor id is 1. Multiplayer uses `PlayerAvatar.photonView.OwnerActorNr`.
- Find avatars by enumerating `SemiFunc.PlayerGetAll()` and comparing `OwnerActorNr`; never confuse ViewID and actor number.
- Validate magic/version/payload length/ranges before applying. Clamp all floats and reject NaN/Infinity.
- Cache the latest settings per actor so an attachment created later receives them.
- Broadcast local settings on startup/discovery, after a debounced slider change, when entering a room and on a slow 10-second refresh for late joiners. `NetEvents.Broadcast` handles the local copy and sends to `ReceiverGroup.Others`.
- Do not instantiate synchronized world objects, add PhotonViews or send meshes/physics state.
- No events should mutate settings for the local avatar unless their actor id matches the local actor.

## Verification / done

- Blender script completes using `D:\SteamLibrary\steamapps\common\Blender\blender.exe`; four groups exist with UVs, normals and valid triangle counts.
- Main agent visually inspects front/back/side previews and fixes ugliness or orientation before delivery.
- Scratch spring checks: zero-input stays at rest; finite impulses produce nonzero motion at low firmness; springs settle under every firmness setting; teleports/NaNs do not explode; extents stay bounded.
- `dotnet build` compiles against the installed game and deploys to the exact target profile. Main agent reviews all changes and reruns this build.
- First in-game check needs two modded players: each changes all four sliders, confirms the other player's size changes, and watches remote jiggle during walking, jumping and tumbling. A single player cannot prove remote visuals.
- README states F6, slider ranges, identical-mod requirement, multiplayer test limitation and install folder.
- Keep the profile clean: only source under `SemiBotCurves`, deployed files under `BepInEx\plugins\SemiBotCurves`, normal BepInEx config/log output. Do not put scratch/test projects in the profile.

## Initial commit

Commit the initialized repo with `.gitignore` (`bin/`, `obj/`, `.vs/`) and this spec before implementation. Commit working increments afterward.
