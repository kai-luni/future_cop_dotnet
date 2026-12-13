## Problem

`func_80046C84` (gPlayNonpositionalSoundEffect) forwards its second argument as the owner entity of the
origin mix, and in a split frame (`D_8009F734 == 2` with the stereo flag `D_8009F730` set) that owner's
`+0xAC -> +0xC1` byte pans the cue hard left (0), hard right (1) or centre
(`gComputeSpatialSoundAttenuation.c:69-87`). Todos 220 and 225 wired the owner for the death cue `0x41`,
the gauge edge cue, the spawn creation cue and the refused-transform cue `0x2A`. Several other call sites
also pass a player entity; in the port they are either not ported or reach `SoundMixer.PlayEffect`
without an owner, so a split session would centre-pan them.

## Evidence

All 58 `jal func_80046C84` sites of `asm/us/main.s`, grouped by the 27 calling functions
(`gPlayNonpositionalSoundEffect.c:28-35`; function to source file from `config/us/matching_units.json`).
The owner column is the second argument in the C (and the `$a1` load before the `jal`).

| Function (address) | C call lines | asm sites | Owner argument | Port state |
|---|---|---|---|---|
| gDrawOptionsSubPanel (func_800260B8) | `:201,:207,:214,:221,:226,:236,:246,:282,:287,:291,:296` (0x3E/0x3F) | 11 | player entity `gPlayerEntities[slotArg]` | not ported |
| gUpdateMapScreenView (func_800267C8) | `:224` (0x3E) | 1 | player entity `gPlayerEntities[slot]` | not ported |
| gRunSoloSessionFrame (func_800271A4) | `:140`, `:219` (0x3E) | 2 | player entity `gPlayerEntities` (`lw $a1, 0x844($gp)`) | not ported (solo frame: `gRunGameFrameLoop.c:143-170` sets the spatial mode to the live entity count 1, so the owner does not change the pan) |
| gRunSessionFrame (func_80027510) | `:197`, `:199`, `:334` (0x3E) | 2 | player entity (`game = base[i]`, `endbase[index]`) | not ported |
| gSpawnObjectFromTable (func_8003E984) | `:451`, `:468` (asm 8003F168), `:453` (asm 8003F0A8) | 2 | player entity `gPlayerEntities` / `gPlayerEntity2` | ported with owner (todo 225); `:453` is unreachable |
| gApplyAnimationSoundEvent (func_80047088) | `:73`, `:78`, `:90` (stream cues 0x38+, 0x32+, 0x3D) | 3 | the entity of the event; from gTickOnFootPhysics (func_800549F0) the walker player entity, whose `+0xC1` byte is also the stream index (`:68`) | not ported: `MechWorld.SoundEvent` is raised by `MechWalker` but never bound |
| gPlayPendingSessionSoundEffect (func_80049260) | `:34` | 1 | 0 | ported ownerless (`LevelScene.PlaySessionSfx`), correct |
| gUpdatePlayerFormAndMotion (func_80055988) | `:182` (0x2A) | 1 | player entity `obj` | ported with owner (todo 225) |
| gUpdatePlayerEntity (func_800588D4) | `:264` (0x15, form change) | 1 | player entity `object` | ported with owner (todo 237): `LevelScene.FormChanged` -> `MenuFlow` (`TransformSoundId`, owner `Level.PlayerUnit`) -> `HandleWeaponSound` -> `LevelScene.PlayWeaponSound` -> `SoundMixer.PlayEffectForOwner`; player 1 only |
| gRetirePlayerUnit (func_80058D78) | `:100` (0x41) | 1 | player entity `o` | ported with owner (todo 220) |
| gPlayGaugeEdgeSound (func_8005A154) | `:46` | 1 | player entity `gPlayerEntities[object->side]` | ported with owner (todo 220) |
| gWeaponFireDispatch (func_8006ACB0) | `:163` (def +0x1C fire cue) | 1 | player entity `owner` (gWeaponSlotUpdate `:194` <- gWeaponSlotInput <- gUpdatePlayerEntity.c:290) | ported with owner (todo 237): `LevelWeapons` `WeaponSoundKind.OneShot` (owner via `OwnerOfBody` -> `PlayerEntityOf`) -> `MenuFlow` -> `HandleWeaponSound` -> `LevelScene.PlayWeaponSound` -> `SoundMixer.PlayEffectForOwner`; player 1 only |
| gWeaponSlotUpdate (func_8006BA50) | `:181` (0x0D empty), `:186` (0x0E low) | 2 | player entity `obj` (same chain) | ported with owner (todo 237): same `WeaponSoundEvent` path (`LevelWeapons.cs` `EmptyAmmoSoundId` / `LowAmmoSoundId`, owner via `OwnerOfBody`) |
| gUpdateAndDrawFrontEndMenu (func_80078DD0) | `:238,:262,:272,:282,:293` | 5 | 0 | front end, no owner |
| gSelectCrimeWar1P (func_8007A3AC) | `:73` | 1 | 0 | front end, no owner |
| gSelectPrecinctAssault1P (func_8007A4CC) | `:75` | 1 | 0 | front end, no owner |
| gStepPlayersOptionPane (func_8007A7A0) | `:61`, `:86` | 2 | 0 | front end, no owner |
| gResetNameEntryState (func_8007AB0C) | `:48` | 1 | 0 | front end, no owner |
| gHandleNameEntryGrid (func_8007ABBC) | `:109,:123,:140,:150` | 3 | 0 | front end, no owner |
| gHandleProfileListItem (func_8007B854) | `:213`, `:229` | 2 | 0 | front end, no owner |
| gHandleControllerSetupAction (func_8007C80C) | `:59,:67,:74` | 2 | 0 | front end, no owner |
| gToggleVibrationPair (func_8007C940) | `:63` | 1 | 0 | front end, no owner |
| gToggleSoundEnable (func_8007D27C) | `:89` | 1 | 0 | front end, no owner |
| gStepOptionsSetting (func_8007E1A4) | `:93`, `:100` | 2 | 0 | front end, no owner |
| gUpdatePasswordScreen (func_8007F1F8) | `:130,:132,:138,:152,:169,:177` | 4 | 0 | front end, no owner |
| gLeavePauseMenu (func_8007F618) | `:34` | 1 | 0 | no owner |
| gHandleProfileSlotWidget (func_8008125C) | `:337,:351,:370,:382` | 3 | 0 | front end, no owner |

(The C line counts can exceed the asm site counts where the compiler merged identical calls.)

Ported sites that carried a player entity in retail but reached the mixer without it before todo 237:

- the form-change cue `0x15` (`gUpdatePlayerEntity.c:264`);
- the weapon fire cue (`gWeaponFireDispatch.c:163`) and the empty/low-ammo cues `0x0D`/`0x0E`
  (`gWeaponSlotUpdate.c:181`, `:186`).

Unported player-entity sites: the pause and options cues of gDrawOptionsSubPanel, gUpdateMapScreenView,
gRunSessionFrame and gRunSoloSessionFrame, and the animation stream cues of gApplyAnimationSoundEvent.

## Task

1. Carry the player entity from `LevelScene.FormChanged` and from the `LevelWeapons` sound events to
   `SoundMixer.PlayEffectForOwner`, in the same way todo 225 did for `MechWorld.Sound`, so a split frame pans
   those cues by the owner's `+0xC1` byte. Keep the call order of `func_800588D4` / `func_8006BA50` /
   `func_8006ACB0`.
2. When the pause/options sub-panel, map screen, split-frame pause cues or gApplyAnimationSoundEvent are
   ported, pass their player entity as the owner from the start.
3. Leave every owner-0 site on `PlayEffect`.

## Acceptance

- A CONFT split-frame test records the form-change cue `0x15` of the first player with pan `0` through
  `SoundMixer`'s play log, and the second player's with pan `0x7F` once its form change is reachable.
- A split-frame test records a weapon fire cue and the empty-ammo cue `0x0D` of the first player with pan `0`.
- Owner-0 cues (e.g. `PlaySessionSfx`) still record pan `0x40`.
- Each owner hand-over has a targeted mutation (drop the owner) that turns its test red; restore, rebuild,
  and report the full Assets suite with 0 failed and 0 skipped.

## Status

Code acceptance met for every reachable cue (delivered by edde8e5 and
`WeaponOwnerCueSplitPanTests`): the form-change, weapon-fire and empty/low-ammo cues carry the firing
player entity to `SoundMixer.PlayEffectForOwner`, and a CONFT split frame pans player 1's cues hard left
through the live MenuFlow host path. Owner-0 and solo cues keep the centre pan. The second player's
`0x7F` side stays Open until its weapon fire and form change are ported. No personal playtest was
performed.

## Open

- Player 2 has no ported weapon fire or form-change cue yet (`LevelScene.StepSecondPlayer`: weapon firing is
  player-1 only), so the `0x7F` side of the weapon and form cues can only be tested once that exists.

## Implementation

- `WeaponSoundEvent` carries the owner entity (`PlayerUnit?`, default null). `LevelWeapons` resolves the
  firing body through `OwnerOfBody`, which `LevelScene` binds to `PlayerEntityOf` (the todo-225 pattern),
  at the empty-ammo (`gWeaponSlotUpdate.c:181`), low-ammo (`:186`) and fire-dispatch
  (`gWeaponFireDispatch.c:163`) emits. Call order unchanged.
- `MenuFlow`'s form-change event carries `Level.PlayerUnit` (`gUpdatePlayerEntity.c:264`).
- `LevelScene.PlayWeaponSound` is the shared `HandleWeaponSound` boundary of the desktop and Tizen hosts:
  one-shots with an owner play through `PlayEffectForOwner(effectId, (sbyte)owner.SlotC1)`, loop refreshes
  stay on `RefreshWeaponLoop`, ownerless cues stay on `PlayEffect`.
- Tests: `tests/FutureCop.Assets.Tests/WeaponOwnerCueSplitPanTests.cs` (6 `[RetailFact]`): P1 form/fire/
  empty/low cues record pan 0 with origin (0,0) and full volume in a CONFT split frame (spatial mode 2,
  stereo); the solo form cue and the ownerless session cue keep pan 0x40. Targeted mutations dropping each
  owner (the MenuFlow form event, each LevelWeapons emit, PlayWeaponSound's owner branch) turned the
  corresponding tests red with pan 64; restored byte-identically, rebuilt, green.
