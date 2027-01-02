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
        // Round word 4 (the fifth round of the 1P loop): a fresh session's word 0 seeds no Captain
        // stock (gInitStrategicDrone.c:228-233), so the stock these tests follow comes from a round
        // where :216-227 seeds it (todo 312).
        var scene = new LevelScene(path) { EnableCsacSpawner = true, SessionRoundWord = 4 };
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
        // gInitStrategicDrone.c:216-227 at round word 4: f74 = min(10, 9 + (rng & 3) - 4) > 0.
        Assert.True(economy.F74 > 0, $"init stock {economy.F74}");
        Assert.Equal(economy.F74, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(economy.F78, session[RpnsVmState.SessionHelisP2]);

        // Run until the Csac spawner has put a team-2 tank on the map; the counts stay one word.
        // Team 2 credits: +0x68 is the second score word (8002D1A0.c:204-207, LevelSceneSkyCaptain
        // SyncFromEconomy); in a match they come from kills and outposts. In this scene the drone stays
        // in mode 2 far from the player, so the build order buys aircraft (f78 += n); tank purchases
        // into word 29 are covered by DroneStrategyTests.Mode2_Purchases_RaiseTheBoundSessionWords.
        scene.Objectives!.Score.Score[1] = 20;

        // Mode 2 only buys aircraft while f78 < (s4C >> 2) + 4 = 5 (gUpdateDroneStrategy, DroneStrategy
        // RunMode2Economy). Since todo 246 the Captain's spawn draws come from the level's one primary
        // stream, and gInitStrategicDrone.c:217-226 then stocks f74 = f78 = 5, so the first team-2 flyer
        // is destroyed through the production damage path; its retire script takes word 30 to 4.
        bool flyerDestroyed = false;

        // Any build-order purchase (gUpdateDroneStrategy: +0xB0/C[i][0] with f74 += n for tanks,
        // +0xB4/C[i][1] with f78 += n for aircraft) must raise session word 29/30 by the same n.
        SpawnedCsacUnit? tank = null;
        int aircraftPurchases = 0;
        for (int f = 0; f < 2000 && (tank is null || aircraftPurchases == 0); f++)
        {
            if (!flyerDestroyed && scene.Entities!.Units.OfType<SpawnedCsacUnit>()
                    .FirstOrDefault(u => u.Team == 2 && u.EntityType == 9) is { } flyer)
            {
                flyer.HandleMessage(14, scene.Entities, new DirectHit(0, short.MaxValue, 0, null));
                flyerDestroyed = true;
            }
            int tanks = Bought(economy, 0), aircraft = Bought(economy, 1);
            int w29 = session[RpnsVmState.SessionTanksP2], w30 = session[RpnsVmState.SessionHelisP2];
            Frame(scene);
            Assert.Equal(economy.F74, session[RpnsVmState.SessionTanksP2]);
            Assert.Equal(economy.F78, session[RpnsVmState.SessionHelisP2]);
            int nTanks = Bought(economy, 0) - tanks, nAircraft = Bought(economy, 1) - aircraft;
            if (nTanks > 0 || nAircraft > 0)
            {
                if (nAircraft > 0) aircraftPurchases++;
                Assert.Equal(w29 + nTanks, session[RpnsVmState.SessionTanksP2]);
                Assert.Equal(w30 + nAircraft, session[RpnsVmState.SessionHelisP2]);
            }
            tank ??= scene.Entities!.Units.OfType<SpawnedCsacUnit>()
                .FirstOrDefault(u => u.Team == 2 && u.EntityType == 5);
        }
        Assert.True(flyerDestroyed, "no team-2 flyer was on the map");
        Assert.True(aircraftPurchases > 0, "the build order bought no aircraft");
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

    /// <summary>
    /// Units the build order bought so far: column 0 tanks (<c>+0xB0</c> plus every <c>C[i][0]</c>),
    /// column 1 aircraft (<c>+0xB4</c> plus every <c>C[i][1]</c>).
    /// </summary>
    private static int Bought(DroneStrategy.Glob economy, int column)
    {
        int sum = column == 0 ? economy.FB0 : economy.FB4;
        foreach (var row in economy.C) sum += row[column];
        return sum;
    }
}
