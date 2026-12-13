## Problem

Weapon slot 3 of the default loadout (the grenade-like weapon) throws its projectile far past the
target and it never damages anything, so the weapon is useless in the port.

## Evidence

- Playtest finding: "guck dir mal waffe 3 an (standardaufwahl), das sind irgendwie granaten oder so,
  die fliegen aber einfach sehr weit weg und mache nie schaden".
- Weapons resolve their shots through `src/FutureCop.View/LevelWeapons.cs` and the fire dispatch in
  `src/FutureCop.Game/EnemyWeaponFire.cs` / the player shot path; a grenade that flies too far points
  at the launch speed/lifetime pair or the ground/contact test, and "never damages" points at the
  contact handler not being reached at all.
- Retail anchors: the weapon definition record for that slot (speed, lifetime, gravity, kind), the
  projectile step (`gStepProjectileMotion.c`), and the contact/damage resolution for its kind.

## Task

Identify the slot-3 definition in the retail table and port its speed, lifetime and gravity exactly,
then check the contact path for its projectile kind. Decide which of the two defects is real: a wrong
launch parameter, a missing ground/entity test, or a projectile kind that never reaches the damage
handler.

Search forms: the weapon id in the player loadout table and in the pad scripts that equip it, the
kind value in the spawn table, every writer of the projectile's speed/lifetime fields, and computed
offsets rather than the literal offset alone.

## Parity audit

- **.NET vs PS1 — damage cadence delivered; launch angle unresolved.** `GrenadeSlot3Tests` exercises the default loadout from input through flight and damage; the old “never damages” claim does not describe that path now. `gSpawnLobShot.c:97,110-113`, `gHandleProjectileMsg.c:185-187` and `gUpdateLinkedDamageSource.c:62-64` support the lift and per-frame radial call. The `break 7` trace below prevents treating the port's flat solution as a verified retail trajectory.
- **Resolution.** Capture an unmodified retail launch with a compatible PS1 BIOS/emulator trace: record solver inputs, exception entry/resume, velocity and first flight positions in order. Change only the proven discrepancy; do not infer gravity or move the radial damage to impact because the projectile looks like a grenade.
- **Reuse.** `radial-blast.vectors` (57 C cases), `shot-move.vectors` for motion components, and both `GrenadeSlot3Tests` for existing scene guards. None proves the console's divide-exception outcome.
- **New tests.** Once anchored to a real launch, pin the initial Y velocity, early positions and end reason in the production fire sequence; use the existing health/falloff checks to keep damage independent. Show a deliberate launch-solver mutation fails without changing the existing blast test.

## Acceptance

- Retail proof with file and line for the slot-3 parameters and for the code that resolves its
  impact into damage.
- In the port the projectile travels the same distance for the same launch and, on impact with an
  enemy, removes the same amount of health as in the C.
- Regression test drives the production fire path (launch, travel, impact) and fails if the speed,
  the lifetime or the impact handling is removed or changed back.

## Status

Route: BLOCKED (package 1213, base 1873c7a). The damage acceptance is delivered; the launch/range
acceptance cannot be proven retail-faithful from the disc image. No production code changed.

- Met — retail proof of the slot-3 parameters and the impact->damage code. Re-checked against the
  retail bytes of `PA/CONFT.MIS` (not just the prior note): registry id 0x20, tACT section 0x49,
  chunk @0x17C2AC, 0x44-byte record @0x17C2C8, half a / def @0x17C2CC, action 4. def+0x12 speed word
  = 4096 (0x1000), def+0x14 alt-speed = 0, def+0x16 arc word = 3072 (0xC00), def+0x0E damage word
  = 1638 -> 0x6660 after `<< 4`. Impact->damage: `gWeaponFireDispatch.c:248-254` -> `gSpawnLobShot`
  (`gSpawnLobShot.c:97,110-113`) -> kind-7 handler forwards message 6 (`gHandleProjectileMsg.c:185-187`)
  -> `gUpdateLinkedDamageSource.c:62-64` -> `gApplyRadialContactDamage` (func_800410BC).
- Met — damage parity. `GrenadeSlot3Tests.Slot3LobShotLiftsItsLaunchByTheModelRadiusAndLandsInsideTheRetailLeash`
  and `...BlastsOnEveryFlightFrameAndNeverAtTheRetirementPoint` both pass on the base with the retail
  disc (2 passed / 0 failed / 0 skipped). Lift, per-frame blast cadence and linear falloff are retail parity.
- Unmet / blocked — range parity ("travels the same distance for the same launch"). With the shipped
  speed word 4096, s1 = 0x12C0000, q = MUL16(s1,s1)>>1 = 0x2FC80000, 0x80000000/q = 2, so d truncates
  to 0/1 and s0 = v2 = 0 for every planar length up to ~0x15555 (the fire scene uses owner axis
  0x10000). The a0 rescale then divides by zero. Independent recomputation confirms the trap; a
  different speed/arc pair is NOT what the shipped record carries, so the re-check requested below
  does not remove it.
- Address correction (evidence: `build/us/main_extra.s`): for a0 > 0, v2 == 0 the `blez $v0` at
  0x8005E884 is taken to .L8005E894 -> .L8005E8A8, i.e. the NEGATIVE a0 rescale: `divu $zero,
  0x80000000, 0` at 0x8005E8AC, `bnez $v1` at 0x8005E8B0 fails, `break 7` at 0x8005E8B8. The
  0x8005E8F8/0x8005E904 site cited in the Open narrative (and in the `GrenadeSlot3Tests` /
  `LobMotion.Divu` comments) is the POSITIVE rescale, reached only when v2 > 0; it is not the site
  this record hits. The conclusion (a guarded zero `divu` -> `break 7`) is unchanged.
- Missing evidence: the retail outcome of `break 7` (trap / skip / resume, and the resulting launch
  velocity) cannot be reconstructed from the disc. The exe loads at 0x80010000; the exception vectors
  and kernel break dispatcher are BIOS-side, and the game's installed general-vector handler
  (0x800768C4) ExcCode-9 branch has no `rfe`/jump and its tail runs into the swapped scratch
  `D_80076A0C`. The port's `Divu` returning the hardware LO 0xFFFFFFFF (flat shot, elevation 0) is a
  port-level continuation, not a retail path. Resolution needs a BIOS-level reference, a documented
  console `break 7` behaviour, or an emulator/hardware capture of an unmodified retail launch (solver
  inputs, exception entry/resume, velocity, first flight positions). Do not guess the trajectory.
  Note: `CameraGroundAnchor` models its own `break 7` as a raised exception that aborts before the
  store — a separate port-level convention, not retail proof for this solver.

## Implementation

Delivered on `task/114-grenade` (merged as 446d68a / 75555f5):

- Descriptor words, verified along the production path: slot 3 is registry id 0x20, CONFT tACT 0x49
  half a, action 4 (`gWeaponFireDispatch.c:248-254` -> `gSpawnLobShot`, `func_8005E9E4`), which
  queues a kind-7 entity (handler `func_80036E6C`). The 0x44-byte record carries speed word 0x1000
  (+0x12) and arc word 0xC00 (+0x16); the radius word at +0x0E is 1638 -> 0x6660 after the `<< 4` of
  `gSpawnLobShot.c:97` (-> `gInitLinkedProjectile.c:134`, the +0xB0 word of
  `gUpdateLinkedDamageSource.c:62-64`).
- Launch lift: `gSpawnLobShot.c:110-111` raises the launch point by `(*p)->unk34->unk14 << 4`, the
  frame-0 collision radius of the projectile model - the same `lh +0x14 << 4` that `func_80013AF0`
  stores as the instance radius. The port starts the shot one lift above the arm muzzle and keeps the
  solver target at the unlifted muzzle plus the owner axis, the order of `:110-113`. Shipped model
  3DBB carries radius word 84, so the lift is 1344.
- Per-frame blast: the kind-7 handler passes every message 6 straight to
  `gUpdateLinkedDamageSource` (`gHandleProjectileMsg.c:185-187`), which with a positive radius word
  calls `gApplyRadialContactDamage` (`:62-64`, `func_800410BC`) with no contact or landing gate.
  Retail broadcasts message 6 once per frame before the world tick that moves the entities
  (`gRunSoloSessionFrame.c:180` vs `:183`), so the shot blasts on every frame of its flight at the
  position it still holds - including the launch point - and never at the point it is swept on. The
  port applies the same per-frame blast from the mover and leaves the message-4 retirement blast to
  the kind-0xF halves.
- Tests: `tests/FutureCop.Assets.Tests/GrenadeSlot3Tests.cs` drives pad ->
  `LevelScene.AdvanceSoloFrame` -> `LevelWeapons` and pins the lift, the launch direction, the 0x58000
  leash retirement, the blast cadence (exactly one hit on the launch point and on the second frame,
  none at the retirement point) and the linear falloff of `func_800410BC`.

## Open

- `gSolveLobVector` guards all seven of its `divu`s with `bnez` + `break 7`
  (`build/us/main_extra.s`: 0x8005E6E0/0x8005E6EC, 0x8005E730/0x8005E73C, 0x8005E770/0x8005E77C,
  0x8005E7B8/0x8005E7C4, 0x8005E7FC/0x8005E808, 0x8005E8AC/0x8005E8B8, 0x8005E8F8/0x8005E904). The
  shipped slot-3 record reaches a zero divisor: speed 4096 << 4 gives s1 = 0x12C0000, so
  q = MUL16(s1, s1) >> 1 = 0x2FC80000 and d = MULU16(0xC000, 0x80000000 / q) = 1, hence
  s0 = d / 2 = 0 and v2 = 0. The `a0 > 0` branch with v2 == 0 takes the `blez $v0` at 0x8005E884 to
  .L8005E894 -> .L8005E8A8 (the negative a0 rescale), so retail executes `divu $zero, 0x80000000, 0`
  at 0x8005E8AC, the `bnez $v1` at 0x8005E8B0 fails and retail runs `break 7` at 0x8005E8B8. (The
  0x8005E8F8/0x8005E904 site is the positive rescale, reached only when v2 > 0; an earlier draft of
  this note mislabelled the v2 == 0 path as .L8005E8E8 -> .L8005E8F4 / 0x8005E904.) The flat
  trajectory the port produces (elevation 0) comes from
  the port's `Divu` returning the hardware LO 0xFFFFFFFF for that trap, which is not a retail path.
- What retail does with that break is unresolved. Checked: the exe image starts at 0x80010000, so the
  exception vectors and the kernel break dispatcher are not part of the disc image; 0x80000180 does
  not occur anywhere in the disassembly and no code writes into the vector page (the only
  `D_80000004` uses, at 0x80096554/0x800965AC and 0x8009C3B0, are the kseg0 base constant). The game
  does install its own general vector at 0x80000080 at runtime: the block at 0x800772E0 copies 8 words from
  `D_80076A0C` into 0x80000080-0x8000009C and the block at 0x80077340 saves them there and writes
  `lui $k0,0x8007` / `ori $k0,$k0,0x68C4` / `jr $k0` / `nop` (0x80077380-0x800773B4), i.e. handler
  entry 0x800768C4 = `func_80076878 + 0x4C`. That handler stores the whole register file into
  `D_800A6E38`, reads Cause at 0x800768E0 and sends ExcCode 0/8/9 (interrupt, syscall, break) to the
  short path at 0x800769FC, which restores only $at and $v0. The remaining CP0 users are
  0x8008C9C0/0x8008C9E0 (Status interrupt mask), 0x800958A0 (CU2 enable) and 0x80095E6C/0x80095E84
  (EPC reads inside a library context-save block). There is no `rfe` and no jump in the ExcCode-9
  branch of the handler, and its tail at 0x80076A08 runs into the 8-word scratch `D_80076A0C` that
  the installer swaps with the vector, so the resume path after `break 7` cannot be reconstructed
  from the disc image.
- Next step: take the outcome from a BIOS-level reference (or a documented `break 7` behaviour for
  the console) and then decide whether the port should trap, skip the zero division or keep the flat
  shot. Do not guess the numbers: re-check the tACT 0x49 record (file 0x17C2CC, words +0x12/+0x16)
  against the fire dispatch and both `<< 4` sites first, since a different pair removes the trap
  entirely. Until then the launch test in `GrenadeSlot3Tests` is a port-level characterisation, not
  retail parity.
- The playtest question "flies far, never damages" is answered for the no-arc branch of the
  trajectory only; the elevation branch above stays unverified.
