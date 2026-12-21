## Problem

Kai, 2026-12-21: "name changing in the menu does not work yet, i thinks its in the precinct assault menu"

Verified at port head `33dd6fd`: on the Precinct Assault player-setup screen (port
`MenuScreen.Setup`) the Name row ignores the confirm key and the arrow keys. Enter and
Space do nothing, Left/Right do nothing, Up/Down move the row highlight away instead of
editing; the name changes only by typing letter keys on the host keyboard, and in a
two-player session player 2's Name row has no handler at all. The edited name also goes
nowhere: it is rendered only in the setup panel and reaches no loadout screen, HUD,
results or save. Kai's menu guess is right — retail puts the name row on the
precinct-assault player-setup (mission select) screen, one item per player.

## Evidence

C (read at `future-cop-lapd-ps1` head `76bbd14`):

- Menu path. `gSetupFrontEndMenus.c:162-179` registers the 1P/2P mission-select
  descriptors `D_800A37A8`/`D_800A37D8` with item tables `D_8009BAE0` (3 items) and
  `D_8009BB34` (7). The shipped table data (`asm/us/main.s:162712-162733`) shows 1P
  item 1 carrying handler `0x8007ABBC` at `0x8009BB00` (`main.s:162721`) with text id
  `0x05DC` (Name), between Ready (`0x010C`) and Skill (`0x05E6`); the 2P table carries
  the same name handler at `0x8009BB70` (P1, `main.s:162759`) and `0x8009BBC4` (P2,
  player byte 1, `main.s:162786`).
- Buttons and edit session. Accept dispatches action 3 to the selected item's handler
  (`gUpdateAndDrawFrontEndMenu.c:241`); up/down dispatch actions 4/5 (`:285`, `:296`),
  left/right actions 2/1 (`:300`, `:304`), while the selection move is gated on the
  per-player edit flag `D_8009F8C0` (`:279`, `:290`), so arrows edit instead of moving
  while the flag is set. `gHandleNameEntryGrid.c:94-103` (action 3) toggles the session:
  entry encodes the stored name into eight glyph cells (`D_800A3928 + idx*8`), exit
  decodes them back into the name table `D_800A6FE0 + idx*9`; `:106-131` step the glyph
  under the cursor with wraparound over the 64-entry alphabet, `:133-151` move the cursor,
  `:153-206` draw the grid with the framed cursor cell. Back leaves without committing
  (`gUpdateAndDrawFrontEndMenu.c:253-266`).
- What the name feeds. Boot fills `D_800A6FE0`/`+9` from text ids `0xC8`/`0xD2`
  (`gSetupTitleScreenPlayerNames.c:53-64`); the loadout screen draws it
  (`gDrawLoadoutScreen.c:79-81` 2P, `:108` 1P); the vehicle schematic header draws it
  (`gDrawVehicleSchematic.c:119`); the profile slot widget reads it
  (`gHandleProfileSlotWidget.c:271`); save-to-card copies both names into the card record
  (`gSaveSelectedProfileToCard.c:116-117`).

Port (read at `33dd6fd`):

- `MenuFlow.cs:396-418` (Setup key handling) has no accept branch for the Name row:
  Enter (keycode 36) reaches the typing branch at `:413-416` but `KeyName`
  (`MenuFlow.cs:1666-1671`) maps only keycodes 10-19/24-33/38-46/52-58, so Enter and
  Space (65) yield `'\0'` and nothing happens; horizontal is handled only for the Skill
  row (`:405`); vertical always moves the highlight (`:399-403`). There is no modal edit
  session, glyph grid or cursor — the "edit" begins by highlighting the row
  (`BeginNameEdit` `:402`, `:579`, defined `:616`) and proceeds by direct keyboard typing
  (`TypeNameCharacter` `:631-638`, `DeleteNameCharacter` `:641-647`), a host convention.
- Two-player setup gates every name branch on `player == 0` (`MenuFlow.cs:579`, `:603`,
  `:606-607`), so P2's Name row does nothing, and the panel prints no P2 name (`:1026`).
- The name lives only in `MenuFlow.PlayerName` (`MenuFlow.cs:85`), rendered only in the
  Setup panel (`:1026`, `:1035`); the Loadout panel (case at `:1082`) renders Ready plus
  three weapon rows and no name, where retail draws it (`gDrawLoadoutScreen.c:79-81`,
  `:108`). A repo-wide grep for `PlayerName` at this head finds no consumer in
  `src/FutureCop.*`; no name table equivalent to `D_800A6FE0` exists (only the comment in
  `src/FutureCop.Game/NameEntryGlyphs.cs:11`), so HUD, results and save never see the
  edited name.

## Task

1. Wire the Name row to the retail edit session on the player-setup screen: accept
   toggles the per-player edit flag (the `D_8009F8C0` equivalent in
   `PrecinctAssaultFrontEnd`/`MenuFlow`), entering encodes the stored name into the eight
   cells (`NameEntryGlyphs.Encode`, `MenuFlow.cs:616`) and leaving decodes them back
   (`CommitNameEdit`, `:624`), in the C order of `gHandleNameEntryGrid.c:94-103`; back
   cancels without the decode (`gUpdateAndDrawFrontEndMenu.c:253-266`).
2. While the flag is set, route up/down to glyph stepping with wraparound over the
   64-entry alphabet and left/right to cursor movement over the eight cells instead of
   moving the row highlight (`gHandleNameEntryGrid.c:106-151`;
   `gUpdateAndDrawFrontEndMenu.c:279-304`), and render the grid with the framed cursor
   cell (`gHandleNameEntryGrid.c:153-206`) instead of the plain name.
3. Give both players their own name row in two-player setup (retail items at
   `main.s:162759`/`:162786`) and keep the committed names in a front-end name table
   equivalent to `D_800A6FE0` (9 bytes per player) that the loadout panel reads
   (`gDrawLoadoutScreen.c:79-81`, `:108`); any ported profile/save path must copy them
   like `gSaveSelectedProfileToCard.c:116-117`. Keep the C function boundaries,
   wraparound and state order; direct keyboard typing may stay only as a host convenience
   inside the retail session.

## Acceptance

- A production-path test drives `MenuFlow.HandleKey` from the main menu through 1P
  Precinct Assault into Setup, highlights the Name row, presses Enter and asserts the
  edit session opened (flag set, grid with the cursor at cell 0); arrows then step the
  glyph and move the cursor without moving the row highlight; a second Enter commits and
  both the Setup and Loadout panels show the new name. Without the fix the confirm is a
  no-op and the test fails. The same flow in 2P changes P2's name through P2's own row.
- The existing name tests pin the current keyboard-typing convention
  (`QTypesIntoTheNameInsteadOfQuitting`, `SetupNameRowHoldsEightRetailGlyphs`,
  `tests/FutureCop.Assets.Tests/MenuFlowTests.cs:1406-1450`) and must be re-derived
  against the retail session, not deleted.
- Filtered runs stay green: `MenuFlowTests` and `FrontEndTextTests`
  (FutureCop.Assets.Tests) and `TvMenuFocusTests` (FutureCop.Gpu.Tests).
