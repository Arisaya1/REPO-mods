# ChibiClub spec

GUID `com.owner.chibiclub`. Host decides everything; clients play results.

## Stalker roll (shared with YandereMod)
`public static class ChibiClub.StalkerRoll` with `public static int Winner()`: `0` nobody, `1` Yandere, `2` club.
- Rolled lazily, once per level (keyed on the `LevelGenerator` instance), by whoever calls first: one random number, `< YandereChance` (0.20) is 1, the next `ClubChance` (0.25) is 2.
- Returns 0 on clients and in the menu, lobby and shop, without using up the roll.
- End (the default `Debug.ClubForceKey`) sets the level's winner to 2. It is refused if the Yandere is active or queued, or was picked while YandereMod is loaded.

## RaiseEvent codes
| Code | Event | Payload |
|---|---|---|
| 111 | spawn | girl xyz, girl yaw, count, chibi xyz... |
| 112 | state, 10 Hz unreliable | count, (id, xyz, yaw, pose, hasAim, aim)..., girlPresent, (xyz, yaw, pose, hasAim, aim) |
| 113 | effect | `Fx` id, then: Sound (id or -1 = girl, sound), ChibiDeath (id, xyz, seed), Gift (actor, amount, xyz), Kill (actor, xyz, seed), GirlGone (why) |

Chibi IDs are `0..count-1`. The three chibi variants are selected by `id % 3`: `0` = `chibi1`, `1` = `chibi2`, `2` = `chibi3`. `Club.HelpersPerClub` defaults to `3`, giving one of each variant.

## Model files
One folder per model under `BepInEx/plugins/ChibiClub/assets/`. The mod creates empty model folders at launch. User-supplied assets are local only and are not included in the mod download or source repository.

### Skinned models
The mod tries these paths first, relative to the plugin folder:

```
assets/girl/girl_skin.json
assets/chibi1/chibi1_skin.json
assets/chibi2/chibi2_skin.json
assets/chibi3/chibi3_skin.json
```

Keep each JSON's referenced PNG textures beside it, with their original filenames. The runtime builds a `SkinnedMeshRenderer` from the JSON and textures; no AssetBundle is needed. If the skin is absent or cannot load, the mod tries the rigid fallback.

### Rigid fallback
A rigid model needs **all three** files; otherwise the built-in placeholder is used:

```
assets/girl/    girl.obj    girl.png    girl_rig.json
assets/chibi1/  chibi1.obj  chibi1.png  chibi1_rig.json
assets/chibi2/  chibi2.obj  chibi2.png  chibi2_rig.json
assets/chibi3/  chibi3.obj  chibi3.png  chibi3_rig.json
```
Models load the first time they are needed: newly added files appear at the next club spawn; replacing an already loaded model needs a game restart.

**OBJ**
- Metres, +Y up, facing +Z, feet at y = 0, transforms applied, has UVs and normals. One PNG per model.
- One `o` group per moving part: `Body`, `Head`, `ArmL`, `ArmR`, `LegL`, `LegR`. Arms modelled hanging down.
- Girl only, optional: `EyeL`, `EyeR` (children of `Head`); they turn glowing red. Without them a red light in front of the face does the job.
- Export a normal OBJ (counter-clockwise faces, outward). This mod's loader mirrors X **and** reverses the winding itself (the unmodified kit loader does not), so do not flip faces in the exporter.

**Rig JSON**
```json
{"parts":[
  {"name":"Body","parent":"","pivot":[0,0.75,0]},
  {"name":"Head","parent":"Body","pivot":[0,1.27,0]},
  {"name":"ArmL","parent":"Body","pivot":[-0.19,1.17,0]},
  {"name":"ArmR","parent":"Body","pivot":[0.19,1.17,0]},
  {"name":"LegL","parent":"Body","pivot":[-0.085,0.7,0]},
  {"name":"LegR","parent":"Body","pivot":[0.085,0.7,0]}
]}
```
Pivots are absolute joint positions **after** the X mirror: pivot x = minus the x seen in the OBJ. `ArmL` is the part on negative x in game (the character's left when it faces +Z).

**Sizes** (at scale 1): girl about 1.55 m; chibis about 0.55 m including ears or hat. `Visual.GirlScale` / `Visual.ChibiScale` adjust.

**Placeholders**: chibi1 pink with long ears, chibi2 blue box head with a lamp antenna, chibi3 yellow with round ears and tail; the girl has a dark dress and twin tails.

## Behaviour
**Chibis** (host, navmesh walkers without colliders: monsters and players pass through; only the girl can kill them)
- Lead: one at a time, to the nearest undiscovered valuable 4-32 m from a player within 5.5 m. Waits if left behind. Cooldown `GuideCooldown`.
- Alarm: an enemy within `AlarmRange` while a player is within 16 m (at most two chibis at once).
- Carry: up to two follow a carrier of a valuable with mass >= `CarryMinMass`; within 3.5 m they call the game's timed `PhysGrabObject.OverrideMass(mass * CarryMassFactor, 0.2)`, which lapses on its own.
- Heal: a player at least 15 HP down, `HealAmount` (10), at most once per `HealCooldown`. Applied by the player's own client.

**Girl**
- Jealousy fills over `JealousSeconds` while a player is within `JealousRadius` (3 m) of a chibi and she has line of sight (25 m); empties over `CalmSeconds`.
- Stages at 25 % (stare), 50 % (huff, steam puffs), 75 % (glowing eyes, creeps closer), 100 % (snaps).
- Snap: 3 s windup, then each chibi in turn (warps next to one she cannot reach for 8 s), then players for `HuntSeconds` (90). Sight: 22 m (crouched 10 m), 200 degree cone, walls and doors block. Hearing: running within 11 m and the noises monsters investigate within 22 m. Speed `PlayerHuntSpeed`, never above 75 % of sprint speed. A catch kills. Then she leaves.

## Limits
- She and the chibis walk the navmesh and do not push doors; they can pass through a closed one.
- A player joining mid-level sees them from the state event, but not earlier splats.
