## Problem

The port's type-14 purchase-pad position gate is a per-axis box that is wider
than the retail gate, so a walker can stand where the port fires a heavy-unit
pad but retail's collision-grid pair sweep would never deliver the contact.
Carved out of the heavy-unit purchase controls at package base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`
(pkg 1222); that work keeps the retail-playtest and P2-coverage items and points here
for the boundary divergence. This is a load-time/shape divergence established
from the C decomp and the disc records, not a claim that a retail device or
captured frame was observed.

## Evidence

- Port gate: `PurchasePadSystem.IsInsidePad`
  (`src/FutureCop.Game/PurchasePadSystem.cs:1406-1415`, called from the pad scan
  at `src/FutureCop.View/LevelScene.cs:2227`) tests per axis
  `|d| - player.Radius - pad.Extent < 0`, strict. Type-14 pads load with
  `radius = rawRadius << 4` on all three extents
  (`src/FutureCop.Game/PurchasePadSystem.cs:770-786`, the shift at `:775-776`,
  the triple at `:783`). The player radius is the walker model's frame-record
  word: `LevelScene.PlayerCollisionRadius` (`src/FutureCop.View/LevelScene.cs:1648-1649`)
  via `CollisionCoord.FromFrameBounds` (`src/FutureCop.Game/EntityLifecycle.cs:50-58`,
  radius `b[6] << 4`, height `b[4]`, width `b[7]` at `:57`).
- Disc re-derivation at this base (throwaway probe through the production
  loaders on the extracted CONFT.MIS, since removed): pad 47 at
  (593664, 0, 897286) with extents (6544, 6544, 6544) = `409 << 4`, flags
  `0x16`, selector 2, target 12, script0 `0x63F`, script2 `0x70F`; walker model
  15 frame-0 3DBB record `[0,189,16,132,189,164,283,211]`, giving radius
  `283 << 4 = 4528`, height 189, width 211; a constructed `LevelScene` on
  CONFT reports `PlayerCollisionRadius = 4528`, confirming the live player
  carries the model-15 frame-0 radius word.
- Retail init shifts only the radius word: `gInitTriggerAttachmentEntity.c:111-112`
  (`unk68 = def->unk24 << 4`, while `unk6C`/`unk6E` keep the raw 409) and
  `:113-115` (`unkA1`/`unkA2`/`unkA0` from `def->unk29`/`+0x2A`/`+0x28`). The
  model instance triple is written the same way: `gInitModelInstance.c:83-85`
  and `gSetModelFrame.c:74-76` (radius `<< 4`, the other two words raw from the
  frame record).
- `gTestEntityOverlap` — broad-phase sums `(unk46a + unk46b) * 16` at
  `gTestEntityOverlap.c:107` (X/Z) and `(unk44a + unk44b) * 16` at `:126` (Y),
  rejecting only when the sum is below `|d|` (`:110-112`, `:119-121`,
  `:128-130`, so equality overlaps) — is wired only to type 0x26 under
  message 10 (`gDispatchTriggerAttachmentEntity.c:111-112`), not to the
  type-14 heavy pads, whose message 10 carries no position test at all
  (`gDispatchTriggerAttachmentEntity.c:104-120`: closed bit `:106-108`, field
  match `:109`, same-frame control-phase reject `:115-117`).
- The operative type-14 position gate is the collision-grid pair sweep:
  `gProcessCellCollisionPairs.c:49-52` (`combined & 0x2200` gate `:49`,
  message-10 pair approvals `:50-51`, then `gTestEntityPairCollision` `:52`).
  The sweep computes an approximate radial horizontal distance
  (`gTestEntityPairCollision.c:45-57`) and its hit test (`:91-96`) requires that
  distance below `((w_pad + w_walker) << 4)` (`:92`) and `|dy|` below
  `((h_pad + h_walker) << 4)` (`:94`) before `gTestPartPairHit` (`:95`); the
  looser radius-sum gate at `:58-59` uses the shifted `+0x68` words. On hit the
  sweep delivers message 11 to both entities (`:98-100`).
- Worked example, re-derived from the disc at this base: with the shipped
  CONFT records the retail hit-test bounds are `(409 + 211) << 4 = 9920`
  horizontal and `(409 + 189) << 4 = 9568` vertical, against the port's
  `4528 + 6544 = 11072` on every axis. A walker at (603664, 0, 897286) — 10000
  units east of pad 47's centre — is inside the port's box (10000 < 11072, pad
  can fire) but fails the retail width-sum condition (10000 >= 9920); a pure-Y
  offset of 10000 likewise breaks the 9568 height-sum condition. The port's
  test is also per-axis where retail's horizontal test is an approximate radial
  distance, and it measures radius + extent where retail sums the raw width and
  height words scaled by 16.
- Call chain, pinned further this round: message 11 routes to
  `gApplyTriggerAttachmentContact` (`gDispatchTriggerAttachmentEntity.c:121-122`),
  which stamps `unkA4 = gFrameTime` (`gApplyTriggerAttachmentContact.c:78`) —
  the stamp `m10`'s same-frame control-phase check reads
  (`gDispatchTriggerAttachmentEntity.c:115-117`) — and, with `flagsA0` bit
  `0x02` set (the pads carry `unkA0 = 0x16`) and `unk94 != 0`, runs
  `gInterpretEntityScript(unk94, 0, target->unk14 & 0x7FFF, self)`
  (`gApplyTriggerAttachmentContact.c:100-104`); with bit `0x02` clear it retires
  the source entity (`:105-107`). So the message that would run the pad's
  purchase script is pinned to message 11 through the contact handler. What the
  decomp still cannot settle is whether `+0x94` actually holds the purchase
  script offset for a type-14 pad: `gInitEntityBase.c:107-115` writes the spawn
  offset triple at `+0x94`/`+0x98`/`+0x9C` (`off->x` at `+0x94`) and
  `gInitTriggerAttachmentEntity` calls the base handler first
  (`gInitTriggerAttachmentEntity.c:108`) without writing `+0x94` afterwards, so
  the two struct guesses conflict. The divergence verdict rests on the position
  gates, which are cross-validated across files, not on the script-dispatch
  word.
- Filtered context counts at this base (required-retail, after building the
  Assets test project; failed / passed / skipped, each exit 0):
  `HeavyUnitPurchaseEnableTests` 0 / 9 / 0; `PurchasePathTests` 0 / 44 / 0.
  The unfiltered full suite was not run here; the orchestrator runs it at the
  integrated head.

## Task

Reproduce the retail type-14 position gate in the port's pad scan: the
collision-grid pair test's shape — approximate radial horizontal distance
against the width-sum bound and `|dy|` against the height-sum bound, both sums
of the raw pad `+0x24` word and the walker's frame-record width/height words
scaled by 16 — instead of the per-axis radius + extent box, without inventing a
box and without changing the shipped records. First settle the `+0x94`
script-word conflict (from the disassembly if the decomp cannot), so the fix
lands on the production path retail actually uses rather than on an assumed
dispatch. Keep the C function boundaries, rounding and strictness.

## Acceptance

- A walker at the worked-example offset (10000 units east of CONFT pad 47)
  no longer fires the pad through the production scan, and a walker inside the
  retail sums (within 9920 horizontal / 9568 vertical for the shipped records)
  still does — asserted through the production path from the disc records, not
  from constructed fixtures.
- The new gate matches the C pair test's shape with exact citations
  (approximate radial distance, `<< 4` width/height sums, strictness, message-11
  contact delivery), and the `+0x94` question is either resolved or recorded as
  unresolved with the reason.
- The filtered classes named by the heavy-unit purchase work stay green at their current counts
  (`HeavyUnitPurchaseEnableTests` 0 / 9 / 0, `PurchasePathTests` 0 / 44 / 0 at
  base `4a190bb1`), and a targeted mutation of the new gate fails the new
  boundary test.
- Retail-device or captured-frame confirmation of the boundary remains separate
  evidence; no such result is claimed here.

## Status (2026-12-20, base 1b4759b, task/1223-311)
Delivered in pkg 1223 (task/1223-311); the residual criteria in Open remain open.

Ported the retail pair-test gate into the production pad scan. The type-14 scan in
`AdvancePurchasePads` now gates each pad/player pair with
`EntityPairCollision.ReachesPartTest(pad.PairCoord, playerCoord)`
(`src/FutureCop.View/LevelScene.cs:2248-2250`), the port's existing port of
`gTestEntityPairCollision` up to the narrow phase
(`src/FutureCop.Game/EntityLifecycle.cs:888`): approximate radial horizontal distance against
`((w_pad + w_walker) << 4)` and `|dy|` against `((h_pad + h_walker) << 4)`, behind the radius-sum
broad phase, all strict (gTestEntityPairCollision.c:45-59,91-94). `PurchasePad` now keeps the raw
tACT +0x24 word as `PairTestWord` (`src/FutureCop.Game/PurchasePadSystem.cs:61`, loaded at :804)
and exposes the pad entity's collision coordinate as `PairCoord` (:69: position, the shifted
obj+0x68 word as `ExtentX`, the raw obj+0x6C/+0x6E words); the walker coordinate comes from the
same `CoordOf` frame-0 words `UpdatePlayerTarget` publishes. The old per-axis box
(`PurchasePadSystem.IsInsidePad`, now :1428) is no longer called in production; it stays for the
map-zone box and the older direct callers. Message-11 delivery is unchanged: `TryTriggerPad` runs
the slot-0 script, which the +0x94 resolution below confirms is the retail word.

+0x94 verdict: RESOLVED from the disassembly. obj+0x94 holds script slot 0's rebased RPNS offset
(the purchase script), not a spawn offset; the decomp's `struct Offset` guess in `gInitEntityBase.c`
is wrong and there is no conflict with `gApplyTriggerAttachmentContact.c:100-104`. asm/us/main.s:
func_80024EC8 at 0x80024FA0-0x80024FCC adds D_8009F9F4 (gp+0x7E0; gp = 0x8009F214 per
0x8009659C-0x800965A0) to the request-header words +0x24/+0x28/+0x2C in place before the tag
switch dispatches 'Cact' to func_8004D6D4; func_8004D6D4 at 0x8004D8E8 stores the request block
into spawn-args+0xC; func_8002A5F4 at 0x8002A624-0x8002A654 copies
[args+0xC+0x24/+0x28/+0x2C] into obj+0x94/+0x98/+0x9C. Cross-validation: func_8004D958
(gRetireEntity) at 0x8004D98C-0x8004D9A8 runs the script at obj+0x98 (slot 1), matching the port's
`retireScriptOffset` = header +0x28. For CONFT pad 47, obj+0x94 = pool base + 0x63F, exactly the
port's `Script0Offset`.

Premise re-verified at this head from the shipped records and the C: the pair sweep admits
pad-walker pairs. The pad entity flags derive to 0x01A20291 (record word 0x00020290 &
0xFFBFFFFF, bit 0x80 -> 0x01000000 per gInitEntityBase, | 0xA00011 per
gInitTriggerAttachmentEntity.c:152): bit 0x4 clear (func_80062C3C at 0x80062DE8 skips flags & 0x4),
bit 0x200 set (satisfies combined & 0x2200 at gProcessCellCollisionPairs.c:49 and the hit test's
flags & 0x200), 0x800000 set (message-10 approval, the field match the port already models). The
walker carries 0x200/0x100/0x800000 (gInitPlayerUnit.c:204-208) and its message 10 approves
non-rider pairs (gHandlePlayerEntityMsg.c:88-93). Grid cells are 1<<15 units, so any pair inside
the 9920 width sum always lands in the same or an adjacent cell and is swept.

Boundary regression: `tests/FutureCop.Assets.Tests/PadPairTestBoundaryTests.cs` (new), driven
through `AdvanceSoloFrame` from the disc records (pad 47/51 Cact records, raw word 409, walker
model 15 frame-0 words 283/189/211 -> sums 9920/9568/11072): rejects at 10000 east (the worked
example), at 10000 up, and exactly on the width sum (strictness); fires one unit inside the width
sum on pad 47 (debit 50->0, ScriptVars[18], Csac 7 type 0x1C) and one unit inside the height sum
on pad 51 (ScriptVars[20], Csac 8 type 0x09).

Mutation proof (each state rebuilt with `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`, filter
`FullyQualifiedName~PadPairTestBoundaryTests`, rc captured on the next line): (1) old per-axis box
forced at the scan -> Failed 1 / Passed 0 / Skipped 0, rc 1, failing on
`Assert.Null(pad47.LastFire)` with the pad firing at 10000 east (Triggered, Accepted, 50->0) — the
divergence itself; (2) `PairCoord` reading the shifted extent instead of the raw word ->
Failed 1 / Passed 0 / Skipped 0, rc 1 (the gate loosens and arm A fires). Both restored from
pre-mutation copies (git checkout would have wiped the uncommitted fix); sha256 pair confirmed
identical before and after: e62db6c0a3a9fd74076560a3178aa2a147fc75410f5a1421afde64a3fd1762c7
(LevelScene.cs), 0998b513c044c67d1ced93c154af46f909a00e1d259b08dde6c61632445445be
(PurchasePadSystem.cs); rebuilt and green (0/1/0).

Filtered counts at this head (Failed/Passed/Skipped, each rc 0):
`HeavyUnitPurchaseEnableTests` 0/9/0, `PurchasePathTests` 0/44/0, `HeavyUnitPurchaseP2Tests` 0/3/0,
`HeavyUnitOtherMapsTests` 0/5/0, `CornerTurretActivationTests` 0/2/0, `MenuFlowTests` 0/76/0,
`LevelSceneRasterGoldenTests` 0/39/0 (digests unchanged), `PadPairTestBoundaryTests` 0/1/0;
supplementary pad drivers `Todo53PurchasePadEndToEndTests` 0/1/0, `PurchasePadInputEdgeTests`
0/3/0, and the remaining Pad* classes 0/14/0 (18/18 in one group run).
`HeavyUnitPurchaseEnableTests` needed no re-derivation.

Citation re-pins: the Evidence's port citations are of base 4a190bb1. At this base head the old
box call sat at LevelScene.cs:2240 (Evidence says :2227) and `PlayerCollisionRadius` at
:1661-1662 (Evidence says :1648-1649); `IsInsidePad` at PurchasePadSystem.cs:1406-1415 and the
type-14 loader at :770-786 were still accurate. Delivered head: gate at LevelScene.cs:2248-2250,
`PairTestWord`/`PairCoord` at PurchasePadSystem.cs:61/:69, loader :789-804, `IsInsidePad` :1428,
`ReachesPartTest` at EntityLifecycle.cs:888.

## Status (2026-12-21, base 08901699d26d921e6b7a754535eb52aca56e602c, task/1224-311)
Closed the three residuals left open by the pkg-1223 Status.

**Narrow phase modeled.** The type-14 scan gate is now `LevelScene.Type14PadPairGate`
(`src/FutureCop.View/LevelScene.cs:2310`, called at :2274): `ReachesPartTest` (the broad phase,
800620D8.c:45-94) AND `PartHitMask != 0` — the `gTestPartPairHit` narrow phase of 800620D8.c:95.
Pinned from the disassembly (asm/us/main.s, func_80061CAC at 0x80061CAC): the coord fields are mat
+0x04 (obj+0x2C), pos +0x34 (obj+0x5C), radius +0x40 (obj+0x68) and frame s16 +0x48 (obj+0x70) — the
decomp's gTestPartPairHit.c Coord comment (+0x28/+0x34/+0x3C) is wrong — and the shape pointer is at
model+0x34 (asm `lw $s6, 0x34($v1)`), the same word gUpdatePlayerEntity.c:285 reads as the frame
table: one 3DBB table serves both. Case 1/2 transforms the pad centre through the walker's inverse
view matrix (gBuildViewMatrix func_80018860 + func_8001A970, per-product middle-32-bit truncation
then the translation add) and tests the walker's 3DBB part boxes (record of the coord+0x48 frame)
against it with the pad's +0x68 radius through func_800618CC (0x800618CC): per axis
`|v - (centre<<4)| < (extent<<4) + radius`, strict, element 0 skipped when the count is 2 or more
(0x800618D4-0x800618E4). The pad carries no Cobj model, so the mode word is the walker's model+0xC
bit 27 alone; case 1 vs case 2 (cell order) does not change the verdict. The port's existing
`ModelPartCollision.HitMask` already modeled this; the scan now consumes it.

**obj+0x5C settled.** Retail's two consumers read different words: the map-zone/message-10 box
(func_80031C74, gTestMapZoneTrigger.c `struct Entity`: posX/Y/Z at +0x50/+0x54/+0x58, radius +0x68)
measures from the instance origin, while the pair test (800620D8.c:4) reads obj+0x5C/+0x60/+0x64,
which func_800588D4 refreshes every frame as the obj+0x2C basis transform of the frame record of
obj+0x70 (gUpdatePlayerEntity.c:281-286). The port now models both: the published D_8009FA58 target
keeps the origin words (unchanged, correct for the box consumers) and the pad scan builds the
instance coord through `CollisionCoord.FromModel` (`LevelScene.PlayerPairCoord`, :2327) — position
obj+0x5C, the +0x68/+0x6C/+0x6E words of the current frame record (gSetModelFrame.c:74-76), plus the
part pose. For the shipped walker frame-0 record [0,189,16,132,189,164,283,211] at the identity
basis the centre offset is (0, 3024, 256) world units, so the effective boundary in body-position
terms moves with it: due east the narrow phase binds first at |dx| < (132<<4) + 6544 = 8656 (inside
the broad 9920), and the vertical top quantizes to the GTE's 16-unit words.

**Legacy tests migrated; IsInsidePad removed.** `Todo53PurchasePadEndToEndTests` (:72) and
`PurchasePathTests.RaisedPadTriggerUsesThePlatformHeight` now assert through
`LevelScene.Type14PadPairGate` — the same predicate `AdvancePurchasePads` runs — with the walker
fixture binding the retail identity basis (gInitEntityBase.c:143 -> func_80013BD8 copies
gIdentityMatrix into obj+0x2C, gBindModelInstanceWithMatrix.c:55-64; MechSpawn.cs:47-48 does the
same), which AttachWalker's caller-supplied-initialization contract requires and a zero basis never
is. `PurchasePadSystem.IsInsidePad` (was :1428) had no remaining caller (the map-zone box is
`LevelScene.MapZoneBoxAccepts`) and is deleted. `RaisedPadTriggerUsesThePlatformHeight` re-derived:
the gate accepts on the platform and one GTE word below the top, and rejects from
ground + ExtentY - 15 up (the strict (614+189)<<4 = 12848 height sum against the 16-unit-quantized
obj+0x5C), where the old box asserted inside at ground + ExtentY - 1.

**Boundary test re-derived** (`PadPairTestBoundaryTests`): reject arms at 10000 east, 10000 up, and
exactly on the narrow east bound 8656 (the broad phase alone accepts it: octagonal 8715 < 9920,
3D 9424 < 11072, |dy| 3024 < 9568); fire arms one unit inside (8655 east on pad 47) and vertically
on pad 51 (body +6528 -> coord dy 9552 fires; body +6529 -> coord dy 9568, exactly on the strict
height sum, rejects). Record pins from the disc: walker model 15 flags 0x8A010173 (bit 27 set),
3DBB count 1 (element 0 tested), frame-0 record [0,189,16,132,189,164,283,211] -> narrow east bound
(132<<4) + 6544 = 8656; broad sums 9920 / 9568 / 11072 unchanged.

**Mutation proof** (each state rebuilt with `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`, filter
`FullyQualifiedName~PadPairTestBoundaryTests`, rc captured unpiped on the next line): dropping the
`PartHitMask` term from `Type14PadPairGate` -> Failed 1 / Passed 0 / Skipped 0, rc 1, failing on
`Assert.Null(pad47.LastFire)` — the pad fires at exactly 8656 east under the broad phase alone.
Restored byte-identically, sha256 before == after:
7a62d79d74b6385483f600525732ffeb8aefa6cfe6d54653ca46005dab8af06b (LevelScene.cs); rebuilt and green
(0/1/0, rc 0).

**Filtered counts at this head** (Failed/Passed/Skipped, each rc 0): `PadPairTestBoundaryTests`
0/1/0, `PurchasePathTests` 0/44/0, `Todo53PurchasePadEndToEndTests` 0/1/0,
`HeavyUnitPurchaseEnableTests` 0/9/0, `HeavyUnitPurchaseP2Tests` 0/3/0, `MenuFlowTests` 0/76/0,
`LevelSceneRasterGoldenTests` 0/49/0 (digests unchanged; no pin moved). Broad pad sweep (filter
`Pad|Purchase|HeavyUnit|Todo53|MenuFlow|LevelSceneRasterGolden|CornerTurret|SkyCaptain|CsacUnitSpawner`):
461 passed / 0 failed / 0 skipped. `HeavyUnitPurchaseEnableTests` needed no re-derivation.

Pre-commit re-verification (run again before the task/1224-311 commit): build 0 errors; every
filtered count above reproduced exactly, each rc 0; the mutation re-run (the `PartHitMask` term
dropped from `Type14PadPairGate`, rebuilt `--no-incremental`) -> Failed 1 / Passed 0 / Skipped 0,
rc 1, `Assert.Null` failure with the pad firing at 8656 east (Triggered, Accepted, 50->0); restored
byte-identically, sha256 before == after:
7a62d79d74b6385483f600525732ffeb8aefa6cfe6d54653ca46005dab8af06b (LevelScene.cs); rebuilt and green
(46/46 across `PadPairTestBoundaryTests`+`PurchasePathTests`+`Todo53PurchasePadEndToEndTests`, rc 0).

## Open

- Retail-device or captured-frame confirmation of the boundary remains separate evidence; no such
  result is claimed here.
- The narrow phase runs through the port's pre-existing `ModelPartCollision`; its box test was
  verified against the func_800618CC asm this round, and its GTE transform rounding follows the
  port's established per-product middle-32-bit truncation pattern (checked pattern-wise against
  func_8001A970 / func_80018860), but no captured-hardware vector exists for the pad pair itself.
- Test fixtures that attach a raw `MechBody` without binding the obj+0x2C basis (most pad test
  classes, outside this task's allowed paths) carry a zero basis, which no retail state has: for
  them the obj+0x5C transform degenerates to the 16-unit-truncated body origin and the narrow phase
  maps every pad centre to local (0,0,0), which the shipped frame-0 part box contains, so their
  gate reduces to the broad phase. Those classes stay green (461/461 sweep) but do not exercise the
  narrow phase; the classes touched here bind the retail identity basis.
