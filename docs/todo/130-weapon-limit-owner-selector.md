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

## Open

### Exact C vectors, taken from the host suite on 2026-12-03

`tests/host/leaf_hundred_a_harness.c:513-523` (`@leaf 8006BD48`) is the authoritative set. Six
assertions, in order, with `target.unk8` / `target.unk28` seeded so that the two source fields
differ, `control[0xC1]` starting at 0:

| call | expected | what it pins |
|---|---|---|
| `(flag = 0x100)` | `11` | high flag bits are ignored: only `flag & 0xFF` selects `unk28` vs `unk8` |
| `session.reserve_primary = 1`, `(flag = 0)` | `13` | state 1 adds a quarter, and it **rounds down** |
| `(flag = 1)` | `-17` | signed value: `val + (val >> 2)` floors toward negative infinity, not toward zero |
| `control[0xC1] = 0x80`, `(flag = 1)` | `-20` | a **non-zero** control byte (0x80!) switches to the `+0x98` scalar -> state 2 adds a half |
| `session.reserve_secondary = 3`, `(flag = 0)` | `9999` | state 3 is `0x270F` and ignores the base field entirely |
| `session.reserve_secondary = 4`, `(flag = 1)` | `-13` | an out-of-range state falls through unscaled |

Two traps in this table that a port can easily get wrong:

1. The selector is `== 0`, not a sign test and not a small-int test: `0x80` is the *non-zero* branch
   (`gGetScaledWeaponReserveLimit.c:59`). `gSignalFirstTeamRetirement.c:40` reads the same byte as a
   signed team index, so a port that reuses a signed field must still compare against zero.
2. `-17` and `-20` come from arithmetic shift on a **negative** `s16`, so `>> 2` must be a floor
   shift, not a division. In C# `>>` on a signed int already floors, but `(val >> 2)` computed on a
   `byte`/`ushort` widened to `int` would not.

### Where the six cases live in the port today

`src/FutureCop.Game/WeaponPickups.cs:753-759` (`ScaleLimit`) already implements the four `switch`
states, including `0x270F`. What is missing is only the selector: the function takes `Difficulty`
and cannot distinguish `+0x8` from `+0x98`. So the port's own state machine is not the risk — the
plumbing is. A regression test must fail when the selector is replaced by a single scalar, which
means it has to drive two players with different session states through the real call path.

## Status

`IN_PROGRESS (batch/daily-todos-2026-12-04-12)` — the selector itself is ported and tested,
but nothing in production supplies its inputs, so the first acceptance item is not met.

## Implementation

`WeaponPickups.AmmoLimit`/`ReserveLimit` now take `sbyte ownerPort` plus the two session scalars
as optional parameters (`WeaponPickups.cs:418,437`) and select with a signed `== 0`, so `0x80`
takes the secondary scalar. The `@leaf 8006BD48` cases are pinned through the production call
(`WeaponReserveLimitSelectorTests`, 7 tests).

## Open

- **Wiring.** The two production call sites are `AmmoLimit(slots, slot)` (`WeaponPickups.cs:461`)
  and `ReserveLimit(slots, slot)` (`:480`); both take the `ownerPort = 0` default, i.e. a constant.
  The selector must read the owner byte `+0xC1` from the entity control block instead. Until then
  the feature is plumbed but neutral, and only the test sets the state.
- **Two players.** The `AttachSecondPlayer` case (two players with different `+0xC1` bytes getting
  different limits) has no test. Add it with the wiring, in a production path.
