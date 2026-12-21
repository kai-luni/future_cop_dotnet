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

## Status (2026-12-20, base 5e9d302, task/1223-313c)
Delivered in pkg 1223 (task/1223-313c); the residual criteria in Open remain open.

Resolved on `task/1223-313c` on top of base `5e9d30297aad54517859ca210376a06ffaf8177e` (which
already contains attempt 1 commit `4301c0c`):

- **Cross-retirement rule and C basis.** Retail draws no `DrawWeaponEffectMarkers` crosses at
  all — they are a port stand-in. In the C (`gSpawnObjectFromTable.c:315-341`,
  `gPrependSpawnNodeByKind.c:41-49`, `gRunSceneListPasses.c:45-50`,
  `gRunViewScenePasses.c:90-94`), each spawn kind maps to its `D_800A1070` (`gListHeads[0..6]`)
  bucket:
  - Kind `0x5D` (`gCreateLightObject` / `func_80040E60`) -> bucket 0 (`gListHeads[0]`): updated
    by `gUpdateObjectLights` (`func_80040A00`, `gRunSceneListPasses.c:47`) -> `gUpdateDynamicLightNode`,
    and **never passed to any draw pass in `gRunViewScenePasses` (`gRunViewScenePasses.c:21-27,90-94`)**.
    Retail emits no sprite or marker for kind `0x5D` at all. `LightObjectEffect.SpawnKind = 0x5D`
    (`src/FutureCop.Game/LightObjectEffect.cs:43`) is wired in `LevelWeapons.SpawnEffect`
    (`src/FutureCop.View/LevelWeapons.cs:1848`) and retired in `LevelScene.DrawWeaponEffectMarkers`
    (`src/FutureCop.View/LevelScene.cs:6017-6038`, gate `:6025-6026`:
    `if (effect.Kind == LightObjectEffect.SpawnKind && effect.LightObject is not null && !KeepLightObjectMarkersForTests) continue;`).
  - Kind `0x57` (bucket 5, `gDrawRibbonList`), kind `0x5E` (bucket 3, `gDrawPointTileList`),
    kind `0x5C` (bucket 2, `gDrawAttachedModelList`), and `NearPlayer` (`0x0E`) remain skipped
    when their ported visuals exist.
  - Kind `0x59` (`gCreateKind59Actor` / `func_8007043C`, bucket 1) **is** drawn in retail by
    `gDrawGlowNodeList` (`func_80070158`, `gRunViewScenePasses.c:93`) -> `gEmitGouraudDisc`
    (`func_8001484C`) / `gEmitRayBurst` (`func_80014490`), which is unported; kind `0x5A`
    (`gCreateMeshFractureEntity` / `func_8004C920`, bucket 4, `gDrawDebrisFragments` /
    `func_8004C5C8`, `gRunViewScenePasses.c:90`) and untextured flag-4 kind-`0x57` emitters are
    likewise unported, so all three keep their `DrawWeaponEffectMarkers` debug crosses.
- **Re-derived `PlayerSecondaryEffectTests.TheSceneDrawsWeaponEffectMarkersButNoBeamQuadsForType0x0A`**
  (`tests/FutureCop.Assets.Tests/PlayerSecondaryEffectTests.cs:200-232`): previously pinned the
  stand-in state (`WeaponEffectLines > 0`, `BeamQuadPrimitives == 0`). Rewritten to match C and
  the ported draw path for a clipped type-`0x0A` shot: muzzle column `0x14` (kind `0x5D`) builds
  `LightObject` + `LightObjectNodes` and draws no debug cross; impact column `0x15` (kind `0x5E`)
  builds `PeriodicEmitter` and draws point tiles (`PeriodicParticleTiles > 0`); `WeaponEffectLines == 0`;
  `BeamQuadPrimitives == 0` (type `0x0A` emits no ribbon/tracer into `BeamPrimitives`); and the
  player draw path emits the `+0x2FC` laser quad (`PlayerBeamSegmentQuads == 1`,
  `gDrawGlowDiscEffect.c:316`).
- **New/updated production-path tests:**
  - `LaserMuzzleBeamTests.LaserMuzzleSpawnResolvesColumn14ToAPortedLightObject`
    (`tests/FutureCop.Assets.Tests/LaserMuzzleBeamTests.cs:35-120`) now asserts `WeaponEffectLines == 0`
    and `PlayerBeamSegmentQuads == 1` on the firing frame while the kind-`0x5D` light object and
    `LightObjectNodes` entry exist, with a non-vacuous `KeepLightObjectMarkersForTests = true`
    control on the exact same frame (`WeaponEffectLines >= 3` and changed pixels > 0).
  - `LaserMuzzleBeamTests.UnretiredKind59SecondaryStillDrawsItsDebugCross`
    (`tests/FutureCop.Assets.Tests/LaserMuzzleBeamTests.cs:131-174`) fires shipped CONFT weapon
    `0x14` (action `0x03`, secondary column `0x78` = kind `0x59` with child `0x79` = kind `0x5D`)
    through `AdvanceSoloFrame`: asserts `spawn.Kind == 0x59`, `spawn.LightObject is null`, child
    `0x79` still materializes in `LightObjectNodes`, and the kind-`0x59` root still draws its
    3-line cross (`WeaponEffectLines == 3`, visible pixel delta > 0).
  - `LevelSceneRasterGoldenTests.RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests`
    (`tests/FutureCop.Assets.Tests/LevelSceneRasterGoldenTests.cs:303-339`) proves byte-for-byte
    through the test-only `LevelScene.KeepLightObjectMarkersForTests` (`LevelScene.cs:4367`) that
    restoring only the 22 live kind-`0x5D` column-`0x14` crosses (66 lines -> 0) reproduces every
    pre-retirement frame-120 digest, frame 0 is identical, and every changed pixel (190/174 CONFT
    orbit/chase, 216/208 OVMP orbit/chase) carries `WeaponMuzzleEffectColour` (`0xFF, 0xD0, 0x50`).
- **Re-recorded raster digests** (38 distinct frame-120 pins in
  `tests/FutureCop.Assets.Tests/LevelSceneRasterGoldenTests.cs`; **0 frame-0 digests moved**;
  CONFT point-tile diffs unchanged at 66 tiles / 52 orbit, 54 chase; OVMP UV-seed diffs unchanged
  at 5850 orbit / 2721 chase; every entry attributed solely to retired kind-`0x5D` col `0x14`
  muzzle crosses, 22 live spawns, 66->0 lines, 0 non-cross pixels):

  | File / Case | Old SHA-256 | New SHA-256 | Retired Kind & Delta |
  |---|---|---|---|
  | `LevelSceneRasterGoldenTests.cs` default CONFT orbit=true | `5CAD71460AE50B2D4A3B8994E2F71D69AF83B0660F1A82EFE8E2196881EB3EA6` | `6089F4B0AFD8A75B99ECF5599F02DE3A8BE6FC5BF6908D384FCE17B01B29843A` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` default CONFT orbit=false | `6AA96169B87FDD36A444D3B9EF2DFCDB1F5D90F9231E15376DDFC9496F6C80F1` | `FD33AD08B42A8AF46379579529F54A771257989D8F3F0E519586A46A39DEEFB8` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` default OVMP orbit=true | `8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B` | `D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352` | kind `0x5D` col `0x14` (22x3 lines, 216 px) |
  | `LevelSceneRasterGoldenTests.cs` default OVMP orbit=false | `AFCBA34D0D66439E0796F5FDDDC62CC67B5F231D6B161AD1D4D0CE925F1D5981` | `CFBC843B133DB1AE310A2863ADF99C02772AB73609D724D2EEE8DA26A0BB3C1A` | kind `0x5D` col `0x14` (22x3 lines, 208 px) |
  | `LevelSceneRasterGoldenTests.cs` strat4 CONFT orbit=true | `ADA4CE1D8C144BB2EE08D8DE7F673E932D25696EEE55208B5873B2F05EB8740E` | `6CABF004FB2DCBCBA3603858AB4D99AD2DD123947E948D109D32DCEF56998662` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` strat4 CONFT orbit=false | `FEDD4FFEE524B8FCCCBCE8F43DE527FDDD3A4611A299F50E1B358211C82EE5F1` | `7655A6B8BBFACA0A6AC4AC239ED61383FF55E86350335A8E8D403F8A15628B51` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` strat4 OVMP orbit=false | `453C4898EDC393498757A03F797E446687D60C249568C0827BD4093C0DFA8659` | `C56469DD2DDC4AD2A8A5C4CC35E8427B35E2A975F75A4C0EA775CB7CAEB17017` | kind `0x5D` col `0x14` (22x3 lines, 208 px) |
  | `LevelSceneRasterGoldenTests.cs` no-tex-anim CONFT orbit=true | `2663DCEE200748533BC8484F722EC3462CCA57D3B944CB4563F4898DB3DC5710` | `4279E9A1653BFFB422F8B0CDF8CE451093CA61BC5DC2F5CB23E98FEDA05C9AE8` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-tex-anim CONFT orbit=false | `8EE29B1CDA468028DC9B0018CEFF91F4A428F159EF7C22D9D5E577FA6CDD8382` | `BEFFD986FFB00072062A8FEA9AF698945B8A009595903C7DB0A0D4F35030B74F` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` no-tex-anim OVMP orbit=true | `151F030EEF3071ACE504ADBD42286CAD33A79391EC3D3B18109F2F8816751EBA` | `8E2AB503EF1E3C91B35C6DB55F3BAFA937993CA5E2C54075027DC8B75342B9E5` | kind `0x5D` col `0x14` (22x3 lines, 216 px) |
  | `LevelSceneRasterGoldenTests.cs` no-semi-blend CONFT orbit=true | `958B5F798E5E4E2B89451F46EA74F1EC6ABBE4AE5002413B2422DD34DDA73726` | `40A8225284A855B85C5BC374D17D0044C17E8993F106B107393860F326F8C8C4` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-semi-blend CONFT orbit=false | `4D657705D87BCEE3050A10833646BDABF197EEDE229674CB7DD22237B9D48F3E` | `7CF3887F5148F20345421D3DD2327C7D6EEACC45E79EBBE81710CB1CC0658B8A` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` no-semi-blend OVMP orbit=true | `7BF2F5AD20A16271EF11A63865902F9454BB7571E6B7E119C8E03ABDED69215F` | `626AA6EE8B5A760EA73346F56DC5FCB3C776F946692C692D6D4E2287538E1D4D` | kind `0x5D` col `0x14` (22x3 lines, 216 px) |
  | `LevelSceneRasterGoldenTests.cs` no-semi-blend OVMP orbit=false | `4ED366DAB2BF245B166C66A3E48C984574CEDC86413CA4E3A72DD7E2F0A4263C` | `61F2007999A6D604F9F4F12ACF4C6B0D01B938C9678922219134AF6E209BA576` | kind `0x5D` col `0x14` (22x3 lines, 208 px) |
  | `LevelSceneRasterGoldenTests.cs` ovmp-unseeded OVMP orbit=true | `7665BA1DC072B1AA4577143E8DDDF9FF93D03007B72745AADAC6CC12D5AC1E72` | `1443E44286414570EB3E700C29BBA93A5BA0E0F98FD3F146F0B9E8B4D68E8B70` | kind `0x5D` col `0x14` (22x3 lines, 216 px) |
  | `LevelSceneRasterGoldenTests.cs` ovmp-unseeded OVMP orbit=false | `1BA14E208FC62DA2D443DF529B5B78E98CA8A87A434C4A5048FA25597B863122` | `10BE367740AD7EBB1792614BAF2363A1E3841A84FC91CEF1132C67BE93ED1FAF` | kind `0x5D` col `0x14` (22x3 lines, 208 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-animated CONFT orbit=true | `5BA6533DBBA1F4907F9B8B81CF742D9B09F1A7EB6471005B83714953075DE7E1` | `F5531AD4CB058CD0CE7585DA4847DA4E7F8C8ECEBE1B362D6A9B41841879BB2F` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-animated-blend-on CONFT orbit=true | `F4730360AC2AEB4CCC1BE9673F9952282CB310B61A2F932FCECE85D59E6A0CAD` | `52B286F7578FC6D5F854643B97D36B45B03985A3386DD5A6655235E58BF785E7` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-animated CONFT orbit=false | `75F1D2FE63D7CBE023C2B039E2D58DDCE2D5D1D7DA47CD4179834DA1F3299351` | `C74958F298FC2B3988E466F3D4A666D230845D0ADB7E23DB905C35B6CF912666` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-animated-blend-on CONFT orbit=false | `E0BFB38BF5AA4B1E0184219B924215D023C4FF68C0EA1741F470617AAFB70B6A` | `C767B34D2B64A9F57684D9B353E33BAEBC17D15705AA74B6972CB162104BA6B0` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-frozen CONFT orbit=true | `F335CF348DFD87C8CDE8CF5C1C85E435471444125EC085EBFA8C052402EEB2A7` | `A8F9A302161F03E3FE4F8A475DE269EE1FA073B0F77AA2EEFF4F9B419C4EA905` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-frozen-blend-on CONFT orbit=true | `810F10699C9145647F19ED7E43C7A474C36F223B3430BD433BAABDA2C8039559` | `9C04A3175E96A9D749BDE70F2A6085466EB9194930C6DCD0FF3822935CF79673` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-frozen CONFT orbit=false | `4B946BB0696777C3C6574168FAF2CBB6474880EA61B10FEEAB98DB74EB712BCD` | `0CC9ED7F9F94EE91E2B081A4378471323999F7AE9D54DD64C3C306E36D805638` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` no-props-frozen-blend-on CONFT orbit=false | `6EC8C54E16FB34EA1033A39AE077B01230E38DF08B2D26DC08969EF1CE53F837` | `E7E0A219B7BC4371D72651E47B7CD46920F8E55E3E5B51B5339523972DAED3AD` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off default CONFT orbit=true | `3E3D1D0F253CC43C37E8F58C307952E022BA0AAC37C76D9A7CC35911AF529050` | `9607AA6AEB2CD3241D81B9D50BB151E6265ABDD2E75B5AD802A9DF162B4F8721` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off default CONFT orbit=false | `87EA2A26A7F9F8B94DB27559CB9E9EC8F96BF006758B87106D7BCEB607B2CD03` | `316904867ACDD7D9C31E6A50823AC7DB29F80445BCCB90B23C3261B518DD9EE9` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-tex-anim CONFT orbit=true | `CD1A08B1D7A335308F84F52EF06D8EE6D9A4D9E3578433A1238F67EAA6954A10` | `2491AB5B1DAE0DC8C3E5CE7CF922A4EFA7704AF2E1E28BBFB9E0C3E7A94498CB` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-tex-anim CONFT orbit=false | `C9A81111C09FF79535E8D4347C6DD977C0F2B9D0B4EEED48107098CD37678D1E` | `63F7A057E4885C0E79DAB844106541FFC44B539EA8468E7A6FB2EAD2C8A28698` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-semi-blend CONFT orbit=true | `AAC5BEFD4710E44BEDFC3335FF6E1B5C5697FDF073C868E6EA756C4B1E34A9D0` | `F60D13BA5BBC791A93AEF38A929E84AA1A41B7ABC2BBBDFA1318B1FBCC48F1DF` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-semi-blend CONFT orbit=false | `A0FB1911C0F623272D29FF1C2A116D115109AF5B50CDF0371799B83196381ACF` | `98AE4EFAEF6217999AF41A2D11FF465DD1B7D80D4455C966D5AF8C98AFB3BD44` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-animated CONFT orbit=true | `464098E887F281CF2D4BD06850EBFFB7DF2CCD5AC3078F3ECDE51EDE4F0FA2B5` | `63E2814A9FC7F4553AF4A485A66A88B61467D66F9616C5FDF1C7936FA0220FD5` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-animated CONFT orbit=false | `FC9367691BE0A0C4313B8170BA01829F5A3B737AF7AA562641E14FFE2F948829` | `6DCAB3BF73236003FFE77450ECCD485914736235071789CC9B0F5807083017EF` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-animated-blend-on CONFT orbit=true | `351794E1F468780CA16FC1392EE22C05ECE94C413A8C2A7FA4CE0D7C4BFB3948` | `2947A736DCF9272061FCBE42F740153F8163F58BD6096BA26B43D857521400C1` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-animated-blend-on CONFT orbit=false | `4589D12931287021FC34CE0602E27513F9BE7E43BC2A45D3E729B3CD66C5A412` | `CDACD141B0ACF36081D91B14AE6F322944C721105816EE78BEB106661E0F1B79` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-frozen CONFT orbit=true | `132AC17AFF64F2813B4BB27123F0D215C6B4F40A7C444A8A5A0791C6B563EC09` | `2545FD89237C87B00345BFB7499C96173B03CCB70D1867C14C2DFCDECCD84DE9` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-frozen CONFT orbit=false | `7830CDFDCAFFFCD7902B29A740C4D9D0B27DFDF406760C26AD28C2B68460D2D7` | `247F5312AB55AD36BFE8D52D1116B432AF32297D604AE9EED598B87ABB237EB6` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-frozen-blend-on CONFT orbit=true | `49E7BE3B65ECA42568A17BCFAA3CAC34C9D5FAFC1950DA9E40A113B9A97C33ED` | `68782734870E3394EAB219FC5EF661030A6AE7537C97ACD89F7091F113017B1D` | kind `0x5D` col `0x14` (22x3 lines, 190 px) |
  | `LevelSceneRasterGoldenTests.cs` tiles-off no-props-frozen-blend-on CONFT orbit=false | `75EF9EF1842836A629641D1B1DC1BAA3F129F012C174B98756C59BC75BD9FFF0` | `7166BBA67F021A53843E2B9AA05C8CB286E7180D56FF42D999C9BDC0CD0854FE` | kind `0x5D` col `0x14` (22x3 lines, 174 px) |

- **Counts** (env `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`; filtered runs, never the full suite):
  `LevelSceneRasterGoldenTests` 47/47 (`rc=0`), `LaserMuzzleBeamTests` 4/4 (`rc=0`),
  `PlayerSecondaryEffectTests` 10/10 (`rc=0`), `MuzzleEffectGeometryTests` 8/8 (`rc=0`),
  `EmitterParticleLightTests` 5/5 (`rc=0`), `MenuFlowTests` 76/76 (`rc=0`),
  `HeavyUnitPurchaseP2Tests` 3/3 (`rc=0`), `CactArchiveOrderTests` 6/6 (`rc=0`),
  `ResupplyShippedPlacementTests` 3/3 (`rc=0`), `SkyCaptainSceneTests` 18/18 (`rc=0`),
  `PrecinctAssaultRoundProgressionTests` 5/5 (`rc=0`), `PadPairTestBoundaryTests` 1/1 (`rc=0`),
  `SplitScreenViewTests` 20/20 (`rc=0`); combined filtered run **206/206** (`rc=0`, 0 failed, 0 skipped).
- **Mutation proof** (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-restore --no-incremental -v q` per mutant, unpiped `dotnet test --no-build` with `rc=$?` on the next line):
  - Mutant (a) — restore kind-`0x5D` cross in `LevelScene.DrawWeaponEffectMarkers` (`LevelScene.cs:6025-6026`):
    `LaserMuzzleBeamTests` Failed 1 / Passed 3 / Total 4 (`rc=1`);
    `PlayerSecondaryEffectTests` Failed 1 / Passed 9 / Total 10 (`rc=1`);
    `LevelSceneRasterGoldenTests` Failed 40 / Passed 7 / Total 47 (`rc=1`).
  - Mutant (b1) — widen kind gate in `LevelScene.DrawWeaponEffectMarkers` to also retire kind `0x59`:
    `LaserMuzzleBeamTests` Failed 1 / Passed 3 / Total 4 (`rc=1`, `UnretiredKind59SecondaryStillDrawsItsDebugCross`).
  - Mutant (b2) — break kind gate in `LevelWeapons.SpawnEffect` (`LightObjectEffect.SpawnKind` -> `0x5E`, `LevelWeapons.cs:1848`):
    `LaserMuzzleBeamTests` Failed 3 / Passed 1 / Total 4 (`rc=1`);
    `PlayerSecondaryEffectTests` Failed 1 / Passed 9 / Total 10 (`rc=1`);
    `LevelSceneRasterGoldenTests` Failed 40 / Passed 7 / Total 47 (`rc=1`).
  - Restores confirmed by identical before/after SHA-256 pairs:
    `src/FutureCop.View/LevelScene.cs` `c77327f12767428247aeed4e9c61a885bc750952563be5f25d9ae5d54d6dbb29`,
    `src/FutureCop.View/LevelWeapons.cs` `67b0af7b443037178cfe20d2a140294249589172a897e458759e902493b6347f`;
    rebuilt `--no-incremental` clean and re-verified 206/206 green.
- **Citation re-pins** (verified at delivery state):
  `LightObjectEffect.SpawnKind` `src/FutureCop.Game/LightObjectEffect.cs:43`;
  `LevelScene.KeepLightObjectMarkersForTests` `src/FutureCop.View/LevelScene.cs:4367`;
  `LevelScene.QueuePlayerBeamSegment` `src/FutureCop.View/LevelScene.cs:5810` (was `:5803`);
  `LevelScene.QueueWeaponRibbonEmitters` `src/FutureCop.View/LevelScene.cs:5916` (was `:5909`);
  `LevelScene.DrawWeaponEffectMarkers` `src/FutureCop.View/LevelScene.cs:6017-6038` (was `:6009`);
  `LevelWeapons.EmitBeamSegment` `src/FutureCop.View/LevelWeapons.cs:1634` (unchanged);
  `LevelWeapons.UpdateBeamFrame` `src/FutureCop.View/LevelWeapons.cs:1718` (unchanged);
  `LevelWeapons.SpawnEffect` `src/FutureCop.View/LevelWeapons.cs:1811` (unchanged);
  `BeamGeometry.MuzzleEffectColumn` `src/FutureCop.View/BeamGeometry.cs:182` (unchanged);
  `EmitterEffectParams.FromRecord` `src/FutureCop.View/BeamGeometry.cs:1092` (unchanged).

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
- **Citation re-pins** (todo 253, the resupply binding, the negative-heading start, the sky-captain census and this change moved lines; verified on the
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

- **Cross retirement for kind-0x5D spawns is closed** (delivered on `task/1223-313c`: columns
  `0x14`/`0x19` and every other kind-`0x5D` light object no longer draw `DrawWeaponEffectMarkers`
  crosses; all 38 moved frame-120 pins in `LevelSceneRasterGoldenTests` are re-recorded with
  attribution; `PlayerSecondaryEffectTests.TheSceneDrawsWeaponEffectMarkersButNoBeamQuadsForType0x0A`
  is re-derived from the C).
- **No map-lighting renderer:** `LevelWeapons.LightObjectNodes` are data coverage only. Retail's
  kind-`0x5D` visual is the dynamic map light of `gSpawnLightForEffect` (`func_80040734`) updated
  by `gUpdateObjectLights` (`func_80040A00`, `gRunSceneListPasses.c:47`) -> `gUpdateDynamicLightNode`
  (`func_80049980`), whose terrain lighting renderer, `gQuerySurfaceHeight` snapping, and
  `func_8005A654` descriptor-rate resolution are not ported, so no rendered pixels come from the
  nodes. The negative-angle `func_80019668` draw of `gSpawnDynamicLightNode.c` is deliberately not
  reproduced (it would shift the shared mission PRNG stream); the raw request word is kept on the node.
- **Kind-0x59 and kind-0x5A remain incomplete:** `Kind59GlowActor` now initializes the six
  message-0 colour slopes, bounds and starting values for root player weapon spawns only
  (`gHandleActor59Msg.c:71`, `gInitGlowColorChannelSlopes.c:28-48`); this is latent data with no
  visible change. Child and non-weapon kind-0x59 spawns are not wired. The constructor's three
  `func_80019668` jitter draws (`gCreateKind59Actor.c:173-180,193-197`) must run at the actual
  factory constructor position, before radial contacts and child constructors
  (`gSpawnObjectFromTable.c:319-320,383-386,411-420,486-500`); the factory currently constructs
  children before `LevelWeapons` sees the created list. The factory is outside this assignment's
  allowed production paths. Also open: `gBuildRotationMatrix` velocity triple (:185-189),
  message-0 parent transform (`gHandleActor59Msg.c:65-69`), full message handling, integrator
  (`gIntegrateActor59List` / `func_80070048`), and draw pass (`gDrawGlowNodeList` /
  `func_80070158` -> `gEmitGouraudDisc` / `func_8001484C` and `gEmitRayBurst` / `func_80014490`,
  `gRunViewScenePasses.c:93`). Kind `0x5A` (`gCreateMeshFractureEntity` / `func_8004C920`,
  `gDrawDebrisFragments` / `func_8004C5C8`, `gRunViewScenePasses.c:90`) and untextured flag-4
  kind-`0x57` emitters also remain unported; all three keep their `DrawWeaponEffectMarkers` debug
  crosses until the corresponding draw is ported.
- **MG impact column `0x53` (kind `0x59`) is not spawned by the player projectile path:** the
  port's projectile path does not spawn impact effects yet, so column `0x53` is only exercised via
  direct `Kind59GlowActor` construction on the shipped record.
- **`gDrawBeamQuad` unused branches:** flags-1-only (code `0x2E`) and untextured (code `0x3A`)
  branches of `func_80014C64` remain unported because no shipped descriptor uses them.
- **No retail capture / unknown Kai loadout:** Kai's confirmed PA loadout is unknown (Cross column
  ids `0x15`/`0x13`/`0x14` carry muzzle columns `0xBE`/`0x6E`/`0x78`, kinds `0x5D`/`0x57`/`0x59` in
  bank 1), and perceived MG ribbon appearance is unverified without a retail/emulator capture.
- **Lead-owned gates:** full retail suite, asset-free CI, and Kai's playtest remain open.

## Status (2026-12-21, base 7cf3db680dadc1648d21dc8eba185796f517f6c4, task/1224-313)

- Partial, latent change: root player weapon kind-`0x59` effects now retain the copied actor's
  message-0 colour values, six signed Q12 slopes, and endpoint ordering. This ports
  `gInitGlowColorChannelSlopes.c:28-48`, invoked from `gHandleActor59Msg.c:71` after creation
  (`gSpawnObjectFromTable.c:319-320,383-386`). No rendered behavior, PRNG or cross retirement
  changed. Constructor jitter, transform, integration, drawing, factory-wide coverage and MG
  impact remain open above; this is not the full goal.
- The two production-fire CONFT regressions reach weapon `0x14` column `0x78` (duration below 16,
  zero slopes) and weapon `0x24` column `0xB4` (duration 614, slopes -740/-1701, endpoint swap).
  The same two inputs were transferred to a scratch native harness linked against the original C:
  2/2 passed, rc 0. Original leaf_extra harness also passed 511 checks (60 functions, rc 0), but
  those wider cases were C-only, not transferred to the port.
- Retail nonincremental test-project build: 28 warnings, 0 errors, rc 0. Filtered test counts
  (failed/passed/skipped, all rc 0): LaserMuzzleBeam 0/8/0; BeamSweep 0/6/0; BeamRibbon 0/13/0;
  EnemyBoltAndMuzzle 0/8/0; raster golden 0/49/0; split view 0/20/0; periodic emitter 0/71/0;
  second player weapon 0/7/0; rocket slot 0/14/0. No digest moved and no pins were rewritten.
- Mutation: forcing nonzero slopes to zero, rebuilt `--no-incremental`, produced 1 failed,
  1 passed, 0 skipped, rc 1; byte-identical restoration and rebuild gave 0/2/0, rc 0.
  `LightObjectEffect.cs` SHA-256 before and after:
  `bc4b6535e075082815f5ec184ead075f77a20a5b0d0283286cbaa3281198f798` /
  `bc4b6535e075082815f5ec184ead075f77a20a5b0d0283286cbaa3281198f798`.
- Brief's copied rule line names task/1224-312 and base 5a52da98; its task-313 header and the
  actual authorized checkout name task/1224-313 and base 7cf3db6, which this work used.

