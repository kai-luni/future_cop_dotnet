using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// The draw pass of gUpdateAndDrawFrontEndMenu (func_80078DD0) for the player-setup descriptors
/// D_800A37A8 and D_800A37D8: the item loop (:308-365) with the item handlers' action 0, the +0x18
/// callback gDrawMenuCommandsRow (func_8007B17C) and the status line (gDrawSlotStatusLine,
/// func_80078B98). Both descriptors have width 0, so the panel tile (:323-325) is never emitted.
/// </summary>
public static class PlayerSetupScreen
{
    private enum Handler { Ready, Name, Skill }

    /// <summary>One item record (gUpdateAndDrawFrontEndMenu.c:5-17): +0x0F player, +0x10/+0x12 position,
    /// +0x15 font, +0x16 text id, +0x18 colour (-1 for the default 15). All are enabled, carry no icon and
    /// align 0x0C.</summary>
    private readonly record struct Item(int Player, int X, int Y, int Font, int TextId, int Colour, Handler Handler);

    // D_8009BAE0 (asm/us/main.s:162712).
    private static readonly Item[] Items1P =
    {
        new(0, 0xA0, 0x9E, 1, 0x64, -1, Handler.Ready),
        new(0, 0xA0, 0x58, 2, 0x5DC, 0x10, Handler.Name),
        new(0, 0xA0, 0x73, 2, 0x5E6, 0x10, Handler.Skill),
    };

    // D_8009BB34 (asm/us/main.s:162734) from item 1 on; item 0 is disabled and has no text.
    private static readonly Item[] Items2P =
    {
        new(0, 0x64, 0x9E, 1, 0x64, -1, Handler.Ready),
        new(0, 0x64, 0x51, 2, 0x5DC, 0x10, Handler.Name),
        new(0, 0x64, 0x73, 2, 0x5E6, 0x10, Handler.Skill),
        new(1, 0xDC, 0x9E, 1, 0x64, -1, Handler.Ready),
        new(1, 0xDC, 0x51, 2, 0x5DC, 0x10, Handler.Name),
        new(1, 0xDC, 0x73, 2, 0x5E6, 0x10, Handler.Skill),
    };

    // D_8009BEEC, indexed by the label of a D_8009F8F0 value (gStepPlayersOptionPane.c:117-133).
    private static readonly ushort[] SkillLabels = { 0x640, 0x64A, 0x654, 0x65E };

    /// <param name="selected">The selected row of each player: 0 Ready, 1 Name, 2 Skill.</param>
    public static void Draw(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, int selected, int secondSelected)
    {
        var status = new StatusLine();
        bool twoPlayers = pa.ActiveMenu == PrecinctAssaultMenus.PlayerSetup2P;
        int players = twoPlayers ? 2 : 1;
        for (int player = 0; player < players; player++)
        {
            var items = twoPlayers ? Items2P.AsSpan(player * 3, 3) : Items1P;
            int current = player == 0 ? selected : secondSelected;
            for (int row = 0; row < items.Length; row++)
            {
                var item = items[row];
                // gHandlePlayerJoinSelection (func_8007A5F0) swaps the text id of the two-player Ready
                // items between 0x64 and 0x6E (D_8009BB66 / D_8009BBBA).
                int textId = !twoPlayers || item.Handler != Handler.Ready ? item.TextId
                    : player == 0 ? pa.ScaleP1 : pa.ScaleP2;
                int colour = item.Colour == -1 ? 15 : item.Colour;
                if (row == current)
                {
                    colour = 0x11;
                    MenuHighlight.Apply(frame, pa.GameClock, pa.MenuDepth[player] != 0);
                }
                frame.DrawTextId(item.X, item.Y, colour, textId, 4, 8, item.Font);
                if (item.Handler == Handler.Name) DrawNameEntryGrid(pa, frame, player, item.X, item.Y);
                else if (item.Handler == Handler.Skill) DrawSkill(pa, frame, player, item.X, item.Y);
            }
        }
        for (int player = 0; player < players; player++)
            DrawCommandsRow(pa, frame, status, player, twoPlayers, player == 0 ? selected : secondSelected);
        status.Draw(frame);
    }

    /// <summary>
    /// Action 0 of gHandleNameEntryGrid (func_8007ABBC, gHandleNameEntryGrid.c:153-206). An open session
    /// draws the eight cells with the cursor bar under the selected one, whose glyph takes colour 8;
    /// otherwise the committed name of D_800A6FE0 is centred.
    /// </summary>
    private static void DrawNameEntryGrid(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, int player, int x, int y)
    {
        y += 10;
        if (pa.MenuDepth[player] == 0)
        {
            var name = pa.PlayerNameTable.AsSpan(player * 9, 9);
            int end = name.IndexOf((byte)0);
            if (end >= 0) name = name[..end];
            frame.Text.DrawString(name, x - frame.Text.Measure(name).Width / 2, y, 0xF);
            return;
        }
        if (frame.Fonts.CurrentFont is not { } font) return;
        int cellWidth = 0, cellHeight = 0;                         // font entry +0x08 / +0x06
        foreach (var glyph in font.Glyphs)
        {
            cellWidth = Math.Max(cellWidth, glyph.Width);
            cellHeight = Math.Max(cellHeight, glyph.Height);
        }
        int step = pa.GetMenuByte(pa.ActiveMenu + 5) == 1 ? cellWidth + 1 : cellWidth;   // :164-167
        x -= step * 4;
        Span<byte> text = stackalloc byte[1];
        for (int i = 0; i < NameEntryGlyphs.CellCount; i++)
        {
            text[0] = NameEntryGlyphs.Alphabet[pa.NameEntryCells[player * NameEntryGlyphs.CellCount + i]];
            int colour = 0xF;
            if (i == pa.NameEntryCursor[player])
            {
                int shade = MenuHighlight.Shade(pa.GameClock);
                frame.FlatQuad(x, y + cellHeight + 2, cellWidth, 2, 10, shade, shade, shade);
                colour = 8;
            }
            frame.Text.DrawString(text, x + (cellWidth - frame.Text.Measure(text).Width) / 2, y, colour);
            x += step;
        }
    }

    /// <summary>Action 0 of gStepPlayersOptionPane (func_8007A7A0, gStepPlayersOptionPane.c:106-144).
    /// Only a two-player Precinct Assault session shows a second value; otherwise it is centred.</summary>
    private static void DrawSkill(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, int player, int x, int y)
    {
        int value = player == 0 ? pa.PlayerSelection : pa.PlayerSelection2;
        int label = value switch { 2 => 0, 1 => 1, 0 => 2, 3 => 3, _ => -1 };
        if (pa.Session.Split != 1 || pa.Session.Players != 2)
        {
            if (player != 0) label = -1;
            x = 0xA0;
        }
        if (label != -1) frame.DrawTextId(x, y + 0xC, 0xF, SkillLabels[label], 4, 8, 1);
    }

    /// <summary>gDrawMenuCommandsRow (func_8007B17C): the heading and the selected item's prompts.</summary>
    private static void DrawCommandsRow(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, StatusLine status, int player,
        bool twoPlayers, int row)
    {
        if (player == 0)
            frame.DrawTextId(0xA0, pa.Session.Players == 2 ? 0x37 : 0x41, 0x10, pa.Session.Split == 1 ? 0x438 : 0x42E, 4, 8, 1);
        int column = twoPlayers ? player + 1 : 0;
        switch (row)
        {
            case 1 when pa.MenuDepth[player] != 0:
                status.Queue(((pa.GameClock >> 9) & 1) != 0 ? 0x6C2 : ((pa.GameClock >> 10) & 1) != 0 ? 0x6E5 : 0x6D6, 0, column);
                status.Queue(0x6E0, 1, column);
                break;
            case 1: status.Queue(0x6EA, 0, column); status.Queue(0x44C, 1, column); break;
            case 2: status.Queue(0x6B8, 0, column); status.Queue(0x44C, 1, column); break;
            case 0: status.Queue(0x6AE, 0, column); status.Queue(0x44C, 1, column); break;
        }
        if (((pa.GameClock >> 9) & 1) != 0) status.Queue(0x10CC, 1, column);
    }
}

/// <summary>
/// The controller-setup screen D_800A3748 behind item 5 of the options panel (asm/us/main.s:162704):
/// gSnapshotControllerPresets (func_8007C088) on entry, gHandleControllerSetupAction (func_8007C80C) for
/// input and gDrawProfileSlotScreen (func_8007C6F0) with gDrawVehicleSchematic (func_8007C0F8), which
/// despite its name draws the button layout, as its header the player's name from D_800A6FE0.
/// </summary>
/// <remarks>
/// Not ported: the rumble half - the staged flag D_8009F8D8, its toggle func_8007C940 and the prompts
/// 0x1338/0x133D. Retail shows those only when func_8001EAEC finds a rumble motor, and no pad of this port
/// reports one (todo 374).
/// </remarks>
public sealed class ControllerSetupScreen
{
    private const int CentreX = 0xA0, CentreY = 0x69;

    /// <summary>D_8009BEF4 (asm/us/main.s:163021): x, y, x2, y2, amount, y3, flag as offsets from the
    /// centre; the button word at +8 is <see cref="Mech.PadMapping"/>'s.</summary>
    private static readonly sbyte[,] Lines =
    {
        { -37, -30, -21, -18, 0, 0, 0 }, { -37, -20, -25, -14, 0, 0, 0 }, { -37, -10, -24, -2, -12, 11, 0 },
        { -37, 0, -30, 3, -15, 14, 0 }, { -37, 10, -24, 6, -12, 17, 0 }, { -37, 20, -19, 3, -8, 14, 0 },
        { -37, 30, -6, 7, -4, 2, 1 }, { 36, -30, 21, -18, 0, 0, 0 }, { 36, -20, 25, -14, 0, 0, 0 },
        { 36, -10, 23, -3, 0, 0, 0 }, { 36, 0, 30, 2, 0, 0, 0 }, { 36, 10, 24, 7, 0, 0, 0 },
        { 36, 20, 16, 2, 0, 0, 0 }, { 36, 30, 5, 7, 5, 2, 1 },
    };

    /// <summary>D_8009BF9C: the label of each action in the two views.</summary>
    private static readonly ushort[,] Labels =
    {
        { 0x11F8, 0x12C0 }, { 0x120C, 0x12CA }, { 0x1202, 0x1202 }, { 0x1216, 0x1216 }, { 0x123E, 0x123E },
        { 0x1234, 0x1234 }, { 0x122A, 0x122A }, { 0x1220, 0x12D4 }, { 0x1252, 0x1252 }, { 0x1248, 0x1248 },
        { 0x125C, 0x125C }, { 0x1266, 0x1266 }, { 0x1270, 0x1270 }, { 0x127A, 0x127A },
    };

    /// <summary>D_8009C018: the heading of each view and the text ids below the diagram.</summary>
    private static readonly (ushort Heading, ushort[] Footer)[] ViewTexts =
    {
        (0x12E8, new ushort[] { 0x1298, 0x1284, 0x1293, 0x12A2 }),
        (0x12DE, new ushort[] { 0x1298 }),
    };

    private readonly sbyte[] _presets = new sbyte[2];   // D_8009F900
    private readonly byte[] _views = new byte[2];       // D_8009F902

    /// <summary>D_8009F904: the pad that opened the screen and the name slot it shows.</summary>
    public int Slot { get; private set; }
    public int StagedPreset(int port) => _presets[port];
    public int View(int port) => _views[port];

    /// <summary>gSnapshotControllerPresets.c:42-52. Returns the mode byte +5 of the descriptor: only the
    /// opening pad may operate the screen.</summary>
    public byte Open(int slot, int preset0, int preset1)
    {
        Slot = slot;
        _presets[0] = (sbyte)preset0;
        _presets[1] = (sbyte)preset1;
        _views[0] = _views[1] = 0;
        return (byte)(slot == 1 ? 3 : 1);
    }

    /// <summary>gHandleControllerSetupAction.c:50-77. Accept hands the staged preset to
    /// <paramref name="applyPreset"/> (func_8007BFCC); the return value is the sound played, or 0.</summary>
    public int HandleAction(int action, int player, Action<int, int> applyPreset)
    {
        if (player != Slot) return 0;
        switch (action)
        {
            case 3:
                applyPreset(player, _presets[player]);
                return 0;
            case 4 or 5:
                _views[player] ^= 1;
                return 0x46;
            case 1:
                if (++_presets[player] >= 4) _presets[player] = 0;
                return 0x47;
            case 2:
                if (--_presets[player] < 0) _presets[player] = 3;
                return 0x47;
            default:
                return 0;
        }
    }

    /// <summary>gDrawProfileSlotScreen.c:56-78 and the status line.</summary>
    /// <param name="padType">gGetPadType (func_8001EF34) of <see cref="Slot"/>'s port.</param>
    public void Draw(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, int padType)
    {
        frame.FlatQuad(0x20, 0x30, 0x100, 0x90, 0xBB8, 0, 0, 0);
        DrawSchematic(pa, frame, padType == 7);
        var status = new StatusLine();
        bool first = ((pa.GameClock >> 9) & 1) != 0;
        status.Queue(first ? 0x1324 : 0x132E, 0, 0);
        status.Queue(first ? 0x6AE : 0x10CC, 1, 0);
        status.Draw(frame);
    }

    // gDrawVehicleSchematic.c:117-214.
    private void DrawSchematic(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, bool analog)
    {
        int view = _views[Slot], preset = _presets[Slot];
        var (heading, footer) = ViewTexts[view];
        frame.Text.Draw(pa.PlayerNameTable.AsSpan(Slot * 9, 9), 0x28, 0x34, 0xF, 0, 1, 8, 2);
        frame.DrawTextId(0xA0, 0x34, 0xF, heading, 4, 8, 2);
        frame.DrawTextId(0x10E, 0x34, 0xF, 0x12F2, 2, 8, 2);
        frame.Text.Draw(new[] { (byte)('1' + preset) }, 0x10E, 0x34, 0xF, 0, 1, 8, 2);
        frame.AtlasSprite(analog ? 0x49 : 0x48, CentreX, CentreY, 0x14, 0x80, 4, 0x20);

        for (int i = 0; i < 14; i++)
        {
            int x = Lines[i, 0], y = Lines[i, 1], x2 = Lines[i, 2], y2 = Lines[i, 3];
            int amount = Lines[i, 4], y3 = Lines[i, 5];
            bool shared = Lines[i, 6] == 1;
            bool left = i < 7;
            frame.DrawTextId(CentreX + x + (left ? -2 : 2), CentreY + y, 0x10,
                Labels[Mech.PadMapping.PresetSlot(preset, i), view], left ? 2 : 1, 0x20, 2);
            if (analog && amount != 0)
            {
                if (shared) Elbow(frame, x, y, amount, y3, 0x60, 0xC0, 0xFF);
                else if (i == 4)
                {
                    // The one connector that runs down from the button first (:171-184).
                    Line(frame, Math.Min(x2, amount), y2, 1, Math.Abs(y3 - y2) + 1, 0xFF, 0xFF, 0x64);
                    Line(frame, Math.Min(x2, amount), Math.Max(y2, y3), Math.Abs(amount - x2) + 1, 1, 0xFF, 0xFF, 0x64);
                }
                else Elbow(frame, x, y, amount, y3, 0xFF, 0xFF, 0x64);
            }
            if (!analog || !shared) Elbow(frame, x, y, x2, y2, 0x60, 0xC0, 0xFF);
        }
        for (int i = 0; i < footer.Length; i++)
            frame.DrawTextId(CentreX, CentreY + 0x2A + i * 10, 0xF, footer[i], 4, 8, 2);
    }

    /// <summary>The horizontal and the vertical one-pixel quad from a label to a button.</summary>
    private static void Elbow(FrontEndFrame frame, int x, int y, int toX, int toY, int r, int g, int b)
    {
        Line(frame, Math.Min(x, toX), y, Math.Abs(x - toX) + 1, 1, r, g, b);
        Line(frame, toX, Math.Min(toY, y), 1, Math.Abs(toY - y) + 1, r, g, b);
    }

    private static void Line(FrontEndFrame frame, int x, int y, int width, int height, int r, int g, int b) =>
        frame.FlatQuad(CentreX + x, CentreY + y, width, height, 10, r, g, b);
}

/// <summary>Item 5 of the options panel, the only item of D_8009BA38 drawn as a packet here: it opens
/// <see cref="ControllerSetupScreen"/>.</summary>
public static class ControllerOptionItem
{
    /// <summary>The item record at 0x8009BAC4 (asm/us/main.s:162702-162708).</summary>
    public static void Draw(PrecinctAssaultFrontEnd pa, FrontEndFrame frame, bool selected)
    {
        if (selected) MenuHighlight.Apply(frame, pa.GameClock, depth: false);
        frame.DrawTextId(0xA0, 0x9B, selected ? 0x11 : 15, 0x1072, 4, 8, 2);
    }
}

/// <summary>The blink of a selected menu item (gUpdateAndDrawFrontEndMenu.c:332-349).</summary>
internal static class MenuHighlight
{
    // D_8009B3D4: eight triples stepped every 16 clock ticks; D_8009B3E0, used while a session is open, is
    // the fifth of them.
    private static readonly byte[] Cycle =
    {
        0x14, 0x14, 0x1F, 0x18, 0x18, 0x1F, 0x1C, 0x1C, 0x1F, 0x1F, 0x1F, 0x1F,
        0x1C, 0x1C, 0x1F, 0x18, 0x18, 0x1F, 0x14, 0x14, 0x1F, 0x10, 0x10, 0x1F,
    };

    public static void Apply(FrontEndFrame frame, int clock, bool depth)
    {
        int i = (depth ? 4 : (clock >> 4) & 7) * 3;
        frame.SetTextPaletteEntry(0x11, Cycle[i], Cycle[i + 1], Cycle[i + 2]);
    }

    /// <summary>D_8009F3F8[(clock >> 4) &amp; 7] + 0x80, the grey of the cursor bars.</summary>
    public static int Shade(int clock) => PrecinctAssaultFrontEnd.HighlightShadeTableBytes[(clock >> 4) & 7] + 0x80;
}

/// <summary>The two status rows D_800A3578 (gQueueStatusLineText func_80078B34, gDrawSlotStatusLine
/// func_80078B98). Column 0 and 1 share a slot and differ in x; column 2 has its own.</summary>
internal sealed class StatusLine
{
    private readonly (int Text, int X)[,] _slots = new (int, int)[2, 2];

    public void Queue(int textId, int row, int column) =>
        _slots[row, column == 2 ? 1 : 0] = (textId, column switch { 1 => 0x55, 2 => 0xEB, _ => 0xA0 });

    public void Draw(FrontEndFrame frame)
    {
        for (int row = 0; row < 2; row++)
            for (int slot = 0; slot < 2; slot++)
                if (_slots[row, slot] is { Text: not 0 } entry)
                    frame.DrawTextId(entry.X, 0xC7 + row * 11, entry.Text == 0x521C ? 12 : 16, entry.Text, 4, 8, 2);
    }
}
