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
    // The publication order against inline load-script timing is settled by the two
    // shipped-record tests at the end of this file.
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

    // Todo 266, load/queue timing criterion. gCreateModuleAssetFromHeader.c:77-83 runs a chunk's two
    // inline load scripts while gParseStreamedModuleChunks.c:110-120 parses the module buffer, i.e.
    // before gLoadQueuedAssets.c:103-149 drains the request list and :191-215 dispatches the Cnet
    // tag; gLoadPathNodePositions.c:97-99 is the only publisher of D_800A2210 and the slot counter
    // D_8009F7B8. Only gSetPathNodeBlocked.c:40-41,50-57 reads that table or counter,
    // and gInterpretEntityScript.c:392-394 is its only caller, so the requeue/publication order can
    // only ever be observed through opcode 59. Census of every inline load script of every shipped
    // mission (15 archives, 9938 SHOC/SHDR chunk headers): opcode 59 occurs five times, all in
    // CW/M4A1 Csac headers, all far after that mission's last Cnet chunk (0xd26fc) and all naming
    // load slot 1 of the eleven networks the mission publishes.
    [RetailFact]
    public void ShippedInlineLoadScriptsOnlyAddressAlreadyPublishedSlots()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var missions = Directory.GetFiles(Path.Combine(disc, "PA"), "*.MIS")
            .Concat(Directory.GetFiles(Path.Combine(disc, "CW"), "*.MIS"))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(15, missions.Length);
        var sites = new List<(string Mission, int Offset, string Tag)>();
        var lastCnet = new Dictionary<string, int>();
        foreach (string mission in missions)
        {
            byte[] bytes = File.ReadAllBytes(mission);
            string name = Path.GetRelativePath(disc, mission).Replace('\\', '/');
            int last = -1;
            for (int off = 0; off + 0x38 <= bytes.Length; off += 4)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(off)) != TagShoc ||
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(off + 0x10)) != TagShdr)
                {
                    continue;
                }
                int headerLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(off + 4));
                if (headerLen < 0x30 || headerLen > 0x1000 || off + headerLen > bytes.Length) continue;
                string tag = TagName(bytes, off + 0x18);
                if (tag == "Cnet") last = off;
                // gCreateModuleAssetFromHeader.c:77-83 decodes both scripts of the header: the first
                // at +0x38 and the second at +0x38 + (+0x30 length). A single NUL byte is empty.
                var region = bytes.AsSpan(off + 0x38, headerLen - 0x38);
                int second = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(off + 0x30));
                if (Op59Offsets(region, second).Count > 0) sites.Add((name, off, tag));
            }
            lastCnet[name] = last;
        }

        // The census itself: no other shipped inline load script can observe the published table,
        // because opcode 59 is the only reader (gSetPathNodeBlocked.c:40-41) and no other archive
        // carries it in a chunk header.
        Assert.Equal(5, sites.Count);
        Assert.All(sites, s => Assert.Equal("CW/M4A1.MIS", s.Mission));
        Assert.All(sites, s => Assert.Equal("Csac", s.Tag));
        // Each site runs after every Cnet chunk of its own archive, so the slot it names was
        // published by an earlier drain (gLoadQueuedAssets.c:116-120,191-215) and the port's
        // archive-order pre-scan resolves the same table and slot.
        Assert.All(sites, s => Assert.True(s.Offset > lastCnet[s.Mission],
            $"{s.Mission}:{s.Offset:x} must follow the last Cnet chunk {lastCnet[s.Mission]:x}"));
    }

    // The five CW/M4A1 header scripts above are the only shipped opcode 59 sites, so driving their
    // real bytes through the production interpreter is the whole shipped load-script surface. They
    // are run with the operands gCreateModuleAssetFromHeader.c:79,83 passes (arg1 0, arg2 -1, no
    // entity) and land on load slot 1 of the eleven networks the scene publishes.
    [MissionFact("CW/M4A1.MIS")]
    public void ShippedM4a1LoadScriptsBlockTheAlreadyPublishedSlot()
    {
        string path = RetailMissions.Find("CW/M4A1.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.Equal(11, spawner.PathNetworks.Count);
        var slot0 = spawner.PathNetworks[1];
        var slot1 = spawner.PathNetworks[2];
        Assert.Equal(21, slot0.Nodes.Length);
        Assert.Equal(219, slot1.Nodes.Length);

        byte[] bytes = File.ReadAllBytes(path);
        int[] headers = { 0x1DD148, 0x1E13CC, 0x1E15B0, 0x1E1790, 0x1E1970 };
        int[] entries = { 140, 196, 108, 69, 201 };
        byte untouchedSlot0 = slot0.Nodes[0].NodeFlags;
        for (int i = 0; i < headers.Length; i++)
        {
            int headerLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(headers[i] + 4));
            var region = bytes.AsSpan(headers[i] + 0x38, headerLen - 0x38);
            int second = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(headers[i] + 0x30));
            Assert.Equal(0, (int)region[0]); // the first script is the empty single NUL byte
            var script = region[second..];
            // Opcode 59 sets bit 1 (gSetPathNodeBlocked.c:54-57: flags | 2) on slot 1's entry; the
            // script's own stack leaves the op-24 index 23 as the returned word.
            Assert.Equal(23, RpnsScriptVm.Execute(script, scene.PurchasePads!.VmState, arg1: 0, arg2: -1));
            Assert.Equal(0xFE, slot1.Nodes[entries[i]].NodeFlags);
            Assert.Equal(untouchedSlot0, slot0.Nodes[0].NodeFlags);
        }
    }

    private static readonly uint TagShoc = ChunkReader.TagValue("SHOC");
    private static readonly uint TagShdr = ChunkReader.TagValue("SHDR");

    /// <summary>Four-character archive tag at <paramref name="offset"/>, stored byte-reversed.</summary>
    private static string TagName(byte[] bytes, int offset)
    {
        var chars = new char[4];
        for (int i = 0; i < chars.Length; i++) chars[i] = (char)bytes[offset + 3 - i];
        return new string(chars);
    }

    /// <summary>
    /// Offsets of every executable opcode 59 in one chunk header script region, following the fetch
    /// widths of <c>gInterpretEntityScript</c> (<c>80069D68.c:178-194,320-327</c>): a byte with bit
    /// 0x80 set is an inline operand, ops 1/2/3/4 consume 1/1/2/4 operand bytes, and the op 8 / op 20
    /// jump pair carries one relative offset byte.
    /// </summary>
    private static List<int> Op59Offsets(ReadOnlySpan<byte> region, int second)
    {
        var found = new List<int>();
        foreach (int start in new[] { 0, second })
        {
            if ((uint)start < (uint)region.Length)
                DecodeFrom(region, start, found);
        }
        return found;
    }

    private static void DecodeFrom(ReadOnlySpan<byte> script, int start, List<int> found)
    {
        var work = new Stack<int>();
        var seen = new HashSet<int>();
        work.Push(start);
        while (work.Count > 0)
        {
            int pc = work.Pop();
            while ((uint)pc < (uint)script.Length && script[pc] != 0 && seen.Add(pc))
            {
                int op = script[pc++];
                if ((op & 0x80) != 0) continue;
                bool stop = false;
                switch (op)
                {
                    case 1:
                    case 2:
                        pc += 1;
                        break;
                    case 3:
                        pc += 2;
                        break;
                    case 4:
                        pc += 4;
                        break;
                    case 59:
                        found.Add(pc - 1);
                        break;
                    case 8:
                        if (pc < script.Length && (uint)(pc + script[pc]) < (uint)script.Length)
                            work.Push(pc + script[pc]);
                        stop = true;
                        break;
                    case 20:
                        if (pc < script.Length && (uint)(pc + script[pc]) < (uint)script.Length)
                            work.Push(pc + script[pc]);
                        pc += 1;
                        break;
                }
                if (stop) break;
            }
        }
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
