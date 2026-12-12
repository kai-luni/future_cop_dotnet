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

- **Corrected acceptance** (was: "With 0x22 equipped through the production loadout and fired
  through `LevelScene.AdvanceSoloFrame`, the 15 reserve shots use model 51 and the next shot uses
  model 52."). The C and the retail data reverse that model order: with 0x22 equipped through the
  production loadout, fired through `LevelScene.AdvanceSoloFrame`, and its 15 reserve rounds obtained
  from the slot-0 reserve pickup (the only writer of `+0x8A` that can produce them), the 15 reserve
  shots use model **52** and the next shot uses model **51**. Proof in the contradiction section
  below.
- A reserve refill by a pickup swaps it back.
- Mutations: removing the swap in the spend path, or reading the static model again, turns it red.
- Full retail suite green, 0 failed, 0 skipped.

## Status

IN_PROGRESS (task/1212b-233r) — implementation complete at `8a8e601`; Acceptance bullet 1 is
corrected to the C-verified model order (below) and every corrected bullet is proven on the
production path, so this board is removed in the delivering commit.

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
- Re-verified at `827ba51` (this attempt, docs-only change): baseline Assets `Failed 0, Passed 4824,
  Skipped 0` (exit 0); filtered 233 run 8/8 green; mutation (a) re-run red on all four fixtures
  (`Expected: Tuple (51, 52) / Actual: Tuple (52, 51)` for 0x22, likewise 0x13/0x14/0x21), then
  byte-identical restore + rebuild green 8/8. Final head Assets 4824/0/0 (exit 0), Gpu 139/0/0
  (exit 0).

### Contradiction in Acceptance bullet 1 — verified from the C (task/1212b-233r)

The original example says "the 15 reserve shots use model 51 and the next shot uses model 52". The C
and the retail data give the **opposite** model order:

- `gResetPlayerWeaponLoadout.c:80,89` (func_8006AB38) fills the reserve counter `+0x8A` from
  `data->value3` = record `+0x26` (`struct Data`, :4-13), which is **0** for every shipped two-model
  weapon — not from the `+0x28` reserve word. A fresh equip therefore has reserve 0 and the authored
  words (0x22: slot0/slot3 = 51/52).
- The only production way to obtain the 15 reserve rounds is a reserve refill, and
  `gRefillWeaponSlotReserve.c:70-76` (func_8006BDFC) swaps the words **first** because it finds
  `+0x8A <= 0`, then reloads `+0x8A` from the scaled `+0x28` word (15). func_8006BDFC is reached only
  from the resupply select (`gApplyPlayerResupply.c:194-201`; payload `0x03000010` sets bit 4, i.e.
  slot 0) and the cheat path, never from the loadout reset.
- Hence the 15 reserve shots spawn the swapped slot-3 model **52**; the exhaustion swap
  (func_8006BA50:215-222) restores 51/52, so the next first-half shot spawns **51**; a second
  empty-reserve refill swaps back to 52/51 (this is the "swaps it back" bullet, which holds).
- Retail CONFT.MIS confirms `+0x26 = 0` and `+0x28 = 15` for 0x22 (tACT 0x4E, aRSL ref 0/3 = Cobj
  51/52), and the same `+0x26 = 0` pattern for 0x13/0x14/0x21 (45/46 reserve 80, 47/48 reserve 10,
  47/48 reserve 15). A direct parse of `PA/CONFT.MIS` (independent of the port) shows `+0x26 = 0` in
  **all 15** type-0x63 registry records, `+0x28 = 15` and `+0x2A = 1` for 0x22.

The regression pins this C-verified sequence (reserve shots = slot-3 model, post-exhaustion = slot-0
model). The port matches the original exactly; it is the todo example's model order that is reversed,
so bullet 1 is restated as the corrected acceptance above.

## Open

- None. The Acceptance bullet 1 adjudication is closed by the correction above: the corrected model
  order is pinned by `WeaponResourceSwapTests` on the production path, and the two-model weapon
  fixtures (0x13/0x14/0x21/0x22) cover every shipped two-model record of CONFT.MIS.
- The record is shared between both players in retail; keep one shared word, not one per player.
  (Satisfied: the live pair is keyed by the shared `WeaponRecord`, not per player/slot.)
