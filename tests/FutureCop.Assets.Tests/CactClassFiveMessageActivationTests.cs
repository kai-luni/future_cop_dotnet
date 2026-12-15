using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253: class-5 <c>jtbl_800113DC</c> message dispatch (<c>asm/us/main.s:1579-1595</c>,
/// <c>47370-47688</c>) and the message-4 activation arm (<c>gHandleType5Entity.c:205-248</c>,
/// <c>jtbl_800113DC[3] = 0x800383E0</c>).
/// <para>
/// Retail maps activation to message 4 (not message 7, which falls through to
/// <c>gEntityBaseHandler</c> at <c>jtbl_800113DC[6] = 0x80038718</c>), message 5 to
/// <c>gRemoveGroundKeyEntry</c>, message 12 to <c>+0x11E</c>, message 15 to <c>+0x12A</c>,
/// message 16 to <c>+0x159</c>, and messages 9/11/14 to the activated-piece guard
/// (<c>+0x16 == 5 &amp;&amp; +0x15A == 1</c>).
/// </para>
/// </summary>
public sealed class CactClassFiveMessageActivationTests
{
    private const string M3B = "CW/M3B.MIS";
    private const string OV = "CW/OV.MIS";

    [RetailFact]
    public void ShippedM3BType5Record189_ActivatesOnMessage4_NotMessage7_AndRetiresWhenClipEnds()
    {
        string path = RetailMissions.Find(M3B)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var world = scene.Entities!;
        var entity = world.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 189);

        Assert.Equal(5, entity.DispatchType);
        Assert.Equal(0x40, entity.Clip158);
        Assert.Equal(0x05, entity.Clip159);
        Assert.Equal(110, entity.SlotIndex);
        Assert.NotNull(entity.Animation);
        Assert.Equal(0, entity.SubState15A);

        // jtbl_800113DC[6] = 0x80038718 (asm/us/main.s:1586): message 7 falls through to base (0).
        int initialClip = entity.Animation!.Track.ClipIndex;
        Assert.Equal(0, entity.HandleMessage(7, world, null));
        Assert.Equal(0, entity.SubState15A);
        Assert.Equal(0u, entity.Flags & 1u);
        Assert.Equal(0u, entity.RailMover!.Flags & 0x40u);
        Assert.Equal(initialClip, entity.Animation.Track.ClipIndex);

        // Query arms of jtbl_800113DC: 12 (+0x11E when arg2==6), 15 (+0x12A), 16 (+0x159).
        Assert.Equal(entity.RailMover.TargetArg, entity.HandleMessage(12, world, 6));
        Assert.Equal(entity.RailMover.OldYaw, entity.HandleMessage(15, world, null));
        Assert.Equal(entity.Clip159, entity.HandleMessage(16, world, null));

        // Message 4 via production ProcessDeferredUpdates activates the piece (gHandleType5Entity.c:205-248)
        // and calls gSpawnEntitySlotTypes(110, entity, 0, mask, mode 0) -> column 97 (0x5E) via SpawnFactory.
        var spawnedSlots = new List<(byte Column, int Row, int OwnerRecordId)>();
        scene.ObjectRegistry.SpawnFactory = (owner, column, row, _, _, _) =>
        {
            spawnedSlots.Add((column, row, owner?.Id ?? -1));
            return 1;
        };
        entity.Health = -1;
        world.CullActive(entity.X, entity.Z);
        world.ProcessDeferredUpdates();

        Assert.Equal(1, entity.Health);
        Assert.Equal(1, entity.SubState15A);
        Assert.NotEqual(0u, entity.RailMover.Flags & 0x40u);
        Assert.NotEqual(0u, entity.Flags & 1u);
        Assert.Equal(entity.Clip158, entity.Animation.Track.ClipIndex);
        Assert.Contains(spawnedSlots, s => s.Column == 97 && s.Row == 0 && s.OwnerRecordId == 189);

        // Activated class-5 guard on messages 9, 11, 14 (jtbl_800113DC[8,10,13]): ignores hits.
        Assert.Equal(0, entity.HandleMessage(9, world, new AreaHit(0, null, 50)));
        Assert.Equal(0, entity.HandleMessage(11, world, null));
        Assert.Equal(0, entity.HandleMessage(14, world, new DirectHit(0, 50, 0, null)));
        Assert.Equal(1, entity.Health);

        // Second message 4 while SubState15A == 1 keeps Health == 1 without retiring (:246).
        entity.Health = -1;
        world.ProcessDeferredUpdates();
        Assert.Equal(1, entity.Health);
        Assert.NotEqual(0, entity.RuntimeId);

        // Advance frames until the activation clip reaches end event (events >> 1 == 3 -> SubState15A = 2).
        for (int i = 0; i < 120 && entity.SubState15A == 1; i++)
            entity.HandleMessage(6, world, RetailClock.TicksPerFrame);

        Assert.Equal(2, entity.SubState15A);
        Assert.Equal(-1, entity.Health);

        // Now SubState15A == 2 falls through message 4 to gEntityBaseHandler and retires the entity.
        world.ProcessDeferredUpdates();
        Assert.Equal(0, entity.RuntimeId);
        Assert.NotEqual(0u, entity.Flags & LiveEntity.RetiredFlag);
    }

    [RetailFact]
    public void ShippedOVType5Record208_ActivatesOnMessage4AndPlaysClip44()
    {
        string path = RetailMissions.Find(OV)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var world = scene.Entities!;
        var entity = world.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 208);

        Assert.Equal(0x44, entity.Clip158);
        Assert.Equal(110, entity.SlotIndex);
        entity.Health = -1;
        world.CullActive(entity.X, entity.Z);
        world.ProcessDeferredUpdates();

        Assert.Equal(1, entity.SubState15A);
        Assert.Equal(1, entity.Health);
        Assert.Equal(0x44, entity.Animation!.Track.ClipIndex);
    }
}
