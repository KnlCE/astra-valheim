#!/usr/bin/env python3
"""Check this integration's Astra Link declaration against the spec, before anyone else does.

    python tools/check-link.py [path to an AstraPlugins checkout]   (default: ../AstraPlugins, or ASTRA_PLUGINS)

What it checks, with the spec's own schemas and validator (AstraPlugins spec/games/schemas,
tools/schemalite.py):
  - astra-gi.toml passes manifest.schema.json (event words, tool names, the required result schema…);
  - every schema [integration.link] names exists and passes the restricted data-schema profile, and the
    context, every tool's result and every event's data the AI profile too, every trigger's data the
    trigger profile (link-v1.md section 6);
  - the skill file is within 16 KiB, and there are at most 16 tools;
  - the creature kinds and factions Enemies.cs tells the AI are exactly the enums of
    astra/tools/enemies_nearby.result.json (a name added in one place only would be bad_result).
Exit 0 when everything passes, 1 otherwise.
"""
import json
import os
import re
import sys
import tomllib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PLUGINS = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.environ.get("ASTRA_PLUGINS", os.path.join(ROOT, "..", "AstraPlugins")))
SCHEMAS = os.path.join(PLUGINS, "spec", "games", "schemas")
if not os.path.isfile(os.path.join(PLUGINS, "tools", "schemalite.py")):
    sys.exit(f"check-link: no AstraPlugins checkout at {PLUGINS} (give its path, or set ASTRA_PLUGINS)")
sys.path.insert(0, os.path.join(PLUGINS, "tools"))
import schemalite  # noqa: E402  (the spec's own validator)

failures = []


def check(ok, what):
    print(("PASS " if ok else "FAIL ") + what)
    if not ok:
        failures.append(what)


def valid(doc, schema):
    try:
        schemalite.validate(doc, schema)
        return True, ""
    except schemalite.SchemaError as e:
        return False, str(e)


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


manifest_schema = load_json(os.path.join(SCHEMAS, "manifest.schema.json"))
data_profile = load_json(os.path.join(SCHEMAS, "link-v1-data-schema-profile.schema.json"))
ai_profile = load_json(os.path.join(SCHEMAS, "link-v1-ai-data-profile.schema.json"))
# A trigger's data names its properties as ids, each a {game_<key>} variable (link-v1.md section 6,
# "The trigger profile"); a spec from before it has no such file, and then the check is skipped.
trigger_path = os.path.join(SCHEMAS, "link-v1-trigger-data-profile.schema.json")
trigger_profile = load_json(trigger_path) if os.path.isfile(trigger_path) else None
# work_ended's data: a reason of the closed list and a progress count (link-v1.md section 6, "The
# work-ended profile"); a spec from before it has no such file, and then the check is skipped.
ended_path = os.path.join(SCHEMAS, "link-v1-work-ended-data-profile.schema.json")
ended_profile = load_json(ended_path) if os.path.isfile(ended_path) else None

with open(os.path.join(ROOT, "astra-gi.toml"), "rb") as f:
    manifest = tomllib.load(f)
ok, why = valid(manifest, manifest_schema)
check(ok, "astra-gi.toml passes manifest.schema.json" + (f": {why}" if why else ""))

link = manifest.get("integration", {}).get("link")
check(link is not None, "astra-gi.toml has [integration.link]")
link = link or {}

named = []  # (path, the stricter profile it must pass too or None, its name, what)
if "context" in link:
    named.append((link["context"], ai_profile, "the AI profile", "the context"))
for t in link.get("tools", []):
    named.append((t["params"], None, None, f"tool {t['name']}: params"))
    named.append((t["result"], ai_profile, "the AI profile", f"tool {t['name']}: result"))
for e in link.get("events", []):
    if "data" in e:
        named.append((e["data"], ai_profile, "the AI profile", f"event {e['name']}: data"))
        if e["name"] == "work_ended":
            named.append((e["data"], ended_profile, "the work-ended profile", f"event {e['name']}: data"))
for t in link.get("triggers", []):
    if "data" in t:
        named.append((t["data"], trigger_profile, "the trigger profile", f"trigger {t['name']}: data"))

for rel, stricter, stricter_name, what in named:
    if stricter_name == "the work-ended profile" and stricter is None:
        continue  # a stricter profile this spec does not have yet
    path = os.path.join(ROOT, rel)
    if not os.path.isfile(path):
        check(False, f"{what}: {rel} exists")
        continue
    doc = load_json(path)
    ok, why = valid(doc, data_profile)
    check(ok, f"{what}: {rel} passes the data-schema profile" + (f": {why}" if why else ""))
    if stricter is not None:
        ok, why = valid(doc, stricter)
        check(ok, f"{what}: {rel} passes {stricter_name}" + (f": {why}" if why else ""))

# The knowledge base (link-v1.md section 5, "Knowledge"; manifest.md section 2.6): Markdown files only,
# at most 256, each at most 256 KiB and 4 MiB in all, at most 4 folders deep, no link, a licence.
if "knowledge" in link:
    kroot = os.path.join(ROOT, link["knowledge"])
    check(os.path.isdir(kroot), f"the knowledge base {link['knowledge']} is a folder")
    check(bool(link.get("knowledge_licence")) and len(link.get("knowledge_licence", "")) <= 128,
          "the knowledge base declares its licence (knowledge_licence, at most 128 characters)")
    kfiles, ktotal, kbad = 0, 0, []
    for dirpath, dirnames, filenames in os.walk(kroot):
        depth = os.path.relpath(dirpath, kroot).count(os.sep) + (0 if dirpath == kroot else 1)
        if depth > 4:
            kbad.append(f"{os.path.relpath(dirpath, kroot)}: more than 4 folders deep")
        for d in dirnames:
            if os.path.islink(os.path.join(dirpath, d)):
                kbad.append(f"{d}: a link")
        for fn in filenames:
            fp = os.path.join(dirpath, fn)
            rel = os.path.relpath(fp, kroot)
            if os.path.islink(fp) or (hasattr(os.stat(fp), "st_nlink") and os.stat(fp).st_nlink > 1):
                kbad.append(f"{rel}: a link")
            if not fn.endswith(".md"):
                kbad.append(f"{rel}: not a .md file")
                continue
            size = os.path.getsize(fp)
            if size > 256 * 1024:
                kbad.append(f"{rel}: {size} bytes, over 256 KiB")
            try:
                open(fp, encoding="utf-8").read()
            except UnicodeDecodeError:
                kbad.append(f"{rel}: not UTF-8")
            kfiles += 1
            ktotal += size
    check(not kbad, "the knowledge base's files are Markdown, within their limits and no links" + (f": {'; '.join(kbad[:5])}" if kbad else ""))
    check(0 < kfiles <= 256 and ktotal <= 4 * 1024 * 1024,
          f"the knowledge base holds 1 to 256 files and at most 4 MiB ({kfiles} files, {ktotal} bytes)")

if "skill" in link:
    path = os.path.join(ROOT, link["skill"])
    check(os.path.isfile(path) and os.path.getsize(path) <= 16 * 1024, f"the skill {link['skill']} exists and is within 16 KiB")
# manifest.md section 2.6: 16 tools, 24 with a danger = "game" tool.
tool_cap = 24 if any(t.get("danger") == "game" for t in link.get("tools", [])) else 16
check(len(link.get("tools", [])) <= tool_cap, f"at most {tool_cap} tools")
for t in link.get("tools", []):
    # Astra prefixes "[From <name>, a game integration] " and caps the whole at 200 characters.
    room = 200 - len(f"[From {manifest['integration']['name']}, a game integration] ")
    check(len(t.get("description", "")) <= room, f"tool {t['name']}: its description fits beside Astra's prefix (<= {room} characters)")

src = open(os.path.join(ROOT, "Enemies.cs"), encoding="utf-8").read()


def cs_array(name):
    m = re.search(r"public static readonly string\[\] " + name + r" =\s*\{(.*?)\};", src, re.S)
    return re.findall(r'"([a-z0-9_]+)"', m.group(1)) if m else None


result = load_json(os.path.join(ROOT, "astra", "tools", "enemies_nearby.result.json"))["properties"]
check(cs_array("Kinds") == result["nearest"]["enum"], "Enemies.Kinds is enemies_nearby's nearest enum")
check(cs_array("Factions") == result["nearest_faction"]["enum"], "Enemies.Factions is enemies_nearby's nearest_faction enum")

# link-v1.md §5 "Actions in the game": a GI with a game tool declares a low stops tool.
tools_decl = link.get("tools", [])
if any(t.get("danger") == "game" for t in tools_decl):
    check(any(t.get("stops") is True for t in tools_decl), "a game tool is there, so is a stops = true tool (game-without-stop)")
check(all(t.get("danger") == "low" for t in tools_decl if t.get("stops") is True), "every stops tool is low (stops-not-low)")

# The items her AI may name are Items.cs's ids, in every tool that names one.
items_src = open(os.path.join(ROOT, "Items.cs"), encoding="utf-8").read()
item_ids = re.findall(r'new Item\("([a-z_]+)", "', items_src)
for tool in ("give", "take", "bag_contents"):
    params = load_json(os.path.join(ROOT, "astra", "tools", tool + ".json"))
    check(params["properties"]["item"]["enum"] == item_ids, f"Items.cs's ids are {tool}'s item enum")
gather_ids = re.findall(r'new Item\("([a-z_]+)", "[A-Za-z]+", Kind\.[A-Za-z]+, gather: true\)', items_src)
gather_params = load_json(os.path.join(ROOT, "astra", "tools", "gather.json"))
check(gather_params["properties"]["resource"]["enum"] == gather_ids, "Items.cs's gatherable ids are gather's resource enum")
work_src = open(os.path.join(ROOT, "Work.cs"), encoding="utf-8").read()
ends = re.search(r'public enum End \{ ([a-z_, ]+) \}', work_src).group(1).split(", ")
# An end the game says by another word (ValheimLink.Wire: the spec's closed list) is not on the wire.
link_src_ends = open(os.path.join(ROOT, "ValheimLink.cs"), encoding="utf-8").read()
internal = set(re.findall(r'why == Work\.End\.([a-z_]+) \? "', link_src_ends))
ends = [e for e in ends if e not in internal]
bag_result = load_json(os.path.join(ROOT, "astra", "tools", "bag_contents.result.json"))
check(bag_result["properties"]["work_ended"]["enum"] == ends, "Work.End is bag_contents' work_ended enum")
sources_src = open(os.path.join(ROOT, "Sources.cs"), encoding="utf-8").read()
words = re.findall(r'"([a-z_]+)"', re.search(r'public static readonly string\[\] Words = \{([^}]+)\}', sources_src).group(1))
gather_result = load_json(os.path.join(ROOT, "astra", "tools", "gather.result.json"))
check(gather_result["properties"]["source"]["enum"] == words, "Sources.Words is gather's source enum")
ended_data = load_json(os.path.join(ROOT, "astra", "events", "work_ended.json"))
check(ended_data["properties"]["reason"]["enum"] == [e for e in ends if e != "none"], "Work.End (but none) is work_ended's reason enum")
fight_result = load_json(os.path.join(ROOT, "astra", "tools", "fight.result.json"))
check(cs_array("Kinds") == fight_result["properties"]["target"]["enum"], "Enemies.Kinds is fight's target enum")


# Every name ValheimLink.cs can hand the AI is in the enum it goes under (else the daemon answers
# bad_result): the strings each mapping method returns, and the bosses' goal names.
link_src = open(os.path.join(ROOT, "ValheimLink.cs"), encoding="utf-8").read()


def returns(method):
    m = re.search(r"static string " + method + r"\(.*?\n        \}\n", link_src, re.S)
    return set(re.findall(r'return "([a-z0-9_]+)"', m.group(0))) if m else None


context = load_json(os.path.join(ROOT, "astra", "context.json"))["properties"]
for method, prop in (("Biome", "biome"), ("TimeOfDay", "time_of_day"), ("Weather", "weather"), ("Place", "place")):
    got = returns(method)
    check(got is not None and got <= set(context[prop]["enum"]), f"ValheimLink.{method} returns only context.{prop}'s names")
goals = set(re.findall(r'\("defeated_[a-z]+", "([a-z0-9_]+)"\)', link_src))
goal_enum = set(load_json(os.path.join(ROOT, "astra", "events", "goal_reached.json"))["properties"]["goal"]["enum"])
check(bool(goals) and goals <= goal_enum, "ValheimLink.Bosses' goals are goal_reached's names")

print(f"\n{len(failures)} failed" if failures else "\nall passed")
sys.exit(1 if failures else 0)
