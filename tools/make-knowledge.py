#!/usr/bin/env python3
"""Build astra/knowledge/, her game agent's knowledge base (Astra Link v1 §5 "Knowledge"), out of
Valheim's own data.

    py -I tools/make-knowledge.py <astra-valheim-game-data.json>

The data file is what the plugin writes when BepInEx/config/astra-valheim.dump exists (GameData.cs):
items, recipes, build pieces, creatures and what they drop, what spawns where, with every name in
the game's language and in English. Every number here is the game's own; the words are ours (CC0),
never the game's descriptions. A few facts the data cannot give (which offering wakes which boss)
are written in BOSS_OFFERINGS below.

Each entity is one `##` section, short, its English and Russian names in the heading, so that the
game agent's local search (BM25, at most 4 passages of 2 KiB in all per call) finds it in either
language and gets it whole.
"""
import json
import os
import re
import sys
from collections import defaultdict

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "astra", "knowledge")

if len(sys.argv) != 2:
    sys.exit(__doc__)
D = json.load(open(sys.argv[1], encoding="utf-8"))
TOK = D["tokens"]
GAME = D.get("game", "?")

# ---------------------------------------------------------------------------------------------- names

BIOMES = ["Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Ocean", "Mistlands", "AshLands", "DeepNorth"]
BIOME_TOKEN = {"BlackForest": "$biome_blackforest", "Swamp": "$biome_swamp", "Mountain": "$biome_mountain",
               "Plains": "$biome_plains", "Mistlands": "$biome_mistlands", "AshLands": "$biome_ashlands",
               "DeepNorth": "$biome_deepnorth"}
BIOME_FALLBACK = {"Meadows": ("Meadows", "Луга"), "Ocean": ("Ocean", "Океан")}


def tok(t):
    """(english, here) for a $token, or None when the game has no text for it."""
    if not t or not isinstance(t, str):
        return None
    if not t.startswith("$"):
        return (t, t)
    v = TOK.get(t) or {}
    en, here = v.get("en"), v.get("here")
    if not en or en.startswith("[") or not here or here.startswith("["):
        return None
    return (en.strip(), here.strip())


def both(pair):
    en, here = pair
    return en if en == here else f"{en} ({here})"


def biome_name(b):
    if b in BIOME_FALLBACK:
        return BIOME_FALLBACK[b]
    return tok(BIOME_TOKEN.get(b)) or (b, b)


def biomes_of(field):
    return [b.strip() for b in (field or "").split(",") if b.strip() in BIOMES]


ITEMS = {i["prefab"]: i["shared"] for i in D["items"]}
PREFABS = {p["prefab"]: p["parts"] for p in D["prefabs"]}
PIECES = {p["prefab"]: p["parts"] for p in D["pieces"]}
RECIPES = [r for r in D["recipes"] if r.get("m_enabled") and r.get("m_item") in ITEMS]


def item_name(prefab):
    s = ITEMS.get(prefab)
    return tok(s.get("m_name")) if s else None


def piece_name(prefab):
    for table in (PIECES, PREFABS):
        p = table.get(prefab)
        if not p:
            continue
        for part in ("Piece", "CraftingStation", "Smelter", "Fermenter", "CookingStation"):
            n = tok((p.get(part) or {}).get("m_name"))
            if n:
                return n
    return None


def creature_name(prefab):
    c = (PREFABS.get(prefab) or {}).get("Character")
    return tok(c.get("m_name")) if c else None


def source_name(prefab):
    p = PREFABS.get(prefab) or {}
    for part in ("MineRock5", "MineRock", "Pickable", "Destructible"):
        n = tok((p.get(part) or {}).get("m_name"))
        if n:
            return n
    return None


def any_name(prefab):
    return item_name(prefab) or piece_name(prefab) or creature_name(prefab) or source_name(prefab)


def pretty(prefab):
    """A readable name for a thing the game never names (a tree, a rock): Oak1 is an oak."""
    n = re.sub(r"^Pickable_", "", prefab)
    n = re.sub(r"_log_half$", " log (half)", n, flags=re.I)
    n = re.sub(r"_log$", " log", n, flags=re.I)
    n = re.sub(r"_small(\d*)$", " (small)", n, flags=re.I)
    n = re.sub(r"(_frac|_destructible)$", "", n, flags=re.I)
    n = re.sub(r"[_\d]+", " ", n).strip()
    n = re.sub(r"(?<=[a-z])(?=[A-Z])", " ", n)
    return n[:1].upper() + n[1:].lower() if n else prefab


def label(prefab):
    n = any_name(prefab)
    return both(n) if n else pretty(prefab)


def heading(prefab):
    n = any_name(prefab)
    return f"{n[0]} / {n[1]}" if n and n[0] != n[1] else (n[0] if n else prefab)


def amounts(reqs, key="m_amount"):
    parts = []
    for r in reqs or []:
        if r.get("m_upgraderResource"):
            continue  # an item that upgrades it (a battle idol), not part of what it costs
        n = r.get(key) or 0
        if n and item_name(r.get("m_resItem")):
            parts.append(f"{n} {label(r['m_resItem'])}")
    return ", ".join(parts)


# ---------------------------------------------------------------------------------------------- facts

BOSS_OFFERINGS = {  # boss prefab: (offering item prefab, how many). Not in the data: the altars live in places.
    "Eikthyr": ("TrophyDeer", 2), "gd_king": ("AncientSeed", 3), "Bonemass": ("WitheredBone", 10),
    "Dragon": ("DragonEgg", 3), "GoblinKing": ("GoblinTotem", 5), "Fader": ("Bell", 3),
}
for p, parts in PREFABS.items():  # what the data does give: an altar with its boss and offering
    ob = parts.get("OfferingBowl")
    if ob and ob.get("m_bossPrefab") and ob.get("m_bossItem"):
        boss = ob["m_bossPrefab"]
        BOSS_OFFERINGS[boss if boss in PREFABS else boss] = (ob["m_bossItem"], ob.get("m_bossItems") or 1)
# Items no normal world gives (checked on Valheim 1.0.21's data): Iron Ore's only sources are
# `MineRock_Iron` "Iron vein" (an untranslated name, placed by no vegetation row or location),
# `Pickable_BogIronOre` (its Swamp vegetation row is switched off) and `Pickable_Meteorite` (placed
# by no row). "Iron is made from Iron Ore" first sent her after an ore nobody finds.
UNUSED_ITEMS = {"IronOre"}
ITEM_NOTES = {  # general knowledge of the game, where the data would mislead
    "MeadFrostResist": ["Protects from the cold / защищает от холода: no Freezing (замерзание) in the Mountains (Горы) "
                        "or in a cold night; drink it before going up."],
    "Iron": ["Iron Ore (Железная руда) is not found in a normal world / железная руда в обычном мире не встречается: "
             "iron is smelted from Scrap Iron (Металлолом), dug out of Muddy Scrap Piles (Куча грязного лома) "
             "in the Sunken Crypts of the Swamp (Болото)."],
}

# What each tameable animal eats (general knowledge of the game: the data has no MonsterAI food list).
# "Can be tamed" alone left her answer to "how to tame a wolf" with no way to do it (stand 15).
TAME_FOOD = {
    "Boar": ["Raspberry", "Blueberries", "Mushroom", "Carrot", "Turnip"],
    "Wolf": ["RawMeat", "DeerMeat", "NeckTail", "LoxMeat"],
    "Lox": ["Cloudberry", "Barley", "Flax"],
}
TAME_NOTES = {
    "Wolf": ["Tame an adult wolf: trap it (a pit or a pen) so it cannot reach you, and throw it raw meat; "
             "it must stay calm. Cubs of tamed wolves are born tame / приручают взрослого волка в загоне."],
}


BOSS_NOTES = {  # what a boss's drop is for, where no recipe says it (general knowledge of the game)
    "gd_king": ["The Swamp Key opens the Sunken Crypts of the Swamp, where iron (as scrap) is found."],
    "Bonemass": ["The Wishbone, worn, points the way to silver ore buried in the Mountains and to hidden treasure."],
}
BOSS_PLACE = {"Eikthyr": "Eikthyrnir", "gd_king": "GDKing", "Bonemass": "Bonemass", "Dragon": "Dragonqueen",
              "GoblinKing": "GoblinKing", "SeekerQueen": "Mistlands_DvergrBossEntrance1", "Fader": "FaderLocation",
              "FrozenKing": "DN_Bossroom"}
PLACE_BIOME = {l["m_prefabName"]: biomes_of(l.get("m_biome")) for l in D["locations"] if l.get("m_prefabName")}

BOSSES = []  # (order, prefab, character) of the bosses a player fights, in the game's order
for p, parts in PREFABS.items():
    c = parts.get("Character")
    if c and c.get("m_boss") and (c.get("m_bossOrder") or 0) > 0 and tok(c.get("m_name")):
        BOSSES.append((c["m_bossOrder"], p, c))
BOSSES.sort()
KEY_BOSS = {c.get("m_defeatSetGlobalKey"): p for _, p, c in BOSSES if c.get("m_defeatSetGlobalKey")}
# The Queen's and Kall's other phases set their keys too.
for p, parts in PREFABS.items():
    c = parts.get("Character")
    if c and c.get("m_boss") and c.get("m_defeatSetGlobalKey") and c["m_defeatSetGlobalKey"] not in KEY_BOSS:
        for _, bp, bc in BOSSES:
            if bc.get("m_name") == c.get("m_name"):
                KEY_BOSS[c["m_defeatSetGlobalKey"]] = bp

def turns_into(prefab):
    p = PREFABS.get(prefab) or {}
    for part, field in (("TreeBase", "m_logPrefab"), ("TreeLog", "m_subLogPrefab"), ("Destructible", "m_spawnWhenDestroyed")):
        if p.get(part, {}).get(field):
            return p[part][field]
    return None


# Where each prefab grows or stands (vegetation), and where each creature spawns.
VEG_BIOMES = defaultdict(set)
for v in D["vegetation"]:
    if v.get("m_enable") and v.get("m_prefab"):
        VEG_BIOMES[v["m_prefab"]].update(biomes_of(v.get("m_biome")))
SPAWNS = defaultdict(list)  # creature prefab: [spawn rows]
for s in D["spawns"]:
    sp = s["spawn"]
    if sp.get("m_enabled") and sp.get("m_prefab") and creature_name(sp["m_prefab"]):
        SPAWNS[sp["m_prefab"]].append(sp)


def creature_biomes(prefab):
    """Where it lives from the start: the spawn rows no boss kill or world key gates. A row that
    one gates ("Seeker defeated queen other biomes") is where it comes LATER ([`later_biomes`]):
    counted as home, it put the Mistlands' Seekers in the Meadows and their meat at the start of
    the game (stand 14)."""
    rows = [sp for sp in SPAWNS.get(prefab, []) if not sp.get("m_devDisabled")]
    home = [sp for sp in rows if not sp.get("m_requiredGlobalKey")] or rows
    out = set()
    for sp in home:
        out.update(biomes_of(sp.get("m_biome")))
    return out


def later_biomes(prefab):
    """Where it comes only once a boss is down or a world key is set, beyond its home."""
    out = set()
    for sp in SPAWNS.get(prefab, []):
        if sp.get("m_requiredGlobalKey") and not sp.get("m_devDisabled"):
            out.update(biomes_of(sp.get("m_biome")))
    return out - creature_biomes(prefab)


def drops_of(prefab):
    """The drop table (item, share) of a source prefab, and how to work it."""
    p = PREFABS.get(prefab) or {}
    table, tool, tier = None, None, 0
    for part, field in (("MineRock5", "m_dropItems"), ("MineRock", "m_dropItems"), ("TreeBase", "m_dropWhenDestroyed"),
                        ("TreeLog", "m_dropWhenDestroyed"), ("DropOnDestroyed", "m_dropWhenDestroyed")):
        if part in p and p[part].get(field):
            table = p[part][field]
            break
    for part in ("MineRock5", "MineRock", "TreeBase", "TreeLog", "Destructible"):
        if part not in p:
            continue
        mods = p[part].get("m_damages") or p[part].get("m_damageModifiers") or {}
        tier = p[part].get("m_minToolTier") or 0
        hurts = lambda k: mods.get(k) not in ("Immune", "Ignore", None)
        if part in ("TreeBase", "TreeLog") or (part == "Destructible" and p[part].get("m_destructibleType") == "Tree"):
            tool = "axe" if hurts("m_chop") else None
        elif part in ("MineRock5", "MineRock"):
            tool = "pickaxe" if hurts("m_pickaxe") else None
        else:
            # a bush or a stump gives in to an axe; a rock only to a pickaxe
            tool = "axe" if hurts("m_chop") else "pickaxe" if hurts("m_pickaxe") else None
        break
    return table, tool, tier


for _ in range(4):  # a tree into its log into its halves; a deposit into its broken self
    for prefab in list(PREFABS):
        nxt = turns_into(prefab)
        if nxt and VEG_BIOMES.get(prefab):
            VEG_BIOMES[nxt].update(VEG_BIOMES[prefab])

# What gives each item: sources (mined/chopped/picked), creatures, recipes, conversions.
GIVEN_BY = defaultdict(lambda: {"sources": {}, "creatures": [], "made": [], "converted": []})


def add_source(item, prefab, how, tier, biomes):
    GIVEN_BY[item]["sources"].setdefault(prefab, (how, tier, set()))[2].update(biomes)


def weakest_tool(how, tier):
    """The first tool a player crafts that works `tier`: "tier 2" alone made her guess the bronze
    pickaxe for silver (stand 13), where the game wants the iron one."""
    skill = {"pickaxe": "Pickaxes", "axe": "Axes"}[how]
    fits = [(s.get("m_toolTier") or 0, p) for p, s in ITEMS.items()
            if s.get("m_skillType") == skill and item_name(p) and (s.get("m_toolTier") or 0) >= tier
            and any(r["m_item"] == p for r in RECIPES)
            and (s.get("m_damages") or {}).get("m_pickaxe" if how == "pickaxe" else "m_chop")]
    return label(min(fits)[1]) if fits else None


def tool_note(how, tier):
    if not tier:
        return ""
    tool = weakest_tool(how, tier)
    return f" with a tool of tier {tier}+" + (f" ({tool} or better / или лучше)" if tool else "")


def met_in_world(prefab, biomes):
    """A source a player meets: one the game names, or one that grows or stands in a known biome.
    The rest are props of build kits and dungeons, test rocks and unfinished content
    (`Rock_destructible_test`, `MountainKit_wood_gate`, `Morkhalla_*`): naming them made the base
    answer "iron is chopped from a wood gate". A name counts only when the game translates it: an
    untranslated one (`MineRock_Iron` "Iron vein", placed by no biome or location) is unused content."""
    if biomes:
        return True
    name = any_name(prefab)
    return bool(name) and name[0] != name[1]


for prefab, parts in PREFABS.items():
    biomes = set(VEG_BIOMES.get(prefab, set()))
    if "Pickable" in parts and parts["Pickable"].get("m_itemPrefab"):
        add_source(parts["Pickable"]["m_itemPrefab"], prefab, "picked", 0, biomes)
    table, tool, tier = drops_of(prefab)
    if table and tool and "Pickable" not in parts:
        for dd in table.get("m_drops") or []:
            if dd.get("m_item") in ITEMS:
                add_source(dd["m_item"], prefab, tool, tier, biomes)
        # what it turns into keeps the biomes of what it came from
        nxt, depth = turns_into(prefab), 0
        while nxt and depth < 3:
            VEG_BIOMES[nxt].update(biomes)
            nxt, depth = turns_into(nxt), depth + 1
# a second pass, now that logs and broken rocks know their biomes
for prefab, parts in PREFABS.items():
    table, tool, tier = drops_of(prefab)
    if table and tool and "Pickable" not in parts:
        for dd in table.get("m_drops") or []:
            if dd.get("m_item") in ITEMS:
                add_source(dd["m_item"], prefab, tool, tier, VEG_BIOMES.get(prefab, set()))
    for dd in (parts.get("CharacterDrop") or {}).get("m_drops") or []:
        if dd.get("m_prefab") in ITEMS and creature_name(prefab):
            GIVEN_BY[dd["m_prefab"]]["creatures"].append((prefab, dd.get("m_chance") or 0, dd.get("m_amountMin"), dd.get("m_amountMax")))
for r in RECIPES:
    GIVEN_BY[r["m_item"]]["made"].append(r)
CONVERSIONS = []  # (station prefab, part, from, to, extra)
for table in (PIECES, PREFABS):
    for prefab, parts in table.items():
        for part in ("Smelter", "Fermenter", "CookingStation"):
            for c in (parts.get(part) or {}).get("m_conversion") or []:
                if c.get("m_from") in ITEMS and c.get("m_to") in ITEMS and piece_name(prefab):
                    row = (prefab, part, c["m_from"], c["m_to"], c)
                    if row[:4] not in [x[:4] for x in CONVERSIONS]:
                        CONVERSIONS.append(row)
for st, part, frm, to, c in CONVERSIONS:
    GIVEN_BY[to]["converted"].append((st, frm))

USED_IN = defaultdict(set)  # item: recipes and pieces that need it
for r in RECIPES:
    for q in r.get("m_resources") or []:
        if q.get("m_resItem"):
            USED_IN[q["m_resItem"]].add(r["m_item"])
for prefab, parts in PIECES.items():
    for q in (parts.get("Piece") or {}).get("m_resources") or []:
        if q.get("m_resItem") and piece_name(prefab):
            USED_IN[q["m_resItem"]].add(prefab)

# ---------------------------------------------------------------------------------------------- writing

files = {}


PASSAGE_BYTES = 1024  # the daemon's passage, its label included (knowledge.rs PASSAGE_BYTES)
LABEL_SLACK = 24  # " (continued N)" and the label's separators


def write(name, title, intro, sections):
    body = [f"# {title}", "", intro, ""]
    for h, lines in sections:
        lines = list(dict.fromkeys(l for l in lines if l))
        # The daemon cuts a passage over 1024 bytes (label "<file> › <title> › <heading>" included)
        # at its words: a 1.5 KiB section came back as a tail with no beginning. Each section fits
        # one passage whole; a longer one goes on under the same heading, so each part stands alone.
        label = f"{name[:-3]} › {title} › {h}"
        room = PASSAGE_BYTES - len(label.encode("utf-8")) - LABEL_SLACK
        part, size, n = [], 0, 1
        for l in lines:
            if part and size + len(l.encode("utf-8")) > room:
                body += [f"## {h}" + (f" (continued {n})" if n > 1 else ""), ""] + part + [""]
                part, size, n = [], 0, n + 1
            part.append(l)
            size += len(l.encode("utf-8")) + 1
        body += [f"## {h}" + (f" (continued {n})" if n > 1 else ""), ""] + part + [""]
    files[name] = "\n".join(body).rstrip() + "\n"


def mins(seconds):
    return f"{round(seconds / 60)} min" if seconds >= 60 else f"{seconds:g} s"


def biome_list(bs):
    return ", ".join(both(biome_name(b)) for b in BIOMES if b in bs)


# progression and bosses
sections = []
def family(prefab):
    return re.sub(r"_p\d+$", "", prefab)


for order, prefab, c in BOSSES:
    place = BOSS_PLACE.get(family(prefab))
    bs = PLACE_BIOME.get(place, [])
    lines = [f"Boss {order} of {len(BOSSES)} / босс {order} из {len(BOSSES)}. Biome: {biome_list(bs) or 'unknown'}. Health {c.get('m_health'):g}."]
    # Each boss names its neighbours: asked "which boss comes after Eikthyr" she answered Bonemass
    # (stand 13), with only "Boss 1 of 8" to go by.
    nxt = [b for b in BOSSES if b[0] == order + 1]
    prv = [b for b in BOSSES if b[0] == order - 1]
    if prv:
        lines.append(f"Previous boss / предыдущий босс: {heading(prv[0][1])}.")
    if nxt:
        # Its biome and offering on the same line: asked "after Eikthyr" she named The Elder but
        # gave it Eikthyr's Meadows and deer trophies, the only ones in the passage (stand 14).
        n_bs = PLACE_BIOME.get(BOSS_PLACE.get(family(nxt[0][1])), [])
        n_off = BOSS_OFFERINGS.get(nxt[0][1]) or BOSS_OFFERINGS.get(family(nxt[0][1]))
        lines.append(f"Next boss / следующий босс: {heading(nxt[0][1])}"
                     + (f", in the {biome_list(n_bs)}" if n_bs else "")
                     + (f", summoned with {n_off[1]} {label(n_off[0])}" if n_off and item_name(n_off[0]) else "") + ".")
    else:
        lines.append("The last boss / последний босс.")
    off = BOSS_OFFERINGS.get(prefab) or BOSS_OFFERINGS.get(family(prefab))
    if off and item_name(off[0]):
        lines.append(f"Summoned (призвать, вызвать) at its altar with {off[1]} {label(off[0])}.")
    elif prefab == "SeekerQueen":
        lines.append(f"No altar: she waits inside the Infested Citadel, whose door opens with a {label('DvergrKey')}.")
    drops = (PREFABS[prefab].get("CharacterDrop") or {}).get("m_drops") or []
    # a boss of several phases drops at its last one
    for p2, parts2 in PREFABS.items():
        c2 = parts2.get("Character") or {}
        if p2 != prefab and c2.get("m_boss") and c2.get("m_name") == c.get("m_name"):
            drops = drops + ((parts2.get("CharacterDrop") or {}).get("m_drops") or [])
    got = [f"{d.get('m_amountMax') or 1} {label(d['m_prefab'])}" for d in drops if item_name(d.get("m_prefab")) and (d.get("m_chance") or 0) >= 1]
    if got:
        lines.append("Drops: " + ", ".join(dict.fromkeys(got)) + ".")
        for d in drops:
            it = d.get("m_prefab")
            if it and not it.startswith("Trophy") and USED_IN.get(it):
                lines.append(f"{label(it)} is needed for: " + ", ".join(sorted(label(x) for x in USED_IN[it])[:8]) + ".")
    for note in BOSS_NOTES.get(family(prefab), []):
        lines.append(note)
    keys = {k for k, bp in KEY_BOSS.items() if bp == prefab}
    after = defaultdict(set)
    for p, rows in SPAWNS.items():
        for sp in rows:
            if sp.get("m_requiredGlobalKey") in keys:
                for b in biomes_of(sp.get("m_biome")):
                    after[b].add(label(p))
    if after:
        where = defaultdict(list)  # the same creatures in several biomes are said once
        for b in BIOMES:
            if b in after:
                where[tuple(sorted(after[b]))].append(biome_name(b)[0])
        lines.append("Once it is defeated, new creatures spawn: " + "; ".join(
            f"{', '.join(cs)} (in {', '.join(bs)})" for cs, bs in where.items()) + ".")
    sections.append((heading(prefab), lines))
write("bosses.md", "Valheim bosses / Боссы Valheim",
      f"The bosses of Valheim {GAME} in the order the game expects them, each with where it lives, how it is summoned, what it drops and what that is for.",
      sections)

order_lines = []
for order, prefab, c in BOSSES:
    bs = PLACE_BIOME.get(BOSS_PLACE.get(family(prefab)), [])
    order_lines.append(f"{order}. {biome_list(bs)}: {label(prefab)}")
write("progression.md", "Progression: biomes and bosses / Прохождение: биомы и боссы",
      "Valheim is played biome by biome, each a little harder; the boss of a biome opens the next step (a tool tier, a key, a material).",
      [("Biomes in order / Биомы по порядку", order_lines),
       ("Tool tiers / Уровни инструментов",
        ["A pickaxe or an axe has a tier; a deposit, a rock or a tree needs a tier at least its own (see tools.md).",
         "Better pickaxes come from each boss's materials in turn: antler from Eikthyr, then bronze, iron, black metal."])])

# biomes
for b in BIOMES:
    en_ru = biome_name(b)
    lines_c, lines_r, lines_p, lines_b = [], [], [], []
    for p in sorted(SPAWNS, key=lambda p: label(p)):
        if b not in creature_biomes(p):
            continue
        c = PREFABS[p]["Character"]
        rows = [sp for sp in SPAWNS[p] if b in biomes_of(sp.get("m_biome"))]
        night = all(sp.get("m_spawnAtNight") and not sp.get("m_spawnAtDay") for sp in rows)
        keys = {sp.get("m_requiredGlobalKey") for sp in rows if sp.get("m_requiredGlobalKey")}
        note = []
        if night:
            note.append("at night")
        for k in keys:
            if k in KEY_BOSS:
                note.append(f"after {label(KEY_BOSS[k])} is defeated")
        lines_c.append(f"- {label(p)}: health {c.get('m_health'):g}" + (f" ({', '.join(note)})" if note else ""))
    seen = set()
    for item, g in sorted(GIVEN_BY.items(), key=lambda kv: label(kv[0])):
        for src, (how, tier, bs) in g["sources"].items():
            if b in bs and (item, how) not in seen and item_name(item):
                seen.add((item, how))
                (lines_p if how == "picked" else lines_r).append(
                    f"- {label(item)}: {'picked from' if how == 'picked' else ('mined from' if how == 'pickaxe' else 'chopped from')} {label(src)}"
                    + (f" (tool tier {tier}+)" if tier else ""))
    for order, prefab, c in BOSSES:
        if b in PLACE_BIOME.get(BOSS_PLACE.get(family(prefab)), []):
            lines_b.append(f"The boss here is {label(prefab)} (boss {order}; see bosses.md).")
    places = sorted({re.sub(r"\d+$", "", l["m_prefabName"]) for l in D["locations"]
                     if l.get("m_enable") and b in biomes_of(l.get("m_biome")) and l.get("m_prefabName")})
    secs = [(f"{en_ru[0]} / {en_ru[1]}", lines_b + [f"Places found here (the game's own names): {', '.join(places[:40])}."] if places else lines_b)]
    if lines_c:
        secs.append((f"Creatures of the {en_ru[0]} / Существа: {en_ru[1]}", lines_c))
    if lines_r:
        secs.append((f"Resources of the {en_ru[0]} / Ресурсы: {en_ru[1]}", sorted(set(lines_r))))
    if lines_p:
        secs.append((f"What to pick in the {en_ru[0]} / Что собирать: {en_ru[1]}", sorted(set(lines_p))))
    write(f"biome-{b.lower()}.md", f"{en_ru[0]} / {en_ru[1]}",
          f"The {en_ru[0]} biome of Valheim {GAME}: its boss, creatures, resources and what grows there.", secs)

# creatures
secs = []
for p in sorted(SPAWNS, key=lambda p: label(p)):
    c = PREFABS[p]["Character"]
    lines = [f"Health {c.get('m_health'):g}. Faction: {c.get('m_faction')}. Lives in: {biome_list(creature_biomes(p)) or 'unknown'}."]
    if later_biomes(p):
        lines.append(f"Later in the game (after a boss is defeated) also comes to: {biome_list(later_biomes(p))}.")
    rows = SPAWNS[p]
    maxlv = max((sp.get("m_maxLevel") or 1) for sp in rows)
    if maxlv > 1:
        lines.append(f"Can have up to {maxlv - 1} star(s) (stronger, with more drops).")
    if "Tameable" in PREFABS[p]:
        tm = PREFABS[p]["Tameable"]
        food = [label(f) for f in TAME_FOOD.get(p, []) if item_name(f)]
        lines.append("Can be tamed / можно приручить (приручение): " +
                     (f"feed it {', '.join(food)} while it is not alarmed, and stay near it; " if food else "feed it while it is not alarmed; ") +
                     f"taming takes about {mins(tm.get('m_tamingTime') or 0)} while it is fed." )
        lines += TAME_NOTES.get(p, [])
    drops = [f"{label(d['m_prefab'])} ({round((d.get('m_chance') or 0) * 100)}%)" for d in (PREFABS[p].get("CharacterDrop") or {}).get("m_drops") or [] if item_name(d.get("m_prefab"))]
    if drops:
        lines.append("Drops: " + ", ".join(dict.fromkeys(drops)) + ".")
    secs.append((heading(p), lines))
write("creatures.md", "Creatures / Существа",
      f"Every creature that spawns in Valheim {GAME}: health, where it lives, its drops.", secs)

# tools and tiers
tool_items = [(s.get("m_toolTier") or 0, p, s) for p, s in ITEMS.items()
              if s.get("m_skillType") in ("Pickaxes", "Axes") and item_name(p) and any(r["m_item"] == p for r in RECIPES)
              and ((s.get("m_damages") or {}).get("m_chop") or (s.get("m_damages") or {}).get("m_pickaxe"))]
lines_t = [f"- {label(p)}: {('pickaxe' if s.get('m_skillType') == 'Pickaxes' else 'axe')}, tier {t}" for t, p, s in sorted(tool_items, key=lambda x: (x[2].get('m_skillType'), x[0]))]
needs = defaultdict(set)
for item, g in GIVEN_BY.items():
    for src, (how, tier, bs) in g["sources"].items():
        if how in ("pickaxe", "axe") and item_name(item) and met_in_world(src, bs):
            needs[(how, tier)].add(label(item))
lines_n = [f"- {how}, tier {tier}+: " + ", ".join(sorted(v)[:20]) for (how, tier), v in sorted(needs.items())]
write("tools.md", "Tools and tiers / Инструменты и их уровни",
      "Which pickaxe or axe works what: a tool works a deposit, a rock or a tree whose minimum tier is not above the tool's own.",
      [("Pickaxes and axes / Кирки и топоры", lines_t), ("What each tier gets / Что берёт каждый уровень", lines_n)])

# recipes, one file per station
by_station = defaultdict(list)
for r in RECIPES:
    by_station[r.get("m_craftingStation") or ""].append(r)
ITEMTYPE = {"OneHandedWeapon": "one-handed weapon", "TwoHandedWeapon": "two-handed weapon", "TwoHandedWeaponLeft": "two-handed weapon",
            "Bow": "bow", "Shield": "shield", "Helmet": "helmet", "Chest": "chest armour", "Legs": "leg armour",
            "Shoulder": "cape", "Utility": "utility item", "Consumable": "food or potion", "Ammo": "ammunition",
            "Material": "material", "Torch": "torch", "Tool": "tool", "Trinket": "trinket"}


def item_lines(p):
    s = ITEMS[p]
    out = []
    kind = ITEMTYPE.get(s.get("m_itemType"), s.get("m_itemType"))
    dmg = {k[2:]: v for k, v in (s.get("m_damages") or {}).items() if isinstance(v, (int, float)) and v and k not in ("m_damage", "m_nonPlayer")}
    bits = [kind] if kind else []
    if s.get("m_skillType") in ("Pickaxes", "Axes") or s.get("m_toolTier"):
        bits.append(f"tool tier {s.get('m_toolTier') or 0}")
    if dmg:
        bits.append(", ".join(f"{k} {v:g}" for k, v in dmg.items()))
    if s.get("m_armor") and s.get("m_itemType") in ("Helmet", "Chest", "Legs", "Shoulder"):
        bits.append(f"armour {s['m_armor']:g}")
    if s.get("m_blockPower") and s.get("m_itemType") == "Shield":
        bits.append(f"block {s['m_blockPower']:g}")
    if s.get("m_food"):
        bits.append(f"health {s['m_food']:g}, stamina {s.get('m_foodStamina') or 0:g}, eitr {s.get('m_foodEitr') or 0:g}, lasts {mins(s.get('m_foodBurnTime') or 0)}")
    if s.get("m_maxQuality", 1) > 1 and (dmg or s.get("m_itemType") in ("Helmet", "Chest", "Legs", "Shoulder", "Shield")):
        bits.append(f"upgrades to level {s['m_maxQuality']}")
    if s.get("m_teleportable") is False:
        bits.append("cannot go through a portal")
    out.append("It is: " + "; ".join(bits) + "." if bits else "")
    return out


for st, rs in by_station.items():
    stn = piece_name(st) if st else ("By hand", "Вручную")
    if not stn:
        continue
    secs = []
    for r in sorted(rs, key=lambda r: label(r["m_item"])):
        p = r["m_item"]
        if not item_name(p):
            continue
        where = "by hand" if not st else f"at the {both(stn)}, level {r.get('m_minStationLevel') or 1}"
        lines = [f"Recipe / рецепт: made {where}" + (f", {r['m_amount']} at a time" if (r.get('m_amount') or 1) > 1 else "") + f", from: {amounts(r.get('m_resources'))}."]
        up = amounts(r.get("m_resources"), "m_amountPerLevel")
        if up and ITEMS[p].get("m_maxQuality", 1) > 1:
            lines.append(f"Each upgrade costs: {up}.")
        idols = [f"{q.get('m_amount') or 1} {label(q['m_resItem'])}" for q in r.get("m_resources") or []
                 if q.get("m_upgraderResource") and item_name(q.get("m_resItem"))]
        if idols:
            lines.append("Its upgrades also involve: " + ", ".join(idols) + ".")
        lines += item_lines(p)
        secs.append((heading(p), lines))
    if secs:
        slug = re.sub(r"[^a-z0-9]+", "-", stn[0].lower()).strip("-")
        write(f"recipes-{slug}.md", f"Made at the {stn[0]} / {stn[1]}" if st else "Made by hand / Вручную",
              f"What the {stn[0]} makes in Valheim {GAME}, with what it costs." if st else "What a player makes with no station.", secs)

# stations, their extensions, and what they convert
secs = []
ext_of = defaultdict(list)
for p, parts in PIECES.items():
    if "StationExtension" in parts and piece_name(p):
        ext_of[parts["StationExtension"].get("m_craftingStation")].append(p)
for p, parts in PIECES.items():
    if not piece_name(p):
        continue
    if "CraftingStation" in parts:
        pc = parts.get("Piece") or {}
        lines = [f"To build it / как построить: {amounts(pc.get('m_resources'))}" + (f", near a {label(pc['m_craftingStation'])}" if pc.get("m_craftingStation") else "") + "."]
        for e in sorted(ext_of.get(p, []), key=label):
            ec = PIECES[e].get("Piece") or {}
            lines.append(f"Upgrade (+1 level): {label(e)}, from {amounts(ec.get('m_resources'))}.")
        secs.append((heading(p), lines))
for st in sorted({c[0] for c in CONVERSIONS}, key=label):
    rows = [c for c in CONVERSIONS if c[0] == st]
    part = rows[0][1]
    pc = (PIECES.get(st) or PREFABS.get(st) or {}).get(part) or {}
    lines = []
    piece = (PIECES.get(st) or {}).get("Piece") or {}
    if piece.get("m_resources"):
        lines.append(f"To build it / как построить: {amounts(piece['m_resources'])}" + (f", near a {label(piece['m_craftingStation'])}" if piece.get("m_craftingStation") else "") + ".")
    if pc.get("m_fuelItem"):
        lines.append(f"Fuel: {label(pc['m_fuelItem'])}.")
    for _, _, frm, to, c in rows:
        if frm in UNUSED_ITEMS:
            continue
        extra = f" ({c['m_cookTime']:g} s)" if c.get("m_cookTime") else (f" (makes {c['m_producedItems']})" if c.get("m_producedItems") else "")
        lines.append(f"- {label(frm)} → {label(to)}{extra}")
    secs.append((heading(st), lines))
write("stations.md", "Crafting stations and what they make / Станции и что они делают",
      f"The crafting stations of Valheim {GAME}, what they cost, their upgrades, and what smelters, kilns, cooking stations and fermenters turn into what.",
      secs)

# where each thing comes from
secs = []
for item in sorted(GIVEN_BY, key=label):
    if not item_name(item) or item in UNUSED_ITEMS:
        continue
    g = GIVEN_BY[item]
    # The recipe first and whole: "made from Scrap Bronze at the Smelter" ahead of a bare "see its
    # recipe" made her answer that bronze is smelted from scrap (stand 13).
    lines = ["Where to get it / где найти, как добыть или сделать:"]
    for r in g["made"]:
        lines.append(f"Crafted {'by hand' if not r.get('m_craftingStation') else 'at the ' + label(r['m_craftingStation'])}"
                     f", from: {amounts(r.get('m_resources'))}.")
    for src, (how, tier, bs) in sorted(g["sources"].items(), key=lambda kv: label(kv[0])):
        if not met_in_world(src, bs):
            continue
        verb = {"picked": "Picked from", "pickaxe": "Mined from", "axe": "Chopped from"}[how]
        lines.append(f"{verb} {label(src)}" + tool_note(how, tier) + (f", in: {biome_list(bs)}" if bs else "") + ".")
    for cr, chance, lo, hi in sorted(g["creatures"], key=lambda x: label(x[0]))[:8]:
        lines.append(f"Dropped by {label(cr)} ({round(chance * 100)}%)" + (f", in: {biome_list(creature_biomes(cr))}" if creature_biomes(cr) else "") + ".")
    for st, frm in g["converted"]:
        if frm not in UNUSED_ITEMS:
            lines.append(f"Made from {label(frm)} at the {label(st)}.")
            # A mead is fermented from its base: the base's recipe here too, so one passage answers
            # "how to make the mead" whole.
            for r in GIVEN_BY.get(frm, {}).get("made", []) if frm in GIVEN_BY else []:
                lines.append(f"{label(frm)} is made at the {label(r['m_craftingStation']) if r.get('m_craftingStation') else 'by hand'}"
                             f", from: {amounts(r.get('m_resources'))}.")
    lines += ITEM_NOTES.get(item, [])
    if ITEMS.get(item, {}).get("m_teleportable") is False:
        lines.append("Cannot go through a portal / через портал не пронести.")
    if USED_IN.get(item):
        # Six, not twelve: a long list in two languages filled the passage and pushed out what the
        # question was about.
        lines.append("Needed for: " + ", ".join(sorted(label(x) for x in USED_IN[item])[:6]) + (" and more." if len(USED_IN[item]) > 6 else "."))
    if len(lines) > 1:
        secs.append((heading(item), lines))
# split alphabetically to keep files small
chunks = defaultdict(list)
for h, lines in secs:
    first = h[0].upper()
    key = "a-f" if first < "G" else "g-m" if first < "N" else "n-s" if first < "T" else "t-z"
    chunks[key].append((h, lines))
for key, part in chunks.items():
    write(f"where-to-get-{key}.md", f"Where to get things ({key.upper()}) / Где что добыть",
          "Where each item of Valheim comes from: what to mine, chop or pick, which creature drops it, what makes it, and what it is needed for.", part)

# food
# The order a player meets the biomes in (BIOMES is the game's own list, the Ocean among them).
STAGES = ["Meadows", "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "AshLands", "DeepNorth"]
STAGE_OF_BIOME = {b: i for i, b in enumerate(STAGES)} | {"Ocean": STAGES.index("Mountain")}
STAGE_WORDS = {0: "the start of the game, early game, first / начало игры", 1: "after the Meadows / после Луг"}
_stage = {}


def stage(item, seen=()):
    """The first biome, in the order a player meets them, where `item` can be had: its own sources
    and creatures, or what it is made or cooked from (the latest of those). None if unknown.
    Asked "which food is best at the start" she found only foods sorted by strength (stand 14)."""
    if item in _stage:
        return _stage[item]
    if item in seen:
        return None
    seen = seen + (item,)
    g = GIVEN_BY.get(item) or {"sources": {}, "creatures": [], "made": [], "converted": []}
    ways = []
    for src, (how, tier, bs) in g["sources"].items():
        ways += [STAGE_OF_BIOME[b] for b in bs if b in STAGE_OF_BIOME]
    for cr, *_ in g["creatures"]:
        ways += [STAGE_OF_BIOME[b] for b in creature_biomes(cr) if b in STAGE_OF_BIOME]
    for st, frm in g["converted"]:
        x = stage(frm, seen)
        if x is not None:
            ways.append(x)
    for rc in g["made"]:
        parts = [stage(q["m_resItem"], seen) for q in rc.get("m_resources") or [] if q.get("m_resItem") and not q.get("m_upgraderResource")]
        if parts and all(x is not None for x in parts):
            ways.append(max(parts))
    _stage[item] = min(ways) if ways else None
    return _stage[item]


def stage_text(i):
    return f"{both(biome_name(STAGES[i]))}, stage {i + 1} of {len(STAGES)}" + (f" ({STAGE_WORDS[i]})" if i in STAGE_WORDS else "")


foods = [(s.get("m_food", 0) + s.get("m_foodStamina", 0) + s.get("m_foodEitr", 0), p, s) for p, s in ITEMS.items()
         if s.get("m_food") and item_name(p) and s.get("m_itemType") == "Consumable"]
secs = []
for _, p, s in sorted(foods, reverse=True):
    lines = [f"Health {s['m_food']:g}, stamina {s.get('m_foodStamina') or 0:g}, eitr {s.get('m_foodEitr') or 0:g}; lasts {mins(s.get('m_foodBurnTime') or 0)}; heals {s.get('m_foodRegen') or 0:g} a tick."]
    if stage(p) is not None:
        lines.append(f"Can be had from: {stage_text(stage(p))}.")
    for st, frm in GIVEN_BY[p]["converted"]:
        lines.append(f"Cooked from {label(frm)} at the {label(st)}.")
    for r in GIVEN_BY[p]["made"]:
        lines.append(f"Made {'by hand' if not r.get('m_craftingStation') else 'at the ' + label(r['m_craftingStation'])} from: {amounts(r.get('m_resources'))}.")
    secs.append((heading(p), lines))
by_stage = defaultdict(list)
for total, p, s in sorted(foods, reverse=True):
    if stage(p) is not None:
        by_stage[stage(p)].append((total, p))
best = []
for i in sorted(by_stage):
    best.append((f"Best food at each stage / Лучшая еда на каждом этапе: {both(biome_name(STAGES[i]))}",
                 [f"From {stage_text(i)}, the strongest foods:"]
                 + [f"- {label(p)}: health {ITEMS[p]['m_food']:g}, stamina {ITEMS[p].get('m_foodStamina') or 0:g}" for _, p in by_stage[i][:5]]))
secs = best + secs
write("food.md", "Food / Еда", f"Valheim {GAME}'s food, best first: what each gives, how long, how it is made. A player eats up to three different foods at once.", secs)

# portals: what does not go through. Only the bronze recipe said "cannot go through a portal", so
# she told a player copper does (stand 15).
no_port = sorted({label(p) for p, sh in ITEMS.items() if sh.get("m_teleportable") is False and item_name(p) and p not in UNUSED_ITEMS})
lines = ["Ores and metals (copper, tin, bronze, iron, silver, black metal, flametal) never go through: "
         "руду и металлы (медь, олово, бронзу, железо, серебро) через портал не пронести, их везут по земле или на корабле.",
         "Everything else goes through: wood, stone, food, weapons, armour, coal / дерево, камень, еда, оружие проходят.",
         f"A player carrying any of these cannot use a portal / с этим через портал не пройти: {', '.join(no_port)}."]
for pc in ("portal_wood", "portal_stone"):
    piece = (PIECES.get(pc) or {}).get("Piece") or {}
    if piece_name(pc) and piece.get("m_resources"):
        lines.append(f"{label(pc)}: built from {amounts(piece['m_resources'])}" + (f", near a {label(piece['m_craftingStation'])}" if piece.get("m_craftingStation") else "") + ".")
write("portals.md", "Portals / Порталы", "What a Valheim portal lets through and what it costs.",
      [("Portal / Портал / Teleport", lines)])

# ---------------------------------------------------------------------------------------------- out
os.makedirs(OUT, exist_ok=True)
for old in os.listdir(OUT):
    if old.endswith(".md") and old not in files:
        os.remove(os.path.join(OUT, old))
total = 0
for name, text in sorted(files.items()):
    data = text.encode("utf-8")
    if len(data) > 256 * 1024:
        sys.exit(f"make-knowledge: {name} is {len(data)} bytes, over 256 KiB: split it")
    with open(os.path.join(OUT, name), "wb") as f:
        f.write(data)
    total += len(data)
if len(files) > 256 or total > 4 * 1024 * 1024:
    sys.exit(f"make-knowledge: {len(files)} files, {total} bytes: over the limits (256 files, 4 MiB)")
print(f"make-knowledge: {len(files)} files, {total} bytes, Valheim {GAME}, into {OUT}")
for name in sorted(files):
    print(f"  {name}: {files[name].count(chr(10) + '## ')} sections, {len(files[name].encode('utf-8'))} bytes")
