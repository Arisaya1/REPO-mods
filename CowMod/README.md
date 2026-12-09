# Cow

A static cow that is scared of players. Kill it with your friends within 10 minutes. If it is still
alive 10 minutes after it spawned, a swarm of cows spawns, turns aggressive and hunts every player
until they are all dead.

## How it works
- One cow spawns per level, ~60 s after the level starts (host decides).
- **Before the rampage** the cow is harmless: it grazes, and bolts away from any player within
  14 m (and after being hurt or after a failed grab attempt). It never attacks.
- Health scales with players: 300 x living players.
- **Picking it up:** look at it, press Grab. Needs 2 grab-strength upgrades (configurable) - weaker
  players get a "too strong to lift" message and the cow bolts. While held it hangs in front of your
  camera and follows your aim. Swing or run it into a wall or the floor fast enough and it takes
  slam damage. It wriggles free after 12 s.
- Other damage: weapons (any vanilla `HurtCollider` that can hurt enemies) and thrown objects.
- **Killed in time:** no rampage. **Not killed in 10 minutes:** "THE COWS HAVE COME", 3 extra cows per
  living player spawn, and every cow (including the original) turns aggressive, relentless and
  unkillable (and can no longer be picked up).

## Debug keys (host, in a level)
F9 spawn a cow near you, F10 hurt the nearest cow by 50, F11 start the rampage now.
The overlay shows your strength upgrades against the number needed.

Everything is configurable in `BepInEx/config/com.owner.cow.cfg`. Every client needs the mod.

## Credits
Cow 3D model: designed by Creazilla.com (free for personal and commercial use; redistribution
requires credit to Creazilla.com and a link to the model's page, which should be added here before
publishing the mod).

## Source code

The full source is public at https://github.com/Arisaya1/REPO-mods/tree/main/CowMod, so you can check exactly what this mod does.

This mod was made with the assistance of AI.
