using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The mission side of Precinct Assault: the entity records of CONFT.MIS (Cact/Csac requests read
/// through the gInitEntityBase header), the outpost capture gTryCaptureObjective (func_8002D1A0) and
/// the score words it raises. Synthetic expectations are computed from the cited C lines; retail ones
/// are the bytes of CONFT.MIS at the cited offsets.
/// </summary>
public class CaptureObjectiveTests
{
    // ---- octagonal distance, func_8002D1A0:144-156 ----------------------------------------------

    [Theory]
    // Small side not above half the large one: big + (small >> 2) - (small >> 6).
    [InlineData(100, 0, 100)]
    [InlineData(1000, 400, 1000 + 100 - 6)]
    [InlineData(-400, 1000, 1000 + 100 - 6)]
    // Blend branch: sum = (s << 6) + (s << 3) + (s << 1) + big + (small << 5), big = sum >> 7,
    // small = big - small. (3,4): s = 7 -> 618 >> 7 = 4, small 1 -> 4.
    [InlineData(3, 4, 4)]
    // (1000,1000): s = 2000 -> 148000 + 1000 + 32000 = 181000 >> 7 = 1414, small 0 -> 1414.
    [InlineData(1000, 1000, 1414)]
    public void OctagonalDistanceFollowsTheShiftChain(int a, int b, int expected) =>
        Assert.Equal(expected, CaptureObjective.OctagonalDistance(a, b));

    // ---- capture, func_8002D1A0:125-200 ----------------------------------------------------------

    /// <summary>The retail outpost parameters (st+0x48..+0x4F of every CONFT type-0x24 record).</summary>
    private static CaptureObjective Outpost(int value92 = 0) => new(112, 0, 0, 0,
        teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400, value92: value92);

    [Fact]
    public void LimitIsReachShiftedPlusRadiusPlus0x4000()
    {
        // :157 limit = (unkFC << 4) + b->unk40 + 0x4000.
        Assert.Equal((0x400 << 4) + 0x4000, Outpost().Limit(0));
        Assert.Equal((0x400 << 4) + 77 + 0x4000, Outpost().Limit(77));
    }

    [Fact]
    public void PlayerJustInsideTheLimitCapturesWithModeOne()
    {
        var outpost = Outpost();
        int limit = outpost.Limit(0);
        Assert.Equal(1, outpost.TryCapture(new CaptureCandidate(12, 1, 1, limit - 1, 0, 0, 0)));
        Assert.Equal(1, outpost.CaptureMode);          // :187 unkFE = mode
        Assert.Equal(1, outpost.Team);                 // :188 unk18 = capturer team
        Assert.Equal(2, outpost.OpposingTeam);         // :192 unkA8 = unkF7 for mode 1
        Assert.Equal(1, outpost.Mark);                 // :195 unk23 = unkF8
        Assert.Equal(60, outpost.Value92);             // :196 unk92 += unkFA * 1
        Assert.Equal(0u, outpost.Flags & 1);           // :200 unk24 &= ~1
    }

    [Fact]
    public void ExactlyAtTheLimitIsNoCapture()
    {
        // :158 returns when dist - limit >= 0.
        var outpost = Outpost();
        Assert.Equal(0, outpost.TryCapture(new CaptureCandidate(12, 1, 1, outpost.Limit(0), 0, 0, 0)));
        Assert.Equal(0, outpost.CaptureMode);
    }

    [Fact]
    public void SecondTeamCapturesWithModeTwoAndDoubleStep()
    {
        var outpost = Outpost(value92: 200);
        Assert.Equal(2, outpost.TryCapture(new CaptureCandidate(16, 1, 2, 0, 0, 1000, 0)));
        Assert.Equal(1, outpost.OpposingTeam);         // :193 unkA8 = unkF6 for mode 2
        Assert.Equal(2, outpost.Mark);                 // :195 unk23 = unkF9
        Assert.Equal((200 + 60 * 2) & 0xFF, outpost.Value92); // :196 u8 wrap of unk92 += unkFA * 2
    }

    [Fact]
    public void CapturedOutpostIsNotTakenAgain()
    {
        var outpost = Outpost();
        Assert.Equal(1, outpost.TryCapture(new CaptureCandidate(12, 1, 1, 0, 0, 0, 0)));
        // :125 returns while unkFE != 0, even for the other team standing on it.
        Assert.Equal(0, outpost.TryCapture(new CaptureCandidate(16, 1, 2, 0, 0, 0, 0)));
        Assert.Equal(1, outpost.Team);
    }

    [Theory]
    [InlineData(1, 3, false)]   // :126 team neither unkF6 nor unkF7
    [InlineData(9, 1, false)]   // :138 a flyer (type 9) is not a capturer
    [InlineData(5, 1, true)]    // :138 ground unit
    [InlineData(0x25, 2, true)] // :138 strategic drone
    public void OnlyListedTypesOfAListedTeamCapture(int type, int team, bool captures)
    {
        Assert.Equal(captures, Outpost().TryCapture(new CaptureCandidate(1, type, team, 0, 0, 0, 0)) != 0);
    }

    [Fact]
    public void BusyPlayerIsRejected()
    {
        // 8002D1A0.c:147 requires the player's control block +0x40 (special.phase) to be zero.
        Assert.Equal(0, Outpost().TryCapture(new CaptureCandidate(12, 1, 1, 0, 0, 0, 0, Busy: true)));
        Assert.False(CaptureCandidate.IsSpecialActionBlocked(WeaponInput.PhasePressed));
        Assert.True(CaptureCandidate.IsSpecialActionBlocked(WeaponInput.PhaseReleased));
        Assert.True(CaptureCandidate.IsSpecialActionBlocked(WeaponInput.PhaseIdle));
        Assert.True(CaptureCandidate.IsSpecialActionBlocked(WeaponInput.PhaseHeld));
    }

    // ---- 0x12 carrier dereference, 8002D1A0.c:138-152 -----------------------------------------

    [Fact]
    public void Type12CarrierWithNullCarriedIsRejected()
    {
        var outpost = Outpost();
        var carrier = new CaptureCandidate(99, CaptureCandidate.CarrierType, 1, 0, 0, 0, 0, Carried: null);
        Assert.Equal(0, outpost.TryCapture(carrier));
        Assert.Equal(0, outpost.CaptureMode);
    }

    [Fact]
    public void Type12CarrierDereferencesToCarriedEntityForDistanceBusyScoreAndScript()
    {
        var outpost = new CaptureObjective(112, 0, 0, 0,
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400,
            flags: 1u | CaptureObjective.ScriptFlag, childModelId: 32, script: 0x63B);
        var score = new MatchScore(player0Team: 1);
        var scriptCalls = new List<(CaptureObjective Obj, int ClaimantId)>();
        var field = new ObjectiveField(new[] { outpost }, score)
        {
            OnPostCaptureScript = (o, id) => scriptCalls.Add((o, id)),
        };

        // Busy carried player is rejected (8002D1A0.c:141-147).
        var busyPlayer = new CaptureCandidate(0x800C, 1, 1, 0, 0, 0, 0, Busy: true);
        var busyCarrier = new CaptureCandidate(99, CaptureCandidate.CarrierType, 1, 999_999, 0, 0, 0, Carried: busyPlayer);
        Assert.Equal(0, field.Touch(busyCarrier));
        Assert.Empty(scriptCalls);

        // Carrier itself is far away, but the dereferenced player is inside reach (8002D1A0.c:142, 155).
        var player = new CaptureCandidate(0x800C, 1, 1, 100, 0, 0, 0, Busy: false);
        var carrier = new CaptureCandidate(99, CaptureCandidate.CarrierType, 1, 999_999, 0, 0, 0, Carried: player);
        Assert.Equal(1, field.Touch(carrier));
        Assert.Equal(new[] { 1, 0 }, score.Score);
        // Script receives the dereferenced player's id masked to 15 bits (8002D1A0.c:239).
        Assert.Single(scriptCalls);
        Assert.Same(outpost, scriptCalls[0].Obj);
        Assert.Equal(0x000C, scriptCalls[0].ClaimantId);
    }

    // ---- child-part transfer & message sync, 8002D1A0.c:201-211 / 8002D664.c:150-178 ----------

    [Fact]
    public void ChildPartMirrorsCaptureDamageAndRetireState()
    {
        var outpost = new CaptureObjective(112, 0, 0, 0,
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 5, reachWord: 0x400,
            value92: 10, value93: 2, childModelId: 32);
        var child = Assert.IsType<ObjectiveChildPart>(outpost.ChildPart);
        Assert.Equal(ObjectiveChildPart.InitialFlags, child.Flags);

        // 8002D1A0.c:201, 209, 211: capture propagates Team, Value92 and Value93 to unk104.
        Assert.Equal(2, outpost.TryCapture(new CaptureCandidate(16, 1, 2, 0, 0, 0, 0)));
        Assert.Equal(2, child.Team);
        Assert.Equal((byte)(10 + 60 * 2), child.Value92);
        Assert.Equal((byte)(2 + 5 * 2), child.Value93);

        // 8002D664.c:150-170: messages 9/11/14 mirror bit 0x2000000 and unk1C (health).
        outpost.SyncChildOnDamageMessage(health: 450, parentFlags: CaptureObjective.DamageSyncFlag);
        Assert.Equal(450, child.Health);
        Assert.NotEqual(0u, child.Flags & CaptureObjective.DamageSyncFlag);
        outpost.SyncChildOnDamageMessage(health: 300, parentFlags: 0);
        Assert.Equal(300, child.Health);
        Assert.Equal(0u, child.Flags & CaptureObjective.DamageSyncFlag);

        // 8002D664.c:171-178: message 4 sets bit 8 on unk104.
        outpost.RetireChildren();
        Assert.NotEqual(0u, child.Flags & CaptureObjective.ChildRetireFlag);
    }

    // ---- post-capture script hook, 8002D1A0.c:238-239 -----------------------------------------

    [Fact]
    public void PostCaptureScriptHookHonorsRetailGuardsAndOrder()
    {
        var events = new List<string>();
        var withScript = new CaptureObjective(112, 0, 0, 0,
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400,
            flags: 1u | CaptureObjective.ScriptFlag, script: 0x63B);
        var noScript = new CaptureObjective(113, 0, 0, 0,
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400,
            flags: 1u | CaptureObjective.ScriptFlag, script: 0);
        var noFlag = new CaptureObjective(114, 0, 0, 0,
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400,
            flags: 1u, script: 0x63B);

        var score = new MatchScore(player0Team: 1);
        var field = new ObjectiveField(new[] { withScript, noScript, noFlag }, score)
        {
            // Runs after Score.RecordCapture (8002D1A0.c:213-239), so Score[0] is already 1.
            OnPostCaptureScript = (o, arg) => events.Add($"{o.Id}:{arg:X}:{score.Score[0]}"),
        };

        Assert.Equal(3, field.Touch(new CaptureCandidate(0x8123, 1, 1, 0, 0, 0, 0)));
        Assert.Equal(new[] { "112:123:1" }, events);
    }

    [Fact]
    public void DroneIgnoresHeightGroundUnitDoesNot()
    {
        int high = Outpost().Limit(0) + 10;
        // :160-162 type 0x25 skips the second (height) distance.
        Assert.Equal(2, Outpost().TryCapture(new CaptureCandidate(287, 0x25, 2, 0, high, 0, 0)));
        // :164-183 every other capturer is measured in 3D.
        Assert.Equal(0, Outpost().TryCapture(new CaptureCandidate(75, 5, 1, 0, high, 0, 0)));
    }

    [Fact]
    public void CaptureScoresOnePointForThePlayersOfTheCapturingTeam()
    {
        // :211-224: score[+0xC1]++ (+0x64), total[+0xC1]++ (+0x7C), captures (+0x12)++.
        var score = new MatchScore(player0Team: 1);
        var field = new ObjectiveField(new[] { Outpost(), Outpost() }, score);
        Assert.Equal(2, field.Touch(new CaptureCandidate(12, 1, 1, 0, 0, 0, 0)));
        Assert.Equal(new[] { 2, 0 }, score.Score);
        Assert.Equal(new[] { 2, 0 }, score.Total);
        Assert.Equal(new[] { 2, 0 }, score.Captures);
        score.RecordCapture(2);                        // no player of team 2 -> nothing booked
        Assert.Equal(new[] { 2, 0 }, score.Score);
    }

    [Fact]
    public void SinglePlayerTeamCapturesCreditSecondScoreWordAndSkipPlayerLoop()
    {
        // 8002D1A0.c:204-210: in 1P (player1Team == -1), captures by gSinglePlayerEntity's team
        // increment Score[1], Total[1], and SinglePlayerCaptures, skipping the player loop.
        var score = new MatchScore(player0Team: 1, singlePlayerTeam: 2);
        var field = new ObjectiveField(new[] { Outpost() }, score);
        Assert.Equal(1, field.Touch(new CaptureCandidate(287, 0x25, 2, 0, 0, 0, 0)));
        Assert.Equal(new[] { 0, 1 }, score.Score);
        Assert.Equal(new[] { 0, 1 }, score.Total);
        Assert.Equal(new[] { 0, 0 }, score.Captures);
        Assert.Equal(1, score.SinglePlayerCaptures);

        // In 2P (gPlayerCount != 1, slot 1 occupied), the 1P branch does not run.
        var twoPlayer = new MatchScore(player0Team: 1, player1Team: 2, singlePlayerTeam: 2);
        twoPlayer.RecordCapture(2);
        Assert.Equal(new[] { 0, 1 }, twoPlayer.Score);
        Assert.Equal(new[] { 0, 1 }, twoPlayer.Captures);
        Assert.Equal(0, twoPlayer.SinglePlayerCaptures);

        // Explicit gPlayerCount == 2 with slot 1 empty still skips the 1P branch (8002D1A0.c:204).
        var twoPlayerEmptySlot1 = new MatchScore(player0Team: 1, player1Team: -1, singlePlayerTeam: 2, playerCount: 2);
        twoPlayerEmptySlot1.RecordCapture(2);
        Assert.Equal(new[] { 0, 0 }, twoPlayerEmptySlot1.Score);
        Assert.Equal(new[] { 0, 0 }, twoPlayerEmptySlot1.Captures);
        Assert.Equal(0, twoPlayerEmptySlot1.SinglePlayerCaptures);
    }

    // ---- outpost message-5 scoring, 8002D664.c:183-223 ------------------------------------------

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void OutpostMessage5SinglePlayerUsesOpposingTeamAndResetsStateBeforeLookup(int claimantTeam, int kind)
    {
        var outpost = Outpost();
        Assert.Equal(claimantTeam, outpost.TryCapture(new CaptureCandidate(50, 5, claimantTeam, 0, 0, 0, 0)));
        var score = new MatchScore(player0Team: kind, singlePlayerTeam: kind, singlePlayerEntityId: 0x123);
        int timer = 42;
        var uiModes = new List<int>();
        score.OnSinglePlayerCapture = () =>
        {
            // 8002D664.c:192-197: both words and player 0's +0x10 precede the reset and lookup.
            Assert.Equal(new[] { 0, 1 }, score.Score);
            Assert.Equal(new[] { 0, 1 }, score.Total);
            Assert.Equal(1, score.OutpostCaptures[0]);
            timer = 0;
        };
        score.OnSessionE0Changed = uiModes.Add;

        score.RecordOutpostMessage5(outpost, 0xC0004321u, key =>
        {
            Assert.Equal(0x4321, key);                 // 8002D664.c:197: lookup uses obj+0x8C, not the claimant id.
            Assert.Equal(0, timer);
            Assert.Empty(uiModes);
            return 0xC123;                            // 8002D664.c:199: mask the found entity's +0x14.
        });

        Assert.Equal(new[] { 7 }, uiModes);
        Assert.Equal(new[] { 0, 1 }, score.Score);      // 8002D664.c:205: skip the player loop even when its team matches.
        Assert.Equal(new[] { 0, 0 }, score.Captures);  // 8002D1A0.c:231 is claim-side only.
        Assert.Equal(0, score.SinglePlayerCaptures);   // 8002D1A0.c:220 is claim-side only.
        Assert.Equal(0, score.OutpostStateCount);
    }

    [Theory]
    [InlineData(null, 0x123)]
    [InlineData(0xC124, 0x123)]
    [InlineData(0xC123, 0xC123)]
    public void OutpostMessage5SinglePlayerDoesNotChangeUiWithoutAMatchingFoundId(int? foundId, int stateId)
    {
        var score = new MatchScore(player0Team: 2, singlePlayerTeam: 2, singlePlayerEntityId: stateId);
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));
        var uiModes = new List<int>();
        score.OnSessionE0Changed = uiModes.Add;

        score.RecordOutpostMessage5(outpost, 50, _ => foundId);

        Assert.Equal(new[] { 0, 1 }, score.Score);     // 8002D664.c:192-195: lookup never gates bookkeeping.
        Assert.Equal(new[] { 1, 0 }, score.OutpostCaptures);
        Assert.Empty(uiModes);                       // 8002D664.c:198-202: mask only the found id.
    }

    [Theory]
    [InlineData(2, 2, 3, 1)]
    [InlineData(2, 3, 2, 0)]
    [InlineData(1, 2, 3, 1)]
    public void OutpostMessage5PlayerLoopUsesScoreIndexAndCreditsExistingState(
        int playerCount, int team0, int team1, int expectedIndex)
    {
        // 8002D664.c:191,208-218: a present but nonmatching 1P state also takes this path.
        var score = new MatchScore(team0, team1, singlePlayerTeam: playerCount == 1 ? 3 : 2,
            singlePlayerEntityId: 50, playerCount: playerCount);
        score.PlayerScoreIndices[0] = 1;
        score.PlayerScoreIndices[1] = 0;
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));
        var uiModes = new List<int>();
        score.OnSessionE0Changed = mode =>
        {
            Assert.Equal(1, score.OutpostStateCount); // 8002D664.c:217 precedes :218.
            Assert.Equal(1, score.Total[expectedIndex]);
            uiModes.Add(mode);
        };

        score.RecordOutpostMessage5(outpost, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        Assert.Equal(1, score.Score[expectedIndex]);   // 8002D664.c:214-215: +0xC1, not the loop slot.
        Assert.Equal(0, score.Score[expectedIndex ^ 1]);
        Assert.Equal(0, score.Total[expectedIndex ^ 1]);
        Assert.Equal(new[] { 0, 0 }, score.OutpostCaptures);
        Assert.Equal(new[] { 8 }, uiModes);
    }

    [Theory]
    [InlineData(1, 2, 3, 0)]
    [InlineData(2, 3, 2, 1)]
    public void OutpostMessage5WithoutStateCreditsOppositePlayerSlot(int playerCount, int team0, int team1, int slot)
    {
        var score = new MatchScore(team0, team1, playerCount: playerCount);
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));
        var uiModes = new List<int>();
        score.OnSessionE0Changed = uiModes.Add;

        score.RecordOutpostMessage5(outpost, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        Assert.Equal(1, score.Score[slot]);
        Assert.Equal(1, score.Total[slot]);
        Assert.Equal(0, score.OutpostCaptures[slot]);
        Assert.Equal(1, score.OutpostCaptures[slot ^ 1]); // 8002D664.c:220: even though the other team did not score.
        Assert.Equal(0, score.OutpostStateCount);
        Assert.Empty(uiModes);
    }

    [Theory]
    [InlineData(3, 0)]     // Wrong team (8002D664.c:213).
    [InlineData(-1, 0)]    // No entity (8002D664.c:213).
    [InlineData(2, null)]  // No score/control block (8002D664.c:213).
    public void OutpostMessage5SkipsIneligiblePlayers(int team, int? scoreIndex)
    {
        var score = new MatchScore(team, player1Team: 3, singlePlayerTeam: 2);
        score.PlayerScoreIndices[0] = scoreIndex;
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));
        var uiModes = new List<int>();
        score.OnSessionE0Changed = uiModes.Add;

        score.RecordOutpostMessage5(outpost, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        Assert.Equal(new[] { 0, 0 }, score.Score);
        Assert.Equal(new[] { 0, 0 }, score.Total);
        Assert.Equal(new[] { 0, 0 }, score.OutpostCaptures);
        Assert.Equal(0, score.OutpostStateCount);
        Assert.Empty(uiModes);
    }

    [Fact]
    public void OutpostMessage5SkipsOpenAndExcludedOutposts()
    {
        var score = new MatchScore(player0Team: 2, singlePlayerTeam: 2);
        var open = Outpost();
        var excluded = new CaptureObjective(112, 0, 0, 0, 1, 2, 1, 2, 60, 0, 0x400, flags: 0x4000001u);
        Assert.Equal(1, excluded.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0)));

        // 8002D664.c:183: both uncaptured and flag-excluded outposts skip the scoring pass.
        score.RecordOutpostMessage5(open, 50, _ => throw new InvalidOperationException("Unexpected lookup"));
        score.RecordOutpostMessage5(excluded, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        Assert.Equal(new[] { 0, 0 }, score.Score);
        Assert.Equal(new[] { 0, 0 }, score.Total);
        Assert.Equal(new[] { 0, 0 }, score.OutpostCaptures);
    }

    [Fact]
    public void OutpostMessage5CreditsBothMatchingSlotsInOrder()
    {
        var score = new MatchScore(2, 2, singlePlayerTeam: 3);
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));
        var updates = new List<(int Mode, int Count, int First, int Second)>();
        score.OnSessionE0Changed = mode => updates.Add((mode, score.OutpostStateCount, score.Score[0], score.Score[1]));

        score.RecordOutpostMessage5(outpost, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        // 8002D664.c:211-223: each matching slot independently writes mode 8 after incrementing.
        Assert.Equal(new[] { (8, 1, 1, 0), (8, 2, 1, 1) }, updates);
        Assert.Equal(new[] { 1, 1 }, score.Total);
    }

    [Fact]
    public void OutpostMessage5StillBooksScoreWhenOppositeSlotIsEmpty()
    {
        var score = new MatchScore(player0Team: 2);
        var outpost = Outpost();
        outpost.TryCapture(new CaptureCandidate(50, 5, 1, 0, 0, 0, 0));

        score.RecordOutpostMessage5(outpost, 50, _ => throw new InvalidOperationException("Unexpected lookup"));

        // 8002D664.c:214-220: the score is booked before touching the opposite slot's counter.
        Assert.Equal(new[] { 1, 0 }, score.Score);
        Assert.Equal(new[] { 1, 0 }, score.Total);
        Assert.Equal(new[] { 0, 0 }, score.OutpostCaptures);
    }

    // ---- retail records ------------------------------------------------------------------------

    [ConftFact]
    public void ConftCarriesTheEntityRequestsOfBothLoaders()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var records = MissionEntities.Load(new MisFile(path));
        // 263 Cact and 111 Csac request headers, each with the tACT of its data packet.
        Assert.Equal(263, records.Count(r => r.Container == EntityContainer.Cact));
        Assert.Equal(111, records.Count(r => r.Container == EntityContainer.Csac));
        // Players: Cact ids 12 (team 1, west) and 16 (team 2, east), tACT 0x181FE4 / 0x1820CC.
        var players = records.Where(r => r.Type == 1).OrderBy(r => r.Id).ToArray();
        Assert.Equal(new[] { 12, 16 }, players.Select(p => p.Id));
        Assert.Equal(new[] { 1, 2 }, players.Select(p => p.Team));
        Assert.Equal(0x181FE4, players[0].ChunkOffset);
        Assert.Equal((581632, 739062), (players[0].X, players[0].Z));
        Assert.Equal((1384448, 964606), (players[1].X, players[1].Z));
    }

    [ConftFact]
    public void ConftShipsThirtyTwoNeutralOutposts()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var outposts = MissionEntities.Load(new MisFile(path)).Where(r => r.Type == CaptureObjective.EntityType).ToArray();
        Assert.Equal(32, outposts.Length);
        Assert.All(outposts, r => Assert.Equal(EntityContainer.Csac, r.Container));
        Assert.All(outposts, r => Assert.Equal(0, r.Team));
        // Record id 112 at tACT 0x187650: position, flags 0x00110148, st+0x48.. = 01 02 01 02 3C 00,
        // st+0x4E = 0x0400, aRSL Cobj 31 / Cobj 32, script word 2 = RPNS + 0x63B.
        var r112 = outposts.Single(r => r.Id == 112);
        Assert.Equal(0x187650, r112.ChunkOffset);
        var o = CaptureObjective.FromRecord(r112, y: 0);
        Assert.Equal((698368, 984062), (o.X, o.Z));
        Assert.Equal((1, 2, 1, 2, 60, 0, 0x400), (o.TeamA, o.TeamB, o.MarkA, o.MarkB, o.StepA, o.StepB, o.ReachWord));
        Assert.Equal((31, 32), (o.ModelId, o.ChildModelId));
        Assert.Equal(0x63B, o.Script);
        Assert.True(o.RunsScriptOnCapture);
        Assert.Equal((0x400 << 4) + 0x4000, o.Limit(0));
    }

    [ConftFact]
    public void VictoryZonesWatchTheUnitsOfTheOpposingTeam()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var records = MissionEntities.Load(new MisFile(path));
        var byId = records.ToDictionary(r => r.Id);
        // Type 0x5F zone requests (gLoadMapZone) with script word 0 = RPNS + 0x6C (V[25] = 1) sit at
        // the west base, RPNS + 0x70 (V[16] = 1) at the east base. The zone's id word (source + 0x1C,
        // func_800319D4:137) names the entity func_80031DE8 tracks.
        var zones = records.Where(r => r.Type == 0x5F && (r.Scripts[0] == 0x6C || r.Scripts[0] == 0x70)).ToArray();
        Assert.Equal(12, zones.Length);
        foreach (var zone in zones)
        {
            var target = byId[zone.U16(0x1C)];
            bool west = zone.Scripts[0] == 0x6C;
            // Zone x: 583552..583680 (west, player 1 spawns at 581632), 1382528..1382656 (east, 1384448).
            Assert.True(west ? zone.X is >= 583552 and <= 583680 : zone.X is >= 1382528 and <= 1382656);
            // West zones wait for team-2 units (they attack player 1's base), east zones for team 1.
            Assert.Equal(west ? 2 : 1, target.Team);
            Assert.Contains(target.Type, new[] { 5, 28 });
        }
    }

    [ConftFact]
    public void SceneBooksACaptureIntoTheHudScore()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path);
        var fired = new List<(int ObjectiveId, int Script, int ClaimantId)>();
        scene.OnPostCaptureScript = (o, claimantId) => fired.Add((o.Id, o.Script, claimantId));
        scene.EnableObjectives();
        var field = scene.Objectives!;
        Assert.Equal(32, field.Objectives.Count);
        var target = field.Objectives.Single(o => o.Id == 41);
        Assert.Equal(1, field.Touch(new CaptureCandidate(12, 1, 1, target.X, target.Y, target.Z, 0)));
        var session = scene.ScoreSession(new HudSession());
        Assert.Equal((1, 1, 0), (session.Mode, session.Score0, session.Score1));
        if (target.RunsScriptOnCapture)
            Assert.Equal(new[] { (target.Id, target.Script, 12) }, fired);
    }

    // ---- message-6 gUpdatePropTick & obj+0xA0 slot install/capture writes ---------------------

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void TryCaptureWritesAttackSlotFilterAtA6AndA8(int claimantTeam, int expectedOpposing)
    {
        // 8002D1A0.c:202-206 (asm 0x8002D40C..0x8002D440): self+0xA6/+0xA8 are slot+0x06/+0x08
        // inside obj+0xA0, and self+0xDE/+0xDC are Mode/Kind.
        var outpost = Outpost();
        outpost.Slot.TargetClass06 = 4;
        outpost.Slot.Value08 = 10;

        int mode = outpost.TryCapture(new CaptureCandidate(12, 5, claimantTeam, 0, 0, 0, 0));

        Assert.Equal(claimantTeam, mode);
        Assert.Equal(4, outpost.StateA6);
        Assert.Equal(4, outpost.StateDE);
        Assert.Equal(expectedOpposing, outpost.OpposingTeam);
        Assert.Equal(4, outpost.Slot.TargetClass06);
        Assert.Equal(expectedOpposing, outpost.Slot.Value08);
        Assert.Equal(4, outpost.Mode);
        Assert.Equal(expectedOpposing, outpost.Kind);
    }

    [Fact]
    public void Message6DispatchesVariantCommandsBeforeNullModelGuard()
    {
        // 8002CC30.c:170-171: gDispatchModelVariantCommands runs even when obj+0x28 is null,
        // and the missing model then returns 0 without stepping the scheduler.
        var world = new EntityWorld();
        var outpost = Outpost();
        outpost.CommandQueue = new EntityCommandQueue();
        Assert.True(outpost.CommandQueue.TryEnqueue(0x2B, 7));
        Assert.True(outpost.CommandQueue.TryEnqueue(0x2D, 0));

        Assert.Equal(0, outpost.HandleMessage(LiveObjectRegistry.MessageFrameTick, world, 5));

        Assert.Equal(1, outpost.Message6Count);
        Assert.Equal(0, outpost.CommandQueue.Count);
        Assert.Equal(3, outpost.Mode);          // 0x2B - 0x28
        Assert.Equal(7, outpost.Kind);
        Assert.Equal(4, outpost.PropFlags & 4); // 0x2D with arg 0 sets flag 4
    }

    [ConftFact]
    public void ConftOutpost_FromRecord_InstallsSlotAndExecutesMessage6PropTick()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(path);
        var mis = new MisFile(path);
        var records = MissionEntities.Load(mis);
        var r113 = records.Single(r => r.Id == 113 && r.Type == CaptureObjective.EntityType);

        var outpost = CaptureObjective.FromRecord(r113, y: 0);
        // 8002C584.c:357-379 for tACT +0x40 = 0x07, speed 2457, range 0x1800, mode 4, kind 1.
        Assert.Equal(0x19, outpost.PropFlags);
        Assert.Equal(11, outpost.Speed);
        Assert.Equal(0x1800, outpost.Range);
        Assert.Equal(4, outpost.Mode);
        Assert.Equal(1, outpost.Kind);
        Assert.Equal(50, outpost.Group);
        Assert.Equal(0x0800, outpost.Yaw);

        var table = AttackDefinitionLoader.LoadFromMission(bytes);
        var env = new EnemyWorld(0, 100) { Table = table, Random = () => 0u };
        env.TransformPartVertex = (_, actor) => (actor.PositionX, actor.PositionY, actor.PositionZ);
        env.OnTraceMapRay = (_, _, _) => 0;
        env.OnPlaySound = (_, _, _, _) => { };
        int shots = 0;
        env.OnSpawnDirectShot = _ => { shots++; return 1; };

        var scene = new LevelScene(path);
        var model = scene.ModelById(r113.Model(0));
        var childModel = scene.ModelById(r113.Model(1));
        var entityWorld = new EntityWorld();
        entityWorld.SpawnObjective(outpost, targetable: true);
        outpost.ArmAttack(env, model, childModel);

        // 8002C584.c:393 -> 80060668.c: neutral outpost keeps class 4 / value 10.
        Assert.True(outpost.IsAttackArmed);
        Assert.Equal(3, outpost.Slot.Definition!.Key);
        Assert.Equal(4, outpost.Slot.TargetClass06);
        Assert.Equal(10, outpost.Slot.Value08);
        Assert.Equal(601, (int)outpost.Slot.RetryReload14);

        var enemy = env.NewOwner();
        enemy.Team14 = 2;
        enemy.Type18 = 2;
        (enemy.PositionX, enemy.PositionY, enemy.PositionZ) = (outpost.X + 0x8000, outpost.Y, outpost.Z);
        (enemy.Vec5CX, enemy.Vec5CY, enemy.Vec5CZ) = (enemy.PositionX, enemy.PositionY, enemy.PositionZ);
        env.DefaultLineOfSightProbe = (_, _) => true;
        outpost.AttackOwner!.LineOfSightProbe = (_, _) => true;

        // While neutral, message 6 runs gUpdatePropTick -> gStepAttackScheduler and stays inert.
        for (int i = 0; i < 140; i++)
            Assert.Equal(0, outpost.HandleMessage(LiveObjectRegistry.MessageFrameTick, entityWorld, 5));
        Assert.Equal(0, shots);
        Assert.Null(outpost.Slot.Target18);
        Assert.Equal(0x0800, outpost.Yaw);

        // Capture for team 1 writes obj+0xA6=4, obj+0xA8=2; message 6 then acquires, turns, and fires.
        Assert.Equal(1, outpost.TryCapture(new CaptureCandidate(12, 1, 1, outpost.X, outpost.Y, outpost.Z, 0)));
        Assert.Equal(2, outpost.Slot.Value08);
        for (int i = 0; i < 200; i++)
        {
            outpost.HandleMessage(LiveObjectRegistry.MessageFrameTick, entityWorld, 5);
            if (shots > 0) break;
        }
        Assert.Same(enemy, outpost.Slot.Target18);
        Assert.NotEqual(0x0800, outpost.Yaw);
        Assert.True(shots > 0);
    }
}
