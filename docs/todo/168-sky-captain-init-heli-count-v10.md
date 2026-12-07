## Problem

When the Sky Captain is spawned at a low strategy level, the port zeroes his helicopter count
(`+0x78`, session word 30). Retail leaves that word unchanged. The case is latent at the default level.

## Evidence

- C: `gInitStrategicDrone.c:212-214` first zeroes `((s32 *)gGameSession)[0x2C..0x37]` (bytes
  `0xB0-0xDF`, which includes `unkB0[0]`/`unkB0[1]`). `:216-228` then sets
  `v = min(10, (rng & 3) + 9 - unk4C)` and writes `unkB0[0] = unk74 = v`. It writes
  `unkB0[1] = unk78 = 10 - v` only `if (v < 10)`. With `v == 10`, `+0xB4` therefore stays 0 (from the
  clear) and `+0x78` keeps its previous value.
- Port: `src/FutureCop.View/LevelSceneSkyCaptain.cs:502` writes
  `Economy.F78 = Economy.FB4 = 10 - Economy.F74` (with `Difficulty` standing for `unk4C`) and does not
  check `v < 10`. `FB4 = 0` at `v == 10` already matches the C; only `F78 = 0` is wrong.
- Reachability: `v == 10` needs `unk4C <= 2` (rng max 3 + 9 - unk4C >= 10). Since todo 159, `F78` is
  session word 30, so the old value is the script-visible session word.
- Found in the review of PR #54 (fc-opus-expert at `9f064b8`; the `+0xB4` detail was corrected in
  round 2 at `acaf6d4`).

## Task

Guard only the `F78` write with `v < 10`. Keep `FB4 = 10 - v` (0 at `v == 10`, as after the C clear)
and the `v >= 11` clamp. Do not leave a stale `FB4`.

## Acceptance

- A test sets the strategy level and RNG so that `v == 10`. It asserts `F74 == FB0 == 10`,
  `FB4 == 0`, and that `F78` (session word 30) keeps its pre-spawn value. It also asserts that `v < 10`
  still writes `F78 == FB4 == 10 - v`. The test fails without the guard.
- Full retail suite green.
