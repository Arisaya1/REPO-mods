# ChaosMod (Chaos Level)

**Source only.** The original `beethoven5.ogg` recording is not included, and there is no public install package.

Each level has a 1 in 50 chance (configurable) of being a **chaos level**. On a chaos level:

- a red "CHAOS LEVEL" banner and a corner label appear, with a short camera shake;
- Beethoven's 5th Symphony (1st movement) plays from the middle of the map until the level ends. It gets louder as you approach and is muffled by walls.

**ChaosMod spawns nothing and changes no spawn rates by itself.** It only tells supported mods that a chaos level is on. With none of them installed you get the banner and music, even though the banner says "20x SPAWNS".

## Optional companion mods

None of these are required. Each of these 1.0.0 releases checks for ChaosMod:

| Mod | On a chaos level |
|---|---|
| [Clapper](https://thunderstore.io/c/repo/p/Arisaya1/Clapper/) | extra Clappers keep arriving (up to 20) |
| [Cow](https://thunderstore.io/c/repo/p/Arisaya1/Cow/) | extra cows, faster rampage timer, bigger swarm |
| [SpiderJumpscare](https://thunderstore.io/c/repo/p/Arisaya1/SpiderJumpscare/) | much shorter wait before the spider |
| [WhoopeeCushions](https://thunderstore.io/c/repo/p/Arisaya1/WhoopeeCushions/) | many more cushions |
| [YeahOkay](https://thunderstore.io/c/repo/p/Arisaya1/YeahOkay/) | guaranteed to show up, sooner, with extra copies |

## Requirements and install

- R.E.P.O. with [BepInExPack](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) 5.4.2305 (BepInEx 5.4.23.5). No other dependencies.
- Install with r2modman / Thunderstore Mod Manager, or copy `plugins/ChaosMod` into `BepInEx/plugins`.
- Uninstall by removing that folder.

## Multiplayer

The host rolls the chaos level. Everyone who should see the banner and hear the music needs the mod. Someone who joins after the level's roll does not get it for that level.

## Config

`BepInEx/config/com.owner.chaos.cfg`, created on first launch:

| Section / key | Default | Meaning |
|---|---|---|
| Chaos / Chance | 0.02 | Chance per level (host) |
| Chaos / Spawn multiplier | 20 | Value companion mods read (1-100); also shown on the banner |
| Chaos / Every level is chaos | false | For testing |
| Music / Volume | 1 | 0-1 |
| Music / Max distance | 150 | Hearing range in metres (50-2000) |

## Status and troubleshooting

In the author's game log the mod loads, the song loads and the per-level roll runs. A chaos level itself (banner, music, multiplayer sync, companion effects) has not been confirmed in a playtest. Problems: send `BepInEx/LogOutput.log`.

## Credits

- Music: Ludwig van Beethoven, Symphony No. 5 (the composition is public domain). **Recording performer and licence: not yet established.**
- Made with the assistance of AI.
- Source: https://github.com/Arisaya1/REPO-mods/tree/main/ChaosMod
