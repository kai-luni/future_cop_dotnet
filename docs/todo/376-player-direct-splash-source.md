Status: OPEN — player direct shots carry their companion source on contact, but map and leash retirement do not deliver their retail splash.

## Problem and evidence

`gWeaponFireDispatch.c:230-239` passes the firing player's type-0x12 companion to
`gSpawnDirectShot`. `gProjectileInit.c:225-231` snapshots the pointer and runtime id, and
`gGuidedProjectileUpdate.c:348-351` clears a stale pointer on message 6. Message 4 in
`gHandleDirectShotProjectile.c:163-174` passes that pointer to the radial hit, including when the
mover marks the projectile dead on map collision (`gGuidedProjectileUpdate.c:536-550`) or leash
exit (`:434-436`). The player recipient stores the live source id
(`gHandlePlayerEntityMsg.c:105-115`, `gApplyPlayerHitDamage.c:84-86`); the other player's kill
statistic is updated on deferred retirement (`gRetirePlayerUnit.c:117-130`).

The contact path now snapshots the companion and id on the actual player shot, validates the link
on flight and deferred-contact message 6, and delivers it on message 4. A production-fired lethal
contact splash checks the source and next-pass kill credit; separate recycled-link tests and mutations
cover the two update phases. A null source yields word 0 (`gApplyRadialContactDamage.c:76-87`).

The port's flying direct `Shot` is not a live entity: `LevelWeapons.AdvanceShots` drops an expired
shot directly, and it does not perform the retail direct-shot map ray. Thus map/leash retirement
never constructs the `ProjectileContact` that carries the blast. This affects the message-4 blast
itself as well as its source and kill credit; it is not fixed by the contact-path regression.

## Acceptance

- Implement the actual direct-shot map and leash death and deferred message-4 path with the retail
  position, ordering and spawn-time source snapshot; clear stale links at the retail boundary.
- Exercise production-fired map and leash impacts with a non-vacuous blast and two-player credit,
  and mutation-test each carrier and the source link. Preserve contact and null-source behavior.
- Verify against C, focused and full Retail suites, and the separate gameplay check.
