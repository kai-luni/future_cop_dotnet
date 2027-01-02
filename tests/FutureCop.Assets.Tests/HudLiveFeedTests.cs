using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HudLiveFeedTests
{
    private static MenuFlow StartMission()
    {
        string mission = Assert.IsType<string>(LevelSceneRetirementTests.FindMission());
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    [ConftFact]
    public void LiveConftUnitEmitsOriginalRadarPackets()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);
        level.Walker!.Angle = 0;
        var spawner = Assert.IsType<CsacUnitSpawner>(level.CsacSpawner);
        var slot = Assert.Single(spawner.Slots, s => s.Record.Id == 26);
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 0));
        level.Entities!.CullActive(level.MechWorld.X, level.MechWorld.Z);
        Assert.Contains(unit, level.Entities.Active);

        var hud = flow.BuildHud();
        var session = level.ScoreSession(flow.Session);
        var globals = level.HudGlobals(flow.Globals);
        var device = new HudRadarDrawVectorTests.Recorder();
        HudDraw.Draw(device, hud, session, globals);

        Assert.Equal(HudRadarDrawVectorTests.ReadPackets("conft"), device.Packets);

        // Render through the same desktop entry point that blits the gameplay HUD.
        var bgrx = new byte[LevelScene.Width * LevelScene.Height * 4];
        level.Render(flow.Camera);
        var withoutHud = new byte[bgrx.Length];
        FrameBlit.RgbToBgrx(level.Rgb, LevelScene.Width, LevelScene.Height, withoutHud, 1);
        flow.RenderScene(bgrx, 1);
        int pixel = (16 * LevelScene.Width + 40) * 4;
        Assert.False(bgrx.AsSpan(pixel, 4).SequenceEqual(withoutHud.AsSpan(pixel, 4)));
    }

    [ConftFact]
    public void PlayerCommandArmsLabelThroughMenuHudAndExpires()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);
        var player = Assert.IsType<PlayerUnit>(level.PlayerUnit);
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        pads.VmState.OnCommandByTag!(player.RecordId, 0x61, 3);

        // Spawn stores +0xA4 = 0 and +0xAE = 900 (gResetActorAndPlaceView.c:243,247), so the HUD
        // label gate (gDrawInGameHud.c:204-208) is already open before any command.
        Assert.Equal(0, flow.BuildHud().Player.ValueA4);
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);
        level.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, pads.QueuedCommandCount(player));
        Assert.Equal(3, flow.BuildHud().Player.ValueA4);
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);

        byte[] Paint()
        {
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, flow.BuildHud(), new HudSession(), level.HudGlobals(flow.Globals), level.Vram);
            return rgb.Skip(74 * 320 * 3).Take(5 * 320 * 3).ToArray();
        }

        var armed = Paint();
        for (int tick = 0; tick < 899; tick++)
            level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, flow.BuildHud().Player.ValueAe);
        Assert.Equal(armed, Paint());
        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, flow.BuildHud().Player.ValueAe);
        Assert.NotEqual(armed, Paint());
    }

    /// <summary>
    /// One frame delta larger than the remaining label ticks: retail subtracts it from
    /// (u16)cooldown and stores only the low 16 bits (gUpdateChaseCamera.c:341-350), and the HUD
    /// reads that word as s16 (gDrawInGameHud.c:12,204). With 900 ticks left and a 70000-tick
    /// delta the stored word is (u16)(900 - 70000) = 0xF214, i.e. -3564 as s16: the label hides
    /// and the wrapped word stays while the s16 gate is closed. A plain int countdown would keep
    /// -69100 instead. Command 0x61 also arms the control block's camera words +0xA6/+0xA7/+0xAA
    /// (gDispatchQueuedPlayerCommands.c:91-93), read by gUpdateChaseCamera.c:365-433 through the
    /// Info569EC view of the same +0xAC block.
    /// </summary>
    [ConftFact]
    public void OvershootingFrameDeltaStoresTheRetailLabelWordAndHidesTheLabel()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);
        var player = Assert.IsType<PlayerUnit>(level.PlayerUnit);
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        pads.VmState.OnCommandByTag!(player.RecordId, 0x61, 3);
        level.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, pads.QueuedCommandCount(player));
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);
        Assert.Equal((1, 1, 0), level.HudCameraWords(0));

        byte[] Rows(bool label = true)
        {
            var hud = flow.BuildHud();
            if (!label) hud = hud with { Player = hud.Player with { ValueAe = 0 } };
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, hud, new HudSession(), level.HudGlobals(flow.Globals), level.Vram);
            return rgb.Skip(74 * LevelScene.Width * 3).Take(8 * LevelScene.Width * 3).ToArray();
        }
        var armed = Rows();
        Assert.NotEqual(armed, Rows(label: false));

        level.AdvanceSoloFrame(70000, 0, 0, AnalogPad.Digital);
        var after = flow.BuildHud().Player;
        Assert.Equal(3, after.ValueA4);
        Assert.Equal(-3564, after.ValueAe);
        Assert.Equal(0xF214, unchecked((ushort)after.ValueAe));
        Assert.Equal(Rows(label: false), Rows());

        // The s16 gate stays closed: another frame keeps the wrapped word and the hidden label.
        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(-3564, flow.BuildHud().Player.ValueAe);
        Assert.Equal(Rows(label: false), Rows());
    }

    /// <summary>
    /// The HUD label timer is the chase camera's +0xAE cooldown word of the player's +0xAC control
    /// block: spawn stores +0xA4 = 0 and +0xAE = 900 (gResetActorAndPlaceView.c:243,247), Select
    /// preset cycling restores +0xAE = 900 (gUpdateChaseCamera.c:232-238), player command 0x61
    /// restarts it (gDispatchQueuedPlayerCommands.c:94) and the camera step counts it down by the
    /// frame's elapsed ticks (gUpdateChaseCamera.c:339-351). gDrawInGameHud.c:204-208 gates the
    /// painted label on that same s16 word (+0xAE), so the spawn value and the Select reset arm the
    /// label without any 0x61 command.
    /// </summary>
    [ConftFact]
    public void SpawnSelectAndCommandDriveTheSharedHudLabelTimerWord()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);
        var player = Assert.IsType<PlayerUnit>(level.PlayerUnit);
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        byte[] Rows(bool label = true)
        {
            var hud = flow.BuildHud();
            if (!label) hud = hud with { Player = hud.Player with { ValueAe = 0 } };
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, hud, new HudSession(), level.HudGlobals(flow.Globals), level.Vram);
            return rgb.Skip(74 * LevelScene.Width * 3).Take(8 * LevelScene.Width * 3).ToArray();
        }

        // Spawn: +0xA4 = 0, +0xAE = 900, so label 0 is painted before any command.
        Assert.Equal(0, flow.BuildHud().Player.ValueA4);
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);
        Assert.NotEqual(Rows(), Rows(label: false));

        // Countdown: the camera step subtracts the frame delta from the same word.
        level.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(890, flow.BuildHud().Player.ValueAe);
        for (int tick = 0; tick < 89; tick++)
            level.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, flow.BuildHud().Player.ValueAe);
        Assert.Equal(Rows(label: false), Rows());

        // Select press: gUpdateChaseCamera.c:232-238 cycles the preset and stores +0xAE = 900 again.
        level.AdvanceSoloFrame(0, 0, ChaseCameraState.CameraButtonMask, AnalogPad.Digital);
        Assert.Equal(1, level.ChaseCamera.State);
        Assert.Equal(1, flow.BuildHud().Player.ValueA4);
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);
        Assert.Equal(flow.BuildHud().Player.ValueAe, level.ChaseCamera.Cooldown);
        Assert.NotEqual(Rows(), Rows(label: false));

        // Release the button and let the Select timer run out, then command 0x61 restarts the word
        // at 900 before the same frame's camera step subtracts its delta.
        level.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        for (int tick = 0; tick < 90; tick++)
            level.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, flow.BuildHud().Player.ValueAe);
        Assert.Equal(Rows(label: false), Rows());
        pads.VmState.OnCommandByTag!(player.RecordId, 0x61, 3);
        level.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, pads.QueuedCommandCount(player));
        Assert.Equal(3, flow.BuildHud().Player.ValueA4);
        Assert.Equal(890, flow.BuildHud().Player.ValueAe);
        Assert.Equal(flow.BuildHud().Player.ValueAe, level.ChaseCamera.Cooldown);
        Assert.NotEqual(Rows(), Rows(label: false));
    }

    [ConftFact]
    public void AttachedPartnerReachesMenuHudAndHonoursDeadZone()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);
        var player = level.Walker!;
        var partner = new MechBody { Port = 1, X = player.X + 0x30000, Z = player.Z };
        level.AttachSecondPlayer(partner, 16);
        var globals = level.HudGlobals(flow.Globals);
        var session = new HudSession();
        var reference = flow.BuildHud().Radar!.Value;
        var bearing = new RadarReference(partner.X, partner.Z, 0);
        var expected = RadarMarkers.DrawRadarMarkers(reference, 0, 0, null, 2, 0, bearing);
        var line = Assert.IsType<RadarLinePacket>(expected.OtherPlayerBearingLine);
        byte[] Paint()
        {
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, flow.BuildHud(), session, globals);
            return rgb;
        }

        int pixel = (line.Y1 * LevelScene.Width + line.X1) * 3;
        byte present = Paint()[pixel];
        partner.X = player.X;
        Assert.Equal(2, globals.PlayerCount);
        Assert.Equal(0x80, present);
        Assert.NotEqual(present, Paint()[pixel]);
    }

    private const double FrameSeconds = 0.033;
    private const int DeadZone = 0x2000;

    /// <summary>
    /// The HUD block of player slot <paramref name="side"/> painted by <see cref="InGameHud.Paint"/>;
    /// <paramref name="partner"/> and <paramref name="label"/> drop one feed of the same block.
    /// </summary>
    private static byte[] PaintSide(MenuFlow flow, int side, HudSession session, bool partner = true,
        bool label = true)
    {
        var level = Assert.IsType<LevelScene>(flow.Level);
        var hud = flow.BuildHud(side);
        if (!partner) hud = hud with { Partner = null };
        if (!label) hud = hud with { Player = hud.Player with { ValueAe = 0 } };
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        InGameHud.Paint(rgb, hud, session, level.HudGlobals(flow.Globals), level.Vram);
        return rgb;
    }

    private static RadarLinePacket? ExpectedPartnerLine(HudGameBlock hud, HudSession session)
    {
        Assert.NotNull(hud.Radar);
        return RadarMarkers.DrawRadarMarkers(hud.Radar.Value, hud.Player.ValueC1, 0, null, 2, session.Mode,
            hud.Partner).OtherPlayerBearingLine;
    }

    /// <summary>
    /// HUD partner line and objective label with both players attached by the production host: the 2 PLAYER COMPETITIVE entry
    /// attaches the second player (MenuFlow.StartScene -&gt; LevelScene.EnableSecondPlayer) and every
    /// MenuFlow.Advance runs the split frame. Each side's HUD block then carries the other player
    /// (D_8009FA58[1 - side], gDrawRadarMarkers.c:114-123) and draws the bearing line outside the
    /// 0x2000 dead zone of gCheckRadarTargetBearing.c:41-59, none inside it. Retail draws the line only
    /// while session +0x5C is 0: the 2P Precinct Assault entry stores split = 1 there
    /// (gSelectPrecinctAssault2P.c:52) and hides it; Crime War 2P stores 0 (gSelectCrimeWar2P.c:54).
    /// </summary>
    [ConftFact]
    public void TwoPlayerEntryShowsThePartnerBearingLineOnBothHudSidesOutsideTheDeadZone()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);
        var globals = level.HudGlobals(flow.Globals);
        Assert.Equal(2, globals.PlayerCount);
        var unsplit = new HudSession();

        p2.X = p1.X;
        p2.Z = p1.Z + 0x30000;
        var hud0 = flow.BuildHud(0);
        var hud1 = flow.BuildHud(1);
        Assert.Equal(0, hud0.Player.ValueC1);
        Assert.Equal(1, hud1.Player.ValueC1);
        Assert.Equal((p2.X, p2.Z), (hud0.Partner!.Value.X, hud0.Partner.Value.Z));
        Assert.Equal((p1.X, p1.Z), (hud1.Partner!.Value.X, hud1.Partner.Value.Z));
        Assert.Equal((p2.X, p2.Z), (hud1.Radar!.Value.X, hud1.Radar.Value.Z));

        var line0 = Assert.IsType<RadarLinePacket>(ExpectedPartnerLine(hud0, unsplit));
        var line1 = Assert.IsType<RadarLinePacket>(ExpectedPartnerLine(hud1, unsplit));
        // The radar origins differ per side (8005A9C4.c:109: 0x280000 against 0x780000).
        Assert.NotEqual(line0.X0, line1.X0);
        var far0 = PaintSide(flow, 0, unsplit);
        var far1 = PaintSide(flow, 1, unsplit);
        var far0Without = PaintSide(flow, 0, unsplit, partner: false);
        var far1Without = PaintSide(flow, 1, unsplit, partner: false);
        // A pixel of each bearing line that only the partner feed lights.
        int pixel0 = LinePixel(far0, far0Without, line0);
        int pixel1 = LinePixel(far1, far1Without, line1);

        // Inside the dead zone on one axis the bearing test fails and no line is emitted.
        p2.X = p1.X;
        p2.Z = p1.Z + DeadZone;
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(0), unsplit));
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(1), unsplit));
        Assert.Equal(far0Without[pixel0], PaintSide(flow, 0, unsplit)[pixel0]);
        Assert.Equal(far1Without[pixel1], PaintSide(flow, 1, unsplit)[pixel1]);

        // The live Precinct Assault session carries split = 1 at +0x5C: retail draws no partner line,
        // so the partner feed leaves no trace on either side's raster.
        p2.X = p1.X;
        p2.Z = p1.Z + 0x30000;
        var live = level.ScoreSession(flow.Session);
        Assert.Equal(1, live.Mode);
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(0), live));
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(1), live));
        Assert.Equal(PaintSide(flow, 0, live), PaintSide(flow, 0, live, partner: false));
        Assert.Equal(PaintSide(flow, 1, live), PaintSide(flow, 1, live, partner: false));
    }

    /// <summary>
    /// Command 0x61 reaches the player entity carrying the addressed record id (gSendCommandByTag,
    /// 8004DC64.c:46-62), so player 2's own control block arms +0xA4/+0xAE (gDispatchQueuedPlayerCommands.c:89-95)
    /// during the split frame, and the label of each side stays up for exactly the 900 retail clock
    /// ticks its +0xAE countdown runs (gUpdateChaseCamera.c:341-350).
    /// </summary>
    [ConftFact]
    public void TwoPlayerEntryArmsAndExpiresTheObjectiveLabelOfBothPlayers()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        var pads = level.PurchasePads!;
        int frameTime = flow.Globals.FrameTime;
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);
        // Spawn stores 900 in +0xAE (gResetActorAndPlaceView.c:247) and the camera step counts the
        // shared word down by each frame's retail ticks (gUpdateChaseCamera.c:339-351).
        int spawnElapsed = flow.Globals.FrameTime - frameTime;
        Assert.Equal(900 - spawnElapsed, flow.BuildHud(0).Player.ValueAe);
        Assert.Equal(900 - spawnElapsed, flow.BuildHud(1).Player.ValueAe);

        var onCommandByTag = pads.VmState.OnCommandByTag!;
        onCommandByTag(p2.RecordId, 0x61, 3);
        onCommandByTag(p1.RecordId, 0x61, 0);
        frameTime = flow.Globals.FrameTime;
        flow.Advance(FrameSeconds);
        int elapsed = flow.Globals.FrameTime - frameTime;
        Assert.Equal(0, pads.QueuedCommandCount(p2));
        var hud1 = flow.BuildHud(1);
        Assert.Equal(3, hud1.Player.ValueA4);
        Assert.Equal(900 - elapsed, hud1.Player.ValueAe);
        Assert.Equal(0, flow.BuildHud(0).Player.ValueA4);
        Assert.Equal(hud1.Player.ValueAe, flow.BuildHud(0).Player.ValueAe);

        // Label rows of each side (gDrawInGameHud.c:203-209: x 12 for side 0, centred on 148 for side 1).
        // The second-game line of the Sky Captain blinks in the same rows, so every armed sample is
        // compared with the same frame painted without the label timer.
        byte[] Rows(byte[] rgb) => rgb.Skip(74 * LevelScene.Width * 3).Take(8 * LevelScene.Width * 3).ToArray();
        byte[] Label(int side, bool label = true) => Rows(PaintSide(flow, side, new HudSession(), label: label));
        var up0 = Label(0);
        var up1 = Label(1);
        int lastUpElapsed = elapsed, downElapsed;
        while (true)
        {
            frameTime = flow.Globals.FrameTime;
            flow.Advance(FrameSeconds);
            elapsed += flow.Globals.FrameTime - frameTime;
            if (flow.BuildHud(1).Player.ValueAe <= 0) break;
            lastUpElapsed = elapsed;
            up0 = Label(0);
            up1 = Label(1);
        }
        downElapsed = elapsed;
        var up0Cleared = Label(0, label: false);
        var up1Cleared = Label(1, label: false);
        Assert.NotEqual(up0, up0Cleared);
        Assert.NotEqual(up1, up1Cleared);
        Assert.True(lastUpElapsed < 900, $"label still up after {lastUpElapsed} ticks");
        Assert.True(downElapsed >= 900, $"label gone after {downElapsed} ticks");
        Assert.Equal(flow.BuildHud(1).Player.ValueAe, flow.BuildHud(0).Player.ValueAe);
        // Only the timer runs out; +0xA4 keeps the index.
        Assert.Equal(3, flow.BuildHud(1).Player.ValueA4);
        // The frame that reached 900 ticks no longer paints the label of either side.
        Assert.Equal(Label(0), Label(0, label: false));
        Assert.Equal(Label(1), Label(1, label: false));

        // The label of side 0 starts at x 12; the one of side 1 is centred on x 148
        // (148 - TextWidth / 2 with the doubled width func_80049340 returns over the mission's Cfnt
        // bank). Both strings start with the same glyph, so the shift of the leftmost inked column is
        // the shift of the pen.
        var font = level.HudFont;
        int centred = 148 - InGameHud.MeasureTextWidth(font, HudDraw.DefaultLabels[3]) / 2;
        Assert.Equal(centred - 12, ChangedColumns(up1, up1Cleared).Min() - ChangedColumns(up0, up0Cleared).Min());
        Assert.InRange(ChangedColumns(up0, up0Cleared).Min(), 12, 12 + 2);
        Assert.InRange(ChangedColumns(up1, up1Cleared).Min(), centred, centred + 2);
    }

    /// <summary>
    /// Command 0x61 also writes the chase-camera words of the same +0xAC control block: +0xA6
    /// current view slot = 1, +0xA7 next slot = 1, +0xAA blocked-view timer = 0
    /// (gDispatchQueuedPlayerCommands.c:91-93). gUpdateChaseCamera reads and writes them
    /// (gUpdateChaseCamera.c:365-433) and runs after the command pass of the same frame
    /// (gUpdatePlayerEntity.c:213 before :292), so the addressed player's camera restarts its
    /// blocked-view count from the command's zero. Drive player 2 into CONFT's map geometry via the
    /// live split input until its normal chase sight-line probe accumulates a non-zero timer; player
    /// 1 remains at spawn. This preserves a non-vacuous command reset and separates the slots.
    /// </summary>
    [ConftFact]
    public void CameraWordsOfCommand061RestartTheAddressedPlayersBlockedViewCount()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p2 = level.SecondPlayerUnit!;
        var pads = level.PurchasePads!;
        int spawnTime = flow.Globals.FrameTime;
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);

        // Both spawn sight lines are clear after the pre-lift eye and transformed +0x5C are used
        // (gResetActorAndPlaceView.c:249-250; gUpdatePlayerEntity.c:281-292;
        // gUpdateChaseCamera.c:251-261,365-373,426-428). Do not manufacture a blocked timer:
        // drive P2 forward with its host input until the production map probe finds an obstruction.
        Assert.Equal((1, 1, 0), level.HudCameraWords(0));
        Assert.Equal((1, 1, 0), level.HudCameraWords(1));
        Assert.Equal(0, level.SecondChaseCamera.SelectedPreset);
        flow.HandleKey(25); // P2 D-pad Up
        int frames = 0;
        while (frames < 200 && level.HudCameraWords(1).Timer == 0)
        {
            flow.Advance(FrameSeconds);
            frames++;
        }
        flow.HandleKeyRelease(25);
        Assert.True(frames < 200, "player 2 did not reach a blocked camera sight line");

        // The other player stayed at current 1, next 1, timer 0 (gUpdateChaseCamera.c:426-428).
        Assert.Equal((1, 1, 0), level.HudCameraWords(0));
        var before = level.HudCameraWords(1);
        Assert.Equal((1, 1), (before.Current, before.Next));
        Assert.True(before.Timer > 0, $"player 2 blocked-view timer {before.Timer}");
        // The accessor reports the camera record of that slot, which owns the words.
        Assert.Equal((level.SecondChaseCamera.CurrentSlot, level.SecondChaseCamera.NextSlot,
            level.SecondChaseCamera.BlockedTimer), before);

        var p1CooldownBefore = flow.BuildHud(0).Player.ValueAe;
        int frameTime = flow.Globals.FrameTime;
        pads.VmState.OnCommandByTag!(p2.RecordId, 0x61, 3);
        flow.Advance(FrameSeconds);
        int elapsed = flow.Globals.FrameTime - frameTime;
        Assert.Equal(0, pads.QueuedCommandCount(p2));

        // The command zeroed +0xAA before the camera step, which then stored only this frame's
        // ticks; without the write the count would carry the previous frames plus elapsed.
        Assert.True(before.Timer + elapsed > elapsed);
        Assert.Equal((1, 1, elapsed), level.HudCameraWords(1));
        // Only the addressed player's block is written. The other cooldown changes only if it was
        // positive at the start of this frame (gUpdateChaseCamera.c:339-351); after the drive it has
        // expired, rather than continuing to decrease for the entire elapsed time.
        Assert.Equal((1, 1, 0), level.HudCameraWords(0));
        Assert.Equal(0, flow.BuildHud(0).Player.ValueA4);
        Assert.True(flow.Globals.FrameTime - spawnTime > 900);
        Assert.Equal(0, p1CooldownBefore);
        Assert.Equal(p1CooldownBefore, flow.BuildHud(0).Player.ValueAe);
        Assert.Equal(3, flow.BuildHud(1).Player.ValueA4);
        Assert.Equal(900 - elapsed, flow.BuildHud(1).Player.ValueAe);
    }

    /// <summary>
    /// The gauge animation word +0x64 of each sub-screen is the state byte of that player's own gauge
    /// record (record at control block +0x54, state at record +0x10), which gDrawInGameHud reads as
    /// the "gauge full" flag of the bar (gDrawInGameHud.c:195,199). BuildHud fed the first player's
    /// word to both sub-screens before; hurting only player 2 in the live split session separates them.
    /// </summary>
    [ConftFact]
    public void TwoPlayerEntryFeedsEachSubScreensGaugeWordFromItsOwnGaugeRecord()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p2 = level.SecondPlayerUnit!;
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);

        // gInitHudGauge (func_8005A0C4) leaves both records full: +0x64 = 2.
        Assert.Equal(2, level.PlayerGaugeState);
        Assert.Equal(2, level.SecondPlayerGaugeState);
        Assert.Equal(2, flow.BuildHud(0).Player.Value64);
        Assert.Equal(2, flow.BuildHud(1).Player.Value64);

        // Only player 2 crosses its gauge limit (maxHealth / 3 at record +0x0C): its record falls to
        // state 1 (gSetEntityGaugeValue.c) while player 1's own record keeps state 2.
        int limit = (int)p2.MaxHealth / 3;
        p2.Invulnerability326 = 0;
        p2.ApplyHit(p2.Health - (limit - 1), 0);
        flow.Advance(FrameSeconds);
        Assert.Equal(1, level.SecondPlayerGaugeState);
        Assert.Equal(2, level.PlayerGaugeState);
        Assert.Equal(2, flow.BuildHud(0).Player.Value64);
        Assert.Equal(1, flow.BuildHud(1).Player.Value64);

        // The word reaches the bar: with the frame-stamp blink bit set func_80047BE8 halves the
        // colours of the full gauge (gDrawInGameHud.c:195,199; 80047BE8.c:18,78-79), so side 1's
        // raster differs from the same block carrying the full-gauge word.
        var blink = level.HudGlobals(flow.Globals with { FrameTime = flow.Globals.FrameTime | 0x80 });
        byte[] GaugeBand(int? word64)
        {
            var hud = flow.BuildHud(1);
            if (word64 is int word) hud = hud with { Player = hud.Player with { Value64 = word } };
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, hud, new HudSession(), blink, level.Vram);
            return rgb.Skip(200 * LevelScene.Width * 3).Take(40 * LevelScene.Width * 3).ToArray();
        }
        Assert.NotEqual(GaugeBand(word64: null), GaugeBand(2));
    }

    /// <summary>
    /// Mode gap closed: the live 2 PLAYER COOPERATIVE entry (<c>gSelectCrimeWar2P.c:53-54</c>:
    /// <c>players = 2</c>, <c>split = 0</c>) starts <c>CW/M2C.MIS</c> through <see cref="MenuFlow"/>
    /// with <c>LevelScene.ScoreSession</c> preserving <c>Mode = 0</c> (<c>gGameSession-&gt;unk5C == 0</c>).
    /// Through <see cref="MenuFlow.RenderScene"/> (<c>PaintLevelHud</c> -&gt; <c>InGameHud.Paint</c>
    /// with <see cref="HudViewport.For"/>), both sub-screens draw the partner bearing line outside
    /// the <c>0x2000</c> dead zone (<c>gDrawRadarMarkers.c:114-123</c>), hide it inside the dead
    /// zone (<c>gCheckRadarTargetBearing.c:41-59</c>), and omit the Precinct Assault score block
    /// (<c>gDrawInGameHud.c:213</c>).
    /// </summary>
    [RetailFact]
    public void CrimeWarTwoPlayerEntryDrawsThePartnerBearingLineOnBothHudSidesThroughRenderScene()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? frontEnd = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (frontEnd == null || !File.Exists(frontEnd))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }

        // Main menu Down -> "2 PLAYER COOPERATIVE" (entry 1, gSelectCrimeWar2P) -> P1/P2 Ready ->
        // Select Zone -> m2c -> P1/P2 Ready -> CW/M2C.MIS in MenuScreen.Scene.
        var flow = new MenuFlow(frontEnd, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 36, 36, 43, 36, 36, 36, 43 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);

        var level = Assert.IsType<LevelScene>(flow.Level);
        var p1 = Assert.IsType<MechBody>(level.Walker);
        var p2 = Assert.IsType<MechBody>(level.SecondPlayer);
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);

        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0, flow.FrontEnd.Session.Split);
        Assert.Equal(2, level.HudGlobals(flow.Globals).PlayerCount);
        var live = level.ScoreSession(flow.Session);
        Assert.Equal(0, live.Mode);

        p2.X = p1.X;
        p2.Z = p1.Z + 0x30000;
        var line0 = Assert.IsType<RadarLinePacket>(ExpectedPartnerLine(flow.BuildHud(0), live));
        var line1 = Assert.IsType<RadarLinePacket>(ExpectedPartnerLine(flow.BuildHud(1), live));
        Assert.NotEqual(line0.X0, line1.X0);

        var farBgrx = new byte[LevelScene.Width * LevelScene.Height * 4];
        flow.RenderScene(farBgrx, 1);

        p2.X = p1.X;
        p2.Z = p1.Z + DeadZone;
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(0), live));
        Assert.Null(ExpectedPartnerLine(flow.BuildHud(1), live));

        var nearBgrx = new byte[LevelScene.Width * LevelScene.Height * 4];
        flow.RenderScene(nearBgrx, 1);

        int bgrx0 = BgrxLinePixel(farBgrx, nearBgrx, line0, xOffset: 0);
        int bgrx1 = BgrxLinePixel(farBgrx, nearBgrx, line1, xOffset: HudViewport.For(1).OffsetX);
        Assert.Equal((0x80, 0x80, 0x80), (farBgrx[bgrx0], farBgrx[bgrx0 + 1], farBgrx[bgrx0 + 2]));
        Assert.Equal((0x80, 0x80, 0x80), (farBgrx[bgrx1], farBgrx[bgrx1 + 1], farBgrx[bgrx1 + 2]));

        // gDrawInGameHud.c:213 returns before the score/counter text when +0x5C != 1. The label
        // gate at :204-208 precedes it and the spawn timer +0xAE = 900 (gResetActorAndPlaceView.c:247,
        // counted down by gUpdateChaseCamera.c:339-351) keeps the +0xA4 = 0 label painted at row 74.
        var recorder = new HudDrawVectorTests.Recorder();
        HudDraw.Draw(recorder, flow.BuildHud(0), live, level.HudGlobals(flow.Globals));
        var texts = recorder.Calls.Where(c => c.StartsWith("TEXT ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { $"TEXT \"{HudDraw.DefaultLabels[0]}\" 12 74 8" }, texts);
    }

    /// <summary>
    /// Command 0x61 writes <c>+0xA4 = arg</c> (<c>gDispatchQueuedPlayerCommands.c:90</c>), which is
    /// the chase-camera preset byte <c>info-&gt;state</c> (<c>gUpdateChaseCamera.c:249</c>). In the same
    /// frame (<c>gUpdatePlayerEntity.c:213</c> before <c>:292</c>), the addressed player's camera
    /// moves to that preset, and if preset 5/6 has no <c>0x40</c> MapZone overlap the camera step
    /// resets <c>+0xA4</c> to 0 (<c>gUpdateChaseCamera.c:240-245</c>) before the HUD reads it
    /// (<c>gDrawInGameHud.c:205</c>).
    /// </summary>
    [ConftFact]
    public void Command061UpdatesTheAddressedPlayersChaseCameraPresetAndZoneFallback()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        var pads = level.PurchasePads!;
        int spawnTime = flow.Globals.FrameTime;
        for (int i = 0; i < 5; i++) flow.Advance(FrameSeconds);

        Assert.Equal(0, level.ChaseCamera.State);
        Assert.Equal(0, level.SecondChaseCamera.State);
        Assert.Equal(0, flow.Camera.PresetState);
        Assert.Equal(0, flow.SecondCamera.PresetState);

        pads.VmState.OnCommandByTag!(p2.RecordId, 0x61, 3);
        flow.Advance(FrameSeconds);

        Assert.Equal(3, level.SecondChaseCamera.State);
        Assert.Equal(3, flow.SecondCamera.PresetState);
        Assert.Equal(3, flow.BuildHud(1).Player.ValueA4);
        Assert.True(flow.BuildHud(1).Player.ValueAe > 0);
        // Player 1's own camera and label stay untouched.
        Assert.Equal(0, level.ChaseCamera.State);
        Assert.Equal(0, flow.Camera.PresetState);
        Assert.Equal(0, flow.BuildHud(0).Player.ValueA4);
        // Player 1 keeps its spawn timer (gResetActorAndPlaceView.c:247) counted down by the camera
        // step (gUpdateChaseCamera.c:339-351) over the five spawn frames plus this frame.
        Assert.Equal(900 - (flow.Globals.FrameTime - spawnTime), flow.BuildHud(0).Player.ValueAe);

        // Outside any 0x40-flagged camera zone, gUpdateChaseCamera.c:240-245 resets preset 5 to 0
        // in the same tick; because +0xA4 is shared with the HUD label, BuildHud sees 0 too.
        foreach (var pad in pads.Pads)
            if (pad.Kind == PurchasePadKind.MapZone) pad.Flags &= unchecked((byte)~ChaseCameraState.CameraZoneFlag);
        int frameTime = flow.Globals.FrameTime;
        pads.VmState.OnCommandByTag!(p1.RecordId, 0x61, 5);
        flow.Advance(FrameSeconds);
        int elapsed = flow.Globals.FrameTime - frameTime;

        Assert.Equal(0, level.ChaseCamera.State);
        Assert.Equal(0, flow.Camera.PresetState);
        Assert.Equal(0, flow.BuildHud(0).Player.ValueA4);
        Assert.Equal(900 - elapsed, flow.BuildHud(0).Player.ValueAe);
    }

    private static int BgrxLinePixel(byte[] with, byte[] without, RadarLinePacket line, int xOffset)
    {
        int x = line.X0, y = line.Y0;
        int dx = Math.Abs(line.X1 - x), dy = -Math.Abs(line.Y1 - y);
        int sx = x < line.X1 ? 1 : -1, sy = y < line.Y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            int pixel = (y * LevelScene.Width + x + xOffset) * 4;
            if (with[pixel] != without[pixel] || with[pixel + 1] != without[pixel + 1]
                || with[pixel + 2] != without[pixel + 2])
            {
                return pixel;
            }
            if (x == line.X1 && y == line.Y1) break;
            int e2 = err * 2;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
        throw new Xunit.Sdk.XunitException($"no pixel of the partner line {line} at xOffset {xOffset} is visible");
    }

    /// <summary>
    /// The first pixel of the Bresenham run of <paramref name="line"/> (<see cref="InGameHud.DrawRadarLine"/>)
    /// that differs between <paramref name="with"/> and <paramref name="without"/>.
    /// </summary>
    private static int LinePixel(byte[] with, byte[] without, RadarLinePacket line)
    {
        int x = line.X0, y = line.Y0;
        int dx = Math.Abs(line.X1 - x), dy = -Math.Abs(line.Y1 - y);
        int sx = x < line.X1 ? 1 : -1, sy = y < line.Y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            int pixel = (y * LevelScene.Width + x) * 3;
            if (with[pixel] != without[pixel]) return pixel;
            if (x == line.X1 && y == line.Y1) break;
            int e2 = err * 2;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
        }
        throw new Xunit.Sdk.XunitException($"no pixel of the partner line {line} is visible");
    }

    private static IEnumerable<int> ChangedColumns(byte[] armed, byte[] expired)
    {
        int row = LevelScene.Width * 3;
        for (int x = 0; x < LevelScene.Width; x++)
            for (int y = 0; y < armed.Length / row; y++)
                for (int c = 0; c < 3; c++)
                    if (armed[y * row + x * 3 + c] != expired[y * row + x * 3 + c])
                    {
                        yield return x;
                        y = armed.Length / row;
                        break;
                    }
    }
}
