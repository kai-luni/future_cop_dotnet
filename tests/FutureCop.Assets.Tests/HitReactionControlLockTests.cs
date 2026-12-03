using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HitReactionControlLockTests
{
    [ConftFact]
    public void DirectHitLocksPadUntilCountdownExpires()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var player = scene.PlayerUnit!;
        player.HandleMessage(14, scene.Entities!, new DirectHit(0, 0, 0x10, null));
        Assert.Equal(600, player.HitFlash31A);
        scene.AdvanceSoloFrame(5, 1, 0x1040000, AnalogPad.Digital);
        Assert.Equal(0x40000u, scene.ProcessedPadWord);
        Assert.Equal(592, player.HitFlash31A);
        Assert.True(scene.Walker!.HitControlBlock > 0);
        for (int i = 1; i < 75; i++) scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal(0, player.HitFlash31A);
        scene.AdvanceSoloFrame(5, 0, 0x1040000, AnalogPad.Digital);
        Assert.Equal(0, scene.Walker.HitControlBlock);
        Assert.Equal(0x1040000u, scene.ProcessedPadWord);
    }
}
