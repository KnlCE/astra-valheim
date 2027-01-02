# Astra for Valheim

A game integration that makes **Astra** better in Valheim. It runs on the Astra Unity foundation
([astra-bepinex](https://github.com/mihailinl/astra-bepinex)), which already draws her inside the
game, lit by its sun and hidden by its walls. This plugin adds what is specific to Valheim.

Only you see her. Single-player and co-op games without anti-cheat only.

**An unofficial mod**, not made or supported by Iron Gate. In co-op it changes nothing for the
other players: she is drawn on your screen only, and with anyone else in the world the plugin sends
nothing over Valheim's network (no RPC, no ZDO, no global key) and writes nothing to the world. Only
in a world you host alone, and only when you ask her, does she change your game: your inventory, her
bag, the trees and rocks she gathers from. The other players need neither Astra nor this mod. A server that kicks clients running BepInEx plugins it does not know
(a ServerSync mod with `ModRequired`, an anti-cheat mod's whitelist) may refuse you; a vanilla
server does not check. Steam's Valheim only: Astra starts the game through Steam.

**Linux and Steam Deck:** Astra runs Valheim's Windows build under Proton (the plugin loads through
Doorstop's `winhttp.dll`), while Steam installs the native Linux build by default. Force Proton for
Valheim first: Steam, Valheim, Properties, Compatibility, "Force the use of a specific Steam Play
compatibility tool".

## What she does in Valheim

- Accompanies **your** Viking, never another player's, a little shorter than you
  (`MatchPlayerHeight` 0.92), on Valheim's own ground: terrain, rocks, buildings, ships.
- **Rides your ship:** aboard she keeps her place on the deck as it sails, rocks with the swell and
  looks at you.
- Stays aboard through your jumps, while you swim beside the ship after falling overboard, and
  while you wait to respawn.
- Waits on the shore while you swim (in open water, right where she is), and stays by you while
  you sit at the fire or sleep.
- Follows you through portals and into dungeons (she appears beside you).
- Is lit by Valheim's sun and moon and seen through its camera.
- **Look at her from close by:** a hint appears over her head in Valheim's speech-bubble style;
  press **Use** and she turns to you (her animation set gets `greet`).
- Your map and minimap show where she is: a pin "Astra" that moves with her (never saved, never
  shared through a cartography table).
- **Holds her tool or weapon:** while she works or fights, the look of the axe, pickaxe or weapon of
  her own bag is in her right hand, placed at her hand bone in each picture of her (the foundation's
  `HoldItem`; needs an Astra engine with the bone stream). It is a picture only: no collider, nothing
  of the world touches it, nobody else sees it. Where the handle sits in her palm is `[Hand] Grip`
  and `[Hand] GripTurn` in `BepInEx/config/knlce.valheim.cfg`.

## Her AI in Valheim (Astra Link)

With Astra Link (AstraPlugins `spec/games/link-v1.md`), Astra's AI can act in the game and hear what
happens in it. It is off until you switch it on for Valheim in Astra, and only what you switch on is
granted: "AI may act" for the tools and the voice key, "Tell Astra what happens" for the context and
the events. It needs a game integration installed from Astra's signed catalogue and a foundation that
has Link (0.9.0 or newer); without them the integration plays presentation-only.

Everything stays on your machine, and what the game tells the AI is facts (names from the schemas in
`astra/`, numbers, booleans), never text from the game or from another player. Most tools change
nothing in the world; the few that do (her bag, her work and her fights, below) are offered by Astra only in a
turn YOU started, with "She may act in the game" switched on, never behind a confirmation card, and
the game refuses them (`not_alone`) anywhere but a world you host alone.

- **Her tools:** `move` (follow, stay here, come to you), `look_at` (you, or the nearest enemy),
  `say_bubble` (up to 64 characters over her head, on your screen only). They answer `not_holding`
  while she is not drawn.
- **Reading the game:** `get_status` (health, stamina, food, rested, wet, cold, encumbered),
  `time_until_night`, `enemies_nearby` (how many within 30 m, the nearest one's kind, distance and
  stars).
- **Your map:** `map_pin_add` and `map_pin_remove`. Her marks are for this session only (never saved,
  never shared through a cartography table), and only her own are removed.
- **What she hears:** the context (biome, time of day, day, weather, your health, where you are, how
  many enemies are near, rested), sent when it changes; the events `session_started`,
  `session_ended`, `player_hurt` (a hit of 15% of your health or more), `player_fell` (from a height
  that hurts), `player_died`, `player_revived`, and `goal_reached` when a boss you fought (in sight
  within the last two minutes) is defeated: in co-op, a boss someone else beat elsewhere is not news.
  `work_ended` when her work for you (gathering, a fight, guarding) ends on its own or by the game's
  rules, with why and how many: not when you ended it yourself.
- **Her bag and her work** (only when you ask, only alone): her own 15-slot bag, kept in your
  character's data (`bag_contents`, `give`, `take`); `gather` sends her for a resource you name
  (wood, stone, ores, berries, mushrooms…): she finds the nearest within 80 m of you that her own
  tools can work, walks there alone if need be, works it no faster than you would (her tool wears as
  yours does), puts what falls into her bag and comes back, never farther than 100 m from you and
  never at a tree or rock near a building; `fight` sends her at the creature after you or the
  nearest one, or has her guard you until you say stop: with her own weapon (an axe if she has no
  other), a novice's blow, only at what the game calls your enemy, never farther than 40 m from you;
  nothing in the game can hit her. `stop_work` ends any of it at once.
- She notices a creature that would fight you within 10 m of her that nothing hides from her, says where it
  is in a few ready words over her head (no AI, no voice), and keeps by you until it is gone; then she goes
  on with her work. Once per creature, at most one warning in 20 seconds. Guarding you, she fights it.
- You talk to her through Astra (chat, Astra's voice key), not in the game: Use on her only greets.

`tools/check-link.py <AstraPlugins>` checks the declaration (`[integration.link]` and `astra/`)
against the spec's own schemas. Until Astra's side of Link exists, `tools/MockLink` stands in for it:
it writes a link file into the game's profile, grants everything and prints what the game sends,
and you call the tools from its console (`call move to=come`, `call say_bubble text="Skål!"`).

## Install with Astra

Paste this repository's address into Astra's **Games** tab:

```
https://github.com/KnlCE/astra-valheim
```

Astra fetches the latest release's `astra-gi.zip`, installs it into a profile of its own and starts
Valheim with it when you press Play.

## What she knows about Valheim

`astra/knowledge/` is her game agent's knowledge base (Astra Link v1 §5 "Knowledge"): every boss
with its altar, offering and drops, each biome's creatures and resources, every recipe by station,
food, stations and what they convert, which tool tier works what, and where each item comes from.
Every number is Valheim's own, read from the game; the words are ours (CC0), never the game's own
descriptions; item names are the game's, in English with the Russian name beside it so that a search
in either language finds it. It is built from the game, not written by hand:

1. create an empty `BepInEx/config/astra-valheim.dump` in the game's Astra profile and enter a world:
   the plugin (`GameData.cs`, a developer's tool a player never triggers) writes
   `BepInEx/astra-valheim-game-data.json` and deletes the flag;
2. `py -I tools/make-knowledge.py <that json>` rewrites `astra/knowledge/`.

Build it again after a Valheim update. A few facts the data cannot give (which offering wakes which
boss, what the Swamp Key and the Wishbone are for) are written in `tools/make-knowledge.py`.

## Her moves in Valheim

`animpack/` is this integration's own animation pack: Astra's companion switches it on by itself
while Valheim holds her, above the pack her character wears, and off when the game lets go. In it:
a swing for each blow at a tree or a rock (`chop`, `mine`), reaching down for what she picks up
(`pick_up`), a loaded walk on the way back (`carrying`), a blow in a fight (`strike`), sitting on the
ground while you sit and lying down while you sleep (`sitting`, `sleeping`, never `on_job`), and a
start when you die (`player_died`). Where each clip comes from and its licence: `animpack/LICENSES.md`.

The pack is `animpack.toml` alone: every row plays one of the companion engine's compiled-in game
moves (`builtin:nayu-anims/<file>`), so it needs an engine that has them. `tools/make-astra-gi.sh`
builds it into the release (`packs/`), and the `${astra_pack_inbox}` row of `astra-gi.toml` hands it
to the companion at install.

```bash
py -I tools/make-animpack.py      # → knlce.valheim-actions.astrapack, alone (for a look inside)
```

## Parameters it sends

Her animation set reads these raw facts (pack authors: this is what you can react to):

| parameter | type | meaning |
|---|---|---|
| `speed`, `airborne` | float, bool | measured by the Astra foundation in every game |
| `swimming` | bool | you are swimming |
| `sitting` | bool | you sit: a chair, a bench, the sit emote (not a saddle) |
| `sleeping` | bool | you are in bed or asleep |
| `riding` | bool | you are in a saddle (a lox, an asksvin…) |
| `on_ship` | bool | you are aboard a ship: on its deck, at its helm or on a seat |
| `in_dungeon` | bool | you are inside (a crypt, a cave, a dungeon) |
| `sheltered` | bool | you are under a roof, by the game's own measure |
| `threat` | bool | an enemy has targeted you within the last second |
| `encumbered` | bool | you carry too much |
| `player_dead` | bool | you are dead (until you respawn) |
| `night` | bool | it is night |
| `cold` | bool | the weather is cold here now |
| `freezing` | bool | the weather is freezing here now |
| `raining` | bool | the weather is wet here now (rain, a storm) |
| `carrying` | bool | she walks back to you with what she gathered |
| `on_job` | bool | she is doing a job you asked for: gathering, a fight, guarding |
| `fighting` | bool | she is in a fight with a creature now (going for it or hitting it) |
| `unarmed` | bool | she fights bare-handed (no weapon, no axe in her bag) |

Cues (events, raised once): `player_died` when you die, `greet` when you greet her, and while she
gathers `chop` (a swing of her axe), `mine` (of her pickaxe) and `pick_up`; in a fight `strike`.

## Build

```bash
bash tools/fetch.sh       # once: the pinned Astra SDK into nuget-local/, the foundation into foundation/
dotnet build -c Release   # → bin/Release/netstandard2.1/AstraValheim.dll and astra-item.json
bash tools/make-astra-gi.sh   # → astra-gi.zip, what a release carries
```

With the build somewhere else (`dotnet build -c Release -p:BaseOutputPath=<dir>/bin/
-p:BaseIntermediateOutputPath=<dir>/obj/`), pass `ASTRA_BUILD_DIR=<dir>/bin/Release/netstandard2.1`
to `make-astra-gi.sh`.

**To try an unreleased foundation** (an astra-bepinex change before its release): set
`<AstraVersion>` to `<base>-mono-dev`, run `bash tools/dev-sdk.sh` (it packs that SDK from an
astra-bepinex checkout beside this one, on the foundation zip one `tools/fetch.sh` at a released
version left), then `dotnet restore --force-evaluate`. `fetch.sh` refuses a `-dev` version, so
nothing built this way can be released; put the released version back before committing.

`GameDir` stays empty: the game's own types are reached by name through `Astra.Sdk.GameType`, so
this builds from public packages alone, in CI too. Commit `packages.lock.json`: CI restores exactly
those packages.

## Check the game's names

Every type and member this plugin reads from Valheim is listed in `members.tsv`. After every
Valheim update, check them against the installed game (metadata only, nothing is run):

```bash
dotnet run --project ../astra-bepinex/tools/check-game-members -- check "<Valheim>/valheim_Data/Managed" members.tsv
```

In the game, the plugin also logs once, at the first frame with a Viking, either `every Valheim
name this plugin reads was found` or the list of what this build lacks.

## Release

1. Bump the version in three places: `<Version>` in `AstraValheim.csproj`, `[integration].version`
   in `astra-gi.toml`, `version` in `astra-item.toml`.
2. Commit, then tag and push: `git tag v0.1.0 && git push origin v0.1.0`.
   `.github/workflows/release.yml` builds `astra-gi.zip`, attests it and attaches it to a DRAFT
   release of the tag. Publish that by hand (`gh release edit v0.1.0 --draft=false`).

A tag is final: Astra records each tag's zip by its digest. To fix anything, publish a new tag.

The attestation is GitHub's signed statement that this repository's `release.yml` made this exact
zip from the tagged commit. Astra's Workshop takes a release only with one, signed by that file: do
not rename or move the workflow, and keep its attestation step and its permissions. A zip attached
by hand (`gh release create … astra-gi.zip`) has none and is refused.

Astra's Workshop checks every release's `astra-gi.toml`. Keep its `[integration.loader]` table (it
names `winhttp.dll`, the one file placed beside the game's program that the game loads by itself)
and its `[integration.capabilities]` table (it says this integration receives the avatar bridge's
token), and keep the `id` under a prefix of your own: `astra.` and `minice.` are reserved for
Astra's own integrations. A release without the two tables, or with a reserved id, is refused.

A newer foundation for your players: `tools/fetch.sh` says how to move to it.

## Rules of the road

- Send raw facts (`climbing = true`), never animation names for movement: her animation set decides
  what a fact looks like, and a pack author can change it without touching code.
- Never touch rendering, the socket or the frame ring. The foundation owns them; if you need
  something from them, open an issue on the foundation.
- Never put the game's files, or code decompiled from it, in this repository or its zip.
- Single-player and co-op games without anti-cheat only.

The full guide: [Write a game integration](https://github.com/mihailinl/astra-bepinex/blob/main/docs/WRITE-AN-INTEGRATION.md).
