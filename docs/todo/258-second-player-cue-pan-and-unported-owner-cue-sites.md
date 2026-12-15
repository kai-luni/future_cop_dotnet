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

Codewise delivered for the player-2 form-change cue: bullet 1 is met for `0x15` (bullets are answered
one by one in `## Implementation`) and the player-2 weapon cues of the same bullet stay unreachable
until player 2's weapon path exists. Bullets 2 and 3 are met. Bullet 4 has no newly ported Task 2 site
to cover: every listed site is unported in the port, so no half cue site was written. The todo stays
open; `## Open` carries the remaining evidence. There is no personal-playtest bullet in this todo.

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

## Open

- Player 2's weapon firing and aim are not ported (`LevelScene.cs:3258` steps `LevelWeapons` for P1's
  body only, `:3267` decodes P2's special phase only, doc comment `:3316-3321`), and no open todo owns
  that gap (checked 96, 128, 156, 248 at the move). Until it exists, the fire / `0x0D` / `0x0E` cues
  cannot carry a player-2 owner and the `0x7F` side of those cues stays unreachable by a
  production-path test. The form cue `0x15` no longer belongs to this gap (delivered above).
- The options sub-panel, map screen and session pause cues are unported; their cue sites must pass
  `gPlayerEntities[slot]` (`gDrawOptionsSubPanel.c:201-296`, `gUpdateMapScreenView.c:224`,
  `gRunSessionFrame.c:197,199,334`, `gRunSoloSessionFrame.c:140,219`) from the start when those screens
  are written. No ported screen emits them today, so nothing was half-ported here.
- `MechWorld.SoundEvent` has no production binding, and binding it is not a bounded change:
  its `Action<int>` shape (`MechWorld.cs:84-85`, raised at `MechWalker.cs:800,810` from
  gTickOnFootPhysics.c:886-892/:903) cannot carry the entity that func_80047088 receives as arg1, and
  func_80047088 itself needs the unported stream table `D_800A1810` (playing/track/handle,
  gApplyAnimationSoundEvent.c:27-33, :63-95) plus `func_80046E88` and the `voice[2] -= 0x64` volume
  trim. Retargeting the delegate would also edit `MechWalker.cs`, outside this todo's file scope.
