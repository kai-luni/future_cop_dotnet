## Problem

When the player mech dies there is no explosion and no debris, and the frozen body stays
on screen for the whole respawn countdown. The retire hook exists in the model layer and
no view consumer is attached to it.

## Evidence

- Retail `gRetirePlayerUnit.c:97-115`: spawns a kind-7 effect (`func_80058C3C`), debris
  through `gSpawnTypeAtOwner` with columns 3 and 9, sound `0x41`, sets entity flags
  `0x800000` and `0xA5`, and starts a 1200/150 tick timer. The entity update freezes while
  `+0x318` counts down (`gUpdatePlayerEntity.c:227-236`), so the frozen simulation is
  correct - only the visuals and the body are missing.
- Port: `src/FutureCop.Game/PlayerUnit.cs:186-200` `Retire()` fires
  `hooks.Retired` (`:194`), but `LevelScene.cs:1163-1172` builds the hooks object and
  assigns only `Respawned`; `git grep -n "Retired\s*=" -- src tools` shows no assignment.
- `LevelScene.cs:1604` initialises the mech visibility flag to true and
  `git grep -n "DrawMech\s*="` finds only the `--no-mech` launch flag and tests, so the
  body is never hidden on death.

## Task

1. Assign `PlayerUnitHooks.Retired` in the walker wiring: spawn the retirement effect and
   the debris columns at the death position.
2. Hide the mech body while the unit is dead and show it again on respawn.

## Acceptance

- Killing the walker through the message path produces the explosion effect and debris
  once, and the body disappears until respawn.
- Regression test fails when the hook assignment or the visibility toggle is removed;
  full retail suite green.

## Open

- The death sound `0x41` is audio, tracked separately in `92`.
- Whether retail's flag `0x800000` also hides the corpse inside the asm-only submit
  function `func_800597C0` (`analysis/symbol_addrs.txt:970`) is unverified; the port may
  hide the body directly.
