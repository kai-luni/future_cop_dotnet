## Problem

Retail allocates a dome-effect block for each weapon slot whose registry record carries kind 13,
so the dome field belongs to that slot. The port's `WeaponSlots.Reset` never looks at a kind byte
(it does not even keep one) and `LevelWeapons.UpdateDomeAmmo` hard-codes slot 0, so a loadout that
carries the kind-13 weapon in another slot toggles a dome that spends ammunition from the wrong
counter and leaves the owning slot untouched.

## Evidence

- C: `src/game/gameplay-ai/gResetPlayerWeaponLoadout.c:106-107` — inside the three-slot loop,
  `if (data->kind == 13) gAllocDomeEffectBlock(owner, i);` passes the loop index as the slot.
  The dome block is `func_8005D3FC` (`gAllocDomeEffectBlock.c`).
- C host: `tests/host/leaf_render_harness.c:1128`, marker `@leaf 8006AB38`, seeds
  `wl_data[1].kind = 13` and asserts `fck_call_n("alloc_dome", 0).a1 == 1` — the allocated slot
  index is the record's slot, not zero.
- Shipped data: a kind-13 record with weapon id `0x05` exists in every PA mission measured
  (`CONFT.MIS`, `HK.MIS`, `JOKE.MIS`, `OVMP.MIS`, `SLIM.MIS`, `LAX1.MIS`, `LAX2.MIS`, `M1A1.MIS`
  and the remaining PA/CW archives — 14 tACT records total).
- Port: `src/FutureCop.Game/WeaponCatalog.cs:72` — `WeaponRecord` has no kind field;
  `git grep -c 'Kind' -- src/FutureCop.Game/WeaponCatalog.cs` returns no match, so the record
  byte at `+0x04` is dropped at load. `src/FutureCop.Game/WeaponSlots.cs:74-107` resets ammo,
  reserve, cycles and the flag-4 button state only.
  `src/FutureCop.View/LevelWeapons.cs:480-484` states in a comment that the lazily allocated block
  "uses slot zero, even when dispatch used another slot" and enforces `const int domeSlot = 0`.
- Scope note: todo 97 owns the action-`0x0D` dispatch and its ammo rule. This task is the
  loadout-side allocation and the slot the dome spends from.

## Task

Carry the registry record's kind byte into `WeaponRecord`, allocate one dome owner per kind-13
slot in `WeaponSlots.Reset` with that slot index, and make the dome upkeep spend from the slot
that allocated it instead of the constant 0. Keep the existing single-dome runtime behaviour for
loadouts without a kind-13 record.

## Acceptance

- Reproduce the `@leaf 8006AB38` case with the record in slot 1 and assert the allocation happens
  once, for slot 1, with the owner pointer; a second case with two kind-13 records must allocate
  once per slot.
- Fire the kind-13 weapon through the production scene path and assert the dome counter decreases
  on the carrying slot while the other slots keep their counters.
- The base fails both: no kind is available at load and the dome always reads slot 0.

## Status (task/eight-1208-177-recovery)

Done: `src/FutureCop.Game/DomeEffectPool.cs` models D_800A22F0 (four entries, first free
allocation returning null when full, owner lookup taking the owner's first block, lazy slot-0
block, `Clear` for gInitEffectPools.c:47). `WeaponRecord.Kind` is the record byte +0x04
(the first half's action). `WeaponSlots.Reset` allocates one block per kind-13 slot into the
pool with the loop index as the slot (gResetPlayerWeaponLoadout.c:106-107);
`LevelWeapons` keeps the toggle flag, the +0x0C/+0x14 deadlines and the +0x10 interval on
the block (gWeaponEffectUpdate.c:53-70) and `UpdateDomeAmmo` spends from the block's slot
(gUpdateDomeFieldEffect.c:258-287). Tests: `tests/FutureCop.Assets.Tests/DomeEffectLoadoutTests.cs`.

- The `@leaf 8006AB38` case, the two kind-13 slots, the re-equip without a second block per
  slot, the fifth allocation and the cross-owner lookup are synthetic-registry unit tests.
- The gameplay test equips `{0x00, 0x05, 0x10}` through `LevelWeapons.Equip` (fixture setup;
  not a shipped layout), then runs `LevelScene.AdvanceSoloFrame` with the Cross mask (real
  input path): the shot and the 188 upkeep spends of 200 frames leave slot 1 only, the reserve
  counters and the other slots stay, and the paying block is the slot-1 block of the control
  block. With the upkeep forced back to slot 0 the test fails on the slot-1 counter
  (expected 561, actual 749).

- `LevelScene.DomePool` owns the mission's single `DomeEffectPool` (`D_800A22F0`) and passes it to
  both P0 (`LevelWeapons`) and P1 (`LevelScene.AttachSecondPlayerResupply`), preserving P0-then-P1
  allocation order across both `EnableFiring` -> `EnableSecondPlayer`/`AttachSecondPlayer` and
  `AttachSecondPlayer` -> `EnableFiring`. Rebinding P1 via `AttachSecondPlayer` releases the
  previous P1 `WeaponSlots` owner from `DomePool` without disturbing P0's blocks.
- Production CONFT two-player scene tests in `DomeEffectLoadoutTests` verify shared-pool identity,
  P0-then-P1 order and 4-entry capacity, reverse call order, P1 rebind without leaked blocks or
  disruption to an active P0 block, and lazy slot-0 fallback for a plain P0 beside P1; mutating
  `AttachSecondPlayerResupply` back to a private `new WeaponSlots { Port = body.Port }` fails all
  four CONFT two-player tests.

## Open

- Second-player weapon firing dispatch is not implemented in `LevelScene` (`_secondPlayerWeaponInput`
  only polls the special/capture button), so second-player dome firing is not exercised or claimed.
- Assumption: retail clears the whole table once per level start; the port re-runs the loadout
  reset on equip and P1 rebind, so `DomeEffectPool.Release(owner)` drops only that owner's
  entries before allocation. Retail has no per-owner release.
- Block +0x08 (the copy of owner +0x08) is not modelled: the port's control block has no such
  word and no gameplay read of it is known.
- At the pinned base the upkeep already spent from the first kind-13 slot (the Codex partial);
  the slot-0 constant of the pre-partial base is reproduced only by the mutation above.
- The result of the action-0x0D dispatch when the table is full (return 0, no ammo spent)
  follows the existing port branch; its ammo rule belongs to todo 97.
