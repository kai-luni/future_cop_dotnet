## Problem

Pressing the purchase button for a small aircraft in Precinct Assault produces no observable purchase or launch.

## Evidence

- Kai reported this while accepting the playtest of PR #52 (`ff3104f`). The map, faction, credits, and player mode at the failed purchase were not recorded. No root cause has been established.
- On CONFT, `PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought` identifies the P1 base helipad as Cact 106 and verifies a one-credit purchase and Csac 34 spawn via `TryTriggerPad`. That test calls the pad directly; it does not show that the button reaches that pad in the window or that the aircraft is visible after launch.
- Distinct from the heavy-unit purchase controls: here the reported purchase control is present, but pressing it has no effect.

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
retail non-zero test to it (`PurchasePadSystem.cs:1170`, `pad.Script0Offset < 0` today), so exactly this
pad fired without running its script: the reported unresponsive small-aircraft purchase.

### The sentinel change

- `PurchasePad.NoScript = -1` (`PurchasePadSystem.cs:82`) names the port's "no script" value, with
  the rebasing above cited in its docstring.
- `FireMapZone` now tests `pad.Script0Offset < 0` instead of `== 0`, so raw offset 0 runs the pool's
  first script. A negative value cannot come from data: the loader rejects
  `(uint)s0 >= (uint)pool.Length` (`PurchasePadSystem.cs:745`), so a present slot is always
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
  the diagnosis claimed; `SetMapZoneScript` is called from tests only. It is removed now, see the
  status section.

### Loader script-byte check closed (the former `## Open` item 1)

What the port does today (`PurchasePadSystem.cs`, `LoadFromMission`, the `Cact` header read at
+0x24/+0x28/+0x2C): a record whose `+0x24` word is not inside the extracted `RPNS` pool
(`(uint)s0 >= (uint)pool.Length`) is dropped, and the `break` also ends the `tACT` scan of that
`Cact` request. It does not abort the mission walk - the outer `SHOC`/`SHDR` loop continues, so
later records of the same mission still load.

What retail does: there is no range test anywhere on the path.

- `gLoadQueuedAssets.c:145-147` rebases the request's `+0x24`, `+0x28` and `+0x2C` words by
  `gRequestOffsetBias` and dispatches tag `Cact` to `gLoadActorChunk` (`:191-193`).
- `gLoadActorChunk.c:105-107` routes type `0x5F` to `gLoadMapZone`, and every other type, `0x0E`
  included, falls to the default arm (`:145-165`) which resolves the `LSRA` list and spawns the
  entity unconditionally.
- `gLoadMapZone.c:115` (`node->f18 = obj->f24`) stores the rebased word as it stands;
  `gInitTriggerAttachmentEntity.c:100-158` never looks at the script words at all.

So retail keeps a record whose offset is out of the pool (and would follow a wild pointer on fire),
it never skips one and never aborts the load. All 15 shipped missions were censused (read-only probe,
not committed; the numbers below also match the port's own loader exactly):

| mission | pool | type-95 | type-14 | records | `+0x24` outside pool | `pool[s0] == 0` | port installs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `PA/CONFT.MIS` | 1808 | 30 | 24 | 54 | 0 | 0 | 54 |
| `PA/HK.MIS` | 1836 | 32 | 24 | 56 | 0 | 0 | 56 |
| `PA/JOKE.MIS` | 1820 | 30 | 24 | 54 | 0 | 0 | 54 |
| `PA/OVMP.MIS` | 1808 | 30 | 24 | 54 | 0 | 0 | 54 |
| `PA/SLIM.MIS` | 1820 | 30 | 24 | 54 | 0 | 0 | 54 |
| `CW/FE.MIS` | 4 | 0 | 0 | 0 | 0 | 0 | n/a (no GRDB map header) |
| `CW/LAX1.MIS` | 2028 | 40 | 0 | 40 | 0 | 0 | 40 |
| `CW/LAX2.MIS` | 624 | 31 | 0 | 31 | 0 | 0 | 31 |
| `CW/M1A1.MIS` | 776 | 46 | 6 | 52 | 0 | 1 (297, type 14, `s0` 773) | 52 |
| `CW/M2C.MIS` | 2128 | 86 | 0 | 86 | 0 | 0 | 86 |
| `CW/M3A.MIS` | 1028 | 33 | 0 | 33 | 0 | 0 | 33 |
| `CW/M3B.MIS` | 1896 | 67 | 0 | 67 | 0 | 2 (212, 247, `s0` 1894) | 67 |
| `CW/M4A1.MIS` | 1876 | 71 | 0 | 71 | 0 | 0 | 71 |
| `CW/OV.MIS` | 2032 | 118 | 0 | 118 | 0 | 0 | 118 |
| `CW/UN.MIS` | 1516 | 66 | 0 | 66 | 0 | 0 | 66 |
| **total** | | **710** | **126** | **836** | **0** | **3** | **836** |

The port's own loader installs all 836 (measured through `LevelScene` for the 14 missions that carry
a map header; the census and the port agree per mission on both counts). Two further facts make
`break` and `continue` indistinguishable on this data: every `Cact` request carries exactly one
`tACT` record matching its request id (census over all 15 missions: 710 type-95 requests and 126
type-14 requests, max 1 record per request), so the `break` can never skip a sibling record.

Mutation arms, same probe:

| arm | pad census over the 15 missions |
| --- | --- |
| as delivered (`(uint)s0 >= (uint)pool.Length` then `break`) | 836 records, per-mission counts as above |
| `break` -> `continue` | byte-identical census (`diff` clean) |
| guard forced true (`(uint)s0 >= 0u`), i.e. the drop path taken | every mission installs 0 pads |

The third arm shows the probe really reads the loader's decisions, so the "0 dropped" verdict of the
first two is a measurement and not an artefact. The file was restored byte-identically after each
arm (`sha256sum` `0fad307982df48e8b05cb332477bf0b3936cee4b917ec82dfb0546b3bbc053e9`) and rebuilt
before the suite runs below.

Verdict: no shipped record reaches the guard, so `break` versus `continue` and the range test itself
cannot change which pads exist. Behaviour is unchanged; the guard stays, now documented at the call
site with the retail semantics above.

Full suite after the change: `FutureCop.Assets.Tests` 4947 passed / 0 failed / 0 skipped (same as
the baseline; this delivery adds no test), `FutureCop.Gpu.Tests` 144 / 0 / 0, `tools/FcMainMenu`
builds with 0 warnings and 0 errors.

## Status

Open. Re-verified at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2` (branch `task/1219-158`):
the delivery is intact and green and the mutation witness reproduces; only the running-window
playtest is still missing.

- **Delivery and citations confirmed at this head.** `PurchasePad.NoScript = -1` sits at
  `PurchasePadSystem.cs:82`, `SetMapZoneScript` at `PurchasePadSystem.cs:130`, the out-of-pool
  guard `(uint)s0 >= (uint)pool.Length` at `PurchasePadSystem.cs:745`, `FireMapZone`'s
  `pad.Script0Offset < 0` check at `PurchasePadSystem.cs:1170`, `TryTriggerPad` at
  `PurchasePadSystem.cs:1319`, and `LevelScene.MapZoneBoxAccepts` at `LevelScene.cs:2483` (the
  drifted `:743` and `:1168` citations in Implementation above are now corrected to `:745` and
  `:1170`). `ResetMapZoneScript` remains absent across `src/` and `tests/`, and all five named
  test classes with every named test method exist at this head (`PurchasePathTests.cs:107,281,333`,
  `LevelSceneGapTests.cs:157`, `LevelSceneMapZoneTargetTests.cs:264`,
  `MapZoneReleaseTests.cs:295`, `PurchasePadInputEdgeTests.cs:188`). C references spot-checked in
  `future-cop-lapd-ps1` match (`gLoadQueuedAssets.c:145-147,191-193`,
  `gRegisterResourceWithBias.c:29`, `gLoadMapZone.c:115,137,139,142`,
  `gTestMapZoneTrigger.c:106`, `gLoadActorChunk.c:105-107,145-165`,
  `gInitTriggerAttachmentEntity.c:100-158`). The loader-loop closure stands (`PurchasePadSystem.cs`
  hash unchanged since `b4207f1a`); the 15-mission census was not re-run in this task.
- **Filtered evidence re-measured at this head** (`PATH` with `/home/kai-luni/.dotnet`,
  `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`; `dotnet build -m:1` then
  `dotnet test --no-build -m:1 --filter "FullyQualifiedName~<Class>"` on
  `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`):
  - `PurchasePathTests`: exit `0` — Failed `0`, Passed `44`, Skipped `0`
  - `LevelSceneGapTests`: exit `0` — Failed `0`, Passed `7`, Skipped `0`
  - `LevelSceneMapZoneTargetTests`: exit `0` — Failed `0`, Passed `28`, Skipped `0`
  - `MapZoneReleaseTests`: exit `0` — Failed `0`, Passed `7`, Skipped `0`
  - `PurchasePadInputEdgeTests`: exit `0` — Failed `0`, Passed `3`, Skipped `0`
- **Mutation witness reproduced.** Changing `pad.Script0Offset < 0` back to
  `pad.Script0Offset == 0` at `PurchasePadSystem.cs:1170`, rebuilding with `--no-incremental -m:1`,
  and re-running all five filtered classes reproduced red in every class (9 failures total):
  - `PurchasePathTests`: exit `1` — Failed `2`, Passed `42`, Skipped `0`
    (`SceneKeepsPadDetectionAndScoreSessionWithoutDebugOutlines`,
    `SceneWalkerPurchaseSpawnsHelicopterInTheSameTick`)
  - `LevelSceneGapTests`: exit `1` — Failed `2`, Passed `5`, Skipped `0`
    (`OneShotMapZoneFiresOnceAndStayZoneKeepsFiring(oneShot: False, scoreAfter: 2, helis: 3)` and
    `(oneShot: True, scoreAfter: 4, helis: 1)`)
  - `LevelSceneMapZoneTargetTests`: exit `1` — Failed `1`, Passed `27`, Skipped `0`
    (`ZoneRawOffsetZeroRunsTheHelipadScriptAndAnEmptyBankRefuses`, expected `73` actual `0`)
  - `MapZoneReleaseTests`: exit `1` — Failed `3`, Passed `4`, Skipped `0`
    (`UnlinkingTheHeadDefersTheNextZoneUntilTheNextWalk` and both
    `OneShotUnlinksWhileOverlappingStayZoneKeepsFiring` cases)
  - `PurchasePadInputEdgeTests`: exit `1` — Failed `1`, Passed `2`, Skipped `0`
    (`MapZoneHelipadDebitsAndLaunchesOnTheOwnPressEdgeOnly`)
  `src/FutureCop.Game/PurchasePadSystem.cs` was restored via `git checkout --`, verified
  byte-identical (`sha256sum` before and after
  `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902`), rebuilt with
  `--no-incremental -m:1`, and all five filtered classes returned green (`exit 0`: `44`, `7`, `28`,
  `7`, `3` passed; `0` failed; `0` skipped).
- **Still unverified: the running-window playtest.** No live-window visual or audible confirmation
  of the launched small aircraft or sfx 63 in the normal game was performed in this re-verification.

### Earlier status (b4207f1a)

Open. Re-verified at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (branch `task/1218-158v`):
the delivery is intact and green and the mutation witness reproduces; only the running-window
playtest is still missing.

- **Delivery confirmed at this base.** `PurchasePad.NoScript = -1` sits at `PurchasePadSystem.cs:82`
  (citation exact). Two citations drifted +2 because `c95b53c` (an unrelated RPNS commit) touched
  the file after the delivery: the out-of-pool guard `(uint)s0 >= (uint)pool.Length` is now at
  `PurchasePadSystem.cs:745` (Implementation cites `:743`) and the `FireMapZone` test
  `pad.Script0Offset < 0` is now at `PurchasePadSystem.cs:1170` (cited `:1168`); both code sites
  are otherwise unchanged. `ResetMapZoneScript` has no definition or caller anywhere in `src/` or
  `tests/` (grep clean), `SetMapZoneScript` remains the `MapZoneReleaseTests` fixture seam, and all
  five named test classes with every named test method exist at this head. The loader-loop closure
  stands as recorded (guard present at `:745`); the 15-mission census was not re-run in this task.
- **Filtered evidence re-measured at this base** (`PATH` with `$HOME/.dotnet`, `FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC` and `FUTURECOP_SLUS` pointed at `build/disc/files`; `dotnet build -m:1` then
  `dotnet test --no-build -m:1 --filter FullyQualifiedName~<class>` on
  `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`): `PurchasePathTests` 44 passed /
  0 failed / 0 skipped; `LevelSceneGapTests` 7 / 0 / 0; `LevelSceneMapZoneTargetTests` 28 / 0 / 0;
  `MapZoneReleaseTests` 7 / 0 / 0; `PurchasePadInputEdgeTests` 3 / 0 / 0. Every run exited 0.
- **Mutation witness reproduced.** The arm the Implementation quotes - the `FireMapZone` production
  expression restored to `== 0` at `PurchasePadSystem.cs:1170`, everything else unchanged - was
  applied, the test project rebuilt with `--no-incremental`, and all five filtered classes rerun:
  `PurchasePathTests` 2 failed / 42 passed (the two tests the Implementation table names),
  `LevelSceneGapTests` 2 / 5 (both `OneShotMapZoneFiresOnceAndStayZoneKeepsFiring` cases),
  `LevelSceneMapZoneTargetTests` 1 / 27 (`ZoneRawOffsetZeroRunsTheHelipadScriptAndAnEmptyBankRefuses`,
  sfx expected 73 actual 0, matching the quoted RED arm), `MapZoneReleaseTests` 3 / 4 (its fixtures
  author scriptless pads through the `NoScript` sentinel, so the `== 0` arm breaks them too) and
  `PurchasePadInputEdgeTests` 1 / 2 (`MapZoneHelipadDebitsAndLaunchesOnTheOwnPressEdgeOnly`,
  `Accepted` expected True actual False). 9 failed in total, every run exited 1. The file was then
  restored with `git checkout`: sha256 before
  `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902`, after
  `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` (identical); after `touch`
  and a `--no-incremental` rebuild all five classes returned to the green counts above, exit 0.
  The `0fad3079...` sha256 quoted in the Implementation section is the file's hash at the delivery
  commit `09374dd`; at this base the file hashes `1292e9d6...` because `c95b53c` changed it, so the
  older quote predates that commit rather than being contradicted by it.
- **Still unverified: the running-window playtest.** No visual confirmation of the launched small
  aircraft in the normal game was performed in the deliveries or in this re-verification; the
  regressions cover input, debit, `SessionHelisP1` and the drained Csac 34 unit only.

## Open

- No running-window playtest was performed in the deliveries or in this re-verification: the
  acceptance line that asks for a visual confirmation of the launched aircraft in the normal game
  (and audible confirmation of sfx 63) is **unverified** here (automated regressions cover input
  edge, debit, sfx id `63`, `SessionHelisP1`, and the drained Csac 34 unit).
