## Problem

Pressing the purchase button for a small aircraft in Precinct Assault produces no observable purchase or launch.

## Evidence

- Kai reported this while accepting the playtest of PR #52 (`ff3104f`). The map, faction, credits, and player mode at the failed purchase were not recorded. No root cause has been established.
- On CONFT, `PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought` identifies the P1 base helipad as Cact 106 and verifies a one-credit purchase and Csac 34 spawn via `TryTriggerPad`. That test calls the pad directly; it does not show that the button reaches that pad in the window or that the aircraft is visible after launch.
- Distinct from todo 157: here the reported purchase control is present, but pressing it has no effect.

## Task

Reproduce the failed purchase through normal Precinct Assault input with sufficient credits, identify the corresponding retail pad and gates, and trace the press, debit, spawn and visible launch. Fix the verified broken stage without weakening the original restrictions.

## Acceptance

- On the affected pad, a valid purchase press debits the correct bank once and launches the expected small aircraft visibly in the normal game. Merely standing on the pad does not buy it if the original requires a press.
- A regression exercises the real host input and scene path and fails without the fix. Confirm the result in a running-window playtest.
