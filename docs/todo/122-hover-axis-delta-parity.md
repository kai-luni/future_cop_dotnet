## Problem

`MechWalker.AxisDelta` is the port of `gBuildHoverMovementVector` (`func_800537D0`) and is called by
both the walker tick and the hover tick, yet no port test drives it. The lane turn, the 181/256
direction mix and the sign rules exist only in code, so a wrong shift silently changes the hover
thrust vector.

## Evidence

- PS1: `src/game/gameplay-ai/gBuildHoverMovementVector.c:38` `gBuildHoverMovementVector`
  (`__asm__("func_800537D0")`). Zero magnitude writes `a3[0] = a3[2] = 0`; `a2 != 0` replaces the
  source pair with `(A8, -A0)`; otherwise `a4 != 0` scales the magnitude by 181/256 with the
  round-toward-zero `+0xFF` fix-up and picks `(A0+A8, A8-A0)` or the mirrored pair from the sign and
  `a4`; the outputs are `(t*mag)>>16` and `(a1*mag)>>16`. `func_80053730` (2P separation) runs last.
- C suite: `tests/host/leaf_systems_harness.c:1771`, marker `@leaf 800537D0`. Fixtures use
  `fieldA0 = 0x10000`, `fieldA8 = 0x20000` and assert: zero magnitude clears both words,
  `0x8000` gives `(0x8000, 0x10000)`, lane 1 gives `(0x10000, -0x8000)`, `0x200` with `a4 == 1`
  gives `(1086, 362)` (`362 = (0x200*181)>>8`), `a4 == 2` mirrors it to `(-362, 1086)`, negative
  magnitudes flip both components.
- Port: `src/FutureCop.Game/Mech/MechWalker.cs:86` `AxisDelta(MechBody, speed, lane, delta,
  direction)`. Callers: `src/FutureCop.Game/Mech/MechWalker.cs:24` and
  `src/FutureCop.Game/Mech/MechHover.cs:136`.
- Missing-test proof, from the port root: `git grep -n -w 'AxisDelta' -- tests` exits 1 with no
  output; `git grep -n -w 'gBuildHoverMovementVector' -- tests` likewise exits 1. The address
  `800537D0` appears only in a doc comment at `src/FutureCop.Game/Mech/MechWalker.cs:80`.

## Task

Add `HoverAxisDeltaParityTests` that applies the `leaf_systems` hover fixture to `AxisDelta` with a
`MechBody` whose `AxisX`/`AxisZ` are `0x10000`/`0x20000` (16.16). Keep the original symbol and
address in the comment. Cover all four branches plus the negative magnitude cases; the two-player
separation step (`func_80053730`) is out of scope and stays a documented exclusion.

## Acceptance

- Every C fixture value above is reproduced exactly, including the mirrored pairs and the
  `(0x200*181)>>8 = 362` scaling.
- Dropping the `+0xFF` round-toward-zero fix-up, the lane swap or one of the two sign branches makes
  a case fail.
- `dotnet test ... --filter 'FullyQualifiedName~HoverAxisDeltaParityTests'` passes without skips; the
  existing mech-walk golden vectors stay unchanged.
