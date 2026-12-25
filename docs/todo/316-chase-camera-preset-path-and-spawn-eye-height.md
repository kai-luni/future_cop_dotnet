Status: OPEN — pkg 1227 delivered (type-80 dispatch with focus take/drop, chase focus branch, eye-offset zeroing, real target finder, dead-end basis, last type-80 owner, per-player table order and every D_8009F9A0 reader, with 16 mutation witnesses; task/1227-316b 374aa52 merge bf10fca, task/1227-316c 195f858 merge 8161a76); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-316b` (`374aa52`, merge `bf10fca`) and `task/1227-316c` (`195f858`, merge
`8161a76`): type-80 (Cact/Csac) dispatch with focus take/drop (`gHandleCameraOverrideMsg.c:79-137`),
the chase focus branch (`gUpdateChaseCamera.c:263-285`) in `ChaseCameraState.StepTransform`,
eye-offset zeroing (`gComputeCameraEye.c:120-124`), the real target finder
(`gFindTargetEntity.c:113-163` over the active table per `gSelectNextPathNode.c:105-119`), dead-end
basis and reference vertex (`gStepPathMover.c:252-256`, `gOrientEntityBasis.c:64-102`), last type-80
owner, per-player table order (`gBroadcastEntityMessage.c:47-53`), and every `D_8009F9A0` reader
(frame delta `gStepGameplayFrameTime.c:89-95`, solo/split cull
`gCullActiveEntitiesSolo.c:92-99`/`gCullActiveEntitiesSplit.c:86-91`, scene centre
`gRunViewScenePasses.c:80-84`, solo HUD switch `gRunSoloSessionFrame.c:196-199`,
form-change/Start-retire `gUpdatePlayerFormAndMotion.c:179,258-261`, load-time view placement
`gPlacePlayerViews.c:95-119`), with 16 mutation witnesses.

Merge `597f205` (task/1227-f1) later switched the four disc-dependent camera theory rows (two in
`CameraOverrideRailTests.cs`, two in `CameraOverrideReaderTests.cs`) to `[ConftTheory]`, so they now
skip without the disc and the asset-free CI job stays green.

Attempt 2 had read the wrong record layout (rail block +0x24, control bytes +0x38, focus release
flag on rail flags at +0xDC, heading from live rail yaw); attempt 3 corrected it and also corrected
attempt 2's three tests.

Residuals: `gOrientEntityBasis` reads past the 0x120-byte type-80 block, which retail never clears
(port uses 0); first rail link range uses 0 where retail depends on leftover memory; Start-retire
ordering for a focus behind the player; scene passes glow, debris, point tiles and muzzle
domes/rings use the focus centre but only glow has its own test (beams, tracers, ribbons have no
distance cull in the port); with no focus set the scene centre stays the player rather than retail's
ground anchor; unmodelled entity classes (types 27, 31, wrecks) cannot be found as targets;
`MenuFlow.cs:1692` still reports its own substep count while a delta override runs (`tools/` was
outside the allowed paths); no shipped record spawns type 80 so nothing is visible in normal play;
no device playtest.

## Problem

Two pre-existing, non-blocking chase-camera gaps noted by the independent FCPR review of PR #90
(round 3, finding F1 follow-ups); both existed before PR #90:

- **N1 — preset-placement camera path not ported.** Retail's `gUpdateChaseCamera` cuts to a
  preset-placed camera while a form change runs: a non-zero `info->lock` selects preset 17
  (`gUpdateChaseCamera.c:263-264`), and the non-zero-mode branch calls `gFindClearCameraPreset`
  (`:265-268`) with the placement committed through `gPlaceCameraFromPreset` (`:297`, under
  `selected > 0`). The port's `ChaseCameraState.StepTransform`
  (`src/FutureCop.Game/ChaseCameraState.cs`) has no equivalent of that branch. In Crime War,
  while a form change is running (`info+0xC0`, the port's `MechBody.Lock`), retail cuts to a
  random clear preset 9..16. A non-zero lock word at `+0xA0` would select preset 17, but what
  writes that word is not traced.
- **N2 — spawn eye y taken before the +0x200 lift.** Retail places the spawn eye at the
  `gGetGroundHeight` y (`gResetActorAndPlaceView.c:250`), before the `+0x200` lift added later
  in `gInitPlayerUnit` (`gInitPlayerUnit.c:216`; `gResetActorAndPlaceView` is called at
  `gInitPlayerUnit.c:192`). `PlaceAtSpawn` receives `body.Y` with the lift already applied,
  which also seeds `FollowHeight`. First-frame only: the first `StepTransform` overwrites the eye.

Related citation debt: the C citation `gPlaceCameraFromPreset.c:79-81` refers to the unported
preset-placement path. The `PlaceAtSpawn` doc comment carried it at review time
(`ChaseCameraState.cs:293`); the PR #90 round-3 fix removed it there because `PlaceAtSpawn`
looks up `ViewPresetTable` directly and never claimed that path. The `StepTransform` doc
comment still carries it (`src/FutureCop.Game/ChaseCameraState.cs:321`).

## Evidence

- `gUpdateChaseCamera.c:263-268` (`info->lock != 0` → `info->selected = 17`; mode branch →
  `info->selected = gFindClearCameraPreset(object)`), `:297`
  (`gPlaceCameraFromPreset(object, selected, &local.out, 1)` under `if (selected > 0)`).
- `gFindClearCameraPreset.c` (`func_80056870`): returns a free preset slot 9..16, starting at a
  random slot (`func_80019668() & 7) + 9`, up to 8 tries, wrapping 16 -> 9; confirmed in its
  `@par Confirmed` / `@par Environment path` blocks.
- `gPlaceCameraFromPreset.c:79-82`: passes `object->info->unkA8` and `object->info->unkBC` as
  `gComputeCameraEye`'s offset and `arg8` height bias.
- `gResetActorAndPlaceView.c:250` (`arg1->position.y = gGetGroundHeight(&arg1->position, 0, 0, 0)`)
  vs `gInitPlayerUnit.c:216` (`obj->pos.y = gQuerySurfaceHeight(&obj->pos, ground) + 0x200`).
- Reviewer measurement (PR #90 round 3): both gaps are first-frame state only — a render before
  the first camera step (and P2's spawn ground anchor via `AttachSecondPlayer` →
  `UpdateCameraGroundAnchors`) — and the first `StepTransform` overwrites the eye. On the
  PA/HK.MIS hover spawn the height-bias term alone moves the eye by about 9.7k units
  (>9,000 asserted in `RecordDrivenDrawnViewTests.SplitHoverMorphAndHoverSpawnPassProgressHeightBiasForBothPlayers`
  Part B); the N2 y term is smaller and unmeasured.

## Acceptance

- N1: trace what writes the `+0xA0` lock word first, then port the `selected > 0` branch of
  `gUpdateChaseCamera.c:263-299` (`gFindClearCameraPreset` random clear preset 9..16 while
  `MechBody.Lock != 0` in a non-zero mode; preset 17 on a non-zero `+0xA0` word) into
  `ChaseCameraState.StepTransform`, and reword the `gPlaceCameraFromPreset.c:79-81` citation at
  `src/FutureCop.Game/ChaseCameraState.cs:321` once the path exists. Pin with a regression test
  and mutation proof.
- N2: place the spawn eye at the pre-lift ground height (`gResetActorAndPlaceView.c:250`) —
  pass the pre-lift y to `PlaceAtSpawn` or apply the lift after placement — so the spawn eye and
  the seeded `FollowHeight` match retail's first frame. Pin with a regression test and mutation
  proof.

## Status (2026-12-21, base 3dad75647daeb849e383539e0fefc3ee8c6e67f4, task/1224-316)

Landed N1 and N2 on the production `ChaseCameraState`/`LevelScene` path:

- **`+0xA0` lock word trace (`asm/us/main.s`):** Exhaustive audit of every store to `0x9E..0xA1`
  in `SLUS_007.39` (`asm/us/main.s`) proves there are only two writers to the player control block's
  `+0xA0` (`info->lock`, `u16`):
  - `gResetActorAndPlaceView` (`gResetActorAndPlaceView.c:239`, `asm/us/main.s:83465`, `sh $zero, 0xA0($s2)`): clears `info->lock = 0` at spawn.
  - `gUpdateResupplyEntity` (`gUpdateResupplyEntity.c:175,187`, `asm/us/main.s:38685,38721`, `sh $v1, 0xA0($v0)` / `sh $zero, 0xA0($v0)`): sets `*(u16 *)(obj->unkAC + 0xA0) = 1` on the first state-5 payout tick (`unkCC == 0x190`) of a type-32 resupply pad for a class-1 player (`obj->unk16 == 1`), and clears it back to `0` when `(s16)unkCC <= 0` (`stateBD = 3`).
- **N1 (`ChaseCameraState.cs`, `LevelScene.cs`):**
  - Ported `gUpdateChaseCamera.c:263-271,296-299`, `gFindClearCameraPreset.c:54-79` (`func_80056870`),
    and `gPlaceCameraFromPreset.c:72-86` (`func_8005678C`) into `ChaseCameraState.StepTransform`:
    `info->lock != 0` selects preset `17`; otherwise `info->mode != 0 && gGameSession->mode != 1`
    selects a clear random preset `9..16` (or `-1` if all 8 tries are blocked) once per morph via
    the level's primary PRNG stream (`func_80019668`), testing sight lines from `aimPoint`
    (`object +0x5C`); otherwise clears `SelectedPreset` (`+0x311`) to `0`. When `SelectedPreset > 0`,
    `PlaceCameraFromPreset` computes the eye from `aimPoint`, `heading`, `D_8009AD08[selected]`,
    `Zoom` (`+0xA8`), and `heightBias` (`+0xBC`), applies rotation + position, and returns early
    (`goto done`, skipping zoom shift, shake jitter, and shake decay).
  - Wired `LevelScene.RunEntityWorldTick` for both P1 and P2: passes `body.Lock`, `_sessionMode`
    (`gGameSession->mode`), and `ResupplyPresetLock(slot)` (true while any live `ResupplyActorEntity`
    has `State == 5`, `0 < Countdown < LatchedCountdown`, and `Target` matching that class-1 player),
    hoists `secondAimPoint` to match `gUpdatePlayerEntity.c:286`, and guards `DecayShake` on
    `SelectedPreset <= 0`.
  - Reworded the `StepTransform` XML doc comment (`ChaseCameraState.cs`) so the
    `gPlaceCameraFromPreset.c:72-86` citation accurately reflects the ported path.
- **N2 (`LevelScene.cs`):**
  - `EnableMechMovement` and `EnableSecondPlayer` now pass the pre-lift ground height
    `LevelGround.Height(Map, body.X, 0, body.Z, out _)` (`gResetActorAndPlaceView.c:249-250`,
    all 28 shipped player spawn records carry `arg0->position.y == 0`) to `PlaceAtSpawn` instead of
    the post-`+0x200` `body.Y` (`gInitPlayerUnit.c:216`).
  - Shipped spawn census (all 14 CW+PA missions, 28 player spawns): 26 of 28 spawns shift by `-0x200`
    (`|dEye| = 527.3..528.2`); `CW/M3A.MIS` slots 0/1 spawn on an elevated bridge (`qh = 5632`,
    `body.Y = 6144`) above lower ground (`gh0 = -21483` / `-21218`), shifting the spawn eye by
    `28489.6` / `28215.7` world units and seeding `FollowHeight` (`+0xD4`) at `-21483` / `-21218`.
  - Because `gSpringFollowHeight`'s cubic deadzone (`|step| < 256`) holds `FollowHeight` at the
    pre-lift seed across flat-ground frames (and alters the ramp spring trajectory on frame 120),
    N2 moved the chase (`orbit=false`) digests in `LevelSceneRasterGoldenTests`,
    `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`, and 3 chase methods of
    `PeriodicParticleEmitterTests`. Every `orbit=true`, pre-310, and intermediate-310 boom digest
    is unchanged, and setting test-only `LevelScene.UseLiftedSpawnEyeForTests = true` reproduces
    every pre-316 digest byte-for-byte.
- **Moved chase digests (all attributed via `UseLiftedSpawnEyeForTests`):**
  - `CONFT` frame 0 default / noTex: `34E5092D...` -> `70826077B1D0AE4C540E505E70C2A4049545A38FCD0248FC53B926CAEB73515F`
  - `CONFT` frame 0 noBlend: `829E16E3...` -> `56A4180AE4627CBD2657EE2A7F91B803E19A081CC49B388234E7573DC359DBFE`
  - `CONFT` frame 0 noProps blendOn / blendOff: `9E960483...` -> `1BCE82FB4455824A53A64165267D66A79324351AE79574AE509FB27E3C0A0831`; `D5000898...` -> `98B9AD3514C30F1501C5C37E68FC9771B02BD917966023C34E38F5B5047B2D08`
  - `CONFT` frame 30 solo (`SplitScreenViewTests`): RGB `FE268D25...` -> `571236C3A000F490A3A104C23C7E1B200DF8F79F43AB3469802226E3AA9A7A1D`, BGRX `1D65B9A6...` -> `C336A3CC05AD93DE6C85841459E1E267D85E3D2A210C17DDA5381BB137AB59CD`, counts `(307,172,7)` -> `(292,171,7)`
  - `CONFT` frame 120 default: `6A0C0FA0...` -> `389407E7EA6400D2767177D509F9F92410C36E23089710889567C88EB4AC42FC` (level 4: `0C670876...` -> `BBFC5F9577F5857C91B9DCC29382B952C92BD011F85AB0025B44E571F8A7D7A4`; with crosses: `1D01376D...` -> `045ADCE43415D1DC0DAB16CFC5E624067DB5B9E5B217A4854E804DC3E2E15F41`, 101 -> 23 px)
  - `CONFT` frame 120 noTex / noBlend / noProps / pre-180 point tiles: `77AF9BA1...` -> `9F4FE9CEA42BA7862E585EDDD54D94FCE8FF1B8A49806BD01B50FECE812F45B0`; `0C0CDEE6...` -> `024D0B8DD6BC857CF779EF3DD96DED28AC214B2BBB64C10CABEDD802F75662DE`; `D3B7E93A...` -> `784116A76DE05856F286ADBA9EC32970EEA15B8DDC77F27137E29F6967E2CDEC`; `86B29361...` -> `8688506E4428AEB9BEAA573743337383D3ABE99128BA5EF4A8F5F07073A710DF`; `200B2A3D...` -> `56135B39AE97F1D007EA7F17B430D804A28FA93F1E28D0D7EDD13A62FB047C45`; `BF806735...` -> `9E8A0CBBAD29D15C503489A992F0DC86C5C3AB33E5B5A12C802FEEE272E2A741`; pre-180 tiles: `234ABC24...` -> `A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0`, `CD8D5AB2...` -> `708E777CDDD43C8062E18650BAFAA074AC7D780FD93E324912B43C18B79076A6`, `A55DEC08...` -> `75E133A296F507963DBB92B074957F22819B45AFB0BA94204374D34345F46429`, `A3573727...` -> `0F2596E4F3F0441C557190FCB5983E53D77FEB2DFC7D5B8199AEDBD44EA809BB`, `0D82F1CC...` -> `DD95ECF11D3604D4ED2869C8CABAA8B1FF94DFFBD725345FB66697508A5E2EB2`, `2EBEACDD...` -> `929E249736CACF449D366B2F3BA6B4489F3E8FEF098522D30C21536D102906D0`, `A0358DF6...` -> `FACBC6FFB570A8F5FA32852519824C26905646048503980AFA768D7D1CDBF511` (65 -> 64 tiles, 62 -> 61 distinct keys, 53 -> 54 px)
  - `OVMP` frame 0 default / noTex / noBlend: `335506CA...` -> `82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08`; `F7F06CA2...` -> `6E8A1A819E363D7A4FD41FDDE080D01B1B075D51F2D844FDCD69D2D219686BA6`
  - `OVMP` frame 120 default / level 4 / with crosses / noTex / noBlend / unseeded / PeriodicParticlesDisabled: `4BF5A3EB...` -> `B279330ED80B394C6D8177978B15D577D89B3E1B47755087F855B9EB30AAC6BD`; `325135A8...` -> `1C286E09D258704D656B30ACA64BDFEF1A7DF193926DA6A50A263DD3578B395F`; `0CB5289B...` -> `BC598F02E4057BC23725C77B2E11DFD105CCD83CC22B01A20C6C00EA2B52A0F9` (196 px unchanged); `1C9A9E3F...` -> `DB5F05FB0F8357624119183E276340A4617506686F50312B55D5DB6487D2E837`; `1DFB9D81...` -> `3C3A4D6B1D9CAFD9C501DA1E79E6DD9C7E007CDCFE9E1123DFE6E36784F926F3`; `8C409620...` -> `829490BD7CACD691F256154F52EF32DDF50C70205811CE0EDB3B8B24DA6BDF17` (2121 -> 2153 px); `42FF5C2B...` -> `CEBD7E119BC3941851F69AF24D49880A67CB41736934D9BFA57BBDA140A52DF8`
- **Tests (filtered, retail env):**
  - `RecordDrivenDrawnViewTests`: Failed 0, Passed 8, Skipped 0, rc 0
  - `ChaseCamera*`: Failed 0, Passed 25, Skipped 0, rc 0
  - `LevelSceneRasterGoldenTests`: Failed 0, Passed 49, Skipped 0, rc 0
  - `SplitScreenViewTests`: Failed 0, Passed 20, Skipped 0, rc 0
  - `SecondPlayerWeaponTests`: Failed 0, Passed 7, Skipped 0, rc 0
  - `PeriodicParticleEmitterTests` (re-pinned chase methods): Failed 0, Passed 5, Skipped 0, rc 0
- **Mutation proofs (`--no-incremental`):**
  - N1 (`ChaseCameraState.cs`, disabling `if (_selectedPreset > 0)`): `RecordDrivenDrawnViewTests` Failed 2, Passed 6, Skipped 0, rc 1; restored byte-identically (`sha256`: `5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba` == `5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba`).
  - N2 (`LevelScene.cs`, passing `body.Y` instead of `LevelGround.Height(Map, body.X, 0, body.Z, out _)`): `RecordDrivenDrawnViewTests` Failed 2, Passed 6, Skipped 0, rc 1; restored byte-identically (`sha256`: `37ddb97f143c18c8b72b0e47394dc19ce4eeee2ad6c8081fb18f4f6dc225eb4f` == `37ddb97f143c18c8b72b0e47394dc19ce4eeee2ad6c8081fb18f4f6dc225eb4f`).

## Open

- Scripted `gFocusPositions` (`D_8009F9A0`) suppression of `info->selected` (`gUpdateChaseCamera.c:272-286`) is not wired into `ChaseCameraState.StepTransform` because no type-80 handler sets `CameraOverrideFocus` on shipped missions yet.
- The exact CONFT spawn and driven sight-line results have not been replayed through the original
  `gTestCameraSightLine` with retail map-ray data; the available C sight-line harness uses recorded
  raycast stand-ins. The live .NET assertions exercise the shipped map but are not a retail replay.
  Kai's visual/device checks on hardware remain open, as do the full retail Assets and Gpu suites,
  which are lead-owned at the integrated head.

## Status (2026-12-21, base 293bd3d, task/1224-pins3)

- The post-316 test assumption that P2's initial CONFT sight line is blocked no longer holds in the
  port: after five live frames both camera word triples are `(1,1,0)` and P2's selected preset is
  zero. Temporarily restoring the pre-316 P2 body-position argument in `LevelScene` made the same
  P2 spawn timer 49, confirming that the changed `+0x5C` input, not the selected-preset branch,
  accounts for this fixture change. The C transforms the player's vertex into `+0x5C` before the
  camera call (`gUpdatePlayerEntity.c:281-292`) and uses that vector in the sight-line test
  (`gUpdateChaseCamera.c:251-252,365-374,426-428`). This establishes the changed data path, not
  an independent retail execution of this particular map ray.
- Re-derived `HudLiveFeedTests.CameraWordsOfCommand061RestartTheAddressedPlayersBlockedViewCount`:
  it first asserts the clear spawn words, then drives P2 using the normal live split input until the
  production map probe accumulates a nonzero timer with current/next 1/1. Opcode 0x61 is delivered
  through the live queue and must leave timer equal to that frame's ticks, while P1 remains clear
  (`gDispatchQueuedPlayerCommands.c:89-95`, `gUpdatePlayerEntity.c:212-213,281-292`,
  `gUpdateChaseCamera.c:365-383`). Its longer drive means P1's `+0xAE` has already expired; the
  test asserts its unchanged expired value as governed by `gUpdateChaseCamera.c:339-351`.
  No production behavior changed and no digest moved.
- Retail filtered tests (Failed/Passed/Skipped, rc): `HudLiveFeedTests` 0/11/0, 0;
  `RecordDrivenDrawnViewTests` 0/8/0, 0; `LevelSceneRasterGoldenTests` 0/49/0, 0;
  `SplitScreenViewTests` 0/20/0, 0; `PeriodicParticleEmitterTests` 0/71/0, 0;
  `RocketSlotHitTests` 0/19/0, 0; `SecondPlayerWeaponTests` 0/8/0, 0.
- Mutation witness: remove only the `ArmCommandWords` blocked-timer reset and rebuild
  `--no-incremental`: the repaired test fails 1/0/0, rc 1 (expected timer 9, actual 19). Restore
  `ChaseCameraState.cs` byte-for-byte (SHA-256 before and after:
  `5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba` ==
  `5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba`), rebuild
  `--no-incremental`, and the test passes 0/1/0, rc 0.
- C/QEMU source harnesses, C-only cases: `leaf_fewmore_b` 218 checks rc 0 (including 16 for
  `gDispatchQueuedPlayerCommands`), `leaf_hw_free_a` 374 checks rc 0 (including 25 for
  `gTestCameraSightLine`, with mocked map-ray results), and `leaf_hud_r4` 1662 checks rc 0
  (including 59 for `gPlaceCameraFromPreset` and 427 for `gFindClearCameraPreset`). These do not
  transfer the live CONFT geometry scenario to the original.

## Status (2026-12-21, base 45ac0ed63287a8c0e3ac549b999469b4c07c3a1c, task/1225-316)

Comment-only fix of the two stale `+0xA0` doc comments in
`src/FutureCop.Game/ResupplyActorEntity.cs` (class `<remarks>` para, now :88-92; `Tick` payout
comment, now :520-527). Reader chain verified at this base:

- Writers (C): `gUpdateResupplyEntity.c:174` (`*(u16 *)(obj->unkAC + 0xA0) = 1` on the first
  state-5 payout tick for a class-1 owner) and `:187` (cleared to `0` when the countdown reaches
  `<= 0`); spawn clear at `gResetActorAndPlaceView.c:239` (`entity->fieldA0 = 0`).
- Reader (C): `gUpdateChaseCamera.c:263-264` — `if (info->lock != 0) { info->selected = 17; }`,
  where `info->lock` is the u16 at `+0xA0` of the control block (`struct Info569EC`).
- Reader (port): `LevelScene.ResupplyPresetLock` (`src/FutureCop.View/LevelScene.cs:4078`),
  passed at `:4030`/`:4048` into `ChaseCameraState.StepTransform`
  (`src/FutureCop.Game/ChaseCameraState.cs:354,364`), which derives the word from the live pad
  state instead of storing it.

Corrected comment text cites `gUpdateChaseCamera.c:263-264` and
`LevelScene.ResupplyPresetLock` (`src/FutureCop.View/LevelScene.cs:4078`) in both places; the
"never read anywhere in the decompilation" / "no reader of the decompilation touches" claims are
removed. No code, behaviour, or digest change; no mutation proof applicable (comment-only).

Gates and checks:

- `python3 scripts/check_comment_only.py /home/kai-luni/git/fc-1225-316 45ac0ed63287a8c0e3ac549b999469b4c07c3a1c`
  run from `/home/kai-luni/git/future-cop-lapd-ps1`: **unavailable**, rc 2 —
  `can't open file '/home/kai-luni/git/future-cop-lapd-ps1/scripts/check_comment_only.py'`
  (no `scripts/` directory there; no copy anywhere under `/home/kai-luni/git`).
- `python3 scripts/verify_matching_subset.py` from the same repo: **unavailable**, rc 2, same
  missing path.
- Manual comment-only check (every changed `git diff` line begins with `//`): pass, rc 0.
- `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`
  (retail env): 0 errors, rc 0.
- Filtered `dotnet test --no-build -m:1 --filter "FullyQualifiedName~CsacUnitSpawnerTests"`:
  Failed 0, Passed 18, Skipped 0, rc 0.
