## Problem

Precinct Assault still has turrets that look wrong and cannot be activated. Kai's playtest after PR
#45 (1 player): besides the turret family that Todo 112 made appear on the retail tick, there are
other gun positions on the map that render oddly and never become usable.

Related but distinct: Todo 36 covers grey remains / not-yet-erected turret state and the rebuild
timing; Todo 68 covers damage reaching a standing turret. Neither acceptance covers "renders oddly
*and* cannot be activated", so this todo carries that report on its own.
Todo 182 tracks whether shots from a firing turret damage Sky Captain, not whether the turret can be activated.

## Evidence

- Playtest report by Kai, 2026-12-01, after head `6e2ab3d` (PR #45): "es gibt noch andere geschuetze
  auf der map (precinct assault), die sehen irgendwie komisch aus und koennen nicht aktiviert
  werden".
- PR #52 playtest (`ff3104f`): Kai reports that the neutral ("wild") turrets are missing from the
  map. In the original he expects to select them and take ownership. It is not yet known whether
  these are the same records as the earlier report, or whether the missing representation is in
  the scene or the map interface.
- Todo 112 (merged in PR #45) fixed the startup countdown so Cfun T27/T29 arm the type-8 turret
  spawner on the retail tick; that family is therefore early and functional. The reported turrets are
  a different family or a different state.
- At the time of the report, not yet recorded (resolved in `## Implementation` and `## Status`): which map, which positions, which turret family (type byte / RPNS record), what
  "odd looking" means (grey remains, wrong model, wrong frame, missing parts), and whether
  "activate" is the purchase/arm action, the build state, or the attack arming that Todo 102 shows is
  never installed for type 11.

## Task

Identify the turret family at the reported positions from the disc data (CONFT records, spawner
commands) and compare its port rendering and activation path with the PS1 original. Fix only proven
deviations; if the odd look turns out to be a legitimate destroyed/erected state, say so and close the
todo instead of changing art.

## Parity audit

- **.NET vs PS1 — affected instance not identified; not safe to assume a missing activation.** `Type11AttackKeyTests.cs:41-62` identifies 12 CONFT type-11 spawner records and 24 map records; the live-spawn case (`:66-102`) confirms no attack slot. `gHandleType11EntityMessages.c:60-100` also does not install one. This can explain inactivity **if** the reported object is type 11, but does not explain an odd-looking model or rule out a different type/state.
- **Resolution.** Locate one reported object in a matched PS1 and port scene (map, world cell, team and screenshot). Decode the record offset/type and separate base/child pose, variant, build state and scheduler or input event. Compare type 11 to `gHandleType11EntityMessages`, type 8 to `gUpdatePropTick.c:170-195` and destroyed bases to Todo 36. If the record is only a stand, do not add an activation action it never had. Carried out in `451f043` for the type-8 half (see `## Implementation`); the type-11 emplacement half of the same compounds is Todo 102 (no attack slot) plus Todo 228/229/230 (load, tick, draw, UV offset).
- **Reuse.** `Type11AttackKeyTests` for non-firing props, `TurretFireDeliveryTests.ConftType8Turret26_FireRequestBecomesSceneShot_DirectionFollowsTurretPose` for the working linked family, and `csac-spawner.vectors` for slot timing only. None identifies the reported object.
- **New tests.** Once identified, lock the exact record/model/pose in a real rendered frame and test its original activation input/script and expected follow-up state. Use a nearby different family as a control, or assert no activation if the matched retail object is inert. Until then keep both symptoms unconfirmed.

## Acceptance

- The reported family is named with its record offset and C evidence.
- Each visible deviation is either fixed with a production-path test or proven to match the original.
- A turret of that family can be activated in the same way as in the original, verified through the
  production input path.
- Identify the original representation and takeover input for the reported neutral turrets. At a
  verified retail location the turret is visible, can be selected as in the original, and changes
  to the correct team when taken over. Verify through live input and the actual renderer.

## Status

Code acceptance met (commit `451f043`; `CornerTurretActivationTests` 2/2, `ConftPlayerCaptureTests`
10/10 and `EntityUvOffsetTests` 4/4, all green on `1873c7a` with `FC_REQUIRE_RETAIL=1`); only Kai's
personal playtest remains.

- **Bullet 1 — met.** `451f043` and `## Implementation`: the paused half of the type-8 `Csac` family,
  `tSAC` +0x10 bit 0 (`80060E74.c:124-136`, `800616A0.c:62-73`), records 45, 85, 157, 158, 162, 176,
  180, 182, 184, 198, 199, 202, 203, 217, 220, 224 at the four corner compounds, two slots per cell.
- **Bullet 2 — met.** No gun of that half stands at level load, in retail and in the port
  (`CornerGunIsBoughtAtTheCompoundPadAndThenStands`: nothing spawned in 120 frames, all 16 slots
  flagged). The animated type-11 emplacements of the same compounds, which
  `LevelSceneTerrainSigns.cs:25` still leaves to the actor path, are loaded, ticked and drawn as
  `CactType11Entity` since `2fcc018` (`AnimatedType11ActorTests`, incl. CONFT record 245's faces and
  pixels) and their team UV offset is applied since `af25f89` (Todo 230).
- **Bullet 3 — met.** `CornerGunIsBoughtAtTheCompoundPadAndThenStands`: pad 152 → command 0x7A →
  pad 150 → script `SPAWNERCMD(157/158, 0x46, 1)` → the spawner emits both as
  `LinkedTurretPlacement` (Cobj 20/21, attack key 3), all through `AdvanceSoloFrame`.
- **Bullet 4 — met.** The takeable neutral objects are the type-0x24 outposts (32 in `CONFT.MIS`,
  `LevelScene.cs:557`), drawn with parent model and child part (`LevelScene.cs:3857-3877`). The
  original takeover input is *not* a selection UI: it is proximity plus a fresh L1 special press
  (`control +0x40 == 0`, `8002D1A0.c:137-152`; `LevelScenePlayerCapture.cs:36-45`).
  `ConftPlayerCaptureTests.OutpostRequiresFreshSpecialPressWhileInRange` claims CONFT outpost 113
  through the pad path (team 1, score 1, latch one-shot), and
  `EntityUvOffsetTests.ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster`
  asserts that outpost and its child in the production `Render` stream before the press and the
  +0x92/+0x93 UV shift after it.

### In-game checklist (Kai)

- Map CONFT, Precinct Assault, 1 player, Sky Captain.
- Neutral turrets: walk into the reach of an unclaimed outpost (the corner compounds at cells
  (10..11, 16), (10..11, 9), (18..19, 9) and (18..19, 16)) and press L1 once with the tower in front
  of you. Must be seen: the tower visible with its own team colour, one press turns it to your team,
  the HUD score rises by 1, a second press books nothing, and the radar blip follows the claimed
  team (`8002D1A0.c:207`).
- Paused corner guns: hold at least 30 credits, step onto the one pad of a compound that is already
  enabled (CONFT pad 152), then onto the gun pad beside it (pad 150). Must be seen: two linked
  gun/base turrets stand on that compound for your team and turn and fire; the other team's twins
  stay absent until that side pays.
- If a standing bought corner gun still looks wrong or stays inert, report the compound cell: that
  look is Todo 250's subject, the activation chain above is not.

## Open

- Family and positions are resolved (see `## Status`); the only item left is Kai's playtest above.
- The captured-tower look and the inert captured tower of the 2026-12-13 playtest are tracked
  separately in Todo 250, not here.

## Implementation

Identified: the reported guns are the paused half of the CONFT type-8 family, and their
inactivity is the original's paid, script-gated activation. No port behaviour changed — the port
already runs the whole chain end to end; the two tests of
`tests/FutureCop.Assets.Tests/CornerTurretActivationTests.cs` pin the reading.

- **Records.** CONFT carries 32 type-8 `Csac` records, all with the linked gun/base pair Cobj 20/21.
  Sixteen are the standing "base defender" turrets of the two home pads (tSAC +0x10 = 0). The other
  sixteen ship with tSAC +0x10 bit 0 set, i.e. a paused spawner (`80060E74.c:124-136`,
  `800616A0.c:62-73`): ids 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220,
  224 at cells (10,16)/(11,16), (10,9)/(11,9), (18,9)/(19,9), (18,16)/(19,16) — the four neutral
  corner compounds, two slots per cell, one per team. No gun stands there at level load.
- **Activation is original.** The pause is cleared only by `gApplyRegisteredSpawnerCommand` command
  0x46 with a non-zero argument (`800614BC.c:44-52`), whose only caller is script VM opcode 60
  (`gApplySpawnerCommandById`, `8006158C.c:41-52`, `80069D68.c:394-396`). In CONFT the only bytecode
  that issues `SPAWNERCMD(157, 0x46, 1)`/`(158, 0x46, 1)` is the slot-0 script of type-14 pad 150
  (RPNS offset 215, obj+0x94), the "buy the corner gun for 2 credits" action (debits `S[25]`, bumps
  `S[27]`, cap 20). That pad loads disabled (`tACT` +0x28 = 0x36, obj+0xA0 bit 0x10 set), and message
  10 rejects every pair while the bit is set (`gDispatchTriggerAttachmentEntity.c:104-110`); bit 0x10
  is cleared by command 0x7A(1) (`gProcessTriggerEntityCommands.c:65-78`), which the compound's own
  pad 152 (A0 = 0x06, RPNS offset 327) issues once the payer's `S[25]` exceeds 29.
- **Port parity.** All three links are ported and were exercised through the production path
  (`AdvanceSoloFrame` → pad walk → `TryTriggerPad` → `RpnsScriptVm.Execute` → `ApplyPadCommand7A` /
  `CsacUnitSpawner.ApplyCommand` → `gUpdateRegisteredSpawners` drain). With `S[25]` above the gate the
  compound purchase enables pads 150/151 (0x36 → 0x26), the gun pad's script unpauses 157 and 158,
  and the spawner emits both as `LinkedTurretPlacement` (gun 20 on base 21, key 3) — rendered standing
  on their pads in the same frame set. The other team's twins (85, 162) stay paused and emit nothing.
  A player who never holds 30 credits at the compound sees exactly the reported "odd and unusable"
  state; that is the original gate, not a missing path.
- **Not this todo.** The same compounds also carry 16 Cact type-11 records (models 28/29) that
  `LevelSceneTerrainSigns.cs:25` skips because their model carries animation clips; that missing
  emplacement art is the parallel type-11 analysis, not an activation gap.
- **Proof.** `CornerTurretActivationTests` (2 tests, both RED under a scratch mutation: a no-op
  `ApplyPadCommand7A` and an inverted status clear in `CsacUnitSpawner.ApplyCommand`).
