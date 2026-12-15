## Problem

The enabled 2 PLAYER COOPERATIVE item falls through to “Not implemented” rather than initializing Crime War. This task ends at the setup handoff, not a playable campaign.

## Evidence

- Retail SLUS_007.39 has callback 0x8007A450 at 0x8009BC18. C `src/game/gameplay-ai/gSelectCrimeWar2P.c:44-65` and `tests/host/leaf_hw_free_a_harness.c:965` (@leaf 8007A450, `gSelectCrimeWar2P`) reset progress before the list callback, then request transition 4 with a one-shot rules movie. `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:401-404` routes that transition by player count.
- `src/FutureCop.Game/MainMenu.cs:8-12` enables index 1. `tools/FcMainMenu/MenuFlow.cs:178-199` handles only 3 and 4. `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:115-123,160-176` has the Crime War list builder but a Precinct-specific selector and briefing latch.
- `git grep -niE '8007A450|SelectCrimeWar2P\(' -- tests` returns no matches. `tests/golden/precinct-assault.vectors:21-22` starts at list setup; `HudLiveFeedTests.cs:194` cites the mode, not the menu action.

## Task

Port the guarded cooperative selector and consume its transition in MenuFlow. Reuse SetupCrimeWarMissionList (800776B8). Keep the rules latch separate from MultiBrf. Do not substitute a Precinct mission, implement movie decoding or claim downstream campaign support.

## Acceptance

- With CW/FE.MIS, Down then Enter from the initial selection reaches cooperative setup with players 2, split 0 and the Crime War list. Verify transition 4 at dispatch, both menu mode resets and progress reset before list setup; preserve the unlock-all override.
- The first request names `cwrules.wve` (retail executable string); re-entry clears the pending movie without requesting it again. A non-3 selector leaves state unchanged. Exercise the live menu and show the old index filter fails the test.

## Status

Delivered up to the setup handoff; every Acceptance bullet is proven by a test that runs the
production code path. Downstream Crime War support stays open (see `## Open`).

## Implementation

- `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs`: `SelectCrimeWar2P` (func_8007A450,
  `gSelectCrimeWar2P.c:44-65`, asm/main.s:123149-123183) — `action != 3` returns before any store;
  then `SavedCrimeWarProgress = 0`, `Session.Players = 2`, `Session.Split = 0`,
  `gAudioOptionsMenuMode` (0x800A377D) and `gCrimeWarHubMenuInputMode` (0x800A386D) are cleared,
  `CrimeWarProgress = 0` runs **before** `SetupCrimeWarMissionList` (func_800776B8,
  `gSetupCrimeWarMissionList.c:44-52`, which re-applies the unlock-all override), then
  `DeferredTransition = 4` and the one-shot `PendingMovie` from the new latch
  `CrimeWarRulesShown` (D_8009F3E7 gLayoutPointerFlagB, distinct from D_8009F3E6
  gLayoutPointerFlagA used for MultiBrf). `CrimeWarRulesMovieName = "cwrules.wve"` is D_80012088
  (verified in the disc image: file offset 0x2888).
- `tools/FcMainMenu/MenuFlow.cs`: main-menu accept covers entries 1/3/4, entry 1 dispatches
  `SelectCrimeWar2P(3)`; the pending movie is reported before the transition switch
  (gUpdateAndDrawFrontEndMenu.c:366-379, no decoder ported); transition 4 or 5 activates the
  player-setup descriptor of the session's player count (+0x0C, :401-404 / :405-413) with item
  mode 2 registered for two players (gSetupFrontEndMenus.c:171-179).
- `tests/FutureCop.Assets.Tests/MenuFlowTests.cs`: `NonConfirmSelectorLeavesCrimeWarStateUnchanged`,
  `ConfirmSelectorDispatchesTransitionFourAndRequestsTheRulesMovieOnce`,
  `CrimeWarRulesLatchIsSeparateFromThePrecinctAssaultBriefingLatch`,
  `UnlockAllFlagOutranksTheCrimeWarProgressReset`,
  `CooperativeEntryReachesTwoPlayerCrimeWarSetupFromTheLiveMenu`,
  `CooperativeReEntryDoesNotRequestTheRulesMovieAgain`. The two live tests drive `MenuFlow` with
  the real X11 keycodes against `build/disc/files/CW/FE.MIS`.

Measured mutations (each restored byte-identically, sha256 checked, rebuilt and re-run green:
`--filter "…~Cooperative|~CrimeWar|~NonConfirmSelector|~ConfirmSelector|~UnlockAllFlag"` gives
7 passed / 0 failed before and after, the seventh match being the existing
`PortraitPlaybackTests.CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel`):

| mutation | result |
| --- | --- |
| `Menu.SelectedIndex is 1 or 3 or 4` → `is 3 or 4` (old filter) | 2 failed / 5 passed |
| `pa.DeferredTransition is 4 or 5` → `== 5` (transition 4 unhandled) | 2 failed / 5 passed |
| rules latch guard `if (CrimeWarRulesShown == 0)` removed | 2 failed / 5 passed |
| `if (action != 3) return;` removed from the selector | 1 failed / 6 passed |
| `CrimeWarProgress = 0;` removed before `SetupCrimeWarMissionList()` | 1 failed / 6 passed |

Full suites at this head: Assets 5184 / 0 / 0 exit 0, Gpu 144 / 0 / 0 exit 0, `FcMainMenu` builds
with 0 warnings / 0 errors.

## Open

- No playable Crime War campaign: after the handoff the viewer reuses the Precinct Assault level
  start, and `MenuFlow.Panel` (MenuScreen.Hub) still lists the Precinct Assault mission names for a
  Crime War session even though the front end selects the 8-entry Crime War list — the list is
  selected, not drawn.
- `cwrules.wve` is requested (reported on stdout) but never decoded/played; movie playback is
  unported for every front-end movie, not just this one.
