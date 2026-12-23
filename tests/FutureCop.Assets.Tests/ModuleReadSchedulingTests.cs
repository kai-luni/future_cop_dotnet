using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ModuleReadSchedulingTests
{
    // gCompleteModuleBufferRead.c:87-100 advances on the successful second RVWS read before
    // recycling it. The shipped M2C zone 377 script requests stream 39 at 0x342000; its next
    // RVWS buffer starts at 0x348000. With no mixer the VAGB upload fails, so it cannot later
    // reposition the reader through gStartVagmAudioStream.c:67-69.
    [MissionFact("CW/M2C.MIS")]
    public void BoundaryReadAdvancesPositionBeforeRecyclingThroughSceneRequest()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        if (scene.Walker is null && scene.Parts.Count > 1)
            scene.AttachWalker(MechSpawn.CreateWalker(scene.Actor, scene.Parts[0].Model, scene.Map, scene.Parts[1].Model));
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var zone = Assert.IsType<PurchasePad>(pads.FindPad(377));
        var walker = Assert.IsType<MechBody>(scene.Walker);
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        Assert.Null(scene.SfxMixer);
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(new byte[] { 0xA7, 0x0C, 0x00 }, pads.Pool.Slice(zone.Script0Offset)[..3].ToArray());
        walker.X = zone.WorldX;
        walker.Y = zone.WorldY;
        walker.Z = zone.WorldZ;
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.True(zone.LastFire is { Triggered: true });
        Assert.Equal(39, portrait.OutStreamId);
        Assert.Equal(0x342000, portrait.ReadPosition);
        for (int i = 0; i < 100 && !portrait.ReadStopped; i++)
            scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.True(portrait.ReadStopped);
        Assert.Equal(0x34E000, portrait.ReadPosition);
    }
}
