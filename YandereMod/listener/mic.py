"""Which microphone to open.

Order: --device or mic.txt (manual override) -> the mic picked in R.E.P.O.'s audio settings (the mod sends its
name) -> a real, non-virtual mic that actually delivers signal (Razer BlackShark, then Focusrite, then any other).
"""
import os
import re
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MIC_FILE = os.path.join(HERE, "mic.txt")
PREFERRED = ("razer blackshark", "analogue 1 + 2")
VIRTUAL = ("virtual", "voicemeeter", "vb-audio", "cable", "droidcam", "steam streaming", "sound mapper",
           "primary sound", "stereo mix", "line in", "aux jack")
APIS = ("Windows WASAPI", "Windows DirectSound", "MME")  # full names first; MME cuts them at 31 characters
SILENT_DB = -90.0  # virtual and dead inputs sit at -96 dBFS or below, a real mic's hiss is well above


def override(device_arg=None):
    """--device, else the first line of mic.txt that is not a comment, else ""."""
    if device_arg:
        return device_arg.strip()
    try:
        with open(MIC_FILE, encoding="utf-8-sig") as f:
            return next((line.strip() for line in f if line.strip() and not line.lstrip().startswith("#")), "")
    except OSError:
        return ""


def inputs():
    """All input devices as (index, api, name), best API first."""
    import sounddevice as sd
    apis = [a["name"] for a in sd.query_hostapis()]
    found = [(i, apis[d["hostapi"]], d["name"]) for i, d in enumerate(sd.query_devices()) if d["max_input_channels"] > 0]
    return sorted((d for d in found if d[1] in APIS), key=lambda d: APIS.index(d[1]))


def plain(name):
    """Lower case, without the "13- " Windows puts in front of a re-plugged USB device."""
    return " ".join(re.sub(r"\b\d+- ", "", name.lower()).split())


def is_virtual(name):
    return any(word in name.lower() for word in VIRTUAL)


def matching(wanted, devices):
    """Devices whose name matches, the same mic first and the best API first (so full names beat cut-off ones)."""
    want = plain(wanted)
    hits = []
    for device in devices:
        name = plain(device[2])
        short, long = sorted((name, want), key=len)
        if name == want or (len(short) >= 25 and long.startswith(short)):  # MME and Unity may cut names off
            hits.append((0, device))
        elif want and (want in name or (len(name) >= 15 and name in want)):
            hits.append((1, device))
    return [d for _, d in sorted(hits, key=lambda h: (h[0], APIS.index(h[1][1])))]


def fallbacks(devices):
    """Real mics in order of preference, one entry per mic."""
    real = [d for d in devices if not is_virtual(d[2])]
    ranked = [d for word in PREFERRED for d in real if word in d[2].lower()] + real
    seen, result = [], []
    for d in ranked:
        key = plain(d[2])
        if not any(key.startswith(old) or old.startswith(key) for old in seen):
            seen.append(key)
            result.append(d)
    return result


def open_stream(device, callback):
    """A started-on-enter input stream delivering 16 kHz mono; callback gets 1-D float32 blocks of any rate."""
    import sounddevice as sd
    index, api, _ = device
    extra = sd.WasapiSettings(auto_convert=True) if api == "Windows WASAPI" else None
    try:
        return sd.InputStream(device=index, samplerate=16000, channels=1, dtype="float32", blocksize=480,
                              extra_settings=extra, callback=lambda data, *a: callback(data[:, 0].copy(), 16000))
    except Exception:
        rate = int(sd.query_devices(index)["default_samplerate"])
        return sd.InputStream(device=index, samplerate=rate, channels=1, dtype="float32", blocksize=rate * 30 // 1000,
                              callback=lambda data, *a: callback(data[:, 0].copy(), rate))


def level(device, seconds=0.8):
    """Median level in dBFS, or None if the device cannot be opened or delivers nothing."""
    blocks = []
    try:
        with open_stream(device, lambda x, rate: blocks.append(float(np.sqrt(np.mean(x ** 2))))):
            time.sleep(seconds)
    except Exception:
        return None
    return float(20 * np.log10(np.median(blocks) + 1e-9)) if blocks else None


def choose(wanted_override, game_name, log=print):
    """Returns (device, description of why) or (None, reason)."""
    devices = inputs()
    for wanted, why in ((wanted_override, "manual override"), (game_name, "game audio setting")):
        if not wanted:
            continue
        found = [d for d in devices if str(d[0]) == wanted] if wanted.isdigit() else matching(wanted, devices)
        for device in found:
            db = level(device)
            if db is None:
                continue
            if db < SILENT_DB:
                log(f"WARNING: {device[2]!r} ({why}) delivers no signal ({db:.0f} dBFS): muted, off or wrong mic?")
            return device, f"{why} {wanted!r}, level {db:.0f} dBFS"
        log(f"WARNING: no usable input matches {wanted!r} ({why}), trying the next choice")
    silent = None
    for device in fallbacks(devices):
        db = level(device)
        log(f"probe {device[2]!r}: " + ("cannot open" if db is None else f"{db:.0f} dBFS"))
        if db is not None and db >= SILENT_DB:
            return device, f"first real mic with signal, {db:.0f} dBFS"
        if db is not None and silent is None:
            silent = device
    if silent:
        return silent, "no real mic has signal; using the first one anyway"
    return None, "no real microphone found"
