using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsPathNodeBlockedTests
{
    // The scene's CONFT archive pre-scan places Cnet id 1 first and id 2 second;
    // Csac 75 starts at node 0 of id 1, whose only neighbor is node 1. Bytecode and
    // selection use the scene's VM state and the spawned unit's real rail initialization.
    // Retail streams and publishes separately; load-script timing is still unmodeled.
    [RetailFact]
    public void SceneScriptChangesTheNodeReadBySpawnedRailMover()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var network = spawner.PathNetworks[1];
        var other = spawner.PathNetworks[2];
        var slot = Assert.Single(spawner.Slots, s => s.Record.Id == 75);
        Assert.Equal(5, slot.Record.Type);
        Assert.Equal(0, network.FindCell(slot.Record.X, slot.Record.Z));
        Assert.Equal(1, network.Nodes[0].Neighbor0);
        Assert.Equal(0xFC, network.Nodes[1].NodeFlags);
        byte untouched = other.Nodes[1].NodeFlags;

        int Run(int table, int mode, int entry) => RpnsScriptVm.Execute(Script(table, mode, entry), scene.PurchasePads!.VmState);
        var initial = Assert.IsType<RailPathMover>(spawner.TrySpawn(slot, 1)!.RailMover);
        Assert.Same(network, initial.Network);
        Assert.Equal(1, initial.CurIndex);
        Assert.Equal(1, RpnsScriptVm.Execute(new byte[] { 0x81, 0x81, 0x81, 0x3B, 0x00 }, scene.PurchasePads!.VmState));
        Assert.Equal((byte)(untouched | 2), other.Nodes[1].NodeFlags);
        Assert.Equal(1, Run(1, 0, 1));
        Assert.Equal((byte)(untouched & ~2), other.Nodes[1].NodeFlags);
        Assert.Equal(1, Run(0, 1, 1));
        Assert.Equal(0xFE, network.Nodes[1].NodeFlags);
        Assert.Equal(untouched, other.Nodes[1].NodeFlags);
        var blocked = Assert.IsType<RailPathMover>(spawner.TrySpawn(slot, 1)!.RailMover);
        Assert.Same(network, blocked.Network);
        Assert.True(blocked.CurIndex < 0);

        // Node 1 is the only initial candidate; a second spawn after clearing must select it.
        Assert.Equal(1, Run(0, 0, 1));
        Assert.Equal(0xFC, network.Nodes[1].NodeFlags);
        var open = Assert.IsType<RailPathMover>(spawner.TrySpawn(slot, 1)!.RailMover);
        Assert.Same(network, open.Network);
        Assert.Equal(1, open.CurIndex);
    }

    // Transfer the @leaf 8004F0F0 cases through the live scene VM and its loader, with
    // an extra fresh resource id 42 published at slot 2 (not resource id == slot).
    [RetailFact]
    public void SceneVmTransfersLeafToggleBoundsAndNoPush()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.Equal(1, spawner.LoadPathNetworks(Packet(42)));
        var nodes = spawner.PathNetworks[42].Nodes;
        Assert.Equal(0, spawner.LoadPathNetworks(Packet(42),
            (_, _, _) => throw new InvalidOperationException("A registered resource is not reprocessed")));
        Assert.Same(nodes, spawner.PathNetworks[42].Nodes);
        int heightQueries = 0;
        Assert.Equal(2, spawner.LoadPathNetworks(Packet(43).Concat(Packet(43)).Concat(Packet(44)).ToArray(),
            (_, _, _) => { heightQueries++; return 0; }));
        Assert.Equal(6, heightQueries);
        var extra = spawner.PathNetworks[44].Nodes;
        Assert.Equal(1, RpnsScriptVm.Execute(Script(4, 1, 0), scene.PurchasePads!.VmState));
        Assert.Equal(0xA7, extra[0].NodeFlags);
        Assert.Equal(0xA5, spawner.PathNetworks[43].Nodes[0].NodeFlags);
        Assert.Equal(1, RpnsScriptVm.Execute(Script(5, 1, 0), scene.PurchasePads!.VmState));
        Assert.Equal(0xA5, spawner.PathNetworks[43].Nodes[0].NodeFlags);
        Assert.Equal(0xA7, extra[0].NodeFlags);
        Assert.Equal(new byte[] { 0xA5, 0xA5, 0xA5 }, nodes.Select(n => n.NodeFlags));
        int Run(int table, int mode, int entry) => RpnsScriptVm.Execute(Script(table, mode, entry), scene.PurchasePads!.VmState);
        Assert.Equal(1, Run(2, 1, 1));
        Assert.Equal(new byte[] { 0xA5, 0xA7, 0xA5 }, nodes.Select(n => n.NodeFlags));
        Assert.Equal(1, Run(2, 2, 1));
        Assert.Equal(0xA7, nodes[1].NodeFlags);
        Assert.Equal(1, Run(2, 0x100, 1));
        Assert.Equal(0xA7, nodes[1].NodeFlags);
        Assert.Equal(1, Run(2, -1, 1));
        Assert.Equal(0xA7, nodes[1].NodeFlags);
        Assert.Equal(1, Run(5, 1, 0));
        Assert.Equal(1, Run(42, 1, 1)); // resource id is not the load slot
        Assert.Equal(1, Run(-1, 1, 0));
        Assert.Equal(0xA5, spawner.PathNetworks[43].Nodes[0].NodeFlags);
        Assert.Equal(0xA7, extra[0].NodeFlags);
        Assert.Equal(new byte[] { 0xA5, 0xA7, 0xA5 }, nodes.Select(n => n.NodeFlags));
        Assert.Equal(1, Run(2, 0, 1));
        Assert.Equal(new byte[] { 0xA5, 0xA5, 0xA5 }, nodes.Select(n => n.NodeFlags));
    }

    private static byte[] Script(int table, int mode, int entry)
    {
        var bytes = new List<byte>();
        foreach (int value in new[] { table, mode, entry })
        {
            if (value is >= 0 and <= 127) bytes.Add((byte)(0x80 | value));
            else if (value == -1) { bytes.Add(1); bytes.Add(0); }
            else { bytes.Add(3); bytes.Add((byte)(value >> 8)); bytes.Add((byte)value); }
        }
        bytes.Add(59);
        bytes.Add(0);
        return bytes.ToArray();
    }

    private static byte[] Packet(int id)
    {
        var payload = new byte[0x14 + 3 * 12];
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x0E), 3);
        for (int i = 0; i < 3; i++) payload[0x10 + i * 12] = 0xA5;
        const int header = 0x30, dataHeader = 0x14;
        var packet = new byte[header + dataHeader + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(packet, ChunkReader.TagValue("SHOC"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), header);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x10), ChunkReader.TagValue("SHDR"));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x18), ChunkReader.TagValue("Cnet"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0x1C), id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0x20), payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(header), ChunkReader.TagValue("SHOC"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(header + 4), dataHeader + payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(header + 0x10), ChunkReader.TagValue("SDAT"));
        payload.CopyTo(packet.AsSpan(header + dataHeader));
        return packet;
    }
}
