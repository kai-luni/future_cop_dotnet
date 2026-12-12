## Problem

Retail's non-positional sound call takes the owning player entity as its second argument, and in a
two-listener (split) frame with the stereo pan flag set the origin mix pans that cue by the owner's
`+0xC1` mode byte: mode 0 hard left, mode 1 hard right, anything else centred. Todo 220 ported that mix
(`SpatialSound.ComputeOrigin`, `SoundMixer.PlayEffectForOwner`) and wired it for the two cues that carry an
owner today - the player death sound and the gauge edge sound. Every other owner-carrying non-positional cue
still reaches the mixer without an owner and is therefore centre-panned in a split session:

- the spawn creation sound of the player-relative spawn types, which retail plays for the nearer player
  entity;
- the refused-transform cue `0x2A`, which retail plays with the player object itself as owner.

The reason is the seam shape, not the mix: `SpawnCreationSound.Emit` passes only a player *index* to its
`playNonPositional` callback, and `MechWorld.Sound` is `Action<int>`, so neither can hand an entity to
`PlayEffectForOwner`.

## Evidence

C, `src/game/platform/gPlayNonpositionalSoundEffect.c:37-47` - the second argument is forwarded unchanged to
`gPlaySpatialSoundBankSlot`:

```c
s32 gPlayNonpositionalSoundEffect(s32 id, s32 arg1)
{
    ...
    slot = gResolveSoundRecordIndex(id, gSoundIdTable, 0x45);
    if (slot != 0xFF) {
        handle = gPlaySpatialSoundBankSlot(handle, handle, slot, arg1, 1);   /* :45 */
    }
```

C, `src/game/platform/gPlaySpatialSoundBankSlot.c:79-85` - the fourth argument becomes the `extra` entity of
the attenuation mix: `gComputeSpatialSoundAttenuation(arg0, arg1, mix, arg3)`.

C, `src/game/platform/gComputeSpatialSoundAttenuation.c:69-87` - the non-positional origin branch reads that
entity:

```c
    if (x == 0 && z == 0) {
        mix->volume = gMusicVolume;
        if (gSoundSpatialMode == 2 && gSoundModeFlag != 0 && extra != 0) {
            switch (extra->data->mode) {
            case 0:
                mix->pan = 0;
                break;
            case 1:
                mix->pan = 127;
                break;
            default:
                mix->pan = 64;
                break;
            }
        } else {
            mix->pan = 64;
        }
        mix->flag = 1;
    }
```

(`:69-86`; the mode byte is `extra->data` at `+0xAC` plus `mode` at `+0xC1`, struct at `:25-32`.)

Owner-carrying call sites still unported:

- `src/game/gameplay-ai/gSpawnObjectFromTable.c:449-455` - two-player branch: `:451`
  `gPlayNonpositionalSoundEffect(object->soundId11, (s32)gPlayerEntities)` when the first player is nearer,
  `:453` the same with `gPlayerEntity2` in the `else if`; `:468` is the single-player call with
  `gPlayerEntities`. Only the entities within `0x1FFFF` get a call, and the second is only tried inside the
  `dist < dist2` arm.
- `src/game/gameplay-ai/gUpdatePlayerFormAndMotion.c:177-189`, call at `:182`:
  `gPlayNonpositionalSoundEffect(0x2A, (s32)obj)` inside the `flags & 0x2800000` block, where `obj` is the
  entity the player update drives (`arg0` of func_80055988, `:73`, `:144`): the refused-transform cue carries
  the transforming player object as its owner.

Port seams today:

- `src/FutureCop.Game/SpawnCreationSound.cs:64-66`: `Action<int, int> playNonPositional` - the two arguments
  are the sound id and the **player index** (`0` for `gPlayerEntities`, `1` for `gPlayerEntity2`, `:61-62`,
  `:89-90`, `:96`). No entity, no `+0xC1` byte.
- `src/FutureCop.View/LevelScene.cs:283-289`: the binding drops the index -
  `SpawnCreationSound.Emit(type, soundId, (x, y, z), players, MechWorld, second, (id, _) => PlayPlayerOneShot(id), PlayWorldSound);`
  - so the cue reaches `PlayPlayerOneShot(id)` (`:2553`), which calls `SfxMixer?.PlayEffect(effectId)`
  (centre pan, `SoundMixer.cs:230-237`).
- `src/FutureCop.Game/Mech/MechWorld.cs:99-100`: `public Action<int>? Sound { get; set; }`, invoked from
  `src/FutureCop.Game/Mech/MechPlayer.cs:43` (`world.Sound?.Invoke(RefusedSound)`), bound at
  `src/FutureCop.View/LevelScene.cs:2290` to the ownerless `PlayPlayerOneShot`.
- `SoundMixer.PlayEffectForOwner` (`src/FutureCop.Audio/SoundMixer.cs:252-260`) is reached only from
  `LevelScene.cs:2566`, i.e. from the death sound (`:2314`, `:2364`) and the gauge edge (`:2600-2606`).

## Task

Thread the owner through both seams so the cues reach `PlayEffectForOwner`:

1. Give `SpawnCreationSound.Emit`'s non-positional callback the owning player (or its pool slot), and bind it
   in `LevelScene.PlaySpawnCreationSound` to the player unit of that slot
   (`_secondPlayerUnit` / `_playerUnit`, `LevelScene.cs:83,127`, both carrying `SlotC1`,
   `PlayerUnit.cs:131`).
2. Give `MechWorld.Sound` the emitting unit, like `PlayerUnitHooks.Sound` already does (`LevelScene.cs:2314`),
   so the `0x2A` cue passes the transforming player to `PlayPlayerOneShot(id, owner)`.
3. Leave every ownerless cue centre-panned: `PlayEffect`, not `PlayEffectForOwner`.

## Acceptance

- Corrected acceptance (was: "A CONFT split-frame test where player 2 fires a player-relative spawn column
  (`0x3D..0x44` or `0x64..0x76`, `gSpawnObjectFromTable.c:430`) records the creation sound with pan `0x7F`
  through `SoundMixer`'s play log, and the same cue for player 1 records pan `0`."): retail never plays the
  creation cue with `gPlayerEntity2` as owner, so no pan `0x7F` can be recorded for it. A CONFT split-frame
  test pins what retail does with the distance-selected owner of a player-relative spawn column: when the
  second player is nearer to the spawn anchor (the case of a spawn fired next to player 2) no creation cue
  plays at all, and when player 1 is nearer and within `0x1FFFF` the cue carries `gPlayerEntities` and
  records pan `0`. Proof (C and asm agree): `gSpawnObjectFromTable.c:449-455`; `asm/us/main.s`
  `8003F078 slt $v0,$s0,$a0` / `8003F07C beqz $v0,.L8003F1A8` (dist in `$s0`, dist2 in `$a0`: skip unless
  `dist < dist2`), `8003F088 slt $v0,$v1,$s0` / `8003F08C beqz $v0,.L8003F15C` (`$v1 = 0x1FFFF`:
  `dist <= 0x1FFFF` goes to the `D_8009FA58` call at `8003F15C-8003F168`), `8003F090 slt $v0,$v1,$a0` /
  `8003F094 bnez $v0,.L8003F1A8` (skip when `dist2 > 0x1FFFF`), then `8003F09C-8003F0A8` loads
  `D_8009FA5C` (gPlayerEntity2) and `jal func_80046C84`. No other branch targets `8003F09C`, so that call
  needs `dist2 <= 0x1FFFF < dist < dist2` - impossible for any signed values.
- A split-frame test for the refused-transform cue `0x2A` records the owner's pan the same way.
- A cue without an owner (e.g. `PlayWorldSound` positional calls are unaffected; an ownerless
  `PlayPlayerOneShot`) still records pan `0x40`.
- Mutation 1: dropping the owner in the spawn seam turns the first test red. Mutation 2: dropping the owner
  in `MechWorld.Sound` turns the second red. Restore byte-identically, rebuild, and report the assets suite
  (and the Gpu suite if a rendering path changed) with 0 failed and 0 skipped.

## Open

- Answered (todo 225): both sites forward the player entity, so the pan byte is the slot byte
  `SlotC1` (info +0xC1) the death and gauge cues already read, and no extra dereference has to be
  modelled on the port side.
  - `gSpawnObjectFromTable.c:99` declares `gPlayerEntities` as `struct Player *` at `D_8009FA58`, and
    the same table's owner (`gInitPlayerUnit.c:59`, `struct Object *gPlayerEntities[]`; `:45` the
    state pointer at +0xAC; `:10-11` its `index` at +0xC1) shows `state + 0xC1 = index` is the slot
    the unit was registered at (`:189-190`, doc `:100` "The chosen slot goes to state +0xC1 and
    D_8009FA58[slot]"). `(s32)gPlayerEntities` (`:451`, `:468`) and `(s32)gPlayerEntity2` (`:453`)
    are therefore those entities, and their +0xAC -> +0xC1 byte is `PlayerUnit.SlotC1`.
  - `gUpdatePlayerFormAndMotion.c:182` passes `obj`, whose `+0xAC` is its `state` (`:50`) and whose
    `state+0xC1` lies in `padC1` (`:15-23`) - the same +0xAC -> +0xC1 chain
    `gComputeSpatialSoundAttenuation.c:72` reads, and the byte `gInitPlayerUnit` stores the slot in.
  Both seams now carry that entity, so the origin mix pans these cues by the owner's slot.
- Answered (todo 225 rework): the player-2 arm of the first acceptance bullet is unreachable in retail
  (proof under Acceptance), so the bullet was corrected. `OwnerCueSplitPanTests` pins both reachable
  outcomes on the split production path: `SpawnCreationCueIsSilentWhenTheSecondPlayerIsNearerInTheSplitFrame`
  (player 2 nearer: no cue) and `PlayerOneSpawnCreationCuePansHardLeftOfTheSplitMix` (player 1 nearer: pan 0).
- Answered (todo 225 rework): all 58 `jal func_80046C84` sites in 27 functions are enumerated and
  classified in `docs/todo/237-remaining-owner-carrying-nonpositional-cues.md`; the ported or unported
  sites that still lack their player owner are tracked there.
- The two-player arm of `gSpawnObjectFromTable.c:449-455` only tries `gPlayerEntity2` when
  `dist < dist2`, so an owner is not always available; the port keeps that asymmetry
  (`SpawnCreationSound.cs:85-91`) and the todo must not "fix" it.

## Status

IN_PROGRESS (task/1212b-225r). Every acceptance bullet, with bullet 1 corrected from the asm/C evidence above,
is proven on the split production path in `tests/FutureCop.Assets.Tests/OwnerCueSplitPanTests.cs`.
