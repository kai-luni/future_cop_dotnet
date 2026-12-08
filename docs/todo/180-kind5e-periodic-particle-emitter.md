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

## Progress (second worker, on top of draft aad6a68)

### Implemented (draft preserved, no replacement)

- `src/FutureCop.Game/PeriodicParticleEmitter.cs`: `Allocate` (`func_800447F0`), `Setup`
  (`func_80043430`), `OnMessage` (`func_80044610`), `AdvanceFrame` (`func_8003F2AC` /
  `func_8003CAE4` / `func_800441DC`), `RetireOwner`, `FreeEmitter`.
- `src/FutureCop.Game/SpawnTableFactory.cs`: one emitter per created `0x5E` object, failed
  constructor rejects the spawn (no object, no creation sound).
- `src/FutureCop.View/LevelSceneParticles.cs`: scene registration, per-frame step and the
  point-tile pass; `PeriodicParticlesDisabled` is the port-only whole-feature switch.
- `LevelScene.cs` / `LevelWeapons.cs` carry the draft wiring (reserved for serial integration).

### Proven by `PeriodicParticleEmitterTests` (27 cases)

- `@leaf 800447F0` (`leaf_hud_r3_harness.c:219-339`): alloc failure (one `0xAC`/tag-1 request,
  no setup, no free), setup failure (the allocated block freed once, period/phase/update untouched),
  success (update = `D_80044610`, period = basePeriod, phase 0, definition forwarded), doubling
  for `0x30`/`0x10`/`0x20` and none for `0x08`/`0x40`, and the `u16` store of `0x8001 << 1`.
- `@leaf 80043430` (`leaf_runtime_harness.c:1753-1882`): burst pulled to capacity, the field
  copies, `unk72 = (-50 << 12) / 100`, `+0x76..+0x7A` from the rotation matrix with
  `(unk3E, -unk40, 0)`, the `0x1C` free list, `-1` capacity mapping, the `0x2BC` cap, zero and
  negative capacity failing after the motion init only, low-detail halving from 11, a failed pool
  allocation stopping before the colour rates, and the secondary pool. The leaf's callee order
  check is not observable through the port (no call log) and is not transferred.
- Authored kind `0x5E` through `SpawnTableFactory.SpawnTypeAtOwner` and
  `AdvanceFrame(RetailClock.TicksPerFrame)`: exactly one emitter and one creation sound per
  created object, `period` plain or doubled, the initial burst of `unk34` particles, periodic
  bursts every `(unk2A * 75) >> 10` ticks (`unk28 = 3` gives two: the counter reaches `-1` before
  the `unk07 >= 0` test, `gStepSpawnNodeTimers.c:73-90`), retirement once the bursts and the
  `(unk20 * 300) >> 16`-tick particles are spent, and owner retirement (message 7, no further
  bursts, immediate with `+0x32` bit `0x1000`).
- Shipped CONFT replay (port-only scene test): the replay's weapon fire creates the `0x5E`
  emitters (column `0x15`, bank 1, cell `+0x28 = -1`, single burst), the scene queues their point
  tiles and retires them once drained.
- Whole-feature-disable control: with `PeriodicParticlesDisabled`, CONFT and OVMP reproduce the
  pre-todo-180 raster digests exactly at frame 0 and frame 120.
- Mutation control: disabling `RegisterPeriodicEmitter`, `QueuePeriodicParticles` or
  `AdvancePeriodicEmitters` each fails the scene test with its own message.

### The five raster regressions are isolated, not resolved

`LevelSceneRasterGoldenTests` keeps five red cases, all CONFT frame-120 digests (`LevelSceneRgb`
zone 0, `WithoutTextureAnimations` zone 0, `WithoutTheSemiBlend` zone 0, both
`WithoutTheSceneProps` variants); every frame-0 digest and the OVMP zone-3 digests pass. The
control above shows the whole difference is the point-tile pass on the emitters the replay's
weapon fire spawns (28 emitters, 66 tiles at frame 120). No golden is updated: the expected
primitives and pixels are not independently derived from the original yet.

Points for the draw-path comparison against `func_80044260` (`gDrawObjectPointTiles.c`):

- With `flags1A & 0x100` the original projects from the `func_8003D9C4` mesh-slot position minus
  the view anchor and culls on `func_8001A100 > 0x1FFFF`; the draft measures the emitter position
  against `MechWorld` with the same `0x1FFFF` magnitude but a different reference point.
- Blend selection: the original emits a `0x62` tile with a draw-mode word `0xE10006A0` for
  `flags8D & 0x10`, `0xE1000680` for `flags8D & 0x20`, no draw-mode word for `flags8D & 0x08`,
  and a `0x60` tile otherwise. The draft treats any of `0x38` as semi-transparent and only `0x10`
  as additive, which follows the port's existing `PackTpage` bit layout; under the GPU's layout
  (`ABR` at bits 6-7) the two draw-mode words select the same mode. Unresolved.
- The screen cull (`0x140`, `0xF0`, depth `>= 0x41`) matches. `DrawPointTile` does not honour the
  port-only `SemiBlendDisabled` switch; doing so would not change the red cases either way.

### Open

- Derive the expected frame-120 primitives/pixels for CONFT from the original draw path, then
  update the five goldens.
- Review the reserved wiring in `LevelScene.cs` (`OnPeriodicEmitterSpawned` hook, the
  `AdvancePeriodicEmitters` call, `QueuePeriodicParticles` in the draw queue) and
  `LevelWeapons.cs` (`SyncPeriodicEmitters`) during serial integration.
