## Problem

Todo 237 (delivered by edde8e5 / e60f184, closed with this residual moved here) wired the player owner
into the form-change, weapon-fire and empty/low-ammo cues, so a split frame pans player 1's cues hard
left (pan 0). The player-2 side of those cues (pan `0x7F`) was unreachable in the port, and several
retail cue sites that pass a player entity to `gPlayNonpositionalSoundEffect` (func_80046C84) are still
unported. This todo carries both gaps. The player-2 form-change cue `0x15` is delivered below; the
player-2 weapon cues and the unported cue sites of Task 2 stay open.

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
  `PlayerEntityOf` (`src/FutureCop.View/LevelWeapons.cs:395,402,424`), but the weapon update path still
  steps player 1 only: `_weapons?.Advance(_walker, _parts, padWord, frameDelta)`
  (`LevelScene.cs:3258`) and, for player 2, only the special phase
  (`_secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord)`, `LevelScene.cs:3267`). A second player has
  no weapon state block, muzzle or aim, so no player-2 fire or ammo cue can be produced; the doc
  comment of `StepSecondPlayer` (`LevelScene.cs:3316-3321`) records that.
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

Codewise delivered: bullet 1 for the player-2 form-change cue `0x15`, bullets 2 and 3, and (this
round) the production-path pan proof of the reachable `0x0E` owner site, the gauge edge cue of
`gPlayGaugeEdgeSound.c:46`. Bullet 1's weapon arm — the fire cue of `gWeaponFireDispatch.c:163` and
`0x0D`/`0x0E` of `gWeaponSlotUpdate.c:181/:186` with a player-2 owner — stays unreachable: player 2
has no weapon state block, muzzle, aim or shot path, and that feature is not a bounded change inside
this todo's file scope (measured under `## Open`). Bullet 4 has no newly ported Task 2 site to cover:
every listed site is unported in the port, so no half cue site was written. The todo stays open;
`## Open` carries the remaining evidence. There is no personal-playtest bullet in this todo.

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

## Open

- Player 2's weapon firing and aim are not ported, and porting them is not a bounded change inside
  this todo's file scope; no open todo owns the gap (checked 96, 128, 156, 248, 252, 255, 270 at
  `ca2aa8d`; 96 reads the second player's slot block only for the HUD ammo line, and that block is
  the resupply one of `AttachSecondPlayerResupply`, `LevelScene.cs:2156-2159`). Until it exists the
  fire cue of `gWeaponFireDispatch.c:163` and the `0x0D`/`0x0E` cues of
  `gWeaponSlotUpdate.c:181/:186` cannot carry a player-2 owner. Measured state at `ca2aa8d`:
  - Retail keeps one weapon state block per player entity: `gWeaponSlotInput.c:60-64` reads
    `object->+0xAC`, and `gWeaponSlotUpdate.c:145` reads `obj->ctl` (the same `+0xAC` pointer) with
    the `+0x78` reload timers, `+0x84`/`+0x8A` counters, `+0x90` ids, `+0x93` cycles and `+0xC1`
    port of the struct at `:19-31`; `:197-202` even branches on `D_8009FA8C[ctl->+0xC1]`. So a
    second player needs its own counters *and* its own `gWeaponFireDispatch` / `gBeamPartUpdate` run
    (`gWeaponSlotUpdate.c:190-195`).
  - The port has exactly one such block: `LevelWeapons` (`LevelWeapons.cs:72`) creates its `Slots`
    (`:131`, ctor `:273`), one `_input` (`:88`), one `LastMuzzle` (`:225`), one `Recoil` (`:215`),
    one `Shots` (`:134`), `Beams` (`:140`), `EffectSpawns` (`:148`). The frame tail fires for P1's
    body and parts only (`LevelScene.cs:3462`); for P2 it decodes the special phase only (`:3472`,
    doc comment `:3516-3525`).
  - Every consumer of that single field would need a second pass, and part of them lies outside this
    todo's editable regions: `git grep -c _weapons` counts 26 sites in `LevelScene.cs` and 2 in
    `LevelSceneParticles.cs`; the drawn shots and beam geometry (`LevelScene.cs:4589`, `:4602`,
    `:5165`, `:5274`), the arm recoil of the drawn pose (`:3775`, `:3798`), the ribbon emitters
    (`:5385`), the particle/emitter sync (`LevelSceneParticles.cs:69,80`) and the region-pass contact
    delivery (`:3626`) are the draw, particle and collision regions, not the "weapon step and cue
    emit" ones this todo may edit, and `InGameHud.cs` (forbidden by the brief) owns the ammo readout.
  - Aim is a single `PlayerAim` (`LevelScene.cs:1333`) slewed for P1 at `:3452`; P2's camera
    transform gets P2's own position instead of an aim point (`:3497-3499`), and P2 has no lock
    acquisition of its own. The P2 parts are rebuilt per call (`SecondPlayerParts`, `:4183`), so they
    carry no P2 muzzle or recoil state either.
  - Consequence: a P2 fire that advanced a second `LevelWeapons`, emitted its cues and then left the
    shots undrawn and un-collided would be a half port. This todo therefore emits no P2 weapon cue
    and records the gap. When a P2 weapon todo exists, no cue plumbing changes are needed: the owner
    path (`LevelWeapons.cs:398,405,427` -> `LevelScene.PlayerEntityOf(MechBody)` ->
    `PlayWeaponSound`) already resolves P2's body to `D_8009FA58[1]`, so those cues then pan `0x7F`
    by construction.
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
