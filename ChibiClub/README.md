# ChibiClub

Little chibi creatures that help you, and one girl who does not like sharing them.

## What happens
- Each level the host rolls once: 20% the Yandere (YandereMod), 25% the chibi club, otherwise neither.
- **Chibis** (three by default, one of each variant) wander and squeak. They lead you to valuables nobody has found, squeal and point when a monster is near, lighten heavy valuables while they are beside you, and sometimes heal you a little.
- **The girl** watches from a distance. Stay within about 3 m of the chibis where she can see it and she gets jealous: she stares, then huffs, then her eyes glow.
- If it fills up, she hunts down every chibi (very messy, cartoon blood), then every player. She is slower than a sprinting player, only knows what she sees and hears, and gives up after about 90 seconds.

## Keys (host)
- **End**: force-start the club in a playable level. The mod refuses if YandereMod is loaded and the Yandere is active, queued, or picked for that level. Change `Debug.ClubForceKey` to rebind it or set `Debug.ForceStart = false` to disable it.
- With `Debug.DebugKeys = true`: **PageUp** snaps her at once, **PageDown** calms her.

## Config
`BepInEx/config/com.owner.chibiclub.cfg` (made on first launch): chances, chibi count, cooldowns, jealousy timings, speeds, volume, model scale.

`Club.HelpersPerClub` replaces `Club.ChibiCount` and defaults to `3`. Helpers cycle through `chibi1`, `chibi2`, and `chibi3` in order.

## Models
The ZIP includes all four original skinned models and their textures. For manual installation, copy `plugins/ChibiClub` into `BepInEx/plugins/` and keep the `assets/` folder beside the DLL.

The three chibi models are by JustDesuChan, with VRChat ports by mindlessgonzo. The Monika model is from asifsaj’s Monika V3 package. ChibiClub is unofficial fan work and is not affiliated with Team Salvato.

If a skin is missing or fails to load, the mod falls back to a rigid model (`.obj`, `.png`, and `_rig.json`) or a built-in placeholder. See [SPEC.md](SPEC.md) for the file layout.

Everyone in the lobby needs the mod. The host's config decides the gameplay.

## Source
ChibiClub was made with AI assistance. [Source on GitHub](https://github.com/Arisaya1/REPO-mods/tree/main/ChibiClub).
