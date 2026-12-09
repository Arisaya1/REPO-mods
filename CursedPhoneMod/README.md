# Cursed Phone

Changes the game's own phone valuable. It is still a normal phone you grab, carry, throw and extract, but:

- **Worth $30,000** (`DollarValue` in the config).
- **Extremely fragile.** It gets the game's weakest durability preset, and after its first pickup any hit faster than 3 m/s forces a break.
- **While someone holds it, it blasts `cb.ogg` on a loop**, loud, from the phone, with the game's 3D echo and reverb. Everyone in range hears it, walls muffle it.
- **While someone holds it, every enemy on the map is sent to the phone** (repeated every 2 s).

Everyone in the lobby needs the mod installed. The enemy lure runs on the host.

## Config (`BepInEx/config/com.owner.cursedphone.cfg`)

| Key | Default | Meaning |
|---|---|---|
| `DollarValue` | 30000 | Value of the phone |
| `UseWeakestDurability` | true | Weakest vanilla durability preset |
| `ExtraBreakSpeed` | 3 | Hit speed (m/s) that forces a break, 0 = off |
| `Volume` | 1 | Loudness |
| `RangeMetres` | 90 | How far it can be heard |
| `ReverbMix` | 1.1 | Amount of the game's 3D reverb |
| `KeepRingingAfterDrop` | false | Keep ringing once picked up, even when dropped |
| `LureRangeMetres` | 500 | Enemy lure range, large = whole map |
| `LureIntervalSeconds` | 2 | Lure repeat rate |

Replace `cb.ogg` next to the DLL to change the sound (convert with `ffmpeg -i in.mp3 -vn -c:a libvorbis -q:a 5 cb.ogg`).
