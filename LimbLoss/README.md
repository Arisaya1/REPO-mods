# LimbLoss

Getting hurt can knock one of your parts off. It flies away as a real, grabbable object that looks like that part of
you. Everyone in the lobby needs the mod.

## How it works
- Every hit you survive rolls once: 10 damage 10%, 30 damage 40%, 60 or more 80%. Arms and legs are equally likely,
  the torso is less likely. The head never comes off.
- **Put a part back:** hold it near its owner and press **E**.
  - You can fix one missing arm or one missing leg yourself.
  - With both arms, both legs or the torso gone, someone else has to do it.
  - With the torso gone, the torso goes back first.
- **One arm gone:** you can still grab. No left arm: no flashlight. No right arm: no grabber arm on your body.
- **Both arms gone:** no grabbing, no using or equipping items.
- **One leg gone:** slower, no sprint.
- **Both legs gone:** you crawl, very slowly, and can't jump.
- **Torso gone:** you are a head on the floor. Your arms leave with the torso, your legs drop separately. Very slow,
  small hop, no grabbing.
- Everything resets when you die, are revived, or the level ends.

Playing alone, nobody can help with both arms, both legs or the torso: use the restore key, or finish/fail the level.

## Config (`BepInEx/config/com.owner.limbloss.cfg`)
- `Game.ChanceMultiplier` (1): multiplies the chance to lose a part.
- `Game.ReattachDistance` (1.5): metres between the held part and its owner's body.
- `DebugKeys.Enabled` (true): enables the two keys below.
- `DebugKeys.DetachKey` (F6): lose a random part.
- `DebugKeys.RestoreKey` (F4): get all your parts back.

Both keys can be changed in the config.

## Source
LimbLoss was made with AI assistance. [Source on GitHub](https://github.com/Arisaya1/REPO-mods/tree/main/LimbLoss).
