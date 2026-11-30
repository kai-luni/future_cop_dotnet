## Problem

The purchase-pad audit comment cites the solo frame for the controller decode but keeps a trailing
line range that belongs to the split-screen frame — and that range is not the decode there either.
Both halves of the reference are wrong, so a reader checking the claim finds nothing.

## Evidence

- `src/FutureCop.Game/PurchasePadSystem.cs:1041-1044`: "The controller word decoded in
  `gRunSoloSessionFrame.c:136` is for the map/view toggle, not these gates `(:228-235)`."
- The solo decode is correct: `gRunSoloSessionFrame.c:136` calls
  `gDecodeButtonEdge(player->unk30, &player->unk31C)`.
- `gRunSoloSessionFrame.c` is 224 lines, so `:228-235` cannot be a solo-frame range.
- In the split-screen frame the decode sits at `gRunSessionFrame.c:186`; lines `:228-235` there are
  the entity/zone tail (`gUpdateMapZoneTriggers`, `gProcessDeferredEntityUpdates`,
  `gRunEntityWorldTick`), not a controller read.
- Found in the PR #37 review at `87ddbeb`; comment-only, no behaviour involved.

## Task

Make every citation in that comment resolve and say what it claims: cite the solo decode at
`gRunSoloSessionFrame.c:136`, and if the split-screen comparison is wanted, cite
`gRunSessionFrame.c:186`; drop `:228-235` entirely. Leave the rest of the audit comment (zone
occupancy, entity contact, walker-mode gate) untouched.

## Acceptance

- Every `file:line` in that comment resolves in the reference tree, and no range points past the end
  of its file or at an unrelated statement.
- No code change; `git diff` shows the comment block only.
