using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HeavyUnitOtherMapsTests
{
    private const int Dt = RetailClock.TicksPerFrame;
    // A whole Cfun period plus slack, independently of its randomized initial phase.
    private const int TimerFrames = 1525 / Dt + 10;

    [ConftTheory]
    [InlineData("SLIM.MIS")]
    [InlineData("JOKE.MIS")]
    public void HeavyPadsOpenFromBothBanksThroughSplitFrames(string mission)
    {
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission);
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var pads = scene.PurchasePads!;
        var p1Tank = pads.FindPad(8)!;
        var p1Aircraft = pads.FindPad(10)!;
        var p2Tank = pads.FindPad(14)!;
        var p2Aircraft = pads.FindPad(6)!;
        var all = new[] { p1Tank, p1Aircraft, p2Tank, p2Aircraft };
        Assert.All(all, pad =>
        {
            Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
            Assert.Equal(0x16, pad.Flags);
            Assert.False(pad.IsEnabled);
        });
        Assert.All(new[] { p1Tank, p1Aircraft }, pad => Assert.Equal(12, pad.TargetId));
        Assert.All(new[] { p2Tank, p2Aircraft }, pad => Assert.Equal(16, pad.TargetId));

        // Each base remains in the split frame's active cull: no pad flag or timer is forced.
        scene.AttachWalker(new MechBody { X = p1Tank.WorldX, Y = p1Tank.WorldY, Z = p1Tank.WorldZ, Form = 0 });
        scene.EnableSecondPlayer();
        var p2 = scene.SecondPlayer!;
        (p2.X, p2.Y, p2.Z) = (p2Tank.WorldX, p2Tank.WorldY, p2Tank.WorldZ);
        var score = scene.Objectives!.Score.Score;
        void Frame(int bank)
        {
            score[0] = bank;
            score[1] = bank;
            scene.AdvanceSplitFrame(Dt, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        }

        for (int i = 0; i < TimerFrames; i++) Frame(49);
        Assert.All(all, pad => Assert.False(pad.IsEnabled));
        Assert.All(all, pad => Assert.Null(pad.LastFire));
        for (int i = 0; i < TimerFrames && all.Any(pad => !pad.IsEnabled); i++) Frame(50);
        Assert.All(all, pad => Assert.True(pad.IsEnabled, $"{mission}: a heavy pad did not open"));
        Assert.All(all, pad => Assert.Null(pad.LastFire));
    }
}
