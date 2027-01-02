using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HeavyUnitOtherMapsTests
{
    private const int Dt = RetailClock.TicksPerFrame;

    [ConftTheory]
    [InlineData("CONFT.MIS", 47, 51, 53, 55, 1500, 1525)]
    [InlineData("OVMP.MIS", 47, 51, 53, 55, 1500, 1525)]
    [InlineData("HK.MIS", 47, 51, 53, 55, 1500, 1525)]
    [InlineData("SLIM.MIS", 8, 10, 14, 6, 750, 765)]
    [InlineData("JOKE.MIS", 8, 10, 14, 6, 750, 765)]
    public void HeavyPadsOpenOnTheNextActiveFrameForEachBank(string mission,
        int tank1, int aircraft1, int tank2, int aircraft2, int period1, int period2)
    {
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission);
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var pads = scene.PurchasePads!;
        var p1Tank = pads.FindPad(tank1)!;
        var p1Aircraft = pads.FindPad(aircraft1)!;
        var p2Tank = pads.FindPad(tank2)!;
        var p2Aircraft = pads.FindPad(aircraft2)!;
        var all = new[] { p1Tank, p1Aircraft, p2Tank, p2Aircraft };
        Assert.All(all, pad =>
        {
            Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
            Assert.Equal(2, pad.MatchSelector);
            Assert.Equal(0x16, pad.Flags);
            Assert.False(pad.IsEnabled);
        });
        Assert.All(new[] { p1Tank, p1Aircraft }, pad => Assert.Equal(12, pad.TargetId));
        Assert.All(new[] { p2Tank, p2Aircraft }, pad => Assert.Equal(16, pad.TargetId));

        // Keep both bases active in SLIM/JOKE split play. In solo, visit each base
        // before funding it (HK has no supported second WALK spawn).
        var walker = new MechBody { X = p1Tank.WorldX, Y = p1Tank.WorldY, Z = p1Tank.WorldZ, Form = 0 };
        scene.AttachWalker(walker);
        bool split = mission is "SLIM.MIS" or "JOKE.MIS";
        if (split)
        {
            scene.EnableSecondPlayer();
            var p2 = scene.SecondPlayer!;
            (p2.X, p2.Y, p2.Z) = (p2Tank.WorldX, p2Tank.WorldY, p2Tank.WorldZ);
        }
        var score = scene.Objectives!.Score.Score;
        void Frame(int bank1, int bank2)
        {
            score[0] = bank1;
            score[1] = bank2;
            if (split) scene.AdvanceSplitFrame(Dt, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            else scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        }

        var t30 = pads.Timers[30];
        var t31 = pads.Timers[31];
        Assert.Equal((period1, period2), (t30.Period, t31.Period));
        // Cover both initial phases, then cross the threshold one bank at a time.
        for (int i = 0; i <= period2 / Dt; i++) Frame(49, 49);
        Assert.Equal((1, 1), (t30.Count, t31.Count));
        Assert.All(all, pad => Assert.False(pad.IsEnabled));
        Assert.All(all, pad => Assert.Null(pad.LastFire));

        var units = scene.CsacSpawner!.SpawnedUnits;
        if (mission == "CONFT.MIS")
            Assert.DoesNotContain(units, u => u.SourceSlot.Record.Id is 50 or 52 or 54 or 56);

        void CheckOpening(ScriptTimerEntry timer, int bank2, params PurchasePad[] pair)
        {
            // gTickScriptTimers.c:49-58: the first strictly negative remainder fires.
            int frames = timer.Remaining / Dt + 1;
            Assert.InRange(frames, 1, timer.Period / Dt + 1);
            for (int i = 0; i < frames; i++)
            {
                Assert.Equal(1, timer.Count);
                Frame(50, bank2);
            }
            Assert.Equal(0, timer.Count);
            Assert.All(pair, pad =>
            {
                Assert.Equal(0x16, pad.Flags);
                var queue = pads.CommandQueueOf(pad.Attachment!);
                Assert.Equal(1, queue.Count);
                Assert.Equal(((byte)0x7A, (byte)1), queue[0]);
            });

            // Only the next active message 6 may remove the pair and open the pad.
            Frame(50, bank2);
            Assert.All(pair, pad =>
            {
                Assert.True(pad.IsEnabled);
                Assert.Equal(0, pads.QueuedCommandCount(pad.Attachment!));
            });
        }

        CheckOpening(t30, 49, p1Tank, p1Aircraft);
        Assert.Equal(1, t31.Count);
        Assert.False(p2Tank.IsEnabled);
        Assert.False(p2Aircraft.IsEnabled);
        if (!split) (walker.X, walker.Y, walker.Z) = (p2Tank.WorldX, p2Tank.WorldY, p2Tank.WorldZ);
        CheckOpening(t31, 50, p2Tank, p2Aircraft);
        if (mission == "CONFT.MIS")
        {
            foreach (var (id, yaw) in new[] { (50, 0x800), (52, 0x400), (54, 0), (56, 0xC00) })
            {
                var cue = Assert.Single(units, u => u.SourceSlot.Record.Id == id);
                Assert.Equal(0x0B, cue.EntityType);
                Assert.Equal(yaw, cue.SourceSlot.Record.U16(0x26));
                var basis = new int[9];
                cue.FillBasis(basis);
                Assert.Equal(FutureCop.Assets.RetailAngles.SinCos(yaw), (basis[6], basis[8]));
            }
        }
        Assert.All(all, pad => Assert.True(pad.IsEnabled));
        Assert.All(all, pad => Assert.Null(pad.LastFire));
    }
}
