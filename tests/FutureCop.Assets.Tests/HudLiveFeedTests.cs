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

        Assert.Equal(0, flow.BuildHud().Player.ValueAe);
        level.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, pads.QueuedCommandCount(player));
        Assert.Equal(3, flow.BuildHud().Player.ValueA4);
        Assert.Equal(900, flow.BuildHud().Player.ValueAe);

        byte[] Paint()
        {
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, flow.BuildHud(), new HudSession(), level.HudGlobals(flow.Globals));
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
}
