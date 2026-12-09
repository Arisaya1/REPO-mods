# Loud Mouth

The game listens to your microphone. If you get too loud:

- one of three sounds plays from you (everyone hears it, positional, with the game's echo),
- oil sprays out across the floor behind you, and disappears after **20 seconds**,
- every enemy within 40 m is sent to investigate where you are.

A small mic meter at the top left shows your level in dB and the trigger line (turn it off with `ShowMeter = false`).

Everyone in the lobby needs the mod installed.

## Tuning

Config: `BepInEx/config/com.owner.loudmouth.cfg` (created on first launch).

| Setting | Default | Meaning |
|---|---|---|
| `ThresholdDb` | -16 | Level that triggers it. Speech is about -35 dB, shouting about -15 dB. Raise it to make it harder. |
| `CooldownSeconds` | 6 | Time between blow-outs. |
| `Source` | Auto | Always the microphone selected in the game's audio settings. `Auto` = the game's voice recorder in a lobby, the mod's own capture in singleplayer. Also `Recorder`, `Game` (the game's own loudness value) or `Microphone` (force the mod's own capture). |
| `Metric` | Average | `Peak` reacts faster. |
| `SpillSeconds` | 20 | How long the oil stays. |
| `SplatCount` / `SpillSize` | 60 / 1 | How big the spray is. |
| `AlertRangeMetres` | 40 | How far enemies are called from. |
| `MasterGainDb` | -5 | Extra volume change for every sound. The nuclear clip also has its own `NuclearDiarrheaGainDb` (-14). |
| `ExplodeChance` | 0.1 | Chance (1 in 10) that a blow-out also makes you explode, a moment after the sound. |
| `ExplosionDamage` | 30 | Health lost when you explode. Never kills you: you always keep at least 1 HP, and you can't take damage while ragdolled. |
| `LaunchForce` / `TumbleSeconds` | 14 / 2.5 | How hard you are thrown and how long you stay ragdolled. |

## AI disclosure
Made with the assistance of AI.
