"""Tests of the listener that stay silent: no microphone is opened and nothing is played.

  listener/.venv/Scripts/python.exe listener/test_listen.py

Uses its own ports, so it can run beside a game.
"""
import json, os, socket, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import listen
import mic

LISTEN = os.path.join(HERE, "listen.py")
VOICE = os.path.join(os.path.dirname(HERE), "assets", "voice")
PORT, CMD = 47699, 47698  # not the game's ports
failed = []


def check(name, ok, detail=""):
    print(f"{'PASS' if ok else 'FAIL'} {name} {detail}", flush=True)
    if not ok:
        failed.append(name)


def run(*args):
    return subprocess.run([sys.executable, LISTEN, "--port", str(PORT), *args], capture_output=True, timeout=90)


def main():
    sys.stdout.reconfigure(errors="replace")

    # 1. device names: truncated MME names and "13- " prefixes still match, best API first
    fake = [(1, "Windows WASAPI", "Microphone (13- Razer BlackShark V2 Pro)"),
            (2, "MME", "Microphone (13- Razer BlackShar"),
            (3, "Windows WASAPI", "Analogue 1 + 2 (Focusrite USB Audio)"),
            (4, "Windows WASAPI", "Microphone (Virtual Desktop Audio)")]
    check("match ignores the re-plug number",
          [d[0] for d in mic.matching("Microphone (Razer BlackShark V2 Pro)", fake)][:1] == [1])
    check("match accepts a truncated name", mic.matching("Analogue 1 + 2 (Focusrite USB A", fake)[0][0] == 3)
    check("unknown name matches nothing", mic.matching("No Such Mic 9000", fake) == [])
    check("fallback skips virtual, one entry per mic", [d[0] for d in mic.fallbacks(fake)] == [1, 3])

    # 2. the mod's mic message
    listen.listen_for_mic(CMD)
    out = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    out.sendto(b"not json", ("127.0.0.1", CMD))
    out.sendto(json.dumps({"event": "mic", "device": "Some Mic"}).encode(), ("127.0.0.1", CMD))
    end = time.time() + 5
    while listen.game_mic != "Some Mic" and time.time() < end:
        time.sleep(0.05)
    check("mic message arrives, junk is survived", listen.game_mic == "Some Mic", repr(listen.game_mic))

    # 3. audio file -> UDP speech (the mod's own clips stand in for a player)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("127.0.0.1", PORT))
    sock.settimeout(5)
    for clip, word in (("idle_sweet_01.ogg", "pretty"), ("jealous_02.ogg", "girls"), ("loot_give_02.ogg", "present")):
        before = int(time.time() * 1000)
        run("--wav", os.path.join(VOICE, clip))
        try:
            got = sock.recvfrom(65535)[0].decode("utf-8")
        except socket.timeout:
            got = ""
        stamp = int(got.split("\t")[0]) if "\t" in got else 0
        check(f"wav {clip}", word in got.lower() and before <= stamp <= before + 90000, repr(got))

    # 4. the game is gone
    gone = subprocess.Popen([sys.executable, "-c", "pass"])
    gone.wait()
    done = run("--wav", os.path.join(VOICE, "idle_sweet_01.ogg"), "--parent-pid", str(gone.pid))
    check("dead parent pid: exits", done.returncode == 0 and b"exiting" in done.stdout and b" sent " not in done.stdout,
          str(done.returncode))

    print("FAILED: " + ", ".join(failed) if failed else "ALL PASSED")
    sys.exit(bool(failed))


if __name__ == "__main__":
    main()
