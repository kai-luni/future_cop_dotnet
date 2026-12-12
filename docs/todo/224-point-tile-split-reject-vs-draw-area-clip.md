## Problem

The point-tile projection of the port rejects a tile as soon as its projected `sx` reaches the width of the
current sub-screen, i.e. `sx >= 0xA0` in a split frame. Retail never tests the sub-screen width there: the
queue-time test is `sx < 0x140` and `sy < 0xF0` regardless of `gPlayerCount`, and a tile that lands beyond
the sub-screen is dropped later by the GPU draw area, which is `0xA0` pixels wide in a split frame.

The visible pixels are the same, but the split-frame counters differ from retail: tiles that should be
queued (and then drawn clipped or not at all) are missing from the port's point-tile list, so
`LastPointTiles` / `PeriodicParticleTiles` under-count against the retail queue, and any later consumer of
those counts (ordering, diagnostics, a golden digest) sees the port's number instead of the retail one.

## Evidence

C, `src/game/renderer-scene/gDrawObjectPointTiles.c` (`func_80044260`), the projection test block
`:216-222` (asm comments of the decompiled function):

```c
".word 0x48087000   /* mfc2       $t0, $14 */\n"
".word 0x3102FFFF   /* andi       $v0, $t0, 0xFFFF */\n"
".word 0x2C420140   /* sltiu      $v0, $v0, 0x140 */\n"
".word 0x10400013   /* beqz       $v0, .L80044560 */\n"
".word 0x00081402   /* srl        $v0, $t0, 16 */\n"
".word 0x2C4200F0   /* sltiu      $v0, $v0, 0xF0 */\n"
```

The low half of `SXY2` is compared against `0x140` (`:218`) and the high half against `0xF0` (`:221`); there
is no `gPlayerCount` branch in this block, and the later `SZ3 < 0x41` test (`:226-227`) is the only other
rejection. The `$s1` node walk has no per-view width either.

C, `src/game/gpu-2d-hud/gSubmitRenderFrame.c:251-261` (note: the file is under `gpu-2d-hud/`, not
`renderer-scene/`), the pass draw area:

```c
    if (gPlayerCount >= 2 || (... arg9 != 0 ...)) {
        ...
        if (arg9 == 0 && gSubScreenActive != 0) {
            limX = 0xA0;
        }
        rect[0] = limX;
        rect[1] = h;
        rect[2] = (arg9 != 0) ? 0x140 : 0xA0;
        rect[3] = 0xF0;
        ...
        gBuildDrawAreaPacket(q, rect);          /* :264 */
```

so pass 0 draws into `[0, 0xA0)` and pass 1 into `[0xA0, 0x140)`: a tile the queue kept at `sx >= 0xA0`
writes no pixel. The port models that clip for its CPU raster path
(`src/FutureCop.View/LevelSceneParticles.cs:341-343`, `Math.Min(pass.ClipX1 - 1, ...)` /
`Math.Max(pass.ClipX0, ...)`).

Port, `src/FutureCop.View/LevelSceneParticles.cs:154`:

```csharp
        if (sx >= width || sy >= 0xF0 || sz3 < 0x41) return null;
```

with `width` = `pass.ClipX1 - pass.ClipX0` (`:221`), i.e. `0xA0` in split and `0x140` solo. The deviation is
documented at `:133-140` and pinned by
`tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:529-532,580-590`
(`SplitPassPointTilesMatchShiftedPassAndClipToDrawArea`, whose `:587-588` asserts
`Assert.Null(LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0x50, 0, 0x200), ofx: LevelScene.SplitOfx, width: LevelScene.SubScreenWidth))`).

## Task

Make the queue-time test the retail one - reject only `sx >= 0x140`, `sy >= 0xF0` and `SZ3 < 0x41` - and let
the existing draw-area clip of the pass drop the pixels a sub-screen does not own, so the split counters
carry every tile retail queues. Keep the solo path byte-identical (`width == 0x140` there). Correct the
deviation comment at `LevelSceneParticles.cs:133-140` and the test comment at
`SplitScreenViewTests.cs:529-532` once the port no longer differs, or keep them and say which part still
differs.

## Acceptance

- A split-frame test with an emitter node whose placed vertex projects to `sx` in `[0xA0, 0x140)` asserts the
  tile is present in `LastPointTiles` (and counted by `PeriodicParticleTiles`) while the rendered frame writes
  no pixel outside `[0, 0xA0)` for pass 0 and none outside `[0xA0, 0x140)` for pass 1.
- The split pixel comparison of `SplitPassPointTilesMatchShiftedPassAndClipToDrawArea` stays green without
  weakening an assertion; only the projection rows that pinned the `0xA0` rejection are replaced by rows that
  pin the `0x140` test.
- A solo frame stays byte-identical (existing solo digests unchanged).
- A mutation that restores the `sx >= width` rejection turns the new count assertion red; prove it, restore
  byte-identically and rebuild.
- Assets suite (and the Gpu suite, since the render path is touched) green with 0 failed and 0 skipped.

## Open

- Whether any retail consumer reads the queued tile count - and would therefore notice the port's different
  count today - is not confirmed in the reference; the counters named above are the port's own diagnostics,
  so the parity gap is in what the port reports, not (so far as the C shows) in what it draws.
- The `Sink` path of `DrawPointTile` (`LevelSceneParticles.cs:324-338`) draws flat triangles without the pass
  clip, so a tile kept at `sx >= 0xA0` would reach the sink; the fix has to clip there as well or the pixels
  would change. Confirm against `gSubmitRenderFrame.c:251-289` before choosing.
