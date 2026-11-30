## Problem

The mech's upper body and both weapon arms stay rigidly horizontal no matter what the
player aims at, so the mech never looks like it is tracking or shooting a target. Retail
acquires a lock-on target and slews the companion and arms toward it every frame.

## Evidence

- Retail: `gUpdatePlayerEntity.c:276-288` runs `gAcquirePlayerLockOnTarget`
  (`func_8006C34C`, `gAcquirePlayerLockOnTarget.c:51-68`) when `data->unk6C == 0`,
  `gSlewEntityAim` (`func_80057E40`, `gSlewEntityAim.c:107-226`) every frame, and
  `gUpdatePlayerTargetLock` (`func_8006C3E0`, `gUpdatePlayerTargetLock.c:53-80`) to
  validate or clear the target. `gWeaponSlotInput.c:68-70` cycles the target on a fire
  press.
- `gSlewEntityAim.c:128-191` clamps pitch to `-400..400` and yaw offset to `-128..128`
  toward `state->target->pos`, steps each by at most 24 units per call, builds the
  companion matrix with `gBuildRotationMatrix` and composes both arm matrices through
  `gUpdateTwoPartRig` (`func_80052D7C`, `gUpdateTwoPartRig.c:80-97`).
- Port: `src/FutureCop.Game/WeaponInput.cs:86-87` states the lock-on branch is a no-op
  ("the level has no target list"), and `PlayerAssembly.cs:86-90` builds
  `companionMatrix = Gte.Mat.Identity(anchor.X, anchor.Y, anchor.Z)` with zero pitch, yaw
  offset and roll.
- Note: the arm *model frames* and the recoil math are correct (verified against retail);
  this entry is only about the aim pose.

## Task

1. Port lock-on acquisition and per-frame validation against the live entity world.
2. Port the slew of `pitch`/`yawOffset` and feed the rotated companion matrix into the
   mech assembly before recoil and weapon advance.

## Acceptance

- Locking onto an elevated or off-axis target slews the arms at 24 units per frame within
  the clamps and returns to centre when the target is lost.
- Shots and beams originate from the slewed arm muzzle; regression test through the
  production frame path; full retail suite green.
