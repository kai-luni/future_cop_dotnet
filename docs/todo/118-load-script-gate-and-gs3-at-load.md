## Problem

`PurchasePadSystem.LoadFromMission` runs every record's two inline load scripts, but it ignores two
facts of `gCreateModuleAssetFromHeader`: a record whose first load script returns a zero low byte is
never allocated at all, and the scripts run before the session mode word `gs[3]` is `1`. Four CONFT
`Cact` records gate their second script on `gs[3] == 1`, so in the port the writes that second script
makes never happen while retail performs them.

## Evidence

- Allocation gate: `gCreateModuleAssetFromHeader.c:77-80` runs
  `gInterpretEntityScript((u8 *)obj + 0x38, 0, -1, 0)` and jumps to `done` when the low byte of the
  result is 0. The `gAllocMemory` block below it is then skipped, so the record has no asset block at
  all - and because `next = data + obj->unk30` (`:78`) is only interpreted after that test, the
  second script does not run either.
- Port: `src/FutureCop.Game/PurchasePadSystem.cs:502-522` skips the second script when the low byte is
  0 (matching `:79-82`) but never skips the record itself: nothing tests the gate before the pad is
  built and the `tACT` packet is walked.
- `gs` is `gGameSession` (`D_8009FA94`): read opcode `0x10` is `gGameSession[a]`
  (`gInterpretEntityScript.c:16`), write opcode `0x1d` is `gGameSession[a] = b` (`:29`); countdowns
  are written by `0x1f` (`:31`, stored `* 5`) and script vars by `0x20` (`:32`).
- `gs[3]` is byte `+0x0C` of the session block, i.e. the mode word: `gGameSession->unk0C == 2` is the
  two-player branch (`gInitModeDependentState.c:55`) and `gInitializeMissionModule.c:210` maps the
  same word to `1`/`2` for the demo flag. The block is heap allocated behind the `D_8009FA94` pointer
  (`gInitRuntime.c:38`), so the store that sets it has no fixed address in the disassembly.
- The port seeds it only at `src/FutureCop.View/LevelScene.cs:512`, i.e. after
  `PurchasePadSystem.LoadFromMission` (`:499`) has already executed every load script, so the scripts
  see `gs[3] == 0`.
- CONFT.MIS (`build/disc/files/PA/CONFT.MIS`) `Cact` records gated that way, with the file offset of
  the SHOC/SHDR header, the first script and the second-script offset:
  - 287 at `0x18AA98`, second at `+0x0A`: first `83 10 81 21 93 10 83 25 2c` =
    `gs[3] == 1 && gs[0x13] < 3`.
  - 295 at `0x18AE64`, second at `+0x0F`: first `83 10 81 21 93 10 82 23 2c 93 10 86 25 2c` =
    `gs[3] == 1 && 2 < gs[0x13] < 6`.
  - 296 at `0x18AF94`, second at `+0x0F`: first `83 10 81 21 93 10 85 23 2c 93 10 89 25 2c` =
    `gs[3] == 1 && 5 < gs[0x13] < 9`.
  - 297 at `0x18B0C4`, second at `+0x0A`: first `83 10 81 21 93 10 88 23 2c` =
    `gs[3] == 1 && 8 < gs[0x13]`.
- All four second scripts are the same bytes:
  `80 81 1f 80 88 1f 80 8f 20 80 98 20 81 91 1d 80 90 1d 80 9b 1d ... 80 a2 1d 81 a8 1d 82 a9 1d
  83 aa 1d 84 ab 1d`, i.e. countdown 1 = 0 and countdown 8 = 0 (`0x1f`), script vars `0xF` and `0x18`
  = 0 (`0x20`), then `gs[0x11] = 1`, `gs[0x10] = 0`, `gs[0x1B..0x22] = 0` and `gs[0x28..0x2B] = 1..4`
  (`0x1d`).

## Task

1. Honour the allocation gate for every non-`Csac` request the loader walks: when the first load
   script reports a zero low byte, allocate and build nothing for that record, exactly as
   `gCreateModuleAssetFromHeader.c:77-83` does. The second script keeps its existing
   "only when the low byte is non-zero" rule.
2. Execute the load scripts with the session mode word already correct: seed `gs[3] = 1` for 1P
   before `LoadFromMission` runs any script (move the `LevelScene.cs:512` assignment ahead of `:499`)
   instead of after it.
3. Cover both facts with a regression test that drives the production load path over CONFT and pins
   countdowns 1/8 and script vars `0xF`/`0x18` after the parse, plus one record whose gate is closed.

## Parity audit

- **.NET vs PS1 — both loader differences still present.** `PurchasePadSystem.cs:512-524` drops only script 2 on a zero low byte, then still reads the packet. `LevelScene.cs:499-513` sets the mode after the load scripts; it also places markers/static assets from records earlier (`:470-483`). Retail `gCreateModuleAssetFromHeader.c:72-99` skips both script 2 and allocation when the first gate is closed. The four CONFT expressions are mutually exclusive over `gs[0x13]`; they are not supposed to all run during one load.
- **Resolution.** Seed the verified mode (and difficulty/other operands) at session creation. Evaluate non-`Csac` header gates once in retail stream order and share their eligibility with every relevant asset/actor/pad/trigger consumer; do not fix just the pad table or double-execute script side effects. Keep the `Csac` exception and distinguish the missing-startup-reset fix from previously fixed Cact 12 behaviour.
- **Reuse.** `tests/host/rpns-purchase/harness.c` seeds `gs[3]` and can be extended for the gate and countdowns; `PurchasePathTests.ConftMis_LoadActions_ZeroCact12CountdownsThatCfunTriggersTest` guards existing load ordering. The VM harness alone does not test loader allocation.
- **New tests.** Use representative difficulty values spanning the four original gates, with nonzero sentinel state before load. Check the one eligible record, its script-2 writes before frame 1, and no assets/handlers from closed records. Add closed-in-2P and nonzero-with-zero-low-byte controls. Mutate the mode seed and packet/asset gate independently; verify both failures and run the existing spawn/purchase suite.

## Acceptance

- In 1P the four CONFT `Cact` records 287/295/296/297 run their second script during the load, so
  countdowns 1 and 8 and script vars `0xF`/`0x18` are 0 before the first frame; the test fails when
  `gs[3]` is still 0 at load time.
- A record whose first load script returns a zero low byte produces no pad and no asset; the test
  fails when the gate is dropped.
- Existing purchase, respawn and PA timing tests stay green, and the full retail suite is green.

## Open

- Which readers consume countdowns 1 and 8: `gStepScriptVmCountdowns.c:11` decrements the 32-word
  bank, but the Cfun/Cact trigger scripts that test those two indices are not traced.
- Whether SLIM.MIS and JOKE.MIS carry the same gated records: only CONFT was parsed. The port's
  tag walk was checked for script content earlier (`PurchasePadSystem.cs:502-511`), not for a zero
  low byte gate on those two missions.
- The store that sets `gs[3]` is unverified: the session block sits behind the `D_8009FA94` pointer,
  so no fixed address exists in the disassembly and the claim rests on the mode comparisons above.
- What closing the gate does to the other consumers of those `Cact` ids (pad slots vs. spawn registry
  entries) once no asset exists for them.
