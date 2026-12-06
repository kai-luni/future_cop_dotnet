## Problem

The retirement horn plays even when retail would suppress it. Retail stays silent when the
retiring player's state block has `+0xDE` set, which the sinking-surface effect writes. The port
reads a separate field that only tests write, so a player who retires while sinking still hears
horn `0x18`.

## Evidence

- Retail gate: `gSignalFirstTeamRetirement.c:43-45`:
  `if (*(u8 *)(*(u8 **)(arg0 + 0xAC) + 0xDE) == 0) gPlayPositionalSoundEffect(0x18, 0, 0, -1)`.
- Retail writer: `gApplyPlayerSurfaceEffect.c:178` `p->unkDE = 1` (with `p = arg0->unkAC`).
- Port reader: `LevelScene.OnFirstTeamRetirement`, `src/FutureCop.View/LevelScene.cs:2122`
  `if (unit.RetireHornGateDE != 0) return;`, with the field declared at
  `src/FutureCop.Game/PlayerUnit.cs:134`.
- `git grep -n RetireHornGateDE -- src tools` finds only the declaration and the reader. The only
  writes are in `tests/FutureCop.Assets.Tests/RetirementHornTests.cs:91,93`.
- The port already has the retail writer as `MechBody.Grab` (`src/FutureCop.Game/Mech/MechBody.cs:104`,
  set at `src/FutureCop.Game/Mech/MechWalker.cs:208`). Found by the PR #53 review (finding 1); the
  open item was dropped when todo 132 was deleted.

## Task

Read the horn gate from the walker's `+0xDE` byte (`MechBody.Grab`) and remove the duplicate
`RetireHornGateDE` field, or make it an alias for that byte. Keep the C line mapping in the
comments.

## Acceptance

- A regression test puts the player on a sinking surface through the production walker path,
  so that `MechWalker` sets `Grab`. It then retires the player as the team's first retirement and
  asserts that no `0x18` reaches the mixer. A control test without the surface still plays the
  horn once. The test fails when the gate is reverted to the unwritten field.
- `git grep RetireHornGateDE -- src tests` is empty, or shows only an alias of the walker byte.
- Full retail suite green.

Related: 85 (positional world SFX).
