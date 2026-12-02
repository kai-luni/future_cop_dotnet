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

## Parity audit

- **.NET vs PS1 — documentation defect only.** `PurchasePadSystem.cs:1062-1066` still has the stale `:228-235` suffix. The real decode is `gRunSoloSessionFrame.c:136-139` and `gRunSessionFrame.c:184-191`; the split-screen range 228–235 is the world/zone tail.
- **Resolution.** Cite the two real decode sites separately or keep only the solo one. Do not infer the full purchase UX from that decode; Todo 111 traces the debit and prompt separately.
- **Reuse.** No C test to transfer for a comment correction; keep the existing pad tests unchanged.
- **New tests.** No runtime test. Check each cited line against the reference and verify the source diff is comment-only.

## Acceptance

- Every `file:line` in that comment resolves in the reference tree, and no range points past the end
  of its file or at an unrelated statement.
- No code change; `git diff` shows the comment block only.
