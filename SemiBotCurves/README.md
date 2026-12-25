# SemiBot Curves

Stylized, medium-brown chest and rear attachments for Semi-Bots, with spring jiggle from walking, jumping,
falling, landing, turning and tumbling. Cosmetic only: no colliders, health, movement or animation changes.

## Use

Press **F6** in game to open the slider window (press again, or Close, to shut it). While it is open the cursor is
free and movement, looking and grabbing are locked.

| Slider | Range | Default | Effect |
|---|---|---|---|
| Chest size | 0-200% | 100% | 0 hides the chest pair |
| Butt size | 0-200% | 100% | 0 hides the butt pair |
| Chest firmness | 0-100% | 40% | low = soft and bouncy, high = barely moves |
| Butt firmness | 0-100% | 50% | same |

Sliders apply immediately and are saved in `BepInEx/config/com.arisaya.semibotcurves.cfg`
(`Shape.ChestSize`, `Shape.ButtSize`, `Physics.ChestFirmness`, `Physics.ButtFirmness`, `UI.ToggleKey`; F8 is not allowed).

In first person your own attachments only cast shadows, so they never block the view.

## Multiplayer

**Everyone who should see the attachments needs the identical mod and assets.** Players without it see the vanilla
game, and their own Semi-Bot stays vanilla on your screen. Only the four slider values are sent (Photon event 164,
resent every 10 s for late joiners); each PC simulates the jiggle from the movement it sees.

**Not verified:** this has not been play-tested. Remote visuals in particular need two players with the mod:
each changes all four sliders, confirms the other sees the size change, and watches the other walk, jump and tumble.

## Install

The folder `BepInEx/plugins/SemiBotCurves/` must contain `SemiBotCurves.dll`, `assets/curves.obj` and
`assets/curves.png`. If an asset is missing, the log names the exact path and avatars stay vanilla.

## If something looks wrong

Send `BepInEx/LogOutput.log`. The `[SemiBotCurves] first avatar measured` block lists the bounds, mount and
positions used. Placement constants are at the top of `CurveAttachment.cs`.


## About
Made with the assistance of AI. Source: https://github.com/Arisaya1/REPO-mods/tree/main/SemiBotCurves

Status: early build. The art is a first pass and placement is untested in game.
