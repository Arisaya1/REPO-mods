# YandereMod ("Yumi")

A silent, clingy yandere companion for R.E.P.O. She picks a darling, stalks them, plays pranks and mini games, and
snaps if you neglect or insult her. She reacts to what you type or say into your mic.

Made with the assistance of AI. Experimental and lightly tested, especially in multiplayer.

## About this update (source only)
- Updated: C# source, project file, speech listener source and model authoring scripts.
- No new package or DLL, and no audio, models or textures.
- Any media already in this folder comes from an earlier upload. It was not updated or verified against this source,
  so it may not match how the mod now behaves. Some of the older audio was taken from third parties and belongs to its
  owners.

## Build
1. Copy `Directory.Repo.props.example` to `Directory.Repo.props` and set your paths.
2. `dotnet build` (this also copies the output into your BepInEx profile; add
   `-p:CopyFilesToPluginOutputDirectoryOnBuild=false` to only compile).

A source build on its own has no model or sounds.

## In game
- Each level has a 20% chance (`SpawnChancePerLevel`) that she spawns, a few seconds in. With ChibiClub installed, its
  shared per-level roll decides instead, so she and the club never share a level. Walk up to her and you are her
  "darling" for the level.
- **She never speaks.** No voice lines, no subtitles. Read her face, body, the marks by her head (heart, anger, sweat,
  ?, !), her red eyes and her noises (giggle, hum, gasp, sob, growl). She warns of a monster by turning, pointing and
  gasping.
- **What you do counts most.** Running off and staying away, ignoring her (not looking at her, not staying by her, no
  kind word), throwing or swinging things into her, grabbing at her (grab while aiming at her up close) and taking back
  what she stole all earn strikes.
- **Words:** chat (T) or your mic (the one picked in the game's audio settings). Only recognised compliments, insults and
  mentions of other girls do anything.
- **Stalking:** while sweet she stays near, not underfoot. At 1-3 strikes she trails you out of sight, tiptoes, crouches
  behind cover, leans round corners, and now and then is standing right behind you. Loot help at 0-1 strikes.
- **Praise her to fight:** three compliments in 45 s while she has no strikes and a monster is close, and she goes after
  it (never the big difficulty 3 ones). Ask again within 5 minutes and she sulks; a third time is a strike.
- **Pranks and attacks (2-3 strikes):** traps and door slams, a back-hug (mash JUMP to break free), dragging you off and
  shutting the doors, lights out and an ambush, pretending to be sweet to lure you in. Smaller ones: a tap on the
  shoulder, footsteps with nobody there, a squeaky voice (multiplayer), floating loot, pulling your view round to her,
  a party popper in the face, a heart balloon tied to you.
- **Snapped (4 strikes):** she hunts by sight and hearing. Break line of sight and be quiet: crouch or crawl; running,
  walking close by, talking and crashing into things give you away. The chase music fades when she has lost you. After a
  while she comes to, cries, and offers a little health. Sometimes that "help" hurts.
- A compliment during a rage is a gamble. A sweet word also gets back anything she stole.

## Mini games
At 0-2 strikes (sometimes after a compliment) she comes over, beckons and shows the game's symbols with an **E**. Press
the interact key to play; ignoring her costs nothing. No game comes round again before the others have had a turn.
Winning forgets a strike. Walking out (or into the truck) is a strike or a spiteful prank. A monster nearby calls the
game off.

| sign | game | how |
|---|---|---|
| closed eyes ? | Hide and seek | hide while she counts; stay unseen until her countdown ends. Running gives you away |
| red + green | Red light, green light | move only while her back is turned (music plays); reach her. Three lives |
| hand ? hand | Which hand | look at a fist, press E: loot or a heal, or a trick |
| hand ! | Tag | she taps you and skips off; catch her before the countdown ends |
| monster ? weight | Charades | she mimes heavy / breakable / drink / monster: bring one to her, or go and look at a monster |
| eye + arrows | Copy me | do her moves in order: crouch, jump, spin round, look up, or wave (shake your view left-right) |
| heart ! | Hot potato | take the ticking heart back to her before it pops, three times |
| two eyes | Staring contest | keep looking at her, whatever happens |
| present ? | Treasure hunt | claps and flames are warmer, a shaken head and snow are colder |

## Test keys (host, in a level)
| key | does |
|---|---|
| F9 | spawn her / bring her to you (refused if ChibiClub won the level's roll) |
| F10 / F11 | add / remove a strike (F11 while snapped: she comes to, apologises, offers help) |
| F1 | fight nearby non-boss monsters now |
| F2 | fake-sweet lure |
| F3 | lights-off ambush |
| F4 | back-hug |
| F5 | drag you and shut the doors |
| F6 | next prank (cycles through all of them) |
| F7 | rig a drop trap |
| Home | start the next mini game (cycles through all nine) |
| Keypad 1-9 | hide and seek, red light, which hand, tag, charades, copy me, hot potato, staring, treasure |

`DebugKeys = false` in the config turns everything but F9 off.

## Config
`BepInEx/config/com.owner.yanderemod.cfg`: spawn chance, mood timings, the Actions / Praise / Attacks / Hunt / Games
sections, speeds, damage and launch force, listener path, volume, debug keys.

## Assets the code loads
`assets/model/` (`yumi.obj`, `yumi.png`, `yumi_rig.json`, `yumi_skin.json`) and, optionally,
`assets/sfx/<name>_NN.ogg` (or `<name>.ogg`) next to the DLL. Missing sounds are silent.

## Mic (optional)
Copy `listener/` next to the DLL, create a `.venv` there and install `listener/requirements.txt`. Speech models are not
included (see `listener/README.md`). Chat works without any of this. If your config already has other `ListenerDir` or
`PythonExe` values, BepInEx keeps them.

## Model authoring scripts
`tools/` builds the model from code. Running them overwrites files in `assets/model/`.
- `python tools/paint_atlas.py` (needs numpy and Pillow)
- `blender -b --factory-startup --python tools/build_yumi.py`
- `blender -b --factory-startup --python tools/export_skin.py`
- `tools/render_previews.py` and `tools/render_anim.py` check the exported files (same Blender command form).

## Logs
Everything she does is in `BepInEx/LogOutput.log` with the `[Yumi]` tag.
