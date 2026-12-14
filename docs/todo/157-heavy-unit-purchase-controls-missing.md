## Status

Open: the bank and mission of the reported failed purchase remain unknown. On base
`22742456c615856ac4774b1d7b65c1c1b26839d2`, the required retail Assets suite passed
4972/0/0 and Gpu passed 144/0/0, both exit 0; the menu build also exited 0. No gameplay
implementation change was needed for this verification.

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

`PurchasePadSystem.LoadFromMission` reads the record words (`+0x28`/`+0x29`/`+0x2A`), the
`Cfun` table and the `tEXT` payload. On this base `AdvanceSoloFrame` processes pad message 6 before
the type-14 walk and ticks Cfun later, after registered spawners. Its timer op-56 sends reach
`OnCommandByTag`, which queues them on the pad; the next active message 6 calls
`ApplyPadCommand7A`, reproducing `gProcessTriggerEntityCommands.c:65-79`. Earlier probes measured
all five maps: with the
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

### Second attempt: independent verification of the gate, then the visible side

The first attempt could only show RED by mutation because it found nothing to fix. This attempt
re-derived the load-bearing parts from the shipped data and then answered the question it left open -
*what does the original show at those pads* - on its own:

- **The bytecode, decoded by hand.** The `Cfun` `tEXT` payload of the live mission (`_timerBytecode`,
  `PurchasePadSystem.cs:321`) is `0x7B0` bytes. `T30`'s trigger at `0x33D` is
  `99 10 B1 23 00` = push `25`, op 16 load, push `49`, op 35 (`a < b`, i.e. `49 < gGameSession[25]`),
  end. Its action at `0x342` is `AF FA 81 38` / `B3 FA 81 38` = tag `47` / tag `51`, cmd `0x7A`,
  arg `1` through op 56, then `B2 C7 80 3C` / `B4 C7 80 3C` = spawner `50` / `52`, cmd `0x47`,
  arg `0` through op 60. That is the *whole* action: the pads open and two props spawn, nothing else.
- **The frame loops match their C line for line.** `PurchasePadSystem.TickTimers`
  (`:1460-1482`) against `gTickScriptTimers.c:51-66` (skip `count == 0`, fire only on
  `remaining < 0`, re-add the period, run the action only for a non-zero trigger, decrement `count`
  when it is positive) and `ApplyPadCommand7A` (`:835-852`) against
  `gProcessTriggerEntityCommands.c:65-79` (clear `unkA0` bit `0x10`, run `unk9C` when bit `0x20`
  was set, else set bit `0x10`).
- **The pads exist in the running viewer.** `MenuFlow.StartScene` builds the level with
  `EnableCsacSpawner` and calls `EnableFiring` (`tools/FcMainMenu/MenuFlow.cs:308-310`), which runs
  `EnableObjectives` (`src/FutureCop.View/LevelScene.cs:384`); that is where `_purchasePads` and the
  spawner are created (`:664-671`). No viewer path skips them.
- **The buy works off the pad's own ground, not a test-forced Y.** `IsInsidePad` compares Y as well
  (`PurchasePadSystem.cs:1285-1294`), and `LevelGround.Height` at the heavy pads is `0`, exactly the
  `WorldY` the loader stores (`groundHeight` at `:708`), so the existing tests' `walker.Y = pad.WorldY`
  is the production height rather than a convenience. A probe standing only on the pad's XZ in
  `AdvanceSoloFrame` opened pad `47` at `50` credits, fired it with one L1 edge
  (`Triggered`, `Accepted`, sfx 63, `50 -> 0`) and launched `Csac 7` (type `0x1C`, model 37) plus the
  `Csac 50` generator. No production deviation.

### The visible side (what Kai actually reported)

Retail shows **no prompt, no icon and no highlight** for these pads:

- No 2D or renderer file reaches the pad classes. Grepping the whole PS1 source for the four handler
  symbols (`8003151C` type-14 dispatch, `80031C74` map-zone node, `80031004` pad commands,
  `80030DE0` pad init) leaves only `gameplay-ai/*` consumers plus the two boot-frontend tables
  `gGetEntityHandlerForType.c:19` and `gRetireEntity.c`; nothing under `gpu-2d-hud` or
  `renderer-scene`. The pad's message handler draws nothing either
  (`gDispatchTriggerAttachmentEntity.c:104-120`).
- The in-game HUD is fully enumerated at `gDrawInGameHud.c:176-313`: health bars, score block,
  four counters, objective label, stage line, markers. There is no purchase text and no pad icon to
  port, which is the same `no original draw path` that closed the todo-111 prompt acceptance.
- The cues the original does give, and which the port reproduces:
  the base's model-62 pad plates (drawn as `SceneProps`, `LevelScene.cs:3078-3106`; their facing is
  todo 184's open defect, not a missing control) and the two type-`0x0B` generator props that the
  enable action spawns at the pads - `Csac 50` (model 35) at pad `47`, `Csac 52` (model 36) at pad
  `51`, resolved through `gGetEntityHandlerForType.c:72-73` -> `gType11EntityHandler` and drawn from
  the live entity list (`LevelScene.cs:3259-3285`). Both models ship (`10` vertices,
  `x=[-154,153] y=[-1,451] z=[-156,188]`), so the prop is small: about `40%` of a pad plate's
  `x` span (`Cobj` 62 is `x=[-381,380] z=[-50,1300]`).
- Render evidence (the scene's own 320x240 frame, walker on pad `47`, camera
  `LevelCamera(30, 35, 0x1C00)`): at `49` credits the frame holds the plate and the mech and no prop;
  at `50` the same camera adds exactly the two generator primitives (45 -> 47 queued) and 66 changed
  pixels in a 17x20 box at the pad. The player sees an unlabelled plate until the gate opens and a
  small prop afterwards - in the port and, as far as the shipped data goes, in the original too.

`ConftHeavyPadsSpawnTheirGeneratorPropsOnlyWhenTheScoreGateOpens` pins that cue: both `Csac 50`/`52`
records resolve to a shipped model, none exists at `49` credits, both appear at `50` with type `0x0B`
and models 35/36 inside their own pad's trigger box. RED arm: deleting the `op 60` arm of
`RpnsScriptVm` (`:402`) reds it (and, because the buys also queue through op 60, the launch test).

### Open

- **Both attempts land on the same verdict, so what is left is one playtest question: at which bank
  did the failed purchase happen?** Neither retail nor the port tells a player that a pad needs
  `> 49` credits: there is no prompt, no icon and no highlight in the original. Todo 111 settled the
  press-vs-standing question (a fresh L1 edge spends, zone occupancy does not) and closed on the same
  `no original draw path` finding - the solo frame draws only the in-game HUD, the status text and the
  demo banner (`build/us/superai_partial/future_cop_partial_targets/sources/func_800271A4.c:124,141,158,163`).
  A heavy-pad hint invented here would not be original behaviour and must
  not be added. Below `50` the pad staying dark is the correct routing - above `50` the only cue is
  the small generator prop, which may not read as a control. The replay has to record the mission,
  the bank value at the refused purchase and whether the two type-`0x0B` props were on the pads.
- Unverified in this attempt: no retail binary or capture was available, so "what the original
  draws" rests on the code census above plus the shipped models, not on a captured retail frame.
  The model-35/36 footprint is a weak cue in either rendering; nothing in the data makes it bigger.
- Known, non-visible parity shortcut kept as is: the port applies the `0x7A` pair inline in the
  issuing script, while retail queues it in the pad's `+0x0C` slots and runs it from the pad's
  message 6 (`gDispatchTriggerAttachmentEntity.c:124-125`). End state is identical, one frame
  earlier. Changing it would move the enable behind a second frame boundary and needs its own todo;
  it cannot explain "the control is missing".
- `SLIM`/`JOKE` heavy pads (ids `8`/`10`, `14`/`6`) are opened by the same timer mechanism and were
  verified by probe only, not pinned by a second regression.
