## Problem

`LevelWeapons.SpawnEffect` has a fallback for a weapon effect spawn when no `SpawnTableFactory` is attached:
it allocates the kind-`0x5E` periodic emitter itself, sets `Row = 1` and `Flags10 |= 2`, and runs the
`OnMessage(0)`/`OnMessage(10)` pair. That fallback does **not** merge the spawn cell flag byte, which the
retail creation path always merges through `gApplySpawnTypeFlags` (func_8003B3F8, todo 219) before it sets
the row-1 bit. An emitter created through the fallback therefore carries a different `+0x10` byte than the
same record created through the factory.

This is an **audit** todo, not a parity fix: the fallback is port-only scaffolding. The question to settle is
whether it should stay at all, and this file records the reachability evidence for that decision.

## Evidence

C, `src/game/gameplay-ai/gSpawnObjectFromTable.c:347-351` - every created object gets the cell byte, then the
row-1 marker:

```c
    object->source20 = source;
    gApplySpawnTypeFlags(object, type, arg4);
    if (arg4 == 1) {
        object->flags10 |= 2;
    }
```

C, `src/game/gameplay-ai/gApplySpawnTypeFlags.c:38-44` (`func_8003B3F8`): `column &= 0xFF`, then
`object->flags |= gSpawnTypeFlags[row][column][0]` when `D_800A7040[row][column] != 0` - nothing else.

Port, the faithful order, `src/FutureCop.Game/SpawnTableFactory.cs:325-332`:

```csharp
        emitter.Row = row;
        emitter.Column = type;
        emitter.Flags10 = ApplySpawnTypeFlags(emitter.Flags10, GetCellFlags(row, type),
            Resolve(row, type) is not null);
        if (row == 1) emitter.Flags10 |= 2;
```

Port, the fallback, `src/FutureCop.View/LevelWeapons.cs:1421-1443` - the `else` of
`if (SpawnFactory is not null)` (`:1417`): `PeriodicParticleEmitter.Allocate(def)` (`:1424`), `Row = 1`
(`:1427`), `Column = column` (`:1428`), `Flags10 |= 2` (`:1429`), matrix/random/owner setup (`:1430-1436`),
`OnMessage(0)`/`OnMessage(10)` (`:1437-1441`). No `ApplySpawnTypeFlags`, no cell byte.

Reachability of the fallback in the shipped game - it is **unreachable**:

- The only production construction of `LevelWeapons` is `LevelScene.Weapons` (`LevelScene.cs:386-400`), and
  it always sets the factory: `SpawnFactory = SpawnFactory` (`:394`).
- `LevelScene.SpawnFactory` (`LevelScene.cs:184-203`) creates the table on first access and never returns
  null; `SpawnTableFactory.FromMission` (`SpawnTableFactory.cs:131-137`) constructs unconditionally.
- `git grep -n 'SpawnFactory =' src` finds `LevelEnemyFire.cs:152`, `LevelScene.cs:168` and
  `LevelScene.cs:394`; the property on a `LevelWeapons` is only ever written at `LevelScene.cs:394`, and
  nothing clears it.
  `LevelWeapons.SpawnFactory` (`LevelWeapons.cs:143-148`) is a public setter whose own comment calls the null
  case "the unconditional marker spawns of a weapons preview without a scene".
- The only other `new LevelWeapons(...)` sites are tests: `BeamGroundClipSpreadTests.cs:40`,
  `BeamProductPathTests.cs:39,87`, `BeamRadialSpreadTests.cs:43`, `BeamRibbonTracerTests.cs:197`,
  `RetirementChainHookTests.cs:331,374` - none of them attaches a factory, so the fallback exists to keep
  those previews working.
- Nothing exercises the fallback's `Flags10` today: `git grep -n Flags10 tests` finds only
  `SpawnTypeFlagsTests.cs`, which drives the factory path.

## Status

IN_PROGRESS (task/1212b-226) — **Decision: Remove the port-only fallback (Option 1)**.

- **Reachability evidence:** In `src/`, the sole production construction of `LevelWeapons` is `LevelScene.Weapons` (`LevelScene.cs`), which unconditionally assigns `SpawnFactory = SpawnFactory`. `LevelScene.SpawnFactory` calls `SpawnTableFactory.FromMission(_file.Bytes)` (`SpawnTableFactory.cs`), which constructs unconditionally and never returns null, and nothing clears `LevelWeapons.SpawnFactory`.
- **Parity change:** Dropped the `else if` periodic-emitter fallback in `LevelWeapons.SpawnEffect` and changed `LevelWeapons.CreateFromTable` to return `false` when `SpawnFactory` is null so all weapon effect spawns pass through `SpawnTableFactory.SpawnTypeAtOwner` (`gSpawnTypeAtOwner.c:81-94`, `gSpawnObjectFromTable.c:347-351`, `gApplySpawnTypeFlags.c:38-44`). Fixed the `SpawnEffect` doc comment (`gSpawnTypeAtOwner.c:88-90` -> `:81-83`).
- **Preview tests:** Updated setup in `BeamGroundClipSpreadTests`, `BeamProductPathTests`, `BeamRadialSpreadTests`, `BeamRibbonTracerTests`, and `RetirementChainHookTests` to attach the production `SpawnTableFactory` (no assertions changed).
- **Guard test:** Added `WeaponsPreviewFallbackGuardTests`. Pending mutation proof and full Assets/Gpu suite run before retiring this file.

## Task

Settle the fallback, one of two ways, and record the choice here:

1. **Remove it** (preferred if no scene needs it): drop the `else` branch of `LevelWeapons.cs:1417-1443` and
   make the factory mandatory for a weapon-spawned periodic emitter, so a preview without a scene cannot
   produce an emitter the retail path would never produce. The five test files then need a factory or an
   explicit test double; do not invent a second creation path for them.
2. **Justify and align it**: keep it, apply `SpawnTableFactory.ApplySpawnTypeFlags` with the record's cell
   byte in the same order as `SpawnTableFactory.cs:330-332`, and comment why a preview keeps a creation path
   the shipped game never runs.

Do not change `LevelWeapons.cs` before that decision is taken.

## Acceptance

- The decision (remove or justify) is written into this file with the evidence above, and `## Status` says
  which branch was taken.
- A guard test asserts the reachability claim still holds: on the production path
  (`new LevelScene(...)` + `EnableFiring()`), `level.Weapons!.SpawnFactory` is not null.
- Red proof: deleting `SpawnFactory = SpawnFactory` at `LevelScene.cs:394` turns that guard test red; restore
  byte-identically and rebuild.
- If the branch was removed: the assets suite still passes with the same passed count as before the change
  (the five preview test files keep driving the real creation path), and the scene-path frame digests are
  byte-identical before/after.
- If the branch was kept: a test compares `Flags10` of an emitter created through the factory with one created
  through the fallback for the same record and cell, and asserts they agree - with the mutation "drop the
  `ApplySpawnTypeFlags` call in the fallback" turning it red.

## Open

- Who reads `+0x10` besides the message-7 handler (`PeriodicParticleEmitter.cs:704`,
  `gHandleObjectEventMessages.c:93-97`, `state` at `+0x10` = `:25` of the struct) and the parent counters at
  `gSpawnObjectFromTable.c:356-358` is not enumerated in the reference, so the size of the divergence the
  fallback causes is not measured; the audit should not claim a visible symptom before that sweep.
- Whether the fallback was ever meant to model retail's `gSpawnTypeAtOwner` failure path (an unresolvable
  column returns 0 and spawns nothing, `gSpawnTypeAtOwner.c:81-83`; the deferred branch returns 0 at
  `:84-92`) or is only preview scaffolding is not recorded anywhere in the port;
  `LevelWeapons.cs:1449-1451` says "always, without a factory", which is the preview contract. Note that the
  comment at `LevelWeapons.cs:1389-1390` cites `gSpawnTypeAtOwner.c:88-90` for the unresolvable-column
  return, while that branch is at `:81-83`; the file is out of this todo's scope, so the range stays as is
  until the audit touches it.
- The fallback also skips the factory side effects (`OnPeriodicEmitterSpawned`, `LevelScene.cs:192`,
  the prewarm/deferral of `SpawnTypeAtOwner`). Whether any preview test depends on that difference is not
  checked here.
