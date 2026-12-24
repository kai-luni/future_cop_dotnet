## Problem

Kai (playtest, 2026-12-24): the Sky Captain in Precinct Assault feels like it has far too little
life and dies too fast.

## Evidence

- Port: `src/FutureCop.View/LevelSceneSkyCaptain.cs:35` (`SkyCaptainType = 0x25`),
  `:1207` (`Health = MaxHealth = (short)record.Health`), `:1292` (write-back to the drone body),
  `:109` (`Difficulty` mirrors `DroneStrategy.Glob.S4C`, the session word +0x4C),
  `:441` (`StrategicDroneInit.ClampDifficulty`). `src/FutureCop.Game/StrategicDrone.cs:43` holds
  only the clamp; no health scaling for the drone's max-health word was found by grep in
  `src/FutureCop.Game`.
- Retail: `src/game/gameplay-ai/gInitStrategicDrone.c:180-197` (`func_800331CC`, the drone spawn
  path reached from `gHandleStrategicDroneMessage.c:85,109` message 2) scales the drone's max
  health `unk1E` with the session word `gGameSession->unk4C`: `w < 6` subtracts
  `((7 - w) >> 1) * (unk1E >> 2)`, `w >= 8` adds `(w - 7) * (unk1E >> 3)`, and copies the result
  into the current health `unk1C`; `:167-176` scales `unkF4` the same way.
  `:198` then stores a derived value into the gauge record.
- Not yet pinned: whether the port applies that health scaling at all (the spawn path in
  `LevelSceneSkyCaptain.cs:271-380` prepares from the type-0x25 record), which record field feeds
  `record.Health` on shipped Precinct Assault maps, and the per-hit damage the captain actually
  receives in the port versus retail.

## Task

Measure before fixing: build the shipped Precinct Assault captain through the production path and
compare max health, current health and damage per hit against `func_800331CC`. If the difficulty
scaling (`gInitStrategicDrone.c:180-197`) or the base health is missing or different, port it with
C citations. If nothing diverges, record the negative with the measured numbers. Do not touch the
Crime War Sky Captain path or the drone strategy tick beyond what the measured divergence needs.

## Acceptance

- Either the port applies the original health computation with cited `file:line` and a regression
  test on the production spawn path (mutation proof: arm disabled -> RED, restored byte-identically
  -> GREEN, rebuilt), or a measured negative naming the exact C lines, the shipped record and the
  numbers that show retail and port agree.
- Kai's gameplay check: the captain survives noticeably longer in Precinct Assault at the same
  difficulty.
