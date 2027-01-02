using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Production-path tests of the retail modal name-entry grid on the Precinct Assault player-setup
/// screen (todo 322). MenuFlow.HandleKey drives the real menu from the main menu into Setup, opens
/// the edit session with accept, steps glyphs and the cursor with the arrows, and commits; the
/// Setup and Loadout panels then read the committed name table D_800A6FE0
/// (gHandleNameEntryGrid.c:94-206, gUpdateAndDrawFrontEndMenu.c:241-304,
/// gDrawLoadoutScreen.c:79-81,108). The flows use a nonexistent front-end archive, so boot keeps
/// the executable default names "Play 1"/"Play 2" (gSetupTitleScreenPlayerNames.c:57,64;
/// asm/us/main.s:167457-167465) and no assertion depends on the disc.
/// </summary>
public class NameEntrySessionTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9,
        Backspace = 22, W = 25, S = 39, D = 40, H = 43, C = 54, O = 32, P = 33;

    private static MenuFlow NewFlow() =>
        new("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);

    private static string[] Panel(MenuFlow flow) =>
        flow.Panel((_, fallback) => fallback)!.Entries.ToArray();

    // gHandleNameEntryGrid.c:94-103 (action 3 toggles the session), :106-131 (4/5 step the glyph
    // with wraparound over the 64-entry alphabet), :133-151 (1/2 move the cursor over the eight
    // cells); gUpdateAndDrawFrontEndMenu.c:279-304 gates the row move on the edit flag, not the
    // handler dispatch.
    [Fact]
    public void SoloNameSessionStepsGlyphsAndCursorThenCommitsToThePanels()
    {
        var flow = NewFlow();
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Down);                               // name row
        Assert.Equal(1, flow.Selected);

        flow.HandleKey(Enter);                              // open the edit session
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);        // D_8009F8C0[0] edit flag
        Assert.Equal(0, flow.FrontEnd.NameEntryCursor[0]); // D_8009F8F8[0] cursor at cell 0
        Assert.Equal(1, flow.Selected);                     // row highlight unchanged
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: [P]"));   // framed cursor cell

        // Host convenience inside the session: clear the cells, then step cell 0 with the arrows.
        for (int i = 0; i < NameEntryGlyphs.CellCount; i++) flow.HandleKey(Backspace);
        flow.HandleKey(Down);                               // action 5: space glyph 63 wraps to 0 ('A')
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: [A]"));
        Assert.Equal(1, flow.Selected);                     // the row highlight did not move
        flow.HandleKey(Up);                                 // action 4: glyph 0 wraps to 63 (space)
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: [ ]"));
        flow.HandleKey(Down);                               // back to 'A'

        for (int i = 0; i < NameEntryGlyphs.CellCount; i++) flow.HandleKey(Backspace);
        foreach (uint key in new[] { W, C, O, P }) flow.HandleKey(key);   // type "WCOP" into the cells
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: [W]COP"));

        flow.HandleKey(Right); flow.HandleKey(Right);       // action 1: cursor to cell 2
        Assert.Equal(2, flow.FrontEnd.NameEntryCursor[0]);
        Assert.Equal(1, flow.Selected);
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: WC[O]P"));
        flow.HandleKey(Down);                               // action 5: 'O' (14) -> 'P' (15)
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: WC[P]P"));
        flow.HandleKey(Up);                                 // action 4: back to 'O'
        Assert.Contains(Panel(flow), e => e.StartsWith("Name: WC[O]P"));
        flow.HandleKey(Left); flow.HandleKey(Left); flow.HandleKey(Left); // action 2: 2 -> 1 -> 0 -> 7
        Assert.Equal(7, flow.FrontEnd.NameEntryCursor[0]); // cursor wraparound (:146-148)

        flow.HandleKey(Enter);                              // commit: decode into D_800A6FE0 (:97)
        Assert.Equal(0, flow.FrontEnd.MenuDepth[0]);
        Assert.Equal("WCOP", flow.PlayerName);
        Assert.Contains(Panel(flow), e => e == "Name: WCOP");

        // The loadout panel reads the same table (gDrawLoadoutScreen.c:108).
        flow.HandleKey(Up); flow.HandleKey(Enter);          // Ready -> hub
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);                              // zone list
        flow.HandleKey(Enter);                              // confirm -> loadout
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal("WCOP", Panel(flow)[0]);
    }

    // The retail 2P setup table carries one name item per player (asm/us/main.s:162759 P1,
    // :162786 P2, player byte 1); P2 edits through its own row with its own pad keys (W/A/S/D/H
    // on this host) and its own edit flag D_8009F8C0[1].
    [Fact]
    public void TwoPlayerSessionEditsP2NameThroughP2OwnRow()
    {
        var flow = NewFlow();
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(2, flow.FrontEnd.Session.Players);

        flow.HandleKey(S);                                 // P2 row 0 -> 1 (name row)
        flow.HandleKey(H);                                 // P2 accept: open P2's edit session
        Assert.Equal(1, flow.FrontEnd.MenuDepth[1]);
        Assert.Equal(0, flow.FrontEnd.MenuDepth[0]);       // P1's flag untouched
        Assert.Equal(0, flow.FrontEnd.NameEntryCursor[1]);
        Assert.Equal(0, flow.Selected);                    // P1's row highlight untouched
        Assert.Contains(Panel(flow), e => e.StartsWith("P2 > Name: [P]"));

        // P2 has no letter keys on this host, so the glyphs are stepped with the pad arrows -
        // exactly the retail path. Walk each cell to a known glyph: 'A' 'C' 'E' then spaces.
        int[] target = { 0, 2, 4, 63, 63, 63, 63, 63 };    // "ACE" plus padding
        for (int cell = 0; cell < NameEntryGlyphs.CellCount; cell++)
        {
            int current = flow.FrontEnd.NameEntryCells[NameEntryGlyphs.CellCount + cell];
            int steps = (target[cell] - current) & 63;     // action 5 steps +1 with wraparound
            for (int i = 0; i < steps; i++) flow.HandleKey(S);
            Assert.Equal(target[cell], flow.FrontEnd.NameEntryCells[NameEntryGlyphs.CellCount + cell]);
            if (cell < NameEntryGlyphs.CellCount - 1) flow.HandleKey(D);   // action 1: cursor right
        }
        Assert.Equal(7, flow.FrontEnd.NameEntryCursor[1]);
        Assert.Contains(Panel(flow), e => e.StartsWith("P2 > Name: ACE"));

        flow.HandleKey(H);                                 // P2 accept: commit the session
        Assert.Equal(0, flow.FrontEnd.MenuDepth[1]);
        Assert.Equal("ACE", flow.FrontEnd.PlayerName(1));
        Assert.Equal("Play 1", flow.FrontEnd.PlayerName(0));   // P1's name untouched
        Assert.Contains(Panel(flow), e => e == "P2 > Name: ACE");

        // Back cancels without commit (gUpdateAndDrawFrontEndMenu.c:258-266): reopen (the cursor
        // resets to cell 0, gHandleNameEntryGrid.c:101), step a glyph, Escape, table unchanged.
        flow.HandleKey(H);
        Assert.Equal(1, flow.FrontEnd.MenuDepth[1]);
        flow.HandleKey(S);
        flow.HandleKey(Escape);
        Assert.Equal(0, flow.FrontEnd.MenuDepth[1]);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal("ACE", flow.FrontEnd.PlayerName(1));

        // Both players ready -> hub -> zone list -> loadout; the panel reads both name slots
        // (gDrawLoadoutScreen.c:79-81).
        flow.HandleKey(W);                                 // P2 row 1 -> 0
        flow.HandleKey(Enter);                             // P1 ready
        flow.HandleKey(H);                                 // P2 ready -> hub
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);                             // zone list
        flow.HandleKey(Enter);                             // confirm -> loadout
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        var entries = Panel(flow);
        Assert.Contains(entries, e => e == "P1 Play 1");
        Assert.Contains(entries, e => e == "P2 ACE");
    }
}
