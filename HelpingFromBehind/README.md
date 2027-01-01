# HelpingFromBehind

**Early release: it builds, but its behaviour has not been playtested, including in multiplayer.**

A suggestive cartoon gag for R.E.P.O.: while you heal another player, you hop in behind them and "help" with great enthusiasm.
The mod does not patch healing amounts or healing speed; it adds the animation, the clap and the movement locks on top.

**Both players need the mod.** If the player being healed doesn't have it, nothing changes.
Anyone else who wants to see the rocking and hear the clap needs it too.

**Being healed and want out? Tap jump.** The animation and lock end for that heal; the healing carries on.

## What happens
- The healed player is held in place, looking at the floor.
- The healer snaps in behind them and rocks back and forth, with a clap on every forward stroke.
- It gets faster and stronger as the healed player's health fills up.
- It also stops when the grab is let go, health is full, either player dies or tumbles, the level changes,
  someone disconnects, or after 30 seconds.

## Install
Use a mod manager (r2modman / Thunderstore Mod Manager), or put `plugins/HelpingFromBehind/` into `BepInEx/plugins/`.
Requires BepInExPack. Written for R.E.P.O. 0.5.4.

## Settings (`BepInEx/config/com.owner.helpingfrombehind.cfg`, created on first launch)
- `AllowOnMe`: turn off to opt out without uninstalling.
- `MinHz` / `MaxHz`: rocking speed at empty / full health (1.2 to 5 per second).
- `BehindDistance`, `RockDistance`, `RockTiltDegrees`, `TargetPitchDegrees`, `CameraBob`: tune the animation.
- `Volume`, `Range`: the clap. Drop `clap*.ogg` files next to the DLL to replace the built-in sound.
- `PreviewEnabled` (off by default) and `PreviewKey` (F7): play it on yourself to test solo.

## Reporting problems
Send `BepInEx/LogOutput.log` from both players. Lines tagged `[HelpingFromBehind]` show when a heal session starts and why it ends.

## Source
https://github.com/Arisaya1/REPO-mods/tree/main/HelpingFromBehind

Made with the assistance of AI.

## Building from source
Needs the .NET SDK (8.0 used) and your own copy of R.E.P.O.; no game files are included.
1. Copy `Directory.Repo.props.example` to `Directory.Repo.props` and set your paths.
2. `dotnet build -c Release -p:CopyFilesToPluginOutputDirectoryOnBuild=false`
3. The DLL is in `bin/Release/netstandard2.1/`. Leave the `-p:` option off to also deploy into your `BepInEx/plugins`.

`tools/make_icon.py` (Python + Pillow) regenerates `icon.png`.
