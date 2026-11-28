#!/usr/bin/env python3
"""Build animpack/ into the .astrapack Astra's companion imports as this integration's game pack.

    py -I tools/make-animpack.py [out.astrapack]

The pack is animpack.toml alone: every row plays one of the engine's compiled-in game moves
(`builtin:nayu-anims/<file>`), so the archive carries no clip, and a row naming a file of its own is
refused (a bought clip must never ship as a loose file; animpack/LICENSES.md).

The archive is the content contract's `astra.animpack` bundle (AstraPlugins spec/content/ingest-v1.md,
golden testdata/content/archives/valid/animset-wave.astrapack; the engine writes the same shape,
astra-companion config/animpack/ops/archive/upload.rs `bundle_json`): animpack.toml, then
astrachar.json LAST, naming every other entry with its digest and size. tools/make-astra-gi.sh puts it
in the release under packs/; the launcher hands it to <companion user root>/inbox/packs/knlce.valheim/
(astra-gi.toml's `${astra_pack_inbox}` row) and the engine imports it from there.
"""
import hashlib
import json
import os
import re
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACK = os.path.join(ROOT, "animpack")
OWN = "knlce.valheim"
BUILTIN = "builtin:nayu-anims/"

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, f"{OWN}-actions.astrapack")
raw = open(os.path.join(PACK, "animpack.toml"), "rb").read()
manifest = raw.decode("utf-8")
for key, want in (("owner", f'"integration:{OWN}"'), ("uid", f'"{OWN}/actions"'), ("games", f'["{OWN}"]')):
    if not re.search(rf"^{key}\s*=\s*{re.escape(want)}", manifest, re.M):
        sys.exit(f"make-animpack: animpack.toml's {key} is not {want}")

# Every state of the pack holds her standing (a blow, a stance, a seat) except one that blends her
# gait over `speed`: each must be left the moment she moves, or she slides along with her legs still.
for name, body in re.findall(r'^\[states\.([a-z0-9_]+)\]\n(.*?)(?=^\[states\.|^\[\[any\]\]|\Z)', manifest, re.M | re.S):
    if 'param = "speed"' in body:
        continue
    if not re.search(r'when\s*=\s*\[[^]]*"speed > [0-9.]+"', body):
        sys.exit(f"make-animpack: state {name} has no way out when she moves (a 'speed > …' transition)")

files = re.findall(r'^file\s*=\s*"([^"]+)"', manifest, re.M)
if not files:
    sys.exit("make-animpack: animpack.toml names no clip")
own = sorted({f for f in files if not f.startswith(BUILTIN)})
if own:
    sys.exit(f"make-animpack: rows must play the engine's game moves ({BUILTIN}<file>), not files of "
             f"their own: {', '.join(own)}")
extra = [n for n in sorted(os.listdir(PACK)) if n not in ("animpack.toml", "LICENSES.md")]
if extra:
    sys.exit(f"make-animpack: animpack/ holds files the pack does not ship: {', '.join(extra)}")

bundle = {
    "accessories": [],
    "body": None,
    "builtins": {},
    "character": {"dir": "", "id": f"{OWN}-actions", "name": "Valheim: work, fight, rest"},
    "excluded": [],
    "files": {"animpack.toml": {"sha256": "sha256:" + hashlib.sha256(raw).hexdigest(), "size": len(raw)}},
    "format": "astra.animpack",
    "format_version": 1,
    "generator": "astra-valheim tools/make-animpack.py",
    "kind": "vrm",
    "needs": [],
    "packs": [],
    "schema": 5,
}

def entry(name):
    """A regular file's entry, the same on every host: Unix mode 0100644 (S_IFREG | 0644) and a fixed
    date. `writestr` with a bare name writes 0600 with no file type, which Astra's games catalogue
    reads as a link and refuses."""
    info = zipfile.ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
    info.create_system = 3
    info.external_attr = 0o100644 << 16
    info.compress_type = zipfile.ZIP_DEFLATED
    return info


tmp = out + ".part"
with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr(entry("animpack.toml"), raw)
    z.writestr(entry("astrachar.json"), json.dumps(bundle, indent=1, sort_keys=True) + "\n")
os.replace(tmp, out)
print(f"make-animpack: {out} ({os.path.getsize(out)} bytes, {len(set(files))} engine clips named)")
