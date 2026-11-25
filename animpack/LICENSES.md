# Where her Valheim moves come from

This pack carries no clip of its own. Every row plays one of the companion engine's compiled-in
GAME MOVES, `builtin:nayu-anims/<file>` (astra-companion `src/config/builtin/anims.rs`; each file's
source and licence in `src/config/builtin/animations/game-moves.LICENSE.txt` there).

| File in the engine | Clips in it | Source | Licence |
|---|---|---|---|
| `ual_work.glb` | `TreeChopping_Loop` (started at the wind-up: `tools/roll-clip.py`, 20 frames), `Farm_Harvest`, `Walk_Carry_Loop` | Quaternius, *Universal Animation Library 2*, Standard (free) download, `UAL2_Standard.glb` (no root motion), cut to the skeleton and these clips | CC0 1.0 (public domain) |
| `ual_fight.glb` | `Sword_Attack`, `Punch_Cross`, `Idle_Loop` | Quaternius, *Universal Animation Library*, Standard (free) download, `UAL1_Standard.glb` (no root motion), cut the same way | CC0 1.0 (public domain) |
| `sit_floor_start.fbx`, `sit_floor.fbx`, `sit_floor_end.fbx` | `@KA_Idle46_SitFloor_Start` / `_Loop` / `_End` | KAWAII Animations, bought by the owner (the set Astra's built-in pack is made of) | inside the product only |
| `sleep_start.fbx`, `sleep.fbx`, `sleep_end.fbx` | `@KA_Sleep_Start`, `@KA_Sleep_BendOneKnee_Loop`, `@KA_Sleep_End` | the same | the same |
| `surprise.fbx` | `@KA_Idle69_Surprise2` | the same | the same |
| `stance_fists.fbx`, `stance_blade.fbx` | `@KA_Combat_BareHands_Idle01`, `@KA_Combat_OHSword01_Idle01` | the same | the same |

Quaternius: <https://quaternius.com/packs/universalanimationlibrary2.html>,
<https://quaternius.com/packs/universalanimationlibrary.html>.

**The KAWAII clips never leave the engine as files**: the bought set may ship only embedded in the
product. They are not in this repository, not in its history, and not in the release
(`tools/make-animpack.py` refuses a row that names a file of its own). The pack itself, its
`animpack.toml`, is this repository's own text under its MIT licence.

The pack plays only on an engine that has the game moves (astra-companion with them compiled in);
an older engine reports each `builtin:` file it does not have, and those rows do not play.
