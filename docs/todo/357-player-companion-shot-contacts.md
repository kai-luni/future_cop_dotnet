## Problem

Enemy and rival fire can touch a player's companion, but the port offers only the player and ordinary active entities to its projectile contact passes. A bolt that overlaps only the companion should still reach the owner through the companion's message-11 forwarding, and one that overlaps both hulls should produce two owner hits in the pair sweep.

## Evidence

- Port: `src/FutureCop.View/LevelEnemyFire.cs:538-625` tests the player separately and then only `world.Active` plus `ExtraRadialRecipients`. `src/FutureCop.Game/PlayerUnit.cs:118-125` gives the companion a runtime id but does not add it to `EntityWorld.Units` or `Active`; `src/FutureCop.Game/PlayerCompanionEntity.cs:9-12` records that representation. `src/FutureCop.View/LevelScene.cs:4722-4758` adds only the rival to the player-weapon pass.
- Retail: `gHandleCompanionMessage.c:81-91` vetoes only the owner on message 10 and forwards messages 11 and 14 to the owning player. `gHandleDirectShotProjectile.c:127-143` rejects the shooter by masked record id and same-kind type-2 projectiles; it does not reject a companion.
- The same hit path has two further residuals. `gHandlePlayerHitMessage.c:82-94` reads the source from hit `+0x08`; `gApplyPlayerHitDamage.c:84-86` stores it when health goes below zero; `gRetirePlayerUnit.c:34-36,117-130` uses that `+0x8C` word for kill credit. The port creates an enemy-fire contact with `shot.ShooterRecordId ?? 0` at `LevelEnemyFire.cs:637-646`, and `PlayerUnit.Retire` at `PlayerUnit.cs:295-308` does not read `SourceUnitWord`.
- Retail queues the death message for the next deferred pass: `gProcessDeferredEntityUpdates.c:54-60`. `LevelEnemyFire.cs:648-657` sends message 4 in the same call.
- The final pkg-1229 reviewer logged 47 player hits in shipped fixtures and no companion overlap, so this divergence follows from the C but was not observed in those poses.

## Task

Offer each live companion to both projectile contact passes in list order with its own pair coordinate and message-10 check. Carry the actual enemy-fire source record into the contact and queue player message 4 through the deferred pass as retail does. Correct the nearby comments that justify the omission from the candidate-append gate. Do not change the companion health mirror or tag-query order; those belong to TODO 358.

## Acceptance

- Production-path evidence for enemy fire and player-weapon fire against a companion-only overlap, a player-only overlap and both hulls, with exact source, receiver, callback order and health before/after.
- The source word reaches the player's `+0x8C` storage and kill-credit reader, and message 4 is observed in the deferred pass rather than at the contact site.
- A regression test on the production path with mutation proof: disable the companion offer and the deferred/source arms separately, require RED, restore byte-identically, force a clean rebuild and require GREEN.
- Kai's gameplay check for enemy and rival fire against a two-player scene.
