using FutureCop.Game;

namespace FutureCop.View;

public enum MatchOutcome { Victory, Defeat }

/// <summary>
/// The two stat columns of the results screen: the registered player's and its opponent's
/// (<see cref="ResultStatColumn"/>). The opponent column is the no-player selection in a solo
/// Sky Captain match, i.e. the Sky Captain's session words.
/// </summary>
public readonly record struct MatchResultStats(ResultStatColumn Player, ResultStatColumn Opponent);

/// <summary>
/// One row of the retail results table: the centre label and the value each player side prints on the
/// same line (<see cref="LevelScene.ResultRows"/>).
/// </summary>
public readonly record struct MatchResultRow(string Label, string Player, string Opponent);

public sealed partial class LevelScene
{
    // gBindGameSessionPointers (80069B1C) binds session +0xEC, pointer-bank word 2, to
    // gScreenResetFlag. RPNS op 30 writes the same word that the screen loop decrements.
    private const int ScreenCountdown = 2;
    private const int ResultWord = 0x40 / 4;
    private const int DefeatWord = 0x44 / 4;

    // The retail calls of func_80028164 that draw the table this panel shows: the centre label stream
    // at x = 0xA0 colour 9 and the middle stat stream at x = 0x46 (player 1) and x = 0xFA (player 2)
    // colour 8 (gDrawPlayerResultsScreen.c:157,164,167).
    private const int CentreLabelX = 0xA0;
    private const int MiddleStatX = 0x46;
    private const int OpponentStatX = 0xFA;
    private const int CentreLabelColour = 9;
    private const int StatColour = 8;
    // gDrawPlayerResultsScreen.c:120 resets the raw-word cursor before its eleven block calls.
    private const int FirstStatWord = 3;

    private int _soloResultsRoundCounter;
    private ResultsTextBlockData? _resultsTextData;
    private bool _resultsTextDataLoaded;

    /// <summary>
    /// Solo results round counter, mirroring retail <c>gGameSession +0x4C</c> on results entry
    /// (initialized to 0 in <c>gGameMain.c:207</c> and written as 0 on fresh solo CONFT entry in
    /// <c>gHandleProfileListItem.c:150-180</c> because <c>D_8009B4E4[3].unk1F == 0</c>). Isolated
    /// from <see cref="RpnsVmState.GameSession"/>[19] because the port copies the separate Sky
    /// Captain AI strategy default <see cref="SkyCaptainSystem.Economy"/>.<c>S4C</c> (4) into slot
    /// 19 via <see cref="PurchasePadSystem.SyncFromEconomy"/>.
    /// </summary>
    internal int SoloResultsRoundCounter
    {
        get => _soloResultsRoundCounter;
        set => _soloResultsRoundCounter = value;
    }

    /// <summary>The solo Precinct Assault result, latched when the retail screen countdown expires.</summary>
    public MatchOutcome? MatchResult { get; private set; }

    /// <summary>
    /// The solo round the results screen presents: <see cref="SoloResultsRoundCounter"/> plus one,
    /// snapshotted with <see cref="MatchResult"/> on the single frame that enters the results screen
    /// (gDrawPlayerResultsScreen 80028164:108-118). Null outside a solo match.
    /// </summary>
    public int? ResultRound { get; private set; }

    /// <summary>
    /// The stat ids 12..14 of both results columns, read from the live session words like the
    /// retail draw does (gDrawPlayerResultsScreen 80028164:169-174 -> gDrawResultsTextBlock:80 ->
    /// gGetPlayerResultsStat). The first column is the registered player, indexed by its control
    /// +0xC1 slot (<see cref="MechBody.Port"/>); the second is the other player, or the no-player
    /// selection (0x22/0x1A/0x20) in a solo Sky Captain match, where 80028164:125-129 passes 0
    /// because gSinglePlayerEntity is set.
    /// </summary>
    public MatchResultStats ResultStats => _walker is { } walker && _purchasePads is { } pads
        ? new MatchResultStats(
            PlayerResultsStats.ReadColumn(pads.VmState.GameSession, walker.Port),
            PlayerResultsStats.ReadColumn(pads.VmState.GameSession,
                _skyCaptain?.Record is { Id: > 0 } ? null : _secondPlayer?.Port))
        : default;

    /// <summary>
    /// The results table rows the panel prints, decoded from the retail streams by
    /// <see cref="ResultsTextBlock"/> (gDrawResultsTextBlock, func_80027F80): the centre label stream
    /// (D_8009ABF0) and, for both player sides, the middle stat stream (D_8009AC2C), paired by the
    /// line they draw on. The streams, the label table and the two formats come from SLUS_007.39 at
    /// run time (<see cref="ResultsTextBlockData"/>); a row whose stat is unavailable draws nothing
    /// in either column and is omitted here.
    /// </summary>
    public IReadOnlyList<MatchResultRow> ResultRows => BuildResultRows();

    private IReadOnlyList<MatchResultRow> BuildResultRows()
    {
        if (_walker is not { } walker || _purchasePads is not { } pads || ResultsTextData() is not { } data)
            return Array.Empty<MatchResultRow>();

        var session = pads.VmState.GameSession;
        int? opponent = _skyCaptain?.Record is { Id: > 0 } ? null : _secondPlayer?.Port;
        var labels = RenderResultsStream(data, data.CenterLabelCodes, CentreLabelX, CentreLabelColour,
            _ => null);
        var player = RenderResultsStream(data, data.MiddleStatCodes, MiddleStatX, StatColour,
            id => SessionStat(session, walker.Port, id));
        var rival = RenderResultsStream(data, data.MiddleStatCodes, OpponentStatX, StatColour,
            id => SessionStat(session, opponent, id));

        var rows = new List<MatchResultRow>();
        foreach (var label in labels)
        {
            string? left = ValueAt(player, label.Y);
            string? right = ValueAt(rival, label.Y);
            if (left is null && right is null) continue;
            rows.Add(new MatchResultRow(label.Text, left ?? string.Empty, right ?? string.Empty));
        }
        return rows;
    }

    /// <summary>
    /// One block of func_80027F80 with the scratch block func_80028164 uses: cursor 3 and reuse off.
    /// Retail sets word 0 after its first drawn frame (gDrawPlayerResultsScreen.c:200) and then
    /// re-renders the cached words; the port's panel is read from the live session bank instead, so
    /// every read is the first retail frame. The cache itself is ported and tested in
    /// <see cref="ResultsTextBlockScratch"/>.
    /// </summary>
    private static List<ResultsTextLine> RenderResultsStream(ResultsTextBlockData data, byte[] stream,
        int x, int colour, Func<int, int?> stat)
    {
        var lines = new List<ResultsTextLine>();
        var scratch = new ResultsTextBlockScratch { Cursor = FirstStatWord };
        ResultsTextBlock.Draw(data.Labels, stream, x, colour, stat, ResultTextWidth, scratch, lines);
        return lines;
    }

    /// <summary>
    /// func_80049340 returns twice the summed glyph advance. The text panel carries no retail glyph
    /// metrics, so the port keeps the fixture unit of the host harness (eight per glyph,
    /// tests/host/leaf_entity_harness.c:334-341); the panel prints the decoded text without the
    /// retail x, so only the call sequence and the centring arithmetic depend on it.
    /// </summary>
    private static int ResultTextWidth(string text) => text.Length * 8;

    /// <summary>The value drawn on line <paramref name="y"/>, if the stream drew one there.</summary>
    private static string? ValueAt(List<ResultsTextLine> lines, int y)
    {
        foreach (var line in lines) if (line.Y == y) return line.Text;
        return null;
    }

    /// <summary>
    /// gGetPlayerResultsStat (func_80059E9C) for the ids the port models: 12, 13 and 14 are the
    /// session words 0x21/0x19/0x1F plus the signed player index (<see cref="PlayerResultsStats"/>).
    /// Every other id reads the player block (values[id], the s32 sums and the walker/hover time
    /// words of gGetPlayerResultsStat.c:64-97), which the port does not model yet.
    /// </summary>
    private static int? SessionStat(IReadOnlyList<int> session, int? playerIndex, int id) =>
        id is 12 or 13 or 14 ? PlayerResultsStats.Read(session, playerIndex, id) : null;

    /// <summary>
    /// The retail table of the running mission's disc image, loaded once. Null before the level
    /// state exists and in a checkout without the executable.
    /// </summary>
    private ResultsTextBlockData? ResultsTextData()
    {
        if (!_resultsTextDataLoaded)
        {
            _resultsTextDataLoaded = true;
            _resultsTextData = ResultsTextBlockData.LoadForMission(MissionPath);
        }
        return _resultsTextData;
    }

    private static void InitializeMatchResults(RpnsVmState vm)
    {
        // The solo Sky Captain Cact header action sets +0x44 to 1 and +0x40 to 0
        // (gCreateModuleAssetFromHeader; CONFT.MIS Cact 287, file offset 0x18AAE6).
        // The scene does not run the general SHDR script pass; mirror just its result setup.
        vm.GameSession[ResultWord] = 0;
        vm.GameSession[DefeatWord] = 1;
    }

    private void AdvanceMatchResults(int dt)
    {
        if (_skyCaptain?.Record is not { Id: > 0 } || _purchasePads is not { } pads) return;
        var vm = pads.VmState;
        int remaining = vm.SessionPointerBank[ScreenCountdown];
        if (remaining <= 0) return;

        // 80028618 calls 80027D9C after the gameplay frame, so even the frame whose script
        // starts the countdown subtracts its full delta. Expiry stores -1 and enters results (0xD).
        remaining -= dt;
        vm.SessionPointerBank[ScreenCountdown] = remaining > 0 ? remaining : -1;
        if (remaining > 0) return;

        // 80028164 chooses the P1 LOSER label on equality, WINNER otherwise. In CONFT.MIS
        // the red goal action writes +0x40 = 1; the blue goal leaves the boot value of 0.
        MatchResult = vm.GameSession[ResultWord] == vm.GameSession[DefeatWord]
            ? MatchOutcome.Defeat : MatchOutcome.Victory;

        // 80028164:108-118 initializes only when its cache is still empty, i.e. on the first results
        // draw; this frame is that draw for the port, and AdvanceFrame returns before this method
        // again while MatchResult is set. The round text is formatted only when gPlayerCount == 1.
        if (_secondPlayer is null && ResultRound is null)
            ResultRound = LatchSoloRound(ref _soloResultsRoundCounter, MatchResult.Value);
    }

    /// <summary>
    /// The solo counter of the first results draw (gDrawPlayerResultsScreen 80028164:108-118): the
    /// display is the round counter plus one, and that counter steps by one only when the two result
    /// words differ (<c>gScratchBlockPtr[2] == 0</c>), which is the victory case. Returns the
    /// snapshot the later draws re-render unchanged.
    /// </summary>
    internal static int LatchSoloRound(ref int roundCounter, MatchOutcome outcome)
    {
        int round = roundCounter + 1;
        if (outcome == MatchOutcome.Victory) roundCounter = round;
        return round;
    }
}
