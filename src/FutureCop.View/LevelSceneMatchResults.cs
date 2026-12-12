using FutureCop.Game;

namespace FutureCop.View;

public enum MatchOutcome { Victory, Defeat }

/// <summary>
/// The two stat columns of the results screen: the registered player's and its opponent's
/// (<see cref="ResultStatColumn"/>). The opponent column is the no-player selection in a solo
/// Sky Captain match, i.e. the Sky Captain's session words.
/// </summary>
public readonly record struct MatchResultStats(ResultStatColumn Player, ResultStatColumn Opponent);

public sealed partial class LevelScene
{
    // gBindGameSessionPointers (80069B1C) binds session +0xEC, pointer-bank word 2, to
    // gScreenResetFlag. RPNS op 30 writes the same word that the screen loop decrements.
    private const int ScreenCountdown = 2;
    private const int ResultWord = 0x40 / 4;
    private const int DefeatWord = 0x44 / 4;

    private int _soloResultsRoundCounter;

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
