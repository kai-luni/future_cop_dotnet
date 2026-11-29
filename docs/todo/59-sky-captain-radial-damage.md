# Todo 59: Deliver radial damage to the Sky Captain

## Problem

An explosion can reach the Sky Captain without a direct projectile hit. Direct projectile contacts are handled by Todo 49, but the scene's Sky Captain target is outside the entity list used by the radial pass. The strategic-drone handler also omits the original player-source check for radial message 9.

## Evidence

- PS1 `27d24db`: `src/game/gameplay-ai/gHandleDirectShotProjectile.c:163-174` calls `gApplyRadialContactDamage` for an explosive impact. `gApplyRadialContactDamage.c:185-240` walks eligible effect-list recipients and sends message 9 with falloff. `gHandleStrategicDroneMessage.c:163-170,189-200` checks the message's attacker against the player before forwarding to the flyer/base handler.
- Port `740e7f1`: `src/FutureCop.Game/EntityLifecycle.cs:424-453` calls `RadialContactDamage.Apply`; `RadialContactDamage.cs:62-67,97-137` enumerates `world.Active` and dispatches message 9. `src/FutureCop.View/LevelSceneSkyCaptain.cs:947-950` documents that the drone is kept outside the scene entity list; `HandleDroneMessage` recognizes message 9 but has no `AreaHit` arm for identifying the attacker. `ExtraHitTargets` is consulted for direct projectile contact and direct beam damage (`LevelScene.cs:1359`, `LevelWeapons.cs:529-539`), not for radial delivery.
- Todo 42's shared broadcaster and its projectile/beam callers were delivered by PR #25 (`44f5341`); this is a recipient and message-routing gap, not a second implementation of radial falloff.

## Task

Trace the retail drone's effect-list membership through the scene cull, then make the live strategic drone an eligible radial recipient in the equivalent port cases, without double registration or double damage. Preserve the shared broadcaster's filters and falloff and match the strategic drone's player-source response.

## Acceptance

- A real gameplay projectile impact outside the drone's direct-contact volume but inside its blast radius reduces the live drone's HP by the PS1 falloff amount via exactly one message 9. The same test with the drone beyond the cutoff deals no damage.
- A player-sourced radial hit sets the strategic reaction to 5; a non-player source does not. Direct hits still work and drone rearm does not add a duplicate recipient.
