using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229 residual: Team18/Group17 seeding of every base-delegating receiver. Retail
/// gInitEntityBase (8002A5F4.c:118,120) copies the spawn source's +0x1C/+0x1D bytes into obj
/// +0x18/+0x17 for every entity that runs the base create, so the message-12 selectors 7/8
/// answer the record's group/team from load; the port previously seeded them only for
/// CactType11Entity and the mounted children, leaving the other receivers answering 0. The 0x42/
/// 0x43 command arms write the live bytes afterwards (gDispatchQueuedEntityCommands.c:145-150,
/// PurchasePadSystem.cs), and the queries read the live bytes.
/// </summary>
public sealed class BaseEntityGroupTeamSeedingTests
{
    /// <summary>Message 12 of the base handler (<c>gEntityBaseHandler.c:101-102</c>).</summary>
    private const int FieldQueryMessage = 12;

    /// <summary>PA/CONFT.MIS, the mission of the actor-245 routing tests.</summary>
    private const string Conft = "PA/CONFT.MIS";

    /// <summary>
    /// A synthetic Csac record whose source block carries team 131 at +0x1C and group 250 at
    /// +0x1D - the bytes gInitEntityBase copies to obj+0x18/+0x17 (8002A5F4.c:118,120).
    /// </summary>
    private static EntityRecord Record(byte team, byte group, int type = 11)
    {
        var source = new byte[0x40];
        source[0x1C] = team;
        source[0x1D] = group;
        return new EntityRecord(
            Id: 77, Type: type, X: 0x1000, Y: 0x2000, Z: 0x3000, Flags: 0, Health: 100,
            Team: team, Container: EntityContainer.Csac, HeaderOffset: 0, ChunkOffset: 0,
            Source: source, Scripts: new[] { 0, 0, 0 }, Resources: Array.Empty<ResourceReference>());
    }

    /// <summary>
    /// An ordinary SpawnedCsacUnit answers selectors 7/8 with its record's group/team from
    /// construction (the residual's example receiver), and the 0x42/0x43 command arms move the
    /// answers because they write the same live bytes the query reads.
    /// </summary>
    [Fact]
    public void SpawnedCsacUnit_AnswersItsRecordGroupAndTeam_AndFollowsTheCommandArms()
    {
        var record = Record(team: 131, group: 250);
        var slot = new CsacSpawnerSlot(record, EntityHandlerKind.Type11, respawnDelay: 0,
            maxConcurrent: 1, flags: 0, remainingCount: 1, initialTimer: 0);
        var unit = new SpawnedCsacUnit(1, slot, spawnMode: 0);
        var world = new EntityWorld();
        world.Spawn(unit);

        Assert.Equal(250, unit.HandleMessage(FieldQueryMessage, world, 7)); // +0x17 from +0x1D
        Assert.Equal(131, unit.HandleMessage(FieldQueryMessage, world, 8)); // +0x18 from +0x1C
        Assert.Equal(131, unit.Team);                                       // the read-only view agrees

        // The 0x42/0x43 arms of gDispatchQueuedEntityCommands.c:145-150 write the live bytes.
        unit.Group17 = 73;
        unit.Team18 = 42;
        Assert.Equal(73, unit.HandleMessage(FieldQueryMessage, world, 7));
        Assert.Equal(42, unit.HandleMessage(FieldQueryMessage, world, 8));
    }

    /// <summary>
    /// The player unit's Team property is obj+0x18 itself, so assigning it (the scene seeds it
    /// from the actor record in RegisterPlayerEntity) writes the live byte the selector-8 query
    /// and the 0x43 command arm read.
    /// </summary>
    [Fact]
    public void PlayerUnit_TeamSetterWritesTheLiveByteTheQueryReads()
    {
        var unit = new PlayerUnit(12, 0, 0, 0, 100);
        var world = new EntityWorld();

        unit.Team = 131;
        Assert.Equal(131, unit.HandleMessage(FieldQueryMessage, world, 8));
        Assert.Equal(131, unit.Team);

        unit.Team = 5;
        Assert.Equal(5, unit.HandleMessage(FieldQueryMessage, world, 8));
    }

    /// <summary>
    /// The production load path on PA/CONFT.MIS: every base-delegating receiver the scene loads
    /// from a Cact record answers selectors 7/8 with that record's +0x1D/+0x1C bytes - the type-11
    /// actors (record 245 among them), the class-5 movers and the linked props and their type-11
    /// bases - and no load-time script has moved the live bytes away from the record.
    /// </summary>
    [MissionFact(Conft)]
    public void ConftLoad_SeededReceiversAnswerTheirRecordGroupAndTeam()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Entities!;

        var checked_ = new List<(int Id, string Kind)>();
        var mismatches = new List<string>();
        foreach (var entity in world.Units)
        {
            EntityRecord? record = entity switch
            {
                CactType11Entity type11 => type11.Record,
                CactClassFiveEntity classFive => classFive.Record,
                CactLinkedPropBase prop => prop.Record,
                LinkedPropBaseEntity linkedBase => linkedBase.Record,
                CsacLinkedBaseEntity csacBase => csacBase.Record,
                SpawnedCsacUnit unit => unit.SourceSlot.Record,
                _ => null,
            };
            if (record is null) continue;

            int group = entity.HandleMessage(FieldQueryMessage, world, 7);
            int team = entity.HandleMessage(FieldQueryMessage, world, 8);
            checked_.Add((entity.RecordId, entity.GetType().Name));
            if (group != record.U8(0x1D) || team != record.Team)
                mismatches.Add($"{entity.GetType().Name} {entity.RecordId}: " +
                    $"query ({group},{team}) != record ({record.U8(0x1D)},{record.Team})");
        }

        Assert.NotEmpty(checked_);
        Assert.Contains(checked_, c => c.Id == 245 && c.Kind == nameof(CactType11Entity));
        Assert.Empty(mismatches);
    }
}
