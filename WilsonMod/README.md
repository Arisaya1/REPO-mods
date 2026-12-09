# Wilson Volleyball Mod for R.E.P.O.

Adds a 3D recreation of **Wilson** (the 18-panel Cast Away volleyball with the bloody handprint face decal) that rolls around the map.

## Behaviour
- Roams around the map and only rolls after a player when it actually has unobstructed line of sight (walls and closed doors block its sight; if you break sight, it checks your last seen spot briefly before going back to roaming).
- Walking into Wilson trips you into a physics tumble and launches you around (non-lethal — Wilson will not kill you).
- Hitting the ground sets off a harmless comedic explosion + knockback bounce and plays *"I'm sorry Wilson!"* with 3D echo and in-game 3D room reverb (`ReverbDirector` + `AudioLowPassLogic` wall occlusion).
- After knocking someone around once, Wilson rolls off to a distant part of the map and leaves players alone for a while before roaming again.
- Fully networked via Photon (all players in the lobby need the mod installed).

## Configuration (`BepInEx/config/com.owner.wilsonmod.cfg`)
- **Spawning:** `GuaranteedSpawnPerLevel`, `GuaranteedSpawnCount`, `FirstSpawnDelay`, `InEnemyPool`, `DebugSpawnKey` (default `F8`)
- **Wilson:** `BallDiameter`, `RoamSpeed`, `ChaseSpeed`, `ChaseRange`, `LoseSightMemory`, `WanderOffSeconds`, `TripRadius`, `TripCooldown`, `Health`
- **Trip & Explosion:** `LaunchForce`, `LaunchUpRatio`, `LaunchForwardRatio`, `ExplosionSize`, `ExplosionForce`
- **Sound:** `SoundVolume`, `SoundRange`, `EchoDelayMs`, `EchoDecay`, `EchoWetMix`, `ReverbMix`
