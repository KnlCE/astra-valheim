"""Starts a looping animation of a .glb at another frame, in place: every channel's keys turn round by
that many frames (the loop is the same, only where it begins moves). Used when a loop's first frame is
the wrong moment to begin a one-shot from -- TreeChopping_Loop begins at the top of the swing, so with a
0.15 s fade in, the blow was blended away and what showed was the axe coming back up out of the tree.

    py -I tools/roll-clip.py <file.glb> <animation> <frames>

Every sampler of that animation must share one input (keyframe times) accessor, LINEAR, as the
Quaternius libraries are cut; anything else is refused rather than guessed.
"""
import json, struct, sys

path, name, frames = sys.argv[1], sys.argv[2], int(sys.argv[3])
data = bytearray(open(path, "rb").read())
json_len = struct.unpack_from("<I", data, 12)[0]
gltf = json.loads(data[20:20 + json_len])
bin_at = 20 + json_len + 8
anim = next(a for a in gltf["animations"] if a["name"] == name)
inputs = {s["input"] for s in anim["samplers"]}
if len(inputs) != 1 or any(s.get("interpolation", "LINEAR") != "LINEAR" for s in anim["samplers"]):
    sys.exit("refused: the samplers do not share one LINEAR timeline")
keys = gltf["accessors"][inputs.pop()]["count"]
width = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}
for out in sorted({s["output"] for s in anim["samplers"]}):
    acc = gltf["accessors"][out]
    if acc["componentType"] != 5126:
        sys.exit("refused: an output is not float32")
    if acc["count"] == 1:
        continue
    if acc["count"] != keys:
        sys.exit("refused: an output's key count differs from the timeline's")
    view = gltf["bufferViews"][acc["bufferView"]]
    start = bin_at + view.get("byteOffset", 0) + acc.get("byteOffset", 0)
    stride = 4 * width[acc["type"]]
    if view.get("byteStride", stride) != stride:
        sys.exit("refused: an interleaved output")
    rows = [bytes(data[start + i * stride:start + (i + 1) * stride]) for i in range(keys)]
    rows = rows[frames % keys:] + rows[:frames % keys]
    data[start:start + keys * stride] = b"".join(rows)
open(path, "wb").write(data)
print(f"{name}: {keys} keys, now starting at key {frames % keys}")
