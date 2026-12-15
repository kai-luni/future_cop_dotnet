## Problem

Todo 237 (delivered by edde8e5 / e60f184, closed with this residual moved here) wired the player owner
into the form-change, weapon-fire and empty/low-ammo cues, so a split frame pans player 1's cues hard
left (pan 0). The player-2 side of those cues (pan `0x7F`) was unreachable in the port, and several
retail cue sites that pass a player entity to `gPlayNonpositionalSoundEffect` (func_80046C84) are still
unported. This todo carries both gaps. The player-2 form-change cue `0x15` and the player-2 weapon
cues are delivered below; only the unported cue sites of Task 2 stay open.

## Evidence

- Retail pan rule: `gComputeSpatialSoundAttenuation.c:69-87` — for the origin mix (`x == 0 && z == 0`)
  with `gSoundSpatialMode == 2`, the stereo flag set and a non-null owner, the owner's `+0xC1` mode byte
  selects pan 0 (mode 0), 127 = `0x7F` (mode 1) or 64 (default); without the split/stereo condition the
  pan stays 64. Player 2 is `D_8009FA58[1]` with `+0xC1 == 1`.
- Retail emits the form cue once per player entity: `func_800588D4` (gUpdatePlayerEntity.c:260-265) runs
  for every entry of `D_8009FA40`/`D_8009FA58` in list order and calls
  `gPlayNonpositionalSoundEffect(0x15, object)` with the transforming object, then
  `gWeaponSlotInput` (:288) and `gUpdateChaseCamera` (:292) for the same entity.
- `LevelScene.FormChanged` is set only from player 1's `MechPlayer.Update` out word
  (`src/FutureCop.View/LevelScene.cs:3143`). Player 2's update ran with the out word discarded
  (`StepSecondPlayer`, previously `out _`); the new latch `LevelScene.SecondFormChanged`
  (`LevelScene.cs:3496`, cleared at `:3175`, set at `:3348`) carries it.
- `MenuFlow` emits the form-change cue `0x15` for player 1 at `tools/FcMainMenu/MenuFlow.cs:624-628`
  (gUpdatePlayerEntity.c:264) and now for player 2 at `:629-633`.
- The `LevelWeapons` fire / empty / low-ammo events carry the owner through `OwnerOfBody` ->
  `PlayerEntityOf` (`src/FutureCop.View/LevelWeapons.cs:395,402,424`). At the base `4e83650` the weapon
  update path still stepped player 1 only (`_weapons?.Advance(_walker, _parts, padWord, frameDelta)`)
  and decoded only the special phase for player 2
  (`_secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord)`), so no player-2 fire or ammo cue could be
  produced. Round 3 of `## Implementation` closes that gap with the second player's own weapon state
  block.
- Unported player-entity cue sites (todo 237's site table, `gPlayNonpositionalSoundEffect.c:28-35`),
  none of which exists in `src/` or `tools/` (`git grep` for `gDrawOptionsSubPanel`, `func_800260B8`,
  `gUpdateMapScreenView`, `func_800267C8`, `func_80027510`, `func_800271A4` finds no ported screen):
  - `gDrawOptionsSubPanel` (func_800260B8), 11 sites: `:201`,`:207` `0x3F`; `:214`,`:221`,`:226`,
    `:236`,`:246` `0x3E`; `:282`,`:287`,`:291`,`:296` `0x3F`, each owner `gPlayerEntities[slot]`.
  - `gUpdateMapScreenView` (func_800267C8) `:224` `0x3E`, owner `gPlayerEntities[slot]`.
  - `gRunSessionFrame` (func_80027510) `:197`,`:199`,`:334` `0x3E`, owner the session `struct Game *`
    of the toggled player (`endbase[index]`).
  - `gRunSoloSessionFrame` (func_800271A4) `:140`,`:219` `0x3E`, owner `gPlayerEntities`; the solo frame
    sets spatial mode 1, so the owner does not change the pan there.
  - `gApplyAnimationSoundEvent` (func_80047088) `:73`,`:78` stream cues `track | 0x38` and
    `stream->track + 0x32`, `:90` `0x3D`, each with `object` as the owner.
- The animation event path is raised but never bound: `MechWalker.cs:800` (`e & 0x3F` per animation
  event of gTickOnFootPhysics.c:886-892) and `:810` (`0x27` of `:903`) invoke
  `MechWorld.SoundEvent`, declared at `src/FutureCop.Game/Mech/MechWorld.cs:84-85` as "recorded, not
  executed"; no assignment to `SoundEvent` exists anywhere in `src/` or `tools/`, and its
  `Action<int>` shape has no slot for the entity retail passes as arg1.
- Delivered player-1 side proven at base 56b6209: `WeaponOwnerCueSplitPanTests` (6 `[RetailFact]`)
  passed 6 / failed 0 / skipped 0 in a filtered retail run. That class's doc comment still says player
  2 has no ported form change; it was left byte-unchanged per this todo's delivery constraint (its
  assertions never encoded the P2 gap, so nothing there is weakened by this change). The stale sentence
  is corrected here, and by `SecondPlayerFormChangeCueTests`.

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

Bullets 1, 2 and 3 are delivered: the player-2 form-change cue `0x15` (round 1), the production-path
pan proof of the reachable `0x0E` gauge edge site (round 2), and (round 3) the second player's own
weapon state block, which makes the fire cue of `gWeaponFireDispatch.c:163` and the `0x0D`/`0x0E` cues
of `gWeaponSlotUpdate.c:181/:186` carry the player-2 owner at pan `0x7F`, together with P2's own aim,
muzzle, shot and region-pass contact. Bullet 4 still has no newly ported Task 2 site to cover: every
listed site is unported in the port, so no half cue site was written. The todo stays open for Task 2
only; `## Open` carries the remaining evidence. There is no personal-playtest bullet in this todo.

## Implementation

- `src/FutureCop.View/LevelScene.cs` — `StepSecondPlayer` (`:3324`) keeps bit 0 of the out word of
  player 2's own `MechPlayer.Update` call (func_800588D4:259-265, the `gStepPlayerFormOnScratchpad` of
  80055988.c:196-268, previously discarded with `out _`) in the new latch
  `SecondFormChanged` (`:3496`). `AdvanceFrame` clears the latch on every frame that does not run
  player 2's update (`:3175`: the solo frame and a dead P2), like the P1 `FormChanged` latch of
  `:3143`/`:3148`.
- `tools/FcMainMenu/MenuFlow.cs:629-633` — when `Level.SecondFormChanged` is set, the host emits
  `TransformSoundId` with `Level.SecondPlayerUnit` as the owner, mirroring the player-1 emission of
  `gPlayNonpositionalSoundEffect(0x15, object)` (gUpdatePlayerEntity.c:264) at `:624-628`. No other cue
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
- Mutation proof, each site independently, filter
  `FullyQualifiedName~SecondPlayerFormChangeCueTests|FullyQualifiedName~WeaponOwnerCueSplitPanTests|FullyQualifiedName~LevelFormWiringTests`:
  - owner dropped (`Level.SecondPlayerUnit` -> `null` at `MenuFlow.cs:633`): tests 1 and 2 red
    (`Assert.Equal() Failure: Values differ` on the pan), 2 / 2 passed.
  - out word not latched (`SecondFormChanged = formChanged` -> `= false` at `LevelScene.cs:3348`):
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
- Mutation (drop the owner) at `LevelScene.OnPlayerGauge`, `LevelScene.cs:3253`:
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
  (`LevelWeapons.cs:398,405,427`) resolves a body to `D_8009FA58[port]`
  (`LevelScene.PlayerEntityOf(MechBody)`, `LevelScene.cs:3202-3206`) and `PlayWeaponSound`
  (`LevelScene.cs:3172-3181`) already carries that entity into `PlayEffectForOwner`. The whole
  remaining gap is the missing P2 weapon feature, not the cue plumbing.

### Round 3 (base 4e83650): the second player's own weapon state block

- Retail keeps one weapon state block per player entity (`gWeaponSlotInput.c:60-64` reads
  `object->+0xAC`; `gWeaponSlotUpdate.c:145` reads the `+0x78` reload timers, the `+0x84`/`+0x8A`
  counters, the `+0x90` ids, the `+0x93` cycles and the `+0xC1` port of that block; `:190-195` runs
  `gWeaponFireDispatch` / `gBeamPartUpdate` against the same owner). The port now has the same:
  `LevelScene.SecondWeapons` (`src/FutureCop.View/LevelScene.cs:532`) is D_8009FA58[1]'s block, built by
  `CreateWeapons` (`:554`) with that entity's own `PlayerAim` (`_secondPlayerAim`, `:1408`) and its own
  `Slots`, `Shots`, `Beams`, `EffectSpawns`, `LastMuzzle` and `Recoil`.
- The slot array is the entity's own: `LevelWeapons.Slots` is injectable
  (`src/FutureCop.View/LevelWeapons.cs:136`, `internal LevelWeapons(..., WeaponSlots? slots = null)` at
  `:283`; the constructor no longer resets a block the caller handed in).
  `AttachSecondPlayerResupply` (`:2248`) refills the block `SecondWeapons.Slots` fires from instead of a
  second copy of the same counters (gApplyPlayerResupply.c:188-199 writes that entity's own block), and
  the HUD ammo line of `tools/FcMainMenu/MenuFlow.cs:1235` reads the same counters. A rebind still
  builds the entity a fresh block and releases the old dome entries, as `DomeEffectLoadoutTests` pins.
- `ConfigureWeapons` (`:634`, shared by both blocks) wires the lock cycle, the lock point, the lock
  entity, the beam map/world/source word, the team byte and the Captain extra hit target.
  `AttachSecondPlayerWeapons` (`:683`) runs from `EnableFiring` and `EnableSecondPlayer`, so the wiring
  exists whichever order the host uses.
- Frame tail (`:3592`): the second entity's func_800588D4 steps in retail order - the automatic lock
  acquisition of :276-278, the identity check of gSlewEntityAim.c:120-126, the slew of :287 from P2's
  own anchor and lock point, the target-lock validation of :288, then `SecondWeapons.Advance` (:290)
  with the word P2's own func_80055988 masked this frame (`SecondProcessedPadWord`, func_800588D4:258).
  A frame that does not step P2's update (the solo and legacy drivers) keeps decoding only the special
  phase for the pad gate, like before.
- Per-frame lifecycle of the second block mirrors P1's: `AdvanceKind15` / `UpdateDomeAmmo` (one dome
  block per owner, gInitEffectPools.c:47), `AdvanceShots` / `AdvanceBeams`, `AdvanceRecoil`,
  `AdvanceRibbonEmitters`; the region pass walks both shot lists (P1 first, the node order of the one
  list D_800A8F90) and every view draws both blocks' shots, beam geometry and effect spawns.
- `SecondPlayerParts` (`:4350`) assembles P2's five instances with P2's own aim (heading, pitch and yaw
  offset of its gSlewEntityAim call) and its own arm recoil, and sets `WorldAlignedPose` so the muzzle
  transform does not compose the heading twice - the invariant `UpdateWalkerPose` keeps for player 1.
- `tools/FcMainMenu/MenuFlow.cs:1117-1133` drains the second block after player 1's, so a split frame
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

## Open

- Residuals of the delivered second weapon block, all outside this todo's editable files:
  - `LevelSceneParticles.cs:69,80` syncs only `_weapons` into the scene's live periodic-emitter list, so
    a P2 effect spawn that carries a `PeriodicEmitter` is created and drawn but not stepped by the
    scene's emitter pass.
  - `ArmRecoil` (`LevelScene.cs:3979`) reports player 1's drawn arm displacement only; P2's recoil is
    applied inside `SecondPlayerParts` and has no observer.
  - The legacy `AdvanceWalker` driver (`:3387`) steps player 1's block only: it carries one entity, so
    there is no second player update to hang a block on. `AdvanceSoloFrame`/`AdvanceSplitFrame` own the
    retail frame.
- The options sub-panel, map screen and session pause cues are unported; their cue sites must pass
  `gPlayerEntities[slot]` (`gDrawOptionsSubPanel.c:201-296`, `gUpdateMapScreenView.c:224`,
  `gRunSessionFrame.c:197,199,334`, `gRunSoloSessionFrame.c:140,219`) from the start when those screens
  are written. No ported screen emits them today (`git grep -l` for `gDrawOptionsSubPanel`,
  `func_800260B8`, `gUpdateMapScreenView`, `func_800267C8`, `func_80027510`, `func_800271A4` finds no
  `src/` or `tools/` screen) and the port's pause lock `MechBody.Frozen` (`+0x310`) has no writer
  outside the tests, so nothing was half-ported here.
- `MechWorld.SoundEvent` has no production binding, and binding it is not a bounded change:
  its `Action<int>` shape (`MechWorld.cs:109`, raised at `MechWalker.cs:797,807` from
  gTickOnFootPhysics.c:886-892/:903) cannot carry the entity that func_80047088 receives as arg1, and
  func_80047088 itself needs the unported stream table `D_800A1810` (playing/track/handle,
  gApplyAnimationSoundEvent.c:27-33, :63-95) plus `func_80046E88` and the `voice[2] -= 0x64` volume
  trim. Retargeting the delegate would also edit `MechWalker.cs`, outside this todo's file scope.
