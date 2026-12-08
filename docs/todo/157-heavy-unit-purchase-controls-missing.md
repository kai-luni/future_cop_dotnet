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

### Identification from the disc data (`PA/*.MIS`, `FC_RETAIL_DISC`)

Both heavy units are bought at **`Cact` type 14** trigger attachments of a main base, not at the
type-95 map zones of the small units (CONFT `106`/`107` are the heli/tank zones, `108`/`109` the P2
pair). The pads carry `tACT +0x24 = 409` (box radius `409 << 4 = 6544`,
`gInitTriggerAttachmentEntity.c:111`), `+0x28 = 0x16` (flags), `+0x29 = 2` (selector: the player
entity's `+0x14`), `+0x2A = 12` (P1 record id) or `16` (P2). Their slot-0 scripts are:

| map | P1 heavy tank | P1 aircraft | P2 heavy tank | P2 aircraft |
| --- | --- | --- | --- | --- |
| CONFT | `Cact 47`, pool `0x63F` → `SPWID(Csac 7, 0x47)` | `Cact 51`, `0x65F` → `Csac 8` | `Cact 53`, `0x67F` → `Csac 57` | `Cact 55`, `0x69F` → `Csac 6` |
| OVMP | `47` / `0x63B` | `51` / `0x65B` | `53` / `0x67B` | `55` / `0x69B` |
| HK | `47` / `0x657` | `51` / `0x677` | `53` / `0x697` | `55` / `0x6B7` |
| SLIM, JOKE | `Cact 8` / `0x695` → `Csac 17` | `Cact 10` / `0x6B5` → `Csac 24` | `Cact 14` / `0x649` | `Cact 6` / `0x675` |

Unit identity from the `Csac` templates: **Csac 7 = type `0x1C` (28), `Cobj` 37, health 3000** (the
heavy tank) and **Csac 8 = type `0x09`, `Cobj` 42, health 2000** (the large aircraft). The map's
helicopters are type `0x09` **`Cobj` 22, health 150**, so "large aircraft" is the `Cobj`-42 record.
P2 is Csac 57 (type `0x1C`, `Cobj` 37) and Csac 6 (type `0x09`, `Cobj` 42).

### Gates in the original

- **Load state**: `tACT +0x28` becomes `unkA0` (`gInitTriggerAttachmentEntity.c:115`); bit `0x10`
  means closed, bit `0x04` is the L1 press-edge gate, bit `0x02` the `D_8009FA58` filter.
- **Contact test**: `gDispatchTriggerAttachmentEntity.c:105-107` (func_8003151C, message 10) returns
  0 while `unkA0 & 0x10`; `:109` then calls `gTestEntityFieldMatch(unkA1 = 2, unkA2 = 12, ...)`, whose
  flag-argument arm (`gTestEntityFieldMatch.c:110-126`) sweeps each `D_8009FA58` entry's
  `unkAC->unk40`; `:115` drops a repeat contact in the same frame while bit `0x04` is set.
- **Credits**: the pad script tests `gGameSession[25]` (P1) / `[26]` (P2) `> 49` (op 35 = `b < a`,
  `push 25; load; push 49`) and subtracts 50 (op 52) before `SPWID`. It latches `ScriptVars[18]`/`[20]`
  (`[19]`/`[21]` for P2) with op 32, and only the bought unit's retire script clears that word again.
- **The enable window**: no base-ownership, team or player-mode gate exists. A one-shot `Cfun` timer
  action opens both pads: `tEXT 0x342` (P1) / `0x358` (P2) sends op-56 `cmd 0x7A` `arg 1` to tags
  `47`/`51` (resp. `53`/`55`), and its trigger `tEXT 0x33D`/`0x353` is the same `score > 49` test.
  `gTickScriptTimers.c:51-58` runs the action only for a non-zero trigger and decrements the timer's
  count (1) afterwards, so the window opens once per mission and never closes again.
  `gInterpretEntityScript.c:378-384` (op 56) → `gSendCommandByTag.c:61-68` → `gSendEntityCommand`
  → the pad's four `+0x0C` slots → `gProcessTriggerEntityCommands.c:65-79` (the `0x7A` arm clears bit
  `0x10` of `unkA0`). `SLIM`/`JOKE` name different record ids in the same action script, so the ids
  are map data, not a port constant.

### Port comparison (measured, not assumed)

`PurchasePadSystem.LoadFromMission` reads both words from the record (`+0x28`/`+0x29`/`+0x2A`), the
`Cfun` table and the `tEXT` payload, and `AdvancePurchasePads` ticks the timers before the type-14
walk of the frame (`LevelScene.cs:1511`), so the timer's op-56 send reaches
`OnCommandByTag` → `ApplyPadCommand7A`, which reproduces `gProcessTriggerEntityCommands.c:65-79`
instruction for instruction. Measured on all five maps with retail data and no test hooks: with the
bank pinned at 49 the pads stay closed past more than one timer period; at 50 the same bytecode opens
all four heavy pads within one period (`T30` count 1 → 0), the generator props `Csac 50`/`52` of the
same action spawn, and a later L1 press edge on the pad debits exactly 50 and launches the unit.

**No production deviation was found** in the heavy-unit enable or purchase path, so nothing was
"fixed": the earlier report is not reproducible on the current scene, and the gap was coverage, not
behaviour. What the two older tests could not show - they call the pad, force `Flags`, or force
`Timers[30].Remaining` - is now covered by
`tests/FutureCop.Assets.Tests/HeavyUnitPurchaseEnableTests.cs`:

- `ConftHeavyUnitPadsStayClosedBelowTheScoreGateAndOpenFromTheCfunTimer` pins the record kind, the
  pads' start state, the two script offsets, the timer's trigger/action offsets and count, then
  advances the live frame with the bank at 49 (closed, one-shot unconsumed) and at 50 (both pads open,
  one-shot consumed) - no `Flags` write, no `Remaining` write, no `ApplyPadCommand7A` call.
- `ConftHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSoloFrame` opens both pads the same
  way and then buys: pad `47` debits 50 exactly once, latches `ScriptVars[18]` and spawns `Csac 7`
  (type `0x1C`, `Cobj` 37); pad `51` debits 50 exactly once, latches `ScriptVars[20]` and spawns
  `Csac 8` (type `0x09`, `Cobj` 42); a further press edge re-triggers the pad but is denied with
  sfx 73, spending nothing.

RED proofs (each mutation applied, run, reverted byte-identically):

- opening the type-14 pads at load (`Flags &= ~0x10` in the loader) → test 1 fails at
  "the pad starts closed (tACT +0x28 bit 0x10)";
- deleting the `0x7A` arm of `PurchasePadSystem.OnCommandByTag` → both tests fail
  ("Cfun T30 did not open pad 47 through the tag dispatch" and the enable assertion).

### Open

- **Kai's playtest still has to settle the visible side.** Nothing here proves the pads are
  *discoverable* in the window: retail draws no pad geometry, the only cue is the `Csac 50`/`52`
  generator props spawned by the same timer action plus the HUD score, and the todo-111 prompt
  question is still open (`no original draw path found`). Whether `50` credits and the L1 press are
  reachable "in the state the original offers them" at the CONFT P1 base is a playtest call, not a
  test-suite call.
- Known, non-visible parity shortcut kept as is: the port applies the `0x7A` pair inline in the
  issuing script, while retail queues it in the pad's `+0x0C` slots and runs it from the pad's
  message 6 (`gDispatchTriggerAttachmentEntity.c:124-125`). End state is identical, one frame
  earlier. Changing it would move the enable behind a second frame boundary and needs its own todo;
  it cannot explain "the control is missing".
- `SLIM`/`JOKE` heavy pads (ids `8`/`10`, `14`/`6`) are opened by the same timer mechanism and were
  verified by probe only, not pinned by a second regression.
