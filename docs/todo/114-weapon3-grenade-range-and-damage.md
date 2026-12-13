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

- **.NET vs PS1 — launch, flight and damage at parity in code.** The flat, far launch came from the
  port solving with the raw file speed word: retail's gRegistryLoad divides def + 0x12 by 300 when it
  caches the record (`gRegistryLoad.c:85-86` -> `gScaleRegistryObjectFields` ->
  `gScaleDefinitionSubrecordFields.c:33`), so the shipped 4096 is solved as 13. With 13 the solver
  never reaches its guarded zero `divu`; with 4096 the retail code would execute `break 7`.
- **Reuse.** `radial-blast.vectors` (57 C cases) for the falloff, `GrenadeSlot3Tests` for the
  production fire path, `LobAndBeamTests` for the solver goldens.

## Acceptance

- Retail proof with file and line for the slot-3 parameters and for the code that resolves its
  impact into damage.
- In the port the projectile travels the same distance for the same launch and, on impact with an
  enemy, removes the same amount of health as in the C.
- Regression test drives the production fire path (launch, travel, impact) and fails if the speed,
  the lifetime or the impact handling is removed or changed back.

## Status

Code acceptance met (`LobAndBeamTests.TheLobSolverMatchesTheRetailMachineCode`,
`TheRegistryHoldsTheSpeedWordDividedBy300`, both `GrenadeSlot3Tests`; fix on `task/1213-114x`);
only Kai's personal playtest remains.

Playtest checklist (`tools/FcMainMenu`):
- Mission: Precinct Assault (CONFT) or any zone with the Mortar Launcher equipped (the default
  special weapon, registry id 0x20).
- Fire it with `Circle` on a pad or key `C` on the keyboard
  (`tools/FcMainMenu/MenuFlow.cs:487-488`).
- Reload warning: until `docs/todo/254-weapon-definition-load-scaling.md` lands, `ReloadTicks` /
  `GapTicks` still carry the raw file words (32 ticks), so the mortar refires about every 6 frames
  instead of retail's 601 ticks (about 2 s; 254's field table). That cadence is the known
  divergence 254 removes, not a defect of this delivery: judge the arc, the landing and the damage,
  not the refire rate.
- Fire it once with no target lock, standing on open ground: the mortar must rise steeply,
  arc over and come down a short distance ahead along the facing direction (about 0x10F00
  position units in the CONFT test scene, well inside the 0x58000 maximum range), not shoot
  flat into the distance.
- Fire it at a locked enemy or turret a short way off: it must arc onto or near the target and
  damage it; enemies near its flight path take blast damage on every frame it passes.
- The game must not freeze or stall when firing (retail would lock up only for a degenerate aim
  point a few units away, which the port continues through - see Open).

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

Retail launch (package 1213, `task/1213-114x`):

- Root cause: `WeaponCatalog.ReadHalf` keeps the file word of def + 0x12 (4096), but retail's
  registry copy holds `(s16)def[0x12] / 300` = 13: `func_8006A918` calls `func_8006A898` on both
  halves (`gRegistryLoad.c:85-86`, asm 0x8006AA44-0x8006AA5C; half a = D_800A3344 + index * 0x54,
  half b + 0x20), and `func_800607B8` stores def + 0x12 / 300 (`gScaleDefinitionSubrecordFields.c:33`,
  asm 0x800607BC-0x800607E8). `gSpawnLobShot` reads that scaled word (`lh +0x06` of obj = def + 0x0C,
  `sll 4`, asm 0x8005EB44-0x8005EB50, `gSpawnLobShot.c:113`).
- Fix: `ShotDefinition.RegistrySpeedWord` (the /300 rule) and `LevelWeapons.SpawnKind15` solving with
  `RegistrySpeedWord << 4` for the kind-7 lob actions 4/0x14. The arc word def + 0x16 is not
  rescaled at load. Action 9 keeps the file word for now (see Open).
- Evidence beyond the C: the unmodified `func_8005E624` machine code of SLUS_007.39, run instruction
  by instruction in a scratch interpreter (GTE only LZCS/LZCR, used by `func_80095900`), gives for
  the production call of `GrenadeSlot3Tests` (lifted muzzle -> muzzle + facing axis, arc 0xC000)
  velocity (28821, 55344, -354) with angle 13 << 4 and `break 7` at 0x8005E8B8 with 4096 << 4.
  `LobMotion.Solve` matched the machine code on 302/302 further non-trapping vectors.
- Retail outcome of the `break 7` itself: nothing in the game catches it (`func_80077340`, the
  installer of the game's vector hook, has no caller), and the retail kernel treats BRK as an
  unresolved exception - DeliverEvent(F0000010h, 1000h), then SystemErrorUnresolvedException,
  an endless self-jump (psx-spx, BIOS "BREAK-Functions" and "BRK(1C00h) Division by zero"; same
  behaviour in the OpenBIOS reimplementation, `syscallVerifier`). No resume at EPC + 4, so the
  LO value after a zero `divu` never matters. The port's `LobMotion.Divu` continuation is now
  labelled a deviation.
- Result in the scene: a steep lob (first step +906 in y), apex and fall under
  `gStepBurstProjectileMotion.c:136-143`, end on the floor-testing ray (`:144-149`, pre-step
  position kept) about 0x10F00 planar units ahead after 146 frames, inside the 0x58000 leash.
  The mover itself has no C golden; it follows the C order (gravity, `arg1 * 218` step, ray).
- Tests: `LobAndBeamTests` (asset-free) pins four machine-code goldens, the /300 rule and the
  file-word characterisation; `GrenadeSlot3Tests` now pins the registry speed 13, the steep launch,
  apex, leash containment and the floor-ray end, and keeps the exact per-frame blast counts.
- Changed existing expectations (they encoded the removed divergence): the launch test solved with
  `half.SpeedWord << 4` and asserted a leash retirement; the cadence test asserted exactly one hit
  at the launch point and none at the retirement point and a single-hit health value. The exact
  per-target counts (`AssertBlasts`, unchanged) now model one blast centre per held frame and none
  for the step swept after the last one; the health check sums all hits.

## Open

- Playtest only (see Status).
- Deviation kept on purpose: `LobMotion.Divu` returns LO = 0xFFFFFFFF for a zero divisor, where
  retail locks up in the BIOS. With the registry speed it is reachable only for an aim point a few
  planar units from the muzzle (machine code: angle 208, planar length 2 -> `break 7`).
- Split off as `docs/todo/254-weapon-definition-load-scaling.md`: `WeaponCatalog.ReadHalf` keeps the
  file words for every field `func_8006A898` rescales at load (+0x08 / +0x0A / +0x12 / +0x14 / +0x18),
  so every consumer outside this delivery reads unscaled words. 254 carries the field table, the
  shipped values (the mortar's reload 32 -> 601 among them) and the consumer list, including the
  player action-9 jitter lob (id 0x24), whose speed and lifetime must be ported in one change
  because it moves `Kind15ProximityTests` / `PlayerLockAndWeaponActionTests` expectations of todo 97.
