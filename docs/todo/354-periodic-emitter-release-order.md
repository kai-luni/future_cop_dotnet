## Problem

A retired kind `0x5E` emitter can report zero live particles even if its secondary buffer was never released or its blocks were released in the wrong order. The missing regression is on successful teardown, not allocation failure or render-pool headroom.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_hw_free_b_harness.c:1565-1597` (`test_800427E8`, `@leaf 800427E8` → `gFreeEmitterObject`) records pointer order and signed counter subtraction. `src/game/memory-resources/gFreeEmitterObject.c:33-41` subtracts `+0xA4`, frees optional `+0xA8`, then `+0x6C`, then the object.
- `src/game/renderer-scene/gSetupParticleEmitter.c:144-145` and `src/game/renderer-scene/gSetupParticleEmitter.c:208-212` select the extra allocation when burst count is below capacity. `src/game/renderer-scene/gHandlePeriodicEffect.c:68-89` routes message 10 to teardown.
- Port `5dcd5de9b63355626f956ba55cbe8dfc70848211`: `src/FutureCop.Game/SpawnTableFactory.cs:818` supplies the allocator and shared pool. `src/FutureCop.Game/PeriodicParticleEmitter.cs:511-529` builds the buffers. `src/FutureCop.View/LevelSceneParticles.cs:62-84` advances emitters; `src/FutureCop.Game/PeriodicParticleEmitter.cs:1008-1019`, `src/FutureCop.Game/PeriodicParticleEmitter.cs:721-723` and `src/FutureCop.Game/PeriodicParticleEmitter.cs:779-799` take the retirement path and call the allocator.
- `git grep -nE '800427E8|gFreeEmitterObject|FreeEmitter\(' -- tests` exits 1. In `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs:92-142` the free log covers construction; `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs:460-483` checks owner retirement, timing and the final total, not the freed identities.

## Task

Extend the existing factory fixture with an observing `IPeriodicEmitterMemory` that returns real emitter and node allocations. Capture their identities and the shared live count at each free. Keep the production setup, burst, owner retirement and frame dispatch intact.

## Acceptance

- Use normal detail, owner flag `0x1000` at `+0x32`, and positive burst/capacity pairs `5/40` and `5/5`. Verify the initial burst and presence/absence of the secondary block. Retire the owner and advance the first retirement frame, not a direct call to `FreeEmitter`.
- With a second live emitter sharing the pool, verify the first free already sees only the survivor's contribution. Require exactly `[secondary, primary, emitter]` or `[primary, emitter]` by identity. No release of the survivor. Do not inject a negative active count: the harness's `40 - (-5)` case is C-only unless a real producer is shown.
- Run the cited C harness and managed tests. Reverse the two buffer frees to make the two-buffer case fail; restore byte-identically, rebuild and pass both cases.
