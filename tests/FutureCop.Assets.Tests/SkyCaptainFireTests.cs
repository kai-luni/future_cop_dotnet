using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 113: the Sky Captain (type 0x25) fires on the production path. Retail arms the record's
/// three 16-byte attack descriptors - +0x24 -&gt; body slot +0xA0 (key 7, tracer), +0x58 -&gt; AI slot
/// +0x50 (key 8, type-3 direct shot), +0x68 -&gt; AI slot +0x78 (key 9, lob) - via
/// gInitAttackSchedulerSlot in gInitHoverEnemy.c:205 and gInitStrategicDrone.c:164-165, steps the AI
/// slots in gUpdateStrategicDrone.c:231-232 and the body slot in gUpdateHoverEnemy.c:371-373, and
/// both dispatch through gStepAttackScheduler.c:182-286 into gFireEntityWeapon (8005F6E8).
/// </summary>
public sealed class SkyCaptainFireTests
{
    [ConftFact]
    public void Spawn_ArmsTheThreeAttackSlotsFromTheRecordDescriptors()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        var d = scene.SkyCaptain!.Drone!;
        Assert.NotNull(d);

        // Every CONFT.MIS type-0x25 record (287/295/296/297) carries key 7 at source +0x24, key 8 at
        // +0x58 and key 9 at +0x68; the mission's D_800A2300 resolves keys 7/8/9 to types 12/3/4.
        var body = d.Body.SlotA0;
        Assert.NotNull(body.Definition);                 // 80032180.c:205
        Assert.Equal(7, body.Definition.Key);
        Assert.Equal(12, body.Definition.Type);          // tracer beam (8005F6E8.c:323)
        Assert.Equal(1u, d.Body.FA0);                    // +0xA0 non-zero -> 800324E0.c:372-373 steps it
        Assert.Equal(8, d.Slot0.Definition!.Key);        // 800331CC.c:164
        Assert.Equal(3, d.Slot0.Definition.Type);        // direct shot (8005F6E8.c:414)
        Assert.Equal(9, d.Slot1.Definition!.Key);        // 800331CC.c:165
        Assert.Equal(4, d.Slot1.Definition.Type);        // lob (8005F6E8.c:259-267)
    }

    [ConftFact]
    public void FiresAtThePlayerThroughItsOwnTickOnTheProductionPath()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var sky = scene.SkyCaptain!;
        var d = sky.Drone!;
        Assert.NotNull(d);

        // Only world setup: put the walker inside the slots' acquisition range (descriptor +0x0C
        // 0x1000, searched as Range0A << 4 = 0x10000, 8004E80C.c:74-76) of the drone. No fire state,
        // target or timer of the drone is touched from here.
        var walker = scene.Walker!;
        walker.X = d.Body.Pos[0] - 0x8000;
        walker.Y = d.Body.Pos[1];
        walker.Z = d.Body.Pos[2];

        var env = sky.AttackEnv;
        int frames = 0;
        while (frames < 240 &&
               env.DirectShots.Count == 0 && env.TracerBeams.Count == 0 && env.LobShots.Count == 0)
        {
            scene.AdvanceSkyCaptain(1);                  // the production message-6 frame
            frames++;
        }

        int total = env.DirectShots.Count + env.TracerBeams.Count + env.LobShots.Count;
        Assert.True(total > 0, $"Sky Captain recorded no shot within {frames} production frames");

        // The type-3 direct shot (key 8, AI slot +0x50) carries the acquired target: the player
        // candidate published into the scheduler env (D_800A8F90 view).
        var shot = env.DirectShots.FirstOrDefault(s => s.ShotType == 3);
        if (shot is not null)
        {
            Assert.NotNull(shot.Target);
            var target = shot.Target!;
            Assert.Equal(scene.Actor.Id, target.Id);
            Assert.Equal(1, target.Type18);              // the player record's team byte (CONFT: 1)
        }
    }
}
