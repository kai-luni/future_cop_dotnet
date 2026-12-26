## Problem

The enemy weapon dispatcher can reach a lob-attack action whose spawn callback is unbound, and the port then throws `NotImplementedException`. X1 reported this on LAX2, M3A and OV; the final reviewer confirmed the throwing branch but did not replay a mission crash.

## Evidence

- Port: `src/FutureCop.Game/EnemyWeaponFire.cs:120-123` selects the lob path for attack types 4/0x14 and calls `ThrowLob()` when `OnSpawnLobShot` is null. The same file at `:124-130` has the same shape for static and targeted shots.
- Retail: `gWeaponFireDispatch.c:248-253` and `gFireEntityWeapon.c:260-267` call `gSpawnLobShot` (`func_8005E9E4`, `gSpawnLobShot.c:52-60`) for these actions.
- The X1 report names LAX2, M3A and OV as shipped missions with the throwing reach; this lead verification did not independently replay those mission binaries.
- Not yet pinned: the exact shipped definition bytes and mission records that select the action, and whether every reported mission reaches the unbound callback in normal play.

## Task

Census the shipped weapon definitions and mission records for actions 4 and 0x14, pin `gSpawnLobShot`, and bind the real production spawner or record a measured negative for each reported mission. Do not silently suppress the action or replace it with a different projectile.

## Acceptance

- Production-path evidence for every shipped mission that can select the lob action, with the exact record/definition offsets and callback binding.
- No `NotImplementedException` on a reachable production path; an unreachable reported mission needs a measured negative and its C/disc evidence.
- A regression test with mutation proof, plus Kai's gameplay check for the affected missions.
