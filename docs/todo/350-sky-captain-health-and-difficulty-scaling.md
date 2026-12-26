## Problem

Kai (playtest, 2026-12-24): the Sky Captain in Precinct Assault feels like it has far too little
life and dies too fast.

## Evidence

- Current base `c380435`: `StrategicDroneInit.Apply` (`src/FutureCop.Game/StrategicDrone.cs:49-76`)
  already implements the two health-scaling arms. The previous grep finding that no scaling existed
  is stale; no production fix was made in this attempt.
- Measured solo PA CONFT, round and difficulty 0, started through the production frontend:
  the load walk selects type `0x25`, id 287, header `0x18AA98`, tACT `0x18AB28`.
  Its raw signed health at file offset `0x18AB48` is **1000**. Retail
  `gInitEntityBase.c:130,134` initializes both health words from record +`0x18`;
  `gInitStrategicDrone.c:180-187` computes `1000 - ((7 - 0) >> 1) * (1000 >> 2)` =
  **250**, copying it to current health. The production body and target both start at **250/250**.
- The actual selected primary has section 63, record `0x17B9E0`, direct-hit amount at
  `0x17B9F0` = **1**, action `0x0A`, and radial amount 0. On an unobstructed lock onto that
  Captain, retail `gBeamPartUpdate.c:352-385` passes that amount to message 14 and
  `gApplyEntityBaseDamage.c:87-103` subtracts it: **250 -> 249**. The production trigger,
  lock, beam, and body show the same transition. This is an agreement for this weapon and
  session, not a claim about all weapons or every difficulty.
- Reproduce using `SkyCaptainPaHealthRearmTests.SoloConftPrimaryHitAndCorpseCountdown` with the
  retail environment (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`). CONFT.MIS SHA-256:
  `d0e32fdf3221bd3d87de036218a2477ab7b0d096bbc28497eb98b35e3cf9876e`. From the worktree root,
  build `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` then run
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter FullyQualifiedName~SkyCaptainPaHealthRearmTests --logger 'console;verbosity=detailed'`.

## Status

- Engineering comparison: **measured agreement** for the CONFT round-0 case above; no code
  divergence established. Existing isolated scaling tests also cover `w=0,4,6,9`, but are not
  additional shipped-session damage measurements.
- Kai's gameplay acceptance remains **open**; no claim of longer survival is made.

## Task

Measure before fixing: build the shipped Precinct Assault captain through the production path and
compare max health, current health and damage per hit against `func_800331CC`. If the difficulty
scaling (`gInitStrategicDrone.c:180-197`) or the base health is missing or different, port it with
C citations. If nothing diverges, record the negative with the measured numbers. Do not touch the
Crime War Sky Captain path or the drone strategy tick beyond what the measured divergence needs.

## Acceptance

- Either the port applies the original health computation with cited `file:line` and a regression
  test on the production spawn path (mutation proof: arm disabled -> RED, restored byte-identically
  -> GREEN, rebuilt), or a measured negative naming the exact C lines, the shipped record and the
  numbers that show retail and port agree.
- Kai's gameplay check: the captain survives noticeably longer in Precinct Assault at the same
  difficulty.
