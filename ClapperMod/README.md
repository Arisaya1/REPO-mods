# The Clapper

A custom R.E.P.O. enemy. It hunts a player, snatches them, drags them across the level, then stops in a
corner and loops the `in_corner` sound while the victim is frozen and shaken violently up and down.

It only disappears when **another** player has line of sight on it. The victim is released and dropped
where the Clapper was. After a delay it respawns somewhere out of sight and starts again.

## Install

Copy the `Clapper` folder into:

```
BepInEx/plugins/Clapper/
    ClapperMod.dll
    in_corner.ogg
```

The folder layout is important: `in_corner.ogg` must sit next to `ClapperMod.dll`.

With r2modman, the profile used here is:

```
%APPDATA%\r2modmanPlus-local\REPO\profiles\Test of the clapper\BepInEx\plugins\Clapper\
```

The mod is host-authoritative and must be installed on **every player** in the lobby.

## Behaviour

- Spawns about 40 s into a level, away from players and out of sight.
- Runs at the nearest living player.
- On contact it grabs them, disables their movement, and carries them.
- Runs roughly 1000 units of path (about 1 km) while the victim is shaken.
- Stops and loops the in-corner sound. The victim stays frozen and shaken.
- Any other player who can see the monster (camera on screen + unobstructed raycast) banishes it.
- Banishing releases the victim at the monster's position; if that spot is off the navmesh they are
  returned to where they were grabbed.
- Respawns after 60-120 s.

## Config

Generated at `BepInEx/config/com.owner.clapper.cfg` after the first launch.

| Section | Key | Default | Meaning |
|---|---|---|---|
| Movement | Hunt speed | 11 | Chase speed |
| Movement | Grab range | 2.4 | Snatch distance |
| Movement | Carry speed | 26 | Speed while carrying |
| Movement | Run distance | 1000 | Path units before it stops and plays the sound |
| Detection | Rescue line of sight range | 90 | Max distance a rescuer can spot it from |
| Spawning | First spawn delay | 40 | Seconds after level load |
| Spawning | Respawn delay min/max | 60/120 | Delay after being banished |
| Audio | Sound volume | 1.0 | In-corner sound volume |
| Audio | Shake strength | 1.2 | Victim shake intensity |
| Safety | Solo release delay | 20 | In singleplayer / with no other living player, release after this many seconds of sound. 0 = never |

## Multiplayer notes

- The host spawns and drives the monster. Every client checks its own camera for line of sight and
  reports sightings to the host.
- The grabbed player's client owns their own position, so they attach themselves to the host's monster
  position each frame. This keeps their camera and synced avatar together.
- Everyone must have the same mod version.

## Building

```
cd ClapperMod
dotnet build
```

`Directory.Repo.props` points at the game install and this r2modman profile. The build copies the DLL,
sound and manifest into `BepInEx/plugins/Clapper/` automatically.

## Source code

The full source is public at https://github.com/Arisaya1/REPO-mods/tree/main/ClapperMod, so you can check exactly what this mod does.

This mod was made with the assistance of AI.
