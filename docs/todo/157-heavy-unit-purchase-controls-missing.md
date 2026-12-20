## Status

### Status (2026-12-20, base `408f4a3`, task/1223-157)

KEEP OPEN — this round closes the P2-pair gap the previous Open named: the CONFT/OVMP/HK P2
pairs are now bought through a real two-player session, and the HK blocker (the second WALK
spawn `MechSpawn.CreateWalker` could not build) is settled by package 1222's commit `f572915`.
The retail-data playtest acceptance remains open (Kai).

- **New regression**
  `HeavyUnitPurchaseP2Tests.PlayerTwoHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheMenuSplitFrame`
  (`tests/FutureCop.Assets.Tests/HeavyUnitPurchaseP2Tests.cs:103`, three cases: CONFT, OVMP, HK).
  Each case starts the shipped two-player entry of the front end (main menu -> Precinct
  Assault 2P -> both players ready -> split hub -> zone list row -> Loadout2P -> scene; the zone
  list order is CONFT, SLIM, HK, OVMP, JOKE per `PrecinctAssaultData.PrecinctAssaultMissionList`
  and the first four rows are selectable without the unlock-all flag, `ListMax = UnlockFlag + 3`),
  then drives every frame through the production host path `MenuFlow.Advance`, which runs
  `LevelScene.AdvanceSplitFrame` with both controller words (`tools/FcMainMenu/MenuFlow.cs:1230`,
  `gRunSessionFrame.c:184-187`; the scene starts with `EnableSecondPlayer` at `MenuFlow.cs:833`).
  P2 stands on its own pads 53/55 (matched entity 16) and buys with its own L1 (host key G) on
  its own pad word; P1 never leaves its spawn and its bank stays pinned at 0, so T30 never opens
  the P1 pair. Nothing is forced: no pad flag, timer field or VM word is written. Asserted per
  case: below the gate (bank 49 across two full T31 periods) nothing opens and the one-shot is
  unconsumed; at 50 the T31 action queues the `0x7A,1` pair on the timer frame T with the pads
  still closed, and the next active message 6 clears bit 0x10 and consumes the pair (T+1); each
  buy reports an accepted fire with sfx 63, the (50, 0) debit on word 26 written back to P2's
  bank, and exactly one launched unit — Csac 57 (type 28) and Csac 6 (type 9) with the mission's
  own models (37/42 CONFT, 36/41 OVMP and HK, asserted against the disc records) — plus P1's pads
  never fired and P1's bank untouched. The 1P Sky Captain shares P2's bank word, so its re-think
  timer is parked beyond the test's frames, the way `SplitScreenFrameDriverTests` parks it in the
  same menu-driven session. JOKE's P2 pair is not re-covered here: the 2P zone list offers only
  the first four rows without the unlock-all flag, and JOKE's pair remains covered by the
  base-80d9741 direct split-frame test.
- Required-retail, filtered tests after building the Assets test project (each exit 0;
  failed / passed / skipped): `HeavyUnitPurchaseP2Tests` 0 / 3 / 0;
  `HeavyUnitRecordCensusTests` 0 / 1 / 0; `HeavyUnitPurchaseEnableTests` 0 / 9 / 0;
  `HeavyUnitOtherMapsTests` 0 / 5 / 0; `PurchasePathTests` 0 / 44 / 0. The unfiltered full suite
  was not run here; the orchestrator runs it at the integrated head.
- Witness: turned the `CommandQueueBurst` arm of `CsacUnitSpawner.ApplyCommand`
  (`CsacUnitSpawner.cs:1387-1402`) into a bare `break` and rebuilt the test project with
  `--no-incremental`. The `HeavyUnitPurchaseP2Tests` filter had 3 failed / 0 passed / 0 skipped,
  exit 1 — all three cases, each failing at `HeavyUnitPurchaseP2Tests.cs:192` with
  `Assert.Single()` on an empty collection (the missing launched unit). Restored with
  `git checkout -- src/FutureCop.Game/CsacUnitSpawner.cs`; `CsacUnitSpawner.cs` SHA-256 before /
  after: `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` /
  `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` (byte-identical). After a
  forced `--no-incremental` rebuild the same filter was 0 / 3 / 0, exit 0.
- Citations pinned at this head: `MenuFlow.cs:1230` (split-frame dispatch), `MenuFlow.cs:833`
  (`EnableSecondPlayer` on scene start), `HeavyUnitPurchaseP2Tests.cs:34,103,192` (new class,
  test and witness failure line), `CsacUnitSpawner.cs:1387` (the `CommandQueueBurst` arm),
  `PurchasePadSystem.cs:901` (`ApplyPadCommand7A`, unchanged from the previous pinning).

KEEP OPEN — re-verification at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`
(branch `task/1219-157`) re-confirms the delivered data and the exercised P1 purchase
paths at this head, not a visual playtest or all possible behavior. The original
report's mission and bank remain unknown.

- Required-retail, filtered tests after building the Assets test project (each exit 0;
  failed / passed / skipped): `HeavyUnitRecordCensusTests` 0 / 1 / 0;
  `HeavyUnitPurchaseEnableTests` 0 / 7 / 0; `PurchasePathTests` 0 / 44 / 0;
  `HeavyUnitOtherMapsTests` 0 / 5 / 0 — identical to the b4207f1a round. The unfiltered
  full suite was not run here; the orchestrator runs it at the integrated head.
- Witness: turned the `CommandQueueBurst` arm of `CsacUnitSpawner.ApplyCommand`
  (`CsacUnitSpawner.cs:1387-1402`) into a bare `break` and rebuilt the test project
  with `--no-incremental`. The `HeavyTankAndAircraft` filter had 5 failed / 0 passed /
  0 skipped, exit 1 — all five `HeavyTankAndAircraft*` cases, each reporting the missing
  launched unit (`Assert.Single()` on an empty collection); the whole
  `HeavyUnitPurchaseEnableTests` class had 6 failed / 1 passed / 0 skipped, exit 1.
  Restored with `git checkout --`; `CsacUnitSpawner.cs` SHA-256 before / after:
  `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` /
  `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` (byte-identical,
  git status clean at commit time). After a forced `--no-incremental` rebuild the same
  filters were 0 / 5 / 0 and 0 / 7 / 0, both exit 0.
- Re-pinned port citations at this head: `LevelScene.cs:980` loads the pads;
  `LevelScene.cs:1763-1781` holds the frame ordering (map-zone triggers `:1763`
  through script timers `:1781`), `LevelScene.cs:2133-2153` defines
  `RunMapZoneTriggers` / `RunScriptTimers`, and `LevelScene.cs:2187-2227` is
  `AdvancePurchasePads` with the pad scan (`IsInsidePad` at `:2222`).
  `PurchasePadSystem.cs:901-917` (`ApplyPadCommand7A`), `:929-954`
  (`ProcessPadCommands`) and `:964-976` (`StepPadCommandSlots`) consume pad commands;
  `CsacUnitSpawner.cs:1367-1404` is `ApplyCommand`, burst arm `:1387-1402`. The cited
  tests exist at `HeavyUnitRecordCensusTests.cs:31,64`,
  `HeavyUnitPurchaseEnableTests.cs:32,149,301,361`, `PurchasePathTests.cs:18,107` and
  `HeavyUnitOtherMapsTests.cs:8,18` under `tests/FutureCop.Assets.Tests/`. The stale
  `:898` and `:1540-1557,1931-1961` citations in Implementation are corrected in place
  below. `CsacUnitSpawner.cs` and `PurchasePadSystem.cs` are byte-identical to the
  b4207f1a round (SHA-256 `e84662bd…` / `1292e9d6…`); `LevelScene.cs` changed since
  (RPNS work), which is why its citations were re-pinned.
- C citations spot-checked read-only against the PS1 reference at this head:
  `gProcessTriggerEntityCommands.c:65-78` (0x7A arm: bit clear `:68`, slot-2 guard
  `:69`, script call `:70-73`), `gInitTriggerAttachmentEntity.c:111-115`,
  `gDispatchTriggerAttachmentEntity.c:104-120,123-126`, `gTickScriptTimers.c:46-59`,
  `gLoadScriptTimers.c:83-94`, `gRunSoloSessionFrame.c:178-183,210-212` and
  `gTestEntityOverlap.c:104-128` (broad phase scales the summed half-extents by 16 at
  `:107,126`) all match the claims below.

### Base `80d974194737fe251f2778e1af804f1bf99079d3` (2026-12-20, branch `task/1221-157`)

KEEP OPEN — this round settles the P2 purchase path and checks the pad overlap
boundary; the retail-data playtest and the boundary divergence below remain open.

- **P2 purchase through its own input — settled for the split missions.** New test
  `HeavyUnitPurchaseEnableTests.PlayerTwoHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSplitFrame`
  (`HeavyUnitPurchaseEnableTests.cs:452`, SLIM and JOKE cases): a two-player session
  through the production split frame (`LevelScene.AdvanceSplitFrame`, firing armed the
  way the production host arms it via `EnableFiring`), P1 parked on its own heavy pad
  with its bank pinned at 0 so T30 never opens the P1 pair, P2 moved onto its own pads
  14 (tank, script 0x649) and 6 (aircraft, script 0x675) and firing its own translated
  L1 in the second pad word. T31 (tEXT 0x346 → 0x34B) opens the pair once P2's word 26
  crosses 49; each buy asserts the same things the P1 path asserts: accepted fire with
  sfx 63, debit (50, 0) on word 26 written back to P2's bank, exactly one launched unit
  — Csac 23 (type 28) and Csac 5 (type 9) with the mission's own models (36/42 SLIM,
  35/41 JOKE, read from the disc records) — plus P1's bank untouched and P1's pads
  never fired. Nothing is forced: no pad flag, timer field or VM word is written.
- Required-retail, filtered tests after building the Assets test project (each exit 0;
  failed / passed / skipped): `HeavyUnitRecordCensusTests` 0 / 1 / 0;
  `HeavyUnitPurchaseEnableTests` 0 / 9 / 0 (7 previous + the 2 new P2 cases);
  `PurchasePathTests` 0 / 44 / 0; `HeavyUnitOtherMapsTests` 0 / 5 / 0. The unfiltered
  full suite was not run here; the orchestrator runs it at the integrated head.
- Witness mutation: `LevelScene.cs:3684` — the split frame's
  `SecondWeapons?.Advance(secondBody, secondParts, SecondProcessedPadWord, frameDelta)`
  changed to pass `0u`, so P2's own pad word is never polled into its control block.
  Rebuilt with `--no-incremental`; the `HeavyUnitPurchaseEnableTests` filter had
  2 failed / 7 passed / 0 skipped, exit 1 — exactly the two new P2 cases, each failing
  with "SLIM.MIS P2 pad 14 did not fire" / "JOKE.MIS P2 pad 14 did not fire" (the pad
  gate never sees P2's press edge). The seven P1 cases stayed green. Restored with
  `git checkout -- src/FutureCop.View/LevelScene.cs`; `LevelScene.cs` SHA-256 before /
  after: `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` /
  `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` (byte-identical).
  After a forced `--no-incremental` rebuild the same filter was 0 / 9 / 0, exit 0.
- **Pad overlap-boundary parity — checked, divergence found (numbers below).** The
  port's type-14 pad box is `PurchasePadSystem.IsInsidePad`
  (`PurchasePadSystem.cs:1406-1414`, called from the pad scan at `LevelScene.cs:2222`):
  per axis `|d| - player.Radius - pad.Extent < 0`, strict, with `Extent = 409 << 4 =
  6544` on all three axes and `player.Radius` the walker's model radius word shifted
  (`283 << 4 = 4528` for the shipped player model 15, frame 0) on all three axes —
  bound 11072 per axis. Retail shifts only `unk68` at init
  (`gInitTriggerAttachmentEntity.c:111-112`: `unk68 = def->unk24 << 4`, while `unk6C`
  and `unk6E` keep the raw 409), and the scaled-sum overlap tests read those raw words:
  `gTestEntityOverlap.c:107,126` computes `(unk46a + unk46b) * 16` for X/Z and
  `(unk44a + unk44b) * 16` for Y, rejecting only when the sum is below `|d|` (equality
  overlaps). But that function is reached from message 10 only for type 0x26
  (`gDispatchTriggerAttachmentEntity.c:111-112`) — not for the type-14 heavy pads,
  whose message 10 carries no position test at all. The operative type-14 position gate
  is the collision-grid pair sweep: message-10 pair approval
  (`gProcessCellCollisionPairs.c:55-56`) is only the field match plus the busy sweep,
  and the sweep delivers the contact messages only on its hit test
  (`gTestEntityPairCollision.c:92-100`) — horizontal approximate distance below
  `((w_pad + w_walker) << 4)`, `|dy|` below `((h_pad + h_walker) << 4)`, then
  `gTestPartPairHit` (all conditions must hold; the looser radius-sum gate at
  `gTestEntityPairCollision.c:58-59` uses the shifted `+0x68` words). With the shipped
  CONFT records (pad 47 at (593664, 0, 897286), tACT `+0x24 = 409`; walker model 15
  frame 0 record words read by the port's `CollisionCoord.FromFrameBounds` as radius
  `b[6] = 283`, height `b[4] = 189`, width `b[7] = 211` — the triple retail writes as
  `+0x68 = radius << 4`, `+0x6C` and `+0x6E` raw per `gInitModelInstance.c:83-85` and
  `gSetModelFrame.c:74-76`) the retail hit-test bounds are (409 + 211) × 16 = 9920
  horizontal and (409 + 189) × 16 = 9568 vertical, against the port's 11072 on every
  axis. Concrete example: a walker at (603664, 0, 897286) — 10000 units east of pad
  47's centre — is inside the port's box (10000 < 11072, pad can fire) but fails the
  retail hit test (10000 ≥ 9920 breaks the width-sum condition; a pure-Y offset of
  10000 likewise breaks the 9568 height-sum condition), so no contact message reaches
  the pad and no purchase occurs. The port's box is also per-axis where retail's horizontal test
  is an approximate radial distance, and strict `<` where the overlap broad phase
  accepts equality. Verdict: **divergence**; no `src/` change was made — a fix would
  have to reproduce the retail pair-test shape, not an invented box — and the todo
  stays open for it (see Open). Caveat on the call chain: which message actually runs
  the pad's purchase script was not re-established this round — the decomp's struct
  guesses for the `+0x94` word conflict (`gApplyTriggerAttachmentContact.c` reads it
  as a script offset, `gInitEntityBase.c:108-113` writes the spawn offset triple
  there) — so the verdict rests on the position gates, which are cross-validated
  across files, not on the script-dispatch message.
- C citations spot-checked read-only against the PS1 reference at this head:
  `gInitTriggerAttachmentEntity.c:111-115`, `gTestEntityOverlap.c:107,110,119,126,128`,
  `gDispatchTriggerAttachmentEntity.c:104-120` (message 10; the `unk16 == 0x26` overlap
  call at `:111-112`), `gProcessCellCollisionPairs.c:50-56`,
  `gTestEntityPairCollision.c:58-59,92-100`, `gSetModelFrame.c:74-76`,
  `gInitModelInstance.c:83-85` and `gInitEntityBase.c:43-44,108-113` (the `+0x68` s32 /
  `+0x6C`/`+0x6E` u16 layout and the conflicting `+0x94` guesses) all match the claims
  above. Port citations re-pinned at
  this head: `PurchasePadSystem.cs:1406-1414` (`IsInsidePad`),
  `LevelScene.cs:2222` (pad scan call), `LevelScene.cs:3684` (P2 word poll),
  `HeavyUnitPurchaseEnableTests.cs:452` (new P2 test).

## Status history

### Base `b4207f1a9496e15ad40f157aca92b670111e00ef`

KEEP OPEN — re-verification at base `b4207f1a9496e15ad40f157aca92b670111e00ef`
confirms the delivered data and exercised P1 purchase paths, not a visual playtest or
all possible behavior. The original report's mission and bank remain unknown.

- Required-retail, filtered tests after building the Assets test project (each exit 0;
  failed / passed / skipped): `HeavyUnitRecordCensusTests` 0 / 1 / 0;
  `HeavyUnitPurchaseEnableTests` 0 / 7 / 0; `PurchasePathTests` 0 / 44 / 0;
  `HeavyUnitOtherMapsTests` 0 / 5 / 0. The census covers four records in each of five
  missions; purchase tests exercise P1 through solo or split frames. These are not a
  retail-data playtest. Historical full-suite counts were not re-run this round.
- Witness: replaced the `CommandQueueBurst` arm of `CsacUnitSpawner.ApplyCommand`
  with `break`, then forced a non-incremental test-project build. The matching
  `HeavyTankAndAircraft` filter had 5 failed / 0 passed / 0 skipped, exit 1, matching
  the historical five failures; the whole `HeavyUnitPurchaseEnableTests` class had
  6 / 1 / 0, exit 1. After restore, touch and forced rebuild, the same filters had
  0 / 5 / 0 and 0 / 7 / 0 respectively, both exit 0. The five purchase failures
  reported missing launched units. `CsacUnitSpawner.cs` SHA-256 before / after:
  `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` /
  `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`.
  The older `c1f82042…` hash claim is stale at this base; the current
  `PurchasePadSystem.cs` hash is `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902`.
- Re-pinned port citations: `LevelScene.cs:980` loads the pads (the older `:898`
  citation is stale); `LevelScene.cs:1763-1781,2133-2152,2187-2227` contains the
  frame ordering and pad scan (the older `:1540-1557,1931-1961` citation is stale).
  `PurchasePadSystem.cs:901-917,929-975` consumes pad commands;
  `CsacUnitSpawner.cs:1367-1403` contains the burst arm. The cited tests exist at
  `HeavyUnitRecordCensusTests.cs:31,64`, `HeavyUnitPurchaseEnableTests.cs:32,149,301,361`,
  `PurchasePathTests.cs:18,107` and `HeavyUnitOtherMapsTests.cs:8,18` under
  `tests/FutureCop.Assets.Tests/`.
- C citation correction: `gProcessTriggerEntityCommands.c:65-73` includes the bit
  clear and conditional slot-2 script; the older `:70-79` does not include the clear
  or its condition. `gInitTriggerAttachmentEntity.c:111-115` shifts only `unk68`;
  `unk6C` and `unk6E` receive the raw value. The older claim below that all three
  fields are shifted is inaccurate; `gTestEntityOverlap.c:104-128` scales the
  latter half-extents by 16 in its broad phase. The port census asserts its three
  6544-unit extents, not identical C field representations.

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
  `gProcessTriggerEntityCommands.c:65-78` never runs it for an enable and the enable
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
`LevelScene.cs:980` uses) and checks, for the four heavy pads of each mission: kind, id,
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
3. **Port:** `LevelScene.cs:1768-1786,2138-2158,2192-2232` runs the pad-specific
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

- The retail-data playtest acceptance remains unproven: no captured retail frame or
  window playtest was observed in this re-verification. The original report still
  needs the mission and bank at the refused press; a replay should also record the
  player, whether the generators appeared, and whether a fresh L1 edge was used.
  Reaching 50 does not immediately open a pad: the Cfun timer must evaluate and the
  next active message 6 must apply its command.
- P2's pair is now bought through a second-player input path on all five shipped missions:
  SLIM/JOKE through the direct split frame (see the base 80d9741 Status block) and CONFT/OVMP/HK
  through the menu-driven two-player session (see the base 408f4a3 Status block,
  `HeavyUnitPurchaseP2Tests`); the HK second-WALK-spawn blocker was fixed in package 1222
  (commit `f572915`). What remains is Kai's retail-data playtest — whether the purchase controls
  are visible and usable in the running game, which no scene test establishes. P1 purchases in
  scene tests do not establish what was visible or usable during the reported playtest.
  Do not invent a prompt.
- The older extent description in Implementation conflates C fields with scaled
  world-space values; see the Status history correction (base b4207f1a). The pad
  overlap-boundary divergence (base 80d9741) now lives in todo 311
  (`docs/todo/311-pad-pair-test-boundary-divergence.md`); its effect on the
  reported symptom remains unestablishable without a retail replay.
