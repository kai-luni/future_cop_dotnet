using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 159: the Sky Captain's tank and helicopter counts (<c>gGameSession[29]/[30]</c>,
/// <c>D_8009FA94+0x74/+0x78</c>) are the same words his native strategy writes
/// (<c>gInitStrategicDrone.c:223-232</c>, <c>gUpdateDroneStrategy</c> <c>f74/f78 += n</c>), because
/// <c>D_8009FA94</c> is both the session bank and the strategy glob in retail. The PA retire scripts of
/// the team-2 type-5/type-9 spawners only decrement them (<c>#25 op21 #31 op21 #29 op25</c>), so the
/// port must carry the native writes into the session bank or the HUD counter goes negative.
/// </summary>
public sealed class SkyCaptainUnitCountTests
{
    private static LevelScene LoadConft()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var records = MissionEntities.Parse(File.ReadAllBytes(path));
        var start = records.First(r => r.Container == EntityContainer.Cact && r.Id == 109);
        scene.AttachWalker(new MechBody { X = start.X, Y = start.Y, Z = start.Z, Form = 0 });
        return scene;
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

    [RetailFact]
    public void SessionCounts_CarryTheNativeStock_AndDropWhenATeam2TankDies()
    {
        var scene = LoadConft();
        var session = scene.PurchasePads!.VmState.GameSession;
        var economy = scene.SkyCaptain!.Economy;

        Frame(scene);
        // gInitStrategicDrone.c:216-227 with the default strategy level 4: f74 = min(10, 9 + rng - 4) > 0.
        Assert.True(economy.F74 > 0, $"init stock {economy.F74}");
        Assert.Equal(economy.F74, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(economy.F78, session[RpnsVmState.SessionHelisP2]);

        // Run until the Csac spawner has put a team-2 tank on the map; the counts stay one word.
        SpawnedCsacUnit? tank = null;
        for (int f = 0; f < 2000 && tank is null; f++)
        {
            Frame(scene);
            Assert.Equal(economy.F74, session[RpnsVmState.SessionTanksP2]);
            Assert.Equal(economy.F78, session[RpnsVmState.SessionHelisP2]);
            tank = scene.Entities!.Units.OfType<SpawnedCsacUnit>()
                .FirstOrDefault(u => u.Team == 2 && u.EntityType == 5);
        }
        Assert.NotNull(tank);

        // Kill it through the production damage path (message 14 -> deferred message 4 -> retire
        // sweep -> retire script #29 op25) and wait for the sweep.
        int before = session[RpnsVmState.SessionTanksP2];
        int beforeTotal = session[31];
        tank!.HandleMessage(14, scene.Entities!, new DirectHit(0, short.MaxValue, 0, null));
        for (int f = 0; f < 60 && scene.Entities!.Units.Contains(tank); f++) Frame(scene);
        Assert.DoesNotContain(tank, scene.Entities!.Units);

        // The retire script ran exactly once (its +0x7C total moved by one) and took one tank off the
        // shared word, which the strategy glob sees as well.
        Assert.Equal(beforeTotal + 1, session[31]);
        Assert.Equal(before - 1, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(economy.F74, session[RpnsVmState.SessionTanksP2]);
        Assert.True(session[RpnsVmState.SessionTanksP2] >= 0);
    }
}
