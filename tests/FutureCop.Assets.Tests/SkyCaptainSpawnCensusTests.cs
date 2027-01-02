using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Sky-captain return report, Open item 2: the five Precinct Assault maps carry two to four type-0x25 (Sky Captain)
/// records each, and the brief that opened this item read that census as "retail builds several
/// Captains at load". The C and the shipped load scripts say the opposite: the records are the round
/// ladder of the same single Captain, and exactly one of them is ever built.
/// </summary>
/// <remarks>
/// <para>
/// Every Cact request runs its two inlined load scripts before its asset exists
/// (gCreateModuleAssetFromHeader.c:74-83): the first at header +0x38, and when its low byte is 0 the
/// header jumps to <c>done</c> without allocating the asset, so gLoadQueuedAssets (gLoadQueuedAssets.c:186-194)
/// never hands that record to gLoadActorChunk (func_8004D6D4) and no entity is created. One surviving
/// request becomes exactly one entity: gLoadActorChunk.c:150-157 resolves the handler and calls
/// gSpawnQueuedEntityAndGetId, and gSpawnQueuedEntity.c:54-59 allocates one block, assigns one id,
/// runs message 2 and links that one entity into D_8009FA40.
/// </para>
/// <para>
/// The first script of every shipped type-0x25 record is a two-term comparison on the session bank:
/// <c>GameSession[3] == 1</c> (1P mode, RpnsVmState.SessionPlayerCount) and a band on
/// <c>GameSession[19]</c>, i.e. <c>D_8009FA94 + 0x4C</c> - the Precinct Assault round word that
/// gGameMain.c:207 clears at boot and gDrawPlayerResultsScreen.c:114-116 increments after every
/// finished 1P round. The bands partition 0..9, so one record per map matches at any round and none
/// matches in 2P.
/// </para>
/// </remarks>
public sealed class SkyCaptainSpawnCensusTests
{
    /// <summary>
    /// Session index of <c>D_8009FA94 + 0x4C</c>, the PA round/strategy level word
    /// (gGameMain.c:207, gInitStrategicDrone.c:134-139).
    /// </summary>
    private const int SessionRound = 0x4C / 4;

    private const int Type25 = 0x25;

    /// <summary>The shipped type-0x25 ladder of every PA archive: round band -> record id.</summary>
    private static readonly (string Map, int[] Rounds, int[] Ids)[] Ladders =
    {
        // CONFT/HK/OVMP/SLIM: <3, 3..5, 6..8, >8 (287/295/296/297 and siblings).
        ("CONFT.MIS", new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 287, 295, 296, 297 }),
        ("HK.MIS", new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 64, 31, 46, 66 }),
        // JOKE: <9 and ==9.
        ("JOKE.MIS", new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 164, 292 }),
        ("OVMP.MIS", new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 98, 116, 117, 120 }),
        ("SLIM.MIS", new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, new[] { 164, 347, 348, 349 }),
    };

    /// <summary>Expected record id per round, expanded from <see cref="Ladders"/>.</summary>
    private static int ExpectedId(string map, int round)
    {
        var (_, _, ids) = Array.Find(Ladders, l => l.Map == map);
        return map switch
        {
            "JOKE.MIS" => round < 9 ? 164 : 292,
            _ => round switch { < 3 => ids[0], < 6 => ids[1], < 9 => ids[2], _ => ids[3] },
        };
    }

    private static string MissionPath(string map) =>
        System.IO.Path.Combine(LevelTerrainTests.FindDisc()!, "PA", map);

    /// <summary>
    /// The type-0x25 records whose Cact request survived the two inlined load scripts of
    /// gCreateModuleAssetFromHeader.c:74-83, in archive order. The walk is the production one
    /// (PurchasePadSystem.LoadFromMission, the same call LevelScene.EnableObjectives makes) and the
    /// <c>loadActor</c> hook records the offsets gLoadActorChunk.c:158-164 builds.
    /// </summary>
    private static List<EntityRecord> Walk(byte[] bytes, IReadOnlyList<EntityRecord> captains,
        int players, int round)
    {
        var rng = new RetailRandom(0x457);
        var vm = new RpnsVmState();
        vm.InitRetailRandomState(rng);
        vm.GameSession[RpnsVmState.SessionPlayerCount] = players;
        vm.GameSession[SessionRound] = round;

        var fired = new List<int>();
        Assert.NotNull(PurchasePadSystem.LoadFromMission(bytes, vmState: vm, random: rng,
            loadActor: fired.Add));
        return captains.Where(c => fired.Contains(c.HeaderOffset)).ToList();
    }

    /// <summary>
    /// The shipped census and the round ladder, through the production load walk: at every round of
    /// 0..9 exactly one type-0x25 request survives its first load script, and over the ten rounds the
    /// surviving records are exactly the map's own ladder - so the extra records are alternate
    /// placements of one Captain, never peers of it.
    /// </summary>
    [RetailFact]
    public void OnlyOneCaptainRecordPerRoundSurvivesItsLoadScriptOnEveryPaMap()
    {
        foreach (var (map, rounds, ids) in Ladders)
        {
            byte[] bytes = File.ReadAllBytes(MissionPath(map));
            var captains = MissionEntities.Parse(bytes).Where(r => r.Type == Type25).ToArray();

            // The census of the archive: every type-0x25 record is a Cact request (none is a Csac
            // template, gRegisterUnitSpawner.c) and its id set is the shipped ladder.
            Assert.Equal(ids.Length, captains.Length);
            Assert.All(captains, c => Assert.Equal(EntityContainer.Cact, c.Container));
            Assert.Equal(ids.OrderBy(i => i), captains.Select(c => c.Id).OrderBy(i => i));

            var seen = new List<int>();
            foreach (int round in rounds)
            {
                var built = Walk(bytes, captains, players: 1, round);
                Assert.Single(built);
                Assert.Equal(ExpectedId(map, round), built[0].Id);
                seen.Add(built[0].Id);
            }
            // Every ladder record is reachable by some round and no request is built twice.
            Assert.Equal(ids.OrderBy(i => i), seen.Distinct().OrderBy(i => i));
        }
    }

    /// <summary>
    /// <c>GameSession[3] == 1</c> is the first term of every shipped type-0x25 load script: in the 2P
    /// mode no Captain record survives, so a 2P Precinct Assault match has no Sky Captain at all.
    /// </summary>
    [RetailFact]
    public void TwoPlayerModeBuildsNoCaptainRecord()
    {
        foreach (var (map, rounds, _) in Ladders)
        {
            byte[] bytes = File.ReadAllBytes(MissionPath(map));
            var captains = MissionEntities.Parse(bytes).Where(r => r.Type == Type25).ToArray();
            foreach (int round in rounds)
                Assert.Empty(Walk(bytes, captains, players: 2, round));
        }
    }

    /// <summary>
    /// The scene spawns one Captain per map, and it is the record the walk built - not merely the first
    /// type-0x25 record of the archive. A fresh boot leaves <c>D_8009FA94 + 0x4C</c> at 0
    /// (gGameMain.c:207), which is the first band of every map's ladder.
    /// </summary>
    [RetailFact]
    public void TheSceneBuildsTheRoundZeroRecordOfEveryPaMap()
    {
        foreach (var (map, _, ids) in Ladders)
        {
            string path = MissionPath(map);
            byte[] bytes = File.ReadAllBytes(path);
            var captains = MissionEntities.Parse(bytes).Where(r => r.Type == Type25).ToArray();
            var built = Walk(bytes, captains, players: 1, round: 0);
            Assert.Single(built);

            var scene = new LevelScene(path) { EnableCsacSpawner = true };
            scene.EnableObjectives();
            var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);

            Assert.NotNull(sky.Drone);
            Assert.Equal(built[0].Id, sky.Record!.Id);
            Assert.Equal(built[0].HeaderOffset, sky.Record!.HeaderOffset);
            // Round 0 is the first band of every ladder, which for all five maps is also the first
            // type-0x25 request of the archive (the file order PrepareFromRecords selects).
            Assert.Equal(ExpectedId(map, 0), sky.Record!.Id);
            Assert.Equal(ids[0], sky.Record!.Id);
        }
    }
}
