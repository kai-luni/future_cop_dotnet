## Problem

The kind-7 retirement effect spawned when the player mech dies is drawn for a hard-coded lifetime
(`DeathEffectLifetime = 0x3C` in `src/FutureCop.View/LevelScene.cs`) because the effect handler was
not identified. If the original ages that effect by a record word or by its own handler counter, the
port's explosion ends too early or too late.

## Evidence

- Retail spawn: `gRetirePlayerUnit.c:97-115` spawns a kind-7 effect through `func_80058C3C`; the
  spawned object's handler comes from the effect table, and the cited handler slot
  `D_80036E6C` is not decompiled in the reference checkout.
- Port: `PlayerDeathEffect` plus `DeathEffectLifetime` in `src/FutureCop.View/LevelScene.cs`
  (added with todo 87); the value is a viewer constant, not derived from data or code.

## Task

Identify the handler behind the kind-7 effect (`func_80058C3C` call site, effect-table entry at
`D_80036E6C`) and determine how its lifetime ends: a record word, a fixed frame count in the
handler, or a flag set by the same retire path. Replace the port constant with that source, or
document with the address why the constant is right.

## Acceptance

- The handler is named with file and address, and its termination condition is quoted (line plus the
  field or counter it tests).
- The port derives the lifetime from that source; a test pins the frame at which the effect is gone
  and fails if the lifetime is shortened or lengthened arbitrarily.
- If the handler cannot be reached, record the exact search forms used (address greps, computed
  offsets, table walk) and the empty result, so the next attempt starts from the evidence.
