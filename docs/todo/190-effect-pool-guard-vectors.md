## Problem

The kind-`0x5E` periodic emitter checks both GPU pools before its initial burst. Existing tests do not pin the 50-slot reserve, independent refusal by either pool, or the state updates made by the guard itself.

## Evidence

- C: `src/game/renderer-scene/gGuardEffectPoolMessage.c:36-64` (`func_8003C7B8`) subtracts 50 slots from each pool, rejects message 0 if either remainder is strictly less than the requested count, and otherwise initializes fields from the definition. Message 1 masks `flags0f` with `0x0B`.
- C host: `tests/host/leaf_century_a_harness.c:406-452` (`@leaf 8003C7B8`, `tests/host/leaf_century_a_test.sh`) checks an exact primitive-pool boundary, primitive and packet refusals, the definition-derived fields, and the message 1 mask.
- Port: `src/FutureCop.Game/PeriodicParticleEmitter.cs:600-617,629-649` calls `GuardEffectPoolMessage` from `OnMessage`. The outer handler uses its own return convention and clears `Unk0C`/`Unk16` after an admitted initial burst. `git grep -nE '8003C7B8|GuardEffectPoolMessage|PrimPoolFreeSlots|PacketPoolFreeSlots' -- tests` has no matches.

## Task

Transfer the harness boundary, initialization and mask cases. Use `OnMessage(0)` to verify admission; test guard-only state through a narrow internal seam, not by expecting intermediate values after the outer handler clears them. Leave message 10 and parent counters out of scope.

## Acceptance

- With both pools at 100 free slots, a request of 50 succeeds; a request of 51 fails for each pool independently. An admitted burst increments `BurstCountTriggered`; refusal does not. Replacing `<` with `<=`, reducing the margin to 49, or removing either check fails.
- At the guard boundary, the harness definition words `0x4000`, `0x8000`, `0x400` initialize `Unk16`, `Unk04`, `Unk0C`, and `IntervalTicks` to `75`, `150`, `75`, and `75`, respectively, and clear `Flags0F`. Message 1 turns `0xFF` into `0x0B`. Keep `OnMessage` wired to the same guard and cite `func_8003C7B8`.
