## Problem

The port has no consumer for the `+0xC` command opcodes `0x29..0x2D` that retail's
`func_8002CB20` (`gDispatchModelVariantCommands.c`) applies in the linked-prop tick. A shipped or
edited scene that writes those opcodes therefore changes nothing in the port, while retail changes
the prop's kind/mode and can end the prop tick early.

**Correction (2026-12-03):** the earlier wording said "a type-8 prop". That is wrong.
`gGetEntityHandlerForType.c:64-68` routes types **6, 8, 30, 33 and 36** to
`gHandleLinkedPropEntity` (`func_8002D664`), whose message-6 tail calls `gUpdatePropTick`
(`func_8002CC30`) and therefore `gDispatchModelVariantCommands`. The port only ever gives the
opcodes to the type-8 gun, so the reachability question covers all five types, not one.

## Evidence

- `src/FutureCop.Game/LinkedTurretPlacement.cs:242-246` records the gap in a doc comment: opcodes
  `0x29..0x2C` write kind/mode at `+0xDC`/`+0xDE`, opcode `0x2D` sets flag bit `0x04` at `+0xDF`.
- Retail dispatch site: `gUpdatePropTick.c:170` runs the queue before the `+0x28` model guard at
  `:171`; the handler is `gDispatchModelVariantCommands.c`.
- The port's only `+0xC` consumer is `EnemyAttackScheduler.ApplyCommands` (`8005FFB8.c`), which
  handles opcodes `0x1E..0x26` only. The `0x2E` model swap is out of scope: it applies only when
  `unk16 == 0x1E`, which a type-8 gun never is.
- No board entry existed for this gap; the finding came out of the PR #37 review at `87ddbeb`.

## Task

Audit, then port only what the original actually does:

- Read `gDispatchModelVariantCommands.c` and establish what `0x29..0x2D` write and which readers
  consume the fields afterwards (`+0xDC`, `+0xDE`, flag `0x04` at `+0xDF`).
- Determine from the shipped CONFT records and the mission command streams whether any type-8 prop
  actually issues those opcodes. Record the search forms and the result: a grep for the literal
  offset alone is not evidence.
- If the opcodes are reachable, implement the handler on the port's prop tick, including the early
  return for flag `0x04`, and cover both a field write and the early return with regressions driven
  through `LevelScene.AdvanceSoloFrame`. If they are provably unreachable for type 8, document that
  in the doc comment with the addresses checked instead of writing dead code.

## Acceptance

- The `## Open` section of the delivered change names the retail addresses read, the readers of
  `+0xDC`/`+0xDE`/flag `0x04`, and the shipped-data search that decided reachability.
- If implemented: a regression fails when the opcode handler is removed and another fails when the
  flag-`0x04` early return is removed; both run through the production tick.
- The full retail suite is green with no skips and no weakened assertions.

## Open

The reader side is already established by a research pass on this head, so the audit does not have
to repeat it; only the reachability question remains:

- Writers: `gDispatchModelVariantCommands.c:72-78` for `0x29..0x2C`, `:79-84` for `0x2D`.
- Readers of the kind/mode bytes: the steering half of the prop tick only - `gUpdatePropTick.c:195`
  (`gFindTargetEntity(self, mode, type, ...)`) and the `mode == 0` "face backwards" branch at
  `:188`.
- Reader of flag `0x04`: `gUpdatePropTick.c:173`, which jumps to the end of the steering block. It
  is **after** the scheduler step at `:172` and does not stop the animation step at `:293-296`, so
  the flag ends the turret's aim tracking, not the whole tick. An earlier version of this entry
  said "before the scheduler steps"; that was wrong.
- No fire visual is gated on any of those fields: the muzzle transform
  (`gFireEntityWeapon.c:191`), the projectile spawn (`:414-416`), the secondary column
  (`:431-441`) and the fire sound (`:452`) read only the attack def and the slot.
- Shipped type-8 reachability audit: decoded both operand-stack seeds at authored record, load and
  timer script entries across 15 MIS and 4 DEM files, tracing RPNS opcodes 56–58 (`func_80069D68`)
  and checking an overinclusive set of entry offsets separately. The four authored in-range sends
  are all `0x2D`: M3B PCs 507/792 (tag 55), M4A1 PC 339 (tag 163) and PC 1408 (group 32). Neither
  mission has a matching type-8 receiver; group 32 resolves to type-6 records 396/421 and type-20
  record 399. Entries starting mid-instruction are not authored sends.
- Receiver walks: `0x8004DD08`, `0x8004DD94` and `0x8004DE20` read tag/group/team respectively.
  Checked spawn writes in `func_8002A5F4`, the capture-objective team write in `func_8002D1A0`, and
  direct callers of the `func_8004DA84` command producer. `func_8004DB74` retries the same pointer.
  No shipped type-8 path was found; do not port the handler here for edited missions or type 6.

## Open

### Retail semantics, read from the asm on 2026-12-03

`asm/us/main.s:34364-34428` (`func_8002CB20`, `nonmatching` at 0x110 bytes) decodes as:

- Loop over the four `{u8 op, u8 arg}` slots at `+0xC` (`lbu 0xC($s1)`, stride 2), ending on `op == 0`.
- `0x29..0x2C` -> `.L8002CB80`: `sb (op - 0x28), 0xDE($s0)` and `sh arg, 0xDC($s0)`, i.e. variant
  1..4 at `+0xDE` and `arg` as a signed halfword at `+0xDC`. Then `func_8002A5B4` removes the slot
  **without advancing the loop index** (`a1 = $s2`), so the next entry shifts into the same slot.
- `0x2D` -> `.L8002CB8C`: `arg != 0` clears bit 2 (`andi 0xFB`) from `+0xDF`; `arg == 0` sets it
  (`ori 0x4`).
- `0x2E` -> `.L8002CBBC`: only if `+0x16 == 0x1E` and `arg < 4`, calls
  `func_80013AF0(obj + 0x28, obj->unk108[arg], obj->flags)`.
- Any other opcode falls through `.L8002CBF0`/`.L8002CBF4`, advances the slot and `i++`.

Order inside the tick is confirmed: `gUpdatePropTick.c:170` calls the dispatcher **before** the
`if (!self->model) return 0;` guard at `:171` (`asm 0x8002CC58` vs `0x8002CC60-68`), and the
`+0xDF & 4` test at `:173` is what can end the tick early.

Init: `gInitObjectFromDef.c:357-405` never sets bit `0x04`; it copies `0x10`, `0x08`, `0x01`,
`0x02`, `0x20`, `0x40` from `st->unk40`, and seeds `+0xDE`/`+0xDC` from `st->unk35`/`st->unk36`.

### Shipped-data reachability

Across all 19 shipped `.MIS`/`.DEM` files there are exactly four authored in-range sends, all of
them `0x2D`, and none of them targets a type-8 record:
`CW/M3B.MIS` PCs 507 and 792 (tag 55 -> type 6), `CW/M4A1.MIS` PC 339 (tag 163 -> type 6), and
`CW/M4A1.MIS` PC 1408 (group 32 -> `hid=396 type=6`, `hid=399 type=20`, `hid=421 type=6`).
So the opcodes are shipped-reachable on **type 6**, which is one of the five types that reach
`gUpdatePropTick`. The todo's original "type 8" framing hid this.

### Open questions for whoever implements this

- The port has `PropFlags` (`LinkedTurretPlacement.cs:59`) with readers at `:277`, `:281`, `:289`,
  `:318` for bits `1`, `0x10`, `8`, `0x40` — **no reader for bit `0x04`**, and no `+0xDC`/`+0xDE`
  equivalent (no variant/kind/mode field on the placement). Writing the opcodes without adding
  those readers would be a write nobody reads, which the acceptance explicitly forbids.
- What `+0xDC`/`+0xDE` actually drives downstream is still **Unknown** in the C itself
  (`gDispatchModelVariantCommands.c` says so under `@par Unknown`). Only one reader is attested:
  `asm 0x8002E85C` (`lbu 0xDC($s1)`) in a different cluster. That reader must be identified before
  a ported field can be called parity rather than a guess.
- Type 6 is a `gHandleLinkedPropEntity` type in retail, and the port models type 8 as
  `LinkedTurretPlacement`. Whether the port has a type-6 equivalent with a `+0xC` queue at all is
  unchecked and decides whether this todo needs the handler everywhere or only on one type.
