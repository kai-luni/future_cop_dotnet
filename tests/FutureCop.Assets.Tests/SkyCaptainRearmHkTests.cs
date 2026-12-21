using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Sky-captain return report, Open item "HK end-to-end": the earlier report could not measure HK at all because
/// <see cref="LevelScene.EnableMechMovement"/> threw `Actor 12 has no supported WALK spawn record` on
/// PA/HK.MIS. The negative-heading start spawn port (package 1222) removed that blocker, so this
/// regression runs the whole kill-and-rearm chain on the real HK session: the mission starts through
/// the production menu as the 2P split session <see cref="MenuFlowTests"/> establishes, the frames are
/// the production split frames (<see cref="LevelScene.AdvanceSplitFrame"/>, gRunSessionFrame.c:184-234),
/// and the Sky Captain is killed and re-armed through the same production path
/// <see cref="SkyCaptainRearmSceneTests"/> proves on CONFT (gHandleStrategicDroneMessage.c:148-161 ->
/// gRearmDroneWander, gRearmDroneWander.c:128-161).
/// </summary>
public sealed class SkyCaptainRearmHkTests
{
    private const uint Down = 116, Right = 114, Enter = 36;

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

    /// <summary>
    /// The established HK 2P setup (MenuFlowTests.NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState):
    /// main menu -> Precinct Assault 2P -> setup -> zone list row 2 (hk) -> loadout -> scene.
    /// </summary>
    private static MenuFlow StartHkTwoPlayerSession(StringWriter err)
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, err, enableLevelMovement: true);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(43);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);
        flow.HandleKey(Right); flow.HandleKey(Right);
        Assert.Equal(2, flow.FrontEnd.SelectedMission);
        flow.HandleKey(Enter);
        Assert.Equal("hk", flow.FrontEnd.ModuleName);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(Enter); flow.HandleKey(43);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    /// <summary>
    /// HK end-to-end: the 2P split session spawns the round-0 Captain record (id 64 at 0x1B39A8, the
    /// HK ladder of the sky-captain census) during the load walk, a lethal message 14 through the scene's
    /// base handler kills it on the patrol, the death tumble and ground impact of gHandleTumblingFlyer
    /// (80032F3C.c:61-101) run, the +0x100 corpse countdown of gHandleStrategicDroneMessage.c:148-161
    /// expires on the split frames, and gRearmDroneWander returns the Captain with the retail words -
    /// health back to the spawn maximum, state back to the spawn's initial +0xFA, the home cell, the
    /// parked attack target, mode 0 with a fresh +0xDC and session word +0xE0 = 9 - after which the
    /// drone flies off home again. The session starts at round word 0 (gGameMain.c:207; the 2P level
    /// select writes no row, gHandleProfileListItem.c:150-180), which is the strategy level both the
    /// spawn (gInitStrategicDrone.c:134-197) and the impact countdown (gUpdateHoverEnemy.c:252-255) read:
    /// corpse timer 2095 ticks (419 split frames), re-arm at health 250 / state 1 / home
    /// (978944, 28304, 1691136).
    /// </summary>
    [RetailFact]
    public void HkSplitSession_LethalHit_RetailCountdown_RearmsTheCaptain()
    {
        using var err = new StringWriter();
        var flow = StartHkTwoPlayerSession(err);
        var level = flow.Level!;
        Assert.Null(flow.LastLoadErrorPath);
        Assert.Equal("", err.ToString());
        Assert.Equal("HK.MIS", Path.GetFileName(level.MissionPath), ignoreCase: true);
        Assert.Equal("PA", Path.GetFileName(Path.GetDirectoryName(level.MissionPath)));
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(1, flow.FrontEnd.Session.Split);
        Assert.NotNull(level.Walker);
        Assert.NotNull(level.SecondPlayer);

        // The production split frame (gRunSessionFrame.c:184-234), the entry MenuFlow.Advance drives
        // for every two-player session, at the retail frame delta.
        void Frame() => level.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital,
            0, AnalogPad.Digital);

        // Step split frames until the Sky Captain drone exists; the load walk spawns it during the
        // mission start, so no frame may be needed.
        int waited = 0;
        while (waited < 120 && level.SkyCaptain?.Drone is null) { Frame(); waited++; }
        Assert.Equal(0, waited);
        var sky = Assert.IsType<SkyCaptainSystem>(level.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        var body = drone.Body;

        // The record the load walk built is HK's round-0 ladder record (sky-captain census): health word
        // 1000, spawn state word u38 = 1 (the +0xFA the re-arm restores).
        Assert.Equal(64, sky.Record!.Id);
        Assert.Equal(0x1B39A8, sky.Record!.HeaderOffset);
        Assert.Equal(1000, sky.Record!.Health);
        Assert.Equal(1, sky.Record!.U8(0x38));

        // Within 0x4000 of its node gResetDroneApproach (8003526C.c:121-127) restores +0x1C, so a
        // kill only sticks out on the patrol (see SkyCaptainRearmSceneTests).
        for (int i = 0; i < 600 && Octagonal(body.Pos, drone.Ai.Pos) <= 0x4000; i++) Frame();
        Assert.True(Octagonal(body.Pos, drone.Ai.Pos) > 0x4000, "the drone never left its node radius");

        captain.HandleMessage(14, level.Entities!, new DirectHit(0, (short)(captain.Health + 1), 0, null));
        Assert.True(captain.Health < 0);

        int frames = 0;
        while (frames < 600 && body.FA != 5) { Frame(); frames++; }
        Assert.Equal(5, body.FA);
        int countdown = (short)body.F100;
        // The impact frame sets +0x100 = (10 - k) * 150 + 600 with k = gGameSession[0x13], the live
        // round word (gUpdateHoverEnemy.c:252-255): 2100 at round word 0 (1500 at the former fixed
        // level 4), and that same frame's message 4 already subtracts one frame delta of 5
        // (gHandleStrategicDroneMessage.c:148-158).
        Assert.Equal(0, level.SessionRoundWord);
        Assert.Equal(0, sky.Difficulty);
        Assert.Equal(2095, countdown);
        int calls = sky.AttackTargetCalls;

        int dead = 0;
        while (dead < 2000 && body.FA == 5) { Frame(); dead++; }
        Assert.NotEqual(5, body.FA);
        // One frame delta of ticks per message 4 until the s16 timer is no longer positive:
        // ceil(2095 / 5) = 419 split frames of corpse countdown.
        Assert.Equal((countdown + RetailClock.TicksPerFrame - 1) / RetailClock.TicksPerFrame, dead);
        Assert.Equal(419, dead);

        // gRearmDroneWander (gRearmDroneWander.c:128-161) on the HK body.
        // Record health 1000 at round word 0: 1000 - ((7 - 0) >> 1) * (1000 >> 2) (gInitStrategicDrone.c:184-187).
        Assert.Equal(250, captain.MaxHealth);
        Assert.Equal(captain.MaxHealth, captain.Health);                              // :128
        Assert.Equal(1, drone.Ai.InitialFA);    // the spawn state word u38 of record 64
        Assert.Equal(drone.Ai.InitialFA, body.FA);                                    // :156
        Assert.Equal(9, sky.SessionE0);                                               // :157-160
        // The home cell the spawn init stored in +0xD0 (measured on this base); :154 returns the body
        // to exactly those words, not to the fight.
        Assert.Equal((978944, 28304, 1691136), (body.D0X, body.D4Y, body.D8Z));
        Assert.Equal((body.D0X, body.D4Y, body.D8Z), (body.Pos[0], body.Pos[1], body.Pos[2]));
        Assert.True(sky.AttackTargetCalls > calls, "the re-arm did not park the attack target");   // :139
        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(0, drone.Ai.Mode);                                               // :142
        var expected = DroneStrategicPosition.Update(0,
            new DronePosition(sky.PosA[0], sky.PosA[1], sky.PosA[2]),
            new DronePosition(drone.Ai.Pos[0], drone.Ai.Pos[1], drone.Ai.Pos[2]),
            new DronePosition(0, 0, 0), 9).Position;
        Assert.Equal(new[] { expected.X, expected.Y, expected.Z }, body.DC);          // :143

        var home = (body.Pos[0], body.Pos[1], body.Pos[2]);
        int flown = -1;
        for (int i = 0; i < 600 && flown < 0; i++)
        {
            Frame();
            if ((body.Pos[0], body.Pos[1], body.Pos[2]) != home) flown = i;
        }
        Assert.True(flown >= 0, "the re-armed drone never left home");
        Assert.NotEqual(5, body.FA);
        Assert.True(captain.Health > 0);
    }

    /// <summary>800620D8.c:45-58 octagonal planar distance: |dx| + |dz| - min/2.</summary>
    private static int Octagonal(int[] a, int[] b)
    {
        int dx = Math.Abs(a[0] - b[0]);
        int dz = Math.Abs(a[2] - b[2]);
        return dx + dz - Math.Min(dx, dz) / 2;
    }
}
