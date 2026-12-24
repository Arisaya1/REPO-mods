# YandereMod (Yumi)

A silent, clingy yandere companion for R.E.P.O. She picks a darling, stalks them, plays pranks and mini games,
and snaps if you neglect or insult her. She reacts to what you type or say into your mic.

Made with the assistance of AI. Experimental and lightly tested, especially in multiplayer.

## Build
1. Copy `Directory.Repo.props.example` to `Directory.Repo.props` and set your paths.
2. `dotnet build`

## Sounds
Not included. Add your own as `assets/sfx/<name>_NN.ogg` (giggle, hum, gasp, sob, growl, ...). Without them she is quiet.

## Mic (optional)
Copy `listener/` next to the DLL, create a `.venv` there and install `listener/requirements.txt`.
Speech models are not included. Chat works without any of this.
