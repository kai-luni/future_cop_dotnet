## Status

KEEP OPEN — the port already matches retail for all 20 shipped heavy-unit records. The
only Acceptance bullet that stays unproven is the retail-data playtest, which no test can
supply, and the report's mission and bank are still unknown.

This round verified the earlier `94a8cfe` WIP (an unverified, rate-limited copy), extended
the coverage to every shipped mission, and changed no production code: `src/` is
byte-identical to the base (`PurchasePadSystem.cs` 1292e9d6…, `CsacUnitSpawner.cs`
c1f82042…).

- `HeavyUnitRecordCensusTests` (new, data coverage) pins the pads, slot-0 scripts, unit
  templates and both `Cfun` timers of CONFT, OVMP, HK, SLIM and JOKE from the disc.
- `HeavyUnitPurchaseEnableTests` now buys the heavy tank and the aircraft through the real
  frame on every shipped mission — solo frames on CONFT/OVMP/HK, split frames on
  SLIM/JOKE — instead of CONFT only.
- Measured with required retail data: Assets 5215 passed / 0 failed / 0 skipped, exit 0;
  Gpu 144 / 0 / 0, exit 0; `--filter FullyQualifiedName~Heavy` 14 / 0 / 0, exit 0.

## Problem

In Precinct Assault, the purchase controls for the heavy tank and large aircraft are missing in the running game. The player cannot find how to buy either unit.

## Evidence

- Kai reported this while accepting the playtest of PR #52 (`ff3104f`). The report does not name the map or establish whether the world pad, a prompt, or an enable condition is missing.
- `PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought` finds the CONFT Dreadnought pad (Cact 47) and exercises its purchase script after explicitly enabling it. This does not prove that the window exposes it at the right moment. Identify the corresponding aircraft pad from the original mission rather than assuming it uses the same path.
- Todo 111 tracks the general purchase input and prompt. This report is about reaching the heavy-unit purchase controls in normal play.

## Task

Identify the heavy tank and aircraft purchase records, their enable conditions, and the original visible controls. Trace each from the mission data through the production Precinct Assault scene and correct the missing behavior without inventing a prompt or removing a retail gate.

## Acceptance

- In a retail-data playtest, the heavy tank and aircraft purchase controls are visible and usable in the locations and states in which the original offers them.
- A valid purchase for each unit debits the correct bank once and launches the expected unit through the production input and scene path. The regression exercises the real enable path rather than forcing the pad enabled.

## Implementation

### Disc records and control

All five shipped `PA/*.MIS` files use type-14 `Cact` trigger attachments for the
heavy units. Below, entries are in P1 tank / P1 aircraft / P2 tank / P2 aircraft
order. Script offsets are hexadecimal offsets into RPNS; timer offsets are
hexadecimal trigger → action offsets into the separate Cfun tEXT payload.

| Mission | Cact ids | Slot-0 offsets | Unit Csac ids | T30 (P1) | T31 (P2) |
| --- | --- | --- | --- | --- | --- |
| CONFT | 47/51/53/55 | 63F/65F/67F/69F | 7/8/57/6 | 33D → 342 | 353 → 358 |
| OVMP | 47/51/53/55 | 63B/65B/67B/69B | 7/8/57/6 | 34E → 353 | 364 → 369 |
| HK | 47/51/53/55 | 657/677/697/6B7 | 7/8/57/6 | 342 → 347 | 358 → 35D |
| SLIM, JOKE | 8/10/14/6 | 695/6B5/649/675 | 17/24/23/5 | 330 → 335 | 346 → 34B |

- The unit templates are type 28 (tank) and type 9 (aircraft) throughout.
  Their Cobj ids are mission-specific: 37/42 on CONFT, 36/41 on OVMP and HK,
  36/42 on SLIM and 35/41 on JOKE.
- All 20 pads have tACT source `+0x24 = 409`, `+0x28 = 0x16` (not `0x22`),
  `+0x29 = 2`, `+0x2A = 12` (P1) or `16` (P2). The radius is shifted left
  four bits and the flags, selector and player id copied by
  `gInitTriggerAttachmentEntity.c:111-115`. Message 10 rejects closed pads
  (bit `0x10`) before checking the player id and control phase (bit `0x04`):
  `gDispatchTriggerAttachmentEntity.c:104-120`, `gTestEntityFieldMatch.c:76-81,110-126`.
  Stand in the matching pad and press L1; standing alone does not buy.
- The Cact header does carry a slot-2 script word (CONFT pad 47: `+0x2C` = 1807,
  `0x70F`), but bit `0x20` is clear on all 20 pads, so
  `gProcessTriggerEntityCommands.c:70-79` never runs it for an enable and the enable
  only clears bit `0x10`.
- Both timers have count 1. Their raw periods are 300/305 on CONFT, OVMP
  and HK, 150/153 on SLIM and JOKE. `gLoadScriptTimers.c:83-94` multiplies
  by five and randomizes the initial phase. The trigger bytes
  `99 10 B1 23 00` (P2: `9A` instead of `99`) mean `49 < gGameSession[25]`
  (P2: word 26). At 49 the timer rearms without consuming its count. At 50
  or more, the next successful evaluation sends two tag commands (op 56,
  `0x7A,1`) and two generator bursts (op 60, `0x47,0`).
- The purchase script separately checks the bank and unit latch, requests
  the unit burst, subtracts 50 and sets the latch. CONFT P1 uses variables
  18/20, P2 19/21. See `gInterpretEntityScript.c:219-241,279-281,334-342,379-397`
  and `gApplyRegisteredSpawnerCommand.c:57-86`. Unlocking is not a debit.

### Census of the 20 shipped records

`HeavyUnitRecordCensusTests.EveryShippedMissionCarriesTheSameFourHeavyPurchaseRecords`
loads each `PA/*.MIS` through `PurchasePadSystem.LoadFromMission` (the loader
`LevelScene.cs:898` uses) and checks, for the four heavy pads of each mission: kind, id,
flags `0x16`, closed (bit `0x10`), walker-only (bit `0x04`), selector 2, matched entity
`12`/`16`, the three 6544-unit extents (`409 << 4`,
`gInitTriggerAttachmentEntity.c:111-115`), the slot-0 script offset, and that bit `0x20`
is clear. It then reads the `Cact` record behind each pad (`MissionEntities`; header word
`+0x24` equals the pad's slot-0 script) and the `Csac` unit template whose id the script
spends credits on — type 28 tank and type 9 flyer, with the mission's own P1 models — and
the trigger/action offsets and `count` 1 of T30/T31. That is the table above, asserted
from the disc instead of from this prose. The unit ids and models are also observed
live: the purchase tests below read them from the record of the unit that actually
launches.

### Frame ordering — no early enable or purchase

1. **Frame T** (successful timer evaluation): both retail loops run active
   message 6, triggers and player update before registered spawners and then
   Cfun (`gRunSoloSessionFrame.c:178-183,210-212`;
   `gRunSessionFrame.c:226-231,318-320`). Only a strictly negative remainder
   evaluates the trigger; success runs the action and consumes the count
   (`gTickScriptTimers.c:46-59`). `gSendCommandByTag.c:58-62` and
   `gSendEntityCommand.c:81-86` store the pair in a four-slot queue at
   `+0x0C`. The pads are still closed at the end of T.
2. **Next active frame** (T+1 in range): message 6 checks the queue
   (`gDispatchTriggerAttachmentEntity.c:123-126`).
   `gProcessTriggerEntityCommands.c:52-84` clears bit `0x10` and removes the
   pair. No pad has bit `0x20`, so no slot-2 script runs. The timer action
   contains no timer command. A fresh edge decoded on T can buy on T+1;
   an edge already scanned on T cannot. Out of range, the command waits
   for active membership rather than unconditionally opening on T+1.
3. **Port:** `LevelScene.cs:1540-1557,1931-1961` runs the pad-specific
   message 6 after bank sync, before the attachment scan. Cfun runs after
   spawners. `PurchasePadSystem.OnCommandByTag` (VM callback) queues the
   command; `StepPadCommandSlots` → `ProcessPadCommands` → `ApplyPadCommand7A`
   consumes it. The alleged inline shortcut is absent. There is **no
   observable one-frame lead** in any of these missions. An inline write
   would change the end-of-T flag and bypass active-set deferral, not
   retroactively change T's scan or start a Cfun timer.

### Production regression and visible cue

- `HeavyUnitOtherMapsTests` checks both banks separately in all five missions:
  49 through a full period, then 50, exactly one queued pair per pad at T,
  empty slots and enabled pads at T+1, no fire without input. SLIM/JOKE
  use split frames; CONFT/OVMP/HK use solo frames with the walker moved to
  the relevant base before funding it. This tests the P2 gate, not a P2
  purchase. HK's second WALK spawn is unsupported by `MechSpawn.CreateWalker`.
- `HeavyUnitPurchaseEnableTests` feeds translated L1 through
  `AdvanceSoloFrame` without forcing pad flags, timer remaining or a control
  phase. On CONFT the first eligible scan buys Csac 7 (type 28, model 37);
  a separate press with a replenished bank buys Csac 8 (type 9, model 42).
  Each spends 50 → 0 once, sets its latch and launches one unit. A repeat
  aircraft press is denied (sound 73) with 50 unspent and no extra unit.
- The same file now buys P1's pair on the other shipped missions, with no
  forcing of any kind: `…SoloFrameOnEachSoloMission` on OVMP and HK (pads
  47/51, Csac 7 model 36 and Csac 8 model 41, their own T30 offsets) and
  `…SplitFrameOnEachSplitMission` on SLIM and JOKE (pads 8/10, Csac 17 model
  36/35, Csac 24 model 42/41) through the split frame, with P2 parked on its
  own heavy pad and its bank at 0 so T31 never opens the other pair. Each buy
  reports one accepted fire, `(50, 0)` for the bank, `gGameSession[25]` and
  `MatchScore` back at 0, and exactly one launched unit of the expected type
  and model. The aircraft's own latch is what denies a second press on CONFT;
  on the other maps the test buys each unit once and checks the single launch.
- The trigger handler and `gDrawInGameHud.c:176-313` provide no pad prompt.
  CONFT's type-11 generators 50/52/54/56 are absent at 49 and appear once
  after the respective unlocks, with authored yaws 800/400/000/C00 (hex).
  The tests check their pose basis (`gInitType11Entity.c:171-180`) and the
  P1 models 35/36 inside the pad boxes. These are scene assertions, not a
  captured retail frame or a window playtest.

### Mutation proof

Each mutation was applied to the production code, rebuilt without `--no-build`, run,
then restored byte-identically (`sha256sum` unchanged) and re-run green.

- `ApplyPadCommand7A` no longer clearing bit `0x10` (the enable does nothing): the
  `~Heavy` selection failed 13 of 14 and passed 1 — the data-only census — exit 1, no
  skips. After the restore all 14 passed, exit 0.
- `CsacUnitSpawner.ApplyCommand` dropping the `CommandQueueBurst` arm (the purchase
  launches nothing): all five `HeavyTankAndAircraft*` cases failed, exit 1, no skips.
  After the restore they pass.
- Earlier rounds of this todo recorded the ordering arms: removing the bit clear failed
  all eight then-existing heavy tests (still closed on T+1), and replacing the queued
  send with inline application failed six and passed two (already open on T).

### Open

- Kai's original report still needs the mission and bank at the refused press. For a
  replay, also record the player, whether the generators had appeared, and whether a
  fresh L1 edge was used. Reaching 50 does not open a pad immediately: the Cfun timer
  must evaluate first and message 6 of the next active frame applies the pair.
- No test replays a playthrough, so the scene tests do not establish what was visible
  during the reported playtest. Do not invent a prompt.
- The new per-mission purchases buy P1's pair. P2's pair is covered only as far as its
  closed state, its enable gate and its script offsets; a P2 purchase would need a
  second-player input path and is not claimed here.
