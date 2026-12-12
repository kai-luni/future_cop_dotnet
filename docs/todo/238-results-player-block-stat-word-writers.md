## Problem

The results panel draws the player-block rows of both columns (todo 223), but the values behind the ids
15..19 are never written: "the ids 15..19 draw now, but their words are the zero of a fresh block because
no ported code writes them". Todo 223 left that side open: "The writers of +0x24 (id 16) and +0x28/+0x2C
(ids 17/18, and the id 19 sum) are not ported, so the five player-block rows print `00:00`. Porting
`gUpdatePlayerEntity.c:250-252` fills them; that code lives outside the files of that todo."

Two writers are missing, both in the player update loop:

1. `gUpdatePlayerEntity.c:251-252` stamps the block word +0x24 (id 16) with `gFrameTime` once the session
   word at `+0x84 + 4 * c1` is above zero.
2. `gUpdatePlayerEntity.c:250` accumulates the frame tick into +0x28 (form 0, walker) or +0x2C (form 1,
   hover): the ids 17 and 18, and through their sum the id 19 row.

The +0x20 word behind id 15 has no writer in the reference (audit below), so no writer is ported for it and
that row stays a zero row.

## Evidence

### Stat-word writer audit (player block +0x00..+0x2F, `struct Player` of gGetPlayerResultsStat.c:2)

| Word | Writer (C) | Port location | Ported |
| --- | --- | --- | --- |
| +0x00..+0x1F (values[0..15]) | none in the reference; the block is allocated zeroed | `PlayerStatWords` (`src/FutureCop.Game/PlayerResultsStats.cs:23-50`), zeroed at construction | yes (zero) |
| +0x10 (values[8], message-5 outpost counter) | `gHandleLinkedPropEntity.c:195`, `:220` (`unkAC->unk10++`) | `MatchScore.OutpostCaptures`, `src/FutureCop.Game/CaptureObjective.cs:460`, written at `:577` and `:609` | yes, on the match score instead of the player block |
| +0x12 (values[9], capture counter) | `gTryCaptureObjective.c:231` (`unkAC->unk12++`) | `MatchScore.Captures`, `CaptureObjective.cs:456`, written at `:540` | yes, on the match score instead of the player block |
| +0x20 (s32, id 15 "First Death") | no writer in the reference | none | no |
| +0x24 (s32, id 16 "First Outpost") | `gUpdatePlayerEntity.c:251-252` (`= gFrameTime` once the session word +0x84 + 4*slot is above zero) | none | no |
| +0x28 (id 17 "Time as Walker"), +0x2C (id 18 "Time as Hovercraft"), sum = id 19 "Total Time" | `gUpdatePlayerEntity.c:250` (`*(s32 *)((u8 *)data + (data->unkAD << 2) + 0x28) += arg1`: form 0 walker, form 1 hover) | none | no |

The row names come from the retail label table D_8009F2C0 (labels 14/16/17/18/19/20/21/22), which
resolves the vocabulary the first Open item below called unresolved: 19 is the `a + b` total time,
17/18 the two form times, 16 the outpost stamp of `gUpdatePlayerEntity.c:252`, 15 the first death.

The two ported counters live on `MatchScore`, keyed by player slot, not on the player block. They are
ids 8/9, which no results stream draws, so this todo neither reads nor moves them.

Todo 223's `## Open` bullets, verbatim:

- The writers of +0x24 (id 16) and +0x28/+0x2C (ids 17/18, and the id 19 sum) are not ported, so the
  five player-block rows print `00:00`. Porting `gUpdatePlayerEntity.c:250-252` fills them; that code
  lives outside the files of this todo.
- The stat vocabulary behind the ids was unresolved in the reference (`gGetPlayerResultsStat.c:35-36`,
  `gDrawResultsTextBlock.c:54-55`); the D_8009F2C0 label pairing of the audit above resolves the rows
  this todo draws, the counters of the other streams remain unnamed.
- The block is instantiated per results entry by `LevelSceneMatchResults` (`_playerStatWords`,
  `_opponentStatWords`) because its retail owner is the player's state block (`+0xAC`), which
  `src/FutureCop.Game/Mech/MechBody.cs` does not model yet - also outside the files of this todo.
- The module defaults table behind `gSinglePlayerEntity[0]->defaults` (`gGetPlayerResultsStat.c:66,86`)
  has no loader, so the no-player column reads an empty table (`_resultsDefaults`) and answers 0.
- No code that frees the 0xC8 block is known. Word 0 is only written by the allocation
  (`gDrawPlayerResultsScreen.c:108-111`), which runs when `gScratchBlockPtr == 0`; the port therefore
  resets the block on every results entry (`LevelSceneMatchResults.ResetResultsTextBlock`).
- Word 2 (the session comparison flag, `:111`) is read for the WINNER/LOSER choice and the solo counter
  at `:141-161` and `:178-182`; the port keeps that decision outside the block today
  (`LevelSceneMatchResults`). Whether it should move into the block is a design question, not a parity
  one.
- `tools/FcMainMenu/MenuFlow.cs:409-412` still carries the old comment "the player-block ids ... are
  not ported, so those rows are omitted"; the comment is stale, the code path is not.

C, `src/game/gameplay-ai/gUpdatePlayerEntity.c:248-254` - the gate and both writes, verbatim:

```c
    c1 = data->unkC1;
    if (gGameSession->unk5C == 1) {
        *(s32 *)((u32)data + (data->unkAD << 2) + 0x28) += arg1;
        if (object->unkAC->unk24 == 0 && *(s32 *)((c1 << 2) + (u32)gGameSession + 0x84) > 0) {
            object->unkAC->unk24 = gFrameTime;
        }
    }
```

`data`/`object->unkAC` is the player state block the results reader takes as `struct Player`
(`gGetPlayerResultsStat.c:2`), `unkAD` the form (0 walker, 1 hover), `arg1` the frame tick, `c1` the
player index.

Port, `src/FutureCop.Game/PlayerResultsStats.cs:42-49` - the destinations already exist, unwritten:
`A` (+0x28, id 17), `B` (+0x2C, id 18) and the ids 15/16 pair reader `Word32`, whose `firstValue` is 0x12
for id 16 (block +0x24).

Port, `src/FutureCop.View/LevelSceneMatchResults.cs:53-54` - the blocks are per results screen, not per
player, so a word written while the mission runs would not reach the column:

```csharp
    private readonly PlayerStatWords _playerStatWords = new();
    private readonly PlayerStatWords _opponentStatWords = new();
```

## Task

1. Port the first-outpost stamp of `gUpdatePlayerEntity.c:251-252` into the production path: inside the
   `gGameSession->unk5C == 1` gate of `:249`, when the block word +0x24 is still zero and the session word
   at `+0x84 + 4 * c1` is above zero, store `gFrameTime` in it. In the port that word is the s32
   `PlayerStatWords.Word32(0x12)` of the column's block, the value `gGetPlayerResultsStat.c:78` answers for
   id 16.
2. Port the form-time accumulator of `gUpdatePlayerEntity.c:250` in the same gate: `+= arg1` into
   `(data->unkAD << 2) + 0x28`, i.e. form 0 adds to `A` and form 1 to `B`. Id 19 keeps reading the
   `a + b` sum of `gGetPlayerResultsStat.c:89-90`; it needs no writer of its own.
3. Give those words the owner the writes need. They must survive the frames between the write and the
   results screen, so they cannot stay the per-entry blocks of `LevelSceneMatchResults`
   (`_playerStatWords`/`_opponentStatWords`, `:53-54`): move the block to the per-player state the update
   writes, which is retail's owner `+0xAC` of the player entity.
4. Keep the C's tick width, its signedness and the accumulation order (`arg1` added once per update pass);
   do not introduce a second timing source.
5. The +0x20 word (id 15) has no writer in the reference; leave it zero and do not invent one.

## Acceptance

- A test on the production path (a solo frame stepped through `LevelScene.AdvanceSoloFrame` until the
  session word `+0x84 + 4 * index` is above zero, then the results screen, as
  `ResultsTextBlockTests.SoloResultsPanelDrawsThePlayerBlockRowsOfBothColumns` already drives it) asserts
  that the id 16 row draws the frame time of the stamp instead of the zero word, for the player column and,
  in a split session, the second player's column.
- A test asserts that the id 17 and id 18 rows draw the accumulated walker and hover ticks and that the
  id 19 row draws their sum, over a frame sequence that changes form at least once.
- Mutation 1: dropping the stamp of `gUpdatePlayerEntity.c:252` (or writing it behind the wrong session
  condition) turns the first test red.
- Mutation 2: dropping the `+= arg1` of `gUpdatePlayerEntity.c:250` (or accumulating into the other form
  word) turns the second test red.
- Restore byte-identically after each mutation, rebuild, and report the assets suite (and the Gpu suite,
  since the panel's rows change) with 0 failed and 0 skipped.
