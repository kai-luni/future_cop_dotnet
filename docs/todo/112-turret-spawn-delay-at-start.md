## Problem

In Precinct Assault the enemy turrets only appear roughly twenty seconds after the round starts, so
the opening minute has no pressure and the base feels empty until the first push.

## Evidence

- Playtest finding: turrets show up roughly 20 s after the start.
- The port builds and shares turrets through `src/FutureCop.Game/EnemySpawnTable.cs` plus the
  army/turret code in `src/FutureCop.Game/EnemyEntities.cs` and `src/FutureCop.View/LevelSceneArmy.cs`;
  the build gate and any start-up delay live on that path.
- The original decides this in the army/builder scheduler. Candidate anchors: the builder tick
  (`gUpdateArmyBuilder` family), the turret build command in the RPNS mission scripts, and the
  initial-state block the level's script runs before the first frame.

## Task

Find where retail decides when the first turret exists, and separate "the script builds it" from "the
builder has credits/eligibility". Then compare with the port's opening frames. Do not guess a delay
value: quote the instruction or the initialised field that produces the timing, and name the script
command or the tick counter it runs on.

Search forms before claiming a negative: every writer of the turret slot/id words, the builder's cost
and cooldown fields, the mission script bytes that reference the turret ids, and computed offsets
(`addiu`/`lui`+`addu`) rather than the literal offset alone.

## Acceptance

- Retail timing proven with file and line: what creates the first turret, and what delays it.
- In the port's opening frames the first turret exists at the same tick as in retail, checked through
  the production spawn path and not by setting a timer in the test.
- Regression test fails if the delay is reintroduced.
