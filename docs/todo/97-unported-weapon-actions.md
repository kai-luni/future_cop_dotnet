## Problem

Five of the fifteen shipped player weapons do nothing when fired: no projectile, no
effect, and no ammo is spent. The port rejects their action bytes as "not ported", so a
loadout containing them is dead weight the player cannot distinguish from a miss.

## Evidence

- Shipped data (all 5 PA missions): ids `0x05`, `0x12`, `0x22`, `0x23`, `0x24` carry
  actions `0x0D`, `0x11`, `0x05`, `0x0F`, `0x09` respectively (CONFT records `0x17BD70`,
  `0x17BF38`, `0x17C490`, `0x17C574`, `0x17C658`).
- Retail routes those actions in `gWeaponFireDispatch.c`: `0x05` static at `:256`, `0x09`
  jitter lob at `:241`, `0x0D` `gWeaponEffectUpdate` (`func_8005D690`) at `:276`, `0x0F`
  `gWriteCellEventValue` at `:267`, `0x11` `gAttachPartEffect` (`func_8005CBCC`) at `:271`.
- Port: `src/FutureCop.View/LevelWeapons.cs:248-254` builds the fly list from actions
  `1/2/3/0x12/0x13/0x15/4/0x14`, routes beams earlier (`:302`) and otherwise returns `0`;
  `SpendAmmo` only runs at `:291` on the projectile path.
- Side effect found while verifying: the fire sound event is queued at `:242-243` before
  that return, so a rejected weapon clicks, spawns nothing and keeps its ammo. The comment
  at `:246` claims retail spends ammo either way, which the code does not do.

## Task

1. For each of the five actions, port the retail branch or decide explicitly that it is
   inert in Precinct Assault - and record the decision in the code comment.
2. Make the ammo and sound behaviour of a rejected action consistent with that decision
   instead of the current mixed state.

## Parity audit

- **.NET vs PS1 — five actions dispatch now; downstream parity is partial.** `LevelWeapons.cs:316-397` covers the dispatch and ammo rules omitted in the original report. The dome upkeep/contact loop (`gUpdateDomeFieldEffect`), kind-15 proximity checks (`gStepProjectileMotion.c:166-208`) and effect-object/cell consumers for actions `0x11`/`0x0F` are not proved by dispatch tests.
- **Resolution.** Keep action dispatch. Trace actual loadout/equip routes and close one downstream family at a time: `0x05` static and `0x09` jittered lob motion/contact; `0x0D` dome; `0x0F` cell event; `0x11` attachment/callback. Reuse shared attachment rendering with Todo 105 without counting it as evidence for all five actions.
- **Reuse.** `leaf_render_harness.c:751` (`8005D690`) supplies dome allocation/toggle/timer cases; `shot-move.vectors` and `radial-blast.vectors` cover their named helpers, not the complete kind-15 lifecycle. Keep `PlayerLockAndWeaponActionTests.ShippedActionConsumesAmmoAndDispatches` as the entry-point guard.
- **New tests.** Drive each remaining real consumer from the shipped weapon in a production frame: proximity hit versus excluded target with single retirement blast; dome activation and contact/cleanup; cell event consumed; sprite follows and expires with its owner. Do not use a marker or ammo decrement alone as proof of the effect.

## Acceptance

- Each of the five shipped ids either produces its retail behaviour (projectile, effect,
  cell event) or is documented as inert with the ammo rule it follows.
- Regression test per action family through `LevelWeapons`; full retail suite green.

## Open

- Whether every one of the five is reachable from a loadout the player can actually equip
  is unverified: the pad scripts that equip specific ids were not traced.

- `ShippedActionConsumesAmmoAndDispatches` drives all five IDs through the menu level's
  frame path. It verifies sound and ammo, kind-15 launch and motion, the dome toggle,
  the cell event's kind/value, and the attached node's spawn column/kind/lifetime.
- The dome toggle and upkeep do not yet run the lobe/mesh/contact loop of
  `gUpdateDomeFieldEffect`. Cell events and part effects reach the viewer's marker
  feed, but their retail effect objects, part callbacks and rendering are not ported.
- Kind-15 spawn, gravity, bounce and retirement blast are wired; the proximity
  trigger in `gStepProjectileMotion.c:166-208` and exact kind-15 entity-pair handling
  still need parity tests and implementation. These actions are not inert in PA.
- For CONFT id `0x22`, the first half's descriptor word at record `0x17C490`
  plus `0x14` is `0x0400`: `gSpawnStaticProjectile.c:142` carries obj `+0x04`
  into the initializer's `unkD2` (`gInitKind15Projectile.c:133`). The id `0x24`
  jitter spawner instead writes zero (`gSpawnJitterProjectile.c:173`). On contact,
  `gStepProjectileMotion.c:195-204` resets lifetime, velocity, gravity, radius and
  flags and calls `gSpawnEntityPrimaryType`; the port currently carries none of
  that proximity state through `AdvanceKind15`. Implement and test the complete
  transition and spawned object, not just the radius check.
- Run of 2026-12-03: an independent expert confirmed the dispatch-level handling above
  (all five actions consume ammo, queue the sound and take their branch) and confirmed
  that none of them is inert. It refused to call the todo closed because the residual
  parity gaps named above are real. Nothing was committed; the remaining work is the
  dome lobe/mesh/contact loop, the `0x0F` cell event object, the `0x11` part callback
  object, and the kind-15 proximity trigger.
