# MattMod

Adds **Matt** (wielding a wooden baseball bat) as a custom networked enemy in **R.E.P.O.**

## Behaviour
- Matt strolls through the level carrying his baseball bat.
- When he spots you, he plays **"Nice shot!"** and gives you **3 seconds to hide** (break line of sight behind walls/props or duck under cover).
- If you're still in view after 3 seconds, Matt **charges** you and swings his bat.
- Getting hit turns you into an **invincible human pinball** for **5 seconds**: you bounce and ricochet wildly off walls, floors, ceilings, and props. You cannot die from the hit or the bouncing. Matt calmly walks away afterward.
- While bouncing, you act as a high-speed physics projectile and deal **exponential momentum damage** to any enemies you slam into — **and friendly fire to teammates!** The faster you're moving, the more catastrophic the impact.

## Configuration
Generated at `BepInEx/config/com.mattmod.repo.cfg` after first launch. All timings, speeds, bounce physics, exponential damage parameters, spawn rates, and an optional debug spawn hotkey (`DebugSpawnKey`) are configurable.

## Multiplayer
All players in a lobby must have `MattMod` installed.

## Changelog
See [CHANGELOG.md](CHANGELOG.md).

Source: [github.com/Arisaya1/REPO-mods](https://github.com/Arisaya1/REPO-mods/tree/main/MattMod). Made with the assistance of AI.
