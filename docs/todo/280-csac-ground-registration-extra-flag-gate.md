## Problem

The Csac class-5 ground-object registration accepts `0x4000` in two flag words, while retail tests only
the `+0x118` rail flag word. Reviewer note carried from package 1219.

## Evidence

- C: `src/game/gameplay-ai/gInitRailMoverEntity.c:124-126` — `if (self->flags & 0x4000)
  gRegisterGroundObject(self, 0);`; asm `asm/us/main.s:46711-46717` (`8003799C lw $v0, 0x118($s1)`,
  `andi 0x4000`, `jal func_8006314C`) reads only `+0x118`.
- Port: `src/FutureCop.Game/CsacUnitSpawner.cs:1546-1556` registers types tank/20/26/heavy-tank when
  `(unit.Flags & 0x4000) != 0 || (unit.RailMover?.Flags & 0x4000) != 0`; `unit.Flags` is the record
  flag word (`:189`, `record.Flags & 0xFFBFFFFF`), not `+0x118`. The comment at `:1543-1545` says the
  extra arm exists only because `GroundObjectRegistrationTests` (`:105-152`, `SpawnRail(spawner, model,
  0x4000)`) builds synthetic records without a `+0x34` flag.
- Unpinned: whether any shipped Csac record of those types sets `0x4000` in the record flag word while
  its `tACT +0x34` word lacks it (census over CW/PA `.MIS` Csac records). If none does, the divergence
  is latent and the fix is test-only plus the gate.

## Task

Take the census, then drop the record-flag arm so the gate reads only the `+0x118` rail flag word, and
move `GroundObjectRegistrationTests` to records that carry `0x4000` at `+0x34` (through the real
loader), without weakening its assertions.

## Acceptance

- Census command and per-file counts recorded.
- A regression with a record carrying `0x4000` only in the record flag word asserts no registration;
  red with the `unit.Flags` arm restored (mutation), green after restore and rebuild.
- `GroundObjectRegistrationTests`, `GroundObjectQueryTests` and the full retail Assets suite green,
  no skips.
