## Problem

The enemy weapon dispatcher can reach a lob-attack action whose spawn callback is unbound, and the port then throws `NotImplementedException`. X1 reported this on LAX2, M3A and OV; the final reviewer confirmed the throwing branch but did not replay a mission crash.

## Evidence

### Current candidate status: partial

The scene binds `OnSpawnLobShotArgs` and drains the real army and Sky Captain
requests into kind-7 projectiles. LAX2 record 22 and M3A turret 267 are
exercised from their production schedulers; OV record 330 exercises action
0x14 and four colocated newborn children. This does not establish every
shipped mission's normal-play reach. HK, JOKE, OVMP and SLIM were only a
records census. M3B records 27 and 357 start with scheduler flags `0x0100`
and `0x01A0` respectively, and OV record 455 starts with `0x0106`:
`gStepAttackScheduler.c:172` blocks firing on bit `0x100` until command
`0x1E` with a nonzero argument clears it (`gApplyAttackCommands.c:88-93`).
No such command has been demonstrated for those M3B records; their reach
is unproven, not established by their weapon definition.

`gRunSoloSessionFrame.c:180,182,192` and split-frame
`gRunSessionFrame.c:228,230,235` step message 6, process message 4 and only
then sweep pairs. Map-dead shots no longer deliver direct pair contacts;
contact-dead lobs take the next message-6 step before message-4 blast.
The C-derived direct ground/wall no-contact tests and a production M3A lob
contact test exercise these changes; a dedicated lob map-hit no-contact test
and an independently pinned next-step blast centre are still needed.

**Open fidelity gaps:** burst children still do not spawn their attached
`SecondaryColumn` effect (`gStepBurstProjectileMotion.c:173-175`); map-dead
lob impact effects are also absent (`gRetireEntityBase.c:131`). Missing
some enemy-shot effects predates this candidate. Retail selects the impact
bank from the projectile's live owner (`gGetEntitySpawnBank.c:47-64`), not
unconditionally bank 1. The current mission loader resolves OV `0xE2` and
M3B `0xDD` in bank 0 but not bank 1; the retail child call requests bank 1.
The loader's result is not by itself proof of the full retail loaded table.
Do not substitute a stationary effect or fabricate a bank record. Verify the
actual load path and attached-owner lifecycle before implementing and proving
both arms.

Some expectations remain calculated using port helpers: launch basis, rotation,
lob solve/lift/length, static-lob part grids, and JOKE/M4A1 easing/normalize.
They are not independent C/disc goldens. The weak former Part 3 was removed;
the OV colocated-child assertion fails when burst allocation is disabled.
Tests of M4A1 paths that inject requests remain adapter checks, not scheduler
reach evidence. Enemy action 9 jitter still lacks a production spawner binding;
definitions occur in LAX1, M2C, M3B and OV, but armed-record reach is unchecked.

`EnemyWorld.OnSpawnLobShot` and the never-cleared `LobShots` diagnostic remain
in `EnemyEntities.cs` (outside this rework's file scope); `EnemyShotView.Age`
remains exposed for existing tests. These are not claimed fixed. Kai's
playtest, full mission census, effect regressions and complete mutation proof
remain open.

- Historical baseline: before the candidate, `EnemyWeaponFire.cs` could reach an unbound lob callback. The current `OnSpawnLobShotArgs` binding is described above.
- Retail: `gWeaponFireDispatch.c:248-253` and `gFireEntityWeapon.c:260-267` call `gSpawnLobShot` (`func_8005E9E4`, `gSpawnLobShot.c:52-60`) for these actions.
- The X1 report names LAX2, M3A and OV as shipped missions with the throwing reach; this lead verification did not independently replay those mission binaries.
- Exact shipped definition bytes and normal-play reach remain to be pinned for the remaining census.

## Task

Census the shipped weapon definitions and mission records for actions 4 and 0x14, pin `gSpawnLobShot`, and bind the real production spawner or record a measured negative for each reported mission. Do not silently suppress the action or replace it with a different projectile.

## Acceptance

- Production-path evidence for every shipped mission that can select the lob action, with the exact record/definition offsets and callback binding.
- No `NotImplementedException` on a reachable production path; an unreachable reported mission needs a measured negative and its C/disc evidence.
- A regression test with mutation proof, plus Kai's gameplay check for the affected missions.
