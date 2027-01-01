# SemiBot Curves (early build)

Cosmetic chest and rear attachments for Semi-Bots, with size and firmness sliders and spring jiggle.
Medium-brown, mechanical styling (seams, vents, rivets). No explicit detail.

## Status: experimental

**This is an early build and it looks rough.** It has had one short single-player session on R.E.P.O. v0.5.4: the
plugin loaded and attached to the player. The verdict from that session was that the shapes look bad in game and
need to be rounder and smoother, and that they do not appear on the pause-menu avatar preview. Neither has been
fixed.

Not confirmed in game: the sliders, jiggle strength, crouch and tumble follow, and **anything multiplayer**.

## Use

Press **F6** to open the slider window; press it again, or Close, to shut it. While it is open the cursor is free and
movement, looking and grabbing are locked.

| Slider | Range | Default | Effect |
|---|---|---|---|
| Chest size | 0-200% | 100% | 0 hides the chest pair |
| Butt size | 0-200% | 100% | 0 hides the butt pair |
| Chest firmness | 0-100% | 40% | low is bouncier, high barely moves |
| Butt firmness | 0-100% | 50% | same |

Settings are saved in `BepInEx/config/com.arisaya.semibotcurves.cfg`. The key can be changed there
(`UI.ToggleKey`; F8 is not allowed).

Cosmetic only: no new colliders, and no changes to health, movement or animation.

## Multiplayer

**Everyone who should see the attachments needs the same version of this mod.** Players without it keep the vanilla
look. Only the four slider values are sent (Photon event code 164); each PC simulates the jiggle itself. This has not
been tested with two players.

## Known limitations

- Rough in-game appearance.
- Not shown on the pause-menu or other menu avatar previews (the mod skips them).
- In first person your own attachments only cast shadows, so you do not see them on yourself.
- Placement is measured once when your Semi-Bot appears. Clipping with cosmetics is possible and has not been checked.
- A mod or game update that changes the player model or uses event code 164 may break it.

## Install

Install with a mod manager (r2modman or Thunderstore Mod Manager). It needs BepInExPack.

Manual install: copy the `SemiBotCurves` folder from the zip's `plugins` folder into `BepInEx/plugins/`. Keep
`assets/` next to `SemiBotCurves.dll`.

To uninstall, remove that folder.

## Reporting problems

Open an issue on the repository with `BepInEx/LogOutput.log`. Lines start with `[SemiBotCurves]`.

## About

Made with the assistance of AI.

Source: https://github.com/Arisaya1/REPO-mods/tree/main/SemiBotCurves
