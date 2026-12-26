## Problem

A solo frame drops every button supplied for the second controller before the translator can merge its three permitted weapon actions into player one's controls. This is a defect at the frame input boundary, not a request for a second player or a new device backend.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_more_harness.c:705-716`, `test_input`, `@leaf 800576A8` (`gTranslatePadButtons` / `func_800576A8`) distinguishes two independent ports from solo `(0, 0x8E080000) -> 0x05400000`. `src/game/platform/gTranslatePadButtons.c:101-112` reads the second word only for one player.
- Under `src/game/boot-frontend/`, `gStepGameplayFrameTime.c:97` calls `gUpdateMappedPadWords.c:32-33` for both ports. `gMapPadButtons.c:48-80` polls the port (the call at `0x8001E62C` preserves a0; `gPollPadButtons.c:68-74`) and maps through the profile initialized by `gInitPadMapping.c:35-54`. In screen state 4, `src/game/gameplay-ai/gUpdatePlayerEntity.c:256-259,289-290` translates before `gWeaponSlotInput.c:55-80` in boot-frontend.
- Port `f5a7e9bf`: `tools/FcMainMenu/MenuFlow.cs:1583-1584,1632-1657` replaces the second input with `None` when `Level.SecondPlayer` is null. `src/FutureCop.Game/Mech/MechInput.cs:41-45,85-114,137-141` already implements the mapping and merge. `src/FutureCop.View/LevelWeapons.cs:496` feeds `src/FutureCop.Game/WeaponInput.cs:82-91`. The desktop call at `tools/FcMainMenu/Program.cs:147` and `tools/FcMainMenu.Tizen/TvLevelControl.cs:250` do not supply a second external pad; the finding concerns the existing input API.
- `git grep -inE '0x8e080000|0x05400000|externalButtons2|solo.*second pad|second pad.*solo' -- tests` returns no matches. `tests/golden/mech-input.vectors:33-37` covers helper merging, not the upstream discard. `tests/FutureCop.Assets.Tests/MenuFlowControllerPresetTests.cs:108-113` supplies P1 only; `AnimationStreamCueOwnerTests.cs:320-359` supplies P2 in split play.

## Task

Retain the second supplied button set through the normal per-port refresh in solo gameplay. Keep the existing translation and weapon phase logic authoritative. Do not bind new keys, mix analog motion, or change split-frame ownership.

## Acceptance

- Run `leaf_more_test.sh`. Load a firing-enabled solo level with default maps, a live walker and no P2. Through `MenuFlow.Advance`, supply neutral P1 and digital P2 Square + Cross + Circle + Down + Start. Verify mapped word `0x8E080000` and P1 translated word `0x05400000` before any action masking. Neither Down nor Start transfers.
- Check the three actions separately, release on the next frame and preserve concurrent P1 input. With a ready, stocked primary, P2 Square alone must reach P1's real slot-0 update and consume ammo. With two players, it must not fire P1; with no secondary input solo behavior must be unchanged. Do not set `HeldPadWord` in the fixture.
- Demonstrate red on the original discard, restore the fix byte-for-byte and rebuild green. Report host input availability separately from the frame test; do not claim a hardware playtest.

## Implementation

Attempt 1 (branch `task/1230-364-365`, base `c3804359649309bfbf7005b15a18ded4a6fb616d`).

### Production change

- `tools/FcMainMenu/MenuFlow.cs` (`Advance`): the per-port refresh no longer replaces the second
  supplied button set with `PadButtons.None` when `Level.SecondPlayer` is null. Both ports now
  refresh through `MechInput.RefreshPadWords` whatever the player count, matching
  `gUpdateMappedPadWords.c:31-36` (the unconditional `i < 2` loop over `gPadWords`) called from
  `gStepGameplayFrameTime.c:97`, and the solo merge of `gTranslatePadButtons.c:101-112`. With no
  secondary input the port-1 word is zero, so solo behavior is byte-identical to before; the split
  frame, the key bindings and the analog path are untouched.
- New read-only seam `MenuFlow.MappedPadWord(port)` (D_8009F7C0[port]) next to
  `ControllerPresetIndex`/`ControllerMapping`, so a test can observe the mapped word the production
  refresh built. No other seam was added; no fixture sets `HeldPadWord`.

### Tests

`tests/FutureCop.Assets.Tests/SoloSecondPadInputTests.cs` (5 `RetailFact`s, all through real
`MenuFlow.Advance` on the shipped CONFT loadout):

- `SoloAdvanceRetainsTheSecondPadWordAndMergesOnlyTheThreeWeaponActions`: neutral P1 plus digital
  P2 Square+Cross+Circle+Down+Start gives mapped word `0x8E080000` and translated P1 word
  `0x05400000` (the @leaf 800576A8 solo expectation of `leaf_more_harness.c:713-715`); Down
  (`0x80000000`) and Start (`0x00080000`) sit in the mapped word but do not transfer.
- `SoloSecondPadActionsTranslateSeparatelyReleaseAndKeepConcurrentP1Input`: each of Square, Cross,
  Circle alone carries only its own translated bit (`0x04000000`/`0x00400000`/`0x01000000`), the
  next-frame release drops the word to zero, and concurrent P1 Square + P2 Cross ORs to
  `0x04400000`.
- `SoloSecondPadSquareReachesTheRealSlotZeroUpdateAndConsumesAmmo`: P2 Square alone, held four
  frames, consumes P1's own slot-0 counter (`Level.Weapons.Slots`) and raises the slot-0 cue.
- `TwoPlayerSessionDoesNotFireP1FromTheSecondPad`: in the shipped 2P CONFT entry the split
  translate never merges the second word into P1 (`HeldPadWord` keeps no `PrimaryMask`, P1 ammo
  unchanged) while `SecondHeldPadWord` carries it and P2's own slot-0 counter drops.
- `SoloWithoutSecondaryInputKeepsTheOldBehavior`: with no second pad supplied the port-1 word is
  zero and the translated word is exactly the P1-only word.

### Mutation proof

- Fix `MenuFlow.cs` sha256 `5b8d6ddae5a5b44d3c036e362f65fffa0d10cb3ab316f9159a5cb8231a6f339a`.
- Mutation: the original discard (`twoPlayers ? HeldPadButtons2() | externalButtons2 :
  PadButtons.None`) restored, forced rebuild (`dotnet build --no-incremental`): the three
  solo-retention tests FAIL (retention/merge, separate actions, slot-0 ammo); the 2P guard and the
  no-secondary-input guard still pass, pinning the unchanged paths.
- Fix restored byte-identically (sha256 match), forced rebuild, 5/5 GREEN.

### C evidence (reference `b0b3084dbdc67f316ce746b6da90429d120397e7`, read-only)

- `leaf_more_test.sh` run with `OUT` redirected outside the reference: 53 functions, 276 checks,
  all PASS, including `func_800576A8` (4 checks) with the solo `(0, 0x8E080000) -> 0x05400000`
  case at `leaf_more_harness.c:713-715`.
- `gTranslatePadButtons.c:101-112` (solo merge of the three second-word bits),
  `gStepGameplayFrameTime.c:97` -> `gUpdateMappedPadWords.c:31-36` (both ports refresh whatever
  the player count) read directly at the pinned reference.

### Host input availability (no hardware claim)

The desktop host (`tools/FcMainMenu/Program.cs:147`) and the Tizen host
(`tools/FcMainMenu.Tizen/TvLevelControl.cs:250`) supply no second external pad; the retention is
verified through the `Advance(..., externalButtons2, externalPad2)` API path and the frame tests
above only. No hardware playtest is claimed.

## Status

Done at base `c3804359649309bfbf7005b15a18ded4a6fb616d` except Kai's gameplay check with a real
second pad. Full-suite counts are recorded in the delivery commit message; the Tizen host build
fails in this environment at the base too (Tizen SDK assemblies absent, 36 CS errors with and
without this change), so it is unverified here, not broken by this change.
