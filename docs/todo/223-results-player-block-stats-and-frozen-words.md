## Problem

Three deviations of the results text block, all in the same function family (func_80027F80 over
func_80059E9C), so they share one todo.

1. **Unmodelled stat ids.** `gGetPlayerResultsStat` always answers with a word: the player block for the
   ids 0..14, 15..18 and 19+, with the defaults table as the no-player fallback. The port models only the
   three session-word ids 12..14; every other id reports null and `ResultsTextBlock.Draw` draws no line for
   it, so a whole row of both player columns is missing.
2. **No freeze after the first frame.** Retail renders the raw stat words on its first results frame and
   from the second frame on re-renders the words cached in the `gScratchBlockPtr` block, while the port
   rebuilds a fresh cache on every read and re-reads the live session words each time.
3. **Cursor not advanced for an unmodelled stat.** The raw-word cursor (block word 1) is the index the next
   stat word is stored at or read from. Retail increments it once per stat code, unconditionally; the port
   returns before the increment when its stat reader answers null, so every unmodelled id leaves the cursor
   one word behind. The drawn lines are unaffected while every read starts from a fresh block with `Reuse`
   off, but the reuse/freeze work of item 2 reads the words back at those indices, so the drift becomes a
   wrong value on the second frame of exactly the rows this todo models.

## Evidence

C, `src/game/gameplay-ai/gGetPlayerResultsStat.c:41-91` (note: the file is under `gameplay-ai/`, not
`gpu-2d-hud/`; the quote is condensed, the line references are exact):

```c
    if (id < 15) {
        switch (id) {
        case 12: ... gGameSession[0] + index            /* :48-50, index = player->index + 0x21 */
        ...
        default:
            if (player) return player->values[id];      /* :65 */
            return gSinglePlayerEntity[0]->defaults->values[id];   /* :66 */
        }
    } else if (id < 19) {
        ...
            return *(s32 *)((char *)player + offset - 28);          /* :78, offset = id * 4 */
        ...
            return *(s32 *)((char *)base2 + offset + 12);            /* :86 */
    } else {
        if (!player) player = gPlayerEntities[0]->player;
        return player->a + player->b;                               /* :89-90 */
    }
```

C, `src/game/gpu-2d-hud/gDrawPlayerResultsScreen.c` and `src/game/gpu-2d-hud/gDrawResultsTextBlock.c`:
`:108-111` allocates the 0xC8-byte block on the first draw and stores the session comparison flag in word
2, `:121` resets the raw-word cursor (word 1) to 3 on **every** frame, and `:201` sets word 0 to 1 after the
first frame. `gDrawResultsTextBlock.c:79-84` then chooses:

```c
                if (gScratchBlockPtr->unk0 == 0) {
                    t = gGetPlayerResultsStat(player, c);
                    ((s32 *)gScratchBlockPtr)[gScratchBlockPtr->unk4] = t;
                } else {
                    t = ((s32 *)gScratchBlockPtr)[gScratchBlockPtr->unk4];
                }
```

so the words at cursor positions 3.. are fetched once, on the first drawn frame, and reused afterwards —
the screen can be re-drawn any number of times without re-reading the session.

Port, `src/FutureCop.View/ResultsTextBlock.cs:154-155` (deviation comment of `DrawLine`):

```csharp
                // Deviation (see Draw): an id the port does not model draws no line.
                if (stat(id) is not int fetched) return;
```

and `src/FutureCop.View/ResultsTextBlock.cs:89-94` documents the same deviation on the `stat` parameter
(its range `gGetPlayerResultsStat.c:64-97` overshoots the file, which ends at `:92`; the ids in question are
`:64-91`).

C, `src/game/gpu-2d-hud/gDrawResultsTextBlock.c:77-92` - the cursor step is unconditional, on the fetch
path (`:81`) and on the cache path (`:83`) alike:

```c
                if (gScratchBlockPtr->unk0 == 0) {
                    t = gGetPlayerResultsStat(player, c);
                    ((s32 *)gScratchBlockPtr)[gScratchBlockPtr->unk4] = t;
                } else {
                    t = ((s32 *)gScratchBlockPtr)[gScratchBlockPtr->unk4];
                }
                gScratchBlockPtr->unk4 = gScratchBlockPtr->unk4 + 1;    /* :85 */
```

Port, `src/FutureCop.View/ResultsTextBlock.cs:152-160` (condensed, the line references are exact) - the step
sits after the fetch, so the early return of `:155` skips it:

```csharp
            if (!scratch.Reuse)
            {
                // Deviation (see Draw): an id the port does not model draws no line (todo 223).
                if (stat(id) is not int fetched) return;          /* :155, returns before the step */
                value = fetched;
                scratch[scratch.Cursor] = value;
            }
            else value = scratch[scratch.Cursor];
            scratch.Cursor = scratch.Cursor + 1;                   /* :160 */
```

Every read from the port's panel starts a new block at `Cursor = 3` with `Reuse` off
(`LevelSceneMatchResults.cs:122-131`), and the drawn value is the fetched one, never the word read back -
which is why the drift is invisible today and only the caching of item 2 exposes it.

Port, `src/FutureCop.View/LevelSceneMatchResults.cs:154-155`:

```csharp
    private static int? SessionStat(IReadOnlyList<int> session, int? playerIndex, int id) =>
        id is 12 or 13 or 14 ? PlayerResultsStats.Read(session, playerIndex, id) : null;
```

Port, `src/FutureCop.View/LevelSceneMatchResults.cs:122-133` (`RenderResultsStream`): a **new**
`ResultsTextBlockScratch { Cursor = FirstStatWord }` per read, i.e. `Reuse` false, so every
`ResultRows` access is treated as retail's first frame and reads the live `GameSession` words.

`tests/FutureCop.Assets.Tests/ResultsTextBlockTests.cs:139-151` pins both deviations: the test writes the
session words after the first results frame and asserts the panel follows the second write
("nothing is latched by the panel", `:149-151`), and asserts that only the three session-word rows are
drawn (`:139-143`). Fixing this todo flips those assertions; they must be replaced, not weakened.

## Task

1. Model the player-block ids of `gGetPlayerResultsStat` for the two results columns: `values[id]` for the
   ids 0..11, the two s32 words of the player block (`gGetPlayerResultsStat.c:78`), the front-end words of
   `:48-61` (already ported) and the `a + b` sum of `:89-90`, with the defaults-table fallback `:66`/`:86`
   for the no-player column. Read the values from the live player unit of each column, not from a new
   side channel.
2. Freeze the raw words like retail: latch the words of the first results draw per screen entry and
   re-render the cache (`ResultsTextBlockScratch.Reuse`) instead of re-reading the session, matching
   `gDrawPlayerResultsScreen.c:201` + `gDrawResultsTextBlock.c:79-84`. Keep the cursor reset to 3 per
   frame (`:121`).
3. Advance the raw-word cursor exactly like `gDrawResultsTextBlock.c:85` - once per stat code, before the
   value is formatted and independent of whether the reader modelled the id - so the words the cache latches
   keep the retail indices. Do not make the drawn line of an unmodelled id depend on that step.
4. Keep the deviation comments in code and test truthful: after the port no longer differs, remove them.

## Acceptance

- A test on the scene path (`LevelScene.AdvanceSoloFrame` into the results screen, as
  `ResultsTextBlockTests.SoloResultsPanelDecodesTheRetailColumnWithTheLiveSessionWords` already does)
  asserts that a player-block id of the retail middle stat stream (`D_8009AC2C`, ids 0x13/0x0F/0x10/0x11/0x12)
  draws a line with the player's value, for both the player and the opponent column.
- A test asserts that a second write to a session word after the first results frame does **not** change
  `ResultRows` (the cache is latched), and that a re-entry clears the cache.
- A test asserts the cursor advance of an unmodelled id: a stream whose first stat code is an id the port
  does not model and whose second is a modelled one draws the modelled value on both the first frame and
  the reuse frame of the same entry. With the early return the reuse frame reads the modelled word for the
  unmodelled row and an unwritten word for the modelled one.
- Mutation 1: returning null for the player-block ids again turns the first test red.
- Mutation 2: dropping the reuse flag (re-reading the live words) turns the second test red.
- Mutation 3: moving the cursor step back behind the null return turns the cursor test red.
- Restore byte-identically after each mutation, rebuild, and report the assets suite (and the Gpu suite,
  since the panel's rows change) with 0 failed and 0 skipped.

## Stat-word writer audit (player block +0x00..+0x2F, `struct Player` of gGetPlayerResultsStat.c:2)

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

## Status

IN_PROGRESS (task/1212b-223). The three deviations of the todo are ported and proven on the production
path: `ResultsTextBlockTests.SoloResultsPanelDrawsThePlayerBlockRowsOfBothColumns` (the eight rows of
D_8009AC2C on both columns), `...ResultsWordRowsFreezeOnTheFirstDrawAndTheNextEntryClearsThem` (the
cache of the first draw and the per-entry reset) and
`...AnUnansweredStatWordStillStepsTheCursorSoTheNextRowKeepsItsIndex` (the unconditional cursor step),
plus the host vectors of `...PlayerBlockIdsFollowTheCHostVectors`. What remains open is the writer
side of the block: the ids 15..19 draw now, but their words are the zero of a fresh block because no
ported code writes them (audit above). The file stays because the audit is part of this todo.

## Open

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
