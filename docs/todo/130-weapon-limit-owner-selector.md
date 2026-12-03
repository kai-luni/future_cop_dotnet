## Problem

`gGetScaledWeaponReserveLimit` (`func_8006BD48`) selects *which* session scalar scales a
weapon counter from a per-player control byte, so the two players of a co-op session can be
scaled differently. The port scales with a single difficulty value, so the slot-dependent
selector is missing and both players always share one limit.

## Evidence

- Retail: `src/game/gameplay-ai/gGetScaledWeaponReserveLimit.c:56-79` —
  `val = flag & 0xFF ? tgt->+0x28 : tgt->+0x08`, then
  `*(s8 *)(obj->ctl + 0xC1) == 0 ? state = gGameSession->+0x8 : state = gGameSession->+0x98`,
  and only then `0` leaves `val`, `1` adds a quarter, `2` adds a half, `3` sets `0x270F`.
- The two selectors are not the same field: `+0xC1` is the owner/port byte
  (`src/game/gameplay-ai/gSignalFirstTeamRetirement.c:40` reads it as the signed team index,
  `src/game/boot-frontend/gSetEntitySmallRumble.c:21` as the port index), while `+0x8` and
  `+0x98` are two distinct session scalars.
- Port: `src/FutureCop.Game/WeaponPickups.cs:401-414` — `AmmoLimit`/`ReserveLimit` both call
  `ScaleLimit(word, Difficulty)`; `ScaleLimit` at `:753-759` implements the four cases but has
  no selector input.
- Port plumbing that would carry it: `WeaponSlots.Reset(..., int difficulty)`
  (`src/FutureCop.Game/WeaponSlots.cs:67`) and `LevelWeapons.Equip(slotIds, difficulty)`
  (`src/FutureCop.View/LevelWeapons.cs:235`) take one scalar for the whole block.
- C host coverage is green and pinned:
  `tests/host/leaf_hundred_a_harness.c:514-527` — `@leaf 8006BD48` asserts a high-bit flag is
  ignored, the quarter bonus floors, the signed alternative uses floor quarter, a non-zero
  controller byte selects the half bonus, `9999` overrides the base field and an unknown mode
  falls back to the unscaled alternative.
- Test absence proof: `rg -n 'ReserveLimit' --glob '*.cs' tests` returns nothing, so neither
  the selector nor the signed floor behaviour is pinned in the port.

## Task

1. Carry the selector through instead of one difficulty: the limit functions must take the
   owner/port byte and the two session scalars, and pick `+0x8` or `+0x98` from it exactly as
   the C does. Keep the existing public shape working for the single-player call sites.
2. Port the signed floor behaviour (`val >> 2` on a negative value rounds toward negative
   infinity, so `-17` from `-13`) and the `0x270F` override verbatim.
3. Add a regression test with the C host's own cases: flag high bits ignored, quarter bonus
   rounds down, `-17` for the signed alternative, `-20` once the controller byte is non-zero,
   `9999` unlimited, unknown mode unscaled. Feed the values through the production limit call
   used by the resupply path, not through a test-only helper.
4. Only claim the 2-player case with a test that actually attaches a second player
   (`LevelScene.AttachSecondPlayer`) and shows the two players getting different limits.

## Acceptance

- The selector is read from the entity control block, not from a constant.
- All six C host cases pass in the port test.
- Removing the selector (falling back to one scalar) makes a test fail.
- Full `.NET` retail suite green.
