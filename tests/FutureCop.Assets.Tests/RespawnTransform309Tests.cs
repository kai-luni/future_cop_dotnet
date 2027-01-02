using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RespawnTransform309Tests
{
    [ConftFact]
    public void RespawnPreservesSecondCompanionWorldOrientationForRendering()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene = flow.Level!;
        for (int i = 0; i < 60; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0x40000000, AnalogPad.Digital,
                0x40000000, AnalogPad.Digital);
        var body = scene.SecondPlayer!;
        // With no lock, gSlewEntityAim.c:191 last wrote a world-space yaw before the death.
        int angle = body.Angle;
        Assert.NotEqual(0, angle);
        var orientation = ScriptRender.Rotation(angle, 0, 0);
        Assert.Equal(1, scene.SecondPlayerUnit!.HandleMessage(4, scene.Entities!, null));
        for (int i = 0; i < 200 && scene.SecondPlayerUnit.Dead; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.False(scene.SecondPlayerUnit.Dead);
        scene.RenderSplit(new LevelCamera(), new LevelCamera());
        var pass = scene.LastSplitPasses[0]!;
        Assert.True(pass.OtherMechParts.Count > 1);
        Assert.Equal(ScriptRender.Compose(orientation, pass.View).W, pass.OtherMechParts[1].Matrix.W);
    }

    [ConftTheory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void CountdownRespawnRefreshesPreviousFrameCentreAndCompanionForBothPlayers(int slot, bool companionPoint)
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene = flow.Level!;
        var bodies = new[] { scene.Walker!, scene.SecondPlayer! };
        var units = new[] { scene.PlayerUnit!, scene.SecondPlayerUnit! };
        var actors = new[] { scene.Actor, scene.SecondActor! };
        // Drive the real player entities away from their spawn checkpoints before message 4.
        for (int i = 0; i < 60; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0x40000000, AnalogPad.Digital,
                0x40000000, AnalogPad.Digital);
        var mis = new MisFile(scene.MissionPath);
        var expectedCentres = new (int X, int Y, int Z)[2];
        var expectedAnchors = new (int X, int Y, int Z)[2];
        for (int i = 0; i < 2; i++)
        {
            var body = bodies[i];
            var unit = units[i];
            var (x, y, z) = unit.Checkpoint;
            Assert.NotEqual((x, z), (body.X, body.Z));
            var matrix = new Gte.Mat(body.Basis, x, y, z);
            var bounds = body.FrameBounds![body.InstanceFrame];
            // gRespawnPlayerEntity.c:138-144 uses the pre-reset displayed frame and current basis
            // after copying the checkpoint, before :177 resets the animation tracks.
            expectedCentres[i] = Gte.TransformWorld(Gte.Load(matrix), bounds[0], bounds[1], bounds[2]);
            var main = PlayerForm.ModelOf(actors[i], mis.Models, 0);
            expectedAnchors[i] = PlayerAssembly.Point(main, body.InstanceFrame, 0, matrix);
            Assert.NotEqual(expectedCentres[i], (body.ContactX, body.ContactY, body.ContactZ));
            Assert.Equal(1, unit.HandleMessage(4, scene.Entities!, null));
        }
        for (int i = 0; i < 200 && units.Any(u => u.Dead); i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.False(units[slot].Dead);
        if (!companionPoint)
        {
            Assert.Equal(expectedCentres[slot],
                (bodies[slot].ContactX, bodies[slot].ContactY, bodies[slot].ContactZ));
        }
        else
        {
            // Companion +0x50 is consumed by the resupply-cell placement path, not just a test observer.
            var cell = scene.ResupplyCellFor(scene.Pickups!.Players[slot]!);
            Assert.NotNull(cell);
            var companion = PlayerForm.ModelOf(actors[slot], mis.Models, 2);
            var basis = cell!.Companion.Basis;
            var anchor = expectedAnchors[slot];
            var matrix = new Gte.Mat(basis, anchor.X, anchor.Y, anchor.Z);
            Assert.Equal(PlayerAssembly.Point(companion, bodies[slot].CompanionTrack.Frame, 0, matrix),
                cell.Companion.Point);
        }
    }
}
