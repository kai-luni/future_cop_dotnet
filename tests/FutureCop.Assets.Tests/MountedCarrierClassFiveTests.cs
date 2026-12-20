using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class MountedCarrierClassFiveTests
{
    private static IReadOnlyList<GroundObjectEntry> Entries(MapObjectRegistry registry) =>
        (IReadOnlyList<GroundObjectEntry>)typeof(MapObjectRegistry)
            .GetField("_groundObjects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!;

    [RetailFact]
    public void M1A1_CactCarriersRunClassFiveRailSetup()
    {
        string path = RetailMissions.Find("CW/M1A1.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path));
        var entries = Entries(scene.ObjectRegistry);
        foreach (int id in new[] { 144, 145, 147 })
        {
            var record = Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Type == 20 && r.Id == id);
            Assert.NotEqual(0, record.U16(0x34) & 0x4000);
            var entity = Assert.Single(scene.Entities!.Units.OfType<CactClassFiveEntity>(), e => e.RecordId == id);
            Assert.Equal(20, entity.DispatchType);
            Assert.NotNull(entity.RailMover);
            Assert.Equal(0x4000u, entity.RailMover!.Flags & 0x4000u);
            Assert.Single(entries, e => ReferenceEquals(e.Surface, entity) && e.Id == 0);
            var child = Assert.IsType<MountedCarrierChildEntity>(entity.Children[0]);
            Assert.Equal(0x15, child.DispatchType);
            Assert.Equal(entity.RuntimeId + 1, child.RuntimeId);
            Assert.Equal(0x10u, child.Flags & 0x10u);
            Assert.Null(entity.ArmyHandler);
            Assert.Equal((record.U8(0x4C) & 6) == 2 ? 2 : 0, child.Part.Part);
            Assert.Equal((byte)record.U8(0x4D), child.SlotIndex);
            // These real records have slot 0, so gGetSpawnDescColumn.c:56-57
            // makes the occupancy call a no-op; no entry should be invented.
            Assert.Equal(0, child.SlotIndex);
            Assert.DoesNotContain(scene.ObjectRegistry.DeferredSpawnRequests,
                request => request.Owner?.DeferSpawnWord == child.RuntimeId);
            var units = scene.Entities.Units.ToList();
            Assert.Same(child, units[units.IndexOf(entity) - 1]);
        }
        var plain = scene.Entities!.Units.OfType<CactClassFiveEntity>().Where(e =>
            e.DispatchType == 20 && (e.Record.U16(0x34) & 0x4000) == 0).ToArray();
        Assert.NotEmpty(plain);
        foreach (var entity in plain)
            Assert.DoesNotContain(entries, e => ReferenceEquals(e.Surface, entity));
    }

    [RetailFact]
    public void M2C_AllClassFiveRecordsReachRailSetup()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path)).Where(r => r.Container == EntityContainer.Cact &&
            CactClassFiveEntity.EntityTypes.Contains(r.Type)).ToArray();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToArray();
        Assert.Equal(33, records.Length);
        Assert.Equal(records.Select(r => r.Id), loaded.OrderBy(e => e.RuntimeId).Select(e => e.RecordId));
        foreach (var record in records)
        {
            var entity = Assert.Single(loaded, e => e.RecordId == record.Id);
            Assert.Equal(record.Type, entity.DispatchType);
            Assert.NotNull(entity.Model);
            Assert.True(entity.RailMover!.IsInitialized);
            Assert.Equal((entity.RailMover.X, entity.RailMover.Y, entity.RailMover.Z), (entity.X, entity.Y, entity.Z));
            Assert.Equal(0x10000, entity.Basis[4]);
            Assert.Equal(0, entity.SubState15A);
            if (record.Type == MountedTurretCarrier.EntityType)
            {
                Assert.NotNull(entity.MountedChild);
                Assert.Null(entity.ArmyHandler);
            }
        }
    }

    [RetailFact]
    public void M2C_ChildForwardsDamageAndLifecycleToCarrier()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var parent = Assert.Single(scene.Entities!.Units.OfType<CactClassFiveEntity>(), e => e.RecordId == 139);
        var child = Assert.IsType<MountedCarrierChildEntity>(parent.MountedChild);
        Assert.Equal(0, child.Part.TurretFlags & 1);
        Assert.Equal(0, child.HandleMessage(10, scene.Entities, parent));
        Assert.Equal(1, child.HandleMessage(10, scene.Entities, child));
        short initial = parent.Health;
        Assert.Equal(0, child.HandleMessage(14, scene.Entities, new DirectHit(0, 1, 0, null)));
        Assert.Equal(initial - 1, parent.Health);
        Assert.Equal(parent.Health, child.Health);
        Assert.Equal(parent.Flags & LiveEntity.DamagedFlag, child.Flags & LiveEntity.DamagedFlag);
        child.HandleMessage(5, scene.Entities, null);
        Assert.Null(parent.MountedChild);
        Assert.Equal(-1, parent.Health);
    }

    [RetailFact]
    public void OV_Csac455RegisteredThroughLiveMissionSpawner()
    {
        string path = RetailMissions.Find("CW/OV.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var slot = Assert.Single(scene.CsacSpawner!.Slots, s => s.Record.Id == 455 && s.Record.Type == 28);
        Assert.Equal(0x4000, slot.Record.U16(0x34) & 0x4000);
        var unit = Assert.IsType<SpawnedCsacUnit>(scene.CsacSpawner.TrySpawn(slot, 0));
        Assert.Equal(0x4000u, unit.RailMover!.Flags & 0x4000u);
        Assert.Single(Entries(scene.ObjectRegistry), e => ReferenceEquals(e.Surface, unit) && e.Id == 0);
    }
}
