"""Unpack the user's .unitypackage files into a scratch folder: FBX and textures ONLY, never run Unity.

    python tools/extract.py <scratch folder>

Downloads is only read. Each package is scanned with Defender first (without remediation, so nothing there
is ever touched). Material files are read in memory to note each material's texture and tint (mats.json).
"""
import glob
import json
import os
import re
import struct
import subprocess
import sys
import tarfile

DOWNLOADS = os.path.join(os.path.expanduser("~"), "Downloads")
PACKAGES = {"girl": "201-monika-v3-2.unitypackage", "natsuki": "5622-chibi-natsuki-2.unitypackage",
            "sayori": "5623-chibi-sayori-2.unitypackage", "yuri": "5624-chibi-yuri-2.unitypackage"}
KEEP = (".fbx", ".png", ".bmp", ".tga", ".jpg", ".jpeg")


def read_entries(tar):
    entries = {}
    for m in tar.getmembers():
        parts = [p for p in m.name.split("/") if p not in ("", ".")]
        if m.isfile() and len(parts) == 2 and ".." not in parts:
            entries.setdefault(parts[0], {})[parts[1]] = m
    real = {g: tar.extractfile(e["pathname"]).read().decode("utf-8", "replace").split("\n")[0].strip()
            for g, e in entries.items() if "pathname" in e}
    return entries, real


def material(data, real):
    if data.startswith(b"%YAML"):
        text = data.decode("utf-8", "replace")
        tex = re.search(r"- _MainTex:\s*\n\s*m_Texture: \{fileID: \d+(?:, guid: ([0-9a-f]+))?", text)
        col = re.search(r"- _Color: \{r: ([\d.e-]+), g: ([\d.e-]+), b: ([\d.e-]+),", text)
        return {"tex": real.get(tex.group(1)) if tex and tex.group(1) else None,
                "color": [float(x) for x in col.groups()] if col else None}
    # binary serialisation: the tint follows the property name; the FBX already names the textures
    at = data.find(b"_Color\x00")
    color = None
    if at >= 0:
        color = [round(v, 4) for v in struct.unpack_from("<3f", data, (at + 6 + 3) // 4 * 4)]
    return {"tex": None, "color": color}


def main():
    scratch = os.path.abspath(sys.argv[1])
    scanners = sorted(glob.glob(r"C:\ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe"))
    materials = {}
    for key, name in PACKAGES.items():
        path = os.path.join(DOWNLOADS, name)
        if scanners:
            r = subprocess.run([scanners[-1], "-Scan", "-ScanType", "3", "-File", path, "-DisableRemediation"],
                               capture_output=True, text=True, timeout=900)
            if r.returncode != 0:
                sys.exit(f"Defender did not pass {name} (exit {r.returncode}): stopping")
            print(key, "Defender: no threats")
        with tarfile.open(path, "r:gz") as tar:
            entries, real = read_entries(tar)
            materials[key] = {}
            count = 0
            for guid, e in entries.items():
                rel = real.get(guid, "")
                if "asset" not in e:
                    continue
                if rel.lower().endswith(".mat"):
                    materials[key][os.path.splitext(os.path.basename(rel))[0]] = material(tar.extractfile(e["asset"]).read(), real)
                if not rel.lower().endswith(KEEP):
                    continue
                safe = [re.sub(r'[<>:"|?*\\]', "_", p) for p in rel.split("/") if p not in ("", ".", "..")]
                target = os.path.join(scratch, "pkg", key, *safe)
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with open(target, "wb") as f:
                    f.write(tar.extractfile(e["asset"]).read())
                count += 1
            print(key, count, "files (FBX and textures)")
    with open(os.path.join(scratch, "mats.json"), "w", encoding="utf-8") as f:
        json.dump(materials, f, indent=1)


if __name__ == "__main__":
    main()
