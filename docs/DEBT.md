# Known debt

What a review found and 0.1.0 leaves for later, with why. S3 = polish: nobody would notice for a
while. Remove a row when it is fixed.

| # | what | why it waits |
|---|---|---|
| 1 | Boarding a moored ship she appears on its deck even from one step away; the follower could walk her aboard when the ship is slow and she is close. | Cosmetic; the pop is short. Wants a look in the game first. |
| 2 | `VikingBrain.OnDeckOf` takes any collider of the ship as its deck (a rail, the cargo chest). | Harmless so far; tune after seeing it. |
| 3 | About 40 `MethodInfo.Invoke` and 30 static reads a frame, several repeated (`Riding`, `Ship`). A per-frame snapshot (keyed on `Time.frameCount`) would read each once. | Microseconds a frame; do it with the Link work, which reads more. |
| 4 | The hint over her lives 60 s, then comes back only after you look away and back. | Fine for now. |
| 5 | Gathering: `bag_full` can end a job while a stack in her bag still has room, because a drop goes in whole or not at all (`HerBag.CanPut`) and the room check asks for one more (`HerBag.HasRoomFor`). | Drops are small stacks; she stops only with her bag nearly full. Split a drop when it matters. |
| 7 | Gathering: her blow is half the tool's damage (`Work.Skill`), not your skill's random factor; she has no stamina. | A balance call for the owner after playing with it. |
| 8 | Her game pack (`animpack/`): she swings, picks up, carries, strikes, sits and lies down, and a pickaxe blow is the axe's swing (no free pickaxe clip). Her tool or weapon is in her hand (`Hand`: the foundation's `HoldItem` on the engine's bone stream, astra-companion #80, astra-bepinex #9); its grip was tuned in the game on 2026-11-19 with the stone axe and the club (`GripTurn = 0,180,0`); a pickaxe, a sword or a spear in her hand is not seen yet. | A pickaxe clip: Quaternius UAL 2's paid Source version, or another; a look at the other tools' and weapons' grips. |
| 11 | Fights: nothing can hit her and no creature turns on her (she is not a body of the game), so she cannot lose; her blow is half her weapon's damage, no stamina, no block. | A balance call for the owner after playing with it. |
| 12 | `bag_contents` holds 8 fields, the AI profile's limit: `progress` is what she gathered or killed in her last job, whichever it was. | Fine while one job runs at a time. |
| 9 | Gathering: a tree, log, rock or deposit with any building piece within its reach (24 m for a tree) is never worked, ruins included. | On purpose (a falling tree breaks walls); loosen to your own pieces if it is too strict at a base. |

Upstream (the foundation, astra-bepinex), reported to its owner:
- When an integration is switched off after a throw, the foundation's `Driver.Guarded` does not
  reset `Her.Up`: switched off while she rides a ship, she would stay tilted.
