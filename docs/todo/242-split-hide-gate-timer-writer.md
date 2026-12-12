## Problem

The split-pass hide gate of todo 214 reads `PlayerUnit.DamageTimer324` (info +0x324), but no
production code writes that word. Retail's writer is the resupply path of `gApplyPlayerResupply`
(func_8002FC90), and the port applies that write to the resupply target's own `TimerA` field
(`PlayerResupplyState.TimerA`) - a different class from the player unit the gate reads - so a pickup
or resupply carrying payload bit `0x40000` still cannot hide the other player's mech in a split
frame.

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
- Port gate: `src/FutureCop.View/LevelScene.cs:3752-3759` (`hidesSecond`/`hidesFirst`) reproduces
  `gRunSessionFrame.c:239-243`/`:278-282` on `DamageTimer324`. `SplitScreenViewTests.cs:900-999` pins
  it, and both tests set the field directly.
- Port field and step: `PlayerUnit.DamageTimer324` (`src/FutureCop.Game/PlayerUnit.cs:125`),
  decremented at `PlayerUnit.cs:160` (= `gUpdatePlayerEntity.c:294-296`). Nothing under `src/` writes
  it: `git grep DamageTimer324 src/` returns the declaration, that decrement and the two gate reads.
- Port writer: `WeaponPickups` applies payload bit `0x40000` to `PlayerResupplyState.TimerA`
  (`src/FutureCop.Game/WeaponPickups.cs:231-232`, write at `:570` = `func_8002FC90:179`, value
  `TimerAValue` 0x34BC at `:314`). `PlayerResupplyState` is not a `LiveEntity` and `TimerA` has no
  production reader, so the value never reaches the unit the gate reads.
  `LevelScene.cs:445` builds the primary state with a gauge binding to the walker and none for
  `TimerA`; `LevelScene.cs:1752` does the same for the second player.
- The timer bits are self-only by design: the surrounding co-op sharing rule of
  `func_8002FC90:146-161` covers the health bits and `:173` excludes the partner from the timers, so
  the fix must not fan the write out to both players.
- Shipped data: two of the 11 Precinct Assault tACT type-0x10 pickups carry payload `0x03040000`, i.e.
  bit `0x40000` set - sections 291 and 298, pinned by
  `WeaponPickupTests.RetailPickupsMatchTheArchiveBytes`. No shipped pickup payload carries bit
  `0x80000`.

## Task

Route the payload-`0x40000` write into the supplied player's `+0x324` on the production resupply
path, i.e. into the `PlayerUnit` the split gate reads, so
`gApplyPlayerResupply.c:179` lands where `gUpdatePlayerEntity.c:294-296` steps it and
`gRunSessionFrame.c:239` tests it. Bind the write the way the gauge bits are bound (a delegate into
the live unit) instead of a field on a class nobody reads, and drop `PlayerResupplyState.TimerA` if
nothing consumes it afterwards. Do not change the self-only rule of `:173`, the ordering of `:176-183`
or the value 0x34BC.

## Acceptance

- A production-path test walks the mech over the shipped pickup of section 291 or 298 (`0x03040000`) -
  neither test may set `DamageTimer324` itself - and observes `PlayerUnit.DamageTimer324 == 0x34BC`
  afterwards.
- In the same test a split frame through the scene's own draw path hides the mech in the other
  player's pass (the `gRunSessionFrame.c:239-243` gate), and the field steps down by the frame delta
  as `gUpdatePlayerEntity.c:294-296` does.
- The partner's unit keeps its own value (retail `:173`).
- The second player's unit is reached the same way (`LevelScene.cs:1752` binding).
- Mutation: dropping the new write (or restoring a write onto an unread field) turns the regression
  red.
- Full retail Assets and Gpu suites green, 0 failed, 0 skipped.

## Open

- Payload bit `0x80000` has the same shape: `gApplyPlayerResupply.c:182` writes 0x1770 into
  `unkAC->unk326`, the port writes `PlayerResupplyState.TimerB` (`WeaponPickups.cs:233`, `:571`), and
  that value also never reaches `PlayerUnit.Invulnerability326` (`PlayerUnit.cs:128`), the word the
  message-6 tick steps and the damage path tests. The split gate does not read it, so this todo
  leaves it out; a follow-up should bind it with the same delegate.
