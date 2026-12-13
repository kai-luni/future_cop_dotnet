## Problem

The split-pass hide gate of todo 214 reads `PlayerUnit.DamageTimer324` (info +0x324), but before
this todo no production code wrote that word. Retail's writer is the resupply path of
`gApplyPlayerResupply` (func_8002FC90), and the port applied that write to the resupply target's own
`TimerA` field (`PlayerResupplyState.TimerA`) - a different class from the player unit the gate reads
- so a pickup or resupply carrying payload bit `0x40000` could not hide the other player's mech in a
split frame. This todo routes that write into the live unit.

## Evidence

- Original writer: `gApplyPlayerResupply.c:176-183` (func_8002FC90). For the supplied entity only
  (`:173` skips every other `obj` of `gPlayerEntities`) and only when payload bit `0x40000` is set, it
  runs `obj->unkAC->unk324 = 0x34BC;`. `obj->unkAC` is the player info block (`UnkFC90Sub`,
  `gApplyPlayerResupply.c:5-8`), the block the message-6 tick and the split gate read.
- Original readers: `gRunSessionFrame.c:236-243` sets entity flag `0x20` on player 2 (and on
  `player2->unkDC->unk24`) while player 1's pass runs and `player2->unkAC->unk324 > 0`, and restores
  the bit afterwards; `:277-284` is the mirror for player 1 in player 2's pass.
  `gEntityBaseHandler.c:83-87` skips the draw of an entity carrying that bit.
- Original step: `gUpdatePlayerEntity.c:294-296` decrements `data->unk324` by the frame delta while it
  is positive.
- Port gate: `src/FutureCop.View/LevelScene.cs:3832-3833` (`hidesSecond`/`hidesFirst`) reproduces
  `gRunSessionFrame.c:239-243`/`:278-282` on `DamageTimer324`. `SplitScreenViewTests.cs` pins it.
- Port field and step: `PlayerUnit.DamageTimer324` (`src/FutureCop.Game/PlayerUnit.cs:125`),
  decremented at `PlayerUnit.cs:160` (= `gUpdatePlayerEntity.c:294-296`).
- Port writer: `WeaponPickups.Apply` applies payload bit `0x40000` via `obj.TimerA = TimerAValue`
  (`src/FutureCop.Game/WeaponPickups.cs:596` = `func_8002FC90:179`, value `TimerAValue` 0x34BC).
  Before this todo `TimerA` was a plain field on `PlayerResupplyState`, which is not a `LiveEntity`
  and had no production reader, so the value never reached the unit the gate reads.
- The timer bits are self-only by design: the surrounding co-op sharing rule of
  `func_8002FC90:146-161` covers the health bits and `:173` excludes the partner from the timers, so
  the fix must not fan the write out to both players.
- Shipped data: two of the 11 Precinct Assault tACT type-0x10 pickups carry payload `0x03040000`, i.e.
  bit `0x40000` set - sections 291 and 298, pinned by
  `WeaponPickupTests.RetailPickupsMatchTheArchiveBytes`. No shipped pickup payload carries bit
  `0x80000` (see Open).

## Task

Route the payload-`0x40000` write into the supplied player's `+0x324` on the production resupply
path, i.e. into the `PlayerUnit` the split gate reads, so `gApplyPlayerResupply.c:179` lands where
`gUpdatePlayerEntity.c:294-296` steps it and `gRunSessionFrame.c:239` tests it. Bind the write the way
the gauge bits are bound (a delegate into the live unit) instead of a field on a class nobody reads.
Do not change the self-only rule of `:173`, the ordering of `:176-183` or the value 0x34BC.

## Acceptance

- A production-path test walks the mech over the shipped pickup of section 291 or 298 (`0x03040000`) -
  neither test may set `DamageTimer324` itself - and observes `PlayerUnit.DamageTimer324 == 0x34BC`
  afterwards.
- In the same test a split frame through the scene's own draw path hides the mech in the other
  player's pass (the `gRunSessionFrame.c:239-243` gate), and the field steps down by the frame delta
  as `gUpdatePlayerEntity.c:294-296` does.
- The partner's unit keeps its own value (retail `:173`).
- The second player's unit is reached the same way (`LevelScene.cs` AttachSecondPlayerResupply
  binding).
- Mutation: dropping the new write (or restoring a write onto an unread field) turns the regression
  red.
- Full retail Assets and Gpu suites green, 0 failed, 0 skipped.

## Status

Code acceptance met for the payload-`0x40000` binding; no personal playtest bullet. Delivered by the
delegate binding in `PlayerResupplyState.ForWalker` / `TimerA` and the two `LevelScene` call sites,
proven by `SplitScreenViewTests.ResupplyTimerPickupHidesTheCollectingMechFromTheOtherPass` and
`SplitScreenViewTests.SecondPlayerResupplyTimerPickupHidesItsMechFromPlayerOnesPass` (production
split-frame collection of shipped sections 291/298, hide gate, step-down, self-only), mutation
red-proven. The payload-`0x80000` twin stays in Open: the C binding is identical but no production
payload carries the bit, so no production regression can observe it.

## Open

- Payload bit `0x80000` has the same shape: `gApplyPlayerResupply.c:182` writes 0x1770 into
  `unkAC->unk326`, the port writes `PlayerResupplyState.TimerB` (`WeaponPickups.cs:597`), and that
  value also never reaches `PlayerUnit.Invulnerability326` (`PlayerUnit.cs:128`), the word the
  message-6 tick steps and the damage path tests. The C binding is identical to `0x40000` (same
  `obj->unkAC` info block, same self-only `:173` guard, adjacent lines `:181-183`), so a follow-up
  should bind it with the same delegate. It is left out here because no production regression can
  observe it: a scan of every tACT type-0x10 placement across all 15 disc MIS files (50 placements)
  found bit `0x40000` on 10 records (all `0x03040000`) and bit `0x80000` on none, and the pickup
  proximity path (func_8002FF6C) is the port's only production payload producer - the resupply actor
  script func_800306A0 is not ported. Binding `TimerB` without a shipped producer would be a state the
  game never produces.

## Implementation

- `PlayerResupplyState.TimerA` is now delegate-backed exactly like `Gauge`: the setter raises
  `OnTimerAChanged` and the getter reads `_readTimerA` when bound, else the local word
  (`WeaponPickups.cs:241`). `ForWalker(slots, gauge, setGauge, gaugeMax, readTimerA, setTimerA)`
  (`WeaponPickups.cs:187-197`) wires the two delegates. Unbound states (the existing unit tests) keep
  the word locally, so `WeaponPickupTests.TimerBitsWriteTheTwoControlWordsAndStaySelfOnly` and
  `IntervalPickupRetireTests` are unchanged. `TimerA` is kept rather than dropped because those tests
  still consume it; in production the bound delegates route the write to the live unit.
- `LevelScene.EnableFiring` binds player 1's `TimerA` to `PlayerUnit.DamageTimer324`
  (`LevelScene.cs:475-476`) and `AttachSecondPlayerResupply` binds player 2's to
  `SecondPlayerUnit.DamageTimer324` (`LevelScene.cs:1810-1811`), the same info-block delegate pattern
  as the gauge bits. `WeaponPickups.Apply` is unchanged: `obj.TimerA = TimerAValue`
  (`WeaponPickups.cs:596` = func_8002FC90:179) now lands in the unit the message-6 tick steps
  (`PlayerUnit.cs:160`) and the split gate reads (`LevelScene.cs:3832-3833`). Self-only `:173`,
  ordering `:176-183` and value 0x34BC preserved.
- Regressions (both `[ConftFact]`, real menu split session, production pickup scan; neither sets
  `DamageTimer324`): `ResupplyTimerPickupHidesTheCollectingMechFromTheOtherPass` (P1 collects section
  291, asserts 0x34BC, partner stays 0, P1 hidden in P2's pass via `RenderSplit`, step-down by the
  frame delta over 8 frames) and `SecondPlayerResupplyTimerPickupHidesItsMechFromPlayerOnesPass`
  (P2 collects section 298, asserts 0x34BC, P1 stays 0, P2 hidden in P1's pass).
- Mutation proof: setting `state.OnTimerAChanged = null` in `ForWalker` (write restored onto the
  unread field) turns both regressions red (`Expected: 13500, Actual: 0`); restored byte-identically
  (sha256 match), rebuilt, green.
