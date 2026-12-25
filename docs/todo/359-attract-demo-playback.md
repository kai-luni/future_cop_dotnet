## Problem

The retail attract mode can play recorded demo input, but the port has no attract entry, DEM loader, decoder or demo mode. The four shipped `.DEM` files are therefore unreachable, and the port has no producer for retail's demo overwrite of both gameplay clocks.

## Evidence

- F2's census (`/home/kai-luni/.hermes/cache/scratch/pkg1229/f2/census.md`) found no port producer: no `D_800A3B00`, `gDemoPlayback`, `gStepDemoInputPlayback`, DEM loader/decoder or attract entry; the only port `Demo` hits are unrelated `DemoShot`/`DemoReel` identifiers.
- Disc: `FILES/DEMO0.DEM` (69,000 bytes), `DEMO1.DEM` (19,328), `DEMO2.DEM` (36,976) and `DEMO3.DEM` (11,568), with directory records `0x11E48`, `0x14BB4`, `0x17A78` and `0x1AC2C` in `FILES/FRONTEND.LST`.
- Retail: `gStepGameplayFrameTime.c:98-107` runs `gStepDemoInputPlayback()` when `gDemoPlayback > 0`, replaces `gFrameDelta` with its result, forces screen state 5 and delta 5 for a negative result, and writes the same new value to both `gFrameTime` and `gGameClock`. pkg-1229's non-demo raw-clock behaviour is separate and already delivered.
- Not yet pinned: the DEM record layout, the attract entry state machine, the playback timer and the input injection point into the normal gameplay frame.

## Task

Pin the retail DEM record and playback path, then port the attract entry, loader/decoder, playback clock and input replay as one production path. Keep the non-demo clock behaviour of the pkg-1229 delivery unchanged. The type-8 model-wave pixel check remains owned by TODO 347.

## Acceptance

- Production-path evidence from the real attract screen into a shipped DEM file, through decoding and playback, into the normal level frame.
- Exact evidence for both clock writes and the negative/end-of-demo state transition; no inferred TV-only claim.
- A regression test on the production path with mutation proof, plus a documented measured negative if any shipped path proves unreachable.
- Kai's visual/gameplay check of the attract screen and recorded demo.
