Status: OPEN — delivered in package 1224 (pkg/1224; task/1224-258b); the Open items below stay open.

## Problem

Todo 237 (delivered by edde8e5 / e60f184, closed with this residual moved here) wired the player owner
into the form-change, weapon-fire and empty/low-ammo cues, so a split frame pans player 1's cues hard
left (pan 0). The player-2 side of those cues (pan `0x7F`) was unreachable in the port, and several
retail cue sites that pass a player entity to `gPlayNonpositionalSoundEffect` (func_80046C84) are still
unported. This todo carries both gaps. The player-2 form-change cue `0x15` and the player-2 weapon
cues are delivered below; the unported cue sites of Task 2 stay open. The cross-kind ordering
question is settled in Round 4 of `## Status` (reachable, fixed in MenuFlow.cs).

## Evidence

- Retail pan rule: `gComputeSpatialSoundAttenuation.c:69-87` — for the origin mix (`x == 0 && z == 0`)
  with `gSoundSpatialMode == 2`, the stereo flag set and a non-null owner, the owner's `+0xC1` mode byte
  selects pan 0 (mode 0), 127 = `0x7F` (mode 1) or 64 (default); without the split/stereo condition the
  pan stays 64. Player 2 is `D_8009FA58[1]` with `+0xC1 == 1`.
- Retail emits the form cue once per player entity: `func_800588D4` (gUpdatePlayerEntity.c:260-265) runs
  for every entry of `D_8009FA40`/`D_8009FA58` in list order and calls
  `gPlayNonpositionalSoundEffect(0x15, object)` with the transforming object, then
  `gWeaponSlotInput` (:288) and `gUpdateChaseCamera` (:292) for the same entity.
- `LevelScene.FormChanged` is set from player 1's `MechPlayer.Update` out word
  (`src/FutureCop.View/LevelScene.cs:3507-3510`). Player 2's update previously discarded its out word;
  the latch `SecondFormChanged` (`LevelScene.cs:3916`, cleared at `:3542`, set at `:3751-3753`)
  carries it.
- `MenuFlow` emits the form-change cue `0x15` for player 1 at `tools/FcMainMenu/MenuFlow.cs:1248-1252`
  (gUpdatePlayerEntity.c:264) and player 2 at `:1258-1263`.
- The `LevelWeapons` fire / empty / low-ammo events carry the owner through `OwnerOfBody` ->
  `PlayerEntityOf` (`src/FutureCop.View/LevelWeapons.cs:426,433,455`,
  `src/FutureCop.View/LevelScene.cs:559-572,3367-3370`). At the base `4e83650` the weapon
  update path still stepped player 1 only (`_weapons?.Advance(_walker, _parts, padWord, frameDelta)`)
  and decoded only the special phase for player 2
  (`_secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord)`), so no player-2 fire or ammo cue could be
  produced. Round 3 of `## Implementation` closes that gap with the second player's own weapon state
  block.
- Unported player-entity cue sites (todo 237's site table, `gPlayNonpositionalSoundEffect.c:28-35`):
  the current tree has no matching screen implementation; see the re-run searches and the single
  comment-only symbol hit in `## Open`.
  - `gDrawOptionsSubPanel` (func_800260B8), 11 sites: `:201`,`:207` `0x3F`; `:214`,`:221`,`:226`,
    `:236`,`:246` `0x3E`; `:282`,`:287`,`:291`,`:296` `0x3F`, each owner `gPlayerEntities[slot]`.
  - `gUpdateMapScreenView` (func_800267C8) `:224` `0x3E`, owner `gPlayerEntities[slot]`.
  - `gRunSessionFrame` (func_80027510) `:197`,`:199`,`:334` `0x3E`, owner the session `struct Game *`
    of the toggled player (`endbase[index]`).
  - `gRunSoloSessionFrame` (func_800271A4) `:140`,`:219` `0x3E`, owner `gPlayerEntities`; the solo frame
    sets spatial mode 1, so the owner does not change the pan there.
  - `gApplyAnimationSoundEvent` (func_80047088) `:73`,`:78` stream cues `track | 0x38` and
    `stream->track + 0x32`, `:90` `0x3D`, each with `object` as the owner.
- The animation event path is raised but never bound: `src/FutureCop.Game/Mech/MechWalker.cs:797` (`e & 0x3F` per animation
  event of gTickOnFootPhysics.c:886-892) and `:804-808` (`0x27` of `:903`) invoke
  `MechWorld.SoundEvent`, declared at `src/FutureCop.Game/Mech/MechWorld.cs:108-109` as "recorded, not
  executed"; no assignment to `SoundEvent` exists anywhere in `src/` or `tools/`, and its
  `Action<int>` shape has no slot for the entity retail passes as arg1.
- Delivered player-1 side proven at base 56b6209: `WeaponOwnerCueSplitPanTests` (6 `[RetailFact]`)
  passed 6 / failed 0 / skipped 0 in a filtered retail run. Its current doc comment
  (`tests/FutureCop.Assets.Tests/WeaponOwnerCueSplitPanTests.cs:24-26`) correctly says P2 form change
  is ported but still incorrectly says P2 fire and aim are unported; `SecondPlayerWeaponTests`
  covers those delivered paths. No test source was changed in this verification.

## Task

1. When player 2's weapon firing and aim are ported, emit the fire, empty-ammo (`0x0D`) and low-ammo
   (`0x0E`) cues with player 2's owner through the existing `WeaponSoundEvent` / `PlayWeaponSound`
   path, and emit player 2's form-change cue `0x15` with player 2's owner (keep the call order of
   func_800588D4 / func_8006BA50 / func_8006ACB0). A split frame must then pan them `0x7F`.
2. When the options sub-panel, map screen or split-frame session pause cues are ported, pass their
   player entity as the owner from the start; when the animation stream cues are ported, bind
   `MechWorld.SoundEvent` to the owner-carrying play path.
3. Leave every owner-0 site on `PlayEffect` (centre pan `0x40`).

## Acceptance

- A CONFT split-frame test records player 2's form-change cue `0x15`, a weapon fire cue and the
  empty-ammo cue `0x0D` with pan `0x7F` through `SoundMixer`'s play log, driven through the production
  host path; player 1's cues keep pan 0 and `WeaponOwnerCueSplitPanTests` stays unchanged and green.
- Owner-0 cues (e.g. `PlaySessionSfx`) still record pan `0x40`.
- Each new owner hand-over has a targeted mutation (drop the owner) that turns its test red; restore,
  rebuild, and report the full retail Assets suite with 0 failed and 0 skipped.
- Each newly ported cue site of Task 2 carries its player entity owner from the start, with a test
  that records the owner-carrying play.

## Status
Delivered in pkg 1223 (task/1223-258); the residual criteria in Open remain open.

### Status (2026-12-20, base 1c14c1a107cd637e7aaf60565e2a53066f7f2664, task/1223-258)

- **Task 1 re-verified delivered at this head** (b131b4a second-player weapon block, b135a05 P2
  form-change cue; both ancestors of 1c14c1a): `SecondPlayerFormChangeCueTests` 4/0/0,
  `SecondPlayerWeaponTests` 7/0/0, `WeaponOwnerCueSplitPanTests` 6/0/0 (byte-unchanged),
  `OwnerCueSplitPanTests` 12/0/0, `FormWeaponCueOrderTests` 3/0/0, `GaugeEdgeCueTests` 5/0/0,
  `LevelFormWiringTests` 6/0/0, all exit 0. The new
  `AnimationStreamCueOwnerTests.SplitSessionRecordsSecondPlayerFormFireAndEmptyCuesAtHardRight`
  re-pins that acceptance consolidated in one competitive CONFT split session through the production
  host path: P2's fire cue, empty-ammo 0x0D and form-change 0x15 at pan 0x7F with
  `SecondPlayerUnit` as owner, P1's fire cue at pan 0, and owner-0 `PlaySessionSfx(63)` at 0x40.
- **Task 2 animation-stream site bound.** `MechWalker.cs:797,807` now raise
  `MechWorld.ApplyAnimationSoundEvent(self, ev)` (`MechWorld.cs:186`), carrying the emitting body the
  way retail passes `self` as arg1 (gTickOnFootPhysics.c:886-892,901-903). The method mirrors
  gApplyAnimationSoundEvent.c:61-97 line by line: the 0x20 request guard (:67), `track = ev & 7`
  (:69), the entity's own stream slot (`object->info->stream` = the body's `Port`, :68), and the
  D_800A1810 state modelled by `LoopingTracks` (`MechWorld.cs:144`, track) plus the new
  `StreamPlaying` (`MechWorld.cs:150`, playing), which `SetLoopingSound` (`MechWorld.cs:160`)
  maintains like func_800471C4 maintains the shared playing word. The one-shot cues (:73
  `track | 0x38`, :78 `stream->track + 0x32`, :90 `0x3D`) raise the existing `MechWorld.Sound` hook
  (`MechWorld.cs:136`) with the emitting body as owner, so the pre-existing level binding
  (`LevelScene.cs:3090`, `PlayPlayerOneShot(id, PlayerEntityOf(emitter))`) plays them through
  `PlayEffectForOwner` and the split origin mix pans them by the owner's +0xC1 byte
  (gComputeSpatialSoundAttenuation.c:69-87). No LevelScene code changed. `SoundEvent`
  (`MechWorld.cs:114`) keeps its `Action<int>` shape as the raw record: `MechWalkVectorTests.cs:327`
  and `tests/golden/mech-walk.vectors` pin the raw ids (that file is outside this task's allowed
  paths) and mech_harness.c:302 discards the object, so the record stays harness-parity exact
  (2332/0/0 green).
- **New tests** `tests/FutureCop.Assets.Tests/AnimationStreamCueOwnerTests.cs`, 5 `[RetailFact]`,
  all through the production host path (CONFT mission, real player model clip tables) into the
  level mixer's play log with the owner read back through `LevelScene.OnPlayerOneShot`:
  1. `SplitWalkFootstepCuePansByEachOwnerAndStartsEachStream` — both players walk; the walk clip's
     track-2 footstep event starts each stream loop (:85-88, `LoopingTracks[port] == 2`,
     `StreamPlaying[port]`) and re-triggers with cue 0x3A (:73), P1 at pan 0 / P2 at 0x7F with the
     matching owner entity per play.
  2. `WalkToIdleStopCuePansByEachOwner` — releasing the stick raises a track-7 request; :78 plays
     the stop cue 0x34 (2 + 0x32) once per player (P1 pan 0 first, P2 pan 0x7F), :80 clears
     `StreamPlaying`, the track word keeps 2.
  3. `TriangleTrackSixOneShotCuePansByItsOwner` — Triangle while walking requests track 6; :90 plays
     0x3D with the owner, and the frame's post-state shows `LoopingTracks == 6` with
     `StreamPlaying == false` (the :85/:90 signature, distinguishing it from a 5|0x38 re-trigger).
  4. `SoloWalkFootstepCueStaysCentred` — solo control: the same 0x3A cue with P1's owner records at
     pan 0x40 in spatial mode 1 (the pan needs the split/stereo condition, :69-87).
  5. The Task 1 consolidated recording above.
- **Mutation proofs** (each: forced `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q` exit 0, filter run unpiped with `rc=$?` captured, restore via
  `git checkout --`, sha256 pair confirmed, forced rebuild, green):
  - M1 owner dropped at the play path (`LevelScene.cs:3090` → `PlayPlayerOneShot(id, null)`):
    filter `FullyQualifiedName~AnimationStreamCueOwnerTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests|FullyQualifiedName~LevelFormWiringTests|FullyQualifiedName~OwnerCueSplitPanTests|FullyQualifiedName~SecondPlayerFormChangeCueTests`
    exit 1, **Failed 6 / Passed 21 / Skipped 0** (the four owner-pan tests of the new class plus
    `OwnerCueSplitPanTests`' two refused-transform pins of the same shared binding); sha256
    `LevelScene.cs` `cd28b012baf78c3df6fe9d4a26e422f42a977a5ee8e90b3ba0dfbfaf7f06ccee` before and
    after; rebuilt, green 27/0/0 exit 0.
  - M2a owner dropped at the :73 raise (`Sound?.Invoke(null!, track | 0x38)`): filter
    `FullyQualifiedName~AnimationStreamCueOwnerTests` exit 1, **Failed 2 / Passed 3 / Skipped 0**
    (SplitWalk + SoloWalk, the two 0x3A pins; the :78/:90/Task-1 tests stay green).
  - M2b owner dropped at the :78 raise: exit 1, **Failed 1 / Passed 4 / Skipped 0**
    (WalkToIdleStopCuePansByEachOwner only).
  - M2c owner dropped at the :90 raise: exit 1, **Failed 1 / Passed 4 / Skipped 0**
    (TriangleTrackSixOneShotCuePansByItsOwner only).
  - M2a/b/c sha256 `MechWorld.cs`
    `cbc2668589d2af55bfe92c1a127162b37bf0b01215f0b462188b2ae20a0d2306` before and after each.
  - M3 feature off (`MechWalker.cs:797,807` back to `world.SoundEvent?.Invoke(...)`): filter
    `FullyQualifiedName~AnimationStreamCueOwnerTests|FullyQualifiedName~MechWalkVectorTests`
    exit 1, **Failed 4 / Passed 2333 / Skipped 0** — the four animation-cue tests red, the Task-1
    test green (weapon path), and all 2332 vector tests green (the raw record path is preserved);
    sha256 `MechWalker.cs`
    `04e6ff02b6129eb9892cf9c2e3ae36ecd9ac0e0a0cfcd2db7da3b0c2a0298b5b` before and after; final
    forced rebuild exit 0 and green 2337/0/0 exit 0.
- **Filtered runs at the delivery head** (retail exports, `--no-build -m:1`, each exit 0):
  `AnimationStreamCueOwnerTests` 5/0/0, `WeaponOwnerCueSplitPanTests` 6/0/0, `MenuFlowTests`
  76/0/0, `LevelSceneRasterGoldenTests` 43/0/0 (the earlier 39 predates this head; digests
  unchanged, `tests/golden` untouched), `SkyCaptainRearmHkTests` 1/0/0,
  `SecondPlayerFormChangeCueTests` 4/0/0, `SecondPlayerWeaponTests` 7/0/0, `OwnerCueSplitPanTests`
  12/0/0, `FormWeaponCueOrderTests` 3/0/0, `GaugeEdgeCueTests` 5/0/0, `LevelFormWiringTests` 6/0/0,
  `MechWalkVectorTests` 2332/0/0, `MechHoverFormPlatformTests` 17/0/0, `MechLoopingSoundParityTests`
  5/0/0, `ClampToWorldBoundsParityTests` 3/0/0, `EnemyFireSceneTests` 4/0/0, `PlayerFormTests`
  5/0/0, `WeaponAnimTests` 12/0/0, `MechInputVectorTests` 38/0/0, `WeaponPickupTests` 30/0/0,
  `DomeEffectLoadoutTests` 10/0/0, `PeriodicParticleEmitterTests` 71/0/0, `WeaponRecoilTests` 3/0/0,
  `EntityScriptScoringTests` 1/0/0 (Failed/Passed/Skipped).
- **Not run here**: the full `FutureCop.Assets.Tests` suite, `FutureCop.Gpu.Tests`, device
  rendering, and Kai's audible stereo playtest. This block supersedes the historical Evidence line
  "The animation event path is raised but never bound" and the pre-2026-12-20 Open bullet on
  `MechWorld.SoundEvent`; those blocks are left untouched below.

Round 4 (base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`, branch `task/1222-258`): the Task 1
cross-kind cue-order divergence is settled as **reachable and fixed**. The form-transition mask of
func_80055988 (`padWord &= 0x54C0000`, `src/FutureCop.Game/Mech/MechPlayer.cs`) keeps the Square
(`0x04000000`), Cross (`0x00400000`) and Circle (`0x01000000`) fire bits while masking out only the
L1/R1 chord itself, so one frame can carry both a form cue and a weapon cue for the same entity.
`tools/FcMainMenu/MenuFlow.cs` now emits per entity in D_8009FA58 list order - P1 form cue, P1
weapon cues, P2 form cue, P2 weapon cues - matching retail func_800588D4 (:264 form cue before :290
gWeaponSlotInput, per entity). New `tests/FutureCop.Assets.Tests/FormWeaponCueOrderTests.cs` (3
`[RetailFact]`) drives the production host path and asserts the interleaved order in both the event
list and the mixer play log. Mutation proof (restore the old all-weapons-first order): red exit 1,
failed 3 / passed 0 / skipped 0; restored byte-identically (sha256 `e4f497d0…` before and after),
rebuilt, green exit 0, failed 0 / passed 3 / skipped 0. Filtered re-runs at the fixed head:
`SecondPlayerFormChangeCueTests` 4/0/0, `OwnerCueSplitPanTests` 12/0/0,
`WeaponOwnerCueSplitPanTests` 6/0/0, `FormWeaponCueOrderTests` 3/0/0, `SecondPlayerWeaponTests`
7/0/0, `LevelFormWiringTests` 6/0/0, all exit 0.

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`, branch `task/1220-258`.
P2 form, gauge-edge, fire and ammo owner cues remain delivered; Task 2's screen and animation
stream paths remain open. The P2 periodic emitter and port-only P1 recoil-observer residuals
remain settled as described in Open; legacy `AdvanceWalker` conversion remains separate.

- Build: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exit 0
  (27 warnings, 0 errors). All runs exported `PATH=/home/kai-luni/.dotnet:$PATH`,
  `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`, and
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`. Each class was run separately using
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<Class>"`:
  | Class | Exit | Failed | Passed | Skipped |
  | --- | ---: | ---: | ---: | ---: |
  | `WeaponOwnerCueSplitPanTests` | 0 | 0 | 6 | 0 |
  | `SecondPlayerFormChangeCueTests` | 0 | 0 | 4 | 0 |
  | `LevelFormWiringTests` | 0 | 0 | 6 | 0 |
  | `OwnerCueSplitPanTests` | 0 | 0 | 12 | 0 |
  | `GaugeEdgeCueTests` | 0 | 0 | 5 | 0 |
  | `SecondPlayerWeaponTests` | 0 | 0 | 7 | 0 |
  | `WeaponPickupTests` | 0 | 0 | 30 | 0 |
  | `DomeEffectLoadoutTests` | 0 | 0 | 10 | 0 |
  | `PeriodicParticleEmitterTests` | 0 | 0 | 71 | 0 |
  | `WeaponRecoilTests` | 0 | 0 | 3 | 0 |
  | `EntityScriptScoringTests` | 0 | 0 | 1 | 0 |
- Witness: Round 3 M1 at `src/FutureCop.View/LevelScene.cs:3684` replaced
  `SecondWeapons?.Advance(secondBody, secondParts, SecondProcessedPadWord, frameDelta);` with
  `if (secondBody.Frozen == 0) _secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord);`.
  The forced `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1 -v:q`
  succeeded (exit 0). The separately filtered `SecondPlayerWeaponTests` run exited 1: failed 5,
  passed 2, skipped 0. Failures were `SecondPlayerFireCueCarriesItsOwnOwnerAndPansHardRight`,
  `BothPlayersFireInOneSplitFrameAndEachCuePansByItsOwnOwner`,
  `SecondPlayerEmptyAmmoCuePansHardRightOfTheSplitMix`,
  `SecondPlayerLowAmmoCueAndFireCueBothCarryTheSecondPlayer`, and
  `SecondPlayerShotReachesTheRegionPassContact` (missing P2 cue/shot). After `git checkout --`
  the source SHA-256 before and after was
  `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`;
  a forced rebuild exited 0 and the same filter exited 0: failed 0, passed 7, skipped 0.
- Current port references: `LevelScene.cs:537-550,559-572,645-671,694-699,2277-2308`,
  `:3356-3366,3374-3379,3386-3389,3432-3438,3449-3473,3526-3535,3561-3563,3666-3685,3748-3784,3935,4053-4068,4448-4472`;
  `LevelWeapons.cs:23,136,287-293,303-336,421-434,454-455`;
  `tools/FcMainMenu/MenuFlow.cs:1241-1255,1256-1266`; `MechWorld.cs:108-109`;
  `MechWalker.cs:797,804-808`; `LevelSceneParticles.cs:62-87`.
- Full retail Assets suite on the integrated delivery head is lead-owned and was not run here;
  GPU/device rendering and the audible stereo playtest were not run. Earlier mutation proofs
  other than M1 remain historical and were not re-exercised in this check. The cross-kind ordering
  discrepancy noted here was settled in Round 4 above (reachable, fixed in MenuFlow.cs).

### Prior verification (base 57aec567)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (superseding the `736bd3c1f3f0ac1b48f9fce0d3e62c9c0f9ef6dc` check). Player-2 form-change (`0x15`), gauge-edge (`0x0E`), weapon-fire, and empty/low-ammo (`0x0D`/`0x0E`) owner cues remain delivered; Task 2 remains open because the options/map/session-pause screens and animation-stream execution (`MechWorld.SoundEvent`) are still unported. At `57aec567601781c6632155bc98def38c4e918e5c`, the P2 periodic-emitter residual remains settled by todo 277 and the port-only P2 `ArmRecoil` observer residual still has no consumer; legacy `AdvanceWalker` conversion remains a separate follow-up.

- Filtered runs in `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, `--no-build -m:1 --filter "FullyQualifiedName~<Class>"`):
  - `WeaponOwnerCueSplitPanTests`: exit 0, `Failed: 0, Passed: 6, Skipped: 0`
  - `SecondPlayerFormChangeCueTests`: exit 0, `Failed: 0, Passed: 4, Skipped: 0`
  - `LevelFormWiringTests`: exit 0, `Failed: 0, Passed: 6, Skipped: 0`
  - `OwnerCueSplitPanTests`: exit 0, `Failed: 0, Passed: 12, Skipped: 0`
  - `GaugeEdgeCueTests`: exit 0, `Failed: 0, Passed: 5, Skipped: 0`
  - `SecondPlayerWeaponTests`: exit 0, `Failed: 0, Passed: 7, Skipped: 0`
  - `WeaponPickupTests`: exit 0, `Failed: 0, Passed: 30, Skipped: 0`
  - `DomeEffectLoadoutTests`: exit 0, `Failed: 0, Passed: 10, Skipped: 0`
  - `PeriodicParticleEmitterTests`: exit 0, `Failed: 0, Passed: 71, Skipped: 0`
  - `WeaponRecoilTests`: exit 0, `Failed: 0, Passed: 3, Skipped: 0`
  - `EntityScriptScoringTests`: exit 0, `Failed: 0, Passed: 1, Skipped: 0`
- Witness mutation (Round 3 M1 at `src/FutureCop.View/LevelScene.cs:3684`, suppressing `SecondWeapons?.Advance(secondBody, secondParts, SecondProcessedPadWord, frameDelta);` with `if (secondBody.Frozen == 0) _secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord);`, rebuilt with `--no-restore -m:1 --no-incremental`):
  - Red run (`FullyQualifiedName~SecondPlayerWeaponTests`): exit 1, `Failed: 5, Passed: 2, Skipped: 0` (tests 1–5 red, 6–7 green).
  - Red run (`FullyQualifiedName~SecondPlayerWeaponTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests|FullyQualifiedName~SecondPlayerFormChangeCueTests`): exit 1, `Failed: 5, Passed: 12, Skipped: 0`.
  - Restored `src/FutureCop.View/LevelScene.cs` byte-identically (`sha256sum`: `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` before and after), touched, rebuilt with `--no-restore -m:1 --no-incremental`: green rerun `SecondPlayerWeaponTests` exit 0 (`Failed: 0, Passed: 7, Skipped: 0`) and combined filter exit 0 (`Failed: 0, Passed: 17, Skipped: 0`).
- Re-pinned citations at `57aec567601781c6632155bc98def38c4e918e5c` (line numbers in `## Evidence` and `## Implementation` from earlier bases are stale where shifted):
  - `src/FutureCop.View/LevelScene.cs`: `SecondWeapons` `:537`, `CreateWeapons` `:559`, `ConfigureWeapons` `:645`, `AttachSecondPlayerWeapons` `:694`, `AttachSecondPlayerResupply` `:2277`, `PlayerEntityOf` `:3374`/`:3386`, `OnPlayerGauge` `:3432` (lambda `:3437`), `AdvanceWalker` `:3449`, `FormChanged` set/clear `:3529`/`:3534` & property `:3926`, `SecondFormChanged` clear `:3561`, P2 weapon step `:3684`, `StepSecondPlayer` `:3748` (`SecondFormChanged` set `:3772`), `SecondFormChanged` property `:3935`, `ArmRecoil` `:4053`, `SecondPlayerParts` `:4448`.
  - `src/FutureCop.View/LevelWeapons.cs`: `WeaponSoundEvent` `:23`, `DrainSoundEvents` `:287`, `EmptyAmmoSoundId` `:426`, `LowAmmoSoundId` `:433`, fire one-shot `:455`.
  - `tools/FcMainMenu/MenuFlow.cs`: P1/P2 weapon drains `:1243`/`:1253`, P1 `TransformSoundId` `:1260`, P2 `TransformSoundId` `:1266`.
  - `src/FutureCop.Game/Mech/MechWorld.cs:109`, `MechWalker.cs:797,807`.
- Unverified in this check: the full `FutureCop.Assets.Tests` suite (reported as 5251 in Round 3) and `FutureCop.Gpu.Tests` (reported as 144 in Round 3) were not run here, and no interactive playtest or audible stereo-pan verification was performed.

## Implementation

- `src/FutureCop.View/LevelScene.cs` — `StepSecondPlayer` (`:3748-3784`) keeps bit 0 of the out word of
  player 2's own `MechPlayer.Update` call (func_800588D4:259-265, the `gStepPlayerFormOnScratchpad` of
  80055988.c:196-268, previously discarded with `out _`) in the latch
  `SecondFormChanged` (`:3935`). The frame clears the latch on every frame that does not run
  player 2's update (`:3561`: the solo frame and a dead P2), like the P1 `FormChanged` latch of
  `:3526-3535`.
- `tools/FcMainMenu/MenuFlow.cs:1261-1266` — when `Level.SecondFormChanged` is set, the host emits
  `TransformSoundId` with `Level.SecondPlayerUnit` as the owner, mirroring the player-1 emission of
  `gPlayNonpositionalSoundEffect(0x15, object)` (gUpdatePlayerEntity.c:264) at `:1256-1260`. No other cue
  site changed; owner-0 sites keep `PlayEffect`.
- Tests: new `tests/FutureCop.Assets.Tests/SecondPlayerFormChangeCueTests.cs`, 4 `[RetailFact]`, CONFT
  split session driven through the production host path (`MenuFlow` -> `AdvanceSplitFrame` ->
  `StepSecondPlayer` -> `WeaponSoundTriggered` -> `LevelScene.PlayWeaponSound` -> `SoundMixer`):
  1. `SecondPlayerFormChangeCuePansHardRightOfTheSplitMix` — P2's L1+R1 alone: one `0x15`, pan `0x7F`,
     origin mix (0,0), full master volume, owner `SecondPlayerUnit`, `Level.FormChanged` false.
  2. `BothFormChangeCuesOfOneSplitFramePanByTheirOwnOwner` — both chords in one frame: two `0x15`
     plays, P1 pan 0 first and P2 pan `0x7F` second (list order of `D_8009FA58`), owners in the same
     order.
  3. `SecondFormChangeLatchStaysClearWhenNoSecondTransformHappens` — P1's chord only: no P2 cue, P1
     pan 0; solo frame: latch clear, spatial mode 1.
  4. `OwnerlessSessionCueStaysCentredAfterTheSecondPlayerCue` — `PlaySessionSfx(63)` in the split frame
     after a P2 transform still records pan `0x40`.
- Historical mutation proof (current sites `MenuFlow.cs:1266` and `LevelScene.cs:3772`), each site independently, filter
  `FullyQualifiedName~SecondPlayerFormChangeCueTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests|FullyQualifiedName~LevelFormWiringTests`:
  - owner dropped (`Level.SecondPlayerUnit` -> `null` at `MenuFlow.cs:1266`): tests 1 and 2 red
    (`Assert.Equal() Failure: Values differ` on the pan), 2 / 2 passed.
  - out word not latched (`SecondFormChanged = formChanged` -> `= false` at `LevelScene.cs:3772`):
    tests 1 and 2 red (`Assert.Single() Failure: The collection did not contain any matching items`
    and the pan mismatch), 2 / 2 passed.
  - both restored byte-identically (`sha256sum`: `LevelScene.cs` `ab3f17e1…`, `MenuFlow.cs`
    `bfbde84f…`), rebuilt, green 16 / 0 / 0.
- `WeaponOwnerCueSplitPanTests` is byte-unchanged and green (its 6 `[RetailFact]` ran in the filter
  above).

### Round 2 (base ca2aa8d): the reachable player-2 `0x0E` owner site and the P2-weapon decision

- `tests/FutureCop.Assets.Tests/OwnerCueSplitPanTests.cs` — new
  `SecondPlayerGaugeEdgeCuePansHardRightOfTheSplitMix` (`[ConftFact]`): one split frame
  (`LevelScene.AdvanceSplitFrame`) in which both players' health crosses the limit of their gauge
  (`func_8005A190` state 2 -> 1), so `PlayerUnit.Tick` republishes the gauge of both entities
  (`gUpdatePlayerEntity.c:294-296`), each falls over its edge and `gPlayGaugeEdgeSound`
  (`func_8005A154`, `gPlayGaugeEdgeSound.c:46`) forwards the record's `+0x13` byte with
  `gPlayerEntities[object->side]`. The test records two `0x0E` plays through `SoundMixer`: P1 pan 0
  first, P2 pan `0x7F` second (the entity order of `gRunEntityWorldTick:183`), both origin mix (0,0),
  full `D_8009F330` volume, owners `PlayerUnit` / `SecondPlayerUnit`. This is the reachable `0x0E`
  owner site; the weapon-slot `0x0E` stays with the P2 weapon path (below).
- Historical mutation (drop the owner) at `LevelScene.OnPlayerGauge`, current `LevelScene.cs:3432-3438`:
  `(sound, owner) => PlayPlayerOneShot(sound, owner)` -> `(sound, _) => PlayPlayerOneShot(sound)`,
  filter `FullyQualifiedName~OwnerCueSplitPanTests|FullyQualifiedName~GaugeEdgeCueTests`: RED exit 1,
  3 failed / 14 passed / 0 skipped — the new test (`Assert.Equal() Failure: Values differ,
  Expected: 0 Actual: 64`, i.e. the centre pan of the ownerless path) plus the two split tests of
  `GaugeEdgeCueTests`, whose recorded owners also leave with the dropped argument. Restored
  byte-identically (`sha256sum src/FutureCop.View/LevelScene.cs` =
  `a4fb1b5085bd7756849a70e3ea1ed48f4b4204d2619c8c521fc94fec75be8aff` before and after, `git diff`
  empty), rebuilt, green 17 / 0 / 0, exit 0.
- Doc comments corrected where they had gone stale: `WeaponOwnerCueSplitPanTests` no longer claims
  player 2 has no ported form change (it points at `SecondPlayerFormChangeCueTests` and keeps only
  the weapon gap), and `OwnerCueSplitPanTests` lists the gauge edge cue as the third owner-carrying
  site. No assertion of either class changed.
- The cue path needed no production change for a hypothetical second player: `OwnerOfBody`
  (`LevelWeapons.cs:426,433,455`) resolves a body to `D_8009FA58[port]`
  (`LevelScene.PlayerEntityOf(MechBody)`, `LevelScene.cs:3386-3389`) and `PlayWeaponSound`
  (`LevelScene.cs:3356-3366`) already carries that entity into `PlayEffectForOwner`. At that round the
  remaining gap was the missing P2 weapon feature, not the cue plumbing.

### Round 3 (base 4e83650): the second player's own weapon state block

- Retail keeps one weapon state block per player entity (`gWeaponSlotInput.c:60-64` reads
  `object->+0xAC`; `gWeaponSlotUpdate.c:145` reads the `+0x78` reload timers, the `+0x84`/`+0x8A`
  counters, the `+0x90` ids, the `+0x93` cycles and the `+0xC1` port of that block; `:190-195` runs
  `gWeaponFireDispatch` / `gBeamPartUpdate` against the same owner). The port now has the same:
  `LevelScene.SecondWeapons` (`src/FutureCop.View/LevelScene.cs:537-550`) is D_8009FA58[1]'s block, built by
  `CreateWeapons` (`:559-572`) and configured with that entity's own `PlayerAim` (`_secondPlayerAim`, `:1407`, `:694-699`) and its own
  `Slots`, `Shots`, `Beams`, `EffectSpawns`, `LastMuzzle` and `Recoil`.
- The slot array is the entity's own: `LevelWeapons.Slots` is injectable
  (`src/FutureCop.View/LevelWeapons.cs:136`, `internal LevelWeapons(..., WeaponSlots? slots = null)` at
  `:303-336`; the constructor no longer resets a block the caller handed in).
  `AttachSecondPlayerResupply` (`:2277-2308`) refills the block `SecondWeapons.Slots` fires from instead of a
  second copy of the same counters (gApplyPlayerResupply.c:188-199 writes that entity's own block), and
  the HUD ammo line of `tools/FcMainMenu/MenuFlow.cs:1359` reads the same counters. A rebind still
  builds the entity a fresh block and releases the old dome entries, as `DomeEffectLoadoutTests` pins.
- `ConfigureWeapons` (`:645-671`, shared by both blocks) wires the lock cycle, the lock point, the lock
  entity, the beam map/world/source word, the team byte and the Captain extra hit target.
  `AttachSecondPlayerWeapons` (`:694-699`) runs from `EnableFiring` and `EnableSecondPlayer`, so the wiring
  exists whichever order the host uses.
- Frame tail (`:3666-3685`): the second entity's func_800588D4 steps in retail order - the automatic lock
  acquisition of :276-278, the identity check of gSlewEntityAim.c:120-126, the slew of :287 from P2's
  own anchor and lock point, the target-lock validation of :288, then `SecondWeapons.Advance` (:290)
  with the word P2's own func_80055988 masked this frame (`SecondProcessedPadWord`, func_800588D4:258).
  A frame that does not step P2's update (the solo and legacy drivers) keeps decoding only the special
  phase for the pad gate, like before.
- Per-frame lifecycle of the second block mirrors P1's: `AdvanceKind15` / `UpdateDomeAmmo` (one dome
  block per owner, gInitEffectPools.c:47), `AdvanceShots` / `AdvanceBeams`, `AdvanceRecoil`,
  `AdvanceRibbonEmitters`; the region pass walks both shot lists (P1 first, the node order of the one
  list D_800A8F90) and every view draws both blocks' shots, beam geometry and effect spawns.
- `SecondPlayerParts` (`:4448-4472`) assembles P2's five instances with P2's own aim (heading, pitch and yaw
  offset of its gSlewEntityAim call) and its own arm recoil, and sets `WorldAlignedPose` so the muzzle
  transform does not compose the heading twice - the invariant `UpdateWalkerPose` keeps for player 1.
- `tools/FcMainMenu/MenuFlow.cs:1241-1255` drains the second block after player 1's, so a split frame
  reports its cues in D_8009FA58 list order.
- New `tests/FutureCop.Assets.Tests/SecondPlayerWeaponTests.cs`, 4 `[RetailFact]` + 3 `[ConftFact]`, on a
  real 2 Player Competitive session (gSelectPrecinctAssault2P -> Loadout2P -> CONFT) through
  `MenuFlow.Advance` -> `AdvanceSplitFrame` -> `WeaponSoundTriggered` -> `PlayWeaponSound` ->
  `SoundMixer`:
  1. `SecondPlayerFireCueCarriesItsOwnOwnerAndPansHardRight` - P2's Cross only: the fire cue with P2's
     owner at pan `0x7F`, one shot in `SecondWeapons.Shots`, none in `Weapons.Shots`.
  2. `BothPlayersFireInOneSplitFrameAndEachCuePansByItsOwnOwner` - both Cross: two fire cues, P1 pan 0
     first and P2 pan `0x7F` second, owners in that order, one shot per block.
  3. `SecondPlayerEmptyAmmoCuePansHardRightOfTheSplitMix` - spent P2 slot 1: `0x0D` with P2's owner at
     pan `0x7F`, no fire cue, no shot.
  4. `SecondPlayerLowAmmoCueAndFireCueBothCarryTheSecondPlayer` - counter 5: `0x0E` and the fire cue,
     both with P2's owner at pan `0x7F`, one shot.
  5. `SecondPlayerShotReachesTheRegionPassContact` - CONFT mission through `AdvanceSplitFrame`: P2's shot
     is an entry of its own block and the next frame's region pass (`DeliverShotContact`) consumes it
     against outpost id 61; the linked child part forwards its message 11 (8002DEA8.c:84-90), so one
     25-damage contact lands 50 on the outpost (500 -> 450).
  6. `SecondPlayerAimsThroughItsOwnLockBlock` - P2 parked on the Captain's lane facing it while player 1
     stands out of the cone: `SecondWeapons.LockedTarget()` resolves the Captain's centre and
     `Weapons.LockedTarget()` stays null.
  7. `SecondPlayerWeaponBlockIsWiredToTheSameLevelServices` - separate slot array with port 1, shared
     dome pool, map, entity world, beam source word, and `Pickups.Players[1].Slots` is the same block.
- Mutation proof, filter
  `FullyQualifiedName~SecondPlayerWeaponTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests|FullyQualifiedName~SecondPlayerFormChangeCueTests`:
  - M1 P2's `gWeaponSlotInput` suppressed (`SecondWeapons?.Advance(...)` -> special-phase decode only):
    5 failed / 12 passed / 0 skipped - tests 1-5 red, 6 and 7 green.
  - M2 P2's block advanced with player 1's body and parts (`Advance(_walker, _parts, ...)`): 5 failed /
    12 passed / 0 skipped (the same five: cue owners and muzzle follow the body).
  - M3 P2's shot list not walked by the region pass (`DeliverShotContacts(world, _secondWeapons)`
    dropped): 1 failed / 15 passed / 0 skipped (test 5).
  - M4 P2's block wired to player 1's aim (`ConfigureWeapons(second, _playerAim, ...)`), filter
    `FullyQualifiedName~SecondPlayerWeaponTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests`: 1
    failed / 12 passed / 0 skipped (test 6).
  - M5 `MenuFlow`'s second-block drain removed: 4 failed / 13 passed / 0 skipped (tests 1-4).
  - M6 the block makes its own slot array instead of the entity's, filter
    `FullyQualifiedName~SecondPlayerWeaponTests|FullyQualifiedName~WeaponPickupTests|FullyQualifiedName~DomeEffectLoadoutTests`:
    1 failed / 46 passed / 0 skipped (test 7).
  - Every mutation was restored byte-identically (`sha256sum`: `LevelScene.cs` `3e8acb36…`,
    `LevelWeapons.cs` `1cf7c1e8…`, `MenuFlow.cs` `5b8f93db…`), rebuilt without `--no-build` and green;
    M1 was repeated on the final tree (5 failed / 12 passed / 0 skipped). `WeaponOwnerCueSplitPanTests`
    (6) and `SecondPlayerFormChangeCueTests` (4) are byte-unchanged and green.
- Suites with the retail exports and `-m:1`: Assets `Failed: 0, Passed: 5251, Skipped: 0`, exit 0
  (baseline 5244 + these 7); Gpu `Failed: 0, Passed: 144, Skipped: 0`, exit 0.

### Status (2026-12-21, base 10b0fef, task/1224-258b)

Todo 258b (second worker attempt): the retail voice-pool reservation rule resolved from the C, the
owner-pan, priority-trim and D_800A1810 handle-release arms of func_80047088 landed, the shared
hover-loop part closed, and the affected fixtures reconciled to the verified rule.

Re-verified end to end on this tree by the delivering worker (2026-12-21): every C citation above
re-read at /home/kai-luni/git/future-cop-lapd-ps1 (gInitSoundPools.c:72-102, gAllocReservedStreamVoice.c:25-27,
gAllocPrioritySoundVoice.c:59-107, gLinkActiveSoundVoice.c:51-90, gSoundHaltAllVoices.c:62-105,
gAcquireTrackedSoundVoice.c:56-84, gApplyAnimationSoundEvent.c:61-97, gQueueVoiceChannelRelease.c:29-30,
gSetEntityLoopingSound.c:48-66, gPlaySoundIdOnVoice.c:52-88, gComputeSpatialSoundAttenuation.c:58-95,
gTickHoverPhysics.c:234, gUpdatePlayerFormAndMotion.c:219), the forced build exit 0, all filtered
counts below re-run green, and all five mutation witnesses (M0, M1, M2, M3, M3b) re-executed with the
same Failed/Passed/Skipped and rc and byte-identical sha256 restores (SoundMixer.cs df1c9cb5…,
MechWorld.cs dddf94e0…, LevelScene.cs 20288e94… before == after each).

- **Reservation rule verified against the C and asm/us/main.s.** gInitSoundPools links 24 voices
  (0x18) into the free list (gInitSoundPools.c:74-95, asm 800453DC-80045454) and then reserves two of
  them as the D_800A1810[0..1] handles through gAllocReservedStreamVoice =
  gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF) (gInitSoundPools.c:97-101, asm 8004545C-80045474;
  gAllocReservedStreamVoice.c:25-27, asm 80046AE0-80046AF0) - attempt 1's citation was correct. Each
  reserved voice keeps bank 0xFF and class 2, so gLinkActiveSoundVoice puts it on the class-2 list
  D_8009F754 only (gLinkActiveSoundVoice.c:68-75): the any-bank steal path reads only D_8009F744
  (func_80046B04 asm 80046B84-80046B9C), the bank-head path only bank lists the handle never joins,
  and gSoundHaltAllVoices walks only D_8009F744/D_8009F74C (gSoundHaltAllVoices.c:89-99). The handles
  are therefore permanent: 22 of the 24 voices serve every other request. When a tracked voice is
  needed, gAcquireTrackedSoundVoice (func_80024064, asm 80024088-800240D0) makes a class-0 any-bank
  request at priority 0x7F + (0xA << 4) = 0x11F; with the free list empty the allocator steals only
  the D_8009F744 head when strictly lower, the reserved pair is never a candidate, and the request
  fails (returns 0) when nothing is stealable. Loop starts never allocate at all: func_800471C4 and
  the func_80047088 :87 start both reach func_80046E88 with the stream's own handle
  (gPlaySoundIdOnVoice.c:66-73 handle path; asm 80047160-8004716C, 8004724C-80047258), and the
  starter never rewrites the voice's bank word or relinks it into the sample's bank list
  (func_8004772C/func_80024358 asm), so a playing entity loop keeps bank 0xFF and sits outside every
  bank cap.
- **Arms landed.** (1) Owner pan: `SoundMixer.SetEntityLoop` (src/FutureCop.Audio/SoundMixer.cs:1122)
  takes the owner's +0xC1 mode byte and pans the loop start through the (0, 0) origin mix
  (gComputeSpatialSoundAttenuation.c:69-87); the LevelScene `LoopingSound` binding
  (src/FutureCop.View/LevelScene.cs:3268) resolves the owner from the stream slot (the entity's own
  object->info->stream port), which covers both the func_80047088 :87 start and the func_800471C4
  starts - the shared hover-loop part (gTickHoverPhysics.c:234) and the form-motion stop
  (gUpdatePlayerFormAndMotion.c:219). (2) Priority trim: `MechWorld.AnimationSound`
  (src/FutureCop.Game/Mech/MechWorld.cs:146) carries the trim request of :73/:90 (not :78) through
  `PlayAnimationSound` (:148) to `SoundMixer.PlayAnimationEffectForOwner` (SoundMixer.cs:482), which
  subtracts 0x64 from the returned voice's +0x08 priority word in place, without relinking
  (gApplyAnimationSoundEvent.c:74-76, :91-93; asm 80047104-80047114, 80047198-800471A4 - voice[2] is
  the +0x08 priority word, not the volume). (3) Handle release: `InitSoundPools`
  (SoundMixer.cs:341) reserves the two class-2 handles; `SetEntityLoop` keys samples on/off the
  retained handle (0xFF queues the key-off, func_800243F8 = gQueueVoiceChannelRelease.c:29-30) and
  never allocates or releases; `StopAll` (SoundMixer.cs:1324) keeps the class-2 pair keyed-off
  (gSoundHaltAllVoices.c:89-99 walks only D_8009F744/D_8009F74C); `MixAdditive` skips keyed-off
  handles (SoundMixer.cs:1680).
- **Fixtures reconciled to the verified rule (old -> new, all with citations in the test sources).**
  `SoundVoicePoolTests` 23 pins and `PositionalWorldSoundTests` 4 pins moved by the +2 reserved
  shift (fresh mixer: 2 active class-2 handles, generation words 1-2 consumed, 22 allocatable;
  entity loops no longer create class-0 bank voices, so the two class-0 bank-head vectors now
  allocate through `AllocPriorityVoice` directly). Eight further files moved legitimately and were
  re-pinned with attribution: `HoverEngineAudioTests` (loop counts 1->2, 0->2: the loop keys on a
  retained handle), `ArmyFireSoundTests` (0->2), `HubAudioOptionRowsTests` (1->3, 0->2, preview voice
  index [0]->[^1], pool fill 24->22), `OriginPanTests` (2->4), `PositionalChannelTableTests`
  (1->3, 0->2), `SoundBankSampleOrderTests` (0->2), `SoundInitStateTests` (0->2 plus a
  generation-based gone-check), `WeaponSoundTests` (1->3, 0->2). No assertion was weakened: every
  field/priority/generation assertion kept its meaning, and the pool-capacity tests still pin
  MaxVoices = 0x18 (22 requested + 2 reserved). **No golden or split digest moved**:
  `LevelSceneRasterGoldenTests` 49/0/0 and `SplitScreenViewTests` 20/0/0 green, `tests/golden`
  untouched, frame-0 digests unmoved.
- **New arm tests** (all through the production host path): `AnimationStreamCueOwnerTests`
  `WalkRetriggerTrimsTheReturnedVoicePriority`, `TrackSixTrimsTheReturnedVoicePriority`,
  `WalkStopRetainsReservedStreamVoiceForTheNextWalk`, `SecondPlayerWalkLoopUsesHardRightOriginMix`;
  `OwnerCueSplitPanTests` `SecondPlayerHoverLoopPansHardRightOfTheSplitMix`.
- **Mutation proofs** (each: forced `dotnet build ... -m:1 --no-incremental -v q` exit 0, filter run
  unpiped with rc captured, restore byte-identical, sha256 before == after, forced rebuild, green):
  - M0 reservation dropped (InitSoundPools loop bound 2->0), filter
    `SoundVoicePoolTests|AnimationStreamCueOwnerTests`: rc 1, **Failed 14 / Passed 23 / Skipped 0** -
    the reconciled fixtures genuinely pin the rule. sha256 `SoundMixer.cs`
    `df1c9cb5becc65064fd87ec5ff453dc9025bc682676bdb82c435581d59774562` before and after; green 37/0/0
    rc 0.
  - M1 owner dropped at the `LoopingSound` binding (LevelScene.cs:3268), filter
    `AnimationStreamCueOwnerTests|OwnerCueSplitPanTests`: rc 1, **Failed 2 / Passed 20 / Skipped 0**
    (`SecondPlayerWalkLoopUsesHardRightOriginMix`, `SecondPlayerHoverLoopPansHardRightOfTheSplitMix`
    - the owner-pan arm and the shared hover part share this binding). sha256 `LevelScene.cs`
    `20288e94cdae314f6e2aad84c9457476784f354728a3e29f7b897b0639ecd238` before and after; green 22/0/0
    rc 0.
  - M2 trim dropped (:73/:90 pass trim: false, MechWorld.cs), filter `AnimationStreamCueOwnerTests`:
    rc 1, **Failed 2 / Passed 7 / Skipped 0** (`WalkRetriggerTrimsTheReturnedVoicePriority`,
    `TrackSixTrimsTheReturnedVoicePriority`). sha256 `MechWorld.cs`
    `dddf94e0807705f9a8c7e8ae5538a9d771662a4470e701b8848d554a62d6e05e` before and after; green 9/0/0
    rc 0.
  - M3 stop releases the handle (SetEntityLoop 0xFF -> ReleaseVoiceLocked, SoundMixer.cs), filter
    `AnimationStreamCueOwnerTests|HoverEngineAudioTests`: rc 1, **Failed 2 / Passed 8 / Skipped 0**
    (`WalkStopRetainsReservedStreamVoiceForTheNextWalk`,
    `SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes`). sha256 `SoundMixer.cs` `df1c9cb5…`
    before and after; green 10/0/0 rc 0.
  - M3b halt releases the class-2 pair (StopAll keep-branch disabled), filter `SoundVoicePoolTests`:
    rc 1, **Failed 1 / Passed 27 / Skipped 0**
    (`UpdateVoiceAssignmentsCapsTrackedPositionalChannelsAtEightAndReleasesOutOfRange`). sha256
    `SoundMixer.cs` `df1c9cb5…` before and after; green 28/0/0 rc 0.
- **Filtered runs at the delivery tree** (retail exports, `--no-build -m:1`, each rc 0,
  Failed/Passed/Skipped): `AnimationStreamCueOwnerTests` 0/9/0, `SoundVoicePoolTests` 0/28/0,
  `PositionalWorldSoundTests` 0/16/0, `OwnerCueSplitPanTests` 0/13/0, `PlayerFireCreationSoundTests`
  0/3/0, `PeriodicParticleEmitterTests` 0/71/0, `SoundBankRoutingTests` 0/2/0,
  `LevelSceneRasterGoldenTests` 0/49/0, `SplitScreenViewTests` 0/20/0, `SecondPlayerWeaponTests`
  0/8/0; plus the re-pinned files `HoverEngineAudioTests` 0/1/0, `ArmyFireSoundTests` 0/8/0,
  `HubAudioOptionRowsTests` 0/5/0, `OriginPanTests` 0/7/0, `PositionalChannelTableTests` 0/3/0,
  `SoundBankSampleOrderTests` 0/3/0, `SoundInitStateTests` 0/11/0, `WeaponSoundTests` 0/8/0, and the
  neighbour classes `MechLoopingSoundParityTests` 0/5/0, `MechHoverFormPlatformTests` 0/17/0,
  `MechWalkVectorTests` 0/2332/0, `MenuFlowTests` 0/76/0, `SecondPlayerFormChangeCueTests` 0/4/0,
  `WeaponOwnerCueSplitPanTests` 0/6/0, `GaugeEdgeCueTests` 0/5/0, `LevelFormWiringTests` 0/6/0,
  `FormWeaponCueOrderTests` 0/3/0, `TrackedChannelSplitMixTests` 0/3/0, `SceneSoundVoiceTests` 0/8/0,
  `SplitWorldSoundTests` 0/14/0, `RetailSoundTests` 0/5/0, `MovieAudioTests` 0/10/0,
  `WeaponPickupTests` 0/30/0, `DomeEffectLoadoutTests` 0/10/0, `WeaponRecoilTests` 0/3/0,
  `RetirementHornTests` 0/4/0, `SpawnCreationSoundTests` 0/13/0, `EnemyFireSceneTests` 0/4/0,
  `PlayerFormTests` 0/5/0, `WeaponAnimTests` 0/12/0, `MechInputVectorTests` 0/38/0,
  `ClampToWorldBoundsParityTests` 0/3/0, `EntityScriptScoringTests` 0/1/0, `SkyCaptainRearmHkTests`
  0/1/0.
- **Not run here**: the full `FutureCop.Assets.Tests` suite, `FutureCop.Gpu.Tests`, device
  rendering, and Kai's audible stereo playtest.

## Open

Re-written at the 2026-12-21 delivery (base `10b0fef`, task/1224-258b); line citations re-verified
against this tree. The func_80047088 arms that were open after the 2026-12-20 binding (the
`D_800A1810` handle word, the `voice[2] -= 0x64` trim, the owner pan of the :87 loop start) are
**landed** - see the Status block above; the raw `SoundEvent` record keeps its `Action<int>` shape
for the C-harness parity vectors (mech_harness.c:302 discards the object; `MechWalkVectorTests`
0/2332/0 green at this tree).

Settled residuals (re-verified at this tree, no new implementation):

- P2 periodic emitters: `src/FutureCop.View/LevelSceneParticles.cs` synchronizes both weapon blocks
  (`_weapons` at `:68,:85`, `_secondWeapons` at `:74,:86`) around the scene's live emitter list.
  Retail `src/game/renderer-scene/gRunSceneListPasses.c:45` calls the owner-agnostic
  `gTickEffectNodes` once for the scene list. `PeriodicParticleEmitterTests` 0/71/0 at this tree
  (todo 277).
- P2 arm-recoil observer: `git grep -n -E '\bArmRecoil\b' -- src tests tools` returns the property
  at `src/FutureCop.View/LevelScene.cs:4342` and six reads in
  `tests/FutureCop.Assets.Tests/WeaponRecoilTests.cs:80,87,96,99,115,119`
  (`WeaponRecoilTests` 0/3/0); no production or P2 test consumes it. `SecondPlayerParts` is defined
  at `LevelScene.cs:4826` with production callers at `:2543`, `:3912` and `:5250`; P2's own recoil is
  advanced at `:3862` (`_secondWeapons?.AdvanceRecoil(frameDelta)`) and applied to P2's parts inside
  `SecondPlayerParts` (`:4843-4847`), independently of the P1-only diagnostic. Retail
  `src/game/gameplay-ai/gWeaponFireDispatch.c:121-138` selects the owner's state and arm and stamps
  the timer; `src/game/gameplay-ai/gSlewEntityAim.c:191-215` recomposes the rig and displaces each
  owner's arm from its own timer. The observer is port-only, not retail behavior; no current consumer
  or harness requires a P2 version.

Remaining open items:

- Options sub-panel, map screen and session pause (Task 2): re-checked at this tree,
  `git grep -n -E 'gDrawOptionsSubPanel|func_800260B8|gUpdateMapScreenView|func_800267C8|func_80027510|func_800271A4' -- src tools`
  still returns only the XML comment at `src/FutureCop.Game/CameraGroundAnchor.cs:139`; the screens
  remain unported, so there is no site to carry an owner yet. When the screens are implemented,
  preserve the retail owner: `src/game/boot-frontend/gDrawOptionsSubPanel.c:201-296` and
  `gUpdateMapScreenView.c:224` use the relevant player entity; `gRunSessionFrame.c:197,199,334` uses
  the toggled `struct Game *` (`game` / `endbase[index]`); and
  `src/game/gameplay-ai/gRunSoloSessionFrame.c:140,219` uses `gPlayerEntities`.
- Legacy `AdvanceWalker`: `git grep -l 'AdvanceWalker' -- tests | wc -l` = **31** files and
  `git grep -n -E '\.AdvanceWalker[[:space:]]*\(' -- tests | wc -l` = **84** direct calls at this
  tree (`EntityScriptScoringTests` 0/1/0). The retail split driver is `AdvanceSplitFrame`, not
  `AdvanceWalker`; converting the legacy driver or its test callers remains a separate follow-up.
- Unverified at this delivery tree: the full `FutureCop.Assets.Tests` suite run (filtered classes
  only, counts in the Status block), `FutureCop.Gpu.Tests`, device rendering, and Kai's audible
  stereo split-pan playtest. The lead owns the full retail run at the integrated head: with the
  retail exports, `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`.
