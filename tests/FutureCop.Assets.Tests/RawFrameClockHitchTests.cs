using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 348 residual: the host raw-clock/capped-delta separation through the real production
/// path <see cref="MenuFlow.Advance(double)"/> (tools/FcMainMenu), the frame step that plays
/// gStepGameplayFrameTime (func_8002703C). Retail samples the raw gGameClock difference into
/// gFrameTime inside its wait loop (gStepGameplayFrameTime.c:67-72) and caps only gFrameDelta
/// at 0x3C (:93-95); gStepAnimations then hands the absolute gFrameTime to the model waves
/// (gStepAnimations.c:79-80, func_800135C0). Every case here drives the live menu into a running
/// mission and advances it by wall-clock seconds, never the scene in isolation: the raw channel
/// is observed at <see cref="MenuFlow.Globals"/>.FrameTime (D_8009FAA4, the HUD clock) and at
/// <see cref="LevelScene.PurchaseFrameTime"/> (the scene's gFrameTime accumulation), the capped
/// simulation delta at <see cref="LevelScene.LastSoloFrame"/>.Ticks (gFrameDelta of the frame)
/// and at the D_8009F9FC word <c>WalkerWorld.FrameDelta</c>. Expectations are worked from the C
/// unit body and the disc wave entries, not from the port's output.
/// </summary>
public sealed class RawFrameClockHitchTests
{
    private const uint Down = 116, Right = 114, Enter = 36, H = 43;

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

    /// <summary>Solo CONFT through the real menu (the MenuFlowCameraPresetTests entry path).</summary>
    private static MenuFlow StartConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter); // Setup
        flow.HandleKey(Enter); // Hub
        flow.HandleKey(Enter); // Zone list
        flow.HandleKey(Enter); // Loadout (CONFT)
        flow.HandleKey(Enter); // Scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        return flow;
    }

    /// <summary>Two-player Crime War LAX1 through the real menu (the MenuFlowTests entry path).</summary>
    private static MenuFlow StartSplitLax1()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.FrontEnd.FrontEndListFlag = 1;
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(H);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);
        for (int i = 0; i < 6; i++) flow.HandleKey(Right);
        Assert.Equal(6, flow.FrontEnd.SelectedMission);
        flow.HandleKey(Enter);
        Assert.Equal("lax1", flow.FrontEnd.ModuleName);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(Enter);
        flow.HandleKey(H);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>Seconds carrying exactly <paramref name="ticks"/> retail ticks (300 ticks/s).</summary>
    private static double Seconds(int ticks) => ticks / (double)RetailClock.TicksPerSecond;

    /// <summary>
    /// The live wave bytes of every 3DAL model of the running mission, read off the scene's own
    /// polygon records the way func_800135C0 writes them (entry[0] selects the polygon; the skip
    /// mirrors gUpdateModelWaveBytes.c's bounds check). The reference expectation is the raw-clock
    /// scene at the same absolute time, since the C fold is a pure function of that time.
    /// </summary>
    private static (int Id, int V1, int V2, int V3)[] WaveBytes(LevelScene scene)
    {
        var waves = new MisFile(scene.MissionPath).Models
            .Where(m => m.WaveAnimation is not null && m.WaveAnimation.Count > 0
                && m.WaveAnimation.Entries.Length >= 8)
            .ToArray();
        Assert.NotEmpty(waves);
        var bytes = new List<(int, int, int, int)>();
        foreach (var wave in waves)
        {
            var model = scene.ModelById(wave.Id)!;
            int index = wave.WaveAnimation!.Entries[0];
            if (index >= model.Polygons.Count) continue;
            var p = model.Polygons[index];
            bytes.Add((wave.Id, p.V1, p.V2, p.V3));
        }
        return bytes.ToArray();
    }

    // gStepGameplayFrameTime.c:67-72,93-95: a normal 60 Hz frame carries five raw ticks, below the
    // 0x3C cap, so both channels advance by five and agree.
    [RetailFact]
    public void NormalFrameAdvancesBothChannelsByFiveTicks()
    {
        var flow = StartConftLevel();
        int clock = flow.Globals.FrameTime;
        flow.Advance(Seconds(5));
        Assert.Equal(clock + 5, flow.Globals.FrameTime);
        Assert.Equal(5, flow.Level!.LastSoloFrame.Ticks);
        Assert.Equal(5, flow.Level.WalkerWorld!.FrameDelta);
        Assert.Equal(clock + 5, flow.Level.PurchaseFrameTime);
    }

    // gStepGameplayFrameTime.c:93-95: the cap is `>= 0x3C` storing 0x3C, so exactly 60 ticks passes
    // uncapped on both channels.
    [RetailFact]
    public void ExactlySixtyTicksPassesTheCapUncapped()
    {
        var flow = StartConftLevel();
        flow.Advance(Seconds(60));
        Assert.Equal(60, flow.Globals.FrameTime);
        Assert.Equal(60, flow.Level!.LastSoloFrame.Ticks);
        Assert.Equal(60, flow.Level.PurchaseFrameTime);
    }

    // gStepGameplayFrameTime.c:71 against :93-95: a 61-tick hitch keeps the full raw diff in
    // gFrameTime while gFrameDelta stores the 0x3C cap. Before the fix the host capped the value
    // it added to Globals.FrameTime, so the clock lost the excess tick as well.
    [RetailFact]
    public void SixtyOneTickHitchKeepsTheRawClockAndCapsTheSimulation()
    {
        var flow = StartConftLevel();
        flow.Advance(Seconds(61));
        Assert.Equal(61, flow.Globals.FrameTime);
        Assert.Equal(60, flow.Level!.LastSoloFrame.Ticks);
        Assert.Equal(60, flow.Level.WalkerWorld!.FrameDelta);
        Assert.Equal(61, flow.Level.PurchaseFrameTime);
    }

    // A one-second hitch (300 ticks): the clock takes the whole raw diff, the simulation one capped
    // 60-tick step. The locomotion substeps follow the capped delta (gUpdatePlayerEntity.c:238-242
    // counts arg1 = gFrameDelta): 60 ticks are seven substeps with four ticks left over.
    [RetailFact]
    public void LargeHitchKeepsTheFullRawDiffAndCapsLocomotion()
    {
        var flow = StartConftLevel();
        flow.Advance(Seconds(300));
        Assert.Equal(300, flow.Globals.FrameTime);
        Assert.Equal(60, flow.Level!.LastSoloFrame.Ticks);
        Assert.Equal(7, flow.Level.LastSoloFrame.Steps);
        Assert.Equal(300, flow.Level.PurchaseFrameTime);
        // The next normal frame continues from the raw clock, not from the capped one.
        flow.Advance(Seconds(5));
        Assert.Equal(305, flow.Globals.FrameTime);
        Assert.Equal(5, flow.Level.LastSoloFrame.Ticks);
        Assert.Equal(305, flow.Level.PurchaseFrameTime);
    }

    // The fractional host remainder is carried, not dropped or double-counted: 120 half-tick
    // frames (1/600 s each) accumulate to exactly 60 ticks, the 61-tick hitch keeps its excess,
    // and two more half-tick frames add exactly one tick - the first of them runs a zero-delta
    // frame without touching the clock.
    [RetailFact]
    public void FractionalRemainderCarriesAcrossHitchWithoutLossOrDoubleCount()
    {
        var flow = StartConftLevel();
        for (int i = 0; i < 120; i++) flow.Advance(1.0 / 600);
        Assert.Equal(60, flow.Globals.FrameTime);
        flow.Advance(Seconds(61));
        Assert.Equal(121, flow.Globals.FrameTime);
        Assert.Equal(60, flow.Level!.LastSoloFrame.Ticks);
        flow.Advance(1.0 / 600);
        Assert.Equal(121, flow.Globals.FrameTime);
        Assert.Equal(0, flow.Level.LastSoloFrame.Ticks);
        flow.Advance(1.0 / 600);
        Assert.Equal(122, flow.Globals.FrameTime);
        Assert.Equal(1, flow.Level.LastSoloFrame.Ticks);
        Assert.Equal(122, flow.Level.PurchaseFrameTime);
    }

    // The 144 Hz shape the carry was built for: 144 frames of 1/144 s sum to 299.99999999999994
    // ticks in IEEE double, so the carried clock stands at 299 with the remainder just under one
    // tick; the 145th frame collects it (floor(145 * 300 / 144) = 302). No tick is lost or counted
    // twice - the epsilon lag is recovered on the next frame, not dropped.
    [RetailFact]
    public void HighRateFramesCarryTheSubTickRemainder()
    {
        var flow = StartConftLevel();
        for (int i = 0; i < 144; i++) flow.Advance(1.0 / 144);
        Assert.Equal(299, flow.Globals.FrameTime);
        flow.Advance(1.0 / 144);
        Assert.Equal(302, flow.Globals.FrameTime);
        Assert.Equal(302, flow.Level!.PurchaseFrameTime);
    }

    // gStepAnimations.c:79-80 hands the absolute gFrameTime to func_800135C0, whose fold
    // (gUpdateModelWaveBytes.c:51-94) is a pure function of that time: three hosts reaching raw
    // time 125 through different partitions - one 100-tick hitch plus 25, two capped 60-tick
    // hitches plus 5, and 25 normal five-tick frames - must show identical wave bytes even though
    // their last simulation deltas differ (25 vs 5 vs 5). The absolute expectation (253, 4, 253)
    // is worked from the C fold and the disc entry { 4, 16, 128, 128, 128, 255, 0, 255 } of CONFT
    // Cobj 51/52 (PA/CONFT.MIS 0x16EDC4/0x16F214): phase = (125 * 16) & 0xFFF = 2000, channel =
    // 128 + (128 * 2000) / 2048 = 253 and 128 + (-127 * 2000) / 2048 = 4 (division toward zero).
    [RetailFact]
    public void HitchPartitionsEndAtTheSameRawTimeWithTheSameWaveBytes()
    {
        var hitched = StartConftLevel();
        hitched.Advance(Seconds(100));
        hitched.Advance(Seconds(25));
        var partitioned = StartConftLevel();
        partitioned.Advance(Seconds(60));
        partitioned.Advance(Seconds(60));
        partitioned.Advance(Seconds(5));
        var normal = StartConftLevel();
        for (int i = 0; i < 25; i++) normal.Advance(Seconds(5));

        Assert.Equal(125, hitched.Globals.FrameTime);
        Assert.Equal(125, partitioned.Globals.FrameTime);
        Assert.Equal(125, normal.Globals.FrameTime);
        Assert.Equal(25, hitched.Level!.LastSoloFrame.Ticks);
        Assert.Equal(5, partitioned.Level!.LastSoloFrame.Ticks);
        Assert.Equal(5, normal.Level!.LastSoloFrame.Ticks);

        var expected = WaveBytes(normal.Level!);
        Assert.Equal(expected, WaveBytes(hitched.Level!));
        Assert.Equal(expected, WaveBytes(partitioned.Level!));
        foreach (int id in new[] { 51, 52 })
        {
            var p = hitched.Level.ModelById(id)!.Polygons[4];
            Assert.Equal((253, 4, 253), (p.V1, p.V2, p.V3));
        }
    }

    // The split entry point (gRunSessionFrame) takes the same separation: a 61-tick hitch keeps
    // the raw clock at 61 while the split frame simulates the capped 60, and the wave bytes of a
    // [100, 25] partition equal those of 25 normal frames at the same raw time 125.
    [RetailFact]
    public void SplitFrameHitchKeepsTheRawClockAndCapsTheSimulation()
    {
        var flow = StartSplitLax1();
        flow.Advance(Seconds(61));
        Assert.Equal(61, flow.Globals.FrameTime);
        Assert.Equal(60, flow.Level!.LastSoloFrame.Ticks);
        Assert.Equal(60, flow.Level.WalkerWorld!.FrameDelta);
        Assert.Equal(61, flow.Level.PurchaseFrameTime);

        var hitched = StartSplitLax1();
        hitched.Advance(Seconds(100));
        hitched.Advance(Seconds(25));
        var normal = StartSplitLax1();
        for (int i = 0; i < 25; i++) normal.Advance(Seconds(5));
        Assert.Equal(125, hitched.Globals.FrameTime);
        Assert.Equal(125, normal.Globals.FrameTime);
        Assert.Equal(25, hitched.Level!.LastSoloFrame.Ticks);
        Assert.Equal(5, normal.Level!.LastSoloFrame.Ticks);
        Assert.Equal(WaveBytes(normal.Level!), WaveBytes(hitched.Level!));
    }
}
