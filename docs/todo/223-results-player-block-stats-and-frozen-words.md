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

## Open

- The stat vocabulary behind the ids is still unresolved in the reference (`gGetPlayerResultsStat.c:35-36`,
  `gDrawResultsTextBlock.c:54-55`); which row of the retail stream shows which counter must come from the
  retail data, not from a guess. `ResultsTextBlockTests.cs:112` shows the middle stream ends on the five ids
  0x13/0x0F/0x10/0x11/0x12, and `gDrawResultsTextBlock.c:86-92` formats the ids from 15 on as a 300-tick
  time, so 0x13 is a time and 0x0F..0x12 decimals - the meaning of each counter is not confirmed.
- When the retail cache is cleared again is not confirmed. Word 0 is only written by the 0xC8 allocation
  (`gDrawPlayerResultsScreen.c:108-111`), which runs when `gScratchBlockPtr == 0`; the reference does not
  show who frees that block, so the port has to decide the per-match reset explicitly and say so.
- Word 2 (the session comparison flag, `:111`) is read for the WINNER/LOSER choice and the solo counter at
  `:141-161` and `:178-182`; the port keeps that decision outside the block today
  (`LevelSceneMatchResults`). Whether the todo should also move it into the block is a design question, not
  a parity one.
