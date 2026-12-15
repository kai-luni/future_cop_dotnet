using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The two-player split-screen frame of the live host (todo 100): the 2 PLAYER COMPETITIVE entry
/// of the Precinct Assault menu starts the level with a second player (gSelectPrecinctAssault2P,
/// gInitPrecinctAssaultMenu.c:62-71), and every <see cref="MenuFlow.Advance(double)"/> of the
/// scene then runs <see cref="LevelScene.AdvanceSplitFrame"/> (gRunSessionFrame.c:184-234) with
/// both controller words. The test only uses the host's key and clock entry points.
/// </summary>
public sealed class SplitScreenFrameDriverTests
{
    private const uint Down = 116, Enter = 36;
    /// <summary>Host keys of the second player: W is its D-pad Up, G its L1 (pad and capture button).</summary>
    private const uint P2Up = 25, P2L1 = 42;
    private const double FrameSeconds = 0.033;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>Menu entry 3 (1 PLAYER) or 4 (2 PLAYER COMPETITIVE) through to the CONFT scene.</summary>
    internal static MenuFlow StartConftLevel(int menuDowns, Action<PrecinctAssaultFrontEnd>? beforeStart = null)
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        for (int i = 0; i < menuDowns; i++) flow.HandleKey(Down);
        flow.HandleKey(Enter);
        if (flow.FrontEnd.Session.Players == 2)
        {
            Assert.Equal(MenuScreen.Setup, flow.Screen);
            flow.HandleKey(Enter); flow.HandleKey(43); // both players ready
        }
        for (int i = 0; i < menuDowns + 3 && flow.Screen != MenuScreen.Loadout; i++) flow.HandleKey(Enter);
        if (beforeStart is not null)
        {
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            beforeStart(flow.FrontEnd);
        }
        flow.HandleKey(Enter);
        if (flow.FrontEnd.Session.Players == 2) flow.HandleKey(43); // second player's Ready
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        return flow;
    }

    private static bool Within(PurchasePad pad, MechBody body) =>
        Math.Abs(body.X - pad.WorldX) <= pad.ExtentX && Math.Abs(body.Z - pad.WorldZ) <= pad.ExtentZ;

    [ConftFact]
    public void TwoPlayerEntryAttachesSecondPlayerAndHostRunsTheSplitFrame()
    {
        var flow = StartConftLevel(menuDowns: 3);
        var level = flow.Level!;

        // gInitPlayerUnit fills the first free slot D_8009FA58[1] with the mission's second type-1
        // record: CONFT.MIS id 16, on port 1.
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.NotNull(level.SecondPlayer);
        Assert.Equal(16, level.SecondPlayerUnit!.RecordId);
        Assert.Equal(1, level.SecondPlayer.Port);
        Assert.Equal(16, level.SecondActor!.Id);
        Assert.Equal(12, level.PlayerUnit!.RecordId);
    }

    [ConftFact]
    public void SplitLevelStartsWithEachPlayersSelectedLoadoutAndCounterScale()
    {
        var flow = StartConftLevel(menuDowns: 3, beforeStart: frontEnd =>
        {
            frontEnd.Session.PlayerOption = 1;
            frontEnd.Session.PlayerOption2 = 2;
            frontEnd.LoadoutSelection[0, 0] = 1; // 0x00
            frontEnd.LoadoutSelection[0, 1] = 2; // 0x02
        });
        var level = flow.Level!;
        var slots = level.Pickups!.Players;
        Assert.Equal(2, slots.Count);
        var first = slots[0]!.Slots;
        var second = slots[1]!.Slots;
        Assert.Same(level.Weapons!.Slots, first);
        Assert.NotSame(first, second);
        Assert.Equal(0, first.Port);
        Assert.Equal(level.SecondPlayer!.Port, second.Port);
        Assert.Equal(0x00, first.SlotIds[0]);
        Assert.Equal(0x02, second.SlotIds[0]);

        for (int i = 0; i < first.SlotIds.Length; i++)
        {
            Assert.Equal(flow.FrontEnd.Session.Loadout[i], first.SlotIds[i]);
            Assert.Equal(flow.FrontEnd.Session.Loadout[3 + i], second.SlotIds[i]);
            var p1Record = level.Weapons.Registry[first.SlotIds[i]];
            var p2Record = level.Weapons.Registry[second.SlotIds[i]];
            Assert.Equal(p1Record.AmmoA + (p1Record.AmmoA >> 2), first.Ammo[i]);
            Assert.Equal(p2Record.AmmoA + (p2Record.AmmoA >> 1), second.Ammo[i]);
            Assert.Equal(p2Record.AmmoB + (p2Record.AmmoB >> 1), second.Reserve[i]);
        }
        var hud = flow.BuildHud(1).Player;
        Assert.Equal(second.Ammo, hud.Value84);
        Assert.Equal(second.Reserve, hud.Value8A);
        Assert.Equal(second.SlotIds.Select(id => (int)id), hud.Value90);
    }

    [ConftFact]
    public void SoloEntryKeepsTheSoloFrameWithoutASecondPlayer()
    {
        var flow = StartConftLevel(menuDowns: 2);
        var level = flow.Level!;
        Assert.Equal(1, flow.FrontEnd.Session.Players);
        Assert.Null(level.SecondPlayer);
        Assert.Null(level.SecondPlayerUnit);
        Assert.Null(level.SecondActor is null ? null : level.SecondPlayer);
    }

    /// <summary>
    /// Player 2 drives onto its own purchase pad (CONFT map zone 109, target actor id 16) with the
    /// host's P2 keys and buys: its score word (team bank gs[26]) drops by the pad price while
    /// player 1's word (gs[25]) and player 1's body stay unchanged. The pad gate reads the L1 edge
    /// of the contacted player's own control block (gTestMapZoneTrigger.c:102), so the purchase
    /// only happens because the split frame decoded P2's controller word.
    /// </summary>
    [ConftFact]
    public void PlayerTwoDrivesOntoItsPadAndSpendsItsOwnBank()
    {
        var flow = StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        var pad = level.PurchasePads!.FindPad(109)!;
        Assert.Equal((PurchasePadKind.MapZone, 16), (pad.Kind, (int)pad.TargetId));
        var p1Pad = level.PurchasePads.FindPad(107)!;
        Assert.Equal(12, (int)p1Pad.TargetId);

        // Let the level's load scripts write the starting banks. The 1P Sky Captain shares team 2's
        // bank (gs[26], player 2's word) and its strategy tick buys from it, so its re-think timer
        // (ai+0x18, decremented by gFrameDelta) is parked beyond the frames of this test.
        for (int i = 0; i < 40; i++) flow.Advance(FrameSeconds);
        level.SkyCaptain!.Drone!.Ai.TickTimer = int.MaxValue / 4;
        var score = level.Objectives!.Score.Score;
        score[0] = 59;
        score[1] = 61;
        var (p1X, p1Y, p1Z) = (p1.X, p1.Y, p1.Z);
        Assert.False(Within(pad, p2));
        Assert.Null(pad.LastFire);

        // Start player 2 on the open ground south of the pad column, outside both P2 zones, and
        // drive it north with its own D-pad key until it is inside zone 109.
        p2.X = pad.WorldX;
        p2.Y = LevelGround.Height(level.Map, pad.WorldX, 0x100000, pad.WorldZ + 0x10000, out _);
        p2.Z = pad.WorldZ + 0x10000;
        for (int i = 0; i < 10; i++) flow.Advance(FrameSeconds);
        Assert.False(Within(pad, p2));
        int startZ = p2.Z;
        flow.HandleKey(P2Up);
        int frames = 0;
        for (; frames < 150 && !Within(pad, p2); frames++) flow.Advance(FrameSeconds);
        flow.HandleKeyRelease(P2Up);
        Assert.True(frames < 150, $"player 2 never reached zone 109 (z {p2.Z}, pad {pad.WorldZ})");
        Assert.True(p2.Z < startZ, "player 2 did not drive towards the pad");
        Assert.Equal((p1X, p1Y, p1Z), (p1.X, p1.Y, p1.Z));
        Assert.Null(pad.LastFire);

        // The banks are read next to the purchase so the assertion covers exactly the press frames.
        int p1Score = score[0], p2Score = score[1];
        Assert.Equal((59, 61), (p1Score, p2Score));

        // P2's L1: decoded on the press frame, the next frame's map-zone scan spends the bank.
        flow.HandleKey(P2L1);
        flow.Advance(FrameSeconds);
        flow.HandleKeyRelease(P2L1);
        flow.Advance(FrameSeconds);
        flow.Advance(FrameSeconds);

        Assert.Equal(p2Score - 1, score[1]);
        Assert.Equal(p1Score, score[0]);
        var fire = Assert.IsType<PurchaseResult>(pad.LastFire);
        Assert.True(fire.Triggered);
        Assert.Equal((p2Score, p2Score - 1), (fire.ScoreBefore, fire.ScoreAfter));
        Assert.Null(p1Pad.LastFire);
        Assert.Equal((p1X, p1Y, p1Z), (p1.X, p1.Y, p1.Z));
        Assert.Equal(12, level.PlayerUnit!.RecordId);
    }
}
