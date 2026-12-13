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

Route: BLOCKED (package 1213, base 1873c7a, re-checked on 93e28b3). The damage acceptance is
delivered; the launch/range acceptance cannot be proven retail-faithful from the disc image. The
break site is confirmed down to the delay slots and the exception chain is now traced past the game's
own handler, but the two facts that decide the launch vector are kernel/hardware facts.
No production code changed.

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
  0x8005E8F8/0x8005E904 site cited in the `GrenadeSlot3Tests` / `LobMotion.Divu` comments
  is the POSITIVE rescale, reached only when v2 > 0; it is not the site
  this record hits. The conclusion (a guarded zero `divu` -> `break 7`) is unchanged.
- Exception chain, read to the end (evidence: `build/us/main_extra.s` 0x800768C4-0x80076A28 and
  0x80077340-0x800773D4; `src/game/platform/gInstallExceptionVectorHook.c`,
  `gDrawExceptionScreenAndHalt.c`). The game's own handler at 0x800768C4 routes ExcCode 0 (interrupt),
  9 (Bp) and 8 (syscall) to the short path at 0x800769FC (`beqz` at 0x800768F8, `xori 0x9` at
  0x80076900, `xori 0x8` at 0x8007690C), which restores `$at` and `$v0` from `D_800A6E38` and then
  falls through into `D_80076A0C` - the eight saved words of the original vector
  (0x80076A0C-0x80076A28, written by `func_80077340` before it writes the
  `lui $k0,0x8007/ori $k0,$k0,0x68C4/jr $k0/nop` trampoline at 0x80-0x8C). Only the remaining
  exception codes reach the endless register dump: it saves the whole file plus EPC/Status/Cause and
  calls `func_800773D8` (`jal` at 0x800769F4, the unit of `gDrawExceptionScreenAndHalt.c`). A break is
  therefore deliberately passed through to the kernel, never to the game's own crash screen. But the
  installer is dead code: there is no `jal func_80077340` anywhere in `build/us/main_extra.s`, and
  `analysis/analysis.json` marks `func_80077340` and `func_800772E0` unreachable with
  `address_taken: false`. Retail runs the BIOS handler at 0x80000080, so the continuation after
  `break 7` is kernel-side either way.
- What the image does carry of that side: only the PSY-Q thunks B0(0x17)/B0(0x18)/B0(0x19) at
  0x80091B60/0x80091B70/0x80091B80 ("PSY-Q kernel dispatch thunk" in `analysis/analysis.json`), which
  the game calls on its IRQ path (`gDispatchIrqs.c:66`, `gInitIrqSubsystem.c:78`,
  `gRestartIrqSubsys.c:60`). Their bodies are BIOS code, i.e. not on the disc.
- The trap is a hot path, not a corner: both lob callers aim at a body-local point -
  `gWeaponFireDispatch.c:141-151` takes `posB` from the lock block `state + 0x6C` (`+0x5C` centre) or,
  without a lock, `posA + owner` axis, and `gFireEntityWeapon.c:383` passes the firer's own
  `(u8 *)s1 + 0x5C`. With the shipped words (4096 `<< 4`, 0xC00 `<< 4`) the planar length stays under
  0x15555, so unlocked slot-3 shots and locked ones closer than 0x15555 reach the guarded zero.
- Both surviving readings measured against the port's arithmetic with the retail words and
  dy = -lift (scratch run of `LobMotion.Solve`): LO = 0xFFFFFFFF gives velocity
  (19660800, 0, 0); LO = the dividend 0x80000000 gives (65536, 0, 0). The elevation is 0 in both, so
  the port's flat *direction* is insensitive to the value left in LO; the step magnitude differs by
  300x. What stays open is whether the console resumes past the break at all.
- Missing evidence: whether retail resumes at EPC+4 and which value `mflo $v0` at 0x8005E8BC then
  reads. Resolution needs a BIOS-level reference for Bp or an emulator/hardware capture of an
  unmodified retail launch (solver inputs, exception entry/resume, velocity, first flight positions).
  Do not guess the trajectory.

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
- Missing piece 1 (kernel): after the Bp exception, does the console resume at EPC+4 (0x8005E8BC,
  `mflo $v0`) or return to the `break` at 0x8005E8B8? The exe loads at 0x80010000, 0x80000080 and
  0x80000180 occur nowhere in the disassembly (the only `D_80000004` uses, at 0x80096554/0x800965AC
  and 0x8009C3B0, are the kseg0 base constant), and the game's own vector installer
  `func_80077340` has no caller, so the handler is the BIOS's and its Bp exit is not on the disc.
- Missing piece 2 (hardware): which value a zero-divisor `divu` leaves in LO on the R3000A
  (0xFFFFFFFF as `LobMotion.Divu` assumes, or the dividend), and whether a kernel handler written in
  C preserves LO up to `mflo $v0` at 0x8005E8BC. Neither repository documents it; QEMU-user
  (`tests/host/leaf_render_harness.c:40`, "qemu-user returns the dividend for x / 0") is not console
  evidence.
- Checked and unable to decide it: the two port conventions disagree (`LobMotion.Divu` continues with
  -1, `CameraGroundAnchor` raises before the store), `git grep -n "break 7"` in the PS1 repository
  finds only two unrelated comments (`gDrawGlowDiscEffect.c:133`, `gEmitRayBurst.c:76`), and no host
  leaf suite covers `func_8005E624`.
- Stale comments left untouched by this docs-only route: `src/FutureCop.Game/LobMotion.cs:158` and
  `tests/FutureCop.Assets.Tests/GrenadeSlot3Tests.cs:128` still name 0x8005E8F8/0x8005E904 (the
  positive rescale, `v2 > 0`) as the reached site; this record reaches 0x8005E8AC/0x8005E8B8.
- Next step: a BIOS-level reference for Bp, or an emulator/hardware capture of an unmodified retail
  slot-3 launch recording EPC after the exception, LO at 0x8005E8BC and the first flight positions.
  Then either the reached site keeps the current flat launch or the launch vector changes. Do not
  guess it before that. Until then the launch test in `GrenadeSlot3Tests` is a port-level
  characterisation, not retail parity.
- The playtest question "flies far, never damages" is answered for the no-arc branch of the
  trajectory only; the elevation branch above stays unverified.
