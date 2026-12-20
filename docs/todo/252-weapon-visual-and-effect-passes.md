## Status (2026-12-20, base `408f4a3`, task/1223-252)

Docs-only premise correction. Open item 4's premise ("no shipped action-0x11 column installs the
kind-0x57 emitter the sweep gate requires") is false and is corrected here; the follow-up is split
to `docs/todo/315-action-11-beam-sweep-effect.md`, BLOCKED on
`docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md` (parallel worker, this package).
Measured at this base with a read-only Python re-implementation of
`MapObjectRegistry.LoadFromMission`/`ParseCsfxChunks` semantics (SHOC/SDAT packet-payload
reassembly plus the `D_8009F310` save/restore of `gParseCsfxChunks.c:44-117`) over the 15 shipped
`.MIS` archives in `build/disc/files`: 14 armed missions (CW/FE.MIS has no weapon registry), 28
action-0x11 halves (weapon id 0x12, halves 0/1 per armed mission); row-1 columns 0x64 (half 0) and
0x69 (half 1) install **kind 0x57 in all 14 missions (28/28 halves)** once the streams are
reassembled, where the raw scanner (`EnemySpawnTable.ScanBankRecords`,
`src/FutureCop.Game/EnemySpawnTable.cs:72-93`, via `SpawnTableFactory.FromMission`,
`src/FutureCop.Game/SpawnTableFactory.cs:134-140`) installs 0x59/0x5A (all five PA) or
0x59/0x5B/0x57 (CW, per mission). Mechanism (PA/CONFT.MIS): the Csfx stream installs the kind-0x57
records at row 1; the later Cact kind-0x59 (column 0x64) and kind-0x5A (column 0x69) records
install at row 0 in retail (row restored after each Csfx walk) but the raw scanner attributes them
to row 1, where they overwrite the 0x57 records; chunks split across the 0x1000-byte SHOC/SDAT
packet boundaries are also read through the packet headers (CONFT column-0x6B chunk at file offset
0x66fc8, split at 0x67000: raw +0x30 = 20291 / +0x52 = 0x400 vs reassembled +0x30 = 2048 /
+0x52 = 0x1C). Impact columns 0x66/0x6B (`def + 0x1A`) install kind 0x5C at row 1 in all 14
missions (+0x52 = 0x0E / 0x1C, cone bit 0x400 clear). Tests encoding the wrong expectation:
`NoShippedAttachmentColumnSpawnsTheEmitterKind`
(`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303-333`) and
`ShippedPlayerBeamImpactCandidatesIncludeFlaggedConeColumns`
(`tests/FutureCop.Assets.Tests/GroundMarkerConeCensusTests.cs:16-57`) — both read the raw scan and
are for todo 314's change to re-pin. The action-0x0F columns 0xAA/0xAF agree between both parses
(kind 0x5C, 28/28 lookups), so item 6's kind gate is not contradicted. Re-pinned citations: the
retracted Evidence bullet's C lines were re-pinned by content (`gSweepBeamSegments.c:253/:268/:280`
→ `gSpawnBeamContactImpact.c:80-128`, `D_8005CA04` at `gAttachPartEffect.c:244`); the drifted
`LevelScene.cs:1728,:2045,:3455` `IncrementSceneFrameCounter` citations (moved to
`:1733,:2050,:3436` by 1222 commit `f572915`) sit only in the historical base-named blocks below,
which stay untouched. No src/tests/tools change; no test run (docs-only).

## Status

Settled at base `80d974194737fe251f2778e1af804f1bf99079d3` (`80d9741`, branch `task/1221-252`,
2026-12-20): the armed-state reachability question (Open item 3) is answered, the stale
`LevelWeapons.cs:652-654` comment is fixed comment-only (3 lines replaced by 3, no line shift), and
Open item 6(a) is dropped as a duplicate of todo 278. Items 4-5, full-suite/GPU verification and
Kai's in-game playtest remain open.

**Armed-state reachability verdict (item 3) — settled: mode 3 is not reachable in a default shipped
session; it is reachable only through the shipped cheat-password unlock, which the port does not
model.** Every writer of the mode byte was grepped in the C and the port. C: the only interactive
stepper is `gStepPlayersOptionPane` (func_8007A7A0, `gStepPlayersOptionPane.c:48-147`), which steps
`D_8009F8F0[player]`; a down-step wraps to 3 only when `D_8009F3C1` is non-zero, else to 2
(`:65-71`), and an up-step wraps to 0 at 4 (flag set) or at 3 (flag clear) (`:92-101`) — confirmed
against the retail asm (`asm/us/main.s`, func_8007A7A0: `lbu $v0, 0x1AD($gp)` reads `D_8009F3C1`,
wrap constants 3/2 and 4/3). `D_8009F3C1` ships 0: the initialized word at vaddr `8009F3C0` of
`SLUS_007.39` (file offset `0x8FBC0`) is `0x00000000`, so the pane holds only 0-2 and mode 3 is
unreachable through the default menu flow. The confirm callback `gHandlePlayerJoinSelection`
(func_8007A5F0, `:71-73`, `:90`) copies `D_8009F8F0/F4` into session `+0x08/+0x98` and
`gInitMissionSelectState` (func_8007B004, `:59`, `:70`) copies them back; the session block
`D_8009FA94` and `D_8009F8F0` lie past the data-segment end `8009F800` (bss, boot 0). The only
writers that can raise the mode to 3 are the shipped cheat-password path —
`gApplyPasswordUnlocks` (func_8007EA78, `:231-233`) sets `D_8009F3C1 = f4` from a valid
10-character password (confirmed caller func_8007F1F8, the password commit handler), re-opening the
pane wrap to 3 — and a loaded profile record, whose saved `+0x08` byte func_80080984 writes back
into the session (documented in `gHandleProfileSlotWidget.c`); such a record can only have been
saved from a session already holding 3 (`gSaveSelectedProfileToCard` writes the live session `+0x08`
into the record). Menu path once the password flag is set: main menu → password entry → valid code
with flag f4 → player-setup option pane stepped to value 3 → confirm → any mission starts with
session `+0x08 = 3`, and `gResetPlayerWeaponLoadout.c:96-98` then sets both ammunition halves to
9999. Port: `PrecinctAssaultFrontEnd` has no option-pane stepper and no password decoder (grep:
`PlayerSelection` is only copied from/to `Session.PlayerOption` at
`PrecinctAssaultFrontEnd.cs:248,:269-270,:277`; tests inject it at
`PrecinctAssaultParityTests.cs:182-183`), so no ported path produces mode 3 and no production-path
test can be added until those front-end units are ported;
`ArmedLobeSpriteDrawsFromTheFieldToTheContact` (`DomeFieldContactTests.cs:318`) keeps its injected
`Reserve[0] = 9999` and is not a shipped-session proof.

**Stale comment fixed (comment-only).** `src/FutureCop.View/LevelWeapons.cs:652-654` now states that
the 1000-damage branch is gated on bit 2 (mask 0x4) of the block's flags word —
`gWeaponEffectUpdate.c:82-88` (`e->flags |= 4` / `e->obj->flags &= ~4`), consumed at
`gUpdateDomeFieldEffect.c:342,:353-354,:370` — and that the port models it as
`DomeEffectBlock.Armed` (`DomeEffectPool.cs:40`), set at `LevelWeapons.cs:581` and read at
`:741-766` and `:850`. The old text ("bit 4 ... which the port does not model") contradicted all of
this; the mesh `+0x18` bit 2 / dot-test gate (`:327-331`) stays documented at `:563-566` and `:850`.

**Comment-only gates** (run 2026-12-20, exact output):
- `python3 ~/.hermes/skills/productivity/future-cop/scripts/check_comment_only.py /home/kai-luni/git/fc-1221-252 80d974194737fe251f2778e1af804f1bf99079d3 src/`
  → `OK   comment-only  src/FutureCop.View/LevelWeapons.cs`, `files=1 code_changed=0`, exit 0.
- `python3 ~/.hermes/skills/productivity/future-cop/scripts/verify_matching_subset.py /home/kai-luni/git/future-cop-lapd-ps1 /home/kai-luni/.hermes/cache/scratch/pkg1221/gates-252 func_8005D8F4 func_8005D690`
  (the two C units the fixed comment cites) → `PASS func_8005D8F4: 1788 bytes, 4 bytes zero padding`,
  `PASS func_8005D690: 612 bytes, 12 bytes zero padding`, `verified 2/2 units, failures=0`, exit 0.

Retail required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`): the Assets project build exited 0 (27 warnings,
0 errors). Each class was run separately with
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<Class>"`:
- `Kind15ProximityTests`: exit 0, Failed 0, Passed 5, Skipped 0.
- `Kind15SpinAndOccupancyTests`: exit 0, Failed 0, Passed 2, Skipped 0.
- `CellEventConsumptionTests`: exit 0, Failed 0, Passed 9, Skipped 0.
- `DomeFieldContactTests`: exit 0, Failed 0, Passed 10, Skipped 0.
- `MuzzleEffectGeometryTests`: exit 0, Failed 0, Passed 8, Skipped 0.

Witness mutation (the delivered diff is comment-only, proven by the gate above; the witness targets
the armed-path gate this verdict concerns): `LevelWeapons.cs:581`
`block.Armed = block.Slot < WeaponSlots.Count && Slots.Reserve[block.Slot] > 0` → `block.Armed = false;`,
rebuilt with `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0), and `DomeFieldContactTests` ran red: exit 1, Failed 3, Passed 7, Skipped 0
(`ArmedLobeSpriteDrawsFromTheFieldToTheContact`, `ArmedLobeFacingTestMeasuresTheOriginNotTheCollisionCentre`,
`ArmedLobeSpriteFiresForACandidateTheNarrowPhaseRejects`). Restored by reverse edit (not
`git checkout`, which would have dropped the uncommitted comment fix); SHA-256 before/after both
`14c313c18d9bac4ebeb9bd944512d4e1937e3810cb79bc32e91b6929a95973f6`; the `--no-incremental` rebuild
exited 0 and all five filtered classes reran green with the counts above. The full Assets and GPU
suites were not run at this base; the orchestrator owns integrated-head full-suite verification.

### Previous status (historical, `7bcba6b`)

Re-verified on branch `task/1219-252` at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`.
This is a docs-only re-verification: items 4-5, item 6(a) (cone branch, todo 278), the
shipped-data armed-dome reachability qualification below, full-suite/GPU verification and in-game
playtest remain open. The prior shipped-data census alone does not prove the armed dome unreachable
in all modes: `WeaponSlots.Reset` scales `AmmoB` at `src/FutureCop.Game/WeaponSlots.cs:84-107`,
and mode 3 supplies `9999` even for zero at `:119-124`; `LevelScene.EnableFiring` passes the session
option at `src/FutureCop.View/LevelScene.cs:578-594`, and `LevelWeapons` reads the reserve at
`src/FutureCop.View/LevelWeapons.cs:578-581`. The original also sets both values to 9999 in mode 3
(`gResetPlayerWeaponLoadout.c:85-101`). Whether that mode reaches the armed branch in a shipped
interactive session is not established here. An armed-path test uses injected reserve under the
default setup; it is not a shipped-session reachability proof.

The production paths are present: kind-15 spin rebuild at `src/FutureCop.View/LevelWeapons.cs:1156`,
shot draw at `src/FutureCop.View/LevelScene.cs:5502-5525`, occupancy guard at
`src/FutureCop.Game/MapObjectRegistry.cs:2101-2107`; dome armed flag at
`src/FutureCop.Game/DomeEffectPool.cs:40`, lobe/armed geometry at
`src/FutureCop.View/BeamGeometry.cs:338-349,:407-465,:489-520` and contact path at
`src/FutureCop.View/LevelWeapons.cs:688-773`; marker tick at
`src/FutureCop.View/BeamGeometry.cs:828-880`, spawn and flat/cone gate at
`src/FutureCop.View/LevelSceneEnemyVisuals.cs:228-232,:257-274`, node width at
`src/FutureCop.Game/SpawnTableFactory.cs:302-324`, phase at
`src/FutureCop.View/LevelScene.cs:1728,:2045,:3455`. The PA attachment census is at
`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303`; the PA/CW weapon cell census is at
`:347` and the node-width witness at `:439`; the PA dome census and injected-armed test are at
`tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs:508,:318`. The named production and test files
are unchanged from `b4207f1a`, but the stale evidence references below are corrected at this head.
`LevelWeapons.cs:650-654` still says the armed flag is not modeled; its actual implementation at
`:741-764` contradicts that old comment. No source was edited here.

Retail required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`): the Assets project build exited 0 (27 warnings,
0 errors). Each class was run separately with `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<Class>"`:
- `Kind15ProximityTests`: exit 0, Failed 0, Passed 5, Skipped 0.
- `Kind15SpinAndOccupancyTests`: exit 0, Failed 0, Passed 2, Skipped 0.
- `CellEventConsumptionTests`: exit 0, Failed 0, Passed 9, Skipped 0.
- `DomeFieldContactTests`: exit 0, Failed 0, Passed 10, Skipped 0.
- `MuzzleEffectGeometryTests`: exit 0, Failed 0, Passed 8, Skipped 0.

Witness: changed `SpawnTableFactory.BuildNodeWidth(short, short?)` to `return rawWidth;`, rebuilt
with `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0), and ran `CellEventConsumptionTests` filtered: exit 1, Failed 3, Passed 6, Skipped 0.
Failures: `BuildNodeWidthMatchesGBuildNodePlacementArms`,
`ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame`, and
`EveryShippedWeaponCellEventReachesTheGroundMarkerField`. Restored via `git checkout --`,
SHA-256 before/after both `c612b84ecbdf83e0f60e8531ad2d6fd68802a7f12217fde745b1db091741e046`;
the no-incremental rebuild exited 0 and the same filter exited 0, Failed 0, Passed 9, Skipped 0.
The full Assets and GPU suites were not run at this base; the orchestrator owns integrated-head
full-suite verification.

### Previous status (historical, `b4207f1a`)

Partly delivered, kept open for items 4-5, item 6(a) (cone branch, todo 278), the data-latent
armed dome branch (item 3), full-suite / Gpu verification, and in-game playtest.
Re-verified at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (`b4207f1a`, branch `task/1218-252v`):
all production code and tests from rounds 1-6 are present (`Kind15Motion.SpinBasis`, `ShotDrawBasis`,
`DomeLobeField`, `ArmedLobeBeam`, `DomeEffectBlock.Armed` at `src/FutureCop.Game/DomeEffectPool.cs:40`,
`DomeMuzzleEffect.Advance` at `src/FutureCop.View/BeamGeometry.cs:828`, `DrawGroundMarker` /
`AddCellEventNode` at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:228-257`,
`SpawnTableFactory.BuildNodeWidth` at `src/FutureCop.Game/SpawnTableFactory.cs:302-324`, and
`IncrementSceneFrameCounter` at `src/FutureCop.View/LevelScene.cs:1728,:2045,:3455`). C citations
in `## Evidence` and `## Open` were checked at `b4207f1a`; at that time two port citations in
`## Evidence` had drifted: `ApplyPrimaryOccupancy` had moved from `MapObjectRegistry.cs:2011` to
`src/FutureCop.Game/MapObjectRegistry.cs:2101`, and `NoShippedAttachmentColumnSpawnsTheEmitterKind`
had moved from `CellEventConsumptionTests.cs:146` to
`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303`. They are corrected in the current
Evidence section. Also pinned:
`NoShippedKind13RecordOpensTheArmedLobeSpriteGate` at
`tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs:508`,
`EveryShippedWeaponCellEventReachesTheGroundMarkerField` at
`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:347`.

Re-measured retail filtered runs (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<Class>"`):
- `Kind15ProximityTests`: exit `0` — Failed `0`, Passed `5`, Skipped `0`, Total `5`
- `Kind15SpinAndOccupancyTests`: exit `0` — Failed `0`, Passed `2`, Skipped `0`, Total `2`
- `CellEventConsumptionTests`: exit `0` — Failed `0`, Passed `9`, Skipped `0`, Total `9`
- `DomeFieldContactTests`: exit `0` — Failed `0`, Passed `10`, Skipped `0`, Total `10` (note: class total is `10` at `b4207f1a`, superseding the `8`/`9` totals noted in Round 3)
- `MuzzleEffectGeometryTests`: exit `0` — Failed `0`, Passed `8`, Skipped `0`, Total `8`

Mutation witness at `b4207f1a`: mutated `SpawnTableFactory.BuildNodeWidth(short rawWidth, short? anchorScale)`
(`src/FutureCop.Game/SpawnTableFactory.cs:302-311`) to `return rawWidth;`, rebuilt with
`--no-restore --no-incremental -m:1`, and ran `CellEventConsumptionTests`: exit `1` — Failed `3`,
Passed `6`, Skipped `0`, Total `9` (`BuildNodeWidthMatchesGBuildNodePlacementArms`,
`ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame`,
`EveryShippedWeaponCellEventReachesTheGroundMarkerField`). Restored via `git checkout --` + `touch`,
verified byte-identical (`sha256sum` pre/post pair:
`c612b84ecbdf83e0f60e8531ad2d6fd68802a7f12217fde745b1db091741e046` /
`c612b84ecbdf83e0f60e8531ad2d6fd68802a7f12217fde745b1db091741e046`), rebuilt with
`--no-restore --no-incremental -m:1`, and reran `CellEventConsumptionTests`: exit `0` — Failed `0`,
Passed `9`, Skipped `0`, Total `9`. Full `FutureCop.Assets.Tests` and `FutureCop.Gpu.Tests` suites
were not run at `b4207f1a` (historical full-suite counts in `## Implementation` are not re-verified
here).

## Problem

Todo 97 settled the dispatch, ammo and sound of all five shipped player weapons and ported the
kind-15 proximity, dome contact and cell-event store families. Several downstream passes were
recorded as "not ported" and would be lost by the deletion of 97; they are carried here. Items 1-3
are implemented (item 3 including the armed-lobe sprite and its block-flag model, with shipped-mode
reachability settled at `80d9741`; see `## Status`), and 4-6 are recorded with the C lines and the shipped-data
condition that decides whether a record ever reaches them.

1. **Kind-15 spin rotation matrix (visual)** — implemented: `gStepProjectileMotion.c:215-218` now
   builds the `+0x2C` instance matrix and the shot draw composes it
   (`LevelWeapons.ShotBasis`, `LevelScene.ShotDrawBasis`).
2. **Proximity-contact map-occupancy spawn** — settled as a no-op for the shipped shot: the spawn
   desc decodes to slot `0xA2` (first trigger half of id `0x22`), but the `+0x24` word the spawn
   init stamps carries bit `0x40000`, so `gGetSpawnDescColumn` answers no column and
   `gSpawnEntityPrimaryType` never spawns.
3. **Dome visual passes** — implemented: the 3x4 matrix copy feeds the centre and the facing row of
   the contact pass inline, the twelve lobe arcs of `:238-244` are emitted through
   `DomeLobeField`/`BeamGeometry.LobeArc` on the production draw path, and the armed-lobe sprite of
   `:370-376` runs from `DomeLobeField.TakeArmedLobePoint` through
   `BeamGeometry.ArmedLobeBeam`, gated on the block's armed flag that
   `gWeaponEffectUpdate.c:82-88` mirrors from the slot's `+0x8A` reserve word. That word is the
   record's second ammunition half and is zero in every kind-13 record in the five PA missions.
   This leaves the sprite path dormant for the default difficulty; mode 3 scales even a zero
   reserve to 9999, and shipped-session reachability at that mode is settled at `80d9741` (see
   `## Status`). The same
   flag also selects the fixed 1000 damage of `:353-354`,
   the `-0x50` radius kick of `:342-346` and the cleared bit 2 of the dome mesh.
4. **Action-0x11 attach sweep family** — premise corrected at `408f4a3` (see `## Status`): the
   shipped banks DO install the kind-0x57 emitter on the action-0x11 columns (row-1 columns
   0x64/0x69, kind 0x57 in all 14 armed missions, 28/28 halves, measured), so the family is an
   unported divergence, not a latent one; tracked in
   `docs/todo/315-action-11-beam-sweep-effect.md`, blocked on todo 314.
5. **Action-0x0F message-9 circuit** — not latent by data but dead by class: the spawned kind-0x5C
   handler swallows message 9 (`gHandleDomeMeshEffect.c:88-90`), so the `gHandleObjectEventMessages`
   message-9 arm is never reached from a map spawn.
6. **Action-0x0F ground-marker readers** — reachable, and flat branch + placement + phase now ported:
   row-1 column `0xAA` carries `+0x2E = 300`, so the node's sub-block gate is open and
   `gTickEffectNodes.c:144`/:116 call `func_8006D520`; the port runs that gate, all three call sites,
   the `gBuildNodePlacement.c:254-262` width rescale, the `gRunGameFrameLoop.c:128` round-start
   `D_8009FA50` phase, and the flat branch of `gDrawGroundMarker` on the production frame, from the
   player's own kind-0x5C node (`## Implementation`). On the raw record word `+0x4C = 0xE666` read as
   `s16` (`-6554`), `gBuildNodePlacement.c:256-258` rescales it by the player anchor's `gCreateModelNode.c:235`
   scale word (`283` at rest frame 0) into `(283 * 6554) >> 12 = 452` before `gSpawnObjectFromTable.c:380`
   stores `object->unk12`, so the shipped field asks for a positive radius `(452 + 2*47 + 1228) << 4 = 28384`
   on its first fourth-frame tick (`D_8009FA50 == 3`, frame index `2`) and hits candidates inside the
   expanding ring; the cone branch `:95-107` belongs to todo 278 and stays unported (see `## Open`).

## Evidence

- **Kind-15 spin matrix.** C: `gStepProjectileMotion.c:215-218` — inside the `!(self->unkD0 & 1)`
  block, `if (self->unkD0 & 2) { self->unkD1 += step; gBuildRotationMatrix(self->unkD1 << 4, 0, 0,
  &self->unk2C); }`. With `y == 0` and `z == 0` the factory takes the fast path of
  `gBuildRotationMatrix.c:39-52`: `m[0] = m[8] = cos`, `m[6] = -m[2] = sin`, `m[4] = 0x10000`,
  `m[1] = m[3] = m[5] = m[7] = 0`. The +0x2C matrix is what the mover's caller consumes:
  `gHandleProjectileMessage.c:70-73` runs `gStepProjectileMotion`, then `gGteLoadMatrix(obj + 0x2c)`
  and transforms the frame vertex with it. Port: `LevelWeapons` rebuilds `Kind15Motion.SpinBasis`
  inside the `!MotionDisabled` block with `MechWalker.RotationMatrix` (the existing port of
  `func_800188D0`), `LevelScene.ShotDrawBasis` prefers it over `ShotMotion.FlightBasis`, and
  `ShotMatrix` composes it. Reachable: shipped ids `0x22`/`0x24` fly and spin
  (`Kind15ProximityTests`); `Kind15SpinAndOccupancyTests` pins the first six contact frames against
  `MechMath.SinCos`.
- **Contact occupancy spawn.** C: `gStepProjectileMotion.c:204` calls
  `gSpawnEntityPrimaryType(self)` (`func_8003BC0C`, `gSpawnEntityPrimaryType.c:54-59`):
  `tableIndex != 0` → `gGetSpawnDescColumn` → `gSpawnTypeAtOwner(object, kind, 0,
  gGetEntitySpawnBank(object), 0)`. The shot's slot is decoded: `args.unk48 = obj->unk0E`
  (`gSpawnStaticProjectile.c:137`, `obj = def + 0x0C` from `gWeaponFireDispatch.c:256-259`) is laid
  at `+0x20` by `gInitKind15Projectile.c:122`, so the slot is the half's `def + 0x1A` — measured on
  `PA/CONFT.MIS` id `0x22`: `0xA2` for the first trigger half (`Half(false)`) and `0xA7` for the
  second. The same init writes `dest->unk24 = (dest->unk24 | 0x840002) & 0xFFFFDFFF`
  (`gInitKind15Projectile.c:144`), and bit `0x40000` of that word is the second guard of
  `gGetSpawnDescColumn.c:59-61`: no column is answered, so `gSpawnEntityPrimaryType.c:57-58` never
  reaches `gSpawnTypeAtOwner`. The bit is written unconditionally for every kind-0xF projectile, so
  no shipped or edited weapon record can reach the spawn, and the port needs no occupancy node here.
  `ApplyPrimaryOccupancy` (`MapObjectRegistry.cs:2101`) already ports `func_8003BC0C`; it stays
  unwired on purpose.
- **Dome visual.** C: `gUpdateDomeFieldEffect.c:209-237` copies the owner's 3x4 block into
  `self+0x18..+0x44` (the player-owner arm lifts the y translation by 0x1000 at :222), `:238-244`
  runs twelve `gSpawnLobeArc(self, self+0x58 + i*0x1C)`, `:370-376` reaches `gTakeArmedLobePoint`
  → `gCreateRibbonBeam`. The copy is consumed by the *update*, not by a draw: `self+0x3C` (the
  translation) is the contact centre of :315-317 and `self+0x30..+0x38` (the third row) is the facing
  vector of the dot test at :328, and both are ported (`LevelWeapons.UpdateDomeContact`). The lobe
  arcs are its only other consumer (`gSpawnLobeArc.c:59-111`: the matrix at `+0x18`, the centre at
  `+0x3C`, the radius word at `+0x48`), and they are ported now (see `## Implementation`); the
  armed-lobe sprite went with them in round 3.
- **Dome armed-lobe sprite and the block flag.** C: the `check` block of
  `gUpdateDomeFieldEffect.c:369-377` runs for every candidate that reaches it - through `send` after
  a narrow-phase hit and through the `goto check` of `:348` after a narrow-phase miss - and while
  bit 2 of the block's flags (+0x52) is set it takes the first lobe whose `+0x71` bit 0 is set
  (`gTakeArmedLobePoint.c:57-76`: the stored direction scaled by the radius at `+0x48`, rotated by
  the field matrix and added to the centre, with the facing test of `:63-70` skipped while bit 2 of
  the dome mesh's `+0x18` is set) and draws a `gCreateRibbonBeam(node, gAllocAttachedEffectNode
  (cand, 0, -1, 0, 0x18, 0), 0x20, 1, 0x7F, 0x7F, 0xFF, 0x2AA, 0x4000, -0x3000, 0, 0, 0, 1)` from
  that point to the candidate's `+0x5C` centre, then falls through to `send`. The vector of the
  facing test is the candidate's instance position `+0x50/+0x54/+0x58` (`gTakeArmedLobePoint.c:64-66`;
  `gInitObjectFromDef.c:208` names `+0x50` the object position and `+0x5C` its transform
  destination), i.e. two different records are involved: the origin decides the facing test, the
  `+0x5C` centre is the ribbon's far end, since `gAllocAttachedEffectNode.c:62-66` takes
  `owner->coord` (obj `+0x28`, whose position word is `+0x5C`). `notified` is *not*
  cleared on that path, so the branch repeats until no lobe is armed or the facing test rejects; the
  first candidate clearing the check block without a sprite sets it to 0 for the rest of the walk,
  and `:379-384` clears all twelve armed bits when no candidate reaches the block at all. The flag
  comes from `gWeaponEffectUpdate.c:78-88`: `*(s16 *)((u8 *)obj->data + idx * 2 + 0x8A) > 0` sets
  block bit 2 and clears mesh bit 2, the spent word does the opposite, so the flag is the complement
  of the mesh byte the dot test of `:327` reads. The same flag selects `msg.b = 1000` for the kinds
  2/7/0xF (`:353-354`) and the `-0x50` radius kick instead of `-0x10` (`:342-346`).
- **Dome lobe arcs.** C: the state of one lobe is initialized by gResetMotionState
  (`gAllocDomeEffectBlock.c:158-160`, func_8005CEA8): `x = y = 0`, `scale = 0x10000`, `angle = 0`,
  `velocity = 0`, `timer = 0`, `enabled = 1`, `state = 0`. The state block of `gSpawnLobeArc.c` reads
  `dir` from `+0x58` (that x, y and scale), the two angle pairs from `+0x64`/`+0x68`, the next time
  from `+0x6C`, the slot index from `+0x70` (so the `enabled` byte makes a fresh lobe start at index
  1 and its first step write slot 1 from slot 0) and the `+0x71` flags whose bit 0 is the armed bit.
  The step is `:55` `if (gFrameTime > st->time)`, `:57-58` `st->time = gFrameTime + ((rand & 0x7F) +
  0x3F)`, `:63-70` the tip `((dir >> 4) * scale) >> 8` rotated by `func_80010820`/`func_8001006C` over
  the dome matrix (packing `VX0 = bits 4..19 of x`, `VY0 = y >> 4`, `VZ0 = z >> 4`; store
  `(IR1 << 4, -IR2 << 4, IR3 << 4)`) plus the centre, `:66-67` one draw per angle
  (`st->a[index] = st->a[other] + (rand >> 22)`, s16 stores), `:68-81` the two clamps gated by bits 2
  and 0 of the dome mesh's `+0x18` byte, `:82-83` `gBuildRotationMatrix(a, b, 0)` with `dir` = its
  third row, `:84-91` the second tip the same way and `:92` the ribbon. The mesh byte is 9 from
  `gAllocDomeEffectBlock.c:141-149` plus bit 2 from `gWeaponEffectUpdate.c:82-88`, which sets it
  while the slot's `+0x8A` reserve word is spent - the state of the shipped id 0x05 - so both clamps
  apply. The ribbon of `:92` is `8` segments, `1` strip, colour `0x30/0x30/0x40`, divisor `0x200`,
  width `0x3000`, node half width `16` at both ends (+0x1C, the word `gDrawBeamNode` interpolates as
  `a->f1C`/`b->f1C`), no damage word and flags `1 | 0x2000`; `gCreateRibbonBeam.c:132-135`
  tessellates it once at creation from the same primary stream (three draws per interior ring,
  `3 * (segments - 1) = 21` per arc). Node life: `func_80073700` draws every node of `D_8009F38C`,
  `func_8007364C` sets `0x800` on the next pass, `func_80071B40` steps the pass after that and raises
  `0x1000` once no entry reports activity (`gStepBeamNode.c:133-137`), and the following pass frees
  it - three draws. The entry timers the step drains (`+0x0C..+0x0F`) are never initialized by
  `gCreateRibbonBeam`, so the port keeps the minimum life and says so.
- **Action-0x11 sweep (premise retracted at `408f4a3`; see `## Status` and todo 315).** C:
  `gHandleBeamSweepEffect.c:99-101`/`:105` gate the whole body on `obj->unk20->type == 0x57`;
  `:106-121` is the target-lifetime tick and the `gSweepBeamSegments` call (`func_8005C344`); the
  contact spawn is `gSweepBeamSegments.c:253`/`:268`/`:280` → `gSpawnBeamContactImpact.c:80-128`
  (spawn at :101). The attach path reaches it through `gAttachPartEffect`
  (`gWeaponFireDispatch.c:271-274`, action 0x11), whose column is `arg5->unk0F` = `def + 0x1B`
  (`gAttachPartEffect.c:236-246` with `arg5 = def + 0x0C`; `node->callback = D_8005CA04` at :244).
  Shipped enumeration RETRACTED: the old reading ("half 0 spawns row-1 column 0x64 ... 0x59
  installed; half 1 spawns column 0x69 ... 0x5A installed. Both installed records fail the `0x57`
  gate, so `gHandleBeamSweepEffect` never runs for the shipped loadout") came from the raw scanner
  `EnemySpawnTable.ScanBankRecords` (`src/FutureCop.Game/EnemySpawnTable.cs:72-93`), which neither
  reassembles the SHOC-streamed Csfx/Cact records nor restores `D_8009F310` after each Csfx walk;
  with both fixed, row-1 columns 0x64/0x69 install kind 0x57 in all 14 armed missions (28/28
  action-0x11 halves, measured at `408f4a3`), the gate passes on the shipped loadout, and the
  family is an unported divergence tracked in
  `docs/todo/315-action-11-beam-sweep-effect.md`, blocked on todo 314.
  `NoShippedAttachmentColumnSpawnsTheEmitterKind`
  (`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303-333`) pinned the retracted
  conclusion and is for todo 314's change to re-pin. `D_8005CA04` still has no caller in the
  decompiled corpus (only its address is taken, `gAttachPartEffect.c:244`).
- **Action-0x0F message 9 (dead by class, not by data).** C:
  `gSpawnObjectFromTable.c:412-417` sends the spawned object message 9 when its record's `+0x2E` is
  non-zero and `+0x30` is not positive — row-1 column 0xAA carries `+0x2E = 300`, `+0x30 = 0`
  (measured on `PA/CONFT.MIS`, pinned by `CellEventConsumptionTests`), so it takes that branch. A
  kind-0x5C record spawns through `gSpawnDomeMeshEffect` (`gSpawnObjectFromTable.c:322-324`), which
  installs `D_8006E814` as the object handler (`gSpawnDomeMeshEffect.c:70`, `:150`). That handler
  routes message 9 to `ret0` (`gHandleDomeMeshEffect.c:88-90`, `case 1: case 9: goto ret0;`), so the
  message never reaches the `gHandleObjectEventMessages` arm (`gHandleObjectEventMessages.c:99-113`)
  that would read the anchor's link, and never the player handler
  (`gHandlePlayerHitMessage.c:82-88`). The chain is therefore unreachable for every kind-0x5C
  record, shipped or edited; waking it needs a spawn class whose handler forwards message 9, which
  no shipped record has. The write itself is also invisible for id 0x23: it stores `def + 0x0C` =
  300 (`gWriteCellEventValue.c:58-60`) into a record whose `+0x2E` already holds 300.
- **Action-0x0F ground-marker readers (flat branch, node width and frame phase ported; cone branch is todo 278).** C:
  `gTickEffectNodes.c:144` calls `func_8006D520` (`gDrawGroundMarker`) every fourth frame of
  `D_8009FA50` (`gRunGameFrameLoop.c:128` increments `D_8009FA50` from `0` at round start before
  any session pass, so round 1 is `1`, round 2 is `2`, round 3 is `3` where `(D_8009FA50 & 3) == 3`)
  while the record's `+0x2E` is non-zero, `:116` calls it once more when the colour drain of
  `:106-118` retires the node, and `:146` a third time when the width reaches the limit `+0x6E`
  after moving (`+0x9A != +0x12`). The node fields come from `gSpawnDomeMeshEffect.c`:
  `dest->unk86 = src->unk48` at `:137` (the tint rate) and the six colour bytes at `:131-136`;
  `gSpawnObjectFromTable.c:296` runs `gBuildNodePlacement`, whose `*o16` takes `+0x4C` (`:196-198` /
  `:233-235`) and whose `:254-262` replaces zero with `((s16 *)p)[0x1E]` and negative `*o16` with
  `(((s16 *)p)[0x1E] * -*o16) >> 12` (or `0x100` when `p == 0`), where `p->unk3C` comes from
  `gCreateModelNode.c:228-236` (`*(s32 *)(object->unk34 + 0x40) >> 4`, i.e. the owner's
  `ModelInstance.radius >> 4 = FrameBounds[InstanceFrame][6]` per `gInitModelInstance.c:83` /
  `gSetModelFrame.c:74`). `gSpawnObjectFromTable.c:380` stores that built width into `object->unk12`
  before `gHandleDomeMeshEffect.c:73` copies `field12` into `field9a`, and the sub-block `+0x2E` is
  the source record's word that `gSpawnObjectFromTable.c:347` installs on the node at `+0x20`.
  What the shipped row-1 `0xAA` asks for is the flat branch of `gDrawGroundMarker.c:108-135`
  (flags `+0x52 = 0x1C2`: bit 0x400 and bit 0x10 clear):
  `gApplyBandedRadialDamage(a0, unk2E, (unk12 + unk70) << 4, unk9A << 4, colour, mode)` with
  `unk2E = 300`, `unk70 = +0x3A = 1228`, `unk9A` the width the previous call left and colour 0 (the
  `+0x10` team bits are clear for an installed row-1 cell, `8003C404.c:57`, and the link is absent).
  On the shipped player walker (`FrameBounds[0][6] = 283` across all 14 armed PA/CW banks,
  measured), raw `+0x4C = 0xE666` (`-6554`) builds to `(283 * 6554) >> 12 = 452`, so on the first
  fourth-frame tick (round 3, frame index `2`, `D_8009FA50 == 3`, after two `+0x34` growth steps of
  `(2454 * 5) >> 8 = 47`) the call asks for radius `(452 + 2 * 47 + 1228) << 4 = 28384` and dead zone
  `452 << 4 = 7232` (measured). `func_800410BC` keeps candidates in `[7232, 28384)` and delivers
  positive message-9 `AreaHit` damage on the production frame (measured `111`, `129`, `144` across
  frames `2, 6, 10` at midpoint `walker.X + 17808`). The node is retired by the drain, not by the
  limit test: its colours are `0x7F, 0x60, 0x00, 0x00, 0x00, 0x7F`, so only two bytes underflow at
  once, and `gInitDomeEffectFadeRate` turns `+0x48 = 0x1000` into a rate of 103, i.e.
  `amount = (103 * dt) >> 8 = 2` per frame - the node lives well past forty frames of the production
  frame, and the fourth-frame calls keep coming.
  Census of the 15 shipped mission banks (measured): 590 kind-0x5C records, 43 with a non-zero
  `+0x2E` - four records repeated per bank, row-1 `0x6B` (`50` / `20291`, width `2048`, limit `0`,
  flags `0x0400`), `0xAA` (`300` / `0`, raw `-6554` -> built `452`, bonus `1228`, built radius `26880`,
  limit `2048`), `0xAF` (`200` / `0`, raw `-6554` -> built `452`, bonus `407`, built radius `13744`,
  limit `2866`) and `UN.MIS` row-1 `0xE8` (`300` / `0`, width `204`, limit `2048`) - and 28
  records whose `+0x52` carries `0x400`, i.e. the cone branch (todo 278). No player weapon spawns the
  `0x6B` or the `0xE8` column, and no map-trigger spawn of either was established.

## Task

Close one downstream family at a time, driving the real consumer from the shipped weapon in a
production frame (`LevelScene.AdvanceSoloFrame`, pad → `LevelWeapons`), not a marker or an ammo
decrement alone:

- Port the kind-15 spin rotation matrix into the shot draw, and wire the proximity-contact
  `gSpawnEntityPrimaryType` call. First decode the shipped kind-15 shot's spawn-desc
  `tableIndex`/column: if it is zero the retail call is a no-op and the gap is inert — record
  that instead of inventing a node. Fix the stale `LevelWeapons.cs:1010-1012` comment.
- Port the dome 3x4 matrix copy, the twelve lobe arcs and the armed-lobe sprite as visual
  passes, reusing the shared attachment rendering (todo 105) without counting it as evidence
  for the other actions.
- For the latent families (0x11 sweep, 0x0F message-9 chain and ground-marker readers), record
  the shipped-data condition that keeps them inert and what future data would wake them; port
  them only when a shipped or edited record actually reaches the consumer. (The 0x11 sweep's
  "latent" classification is retracted at `408f4a3` — see `## Status`; a shipped record does reach
  the consumer, and the port is tracked in `docs/todo/315-action-11-beam-sweep-effect.md`.)

## Acceptance

- Each reachable visual/contact gap has a regression through `LevelWeapons` /
  `LevelScene.AdvanceSoloFrame`, shown red without the production change and green after
  restore + rebuild; a rendered debug mark or a marker alone is not proof.
- The contact-occupancy change either spawns the retail node from the shipped shot's decoded
  spawn-desc, or records with C evidence that the shipped call is a no-op.
- Latent items record the search/condition that decides reachability; no guessed golden, no
  weakened assertion, no hidden skip.
- The full retail Assets suite (and Gpu if rendering is touched) stays green with no skips.

## Implementation

Branch `task/1216-252` (base `641a717`).

- `src/FutureCop.View/LevelWeapons.cs`: `Kind15Motion.SpinBasis` plus the `:215-218` rebuild inside
  the `!MotionDisabled` block (`MechWalker.RotationMatrix`, the port of `func_800188D0`), the
  `ShotBasis` accessor the draw reads, the corrected contact-occupancy comment (the old "not
  ported" claim is replaced by the decode and the two C guards) and the corrected dome remark (the
  3x4 copy is folded into `UpdateDomeContact`, the arcs and the sprite stay out with their reason).
- `src/FutureCop.View/LevelScene.cs`: `ShotDrawBasis` — the `+0x2C` matrix when the mover rebuilt
  one, the flight basis otherwise — composed by `ShotMatrix`, so a shot that took a proximity
  contact tumbles about its own x axis for the rest of its flight and keeps falling exactly as
  `:203-218` leaves it.
- `tests/FutureCop.Assets.Tests/Kind15SpinAndOccupancyTests.cs`:
  `ContactRebuildsTheShotBasisAsAnXSpin` (production frame, first six contact frames against
  `MechMath.SinCos`, `Assert.Same` on the drawn basis) and
  `ContactOccupancySpawnIsMaskedByTheSpawnFlag` (decoded `def + 0x1A` = 0xA2 of the fired half,
  `GetSpawnDescColumn`/`ApplyPrimaryOccupancy` returning 0 with the `0x840002` word and answering
  the column once the 0x40000 bit is cleared).
- Red/green: forcing `ShotDrawBasis` back to the flight basis fails
  `ContactRebuildsTheShotBasisAsAnXSpin` (`Assert.Same()`: expected `[65044, 0, -8022, …]`, actual
  the flight basis); removing the `MechWalker.RotationMatrix` line fails both tests
  (`Assert.NotNull()`: value is null). Restored byte-identically (`sha256sum`), rebuilt, green.

Branch `task/1217-252` (base `dd437d7`), item 3's dome lobe arcs.

- `src/FutureCop.View/BeamGeometry.cs`: `DomeLobeField` - the twelve 0x1C-byte lobes of a block at
  their gResetMotionState values and `Step` as the port of `gSpawnLobeArc` (schedule, the one draw per
  angle, the two mesh-flag clamps, `gBuildRotationMatrix`'s third row, both tips through
  `Gte.Load`/`Gte.Mvmva`, the armed draw last) - plus `BeamGeometry.LobeArc`/`LobeArcParams`, the
  `gCreateRibbonBeam` call of `gSpawnLobeArc.c:92` and its once-per-creation strip.
- `src/FutureCop.View/LevelWeapons.cs`: `StepDomeLobes` at the `:238-244` position of
  `UpdateDomeContact` (after the spring and the copied centre, before the damage window and the
  contact walk, and independent of `BeamHitWorld`), the `DomeMeshFlags` byte (`0x09 | 0x04`, a
  `DomeMeshFlags(block)` helper since round 3) and
  `AppendDomeArcs`, which ages the node list in `AdvanceBeams` and appends the live strips to
  `BeamPrimitives` so the existing `LevelScene.QueueBeamGeometry` draws them; `LevelScene.cs` is
  untouched.
- `tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs`:
  `DomeLobeArcsEmitTwelveRibbonsFromTheOwnerTip` (production frame: nothing while the block is
  unarmed, twelve arcs on the first armed field update, the shipped parameters, nine rings, the tip
  of the fresh direction against the owner basis, every end on 16 x radius, twelve distinct ends and
  at least one full arc in `LevelScene.BeamQuadPrimitives`),
  `DomeLobeArcsKeepTheirScheduleAndTheirThreeFrameLife` (no lobe re-steps inside the 63-tick floor,
  each of the twelve steps again under the 190-tick ceiling, and no ribbon is drawn more than three
  times) and `NoShippedKind13RecordOpensTheArmedLobeSpriteGate` (the `[RetailFact]` census of the
  five PA mission registries: every kind-13 record carries `AmmoB == 0`).
- Red/green on the full Assets project, three targeted mutations, each restored byte-identically by
  `sha256sum` and rebuilt: `Tip`'s `>> 8` to `>> 7` fails
  `DomeLobeArcsEmitTwelveRibbonsFromTheOwnerTip` (1 failed / 5 passed of the class);
  `AppendDomeArcs`'s `> DomeArcFrames` to `> DomeArcFrames + 1` and `Step`'s interval floor `0x3F` to
  `0x1F` each fail `DomeLobeArcsKeepTheirScheduleAndTheirThreeFrameLife` (1 failed / 5 passed).
  Green at the restored head: Assets 5166 / 0 / 0, exit 0; Gpu 144 / 0 / 0, exit 0.

Branch `task/1218-252` (base `dd4354b`), item 3's armed-lobe sprite and the block flag.

- `src/FutureCop.Game/DomeEffectPool.cs`: `DomeEffectBlock.Armed` - bit 2 of the block word at
  `+0x52`, the flag gWeaponEffectUpdate.c:82-88 mirrors from the slot's `+0x8A` reserve word.
- `src/FutureCop.View/BeamGeometry.cs`: `DomeLobeField.TakeArmedLobePoint` (gTakeArmedLobePoint,
  func_8005CED4: the first armed lobe's stored direction, the `:63-70` facing test gated on the mesh
  byte, the centre and the cleared armed bit), `DomeLobeField.ClearArmedLobes` (`:379-384`),
  `BeamGeometry.ArmedLobeBeam`/`ArmedLobeParams` (the `:372-374` call words: 0x20 segments, colour
  0x7F/0x7F/0xFF, divisor 0x2AA, 0x4000/-0x3000, both node half widths 0x18, one strip tessellated at
  creation from the shared primary stream).
- `src/FutureCop.View/LevelWeapons.cs`: `ToggleDome` sets `block.Armed` from
  `Slots.Reserve[block.Slot]`; `UpdateDomeContact` runs the `:350-378` structure with the `send` and
  `check` labels of the original (the narrow-phase miss of `:348` reaches the check block, the sprite
  branch repeats over the armed lobes, `:379-384` clears them when no candidate arrives), the armed
  damage word of `:353-354`, the `-0x50` kick of `:342-346`, the facing test gated on
  `DomeMeshFlags(block)` (now the mesh byte `0x09 | (armed ? 0 : 4)` of `gWeaponEffectUpdate.c:82-88`
  instead of a constant) and the sprite ribbons in `_domeArcs`, i.e. the same three-frame node life
  the lobe arcs have.
- `tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs`:
  `ArmedLobeSpriteGateStaysShutForTheShippedDome` (production frame with the pinned generators: the
  shipped dome never arms, no sprite ever reaches `BeamPrimitives`, the kind-2 candidate takes the
  `0x12C` draw of `:356-361` instead of 1000 and the `-0x10` kick of `:345`),
  `ArmedLobeSpriteDrawsFromTheFieldToTheContact` (reserve `9999` - the word the loadout reset would
  copy from a record with a firing second half: the block arms, the first field update emits one
  `gCreateRibbonBeam` per armed lobe with the `:372-374` words, 0x21 rings, the start on the lobe
  arc's own tip and the end on the candidate's centre, later candidates of the frame get none, every
  hit carries 1000 and the candidate behind the owner is contacted again) and
  `ArmedLobeSpriteFiresForACandidateTheNarrowPhaseRejects` (broad phase inside, narrow phase outside
  on the launch frame: the sprite and the `goto send` of `:375` still reach the candidate).
- `tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs`:
  `NoShippedWeaponCellEventReachesTheGroundMarkerField`, the data census behind item 6's open bullet.
- Red/green on the Assets project, five targeted mutations of the new code, each restored
  byte-identically by `sha256sum` and rebuilt: `block.Armed = false` (1 failed / 7 passed of the
  class, `ArmedLobeSpriteDrawsFromTheFieldToTheContact`); `> 0` to `>= 0` (3 failed / 5 passed - the
  shipped dome arms, so the behind-candidate test and both new gate assertions fail);
  `DomeMeshFlags` pinned to `0x09` (1 failed / 7 passed, the pre-existing
  `DomeFieldContactSkipsTheCandidatesBehindTheOwner`); `ArmedLobeParams.EndWidth` `0x18` to `0x10`
  (1 failed / 7 passed, `ArmedLobeSpriteDrawsFromTheFieldToTheContact`); the narrow-phase `goto
  check` of `:348` back to `continue` (1 failed / 8 passed,
  `ArmedLobeSpriteFiresForACandidateTheNarrowPhaseRejects`). Green at the restored head: Assets
  5208 / 0 / 0, exit 0; Gpu 144 / 0 / 0, exit 0.

Branch `task/1218-252-fix` (base `4fc87e1`), the PR #74 review of that sprite: the facing test must
measure the candidate's instance origin, not its collision centre.

- `src/FutureCop.View/BeamGeometry.cs`: `DomeLobeField.TakeArmedLobePoint` takes the candidate's
  instance origin as `originX/originY/originZ` for the dot test of `:64-66` (the `target*` triple
  that carried the `+0x5C` centre is gone) and states origin-for-facing / `+0x5C`-for-endpoint in its
  summary and parameter docs.
- `src/FutureCop.View/LevelWeapons.cs`: `InstanceOrigin` - the origin the coord record carries beside
  its `+0x5C` centre, i.e. the translation of the instance pose `CollisionCoord.FromModel` binds
  (`ModelPartPose` is "instance frame and origin, not the coarse box centre"); a record without a
  pose answers the `GroundPosition` x/z of obj `+0x50/+0x58` and its own y. It feeds the facing test
  of the check block, while the ribbon keeps ending on `coord.X/Y/Z` (`:373`).
- `tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs`:
  `ArmedLobeFacingTestMeasuresTheOriginNotTheCollisionCentre` - two production-frame candidates whose
  pose origin and `+0x5C` centre sit on opposite sides of the owner at the same 0x4600 distance
  (outside the narrow phase of the first field update, so both take the `goto check` of `:348`): the
  one whose origin is behind gets no ribbon of `ArmedLobeParams` and no message, the one whose origin
  is in front gets twelve ribbons ending on its centre and the `goto send` of `:375`. `DomeCandidate`
  gained the optional `(X, Y, Z, Model)` origin that binds the pose.
- Red/green: the pre-fix argument (`coord.X/Y/Z` for the facing test) fails the new test
  (`Assert.Empty()`: twelve `ArmedLobeParams` ribbons for the origin-behind candidate) - 1 failed /
  9 passed of the class; restored byte-identically (`sha256sum`), rebuilt, green. Full Assets
  5244 / 0 / 0, exit 0; Gpu 144 / 0 / 0, exit 0.

Branch `task/1219-252` (base `4e83650`), item 6's tick half plus the deferred-spawn reading of the
first attempt.

- `src/FutureCop.View/BeamGeometry.cs`: `DomeMuzzleEffect` gained the source record's bank/column,
  the live `+0x2E` word (`Strength`, refreshed by the level every frame from the installed cell,
  the node's `+0x20` source record of `gSpawnObjectFromTable.c:347`), the width `+0x9A`
  (`PreviousWidth`, initialized like `gHandleDomeMeshEffect.c:73`) and `Advance(dt, sceneFrameCounter,
  drawGroundMarker)` with the drain call of `:116`, the fourth-frame call of `:144`
  (`(D_8009FA50 & 3) == 3`) and the terminal call of `:146` (`+0x9A != +0x12`), each behind the
  sub-block gate.
- `src/FutureCop.View/LevelSceneEnemyVisuals.cs`: `DrawGroundMarker` is the flat branch of
  `gDrawGroundMarker.c:108-137` over `RadialContactDamage.ApplyBandedRadialDamage` (radius
  `(Size + Thickness) << 4`, doubled under `+0x12` bit 0x10, dead zone `PreviousWidth << 4`, mode 2
  under bit 0x40, source word 0), the cone branch is skipped with the reason above,
  `LastGroundMarkerCalls` records every call, and `AddCellEventNode` feeds the player's kind-0x5C
  spawn into the ticked node list with the dome patch mesh of `DomePatchMesh.FromEffectRecord`.
- `src/FutureCop.View/LevelScene.cs`: the `Weapons` wiring installs `OnCellEventNode =
  AddCellEventNode`; `DrawWeaponEffectMarkers` no longer stands in for a kind-0x5C spawn, whose
  renderer is the attached-model pass now.
- `src/FutureCop.View/LevelWeapons.cs`: `OnCellEventNode` (announced for both create arms),
  `CreateFromTable` returns the `SpawnAtOwnerOutcome` instead of a bool, and `SpawnCellEvent` writes
  the `+0x2E` store only for `SpawnAtOwnerOutcome.Created` - the deferred arm of
  `gSpawnTypeAtOwner.c:84-91` returns 0, so `gWriteCellEventValue.c:58-60` skips the store.
- `src/FutureCop.Game/SpawnTableFactory.cs`: documentation only - `Streamed` is the object the frame's
  stream pass creates, not the value the C's caller sees, and `IsCreated` says so.
- `tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs`:
  `ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame` (production frame: id `0x23`, calls four
  frames apart with strength 300, radius `(width + step * n + 1228) << 4` and the previous width as
  dead zone, no candidate hit, and the gate closing and reopening through a later
  `SetCellEventValue`), `ThePlayerCellNodeIsDrawnAsItsDomePatch` (the patch reaches the draw queue and
  no marker stands in for it) and the corrected `DeferredPlayerCellEventDoesNotWriteTheSharedWord`
  (deferred request: the shared word keeps 17 and the object exists).
- `tests/FutureCop.Assets.Tests/MuzzleEffectGeometryTests.cs`:
  `TheEffectNodeGatesAndCallsTheGroundMarkerOnEachOfItsThreeSites` (one call on the fourth frame and
  none at counters 0-2, one on the drain tick with the gate open and none with it spent, one on the
  terminal tick of a node whose width reached the limit).
- Red/green on the Assets project, six targeted mutations, each restored byte-identically by
  `sha256sum` and rebuilt: removing the `:116` gate fails the effect-node test (1 failed / 0 passed
  of that test); removing the `:144` caller fails the effect-node test and
  `ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame` (2 failed / 1 passed);
  `if (Strength != 0 && (sceneFrameCounter & 3) == 3)` to `if ((sceneFrameCounter & 3) == 3)` fails
  the same two; removing the `:146` caller fails the effect-node test (1 failed / 0 passed);
  `SpawnCellEvent`'s `Created` back to a factory-level `IsCreated` fails
  `DeferredPlayerCellEventDoesNotWriteTheSharedWord` (1 failed / 7 passed of the class); removing the
  `OnCellEventNode = AddCellEventNode` wiring fails `ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame`
  and `ThePlayerCellNodeIsDrawnAsItsDomePatch` (2 failed / 0 passed). Green at the restored head:
  `dotnet test tests/FutureCop.Assets.Tests/... -m:1` Assets 5248 / 0 / 0, exit 0;
  `tests/FutureCop.Gpu.Tests/...` Gpu 144 / 0 / 0, exit 0.

Branch `task/1220-252` (base `9e6e3fd`), closing item 6(b) (node width) and item 6(c) (`D_8009FA50` phase).

- `src/FutureCop.Game/SpawnTableFactory.cs`: `RawNodeWidth` (`gBuildNodePlacement.c:196-214`,
  `:232-250`), `BuildNodeWidth` (`gBuildNodePlacement.c:176-191`, `:254-262`), `SpawnTypeAtOwner` /
  `SpawnObjectFromTable` accepting `anchorScale` (`gCreateModelNode.c:228-236`) and recording
  `NodeWidth` on `SpawnedTableObject` (`gSpawnObjectFromTable.c:380`).
- `src/FutureCop.View/LevelWeapons.cs`: `AnchorScaleOf(MechBody)` reads `body.FrameBounds[InstanceFrame][6]`
  (`ModelInstance.radius >> 4`, `gInitModelInstance.c:83`, `gSetModelFrame.c:74`) for `SpawnCellEvent`,
  passing `_created[0].NodeWidth` through `OnCellEventNode`.
- `src/FutureCop.View/BeamGeometry.cs` & `src/FutureCop.View/LevelSceneEnemyVisuals.cs`: `DomeMuzzleEffect`
  accepts optional `nodeWidth` (`gSpawnObjectFromTable.c:380` before `gHandleDomeMeshEffect.c:73`),
  supplied by `AddCellEventNode` (direct `DomeMuzzleEffect` unit/golden callers keep `+0x4C`).
- `src/FutureCop.View/LevelScene.cs` & `src/FutureCop.View/LevelSceneParticles.cs`: moved the
  `D_8009FA50` (`PeriodicParticlePoolState.FrameCounter`) increment from `AdvancePeriodicEmitters` to
  `IncrementSceneFrameCounter()` at the start of `AdvanceFrame` (`gRunGameFrameLoop.c:51, :128`) and
  `AdvanceWalker`, keeping the lazy `_spawnFactory` initialization synced to `_sceneFrameCounter`.
- `tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs`: updated
  `ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame` (asserts frame sequence `[2, 6, 10]`,
  `FrameCounter == 1` after round 1, built width `452`, positive radius `28384` on frame 2, empty
  `AreaHits` inside dead zone vs positive `AreaHit` in the first expanding band), replaced
  `NoShippedWeaponCellEventReachesTheGroundMarkerField` with
  `EveryShippedWeaponCellEventReachesTheGroundMarkerField` (all 28 action-0x0F halves across 14 armed
  PA/CW banks: `raw -6554`, `anchorScale 283`, `builtWidth 452`, positive radius `26880`/`13744`),
  and added `BuildNodeWidthMatchesGBuildNodePlacementArms`.
- Red/green on `CellEventConsumptionTests`, each mutation restored byte-identically (`sha256sum`) and
  rebuilt: `BuildNodeWidth` returning `rawWidth` fails 3 / passes 6 of 9 (`BuildNodeWidthMatchesGBuildNodePlacementArms`,
  `ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame`, `EveryShippedWeaponCellEventReachesTheGroundMarkerField`);
  restoring the old `FrameCounter` increment position in `AdvancePeriodicEmitters` fails 1 / passes 8 of 9
  (`ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame`: expected `[2, 6, 10]`, actual `[3, 7, 11]`).
  Full retail suites green at the restored head: Assets 5301 / 0 / 0, exit 0; Gpu 144 / 0 / 0, exit 0.

## Open

- **Armed-state reachability (item 3) — settled at `80d9741` (full grep record in `## Status`).**
  Mode 3 is not reachable in a default shipped interactive session: the only interactive writer of
  the mode byte, `gStepPlayersOptionPane` (func_8007A7A0), wraps at 2 because `D_8009F3C1` ships 0
  (retail `SLUS_007.39` word at vaddr `8009F3C0` = `0x00000000`), so the option pane holds only 0-2.
  Mode 3 is reachable only after the shipped cheat-password unlock sets `D_8009F3C1`
  (`gApplyPasswordUnlocks`, func_8007EA78 `:231-233`) — menu path: password entry → valid code →
  player-setup option pane to value 3 → confirm (`gHandlePlayerJoinSelection` `:71-73` copies it into
  session `+0x08`) → any mission — or from a profile record saved out of such a session. The port
  models neither the pane stepper nor the password decoder, so no production-path test can be added
  until those front-end units are ported; `ArmedLobeSpriteDrawsFromTheFieldToTheContact`
  (`tests/FutureCop.Assets.Tests/DomeFieldContactTests.cs:318`) keeps its injected
  `Slots.Reserve[0] = 9999` and is not a shipped-session proof.
- **Action-0x0F ground-marker cone branch (item 6(a)).** Same scope as todo 278 — tracked there; no
  copy of the detail is kept in this file.
- **Action-0x11 sweep (item 4) — premise corrected at `408f4a3`, moved to todo 315.** The old
  "port when a bank installs a kind-0x57 record for an action-0x11 column" condition is already met
  by the shipped data: with the Csfx/Cact streams reassembled and the row restored after each Csfx
  walk, row-1 columns 0x64/0x69 install kind 0x57 in all 14 armed missions (28/28 action-0x11
  halves, measured; see `## Status`). The family is an unported divergence, tracked in
  `docs/todo/315-action-11-beam-sweep-effect.md` and BLOCKED on todo 314
  (`docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md`), whose scanner reassembly must
  land first.
- **Action-0x0F message 9 (item 5).** Unported and recorded only; port the message-9 arm only if a
  spawn class that forwards message 9 (`gHandleDomeMeshEffect.c:88-90` swallows it for kind `0x5C`)
  appears.
- **Full-suite and GPU verification (untested at `7bcba6b`).** Only the five named filtered classes
  in `FutureCop.Assets.Tests` were run at this base. The orchestrator owns integrated-head full retail
  Assets verification; `FutureCop.Gpu.Tests` is also unverified here. Historical suite results are
  not evidence for the integrated head.
- **In-game playtest (Kai).** Live interactive playtest and visual inspection of the weapon visual,
  armed-lobe/arc rendering, and ground-marker passes were not performed and remain open until Kai's
  playtest.
