## Problem

Pressing the purchase button for a small aircraft in Precinct Assault produces no observable purchase or launch.

## Evidence

- Kai reported this while accepting the playtest of PR #52 (`ff3104f`). The map, faction, credits, and player mode at the failed purchase were not recorded. No root cause has been established.
- On CONFT, `PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought` identifies the P1 base helipad as Cact 106 and verifies a one-credit purchase and Csac 34 spawn via `TryTriggerPad`. That test calls the pad directly; it does not show that the button reaches that pad in the window or that the aircraft is visible after launch.
- Distinct from todo 157: here the reported purchase control is present, but pressing it has no effect.

## Task

Reproduce the failed purchase through normal Precinct Assault input with sufficient credits, identify the corresponding retail pad and gates, and trace the press, debit, spawn and visible launch. Fix the verified broken stage without weakening the original restrictions.

## Acceptance

- On the affected pad, a valid purchase press debits the correct bank once and launches the expected small aircraft visibly in the normal game. Merely standing on the pad does not buy it if the original requires a press.
- A regression exercises the real host input and scene path and fails without the fix. Confirm the result in a running-window playtest.

## Implementation

### Root cause (C reference, verified file:line)

Retail never stores a map zone's raw script offset. `gLoadQueuedAssets.c:145-147` adds
`gRequestOffsetBias` to the request's `+0x24`, `+0x28` and `+0x2C` words before the tag switch, and
the `RPNS` request sets that bias to the pool base (`gRegisterResourceWithBias.c:29`,
`gRequestOffsetBias = *value`). The zone loader then copies the rebased word into the node
(`gLoadMapZone.c:115`, `node->f18 = obj->f24`), so `if (node->script != 0)`
(`gTestMapZoneTrigger.c:106`) tests an absolute pointer and stays true even for a raw offset of 0 -
the pool base is never 0. In `CONFT.MIS` the `RPNS` chunk is the first chunk, so the base is set
before any `Cact` loads.

`Cact 106` (the P1 base helipad, flags `0x06`, target id 12) is the only type-95 zone in `CONFT.MIS`
whose `+0x24` is 0, and pool byte 0 is the P1 helipad purchase script (sfx 63, one point,
`SPWID` of Csac 34). The port kept the *raw* offset in `PurchasePad.Script0Offset` and applied the
retail non-zero test to it (`PurchasePadSystem.cs:1040`, `pad.Script0Offset == 0`), so exactly this
pad fired without running its script: the reported unresponsive small-aircraft purchase.

### The sentinel change

- `PurchasePad.NoScript = -1` (`PurchasePadSystem.cs:78`) names the port's "no script" value, with
  the rebasing above cited in its docstring.
- `FireMapZone` now tests `pad.Script0Offset < 0` instead of `== 0`, so raw offset 0 runs the pool's
  first script. A negative value cannot come from data: the loader rejects
  `(uint)s0 >= (uint)pool.Length` (`PurchasePadSystem.cs:690`), so a present slot is always
  `0..pool.Length-1`. Only an authored `NoScript` is scriptless.
- Comments corrected: the false "it is 0 for every zone of CONFT.MIS except 5, 234 and 240" claim is
  gone, and the rebasing is cited from `gLoadQueuedAssets.c:145`, `gRegisterResourceWithBias.c:29`
  and `gLoadMapZone.c:115`. The previously cited `800319D4.c:137` is `node->f12 = d->f1C`, the
  target id; the word the loader zeroes is the cached target, `gLoadMapZone.c:139`.

### Tests rewritten (they encoded the old bug; none deleted, none weakened)

| test | old | new |
| --- | --- | --- |
| `LevelSceneGapTests.OneShotMapZoneFiresOnceAndStayZoneKeepsFiring` | `(true, 5, 0)` / `(false, 5, 0)`, `Accepted` false | `(true, 4, 1)` / `(false, 2, 3)`, `Accepted` true and sfx 63 on every fire |
| `PurchasePathTests.SceneWalkerPurchaseSpawnsHelicopterInTheSameTick` | "no script": 5->5, 0 helis | 5->4, sfx 63, `SessionHelisP1 == 1`, Csac 34 spawned |
| `PurchasePathTests.SceneKeepsPadDetectionAndScoreSessionWithoutDebugOutlines` | 5->5, 0 helis, no unit | 5->4 then 3 on the stay node's second fire, 2 helis, Csac 34 spawned |
| `LevelSceneMapZoneTargetTests.ZoneWithoutAScriptFiresWithoutTouchingTheVm` | "no script to run" | renamed `ZoneRawOffsetZeroRunsTheHelipadScriptAndAnEmptyBankRefuses`: with an empty bank the body runs and takes its refusal arm (sfx 73, not 0), leaving every session and script word alone |

`MapZoneReleaseTests` used `SetMapZoneScript(0)` to mean "no script" in its fixture and in
`FlagOneRetiresOnlyNonPlayerLiveTargetsAndRespectsZoneFlags`; both now pass `PurchasePad.NoScript`.
No assertion was changed in those two.

### New regression (the acceptance)

`PurchasePadInputEdgeTests.MapZoneHelipadDebitsAndLaunchesOnTheOwnPressEdgeOnly` uses the real
loader, the real D_800A8F90 scan of `AdvanceSoloFrame` and the translated L1 word
(`RefreshPadWords` + `TranslatePadButtons`) - no pad flag is forced and `FireMapZone` is never called
directly. It finds pad 106, asserts it is a `MapZone` with `Script0Offset == 0` and enabled, places
the walker on the pad centre with the Sky Captain AI tick parked at 600, steps frames until the node
caches the player (random u16 timer, `800319D4.c:142`), shows that three idle frames fire nothing,
then presses L1 for two frames (decode, then scan) and gets `Accepted`, sfx 63, one point debited and
`SessionHelisP1 == 1`; two held frames re-buy nothing and the Csac 34 unit appears after the
purchase burst drains.

Measured RED (production expression restored to `== 0`, everything else unchanged) and GREEN:

| arm | RED | GREEN |
| --- | --- | --- |
| `LastFire` on the press-scan frame | `Triggered = True, Accepted = False, SfxId = 0` | `Accepted = True, SfxId = 63` |
| P1 score | 10 -> 10 | 10 -> 9 |
| `SessionHelisP1` | 0 | 1 |
| `ZoneRawOffsetZeroRunsTheHelipadScriptAndAnEmptyBankRefuses` sfx | 0 | 73 |

Full suite after the change: 4586 passed / 0 failed / 0 skipped (baseline 4585 plus the new test).

### Gates and other callers checked

- Not loosened: the L1 flag-4 gate (`PurchasePadSystem.cs` `TryTriggerPad` /
  `LevelScene.MapZoneBoxAccepts`, `Busy = phase != PhasePressed`), the box test, the candidate scan
  and the credit/limit tests inside the RPNS bodies are untouched. The only behaviour change is that
  raw offset 0 now runs.
- No other caller read `Script0Offset == 0` as "no script": the only production comparison was the
  one changed here, and `TryTriggerPad` runs slot 0 unconditionally (unchanged). Test fixtures that
  author a scriptless pad now use the named sentinel.
- `ResetMapZoneScript` has no production callers (only its own definition and a doc reference), as
  the diagnosis claimed; `SetMapZoneScript` is called from tests only.

## Open

- **Separate divergence, deliberately not fixed here: the loader's script-byte check.** At
  `PurchasePadSystem.cs:690` the port breaks out of the `Cact` record loop when a zone's first script
  byte is 0 (or the offset is out of range), while `gLoadMapZone` has no such check. The `s0 != 0`
  guard in front of it is what keeps raw offset 0 loading, so the two interact, but changing it moves
  which records become pads and needs its own todo file with its own mission-data census.
- No running-window playtest was performed in this task: the acceptance line that asks for a visual
  confirmation of the launched aircraft in the normal game is **unverified** here (the regression
  covers input, debit, `SessionHelisP1` and the drained Csac 34 unit).
- `ResetMapZoneScript` is dead code (no callers). Left in place; removing it is a separate cleanup.

