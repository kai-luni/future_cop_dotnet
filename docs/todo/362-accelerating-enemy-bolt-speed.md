## Problem

An accelerating enemy bolt updates its live speed word but continues to integrate position with the constant launch `Scale`, so the shipped acceleration does not change its flight. The port comment records the mismatch but no board entry owned it.

## Evidence

Status: partial — pkg 1230 round-2 retains the enemy direct-shot message-4 blast semantics; its scene scheduling remains open (TODO 377), alongside radial ordering (TODO 375), direct player map/leash blast (TODO 376), Kai playtest and map-dead impact effects.

Carrier audit: `LevelEnemyFire.DetonateDirectShot` follows
`gHandleDirectShotProjectile.c:163-174` message 4; `DetonateLob` follows
`jtbl_80011380` message 4 and `gUpdateLinkedDamageSource.c:62-64`. These functions
implement message-4 blast semantics, but `LevelEnemyFire.Tick` runs after the deferred walk
in the production scene rather than within it; the scheduling and shared-list ordering gap is
recorded in TODO 377. Player direct-contact splash now carries the companion; map/leash
retirement remains open in TODO 376.

The same-frame direct/lob blast deferred-retirement regression remains green after the slot walk was
changed. `PlayerUnit` now runs the base countdown before restoring and applying the hit, per
`gHandlePlayerEntityMsg.c:105-116`; the scheduler-fired lob player-damage case and mutation evidence
are described in TODO 361. TODO 375 owns the remaining culled-table order and admission gap.

### Delivered at this head

`gSpawnDirectShot.c:92-99` initializes speed from the definition; the scaled
acceleration word is read from definition `+0x14`, and
`gGuidedProjectileUpdate.c:441-450,522-523` updates the live speed before
integrating direction times `delta * speed`. M2C key 2 raw `+0x12 = 0x1000`,
`+0x14 = 0x28` at definition offset `0x1c1aac` becomes speed word 13 and
acceleration 34 in the port; a live placed-turret test observes step speeds
43 then 60. C-derived ground and wall tests require message-4 retirement
before the pair sweep, and direct contact defers radial blast to message 4
on the following frame. `EnemyFireSceneTests.ArmyDirectShotDamagesAnEnemyTankButNotTheOwnerRecord`
now asserts that retail timing exactly: the contact-dead shot is still in
flight after the contact tick (`ShotCount` 1) and retired by the following
advance (`ShotCount` 0), per `gRunSoloSessionFrame.c:180-183`,
`gProcessDeferredEntityUpdates.c:59-60`, `gHandleDirectShotProjectile.c:144-155`,
`gRetireEntityBase.c:141` and `gBuildSingleViewObjectGrid.c:99`; mutating the
direct-shot tail to retire on contact makes the test RED (ShotCount 0 after
the contact tick), and the byte-identical restore (LevelEnemyFire.cs sha256
aee2df4a8e13eb3ae52878240c95eb813de64b7fb241dffbc492701346e5ff17 before and
after) rebuilds GREEN. Impact effects for map-dead enemy shots remain
unported; see TODO 361 for the owner-bank and effect caveats.

The M4A1 action-0x13 fixture injects requests and is not proof that a normal
scheduler reaches that action. JOKE and M4A1 calculations still use port
easing/normalization helpers, rather than independent goldens. A targeted
constant-launch-speed mutation makes the M2C live-shot test fail; after
byte-identical source restoration and a no-incremental rebuild it passes.
Kai's gameplay check is still open. The retirement-timing and blast-centre
pins added under TODO 361 rest partly on C-source reading plus disc census
rather than executed retail behavior; see the coverage caveats there.

### Merge with TODOs 357-358 (merge `1ac3281`)

The live-speed integrator, map ray, bounded leash and deferred detonation are unchanged and were
rechecked against `gGuidedProjectileUpdate.c:354-357,434-450,522-550`. The merge changed only the
contact callback order and removed the blast helpers' immediate player message 4 (TODO 357). No
shipped direct-shot definition has a zero or negative leash word (census of the 15 mission files), so
the port's unbounded-leash fallback is not reached on shipped data. The LevelEnemyFire.cs hash above
belongs to the pre-merge head.

Open: `LevelEnemyFire.Tick` fills the fallback player view's `Timer324` from `HitFlash31A`
(`+0x31A`), but `gFireEntityWeapon.c:246` and `gGuidedProjectileUpdate.c:483` read `+0x324`
(`DamageTimer324`, which the army views in `LevelSceneArmy.cs` use). Both merge parents already had
this; it was not changed here.

- Historical baseline: the port advanced `shot.Speed` but integrated with the constant launch `Scale`.
- Retail: `gStepProjectileMotion.c:247-265` handles a separate velocity-based projectile path; the direct enemy weapon source and integrator are pinned above.
- X1 counted 25 shipped direct-shot definitions with acceleration; this lead verification did not independently recount the disc records.
- The static-lob collision basis is a separate residual in TODO 363.

## Task

Pin the C source that accelerates the projectile velocity from the weapon definition, then make the enemy-fire integrator use that same velocity for position, direction and speed. Keep the launch `Scale` only where retail uses it. Exclude the static-lob query basis and player-weapon motion.

## Acceptance

- Exact C address, source line and disc definition field for the acceleration source, plus a production-path shot that visibly accelerates.
- Position, direction and speed agree with the cited retail integrator for the shipped accelerated definitions; no guessed velocity word.
- A regression test with mutation proof: restore the constant-scale integration and require RED, restore byte-identically, force a clean rebuild and require GREEN.
- Kai's gameplay check for an accelerated enemy bolt.
