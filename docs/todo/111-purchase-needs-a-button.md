## Problem

Buying at a purchase pad may be wrong in kind: the port spends credits as soon as the player stands
on the pad zone, and no purchase key is involved. The playtest impression is that the original asks
for a button press before it debits.

## Evidence

- Playtest finding: "kaufen kann so noch nicht richtig sein, ich bin mir einer million prozent
  sicher dass es da einen knopf zu kaufen geben muss".
- Earlier port-side analysis concluded pads fire on zone occupancy or contact, so no key was
  implemented (`docs/todo/78-purchase-pad-solo-frame-cite.md` and the pad work in
  `src/FutureCop.Game/PurchasePadSystem.cs`, `FireMapZone`, plus the pad triggers).
- The retail side has no decompiled file with "purchase" in its name; the pad behaviour lives in the
  map-zone trigger update and the HUD prompt draw, and the on-screen prompt text lives in the
  front-end data. That is why the previous conclusion was drawn from the trigger code alone.

## Task

Settle it from the original: read the pad's trigger update (the routine that owns the pad zone and
its session words) and the pad prompt draw path, and determine whether a key edge is required. Check
in this order: the pad's state/session words, the button masks read in that frame (`gTranslatePadButtons`
masks, `gInitPadMapping` mapping table), the prompt string that the HUD draws when standing on a
pad, and any `0x4C`/`0x4E`-style script command the pad script sends on a press. Quote the exact
address that consumes the key, or the exact address of the code that spends on zone entry, and say
which one the retail binary actually runs.

## Acceptance

- Verdict backed by addresses: either "zone entry spends credits" or "a key edge spends credits",
  with the consuming instruction and the prompt path named.
- The port matches that verdict, including the key edge (press, not hold) if one is required, and
  the prompt appears exactly when retail shows it.
- Regression test drives the production path for the chosen verdict (zone entry alone must not
  spend if a key is required, and the key must not spend twice) and fails if the gate is removed.

## Status (task/1205-111)

IN_PROGRESS — the key-edge verdict, the per-player port fix and the regression tests are delivered
locally on `task/1205-111`; the prompt-path acceptance is still open (no original draw path found).

## Implementation

- Verdict: a key edge spends credits, not zone entry. The gate rejects a type-1 player target while
  the contacted player's own control-block word is off the L1 press edge:
  `gTestMapZoneTrigger.c:102` (`other->ptrAC->unk40 != 0` before the script call at :106) and the
  `gTestEntityFieldMatch.c:110-125` sweep of each `D_8009FA58` entry's `unkAC->unk40` (check at :122).
- The word is the L1 special edge decoded per player entity: `gUpdatePlayerEntity.c` calls
  `gWeaponSlotInput` (`gWeaponSlotInput.c:60-65`, lock return at :61) which runs `gDecodeButtonEdge`
  (`gDecodeButtonEdge.c:43-55`: idle->press on a new down, press->held while down, held->released on
  up, else idle) from the translated pad word (L1 = `0x02000000`, `gMapPadButtons.c:71`).
- Port: `LevelScene.UpdatePlayerTarget(int, MechBody, WeaponInput)` gives each player target its own
  control-block decoder — P1 `_playerWeaponInput`, P2 the new `_secondPlayerWeaponInput` (special
  phase only, driven by `SecondHeldPadWord`, gated on `Frozen == 0` like the retail lock return).
  `CaptureObjective.IsSpecialActionBlocked(phase) => phase != WeaponInput.PhasePressed`. Frame order
  preserved: the pad scan (`RunMapZoneTriggers`, 800271A4.c:181) runs before the decode
  (`RunEntityWorldTick`, :183), so the edge is read on the following frame.
- Tests: new `PurchasePadInputEdgeTests` (P1 and P2; no input / press / held / second press) drives
  the live frame and the live pad-word translation. Mutation proof: removing the gate kills both
  tests; restoring the shared-input bug kills the P2 test only. `PadScoreBankTests` (4) and
  `PositionalWorldSoundTests` (2) now drive the real translated pad word instead of `PadButtons.None`;
  assertions retained, none weakened. `PurchasePathTests`/`LevelSceneMapZoneTargetTests` P2 arms route
  their word through `SecondHeldPadWord`. Full `FutureCop.Assets.Tests`: 4203 passed / 0 failed /
  0 skipped.
- One-shot note: pads 47/53 run the dreadnought buy scripts (pool `0x63F`/`0x67F`, latch
  `ScriptVars[18]`/`[20]`). A later fresh press edge re-triggers the pad (the input gate passed) but
  the script denies it (sfx 73) until the bought unit retires
  (`docs/precinct-assault-map-objects.md`, `PurchasePathTests.Cact14DreadnoughtPadsRearmWhenTheirBoughtUnitRetires`).

## Open

- Prompt path/timing: the acceptance still requires the prompt to appear exactly when retail shows it.
  No decompiled gameplay file mentions "purchase" and no pad prompt draw path was found (the
  status-line files are front-end only; the port draws wireframe pad markers in `LevelScene.PadMarkers`,
  not a retail prompt). Criterion unproven; nothing implemented for it.
- Live second controller is not integrated (`LevelScene.cs` port guard: "Only player port 0 is
  integrated"; FcMainMenu polls `players: 1`), so P2's own word is reachable from tests only via
  `SecondHeldPadWord`/`AttachSecondPlayer`. A device playtest of the P2 purchase remains open.
