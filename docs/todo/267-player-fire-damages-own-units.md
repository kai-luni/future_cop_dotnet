## Problem
Kai's window playtest at delivery head `6215228b795f6e613273c07262364393ac88aac4` (package 1215):
the player can destroy their own Csac tanks and their own turrets with their own fire. Reported
2026-12-14 as a follow-up todo for the next package. The observation is not yet pinned to a
mission, a weapon slot or a target record, and the retail rule that prevents own damage has not
been located in the C yet.

## Evidence
- **Report.** Personal playtest of PR #71 at `6215228b795f6e613273c07262364393ac88aac4`: own tanks
  and own turrets go down under the player's own shots. First task is to capture mission, player
  slot, weapon slot and the target record of a reproduction.
- **Port, direct-hit path today.** The scene collision step delivers message 11 in pairs
  (`LevelScene.cs:3468-3469`); the base handler routes message 11 and 14 to
  `EntityLifecycle.ApplyBaseDamage` (`EntityLifecycle.cs:238`, `:249-280`), which subtracts the
  amount and never tests a team or owner. The player's source word is the player actor id ORed
  with `0x8000` (`LevelScene.cs:596-598`), so a hit from the player is indistinguishable from an
  enemy hit inside the damage routine itself.
- **Port, proximity paths today.** Both proximity loops already skip the owner's team
  (`LevelWeapons.cs:645`, comment `:308` in `gUpdateDomeFieldEffect.c` where the dome loop compares
  `cand->unk18` against `self->unk04->unk18`; `LevelWeapons.cs:1048`, comment `:170-176` in
  `gStepProjectileMotion.c`, comparison at `:182`), via
  `EntityCommandDispatch.TeamOf(candidate) == OwnerTeam`.
- **Working hypothesis, not established.** Those two loops being team-filtered and the
  `ApplyBaseDamage` routine having no team test is consistent with the report, but it does not
  prove which path delivered the damage Kai saw: the direct-hit causation is still unverified.
- **C, checked and clean of a team test.** `gApplyEntityBaseDamage.c` has no team gate;
  `gTestEntityPairCollision.c:91-100` delivers callback 11 only when `gTestPartPairHit` returns a
  nonzero part-hit, so a pair merely passing the flag test does not deliver damage;
  `gStepProjectileMotion.c:182` skips `o->unk18 == s1` only in the kind-15 proximity loop
  (`s1` is the owner's team byte set at `:170-176`, `0xFF` without an owner). No own-team filter
  for a direct projectile hit was found in these three files. Candidates to check next: the
  collision-class masks of the cell lists that feed `gProcessCellCollisionPairs`, the direct-shot
  projectile's own contact handler (`gHandleDirectShotProjectile.c`,
  `gHandleProjectileMessage.c`, `gHandleProjectileMsg.c`), the message-11 arm of the Csac/type-8
  and type-11 families, and the player's own collision bookkeeping
  (`gApplyPlayerCollisionImpulse.c`).

## Task
1. Reproduce in the port against retail data and pin the retail rule: which C function keeps own
   fire off own tanks, turrets and captured emplacements, and how it is expressed (team byte
   `+0x18`, collision-class mask, per-family message-11 arm, or a projectile contact filter).
2. Port exactly that rule on the production path found in step 1, leaving enemy fire, self-damage
   and the proximity loops unchanged.
3. Add a regression over retail records with an own unit and an enemy unit on the same shot path,
   plus the mutation proof.

## Acceptance
- Own Csac tank, own turret and own captured emplacement take no damage from the player's bullets
  or rockets, in the window and in the producing test; enemy units keep the exact damage they take
  today (no golden changes).
- The rule implemented is the one found in the C, cited by `file:line`, with no other behaviour
  change.
- Removing the ported filter turns the new test red; restoring the file byte-identically and
  rebuilding returns the full retail suite green.
