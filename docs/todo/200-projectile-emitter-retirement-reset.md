## Problem

The periodic emitter unit test calls `RetireOwner` itself. It pins the stopped interval and eventual drain, but not the remaining reset fields or the scene transition when the owning shot disappears. A disconnected owner link could leave the kind-0x5E emitter running while those unit assertions still pass.

## Evidence

- C: `src/game/gameplay-ai/gRetireSpawnSlot.c:41-52` (`func_8003CA80`) sends message 7, resets `+0x04`, `+0x06`, `+0x07` and `+0x14`, and ORs the flags with 2. `tests/host/leaf_thirty_harness.c:609-639` (`@leaf 8003CA80`, `tests/host/leaf_thirty_test.sh`) checks those writes and preservation of other flag bits. `src/game/boot-frontend/gStepSpawnNodeTimers.c:131-141` selects retirement when the linked owner retires, and may additionally set bit 0.
- Port: `src/FutureCop.Game/PeriodicParticleEmitter.cs:575-592` maps the reset; `src/FutureCop.View/LevelWeapons.cs:1524-1542` calls it when the anchored shot is no longer live, from `src/FutureCop.View/LevelSceneParticles.cs:69-80`. `git grep -nE '8003CA80|gRetireSpawnSlot|RetireOwner|OwnerRetired' -- tests/FutureCop.Assets.Tests` points to `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs:452-484,674`, which call retirement directly. Todo 180 and PR #62 pin emitter placement and tracking while the shot is live; the PR's `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot` ends before the shot retires.

## Task

Extend the projectile fixture with a controlled, long-lived periodic emitter at the shipped weapon's secondary column. Spawn the shot and the anchored emitter through the real weapon fire path. Retire the shot through projectile advancement, then exercise the scene's synchronization without directly invoking `RetireOwner`. Seed distinguishing reset-field values after the fixture proves that the owner link exists. Test the drain branch (bit `0x1000` clear); do not add a callback interface solely to observe message 7, a no-op for this emitter.

## Acceptance

- Assert the exact anchored emitter is still live before the shot is retired and that synchronization sets its `Unk04 = -1`, `Unk06 = 0`, `Unk07 = -1`, `IntervalTicks = 0` and `Flags0F |= 2` without dropping an unrelated seeded flag bit. Check immediately after synchronization, before a further emitter tick can mask a missed reset.
- Removing the `SyncPeriodicEmitters` retirement call or replacing the flags OR with assignment fails the regression. Keep the existing direct drain/immediate-retire tests and cite `func_8003CA80`.
