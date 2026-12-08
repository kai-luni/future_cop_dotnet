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
