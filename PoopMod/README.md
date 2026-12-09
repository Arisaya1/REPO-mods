# Poop Mod

Hold **P** (configurable) in a level to poop.

- Every poop plays a fart (positional, everyone hears it) and drops a **gold nugget** out the back of your bottom.
  Each nugget is a real networked valuable worth **$5,000** (config `NuggetValue`).
- Every poop has a **1 in 3** chance (`RuptureChance`) to rupture your internals:
  - you leak oil: black splats on the floor that vanish after 5 seconds,
  - you lose **1 HP per second** (`LeakDamage` / `LeakInterval`),
  - a **bandage** spawns somewhere on the map (it glows and beeps), walk into it to patch yourself up.
- Sound effects: 3 fart clips plus synthesised plop, gold clink, rupture, oil drip, damage zap, bandage beep and patch chime.

Everyone in the lobby needs the mod installed.

Config: `BepInEx/config/com.poopmod.repo.cfg` (created on first launch).
