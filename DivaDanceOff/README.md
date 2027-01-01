# DivaDanceOff

[Source](https://github.com/Arisaya1/REPO-mods/tree/main/DivaDanceOff). Made with AI assistance. This is a source-only update with the 2×2 grid and restored hit timing. The complete playable package, including its original dance audio, is not published.

Two dancer enemies, **Miku** and **Teto**, roam the level. If one sees you she walks straight at you, traps you and makes you copy her dance. Until real models and emotes are added (see `ASSETS.md`), both use built-in placeholders.

Everyone in the lobby needs the mod.

Supply your own converted models and emotes in `assets/` using the formats in `ASSETS.md`. The public source excludes the model and animation files. Every player needs the same `assets/` folder.

## How it plays
- Once per level the host rolls: 25% one dancer (Miku or Teto), 5% both, otherwise nobody.
- She only finds you by line of sight: walls and doors block it, and she doesn't see behind her unless you are very close. Break sight for a few seconds and she loses you.
- She cannot be killed or stunned.
- When she reaches you, movement, aim and grabbing are locked for the dance-off.
- Three rounds (10 s, 5 s, 3 s to pick). She dances; pick the same emote from the 2x2 grid. Your character then does what you picked, seen from third person.
- Three right: you are released, she walks off and ignores you for 3 minutes.
- Wrong or too slow: she kills you, dances over the body and walks off.
- **Rivals** (both in the level): both come to the trapped player and dance different emotes side by side. The prompt names one ("Copy TETO"). If you get it wrong, the *other* one does the kill.
- If your game does not answer the host within 4 s (mod missing), she lets you go.

## Install / build
`dotnet build` in this folder. Deploy is **off**. To deploy into your chosen profile (needs BepInEx in that profile), run `dotnet build -p:CopyFilesToPluginOutputDirectoryOnBuild=true`, or set it to `true` in `DivaDanceOff.csproj`. The profile path is in `Directory.Repo.props`.

## Config (`BepInEx/config/com.owner.divadanceoff.cfg`)
| Key | Default | What |
|---|---|---|
| `Spawn.ChanceOneDancer` | 0.25 | chance per level of one dancer |
| `Spawn.ChanceBothDancers` | 0.05 | chance per level of both |
| `Dance.Round1Seconds` / `Round2Seconds` / `Round3Seconds` | 10 / 5 / 3 | time to pick |
| `Dance.WatchSeconds` | 1.5 | she dances this long before the grid opens |
| `Dance.MimicSeconds` | 3.5 | how long you do your picked emote |
| `Dance.PlayerCooldownSeconds` | 180 | how long you are ignored afterwards |
| `Movement.RoamSpeed` / `ChaseSpeed` | 1.3 / 3.2 | m/s |
| `Movement.SightRange` / `ReachDistance` | 22 / 1.9 | metres |
| `Debug.F9ForceStart` / `ForceStartKey` | true / F9 | host, in a level: cycles Miku, Teto, both |

Round times, watch time, mimic time, cooldown, movement and spawn chances are the host's values. All players need the same emote files, because emotes are sent by number.

## Checking a test run
In `BepInEx/LogOutput.log`, search for `[DivaDanceOff]`: `Harmony patches`, `built from vanilla`, `roll:`, `spawned at`, `sees`, `encounter`.
