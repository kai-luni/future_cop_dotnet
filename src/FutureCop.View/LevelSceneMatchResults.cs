using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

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
    // gGameSession +0x4C: the Precinct Assault round word (gGameMain.c:207, gInitStrategicDrone.c:134).
    private const int RoundWord = 0x4C / 4;

    // The retail calls of func_80028164 that draw the table this panel shows: the centre label stream
    // at x = 0xA0 colour 9 and the middle stat stream at x = 0x46 (player 1) and x = 0xFA (player 2)
    // colour 8 (gDrawPlayerResultsScreen.c:164,170,173).
    private const int CentreLabelX = 0xA0;
    private const int MiddleStatX = 0x46;
    private const int OpponentStatX = 0xFA;
    private const int CentreLabelColour = 9;
    private const int StatColour = 8;
    // gDrawPlayerResultsScreen.c:121 resets the raw-word cursor before its eleven block calls.
    private const int FirstStatWord = 3;

    private ResultsTextBlockData? _resultsTextData;
    private bool _resultsTextDataLoaded;

    // The 0xC8 block gDrawPlayerResultsScreen allocates on its first draw
    // (gDrawPlayerResultsScreen.c:108-111). Word 0 is the reuse flag of :201, word 1 the cursor :121
    // resets per frame and words 3 on carry the raw stat words of the first drawn frame. Null outside
    // a results screen entry.
    private ResultsTextBlockScratch? _resultsScratch;

    // The stat block of the two columns (gGetPlayerResultsStat.c:2) belongs to the player entity
    // itself: gDrawPlayerResultsScreen.c:123-129 passes p1 = gPlayerEntities->unkAC and
    // p2 = gPlayerEntity2[0]->unkAC (or 0 in a solo match), which is MechBody.Stats, the state block
    // +0xAC that func_800588D4:249-253 writes while the mission runs. The words of the first draw are
    // therefore the times accumulated during the match, not the zero of a fresh block.

    // gSinglePlayerEntity[0]->defaults (gGetPlayerResultsStat.c:66,86), the defaults table of the
    // module asset. The port builds no module asset, so the table is empty: the no-player column
    // answers the block's zero for the ids 15/16 instead of a retail default.
    private readonly PlayerStatWords _resultsDefaults = new();

    /// <summary>
    /// The live round word <c>gGameSession +0x4C</c> (session word 19) the results screen formats and
    /// advances (gDrawPlayerResultsScreen.c:111-117). Retail keeps one word: gGameMain.c:207 clears it
    /// at boot, the 1P level select writes the chosen row (gHandleProfileListItem.c:150-180), the
    /// Captain ladder load scripts test it, gInitStrategicDrone.c:134-139 clamps it and uses it as the
    /// strategy level, and the round loop carries it into the next module load (gGameMain.c:274-276).
    /// Before the mission's session bank exists it is the round the scene starts with
    /// (<see cref="EnableFiring"/> copies <see cref="PrecinctAssaultSession.LevelRow"/>); setting it
    /// then is the state a round-loop reload or the 1P level-select row leaves.
    /// </summary>
    public int SessionRoundWord
    {
        get => _purchasePads is { } pads ? pads.VmState.GameSession[RoundWord] : _sessionRound;
        internal set
        {
            if (_purchasePads is { } pads) pads.VmState.GameSession[RoundWord] = value;
            else _sessionRound = value;
        }
    }

    /// <summary>
    /// Test-visible attribution switch: when set before the mission loads, the Captain spawn reads this
    /// strategy level instead of the live round word (gInitStrategicDrone.c:134-139). No retail path
    /// sets it; the raster golden attribution forces the port's former fixed level 4 through it to
    /// reproduce the pre-round-word digests in the same replay.
    /// </summary>
    internal int? CaptainStrategyLevelOverride { get; set; }

    /// <summary>
    /// gFinishScreenModule state 9 (gFinishScreenModule.c:115-121, asm func_80025B7C
    /// @ 0x80025C68-0x80025C90): the next screen state the results exit maps from the two result words -
    /// 0 (front end) when <c>+0x40 == +0x44</c>, otherwise 1 (the mission module runs again). Null
    /// without a session bank.
    /// </summary>
    public int? FinishScreenNextState => _purchasePads is { } pads
        ? PrecinctAssaultRoundLoop.FinishResultsState(pads.VmState.GameSession[ResultWord],
            pads.VmState.GameSession[DefeatWord])
        : null;

    /// <summary>The solo Precinct Assault result, latched when the retail screen countdown expires.</summary>
    public MatchOutcome? MatchResult { get; private set; }

    /// <summary>
    /// The solo round the results screen presents: <see cref="SessionRoundWord"/> plus one,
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
            PlayerResultsStats.ReadColumn(pads.VmState.GameSession, OpponentIndex))
        : default;

    /// <summary>
    /// The player index of the second results column, or null for the no-player selection. Retail
    /// passes <c>p2 = gPlayerEntity2[0]-&gt;unkAC</c> and 0 only while <c>gSinglePlayerEntity</c> is set
    /// (gDrawPlayerResultsScreen.c:125-129), which gInitStrategicDrone.c:243 publishes in a
    /// one-player match: a session with a second player entity therefore draws that player's block.
    /// </summary>
    private int? OpponentIndex => _secondPlayer?.Port;

    /// <summary>
    /// The results table rows the panel prints, decoded from the retail streams by
    /// <see cref="ResultsTextBlock"/> (gDrawResultsTextBlock, func_80027F80): the centre label stream
    /// (D_8009ABF0) and, for both player sides, the middle stat stream (D_8009AC2C), paired by the
    /// line they draw on. The streams, the label table and the two formats come from SLUS_007.39 at
    /// run time (<see cref="ResultsTextBlockData"/>). The raw stat words are the ones the first draw
    /// of the screen entry stored (gDrawResultsTextBlock.c:79-84) and every later draw re-reads
    /// (gDrawPlayerResultsScreen.c:201); a row whose stat is unavailable on both sides draws nothing
    /// and is omitted here.
    /// </summary>
    public IReadOnlyList<MatchResultRow> ResultRows => BuildResultRows();

    private IReadOnlyList<MatchResultRow> BuildResultRows()
    {
        if (_walker is not { } walker || _purchasePads is not { } pads || ResultsTextData() is not { } data)
            return Array.Empty<MatchResultRow>();

        var session = pads.VmState.GameSession;
        int? opponent = OpponentIndex;

        // gDrawPlayerResultsScreen.c:121 resets word 1 to 3 on every frame, before its eleven block
        // calls, and the 0xC8 block is allocated only once per screen entry (:108-111). The port draws
        // three of those eleven calls, so the words land at its own indices; the fetch/reuse semantics
        // are retail's.
        var scratch = _resultsScratch ??= new ResultsTextBlockScratch { Cursor = FirstStatWord };
        scratch.Cursor = FirstStatWord;
        var labels = RenderResultsStream(data, data.CenterLabelCodes, CentreLabelX, CentreLabelColour,
            scratch, _ => null);
        var player = RenderResultsStream(data, data.MiddleStatCodes, MiddleStatX, StatColour, scratch,
            id => StatValue(session, walker.Port, walker.Stats, id));
        var rival = RenderResultsStream(data, data.MiddleStatCodes, OpponentStatX, StatColour, scratch,
            id => StatValue(session, opponent, opponent is null ? null : _secondPlayer?.Stats, id));
        // gDrawPlayerResultsScreen.c:201: from the next frame on the words cached above are re-rendered.
        scratch.Reuse = true;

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
    /// One block of func_80027F80 with the scratch block func_80028164 uses: the cursor the caller
    /// reset to 3 and the block's word 0, which decides whether the words are fetched or re-read.
    /// </summary>
    private static List<ResultsTextLine> RenderResultsStream(ResultsTextBlockData data, byte[] stream,
        int x, int colour, ResultsTextBlockScratch scratch, Func<int, int?> stat)
    {
        var lines = new List<ResultsTextLine>();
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
    /// gGetPlayerResultsStat (func_80059E9C) for one results column: the session words of the ids
    /// 12..14 and the player-block ids of the column (<see cref="PlayerResultsStats.Resolve"/>). The
    /// block words are the column player's own (+0x00..+0x2F of its state block); a column without a
    /// player reads <see cref="_resultsDefaults"/> for the ids 15/16 and 0 for 17/18
    /// (gGetPlayerResultsStat.c:66,86,70-71), and the ids from 19 on substitute the registered
    /// player's block (:89).
    /// </summary>
    private int? StatValue(IReadOnlyList<int> session, int? playerIndex, PlayerStatWords? player, int id) =>
        PlayerResultsStats.Resolve(session, playerIndex, player, _walker?.Stats, _resultsDefaults, id);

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

    /// <summary>
    /// func_80027D9C gAdvanceGameplayScreenCountdown (gAdvanceGameplayScreenCountdown.c:50-95,
    /// asm/us/main.s func_80027D9C @ 0x80027D9C-0x80027E64) on the real frame path: gRunGameFrameLoop
    /// (func_80028618) calls it after the session frame while the screen state is 4 or 0xD (asm
    /// 0x80028780-0x8002879C), which is this <see cref="AdvanceFrame"/> call site. The gated body
    /// (<see cref="AdvanceGameplayScreenCountdown"/>) runs the suspension and screen-state-4 gates,
    /// the stream service, the countdown decrement and the expiry arms; the queued-asset tail then
    /// runs on every exit path, exactly as the C harness records it
    /// (tests/host/leaf_entity_r8_harness.c:1042, test_80027D9C).
    /// </summary>
    private void AdvanceMatchResults(int dt, int clockDelta)
    {
        AdvanceGameplayScreenCountdown(dt, clockDelta);
        // gAdvanceGameplayScreenCountdown.c:93-94 (asm 0x80027E48): gLoadQueuedAssets (func_80024EC8)
        // runs unconditionally on every exit path of the countdown advance. The port models
        // func_80024EC8 at mission load only - it has no runtime asset queue - so the tail is
        // recorded as a pass count for the parity pins; no retail side effect is attached to it.
        QueuedAssetTailPasses++;
    }

    /// <summary>
    /// The unconditional gLoadQueuedAssets tail of <see cref="AdvanceMatchResults"/> counted per
    /// call (gAdvanceGameplayScreenCountdown.c:93-94). Test-visible for the parity pins.
    /// </summary>
    internal int QueuedAssetTailPasses { get; private set; }

    /// <summary>
    /// gWasSuspended (D_8009F680), the first gate of func_80027D9C (gAdvanceGameplayScreenCountdown.c:56-58,
    /// asm 0x80027D9C `lbu 0x46C($gp)`). Retail sets the byte on a suspended session frame - the pause
    /// toggle or a missing pad of gRunSoloSessionFrame.c:215-221 and gRunSessionFrame.c:323-336 - and
    /// clears it on the next running frame (gRunSoloSessionFrame.c:169-176) and at mission init
    /// (gInitializeMissionModule.c:111). The port has no pause path (the session-frame suspension is
    /// not ported), so no production code sets the byte; the setter is test-visible to pin the gate
    /// on the real frame path, and a fresh scene starts clear like the mission init clear.
    /// </summary>
    internal bool WasSuspended { get; set; }

    /// <summary>
    /// The gated body of func_80027D9C (gAdvanceGameplayScreenCountdown.c:56-90): the suspension gate
    /// (:56-58), the screen-state-4 gate (:60-62), the stream service (:64), the positive-countdown
    /// decrement (:66-76) and the expiry arms (:78-90) - the -1 store, the split-mode track stops and
    /// the 0xD versus 0xB screen-state transition.
    /// </summary>
    private void AdvanceGameplayScreenCountdown(int dt, int clockDelta)
    {
        if (WasSuspended) return;                    // :56-58
        if (ObjectRegistry.ScreenState != MapObjectRegistry.ScreenStateImmediatePlay) return; // :60-62

        // :64 gServiceStreamRequestQueue (func_80029C34): its only call site in the main executable
        // is this one (asm/us/main.s 0x80027DC4), inside func_80027D9C after the two gates, so the
        // service runs here instead of at the frame close and stays behind the same gates. The method
        // also carries the port's gUpdatePortraitStream deadline check, which retail runs ungated
        // from gUpdateSoundVoiceAssignments (func_800462D0 -> func_8002A26C, asm 0x80046374); the
        // consolidation is unobservable on the ported frame path, where the gates never block.
        ServiceScriptEvents(clockDelta); // gFrameTickCounter is no gFrameDelta sum

        // The port's results subset stays scoped to the Sky Captain match, as before this transfer:
        // the countdown word and the results latch exist only there (todo 312).
        if (_skyCaptain?.Record is not { Id: > 0 } || _purchasePads is not { } pads) return;
        var vm = pads.VmState;
        int remaining = vm.SessionPointerBank[ScreenCountdown];
        if (remaining <= 0) return;                  // :66-68

        // 80028618 calls 80027D9C after the gameplay frame, so even the frame whose script
        // starts the countdown subtracts its full delta (:70).
        remaining -= dt;
        vm.SessionPointerBank[ScreenCountdown] = remaining > 0 ? remaining : -1; // :70 store, :76 -1
        if (remaining > 0) return;                   // :72-74

        // :78-90 expiry: the -1 marker is stored above; session +0x5C selects the transition.
        if (vm.GameSession[RpnsVmState.SessionGameMode] == 1)
        {
            StopPresentPlayerTracks(_walkerWorld, _walker, _secondPlayer);       // :79-86
            ObjectRegistry.ScreenState = MapObjectRegistry.ScreenStateImmediateAlt; // :88, 0xD
        }
        else
        {
            ObjectRegistry.ScreenState = MapObjectRegistry.ScreenStateCountdownExit; // :90, 0xB
        }

        // 80028164 chooses the P1 LOSER label on equality, WINNER otherwise. In CONFT.MIS
        // the red goal action writes +0x40 = 1; the blue goal leaves the boot value of 0.
        // The latch below is the port's results-subset entry and still runs on the 0xB branch:
        // retail PA always carries +0x5C == 1 (gSelectPrecinctAssault1P.c:57), so that branch is
        // synthetic here, and what follows a retail 0xB is the untraced finish-module path (lead-owned).
        MatchResult = vm.GameSession[ResultWord] == vm.GameSession[DefeatWord]
            ? MatchOutcome.Defeat : MatchOutcome.Victory;

        // 80028164:108-118 initializes only when its cache is still empty, i.e. on the first results
        // draw; this frame is that draw for the port, and AdvanceFrame returns before this method
        // again while MatchResult is set. The round text is formatted only when gPlayerCount == 1.
        // The 0xC8 block itself is allocated at the top of that same draw (:108-111), so the entry
        // frame starts with no cached stat words.
        ResetResultsTextBlock();
        if (_secondPlayer is null && ResultRound is null)
        {
            int round = vm.GameSession[RoundWord];
            ResultRound = LatchSoloRound(ref round, MatchResult.Value);
            vm.GameSession[RoundWord] = round;
        }
    }

    /// <summary>
    /// The split-mode track stop of func_80027D9C (gAdvanceGameplayScreenCountdown.c:79-86, asm
    /// 0x80027E18-0x80027E40): with session +0x5C == 1 the expiry calls gApplyAnimationSoundEvent
    /// (func_80047088) with 0x27 - request bit 0x20 plus track 7, the stop of the object's looping
    /// track (gApplyAnimationSoundEvent.c:67-90) - on each present gPlayerEntities[0..1] entry in
    /// slot order. A null slot is skipped and does not hide the other entry
    /// (tests/host/leaf_entity_r8_harness.c:1042). The port's slots are the walker and the second
    /// player, and the stream table the call reads is <see cref="MechWorld.ApplyAnimationSoundEvent"/>'s.
    /// </summary>
    internal static void StopPresentPlayerTracks(MechWorld? world, MechBody? first, MechBody? second)
    {
        if (first is not null) world?.ApplyAnimationSoundEvent(first, 0x27);
        if (second is not null) world?.ApplyAnimationSoundEvent(second, 0x27);
    }

    /// <summary>
    /// Forgets the results stat block, i.e. the <c>gScratchBlockPtr == 0</c> re-allocation of
    /// gDrawPlayerResultsScreen.c:108-111: the next draw fetches the live stat words again instead of
    /// re-rendering the cached ones. The reference does not show which code frees the block, so the
    /// port resets it on every results entry (todo 223, Open).
    /// </summary>
    internal void ResetResultsTextBlock() => _resultsScratch = null;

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
