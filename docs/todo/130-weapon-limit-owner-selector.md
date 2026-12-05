## Problem

`gGetScaledWeaponReserveLimit` (`func_8006BD48`) selects *which* session scalar scales a
weapon counter from a per-player control byte, so the two players of a co-op session can be
scaled differently. The port scales with a single difficulty value, so the slot-dependent
selector is missing and both players always share one limit.

## Status

Done on `task/1205c-130b`: the selector is carried through `WeaponSlots.Port` (+0xC1) and the two
session scalars of `WeaponPickups`; the six host vectors and the two-player case are pinned.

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

## Done

- `src/FutureCop.Game/WeaponSlots.cs`: `Port` (s8, +0xC1) is the player slot / controller port byte
  the limit call reads (800579D4.c:188-191 gives P2 index 1).
- `src/FutureCop.Game/WeaponPickups.cs`: `Difficulty` is session +0x8 and
  `SecondaryDifficulty` session +0x98 (both boot to 1, gGameMain.c:205-206); the constructor and
  `FromMission` take the second scalar as an optional trailing argument, so every existing call
  site is unchanged. `ScaledLimit(slots, slot, flag)` ports func_8006BD48:53-77: low byte of the
  flag selects +0x28 over +0x08, `Port == 0` selects +0x8 over +0x98, and the switch keeps the
  arithmetic shift and `0x270F`. `AmmoLimit` / `ReserveLimit` are its flag 0 / flag 1 wrappers, so
  the refills and the payload path read the selector.
- `tests/FutureCop.Assets.Tests/WeaponPickupTests.cs`: `ScaledLimitFollowsTheCHostVectors` runs the
  six assertions of `leaf_hundred_a_harness.c:516-525` through `ScaledLimit`, `ReserveLimit`,
  `RefillAmmo` and `RefillReserve`; `ZeroPortByteKeepsTheFirstPlayersSessionLevel` pins the
  zero-compare (0, 1 and -1); `AttachedSecondPlayerScalesItsLimitsWithTheSecondSessionLevel`
  attaches a partner through `LevelScene.AttachSecondPlayer` and shows 7500 vs 9000 for the same
  CONFT record.
- Mutations: collapsing the selector to `Difficulty` fails 3 tests; replacing `== 0` with `> 0`
  fails 13.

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

### Remaining after the port

- `WeaponSlots.Reset` (gResetPlayerWeaponLoadout) also selects +0x8 / +0x98 by the +0xC1 byte in the
  C; the port keeps taking one explicit difficulty there because its callers own the loadout choice.
- `LevelScene` builds its own pickup field with the boot scalars (1, 1) and the second player has no
  ported weapon control block yet; the two-player test therefore supplies P2's block with the port
  byte of the attached body.
