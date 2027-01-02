using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Production-path pins for the solo Precinct Assault match end and its results presentation
/// (todo 275 results-screen slice, settled as a documented negative).
/// </summary>
/// <remarks>
/// pkg 1228 wave 3, base 853a6bb, reference C b0b3084. Retail draws NO front-end backdrop picture
/// behind the results: countdown expiry selects state 0xD (gAdvanceGameplayScreenCountdown.c:78-88)
/// and the game frame loop keeps running a session frame each iteration (gRunGameFrameLoop.c:126-134)
/// whose region/HUD pass renders the live gameplay world (gRunSoloSessionFrame.c:186-206 ->
/// gRunRegionPass -> gDrawViewLayers, gDrawInGameHud), submitted per view in mode 0
/// (gEndSubScreenFrame.c:47-52 -> gSubmitRenderFrame(0)). gDrawPlayerResultsScreen then emits four
/// translucent tiles (gDrawPlayerResultsScreen.c:136-139,176 -> gEmitTranslucentTileRect.c:44-52 ->
/// gEmitSolidTileRect.c:60-69, GP0 0x62) and control-coded text (:141-185) over that live frame;
/// gSubmitRenderFrame(1) submits the 320-wide composite and raises the flip barrier
/// (gRunGameFrameLoop.c:174-177; gSubmitRenderFrame.c:251-260,364-366), flipped by the vblank callback
/// once draw sync completes (gFrameCallback.c:61-66; gFlipDisplayLayer.c:39-42; paired draw/display
/// pages gInitDoubleBufferedGpuEnvs.c:53-60). The front-end compositor is reached only from the
/// interactive FE loop (gRunInteractiveScreenLoop.c:60 -> gUpdateAndDrawFrontEndMenu.c:371), which the
/// game module does not run (gRunScreenModule.c:84-88), so no front-end descriptor is selected.
///
/// The port agrees on the backdrop question: Program.cs:147-149 routes Results to
/// PanelBackdropPresentation.Draw; BackdropDescriptorFor(Results, _) returns null
/// (MenuFlow.cs:1179-1187), so no picture resolves and DrawPanel keeps the flat fill
/// (Program.cs:762-765 -> FrontEndBackdrop.RenderMenuFrame). The observation below pins that on the
/// real match-end flow (0 picture resolutions, flat raster).
///
/// Labelled deviation (open, not a backdrop-mapping defect): retail shows the live gameplay frame plus
/// the blended tiles and keeps the world updating in state 0xD; the port shows a flat fill and freezes
/// the world (MenuFlow.cs:1537; LevelScene.cs:2010). Closing it needs the game-framebuffer seam and
/// frame/overlay/page-timing proof through tools/, outside this slice's src/+tests/ scope. Proof level:
/// source-level C evidence + headless production-path pin; no retail pixel/blend/page-timing capture
/// and no native X11 bridge exercise (Kai's visual check remains).
/// </remarks>
public class PrecinctAssaultMatchEndTests
{
    [RetailFact]
    public void BlueDreadnoughtReachingTheRetailGoalEndsInVictory() => PlayMatch(240, 75, 1, 2, MatchOutcome.Victory, "Victory");

    [RetailFact]
    public void RedDreadnoughtReachingTheRetailGoalEndsInDefeat() => PlayMatch(5, 57, 2, 42, MatchOutcome.Defeat, "Defeat");

    private static void PlayMatch(int goalId, int unitId, int team, int timerIndex, MatchOutcome outcome, string heading)
    {
        string disc = Assert.IsType<string>(LevelTerrainTests.FindDisc());
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        const uint enter = 36, down = 116, up = 111;
        foreach (uint key in new[] { down, down, enter, enter, enter, enter, enter })
        {
            flow.HandleKey(key);
            flow.HandleKeyRelease(key);
        }

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal("CONFT.MIS", Path.GetFileName(level.MissionPath));
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var walker = level.Walker!;
        var spawner = level.CsacSpawner!;
        var vm = pads.VmState;
        var goal = pads.FindPad(goalId)!;
        Assert.Equal(unitId, goal.TargetId);
        Assert.Equal(0, vm.SessionPointerBank[2]);
        var timer = pads.Timers[timerIndex];
        int timerCount = timer.Count;

        // Stage the real Csac unit at the goal, with the walker nearby so the retail active-list
        // cull includes it. Neither the mission zone, its script nor the end timer is replaced.
        var slot = Assert.Single(spawner.Slots.Where(s => s.Record.Id == unitId));
        slot.Timer = -1;
        slot.Flags = 0;
        walker.X = goal.WorldX;
        walker.Y = goal.WorldY;
        walker.Z = goal.WorldZ;
        const double fiveTicks = 0.017;
        flow.Advance(fiveTicks);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == unitId));
        Assert.Equal(team, unit.Team);
        unit.X = goal.WorldX;
        unit.Y = goal.WorldY;
        unit.Z = goal.WorldZ;
        goal.MapZoneTimer = 1;
        Assert.True(LevelScene.MapZoneBoxAccepts(goal, unit));

        flow.Advance(fiveTicks);
        Assert.Same(unit, level.MapZoneTargetOf(goal));
        Assert.True(level.IsMapZoneReleased(goal));
        for (int frame = 0; frame < 200 && vm.SessionPointerBank[2] == 0; frame++)
            flow.Advance(fiveTicks);
        Assert.Equal(timerCount - 1, timer.Count);
        Assert.True(vm.SessionPointerBank[2] == 1745,
            $"Countdown after the triggering 5-tick frame: {vm.SessionPointerBank[2]}; " +
            $"session results words: {vm.GameSession[16]} / {vm.GameSession[17]}.");
        Assert.Equal(MenuScreen.Scene, flow.Screen);

        while (vm.SessionPointerBank[2] > 1)
        {
            int remaining = vm.SessionPointerBank[2];
            int ticks = Math.Min(60, remaining - 1);
            flow.Advance((ticks + 0.5) / RetailClock.TicksPerSecond);
            Assert.Equal(remaining - ticks, vm.SessionPointerBank[2]);
            Assert.Equal(MenuScreen.Scene, flow.Screen);
        }

        int sceneLeft = 0, matchEnded = 0;
        flow.SceneLeft += () => sceneLeft++;
        flow.MatchEnded += () => matchEnded++;
        flow.HandleKey(enter); // held from gameplay; its repeat must not dismiss the panel
        flow.Advance(1.5 / RetailClock.TicksPerSecond);
        Assert.Equal(-1, vm.SessionPointerBank[2]);
        Assert.Equal(MenuScreen.Results, flow.Screen);
        Assert.Equal(outcome, level.MatchResult);
        Assert.Equal(1, vm.GameSession[17]);
        Assert.Equal(team - 1, vm.GameSession[16]);

        // func_80028164:108-118 formats session +0x4C plus one on first solo results entry and
        // increments that counter only when the two result words differ (victory). On a fresh solo
        // CONFT session, gGameMain.c:207 sets +0x4C = 0, gHandleProfileListItem.c:150-180 writes 0
        // (SLUS_007.39 D_8009B4E4[3].unk1F == 0), CONFT.MIS scripts only read +0x4C, and
        // gInitStrategicDrone.c:134-139 clamps 0..9 without changing 0, so the first round is 1.
        // The same word is the Captain's strategy level, so the spawn ran at level 0 and the level
        // follows the increment (one block, D_8009FA94).
        const int expectedFirstRound = 1;
        int expectedCounterAfterFirstDraw = outcome == MatchOutcome.Victory ? 1 : 0;
        Assert.Equal(expectedFirstRound, level.ResultRound);
        Assert.Equal(expectedCounterAfterFirstDraw, level.SessionRoundWord);
        Assert.Equal(expectedCounterAfterFirstDraw, level.SkyCaptain!.Difficulty);
        Assert.Equal(expectedCounterAfterFirstDraw, vm.GameSession[19]);

        flow.HandleKey(enter);
        Assert.Equal(MenuScreen.Results, flow.Screen);
        flow.HandleKeyRelease(enter);
        var panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal(heading, panel.Heading);
        Assert.Equal("Round 01", panel.Round);

        // Observe the launcher's production panel invocation on the real match-end flow. This
        // documents the current flat raster, not retail pixel equivalence: the native X11 bridge,
        // retail frame/barrier timing and translucent results tiles are not exercised here.
        // gRunGameFrameLoop.c:126-134,174-176 runs a session frame before the results submission;
        // gDrawPlayerResultsScreen.c:136-139,164-176 emits the tiles and text.
        var background = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        int panelDraws = 0, pictureResolutions = 0;
        PanelBackdropPresentation.Draw(flow, panel, null, _ => { pictureResolutions++; return null; },
            (drawn, unavailable, failed, picture) =>
            {
                panelDraws++;
                Assert.Same(panel, drawn);
                Assert.Null(picture);
                FrontEndBackdrop.RenderMenuFrame(background, picture);
            });
        Assert.Equal(1, panelDraws);
        Assert.Equal(0, pictureResolutions);
        for (int i = 0; i < background.Length; i += 3)
            Assert.Equal(((byte)((FrontEndBackdrop.FlatFill >> 16) & 255),
                          (byte)((FrontEndBackdrop.FlatFill >> 8) & 255),
                          (byte)(FrontEndBackdrop.FlatFill & 255)),
                         (background[i], background[i + 1], background[i + 2]));

        var pixels = new byte[BitmapPanel.Width * BitmapPanel.Height * 3];
        var blank = (byte[])pixels.Clone();
        BitmapPanel.Render(blank, panel with { Heading = "" });
        BitmapPanel.Render(pixels, panel);
        Assert.False(pixels.AsSpan().SequenceEqual(blank));

        // The round line has to reach the rendered panel, not just the panel data.
        var withoutRound = new byte[BitmapPanel.Width * BitmapPanel.Height * 3];
        BitmapPanel.Render(withoutRound, panel with { Round = null });
        Assert.False(pixels.AsSpan().SequenceEqual(withoutRound),
            "the solo results panel must render the round label");

        // Reading the panel again reports the same snapshot: retail formats the text on the first
        // draw only (80028164:108-118), so nothing is reformatted or counted twice.
        var reread = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal("Round 01", reread.Round);
        Assert.Equal(panel.Entries, reread.Entries);
        Assert.Equal(expectedFirstRound, level.ResultRound);
        Assert.Equal(expectedCounterAfterFirstDraw, level.SessionRoundWord);

        int frameTime = flow.Globals.FrameTime;
        long steps = level.WalkerSteps;
        var lastFrame = level.LastSoloFrame;
        var position = (walker.X, walker.Y, walker.Z);
        flow.HandleKey(up);
        flow.Advance(1, PadButtons.Square, AnalogPad.Digital);
        Assert.Equal(default(SoloFrameResult), level.AdvanceSoloFrame(60, 8, 0, AnalogPad.Digital));
        Assert.Equal(frameTime, flow.Globals.FrameTime);
        Assert.Equal(steps, level.WalkerSteps);
        Assert.Equal(lastFrame, level.LastSoloFrame);
        Assert.Equal(position, (walker.X, walker.Y, walker.Z));
        Assert.Equal(1, matchEnded);
        Assert.Equal(0, sceneLeft);
        Assert.Equal(expectedFirstRound, level.ResultRound);
        Assert.Equal(expectedCounterAfterFirstDraw, level.SessionRoundWord);
        Assert.Equal(expectedCounterAfterFirstDraw, vm.GameSession[19]);

        // gFinishScreenModule state 9 (gFinishScreenModule.c:115-121): equal result words (the red
        // goal stored +0x40 = 1 = +0x44) return to the front end; different words (blue goal, +0x40
        // left at 0) set unk10 = 1 and gGameMain runs the same mission module again
        // (gGameMain.c:280-298 -> :263) with the advanced round word - the next round.
        flow.HandleKey(enter);
        if (outcome == MatchOutcome.Defeat)
        {
            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
            Assert.Null(flow.Level);
            Assert.Equal(1, sceneLeft);
            Assert.Equal(0, flow.FrontEnd.Session.LevelRow);
            flow.HandleKey(enter); // repeat must not launch a new match from the hub
            Assert.Equal(MenuScreen.Hub, flow.Screen);
            flow.HandleKeyRelease(enter);
            flow.HandleKey(enter); // open the list
            flow.HandleKeyRelease(enter);
            flow.HandleKey(enter); // confirm zone and push loadout
            flow.HandleKeyRelease(enter);
            flow.HandleKey(enter); // launch
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            Assert.NotSame(level, flow.Level);
            Assert.Equal(0, flow.Level!.PurchasePads!.VmState.SessionPointerBank[2]);
            return;
        }

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(0, sceneLeft);
        var next = Assert.IsType<LevelScene>(flow.Level);
        Assert.NotSame(level, next);
        Assert.Equal("CONFT.MIS", Path.GetFileName(next.MissionPath));
        Assert.Equal(1, flow.FrontEnd.Session.LevelRow);
        Assert.Equal(1, next.SessionRoundWord);
        Assert.Equal(1, next.SkyCaptain!.Difficulty);
        Assert.Equal(287, next.SkyCaptain.Record!.Id); // round band < 3 of the CONFT ladder
        Assert.Null(next.MatchResult);
        Assert.Equal(0, next.PurchasePads!.VmState.SessionPointerBank[2]);
        // The held confirm key does not leak into the new round.
        flow.HandleKey(enter);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Same(next, flow.Level);
    }
}
