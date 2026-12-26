## Problem

Kai (playtest, 2026-12-24): does the Sky Captain ever come back in Precinct Assault? He saw the
captain destroyed once and then no second one; retail behaviour is not established yet.

## Evidence

- The existing port path already contains the rearm, including the state-5 message-4 gate in
  `src/FutureCop.View/LevelSceneSkyCaptain.cs:733-735` and signed timer subtraction/rearm at
  `:778-783`. No production fix was made in this attempt.
- In the shipped CONFT 1P session, round/difficulty 0, the actual primary weapon and lock kill
  the id-287 Captain on patrol; `SkyCaptainPaHealthRearmTests.SoloConftPrimaryHitAndCorpseCountdown`
  keeps the walker aimed at the moving patrol for deterministic targeting, but injects no hit,
  death state, timer or lock. Production then reaches state **5** after the tumble and impact,
  with health **-1**, hidden, and timer **2095**. After 418 more solo frames the timer is **5**
  and state is still 5; the 419th rearms state **1**, health **250**, visible at home, with
  session word E0 **9**, and the Captain flies away again.
- Retail `gHandleTumblingFlyer.c:74-90` enters the type-`0x25` tumble;
  `gUpdateHoverEnemy.c:247-275` assigns `(10 - k) * 150 + 600` ticks on impact and enters
  state 5. For round word `k=0` this is **2100**; the impact frame's message 4 consumes 5,
  leaving **2095**. `gHandleStrategicDroneMessage.c:148-161` gates on state 5, subtracts frame
  delta and checks the signed 16-bit result before `gRearmDroneWander.c:128-160` restores
  health, home and initial state. The random-derived value in `gInitStrategicDrone.c:198`
  is the AI threshold, **not** this corpse timer. Source-based C arithmetic and this production
  trace agree for the measured session; this is not a direct retail-device playtest.
- Reproduce with `SkyCaptainPaHealthRearmTests.SoloConftPrimaryHitAndCorpseCountdown` under
  `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, and
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. The shared retail CONFT.MIS SHA-256 is
  `d0e32fdf3221bd3d87de036218a2477ab7b0d096bbc28497eb98b35e3cf9876e`. From the worktree root,
  build `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` then run
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter FullyQualifiedName~SkyCaptainPaHealthRearmTests --logger 'console;verbosity=detailed'`.

## Status

- Engineering comparison: **measured agreement** for the CONFT round-0 case above; the Captain
  returns in the production simulation. This does not establish every map or match outcome.
- Kai's gameplay acceptance remains **open**; no device/window playtest is claimed.

## Task

Settle the question by measurement, not opinion: trace the death -> corpse timer -> rearm path on
a shipped Precinct Assault map through the production session, and compare the port's timer and
`unkFA` gate with the C. If the captain is meant to return and the port skips it, port the missing
arm with C citations; if retail also leaves it away for good, record the negative with the cited
lines and the measured state.

## Acceptance

- A measured answer naming `file:line` for the gate and timer in both trees, plus the observed
  state in the production path (captain returns / stays dead) with the numbers.
- If a fix is needed: a production-path regression test with mutation proof (arm disabled -> RED,
  restored byte-identically -> GREEN, rebuilt).
- Kai's gameplay check: state clearly whether the captain returns in a normal Precinct Assault
  match, matching retail.
