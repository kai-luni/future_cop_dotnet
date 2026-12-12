## Problem

Retail runs the per-frame voice update func_800462D0 in every front-end frame, so menu voices age
and become stealable over time. The port's menu hosts never run that update on the front-end mixer.
Menu voices are only freed because the port frees a voice when its sample ends, which retail never
does. The two differences hide each other, but menu sound allocation is not retail-faithful: e.g.
fast menu presses that retail drops at the bank cap still play in the port once their samples end.

## Evidence

- Original:
  - `gRunInteractiveScreenLoop.c:59-60` (func_80027EE4): every front-end frame calls
    `gUpdateSoundVoiceAssignments()` (func_800462D0) before `gUpdateAndDrawFrontEndMenu()`.
  - `gUpdateSoundVoiceAssignments.c:153-173, :216-225`: the clamped tick delta (0..0x12C) is
    subtracted from every positive D_8009F744 priority, which is what lets a later class-1 request
    steal a held voice (`gAllocPrioritySoundVoice.c:70-86`).
  - Retail has no voice-end release. The only `jal func_80046698` sites are func_800457B8,
    func_800462D0 x2, func_80046A34, func_80046B04, func_80046E88, func_80046F9C and
    func_80047554 x2 (`asm/us/main.s`). No code reads SPU ENDX (`0x19C(`). Bank `voices` (+0x12)
    only drops in func_80046804.
  - FE.MIS menu move 0x47: bank 0x02, unk13 = 7, unk14 = 4. Four same-period moves hold the bank at
    priority 276. A fifth request (176) is dropped until func_800462D0 has decayed them.
- Port:
  - `src/FutureCop.Audio/SoundMixer.cs` `MixAdditive` (the comment marked "Deviation" at `:1128`)
    releases a voice when its PCM ends.
  - `tools/FcMainMenu/Program.cs` (`MenuAudio`, `PlayMenuSound` `:142`, `MixAdditive` `:171`) and
    `tools/FcMainMenu.Tizen/MenuAudio.cs` (`:65`, `:110`) play menu sounds but never step the FE
    mixer. Its only `StepTicks` (`:71`) is fed by `LevelTicksAdvanced`, which fires during level
    frames only (`tools/FcMainMenu.Tizen/Program.cs:75`).
  - `WeaponSoundTests.MenuAndWeaponEventsReachMixersAcrossSceneTransitions` drives the FE mixer
    with an explicit `StepTicks(0x12C)` per key press (todo 234), which the hosts do not do.

## Task

Run the front-end func_800462D0 update once per front-end frame in both menu hosts, using the frame
tick delta. Then remove the PCM-end release from `SoundMixer.MixAdditive` so a finished voice stays
allocated until a steal, as in retail (keep it silent). Check that the level and FE paths still
free voices only through the retail sites.

## Acceptance

- A host-path test shows the FE mixer decays held menu voices once per front-end frame by the frame
  ticks (red when the update is removed or doubled).
- With the PCM-end release removed, a test plays a menu sound past its sample end and shows the
  voice stays allocated (silent) until a later request steals it after decay. It is red with the
  release restored.
- Fast repeated menu presses within 100 ticks drop the request over the bank cap, as in retail.
- Full retail Assets and Gpu suites green, 0 failed, 0 skipped. Both hosts build.

## Open

- The Tizen host hands `LevelScene` no `SfxMixer` (`tools/FcMainMenu.Tizen/Program.cs:69-75`,
  `StartLevelAudio` `:117`). Its level mixer is stepped only through
  `LevelTicksAdvanced -> StepTicks` with locomotion ticks (`steps * 8`), not the frame delta.
  The scene's func_800462D0 positional-channel pass (8-channel cap, re-bucketing) and the scene's
  world-sound producers therefore never run on Tizen. Decide whether Tizen should hand the scene
  its mixer like the desktop host and drop its step.
- The desktop `LevelAudio.StepTicks` (`tools/FcMainMenu/Program.cs:242`) has no caller since
  todo 234 moved the level update into `LevelScene`.
