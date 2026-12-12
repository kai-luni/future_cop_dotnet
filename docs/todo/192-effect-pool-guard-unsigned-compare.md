## Problem

`PeriodicParticleEmitter.GuardEffectPoolMessage` decides whether a new effect fits the pools with a
signed comparison, while the original compares unsigned. When the free-slot count minus the 50-slot
margin would go negative, retail wraps to a huge unsigned value and admits the request; the port refuses
it. A negative request is refused by retail and admitted by the port.

## Evidence

C, `src/game/renderer-scene/gGuardEffectPoolMessage.c:44-45`:

```c
if ((u32)(((s32)((gPrimPoolEnd - gPrimPoolNext) * 0xC4EC4EC5) >> 2)) / 52 - 50 < obj->field0a) return 1;
if ((u32)(((s32)((gPacketLimit - gPacketCursor) * 0xB6DB6DB7) >> 2)) / 4 / 7 - 50 < obj->field08) return 1;
```

The `/ 52 - 50` result is a `u32`; `obj->field0a` / `obj->field08` are `s16` (struct `Obj` at
`gGuardEffectPoolMessage.c:6`) and are compared after sign extension by `lh`, so the compare itself is
unsigned (`sltu`).

Asm at `@leaf 8003C7B8`: `0x8003C810` `lh $v1,0xA($a2)` (the request count, sign-extended),
`0x8003C818` `srl $v0,$a3,4` (the divide-by-52 shift), `0x8003C81C` `addiu $v0,$v0,-0x32` (the −50),
`0x8003C820` `sltu $v0,$v0,$v1` — an unsigned compare, so a wrapped negative free count compares huge
and the branch to the refusal exit is not taken.

Port, `src/FutureCop.Game/PeriodicParticleEmitter.cs:634` and `:636`:

```csharp
if (poolState.PrimPoolFreeSlots - PeriodicParticlePoolState.GuardMargin < Phase)
if (poolState.PacketPoolFreeSlots - PeriodicParticlePoolState.GuardMargin < Period)
```

Signed `int` comparison, no unsigned reinterpretation and no sign extension of the request count.

Latent today: nothing in production writes `PrimPoolFreeSlots` or `PacketPoolFreeSlots`
(`PeriodicParticleEmitter.cs:68`, `:71`, both default to `int.MaxValue / 2`), so the divergence is
unreachable until a real pool accounting path is wired. `tests/FutureCop.Assets.Tests/EffectPoolGuardTests.cs`
pins the current signed behaviour at values far above the wrap boundary, which is why todo 190 could be
delivered and closed.

## Task

1. Establish which operand widths the original uses and how the shipped effect dispatcher
   (`func_80044610`, the only caller) can drive the free count below the margin, so the port's pool
   accounting is known before the guard is changed.
2. Make the guard faithful: reinterpret the `free - 50` result as unsigned and sign-extend the request to
   `s16` before comparing, so a wrapped value admits and a negative request refuses.
3. Keep `EffectPoolGuardTests` green by adding the boundary vectors rather than replacing the existing
   ones; do not weaken assertions.

## Acceptance

- A test drives free slots below the margin (for example 10 free with a 50 margin) and asserts the
  request is admitted, matching the `sltu` overflow.
- A negative request is refused.
- Existing `EffectPoolGuardTests` cases still pass unchanged.
- A mutation reverting to the signed `<` turns the new tests red; prove it and restore byte-identically.
- Full retail suite green with 0 failed and 0 skipped.

## Status

Guard fixed on `task/1209-192` (commit `d0c2cdd`), all acceptance bullets met. The file stays because
the pool accounting that would make the wrap reachable in production is still not wired: nothing writes
`PrimPoolFreeSlots` / `PacketPoolFreeSlots`, which keep their `int.MaxValue / 2` defaults
(`PeriodicParticleEmitter.cs:68`, `:71`). The divergence below is therefore only reachable through the
tests until a real accounting path exists; do not wire one just to reach it.

Item 1 of `## Task` (how `func_80044610` drives the free count below the margin) is **not** established:
no shipped path decrements the pool words in the port, and the retail pool owners
(`D_8009F9F0` / `D_8009FA28` for the prim pool, `D_8009FA90` / `D_8009F9C0` for the packet pool) are not
ported yet. The comparison itself is now faithful independently of that question.

## Done (evidence)

- Operand widths, retail asm `asm/us/main.s` `func_8003C7B8` (`@leaf 8003C7B8`): `0x8003C810`
  `lh $v1,0xA($a2)` sign-extends the primitive request, `0x8003C818` `srl $v0,$a3,4` is the divide-by-52
  quotient of `gGuardEffectPoolMessage.c:44`, `0x8003C81C` `addiu $v0,$v0,-0x32` subtracts the 50-slot
  margin, `0x8003C820` `sltu $v0,$v0,$v1` compares unsigned; the packet side repeats it at `0x8003C880`
  `lh $v1,0x8($a2)` / `0x8003C88C` `sltu` for `:45`.
- Port, `src/FutureCop.Game/PeriodicParticleEmitter.cs:637` and `:639`: `free - GuardMargin` is
  reinterpreted as `uint` and the request is sign-extended, `(uint)(int)Phase` (s16) and
  `(uint)(int)(short)Period` (`+0x08` is `u16` in the emitter but `s16` in `gGuardEffectPoolMessage.c:6`).
- New tests in `tests/FutureCop.Assets.Tests/EffectPoolGuardTests.cs`:
  `MessageZeroAdmitsWhenTheMarginSubtractionWrapsNegative` (10 free / 10 free / 0 free all admit),
  `MessageZeroRefusesANegativeRequest` (`+0x0A` at -1 and -50 refused, `+0x08` at 0xFFFF sign-extends to
  -1 and is refused), `MessageZeroPinsTheUnsignedHeadroomBoundary` (per pool: headroom 0 and 400 admit at
  equality, 1 and 401 refuse), and `OnMessageZeroBurstsWhenTheMarginSubtractionWrapsNegative` (the wrapped
  admission reaches the public handler and runs the burst). No existing case was replaced or weakened.
- Mutation: with both comparisons reverted to the signed `<` and a rebuild, the guard suite reported
  `Failed: 6, Passed: 31`; the six red cases were the three wrap-admit rows plus
  `OnMessageZeroBurstsWhenTheMarginSubtractionWrapsNegative` and the two `+0x0A` negative rows. The
  packet negative row and the boundary theory stay green because `u16` and `s16` agree there, so they pin
  the widths rather than the wrap. Restored file is byte-identical:
  `sha256sum` = `64f1d76249b59b2612717c986acb1803a304f7a1784781cdab224ae81f4b3a68` for both the working
  tree and `git show HEAD:src/FutureCop.Game/PeriodicParticleEmitter.cs`; `git status --porcelain` empty.
- Full suite, `FC_REQUIRE_RETAIL=1` with the retail disc and SLUS: 4663 passed, 0 failed, 0 skipped
  (baseline at `3b62fe8` was 4648 passed; the 15 added rows are the new guard vectors).
