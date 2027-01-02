Status: PARTIAL — the name editor (pkg 1224), `ProfileNameGlyphEncoder` (pkg 1227), and in pkg 1230 the hub Save screen, the Load page, the boot transfer on both hosts, the saved sound words, the retail player-setup and controller-setup drawing and the grid cursor bars are delivered. README now describes profile loading. Open: the items listed under "Open" and Kai's check.

## Scope decision (Kai, 2026-12-27, updated later the same day)

Physical controller rumble actuator integration is **deferred and not required** for TODO 322 or pkg/1230; it is not an acceptance or integration blocker. The ported rumble-related plumbing (saved rumble setting bytes, the normalized per-port flag and its option setter) **stays as delivered** — do not cut it out of the Load/apply integration. Removing all rumble things later is tracked in TODO 374.

## Delivery (2026-12-27): name screens, sound words and VAGM stream

This section supersedes the older ones below where they differ.

**Player setup** (`D_800A37A8`/`D_800A37D8`). `PlayerSetupScreen` ports the draw pass of
`gUpdateAndDrawFrontEndMenu.c:308-372` with the draw actions of the Ready, Name and Skill items, the
heading and the status line. The cursor of the name grid is an opaque flat quad (`POLY_F4` 0x28, link 10),
not a gouraud box: 2 pixels high at `y + font height + 2`, in the shade of `D_8009F3F8`, under the glyph
drawn in colour 8 (`gHandleNameEntryGrid.c:175-196`). The label grid of the Save screen has the same bar 1
pixel high (`gHandleProfileSlotWidget.c:405-419`). `gResetNameEntryState` (`func_8007AB0C`), the Square
press behind the prompt "Clear All Letters", is on the Delete key. The TV remote has no key for it.

**Controller setup** (`D_800A3748`). `gDrawVehicleSchematic` (`func_8007C0F8`) draws the button layout, not a
vehicle, and heads it with the name of the pad that opened the screen (`:119`, `D_800A6FE0 + slot * 9`).
`ControllerSetupScreen` ports it with `gDrawProfileSlotScreen`, `gSnapshotControllerPresets` and
`gHandleControllerSetupAction`. It opens from item 5 of the options panel, and accept applies the preset to
the port's pad mapping. `FrontEndAtlas` loads the `Ctin`/`Ctdt` sprite atlas of `FE.MIS` for the picture.

Both menu hosts draw menus in software into a 640x480 frame, so these packets are rasterised there
(`FrontEndQuadRaster`, `TextGlyphRaster`); no menu goes through the level GPU path. Without a readable
archive the panels keep their host text rows.

**Name readers.** `asm/us/main.s` forms the address of `D_800A6FE0`/`D_800A6FE9` only in the title setup
(`0x800779CC`-`0x80077A7C`), the name grid (`0x8007AC2C`, `0x8007AC5C`, `0x8007AF9C`), the controller setup
(`0x8007C108`), the loadout screen (`0x8007DD6C`, `0x8007DF98`), the save (`0x80080BE4`) and the apply branch
(`0x8008169C`). No data word holds the address. HUD and results code therefore has no direct reader, and
nothing is left to port for them. `gShowSaveMenuReading.c` declares the symbol without using it.

**Apply branch.** `ProfileSaveSystem.ApplySelectedProfile` was compared with
`gHandleProfileSlotWidget.c:267-332` statement by statement: both names, the session words, unlocks, flags,
map levels and the list window are written in the C order. Nothing was missing.

**Boot.** The TV host runs the transfer too, before its menu mixer exists (`TvLevelControl.StartFlow`).

**Sound words.** They are globals in retail. `LevelScene` writes them into every mixer the host attaches, so
the level mixer starts with the loaded volumes and the stereo flag.

**VAGM arm.** `gApplySavedAudioSettings.c:51-59` is bound: word 0 stops an active stream
(`func_80024630`), any other word starts an inactive one (`func_8002A16C`). The other front-end callers follow
the same primitives: module load and movie guard, options init (`gInitOptionsScreen.c:67-69`) and options exit
(`gExitOptionsRestoreSound.c:57-61`). `FrontEndModuleStream` supplies the reader words from the `CTRL` chunk of
`FE.MIS`. `MenuMusicLoop`, the up-front decoded menu music of both hosts, plays only while the stream gate is
nonzero, so a muted word silences it. No VAGM block is queued into the mixer ring; the rejected producer of
`2485f3f`/`3f5b7d7` was not revived.

Evidence: `tests/host/menu-draw/menu_draw_oracle.py` runs the front end of `SLUS_007.39` and writes the
packets of the last frame of 15 pad scripts to `tests/golden/menu-draw.vectors`. `MenuDrawTests` replays the
scripts through `MenuFlow.HandleKey`. Fourteen of them match in every quad and glyph. On the Save screen only
the cursor bar is compared. The two analog-pad scripts pass pad type 7 to the draw function, because the
keyboard host always reports a digital pad. `SavedAudioSettingsTests` covers the sound words, the stream arms
and the TV boot. No test ran on a TV or a console.

## Historical delivery (2026-12-27): boot profile transfer and loaded audio words

This supersedes the "Boot profile transfer: not ported" row of the pkg 1230 table below. The desktop
host runs `gStepBootProfileTransfer` with the retail `0x5DC`-tick floor before the boot movies
(`MenuFlow.RunBootProfileTransfer`); the TV host does not call it. The stereo flag and the three volume words that
`gApplySavedAudioSettings` loads reach the front-end mixer, also when the host attaches it after the
transfer or replaces it after a level (`MenuFlow.FrontEndMixer`).

Open: the last branch of `gApplySavedAudioSettings` is not bound. It stops an
active VAGM stream when the loaded VAGM volume is 0 (`func_80024630`) and starts an inactive one
otherwise (`func_8002A16C`). Here a muted VAGM word is stored and shown, but it does not stop the menu
music. The level mixer does not receive the words.

## Historical delivery (pkg 1230): hub Save to card file

Retail route, executed from `SLUS_007.39` by `tests/host/profile-save/profile_save_oracle.py`: hub item 3
of `D_8009BE28`/`D_8009BD10` pushes the profile panel `D_800A36B8`; each of its ten items is
`func_8008125C`; accepting the label calls `func_80080B70`, `func_80020FDC` and queue mode 3 or 6, and
the manager ends in BIOS `_card_write` (B0:4E). That settles the direction question in the Unknown
section of `gSaveSelectedProfileToCard.c`: it is a save. The second caller, `func_8007FB04`, repeats the
save after a failed transfer.

Port: `MenuFlow.HandleKey` (hub Save row) -> `ProfileSaveSystem` (panel, prompt, transfer steps, record
builder) -> `ProfileCardAdapter` (title encoder, directory lookup, allocation, file read/write) ->
`MemoryCardManager` (`D_8009AB08` state machine) -> `IMemoryCardBios`. The desktop and TV hosts supply
`MemoryCardImage`, a raw 128 KiB card file.

| Item | Status |
| --- | --- |
| Task 1-3, name session, per-player rows, name table | COMPLETED (pkg 1224) |
| Save-to-card copy of both names (`gSaveSelectedProfileToCard.c:116-117`) | COMPLETED |
| `gEncodeProfileNameGlyphs` with a production caller | COMPLETED; overlong names still throw (pkg 1227) |
| Profile slot widget, naming page: list, label grid, overwrite and format prompts, progress password | COMPLETED as text |
| Load page of the main menu (`D_800A36E8`) and the apply branch (`gHandleProfileSlotWidget.c:256-345`) | PARTIAL: the file is read and verified, a profile is not applied |
| Boot profile transfer (`gStepBootProfileTransfer.c`) | not ported |
| Map icons of the detail screen, cursor bar of both glyph grids, status-line bar | not ported; the hosts show a key hint |
| Vehicle schematic header, HUD/results name readers | not ported |
| Kai's desktop/TV save check, PS1 hardware behaviour | not done |

Limits of the card stand-in: every BIOS operation ends on the next vblank, a host I/O error is reported
as a card error, and the bad-sector remapping is not modelled. The event order (SwCARD before HwCARD) is
derived from `func_8001F394`, which skips the first HwCARD event of a transfer; it was not measured on a
console. The stereo and rumble bytes hold their boot values because no ported screen changes them.

`ProfileSaveFlowTests` compares eleven scenarios field by field with the machine-code output, without an
archive and with the disc's `FE.MIS`: names, messages, state trace, text draws, the record, the
`0x948`-byte context, every written sector and the final card.

## Historical delivery (pkg 1227)

Delivered on `task/1227-322` (merge `5b03a83`): `ProfileNameGlyphEncoder.cs`. Names longer than 32
bytes throw `InvalidOperationException` before any write (retail asm `0x80082318` overflows) —
documented deviation; <=32 bytes matches the exact C extent. `D_8009F92C` is kept as a `saveImage`
parameter pending the `func_80080B70` builder port (the shared `gFindCardFileSlot`/`func_80020C90`
boundary was delivered in pkg 1227 and connected to the profile save path in pkg 1230 through
`ProfileSaveSystem` and `MemoryCardManager`, see the Status sections above).

Note (review correction, updated in pkg 1230): `ProfileCardAdapter.cs` is now reached from the
production save flow (`ProfileSaveSystem` calls `FindCardFileSlot` on card-ready and through
`QueueCardFileRead`/`QueueCardFileWrite`).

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

## Historical delivery (2026-12-21, base 08901699d26d921e6b7a754535eb52aca56e602c, task/1224-322b)

Landed on `task/1224-322b` (one commit, not pushed):

- Retail modal name-entry session wired on the player-setup screen for both players.
  `PrecinctAssaultFrontEnd.HandleNameEntryGrid` ports func_8007ABBC's state actions
  (`gHandleNameEntryGrid.c:94-151`): action 3 toggles the per-player edit flag
  `MenuDepth[player]` (D_8009F8C0, `:95-100`), entering zeroes the cursor D_8009F8F8
  (`:101`) and encodes the D_800A6FE0 slot into the eight D_800A3928 cells (`:102`),
  leaving decodes them back (`:97-98`); actions 4/5 step the glyph with wraparound over
  the 64-entry alphabet (`:106-131`), actions 1/2 move the cursor over the eight cells
  (`:133-151`), all gated on the flag. `MenuFlow.HandleKey` dispatches accept to action 3
  (`gUpdateAndDrawFrontEndMenu.c:241`), gates the row move on the flag while still
  dispatching 4/5 (`:279-296`) and 2/1 (`:300-304`), and back decrements the flag without
  the decode, i.e. cancels (`:258-266`). The Setup panel renders the open grid with the
  cursor cell bracket-framed (text form of the gouraud box, `:153-206`) for P1 and P2;
  P2's own name item (asm/us/main.s:162786) now opens P2's session in 2P.
- Per-player name table `PlayerNameTable` (D_800A6FE0, 9 bytes/player) in
  `PrecinctAssaultFrontEnd`; boot fills it from text ids 0xC8/0xD2 with the executable
  defaults "Play 1"/"Play 2" as fallback (`gSetupTitleScreenPlayerNames.c:53-64`;
  asm/us/main.s:167457-167465 — the disc resolves them to "Player 1"/"Player 2"). The
  Loadout panel reads the table (`gDrawLoadoutScreen.c:79-81,108`), listing the committed
  name first in each player's block. Direct keyboard typing survives only as a host
  convenience inside the open session and never writes the table directly.
- Tests re-derived against the retail session, not deleted:
  `QTypesIntoTheNameInsteadOfQuitting` and `SetupNameRowHoldsEightRetailGlyphs`
  (MenuFlowTests.cs) now open/commit the session with Enter; the panel pins in
  `PanelsDescribeSetupZoneListAndLoadout` and `LoadoutPanelUsesTheRetailWeaponNames`
  moved to the retail boot names and the new loadout name row. New production-path file
  `tests/FutureCop.Assets.Tests/NameEntrySessionTests.cs` drives HandleKey from the main
  menu into Setup, opens the session, steps glyphs and cursor (wraparound both ways),
  commits, and asserts the Setup and Loadout panels show the new name — 1P and, through
  P2's own row and pad keys, 2P (including back-cancels-without-commit).
- Filtered runs (retail env, unpiped, rc on the next line):
  `MenuFlowTests|FrontEndTextTests|NameEntrySessionTests` — Failed 0, Passed 85,
  Skipped 0, rc 0; `TvMenuFocusTests` (Gpu) — Failed 0, Passed 6, Skipped 0, rc 0.
  Extra regression filters `TvLevelControlTests|CrimeWarEntryTests|CrimeWarCoopListMarkerTests|PrecinctAssaultParityTests|BitmapPanelTests`
  — Failed 0, Passed 30, Skipped 0, rc 0.
- Mutation proof (final bytes): mutated the action-5 glyph wrap in
  `HandleNameEntryGrid` (`up = 0` → `up = 1`), rebuilt `--no-incremental`;
  `NameEntrySessionTests` turned red — Failed 2, Passed 0, Skipped 0, rc 1
  ("Name: [B]" instead of "[A]"; P2 glyph walk off by one). Restored byte-identically,
  sha256 before == after:
  `03050d0e8ebe938d521e49788f1a2b189eb519307fde4bf331c1f8cbc4a9c4d0`
  (src/FutureCop.Game/PrecinctAssaultFrontEnd.cs), rebuilt, green again (85 / 6, rc 0).
- Digests: none moved. No golden/split vector or frame digest covers this path; the
  shared `precinct-assault.vectors`/`menu-navigation.vectors` ops are unchanged and
  `PrecinctAssaultParityTests`/`MenuNavigationTests` stay green. Frame-0 digests
  untouched (no rendering code changed).

## Open

- Done in pkg 1227 and pkg 1230, kept for reference: **Round-8 parity addition (audit base `8e01ee034052e67ad08fae648d2911ea24845d9c`):** when implementing the save-to-card copy below, also port `gEncodeProfileNameGlyphs` (`func_800822CC`, `src/game/boot-frontend/gEncodeProfileNameGlyphs.c:32-47`) and transfer `tests/host/leaf_queue_r8_harness.c:919`. It clears 0x40 bytes at save-image `+4` and writes one mapped s16 glyph per source byte; this is distinct from `NameEntryGlyphs.Encode`. Preserve the C extent behavior and escalate unsafe overlong input rather than inventing different retail semantics. The card directory slot scan shares the same production card adapter (delivered in pkg 1227 and connected in pkg 1230).
- Kai's check of the new screens on the desktop and the TV. The Tizen sources were not built against the
  Tizen SDK here.
- The menu music ignores the size of a nonzero VAGM word, and a restarted stream continues at the sample
  where it stopped instead of the start of a block. Both need the streamed `VAGM` producer of the front end.
- Options panel: item 0 (accept), item 4 (sound mode), the gauges and the cancel branch that restores the
  entry volumes (`gExitOptionsRestoreSound.c:47-52`) are not ported; the volume rows stay host text.
- Controller setup: the analog-pad drawing is ported but unreachable, because no host reports an analog pad.
  The rumble flag and its prompts are left out (TODO 374).
- Save screen: the two backdrop tiles, the separator and the map icons of `gDrawProfileDetailScreen` are not
  drawn.
- The skill row of the setup screen steps through three values; `D_8009F3C1` never opens the fourth
  (`gStepPlayersOptionPane.c:65-71, :91-100`).
- Names longer than the encoder's buffer still throw (pkg 1227).
- Host conventions kept, not retail: P1 may type/backspace inside the open session (P2
  has no letter keys on the shared keyboard and edits by glyph stepping, as retail);
  Escape cancels player 0's session before player 1's (one key for both pads' back);
  Q quits unless P1's name session is open.
