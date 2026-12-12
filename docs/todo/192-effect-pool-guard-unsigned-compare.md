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
