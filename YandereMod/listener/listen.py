"""Yumi's ears: pick the microphone, turn speech into text, send it to the mod.

  .venv/Scripts/python.exe listen.py --port 47655 --parent-pid <game pid>

To the mod (127.0.0.1:<port>), one UDP datagram per utterance:  "<start_unix_ms>\\t<text>"
From the mod (127.0.0.1:<cmd-port>, JSON):  {"event":"mic","device":"<name>"}   the mic picked in the game's settings

Testing:  --wav file [...]   feed audio files through the segmenter and speech recognition instead of the mic
          --check            show the level of each real mic and which one would be used
Exits when the parent process dies. One instance per port. Logs to listener.log (not with --wav). Which mic: mic.py.
"""
import argparse, collections, json, logging, logging.handlers, os, queue, re, socket, sys, threading, time

os.environ["HF_HUB_OFFLINE"] = "1"  # never download behind the user's back: the models are in model/
os.environ["HF_HUB_DISABLE_TELEMETRY"] = "1"

import numpy as np

import mic

HERE = os.path.dirname(os.path.abspath(__file__))
PARAKEET_DIR = os.path.join(HERE, "model", "parakeet")
WHISPER_DIR = os.path.join(HERE, "model", "base.en")
THREADS = 4  # the CPU has 6 cores and the game needs some
SR = 16000
FRAME = 480  # 30 ms
log = logging.getLogger("listener")

game_mic = ""  # the mic picked in the game's settings, as last told by the mod


def setup_log(to_file):
    log.setLevel(logging.INFO)
    fmt = logging.Formatter("%(asctime)s %(levelname)s %(message)s")
    handlers = []
    if to_file:
        handlers.append(logging.handlers.RotatingFileHandler(os.path.join(HERE, "listener.log"), maxBytes=500_000,
                                                             backupCount=1, encoding="utf-8", delay=True))
    if sys.stdout is not None:  # None under pythonw
        sys.stdout.reconfigure(errors="replace")
        handlers.append(logging.StreamHandler(sys.stdout))
    for h in handlers:
        h.setFormatter(fmt)
        log.addHandler(h)


# ---------------------------------------------------------------- process lifetime (Windows)
_mutex = None


def single_instance(port):
    """Named mutex; waits a few seconds so a restarted game can take over from a listener that is closing."""
    global _mutex
    import ctypes
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.CreateMutexW.restype = wintypes.HANDLE
    k.CreateMutexW.argtypes = [ctypes.c_void_p, wintypes.BOOL, wintypes.LPCWSTR]
    k.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    _mutex = k.CreateMutexW(None, False, f"Local\\YandereModListener{port}")
    return k.WaitForSingleObject(_mutex, 4000) in (0, 0x80)  # acquired, or abandoned by a dead owner


def watch_parent(pid):
    import ctypes
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.OpenProcess.restype = wintypes.HANDLE
    k.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    k.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    handle = k.OpenProcess(0x00100000, False, pid)  # SYNCHRONIZE
    if not handle:
        log.info("parent %s is not running, exiting", pid)
        sys.exit(0)

    def wait():
        k.WaitForSingleObject(handle, 0xFFFFFFFF)
        log.info("parent %s exited, exiting", pid)
        logging.shutdown()
        os._exit(0)

    threading.Thread(target=wait, daemon=True).start()


def lower_priority():
    """Below normal: when the game and speech recognition want the same core, the game gets it."""
    import ctypes
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.GetCurrentProcess.restype = wintypes.HANDLE
    k.SetPriorityClass.argtypes = [wintypes.HANDLE, wintypes.DWORD]
    k.SetPriorityClass(k.GetCurrentProcess(), 0x4000)


# ---------------------------------------------------------------- segmentation
class Segmenter:
    """Energy gate with an adaptive noise floor. feed() 30 ms frames; returns (start_ms, audio) when a phrase ends."""
    MIN_RMS = 0.006       # about -44 dBFS; quieter than this is never speech
    START_FRAMES = 3      # 90 ms above the gate to open
    END_SILENCE = 0.6     # seconds of quiet that close a phrase
    MAX_SECONDS = 10.0
    MIN_SPEECH = 0.25

    def __init__(self):
        self.recent = collections.deque(maxlen=100)  # last 3 s of frame levels, for the noise floor
        self.pre = collections.deque(maxlen=10)      # 300 ms kept from before the gate opened
        self.reset()

    def reset(self):
        self.frames, self.loud_run, self.quiet, self.voiced, self.start_ms = None, 0, 0, 0, 0

    def feed(self, frame, t_ms):
        rms = float(np.sqrt(np.mean(frame ** 2)) + 1e-9)
        self.recent.append(rms)
        floor = float(np.percentile(self.recent, 15)) if len(self.recent) >= 10 else 0.002
        gate = max(self.MIN_RMS, min(floor * 3.5, 0.08))
        if self.frames is None:
            self.pre.append(frame)
            self.loud_run = self.loud_run + 1 if rms > gate else 0
            if self.loud_run >= self.START_FRAMES:
                self.frames = list(self.pre)
                self.voiced = self.loud_run
                self.start_ms = int(t_ms - (self.loud_run - 1) * 30)
                self.quiet = 0
            return None
        self.frames.append(frame)
        if rms > gate * 0.7:
            self.quiet = 0
            self.voiced += 1
        else:
            self.quiet += 1
        if self.quiet * 0.03 >= self.END_SILENCE or len(self.frames) * 0.03 >= self.MAX_SECONDS:
            return self.flush()
        return None

    def flush(self):
        out = None
        if self.frames is not None and self.voiced * 0.03 >= self.MIN_SPEECH:
            out = (self.start_ms, np.concatenate(self.frames))
        self.reset()
        self.pre.clear()
        return out


# ---------------------------------------------------------------- speech to text
def load_stt():
    """Parakeet; if it cannot load, whisper base.en. Returns (name, hear): hear(16 kHz mono float32) -> text."""
    try:
        import onnx_asr
        import onnxruntime
        options = onnxruntime.SessionOptions()
        options.intra_op_num_threads = THREADS
        options.inter_op_num_threads = 1
        options.add_session_config_entry("session.intra_op.allow_spinning", "0")  # no busy-waiting beside the game
        options.enable_cpu_mem_arena = False  # less memory held, a bit slower
        model = onnx_asr.load_model("nemo-parakeet-tdt-0.6b-v2", PARAKEET_DIR, quantization="int8",
                                    sess_options=options)
        name, transcribe = "parakeet", lambda audio: model.recognize(audio, sample_rate=SR)
    except Exception as error:
        log.info("parakeet unavailable (%s), using whisper base.en", error)
        from faster_whisper import WhisperModel
        whisper = WhisperModel(WHISPER_DIR, device="cpu", compute_type="int8", cpu_threads=THREADS,
                               local_files_only=True)

        def transcribe(audio):
            segments, _ = whisper.transcribe(audio, language="en", beam_size=3, condition_on_previous_text=False,
                                             without_timestamps=True, vad_filter=True)
            return " ".join(s.text.strip() for s in segments
                            if s.avg_logprob > -1.2 and s.compression_ratio < 2.4)

        name = "whisper"

    def hear(audio):
        text = " ".join(transcribe(audio).split())
        return "" if is_noise(text) else text

    return name, hear


def is_noise(text):
    """Nothing but hums and fillers."""
    return not re.sub(r"\b(mm+|hm+|uh+|um+|ah+|huh|mhm|oh)\b|[^a-z0-9]", "", text.lower())


# ---------------------------------------------------------------- speech -> mod
def handle(hear, send, phrase):
    start_ms, audio = phrase
    t = time.time()
    text = hear(audio)
    if text:
        send(f"{start_ms}\t{text}")
        log.info("sent %s %r (%.1f s audio, %.2f s to transcribe)", start_ms, text, len(audio) / SR, time.time() - t)
    else:
        log.info("ignored %.1f s of sound without speech", len(audio) / SR)


# ---------------------------------------------------------------- the game's mic setting
def receive(sock):
    global game_mic
    while True:
        try:
            request = json.loads(sock.recvfrom(65535)[0].decode("utf-8"))
            if request.get("event") != "mic":
                log.warning("unknown request %r", request)
                continue
            name = str(request.get("device") or "").strip()
            if name != game_mic:
                log.info("game mic setting: %r", name)
                game_mic = name
        except Exception:
            log.exception("bad request")


def listen_for_mic(cmd_port):
    try:
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        sock.bind(("127.0.0.1", cmd_port))
    except OSError as error:
        log.warning("cannot open UDP %d (%s): the game's mic setting will not arrive", cmd_port, error)
        return
    threading.Thread(target=receive, args=(sock,), daemon=True).start()


# ---------------------------------------------------------------- sources
def run_wav(paths, hear, send):
    from faster_whisper.audio import decode_audio
    for path in paths:
        audio = decode_audio(path, sampling_rate=SR)
        audio = np.concatenate([np.zeros(SR // 2, np.float32), audio, np.zeros(SR, np.float32)])
        seg, t0, sent = Segmenter(), time.time() * 1000, 0
        log.info("wav %s (%.2f s)", os.path.basename(path), len(audio) / SR - 1.5)
        for i in range(len(audio) // FRAME):
            phrase = seg.feed(audio[i * FRAME:(i + 1) * FRAME], t0 + i * 30)
            if phrase:
                handle(hear, send, phrase)
                sent += 1
        phrase = seg.flush()
        if phrase:
            handle(hear, send, phrase)
        elif not sent:
            log.info("no speech detected in %s", os.path.basename(path))


def run_mic(hear, send, device_arg=None):
    frames = queue.Queue(maxsize=2000)
    phrases = queue.Queue(maxsize=4)

    def recognise():
        while True:
            phrase = phrases.get()
            try:
                handle(hear, send, phrase)
            except Exception:
                log.exception("transcription failed")

    def on_audio(x, rate):
        if rate != SR:
            x = np.interp(np.arange(FRAME) * len(x) / FRAME, np.arange(len(x)), x).astype(np.float32)
        try:
            frames.put_nowait((time.time() * 1000 - 30, x))
        except queue.Full:
            pass

    threading.Thread(target=recognise, daemon=True).start()
    import sounddevice as sd
    while True:  # one pass per opened device
        wanted = (mic.override(device_arg), game_mic)
        try:
            device, why = mic.choose(*wanted, log=log.info)
            if device is None:
                log.info("%s (retry in 5 s)", why)
                time.sleep(5)
            else:
                while not frames.empty():
                    frames.get_nowait()
                seg = Segmenter()
                with mic.open_stream(device, on_audio) as stream:
                    log.info("listening on %r via %s (%s)", device[2], device[1], why)
                    # if the wanted mic was not there, look again now and then
                    retry_at = time.time() + 60 if any(wanted) and why.startswith(("first real", "no real")) else None
                    checked = time.time()
                    while stream.active:
                        try:
                            t_ms, x = frames.get(timeout=3)
                        except queue.Empty:
                            log.info("no audio from the device, reopening")
                            break
                        phrase = seg.feed(x, t_ms)
                        if phrase:
                            try:
                                phrases.put_nowait(phrase)
                            except queue.Full:
                                log.info("recogniser busy, dropped a phrase")
                        if time.time() - checked > 1:
                            checked = time.time()
                            if (mic.override(device_arg), game_mic) != wanted:
                                log.info("microphone setting changed, switching")
                                break
                            if retry_at and checked > retry_at and seg.frames is None:
                                break
        except Exception as error:
            log.info("microphone unavailable: %s (retry in 5 s)", error)
            time.sleep(5)
        sd._terminate()  # PortAudio only sees plugged and unplugged devices after a restart
        sd._initialize()


def check_mic(device_arg=None):
    for device in mic.fallbacks(mic.inputs()):
        db = mic.level(device, 1.0)
        log.info("real mic %r via %s: %s", device[2], device[1], "cannot open" if db is None else f"{db:.1f} dBFS")
    device, why = mic.choose(mic.override(device_arg), "", log=log.info)
    log.info("without a game setting it would use: %r (%s)", device and device[2], why)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=47655)
    ap.add_argument("--cmd-port", type=int, default=47656)
    ap.add_argument("--parent-pid", type=int)
    ap.add_argument("--wav", nargs="+")
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--device", help="input device name (part of it) or index; overrides the game's setting")
    args = ap.parse_args()
    setup_log(to_file=not args.wav)
    try:
        if args.check:
            return check_mic(args.device)
        if not args.wav and not single_instance(args.port):
            log.info("another listener is already running, exiting")
            return
        if args.parent_pid:
            watch_parent(args.parent_pid)
        lower_priority()
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

        def send(message):
            sock.sendto(message.encode("utf-8"), ("127.0.0.1", args.port))

        if not args.wav:
            listen_for_mic(args.cmd_port)  # first, so the game's mic name is known early
        t = time.time()
        name, hear = load_stt()
        hear(np.zeros(SR, np.float32))  # warm up
        log.info("started: pid %d, port %d, parent %s, %s ready in %.1f s",
                 os.getpid(), args.port, args.parent_pid, name, time.time() - t)
        if args.wav:
            run_wav(args.wav, hear, send)
        else:
            run_mic(hear, send, args.device)
    except KeyboardInterrupt:
        pass
    except Exception:
        log.exception("listener stopped")
        sys.exit(1)


if __name__ == "__main__":
    main()
