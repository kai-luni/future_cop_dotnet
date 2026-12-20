using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ResupplyShippedPlacementTests
{
    // The 0x80000 payload bit is absent from all shipped pads and pickups; this test proves
    // placement and msg-2 initialization, not a shipped invulnerability payout.
    [RetailFact]
    public void ShippedCsacPadSpawnsFromTheRealFrameDrain()
    {
        string path = RetailMissions.Find("CW/M4A1.MIS")!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(); // retail boot difficulty 1, passed to the shared session VM
        var slot = Assert.Single(scene.CsacSpawner!.Slots.Where(s => s.Record.Id == 5));
        var record = slot.Record;
        Assert.Equal(ResupplyActorEntity.EntityType, record.Type);
        Assert.Equal(1, scene.PurchasePads!.VmState.GameSession[2]);
        Assert.Equal(0, slot.Flags & 1);
        Assert.DoesNotContain(scene.Entities!.Units.OfType<ResupplyActorEntity>(), p => p.RecordId == record.Id);
        int previousId = scene.Entities.IdCounter;
        for (int i = 0; i < 10000 && slot.TotalSpawned == 0; i++)
        {
            previousId = scene.Entities.IdCounter;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }
        Assert.Equal(1, slot.TotalSpawned);
        var pad = Assert.Single(scene.Entities.Units.OfType<ResupplyActorEntity>().Where(p => p.RecordId == record.Id));
        Assert.Equal(previousId + 1, pad.RuntimeId); // gSpawnTargetableEntityId increments the shared counter
        Assert.Equal(EntityContainer.Csac, pad.Record.Container);
        Assert.NotEqual(0u, pad.Flags & LiveEntity.SpawnedUnitFlag);
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(record.Source.AsSpan(0x2C)) | 0x1000000u, pad.Payload);
        Assert.Equal(0u, pad.Payload & 0x80000u);
        Assert.Equal(0, pad.State);
        Assert.Equal(0, pad.Countdown);
        Assert.Equal(unchecked((short)record.U16(0x2A)), pad.LimitC6);
        Assert.Equal(record.Model(), pad.Model.Id);
        Assert.NotNull(pad.SecondModel);
        LiveEntity.Retire(pad, scene.Entities);
        Assert.Equal(1, scene.Entities.SweepRetired());
        Assert.Equal(0, slot.TotalSpawned); // gRecordSpawnedUnitRetirement releases the Csac slot
    }

    [RetailFact]
    public void ShippedCsacGateUsesSelectedDifficultyBeforeSpawning()
    {
        string path = RetailMissions.Find("CW/M4A1.MIS")!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { PlayerOption = 0 });
        var slot = Assert.Single(scene.CsacSpawner!.Slots.Where(s => s.Record.Id == 5));
        Assert.Equal(0, scene.PurchasePads!.VmState.GameSession[2]);
        // Retail gate bytes 82 10 80 22 00: session[2] != 0 (gInterpretEntityScript).
        for (int i = 0; i < 1000; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, slot.TotalSpawned);
        Assert.Equal(1, slot.RemainingCount);
        Assert.DoesNotContain(scene.Entities!.Units.OfType<ResupplyActorEntity>(), p =>
            p.Record.Container == EntityContainer.Csac && p.RecordId == slot.Record.Id);
    }

    [RetailFact]
    public void Lax1CactPadsAreInitializedInArchiveIdOrder()
    {
        string path = RetailMissions.Find("CW/LAX1.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == ResupplyActorEntity.EntityType).ToArray();
        var pads = scene.Entities!.Units.OfType<ResupplyActorEntity>().ToArray();
        Assert.Equal(11, records.Length);
        Assert.Equal(records.Select(r => r.Id), pads.Select(p => p.RecordId));
        // gSpawnQueuedEntity.c:57-59 spends one id at each pad's archive position; the archive
        // family test separately counts all earlier actor and child IDs. The +3 against the
        // resupply-binding pin is the Cact type-28 record 102, which precedes every pad in the archive
        // walk: e707a67 ports the gInitType28Entity.c:60-75 child spawn, and its three present
        // aRSL entries 3/4/5 (Cobj 21/22/23, entry 6 null) now spend three kind-0x15 child ids.
        // The two type-20 carriers ahead of the pads (301, 55) already spent their child id when
        // the pin was written (todo 253 attempt 1 predates it), and the eight pinned pads are
        // consecutive archive records, so the shift is a uniform +3.
        Assert.Equal(new[] { 93, 94, 95, 96, 97, 98, 99, 100 }, pads.Take(8).Select(p => p.RuntimeId));
        Assert.Equal(new[] { 207, 66, 247, 16, 356, 103, 48, 124 }, pads.Take(8).Select(p => p.RecordId));
        foreach (var pad in pads)
        {
            var r = pad.Record;
            Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(r.Source.AsSpan(0x2C)) | 0x1000000u, pad.Payload);
            Assert.Equal(0u, pad.Payload & 0x80000u);
            Assert.Equal(0, pad.State);
            Assert.Equal(0, pad.Countdown);
            Assert.Equal(0, pad.Spin);
            Assert.Equal(unchecked((short)r.U16(0x2A)), pad.LimitC6);
            Assert.Equal((byte)r.U8(0x25), pad.MatchField);
            Assert.Equal(unchecked((short)r.U16(0x26)), pad.MatchValue);
            Assert.Equal(unchecked((short)r.U16(0x32)), pad.Delay);
            Assert.Equal(unchecked((short)r.U16(0x34)), pad.Amount);
            Assert.Equal(ResupplyActorEntity.InitialFlagMask, pad.Flags & ResupplyActorEntity.InitialFlagMask);
            Assert.Equal(r.Model(), pad.Model.Id);
            Assert.NotNull(pad.SecondModel);
        }
    }
}
