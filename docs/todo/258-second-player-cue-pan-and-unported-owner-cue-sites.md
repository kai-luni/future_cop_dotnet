## Problem

Todo 237 (delivered by edde8e5 / e60f184, closed with this residual moved here) wired the player owner
into the form-change, weapon-fire and empty/low-ammo cues, so a split frame pans player 1's cues hard
left (pan 0). The player-2 side of those cues (pan `0x7F`) is unreachable in the port today, and several
retail cue sites that pass a player entity to `gPlayNonpositionalSoundEffect` (func_80046C84) are still
unported. This todo carries both gaps.

## Evidence

- Retail pan rule: `gComputeSpatialSoundAttenuation.c:69-87` — for the origin mix (`x == 0 && z == 0`)
  with `gSoundSpatialMode == 2`, the stereo flag set and a non-null owner, the owner's `+0xC1` mode byte
  selects pan 0 (mode 0), 127 = `0x7F` (mode 1) or 64 (default); without the split/stereo condition the
  pan stays 64. Player 2 is `D_8009FA58[1]` with `+0xC1 == 1`.
- The port emits these cues for player 1 only:
  - `LevelScene.FormChanged` is set only from player 1's `MechPlayer.Update` out word
    (`src/FutureCop.View/LevelScene.cs:2830-2833`); `StepSecondPlayer` runs the same update for player 2
    but discards its form-change out word (`LevelScene.cs:3023`, `out _`), and its doc comment states
    weapon firing, aim and chase camera are still P1-only (`LevelScene.cs:3003-3004`).
  - `MenuFlow` emits the form-change cue `0x15` only for `Level.PlayerUnit` when `Level.FormChanged`
    (`tools/FcMainMenu/MenuFlow.cs:624-628`, `gUpdatePlayerEntity.c:264`).
  - The `LevelWeapons` fire / empty / low-ammo events carry the owner through `OwnerOfBody` ->
    `PlayerEntityOf` (`src/FutureCop.View/LevelWeapons.cs:395,402,424`), but the weapon update path only
    steps player 1, so no player-2 fire or ammo cue is produced.
  - Player 2's form change itself is simulated (`MechPlayer.Update` is port-agnostic; the todo 156
    playtest checklist drives it with G+H), but its `0x15` cue is never emitted, so the `0x7F` side of
    the form cue is unreachable exactly like the weapon cues.
- Unported player-entity cue sites (todo 237's site table, `gPlayNonpositionalSoundEffect.c:28-35`):
  `gDrawOptionsSubPanel` (func_800260B8, 11 sites, cues `0x3E`/`0x3F`), `gUpdateMapScreenView`
  (func_800267C8:224, `0x3E`), `gRunSessionFrame` (func_80027510:197,199,334, `0x3E`),
  `gRunSoloSessionFrame` (func_800271A4:140,219, `0x3E`; the solo frame sets spatial mode 1, so the
  owner does not change the pan there), and `gApplyAnimationSoundEvent` (func_80047088:73,78,90,
  stream cues `0x38+`, `0x32+`, `0x3D`).
- The animation event path is raised but never bound: `MechWalker.cs:800,810` invoke
  `MechWorld.SoundEvent`, declared at `src/FutureCop.Game/Mech/MechWorld.cs:84-85` as "recorded, not
  executed"; no assignment to `SoundEvent` exists anywhere in `src/` or `tools/`.
- Delivered player-1 side proven at base 56b6209: `WeaponOwnerCueSplitPanTests` (6 `[RetailFact]`)
  passed 6 / failed 0 / skipped 0 in a filtered retail run (`FC_REQUIRE_RETAIL=1`).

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

## Open

- Player 2's weapon firing and aim are not ported (`LevelScene.cs:3003-3004`), and no open todo owns
  that gap (checked 96, 128, 156, 248 at the move). Until it exists, the `0x7F` side of the weapon and
  form cues cannot be reached by a production-path test; player 2's form change is simulated but its
  cue is dropped (`LevelScene.cs:3023`).
- The options/map/session-frame cue sites and the animation stream cues are unported; the
  `MechWorld.SoundEvent` delegate has no production binding.
