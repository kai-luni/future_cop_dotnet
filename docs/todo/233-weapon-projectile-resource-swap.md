## Problem

Retail fires a weapon's projectile from the registry record's live +0x44 resource word. That word is
swapped with +0x50 when the reserve counter runs out and again when a reserve refill finds it empty.
The port fires the static first-half model and never swaps on exhaustion. Shipped weapons with two
different projectile models therefore keep the first model after their reserve is spent.

## Evidence

- Original:
  - `gWeaponFireDispatch.c:225-262` passes `config + 0x44` as the projectile resource to every
    spawner.
  - `gWeaponSlotUpdate.c:215-222`: a spent reserve clears +0x8A, reloads +0x93 and swaps
    `tgt->unk44`/`tgt->unk50`.
  - `gRefillWeaponSlotReserve.c:70-76` swaps them when it finds +0x8A <= 0.
  - `tgt` is the shared registry record (`gRegistryFind`).
  - C host: `leaf_century_b_harness.c:671` (`@leaf 8006BDFC`).
- Port:
  - `WeaponSlots.SpendAmmo` (`src/FutureCop.Game/WeaponSlots.cs:167-181`) clears the reserve and the
    cycle but does not swap.
  - `WeaponPickups.RefillReserve` swaps only its cached `WeaponSlotLimits` (`WeaponPickups.cs:484-500`).
  - Its remarks say the swap is "latent" because `LevelWeapons` reads `ShotDefinition.ModelId`
    (`WeaponPickups.cs:291-299,474-479`; `LevelWeapons.cs:282-284,410,436`).
- Shipped (PA/CONFT registry, aRSL slot 0 vs 3, reserve word +0x28):
  - `0x13`: 45/46, reserve 80.
  - `0x14`: 47/48, reserve 10.
  - `0x21`: 47/48, reserve 15.
  - `0x22`: 51/52, reserve 15 (offered on the PA special row, todo 97 table).
  - CW/M2C 0x13 and 0x22 differ the same way.

## Task

Model the shared registry record's +0x44/+0x50 pair as live state used by the fire path. Swap it at
reserve exhaustion (`gWeaponSlotUpdate.c:215-222`) and at the empty-reserve refill. Have `LevelWeapons`
resolve the projectile model from the live word for every action family that receives `config + 0x44`.

## Acceptance

- With 0x22 equipped through the production loadout and fired through `LevelScene.AdvanceSoloFrame`,
  the 15 reserve shots use model 51 and the next shot uses model 52.
- A reserve refill by a pickup swaps it back.
- Mutations: removing the swap in the spend path, or reading the static model again, turns it red.
- Full retail suite green, 0 failed, 0 skipped.

## Status

IN_PROGRESS (task/1212b-233) — implementation complete and verified at commit `8a8e601`; one
acceptance example contradicts the C and needs lead adjudication (below). Not deleted because the
literal Acceptance bullet 1 is not provable as written.

- Live `+0x44`/`+0x50` pair modelled on the shared registry record
  (`WeaponSlots.ProjectileResourceWords`, a `ConditionalWeakTable` keyed by the record so both
  players share one word — satisfies the shared-record Open item). Swapped at reserve exhaustion
  (`WeaponSlots.SpendAmmo`, func_8006BA50:219-222) and at the empty-reserve refill
  (`WeaponPickups.RefillReserve`, func_8006BDFC:70-76); `LimitsOf` reads the live pair back.
  `LevelWeapons.ProjectileModel` resolves the shot model from the live `+0x44` word for every
  action family that receives `config + 0x44` (func_8006ACB0:225-265).
- Regression `WeaponResourceSwapTests` (4 `[ConftFact]`, production loadout + `AdvanceSoloFrame`)
  covers 0x13/0x14/0x21/0x22. Filtered run green: 8/8 (4 new + 4 existing `WeaponReserveRecordSwapTests`).
- Mutations both red, then byte-identical restore + rebuild green:
  (a) remove `SwapRecordProjectileWords` from `SpendAmmo` -> `Expected (51,52), Actual (52,51)`;
  (b) `ProjectileModel` reads `record.HalfA.ModelId` -> reserve shots `Expected 52, Actual 51` (15/15).
- Full retail suites at `8a8e601`: Assets `Failed 0, Passed 4819, Skipped 0` (exit 0);
  Gpu `Failed 0, Passed 139, Skipped 0` (exit 0). Baseline at base `28ffdc7`: Assets 4815/0/0, Gpu 139/0/0.

### Contradiction in Acceptance bullet 1 (reported, not bent to fit)

The example says "the 15 reserve shots use model 51 and the next shot uses model 52". The C and the
retail data give the **opposite** model order:

- `gResetPlayerWeaponLoadout.c:80,89` (func_8006AB38) fills the reserve counter `+0x8A` from
  `data->value3` = record `+0x26` (`struct Data`, :4-13), which is **0** for every shipped two-model
  weapon — not from the `+0x28` reserve word. A fresh equip therefore has reserve 0 and the authored
  words (0x22: slot0/slot3 = 51/52).
- The only production way to obtain the 15 reserve rounds is a reserve refill, and
  `gRefillWeaponSlotReserve.c:70-76` (func_8006BDFC) swaps the words **first** because it finds
  `+0x8A <= 0`, then reloads `+0x8A` from the scaled `+0x28` word (15).
- Hence the 15 reserve shots spawn the swapped slot-3 model **52**; the exhaustion swap
  (func_8006BA50:219-221) restores 51/52, so the next first-half shot spawns **51**; a second
  empty-reserve refill swaps back to 52/51 (this is the "swaps it back" bullet, which holds).
- Retail CONFT.MIS confirms `+0x26 = 0` and `+0x28 = 15` for 0x22 (tACT 0x4E, aRSL 51/52), and the
  same `+0x26 = 0` pattern for 0x13/0x14/0x21.

The regression pins this C-verified sequence (reserve shots = slot-3 model, post-exhaustion = slot-0
model). The port matches the original exactly; it is the todo example's model order that is reversed.

## Open

- Lead adjudication of Acceptance bullet 1: correct the example to the C-verified order (reserve
  shots use the swapped slot-3 model, e.g. 52 for 0x22; the next shot uses the slot-0 model, 51), or
  confirm the faithful behaviour. The implementation and regression already encode the C truth.
- The record is shared between both players in retail; keep one shared word, not one per player.
  (Satisfied: the live pair is keyed by the shared `WeaponRecord`, not per player/slot.)
