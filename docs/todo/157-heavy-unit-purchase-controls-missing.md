## Problem

In Precinct Assault, the purchase controls for the heavy tank and large aircraft are missing in the running game. The player cannot find how to buy either unit.

## Evidence

- Kai reported this while accepting the playtest of PR #52 (`ff3104f`). The report does not name the map or establish whether the world pad, a prompt, or an enable condition is missing.
- `PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought` finds the CONFT Dreadnought pad (Cact 47) and exercises its purchase script after explicitly enabling it. This does not prove that the window exposes it at the right moment. Identify the corresponding aircraft pad from the original mission rather than assuming it uses the same path.
- Todo 111 tracks the general purchase input and prompt. This report is about reaching the heavy-unit purchase controls in normal play.

## Task

Identify the heavy tank and aircraft purchase records, their enable conditions, and the original visible controls. Trace each from the mission data through the production Precinct Assault scene and correct the missing behavior without inventing a prompt or removing a retail gate.

## Acceptance

- In a retail-data playtest, the heavy tank and aircraft purchase controls are visible and usable in the locations and states in which the original offers them.
- A valid purchase for each unit debits the correct bank once and launches the expected unit through the production input and scene path. The regression exercises the real enable path rather than forcing the pad enabled.
