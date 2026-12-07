## Problem

When the Sky Captain is spawned at a low strategy level, the port zeroes his helicopter count. Retail
leaves that word unchanged. The case is latent at the default level 4.

## Evidence

- C: `gInitStrategicDrone.c:216-228` sets `v = min(10, (rng & 3) + 9 - unk4C)`. It writes
  `unkB0[0] = unk74 = v`, and writes `unkB0[1]` and `unk78 = 10 - v` only `if (v < 10)`. With `v == 10`
  both words keep their previous values.
- Port: `src/FutureCop.View/LevelSceneSkyCaptain.cs:502` writes
  `Economy.F78 = Economy.FB4 = 10 - Economy.F74` without that check, so it stores 0 when `v == 10`.
- Reachability: `v == 10` needs `unk4C <= 2` (rng max 3 + 9 - unk4C >= 10). The scene default is
  `S4C = 4` (`LevelSceneSkyCaptain.cs:59`), so the case is latent until a lower strategy level is
  set. Since todo 159, `F78` is session word 30, so the old value is the script-visible session word.
- Found in the review of PR #54 (fc-opus-expert, head `9f064b8`).

## Task

Guard the `+0x78`/`+0xB4` write with `v < 10`, as in the C, keeping the `v >= 11` clamp.

## Acceptance

- A test sets the strategy level and RNG so that `v == 10`. It asserts that `F74 == FB0 == 10` and
  that `F78`/`FB4` (and session word 30) keep their pre-spawn values. It also asserts that `v < 10`
  still writes `10 - v`. The test fails without the guard.
- Full retail suite green.
