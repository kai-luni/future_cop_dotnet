## Problem

Scripted model effects use the wrong point when a nonzero attachment selector is valid and differs from the first point in its frame. Retail validates the selector but reads the frame base. This is a placement discrepancy, not a claim about a particular mission.

## Evidence

- PS1 `b0b3084`, `src/game/renderer-scene/gBuildNodePlacement.c:264-282` calls `src/game/renderer-scene/gResolveModelEffectPoint.c:78-79` for the non-random attachment path. `gGetAnimatedModelAttachmentPoint` (`func_8003CE30`), `src/game/renderer-scene/gGetAnimatedModelAttachmentPoint.c:52-87`, advances the bit-25 range pointer by `frame * count * 8` only. The other layout really does use a slot byte.
- `tests/host/leaf_final_harness.c:253-320`, `test_attachment_point`, `@leaf 8003CE30`: count five, frame zero, selector three returns `(160,176,192)` from the first triple. The frame-one case checks the count-based stride.
- Port `5dcd5de`, `src/FutureCop.Assets/MisFile.cs:250-255` loads 3DHS. `src/FutureCop.Game/SpawnAnchorNode.cs:25-47` adds `slot` to the scripted index. `src/FutureCop.Game/SpawnTableFactory.cs:724-734,762-789,800` feeds this point to the holder transform; lines 590-594 and 634-637 use the resulting position.
- `git grep -inE 'gGetAnimatedModelAttachmentPoint|8003CE30|[.]EffectPoint\(' -- tests` has no matches. `tests/FutureCop.Assets.Tests/StreamedModelTests.cs:26-30,61-62` checks decoded points; `tests/FutureCop.Assets.Tests/Kind59ChildRespawnTests.cs:292` concerns the bounding centre, not this selector.

## Task

Correct only `SpawnModelInstance.EffectPoint` for in-range scripted selectors. Keep the range and missing-data guards, legacy vertex lookup, outer bounding-centre fallback and separate player assembly joint logic intact.

## Acceptance

- Transfer the count-five case with a distinct fourth point, the frame-one count-two result `(-144,336,-592)`, the count boundary and absent range. Check the legacy frame-one slot-one result `(-48,-524288,524272)` and missing slot. Do not apply the inner leaf's invalid-index result to the outer centre path.
- Load a two-frame 3DHS fixture and pass its holder through `src/FutureCop.Game/SpawnTableFactory.cs:255-277` (`SpawnTypeAtOwner`). Use an installed, in-range, non-deferred record with +0x1E selecting a valid nonzero point, no link copy or random placement, identity basis and zero record offset. Assert creation and the translated position, not just the lookup.
- Run the C suite and managed regressions. Reintroducing `+ slot` must fail the placement case; restore byte-identically, rebuild and pass.
