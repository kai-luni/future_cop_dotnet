## Problem

`gUpdatePropTick` spins a linked prop whose +0xDF carries flag 2: it advances the yaw by dt * speed
and rebuilds the matrix every frame. The port's linked-prop tick returns before steering when flag 1 is
clear and never runs the spin block, so the shipped spinning props stand still.

## Evidence

- Original:
  - `gInitObjectFromDef.c:380-383`: tACT +0x40 bit 8 sets `+0xE8 = (st+0x3C * 16 / 300) >> 4`,
    `+0xF0 = st+0x38` and `+0xDF |= 2`.
  - `gUpdatePropTick.c:173-180`: after the flag-4 return, flag 2 does
    `yaw = (yaw + dt * speed) & 0xFFF`, then `gBuildRotationMatrix(timer, 0, yaw)`, reloads and
    transforms the frame vertex into +0x5C, then `goto done` (the animation step `:293-296` still runs).
- Port:
  - `LinkedPropPlacement.Create` sets flag 2 and the speed (`src/FutureCop.Game/LinkedPropPlacement.cs:106-111`).
  - `Tick` returns at `:264` (`(PropFlags & 1) == 0`) and its summary says the spin block "has no port
    counterpart yet" (`:254-259`).
  - The Csac twin does the same (`LinkedTurretPlacement.cs:198-202,354`).
- Shipped census: CW/M4A1 Cact type 6 ids 279, 308, 476, 477 (st+0x40 = 0x08, +0x3C = 2048,
  +0x38 = 0xFFFF). CW/M1A1 Cact type 33 ids 128, 129, 207, 210, 238, 400, 378, 472
  (st+0x40 = 0x08, +0x3C = 2457). No PA record sets the bit.

## Task

Port `gUpdatePropTick.c:174-180` into both linked ticks, in the retail order: after the flag-4 early
return, before the flag-1 gate, still followed by the animation step.

## Acceptance

- Through `LevelScene.AdvanceSoloFrame` on CW/M4A1, Cact 279's yaw advances by dt * 6 per frame
  modulo 0x1000, and its matrix equals `gBuildRotationMatrix(0xFFFF, 0, yaw)` with the +0x5C vertex
  recomputed.
- A queued (0x2D, 0) still freezes it (flag-4 return).
- A non-spin neighbour is unchanged.
- Mutation: removing the spin block turns it red. Restore byte-identically and rebuild.
- Full retail suite green, 0 failed, 0 skipped.
