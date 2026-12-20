## Problem

Kai's CONFT playtest of PR #89 (Precinct Assault 1P, 2026-12-20): "The muzzle fire of
weapon 1 is still off (laser and MG); do they have the same graphics?" and "The laser
animation (weapon slot 1) is off."

The verified slot mapping (disc data, below) is the reverse of the report's parenthetical:
with the boot controller preset, **Square (key Z) fires slot 0 and carries the laser; Cross
(key X) fires slot 1 and carries the MG**. Kai's "weapon slot 1" reads consistently only as
1-based (the first slot, Square, the laser). The PA loadout columns are typed, so this holds
for any loadout Kai confirmed, not just the boot default: column 0 (Square) lists only
beam/dome ids {0x05, 0x00, 0x02, 0x01, 0x03}, column 1 (Cross) only projectile/attach ids
{0x15, 0x10, 0x12, 0x13, 0x14} (`PrecinctAssaultData.LoadoutRows`,
`src/FutureCop.Game/PrecinctAssaultData.cs:85-94`).

What is wrong, deduced from code and disc data (root cause proven at code level, retail
appearance not captured):

- **Laser muzzle flash (Square, slot 0, id 0x00).** Retail spawns a kind-`0x5D` *light
  object* (constructor `gCreateLightObject`, `func_80040E60`) from spawn column `0x14`.
  The port has no light-object constructor or draw: the spawn is recorded but rendered as a
  three-line cross marker (`LevelScene.DrawWeaponEffectMarkers`,
  `src/FutureCop.View/LevelScene.cs:5857-5878`), a viewer stand-in.
- **Laser animation (the beam itself).** Retail's type-`0x0A` beam is drawn per frame
  through the control `+0x2FC` chain (`gBeamPartUpdate` stores the firing side;
  `gEmitObjectBeamSegment` reads it in the player's draw handler and emits a
  `gDrawBeamQuad` segment from the firing arm's muzzle). The port emits no geometry for
  type `0x0A` at all (`LevelWeapons.UpdateBeamFrame`,
  `src/FutureCop.View/LevelWeapons.cs:1681-1682`) and has no `+0x2FC` equivalent.
- **MG muzzle flash (Cross, slot 1, id 0x10).** The port draws the kind-`0x57` ribbon
  emitter of column `0x4F` (pinned by tests), but the retail record's child column `0x4E`
  is a kind-`0x5D` light object and the shot's impact column `0x53` is kind `0x59`; neither
  constructor is ported, so those parts show as cross markers or nothing.
- **Kai's question — same graphics? No.** MG muzzle = kind `0x57` emitter
  (`gCreateEmitterObject`, `func_800762B0`); laser muzzle = kind `0x5D` light object
  (`gCreateLightObject`, `func_80040E60`). Different spawn columns, different kinds,
  different constructors.

## Evidence

- **Button to slot (port and C agree).** `WeaponInput.PrimaryMask = 0x04000000` (Square,
  slot 0), `SecondaryMask = 0x00400000` (Cross, slot 1), `WeaponMask = 0x01000000`
  (Circle, slot 2) — `src/FutureCop.Game/WeaponInput.cs:18-22`; keyboard Z/X/C map to
  Square/Cross/Circle — `tools/FcMainMenu/MenuFlow.cs:1107-1113`. The chain is
  `PadButtons` (PS1 pad order, Square = bit 15) `src/FutureCop.Game/Mech/MechInput.cs:15-21`
  → `PadMapping.Default` `:41` → `MapPadButtons` `:85` → `TranslatePadButtons` `:121-144`
  (the `0x08000000→0x04000000`, `0x04000000→0x00400000` permutation of
  `gTranslatePadButtons.c:76-92`) → `gWeaponSlotInput` fires slot 0 on `buttons &
  0x4000000`, slot 1 on `buttons & 0x400000` (`gWeaponSlotInput.c:71-76`). Boot loadout
  ids {0x00, 0x10, 0x20} — `WeaponSlots.DefaultSlotIds`,
  `src/FutureCop.Game/WeaponSlots.cs:32`; a session loadout re-equips the slots
  (`LevelScene.cs:594`).
- **CONFT registry (read from `build/disc/files/PA/CONFT.MIS` with a read-only scan
  replicating `WeaponCatalog.BuildRegistry`).** id `0x00` = tACT section `0x03F` @ file
  `0x17B9C4`, half A action `0x0A` (beam type 10), impact column def+`0x1A` = `0x15`,
  muzzle column def+`0x1B` = `0x14`, sound `0x1A`, ammo 6000; half B (reserve-gated,
  ammo 0) action `0x0A`, columns `0x1B`/`0x19`. id `0x10` = tACT `0x044` @ `0x17BE38`,
  half A action `0x03` (direct projectile), model Cobj 44, def+`0x1B` = `0x4F`,
  def+`0x1A` = `0x53`, sound `0x2D`, ammo 145; half B action `0x12`, ammo 0. id `0x20` =
  tACT `0x049` @ `0x17C2AC`, action `0x04` (lob). So the boot loadout is laser (Square) /
  MG (Cross) / lob (Circle); the port's own test fires Cross and gets the MG record
  (`MuzzleEffectGeometryTests.cs:379`, asserts id `0x10`, action `0x03`, column `0x4F`).
- **Retail muzzle producers.** Projectile weapons: `gWeaponFireDispatch` spawns the
  secondary object from def+`0x1B` at row 1 — owner = the spawned projectile when one
  exists, else a t60 block anchored to the firing arm instance for `0x64` ticks
  (`gWeaponFireDispatch.c:287-297`). Beam weapons: `gWeaponSlotUpdate` routes types
  10..12 and 14 to `gBeamPartUpdate` instead (`gWeaponSlotUpdate.c:190-194`), which spawns
  the impact effect from def+`0x1A` at the traced far end (lifetime 5, param `0x800`,
  `gBeamPartUpdate.c:424-429`) and the muzzle effect from `id` = def+`0x1B` (or
  `s1->unk15` for a 0x0B ribbon record, `:265-268`) attached to the firing arm instance
  with lifetime `0x60` (`:431-437`); the swept trace is `:346-350`.
- **The graphics are different records (CONFT spawn bank 1, the row both paths pass;
  scanned like `EnemySpawnTable.ScanBankRecords`).** Column `0x4F` @ chunk `0x66BB8` =
  kind `0x57` (emitter), child `0x4E` = kind `0x5D` (light), child `0x50`. Column `0x14` @
  `0x66424` = kind `0x5D`, no child; column `0x19` @ `0x664EC` = kind `0x5D`. Laser impact
  columns `0x15`/`0x1B` = kind `0x5E` (periodic emitter). MG impact column `0x53` = kind
  `0x59`, child `0x54`. The kind dispatch is `gSpawnObjectFromTable.c:315-341`:
  `0x5D→func_80040E60` (`gCreateLightObject`, `docs/FUNCTION_MAP.md:908`),
  `0x57→func_800762B0` (`gCreateEmitterObject`, `FUNCTION_MAP.md:3532`),
  `0x59→func_8007043C`, `0x5E→func_800447F0`, `0x5C→func_8006EB80`; the child chain
  recurses at `:500`.
- **The retail laser animation chain (type `0x0A`).** `gBeamPartUpdate` stores the firing
  side `s7` at control `+0x2FC` (`gBeamPartUpdate.c:407-408`); `gUpdatePlayerEntity`
  resets it to -1 every frame (`gUpdatePlayerEntity.c:209`). The player's draw handler
  `gDrawGlowDiscEffect` (`func_800597C0`; "state is the owning player object",
  `gDrawGlowDiscEffect.c:152-153`; reached from `func_80059ABC` message 3, `:195-197`)
  calls `gEmitObjectBeamSegment` at `:316`. That reads `state->part` (= `+0x2FC`), returns
  when negative, else transforms vertex 0 of arm instance `state+0x178 + side*76`, offsets
  the end point by the instance's `+0x1C/+0x20/+0x24` words (`<<4 >>8`), picks
  `D_8009AF94[func_80019668() % 3]` into `D_8009AF88` and calls `gDrawBeamQuad`
  (`gEmitObjectBeamSegment.c:75-89`; `func_800596C4`, `FUNCTION_MAP.md:1825`).
  `gDrawBeamQuad` (`func_80014C64`, `FUNCTION_MAP.md:1906`) projects both points and
  emits one stretched screen quad from the effect descriptor at `D_8009AF78`
  (`gDrawBeamQuad.c:14,67+`). Executable bytes (SLUS_007.39, file offset = address -
  `0x80010000` + `0x800`): descriptor @ `0x8B778` = `c0=c4=0x7F7F7F00`, width words
  `a8=aC=0x40`, color word at +`0x10` (overwritten per call), tex byte `0x09`, flags `3`;
  color table `D_8009AF94` @ `0x8B794` = {`0x34E316D7`, `0x03F016E5`, `0xE36F214F`}.
- **Port state at `5171287`.** `LevelWeapons.TryFireSlot` (`LevelWeapons.cs:405`) routes
  beam actions at `:446` (`BeamType` `:1322`) into `FireBeam` (`:1328`); projectile
  secondaries spawn at `:535-540`. `UpdateBeamFrame` (`:1650`) rebuilds geometry only for
  `0x0B`/`0x0C` — "0x0A only stores s7 at b->unk2FC (:408) ... neither emits beam
  geometry" (`:1681-1682`) — then spawns the impact (`:1687-1692`) and muzzle
  (`:1693-1700`, column via `BeamGeometry.MuzzleEffectColumn`,
  `src/FutureCop.View/BeamGeometry.cs:182-183`) effects through `SpawnEffect` (`:1740`).
  `SpawnEffect` builds a `WeaponRibbonEmitter` only when `EmitterEffectParams.FromRecord`
  accepts the record, which gates on kind `0x57` (`BeamGeometry.cs:986-988`); a periodic
  emitter exists only for kind `0x5E` (`SpawnTableFactory.cs:333-341`). Kind `0x5D` and
  `0x59` spawns therefore carry no visual, and `LevelScene.DrawWeaponEffectMarkers`
  (`LevelScene.cs:5857-5878`, skip condition `:5863`) draws a three-line cross for every
  effect without a ribbon/periodic emitter — the cross Kai sees at the laser muzzle.
  `QueueWeaponRibbonEmitters` (`:5766`, emitter gate `:5772`) draws only ribbon emitters.
  No port symbol models control `+0x2FC` (grep for `2FC` in `src/` matches only
  `func_8002FC90` comments). The MG ribbon itself is pinned by
  `MuzzleEffectGeometryTests.cs:78` (packet golden vectors) and `:379` (visible ribbon
  pixels when firing Cross).
- **Verification limits.** No build or test run (brief); all port claims are from reading
  source at `5171287`. Disc bytes were read with read-only Python scans of
  `PA/CONFT.MIS` and `SLUS_007.39` under the evidence repo; no retail frame or emulator
  capture was available, so no claim about the perceived retail appearance is made.

## Acceptance

- A production-path test fires Square (slot 0, id `0x00`) in CONFT and asserts the muzzle
  spawn resolves row-1 column `0x14` to a kind-`0x5D` light object that is actually drawn
  (constructor `func_80040E60` ported), not a `DrawWeaponEffectMarkers` cross; mutating
  the column, the kind gate or the draw turns it red.
- While the Square trigger is held, each frame emits the `gDrawBeamQuad` segment of
  `gEmitObjectBeamSegment.c:75-89`: from = vertex 0 of arm instance `state+0x178 +
  side*76`, to = from + (instance `+0x1C/+0x20/+0x24` `<<4 >>8`), color =
  `D_8009AF94[func_80019668() % 3]`, descriptor `D_8009AF78` (widths `0x40`, tex `0x09`,
  flags `3`) — driven by a ported control-`+0x2FC` word set by the type-`0x0A` branch
  (`gBeamPartUpdate.c:407-408`), cleared each frame like `gUpdatePlayerEntity.c:209`, and
  consumed from the player draw path like `gDrawGlowDiscEffect.c:316`. A test asserts the
  segment exists on a firing frame and not on a non-firing frame.
- The MG muzzle keeps its kind-`0x57` ribbon (existing
  `MuzzleEffectGeometryTests` stay green) and additionally draws the child column `0x4E`
  light object; the impact column `0x53` (kind `0x59`) gets its constructor
  (`func_8007043C`) or an explicit, documented stand-in replacing the cross marker.
- No `DrawWeaponEffectMarkers` cross remains for columns `0x14`, `0x19`, `0x4F`, `0x4E`,
  `0x53` once the real visuals exist.
- Filtered Assets suites stay green on the delivery SHA; the full retail Assets/Gpu
  suites and a device playtest remain lead-owned checks.

## Status (2026-12-20, base 2c40ae4ecad9616132513a4cc23c88462846f7cc, task/1223-313)

Ported on task/1223-313 (delivery SHA is the commit of this branch; filtered runs below were
made on that exact state):

- **Kind-0x5D light object.** `LightObjectEffect` (src/FutureCop.Game/LightObjectEffect.cs)
  ports the `func_80040E60` field copies (gCreateLightObject.c:49-77) and `BuildLightRequest`
  ports `func_80040734` (gSpawnLightForEffect.c). `LevelWeapons.SpawnEffect`
  (src/FutureCop.View/LevelWeapons.cs:1811) constructs it for every kind-0x5D record of the
  requested column and its child chain (gSpawnObjectFromTable.c:500) and materializes each
  request as a `ParticleLight` node in the new `LevelWeapons.LightObjectNodes`
  (LevelWeapons.cs:220), released with the effect spawn (message 10 of
  gHandleLightObjectMsg.c:77-83). The nodes are tracked separately from `ParticleLights`
  because that list is the emitter-particle path pinned by EmitterParticleLightTests; retail
  allocates both from the one D_8009F784 pool. Data coverage only: the port has no
  map-lighting renderer, so no pixels come from the nodes.
- **Laser beam segment.** `LevelWeapons.BeamControlPart` is the control +0x2FC word: set to the
  firing side by the type-0x0A branch in `FireBeam` (gBeamPartUpdate.c:407-408), cleared to -1
  at the top of `Advance` (gUpdatePlayerEntity.c:209). `EmitBeamSegment`
  (LevelWeapons.cs:1634) ports `func_800596C4` (gEmitObjectBeamSegment.c:75-89): from = vertex 0
  of the arm instance state+0x178+side*76, to = from + ((w << 4) >> 8) over the instance's
  +0x1C/+0x20/+0x24 words — transcribed against the retail asm of func_800596C4 and
  func_80010750 as the third column of the instance rotation matrix, i.e. `Gte.Mat.W[6..8]` —
  color = D_8009AF94[func_80019668() % 3]. `BeamGeometry.BeamQuadPacket`
  (src/FutureCop.View/BeamGeometry.cs) ports `func_80014C64` for the D_8009AF78 descriptor
  (flags 3, code 0x3E): widths 0x40, tex 0x09 (CLUT 0x7F58, Tpage 0x00BE), the
  gDrawBeamQuad.c:14-66 width math and the flags-3 packet shape, transcribed from
  gDrawBeamQuad.c and cross-checked against the retail asm of func_80014C64. The descriptor
  bytes and the color table {0x34E316D7, 0x34F016E5, 0x34FE16F2} were re-read from
  SLUS_007.39 at file offsets 0x8B778/0x8B794 (the todo's Evidence values for table entries
  2 and 3 were wrong; the disc values are authoritative). `LevelScene.QueuePlayerBeamSegment`
  (LevelScene.cs:5803) consumes it from the player draw path like gDrawGlowDiscEffect.c:316,
  after each mech's instance submits, and `PlayerBeamSegmentQuads` counts the quads.
- **Kind-0x59 constructor.** `Kind59GlowActor` (LightObjectEffect.cs) ports the deterministic
  field copies of `func_8007043C` (gCreateKind59Actor.c:146-205) on the shipped MG impact
  record (row 1 column 0x53). Not ported: the three func_80019668 jitter draws and the
  gBuildRotationMatrix velocity triple (for column 0x53 all jitter words are non-negative and
  the rotation scale is 0, so they would draw nothing and produce a zero triple), and the
  actor's draw handler (gHandleActor59Msg / func_8006F898) — no player fire path spawns
  column 0x53 yet (the port's projectile path does not spawn impact effects).
- **DEVIATION, not delivered:** retiring the `DrawWeaponEffectMarkers` cross for kind-0x5D
  spawns. Implemented and tested, then reverted: it moves 36 of the 43 pinned
  LevelSceneRasterGoldenTests frame-120 digests (the deterministic replay holds Square and
  22 live column-0x14 crosses x 3 lines are pixel-visible in those frames — reproduced
  exactly: with the crosses the frame-120 CONFT orbit=false render hashes to the pinned
  6AA96169B87FDD36A444D3B9EF2DFCDB1F5D90F9231E15376DDFC9496F6C80F1, without them to
  FD33AD08B42A8AF46379579529F54A771257989D8F3F0E519586A46A39DEEFB8). With the skip line
  removed everything else is digest-neutral: 43/43 unchanged. The cross therefore stays as
  the documented stand-in (comment at LevelScene.cs:6009) until a lead authorizes the re-pin;
  the acceptance items "not a DrawWeaponEffectMarkers cross" and "no cross remains for
  0x14/0x19" are blocked on that decision. The one-line change is
  `if (effect.LightObject is not null) continue;` in DrawWeaponEffectMarkers.
- **Correction to Open:** `func_8003E984` is not "not decompiled" — it is
  `gSpawnObjectFromTable`, decompiled at
  src/game/gameplay-ai/gSpawnObjectFromTable.c:269 (kind dispatch switch at :315-341, child
  recursion at :500) in the evidence repo.
- **Citation re-pins** (todos 253/259/309/274 and this change moved lines; verified on the
  delivery state): DrawWeaponEffectMarkers LevelScene.cs:6009 (was :5857-5878 at 5171287),
  QueueWeaponRibbonEmitters LevelScene.cs:5909 (was :5864), UpdateBeamFrame
  LevelWeapons.cs:1718 (was :1650), SpawnEffect LevelWeapons.cs:1811 (was :1740),
  EmitterEffectParams.FromRecord BeamGeometry.cs:1092 (was :986-988); MuzzleEffectColumn
  BeamGeometry.cs:182 is unchanged.
- **Counts** (env FC_REQUIRE_RETAIL=1, FC_RETAIL_DISC=build/disc/files,
  FUTURECOP_SLUS=build/disc/files/SLUS_007.39; filtered runs, never the full suite):
  LaserMuzzleBeamTests 3/3 (new), LevelSceneRasterGoldenTests 43/43 unchanged digests,
  MuzzleEffectGeometryTests 8/8, EmitterParticleLightTests 5/5, MenuFlowTests 76/76,
  HeavyUnitPurchaseP2Tests 3/3, CactArchiveOrderTests 6/6, ResupplyShippedPlacementTests 3/3;
  combined filtered run 147/147. Mutation proof on LaserMuzzleBeamTests (rebuild
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
  --no-incremental -v q` per mutant, filter run with rc captured on the next line):
  column mutant (MuzzleEffectColumn -> 0) Failed 1/Passed 2/Total 3 rc=1; kind-gate mutant
  (SpawnEffect 0x5D -> 0x5E) Failed 2/Passed 1/Total 3 rc=1; draw mutant
  (QueuePlayerBeamSegment early return) Failed 1/Passed 2/Total 3 rc=1. Restores confirmed by
  sha256 pairs: BeamGeometry.cs a2021b8991dc5d14c9c9aacebf7dc8af5788cd2db85a24012a0c55e4cc915e24,
  LevelWeapons.cs a770c4e4f1835b2569e81c458865711b7454005089208ce55427a79795db3828,
  LevelScene.cs 9cf9e751fd71cfb03855ea401576924e807a2ddf81a7fbc01769ee459074581e (identical
  before and after each mutant); final rebuilt filtered run 147/147 green.

## Open

- **Cross retirement for kind-0x5D spawns (acceptance items "not a cross" / "no cross remains
  for 0x14, 0x19") is blocked on a lead-owned re-pin** of the LevelSceneRasterGoldenTests
  frame-120 digests — see the Status block for the exact evidence and the one-line change.
- The kind-0x5D node is data coverage only: the retail visual is the dynamic map light of
  gSpawnLightForEffect whose shading renderer (gUpdateDynamicLightNode's effect on terrain
  lighting, gQuerySurfaceHeight snapping, the func_8005A654 descriptor-rate resolution) is not
  ported, so no rendered pixel comes from it. The negative-angle func_80019668 draw of
  gSpawnDynamicLightNode.c is deliberately not reproduced (it would shift the shared mission
  Prng stream); the raw request word is kept on the node.
- The kind-0x59 constructor is ported only as deterministic field copies (see Status); its
  jitter draws, velocity triple and draw handler remain unported, and no player fire path
  spawns the MG impact column 0x53 yet (the projectile path does not spawn impact effects).
- The kind-0x5A (`func_8004C920`) constructor remains unported: no shipped CONFT row-1 record
  reachable from the boot loadout's fire paths uses it.
- Kai's confirmed PA loadout (cursor positions on the loadout screen) is unknown. The
  column typing pins the laser family to Square and the projectile family to Cross for any
  selection, but the exact ids — and therefore the exact spawn columns — may differ from
  the boot defaults {`0x00`, `0x10`, `0x20`}; e.g. Cross column ids `0x15`/`0x13`/`0x14`
  carry muzzle columns `0xBE`/`0x6E`/`0x78` (kinds `0x5D`/`0x57`/`0x59` in bank 1). Kai
  can supply the loadout he confirmed or a retail capture.
- Whether the port's MG ribbon matches the retail flash *as perceived* is unverified: the
  golden vectors pin the packet stream, not the texture atlas entry
  (`D_8009B234[payload[0x41]]`) or VRAM content in a live frame. Needs a retail capture.
- The kind-`0x5A` (`func_8004C920`) constructor is unported generally, not only for these
  weapons; the light object `func_80040E60` is called by `func_8003E984`, which **is**
  decompiled in the reference (gSpawnObjectFromTable,
  src/game/gameplay-ai/gSpawnObjectFromTable.c:269) — the earlier claim here was wrong.
- `gDrawBeamQuad`'s packet shape for flags `3` and the player arm instances'
  `+0x1C/+0x20/+0x24` offset words are now transcribed (see Status); the flags-1-only
  (code 0x2E) and untextured (code 0x3A) branches of func_80014C64 remain unported because
  no shipped descriptor uses them.
- The report's parenthetical (Square = MG, Cross = laser) contradicts the disc data; this
  todo uses the verified mapping and assumes Kai's "weapon slot 1" is 1-based. If Kai
  truly means 0-based slot 1 (Cross) as the laser, his session carried a beam id in
  column 1, which no shipped PA column list contains.
- No retail frame or emulator capture was available; every disc statement is a byte read
  from the evidence repo and every port statement is verified by the filtered runs above.

