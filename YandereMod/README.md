# YandereMod (Yumi)

A silent, clingy yandere companion for R.E.P.O. She picks a darling, stalks them, plays pranks and mini games,
and snaps if you neglect or insult her. She reacts to what you type or say into your mic.

Made with the assistance of AI. Experimental and lightly tested, especially in multiplayer.

## Build
1. Copy `Directory.Repo.props.example` to `Directory.Repo.props` and set your paths.
2. `dotnet build`

## Sounds
Included in `assets/sfx/` (sources in `assets/sfx/SOURCES.txt`). Many were taken from YouTube and belong to their
owners. `tools/voice_ref/` holds the generated voice samples.

## Mic (optional)
Copy `listener/` next to the DLL, create a `.venv` there and install `listener/requirements.txt`.
Speech models are not included. Chat works without any of this.
