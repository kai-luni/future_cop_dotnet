## Problem

Kind `0x5E` of the `D_800A7040` table is the periodic particle emitter. The port's spawn gate
accepts the kind and then produces only a sound: no emitter object is allocated, nothing ticks it,
and no particles appear. The disc has 431 such records, 30-33 in every mission archive.

## Evidence

- C: `src/game/gameplay-ai/gSpawnObjectFromTable.c:325-326` dispatches kind `0x5E` to
  `gAllocPeriodicParticleEmitter` (`func_800447F0`),
  `src/game/renderer-scene/gAllocPeriodicParticleEmitter.c:48-66`: `gAllocMemory(0xAC, 1)`, free
  and return 0 when `gSetupParticleEmitter` fails, otherwise set `update = D_80044610`,
  `period = basePeriod` (doubled while `flags8D & 0x30`), `phase = 0`. The setup half is
  `gSetupParticleEmitter` (`func_80043430`), `gSetupParticleEmitter.c:115-130` onward: the
  `0x2BC` limit, `unk36 = -1` mapping to `unk34`, the `0x1C`-stride free list and the matrix
  fields.
- C host: `tests/host/leaf_hud_r3_harness.c:219`, marker `@leaf 800447F0`, pins the allocation
  failure, the setup-failure free-and-return-0 and the success initialisation.
  `tests/host/leaf_runtime_harness.c:1753`, marker `@leaf 80043430`, pins the clamping and pool
  layout of the setup half.
- Shipped data (this checkout's disc): kind `0x5E` appears 431 times across 14 PA/CW archives —
  `CONFT.MIS` 30, `HK.MIS` 30, `JOKE.MIS` 30, `OVMP.MIS` 30, `SLIM.MIS` 30, `LAX1.MIS` 31,
  `LAX2.MIS` 33, `M1A1.MIS` 31, `M2C.MIS` 31, `M3A.MIS` 31, `M3B.MIS` 31, `M4A1.MIS` 33,
  `OV.MIS` 30, `UN.MIS` 30.
- Port: `src/FutureCop.Game/SpawnTableFactory.cs:189` lists `0x5E` in the accepted kind set, and
  `:190` then only records a `SpawnedTableObject`; the creation sound is the sole consumer
  (`SpawnCreationSound.cs:14`, the only place `func_80043430` is even named).
  `git grep -nE '800447F0|80044610|PeriodicParticle' -- src tools tests` returns nothing, and
  `git grep -n '0x5E' -- src/FutureCop.View` finds no consumer either. The existing emitter code
  (`BeamGeometry.cs`) is the kind-`0x57` ribbon emitter, a different constructor.

## Task

Port `func_800447F0` and the setup half it depends on as a periodic emitter object with its own
update entry, allocate one per created `0x5E` object, drive it from the production per-frame step,
and retire it with its owner. Keep the creation-sound wiring untouched.

## Acceptance

- Reproduce the `@leaf 800447F0` cases (alloc failure, setup failure with the single free, success
  with and without `flags8D & 0x30`) and the `@leaf 80043430` clamping cases.
- Create a real `0x5E` record through the production spawn path and assert one emitter exists with
  `period` equal to the doubled or plain `basePeriod`, then step enough frames for one period and
  assert the emitter produced particles and eventually retired.
- The base fails: no emitter is allocated for any kind-`0x5E` spawn.
