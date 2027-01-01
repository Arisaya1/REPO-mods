# Yumi's listener

Speech-to-text only: it hears the player and sends the words to the mod. The mod decides what they mean.

| file | what is in it |
|---|---|
| `listen.py` | mic capture, speech-to-text, UDP (protocol in its docstring) |
| `mic.py` | which microphone to open |
| `test_listen.py` | mic matching, mic message, audio files through speech-to-text; opens no device |

Microphone: the one picked in R.E.P.O.'s audio settings. `mic.txt` or `--device` overrides it.
`listen.py --check` shows which real mics deliver signal.

## Model files (`model/`, not in git)

| path | source | SHA-256 |
|---|---|---|
| `parakeet/encoder-model.int8.onnx` | huggingface.co/istupakov/parakeet-tdt-0.6b-v2-onnx | `4aa078000b297e76b2620d1d07becfb1fd612971845fd3e27fcca35e9114d89d` |
| `parakeet/decoder_joint-model.int8.onnx` | same | `097d6c656ab40d266b8030c369a4d836934cb7f3aaea7b8827a37784a1b6ee19` |
| `parakeet/config.json`, `vocab.txt` | same | |
| `base.en/` (fallback) | huggingface.co/Systran/faster-whisper-base.en | |

NVIDIA publishes Parakeet as `.nemo` only; the ONNX export is by the author of onnx-asr.

## Tests

`test_listen.py` also feeds voice clips from `../assets/voice` through speech recognition. Those clips and the speech
models are not part of the source, so those checks fail without your own local copies. The mod does not load voice clips.
