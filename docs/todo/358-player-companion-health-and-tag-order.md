## Problem

The player companion keeps its spawn health while the player takes damage, and a tag query answers from the player even though retail's companion carries the same tag and precedes the player in the entity list. This can change position and distance answers for scripts that query the player tag.

## Evidence

- Retail: `gApplyPlayerHealthDamage.c:101-103` stores the new player health and copies it to `object->unkDC->unk1C`. `gSpawnCompanionEntity.c:94-102` copies the player's tag to the companion; `gSpawnQueuedEntity.c:54-59` appends the spawned companion before the player's later queued work, and `gSendMessageByTag.c:44-46` answers from the first list entry with the tag.
- Port: `src/FutureCop.Game/PlayerUnit.cs:278-287` subtracts health without mirroring it to `ChildDC`; the co-op path at `:266-270` calls the other player's same non-mirroring helper. `src/FutureCop.View/LevelScene.cs:1490-1504` asks ordinary units first and players second, while `PlayerCompanionEntity.cs:9-12` keeps the companion outside `EntityWorld.Units`. `tests/FutureCop.Assets.Tests/BaseEntityReceiverQueryTests.cs:85-93` currently pins the player's answers for selectors 0-4, 7 and 8.
- `src/FutureCop.View/Shot.cs:115-116` still says the type-0x12 companion is not a port entity; `PlayerCompanionEntity` makes that clause false.
- Related pkg-1229 limits remain recorded: solo selector 5 throws because retail reads an unknown null-page word (`src/FutureCop.Game/EntityLifecycle.cs:337-398`), and the final review classified tag receivers of types 10, 12, 25, 27, 29, 31, 34 and 38 as unmodelled. No shipped effect is known for those limits.

## Task

Mirror player health to the companion on damage, after pinning healing and respawn behaviour from C. Ask the companion before its player in the message-12 tag path and update the receiver test to expect the companion's words. Remove only the false `Shot.cs` clause. Record solo selector 5 and the unmodelled receiver types as measured limits unless this work pins and implements them; do not guess the null-page word.

## Acceptance

- A production-path query on the player tag reaches the companion first and returns its health, group, team and position words; the co-op damage path mirrors both players correctly.
- Healing, respawn and retirement keep the companion's health and dead flags consistent with the cited C, with exact `file:line` evidence.
- Selector 5 and the unmodelled receiver list remain explicit recorded limits, not silent omissions.
- Regression tests with mutation proof: omit the health mirror or reorder the tag lookup, require the corresponding RED, restore byte-identically, force a clean rebuild and require GREEN.
- Kai's gameplay check when a visible gauge or script branch exposes the difference.
