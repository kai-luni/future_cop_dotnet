using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regression tests for Cact type-0x5B section lookup at real chunk boundaries
/// (<c>func_8003BDA0</c> at <c>gLoadActorDef5B.c:39-44</c> and <c>func_80019C38</c> at
/// <c>gFindSectionPayload.c:40-60</c>).
/// </summary>
public sealed class CactSectionLookupTests
{
    private const uint TagShoc = 0x53484F43u;
    private const uint TagShdr = 0x53484452u;
    private const uint TagSdat = 0x53444154u;
    private const uint TagCact = 0x43616374u;
    private const uint TagTact = 0x74414354u;
    private const uint TagTest = 0x54455354u;

    private static byte[] BuildTactType5BSection(
        uint sectionId,
        byte slot,
        byte overrideColumn,
        ushort slotFlags,
        byte columnKind,
        byte spawnColumn,
        ReadOnlySpan<byte> itemBytes20)
    {
        const int sectionLen = 0x38; // 8-byte tag+len prefix + 0x30-byte descriptor payload
        var section = new byte[sectionLen];
        BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(0x00), TagTact);
        BinaryPrimitives.WriteInt32LittleEndian(section.AsSpan(0x04), sectionLen);
        BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(0x08), sectionId);
        // data = section[8..], so data[4] is +0x0C, data[0x14] is +0x1C, etc.
        section[0x0C] = 0x5B;
        section[0x1C] = slot;
        section[0x1D] = overrideColumn;
        BinaryPrimitives.WriteUInt16LittleEndian(section.AsSpan(0x1E), slotFlags);
        section[0x20] = columnKind;
        section[0x21] = spawnColumn;
        itemBytes20.CopyTo(section.AsSpan(0x24));
        return section;
    }

    private static byte[] BuildCactShdrSdat(uint reqId, ReadOnlySpan<byte> sdatPayload)
    {
        const int shdrLen = 0x30;
        int sdatLen = 20 + sdatPayload.Length;
        var bytes = new byte[shdrLen + sdatLen];

        // SHDR chunk
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x00), TagShoc);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x04), shdrLen);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x10), TagShdr);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x18), TagCact);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1C), reqId);

        // SDAT chunk
        int pkt = shdrLen;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(pkt + 0x00), TagShoc);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(pkt + 0x04), sdatLen);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(pkt + 0x10), TagSdat);
        sdatPayload.CopyTo(bytes.AsSpan(pkt + 20));
        return bytes;
    }

    [Fact]
    public void LoadFromMission_Cact0x5B_WalksSectionHeaders_SkipsAlignedDecoyInsidePrecedingSection()
    {
        const uint reqId = 0x22;

        // Decoy tACT type-0x5B header+payload embedded at 4-byte alignment inside the preceding section.
        var decoyItems = new byte[20];
        for (int i = 0; i < decoyItems.Length; i++) decoyItems[i] = (byte)(0x10 + i);
        byte[] decoy = BuildTactType5BSection(
            sectionId: reqId,
            slot: 3,
            overrideColumn: 0x41,
            slotFlags: 0x0002,
            columnKind: 0x21,
            spawnColumn: 0x22,
            itemBytes20: decoyItems);

        // Preceding well-formed section ('TEST', id 0x11) large enough to contain the aligned decoy.
        // Also populate preceding +0x1C with a distinct slot index (2) so any accidental read is visible.
        const int precedingLen = 0x50;
        var preceding = new byte[precedingLen];
        BinaryPrimitives.WriteUInt32LittleEndian(preceding.AsSpan(0x00), TagTest);
        BinaryPrimitives.WriteInt32LittleEndian(preceding.AsSpan(0x04), precedingLen);
        BinaryPrimitives.WriteUInt32LittleEndian(preceding.AsSpan(0x08), 0x11u);
        preceding[0x0C] = 0x5B;
        preceding[0x1C] = 2;
        decoy.CopyTo(preceding.AsSpan(0x10));

        // Real matching tACT type-0x5B section immediately after the preceding section.
        var realItems = new byte[20];
        for (int i = 0; i < realItems.Length; i++) realItems[i] = (byte)(0x70 + i);
        byte[] real = BuildTactType5BSection(
            sectionId: reqId,
            slot: 7,
            overrideColumn: 0x55,
            slotFlags: 0x0005,
            columnKind: 0x61,
            spawnColumn: 0x62,
            itemBytes20: realItems);

        var sdatPayload = new byte[preceding.Length + real.Length];
        preceding.CopyTo(sdatPayload, 0);
        real.CopyTo(sdatPayload, preceding.Length);

        byte[] mission = BuildCactShdrSdat(reqId, sdatPayload);

        var registry = new MapObjectRegistry();
        int loaded = registry.LoadFromMission(mission);

        Assert.Equal(1, loaded);
        Assert.Null(registry.GetSlotDescriptor(2));
        Assert.Null(registry.GetSlotDescriptor(3));
        for (int s = 0; s < MapObjectRegistry.SlotTableSize; s++)
        {
            if (s != 7) Assert.Null(registry.GetSlotDescriptor((byte)s));
        }

        SlotSpawnDescriptor? installed = registry.GetSlotDescriptor(7);
        Assert.NotNull(installed);
        SlotSpawnDescriptor desc = installed.Value;
        Assert.Equal((byte)0x61, desc.ColumnKind);
        Assert.Equal((byte)0x62, desc.SpawnColumn);
        Assert.Equal((ushort)0x0005, desc.SlotFlags);
        Assert.Equal((byte)0x55, desc.OverrideColumn);
        Assert.NotNull(desc.Items);
        Assert.Equal(5, desc.Items.Count);
        for (int i = 0; i < 5; i++)
        {
            int o = i * 4;
            Assert.Equal(new SlotSpawnItem(realItems[o], realItems[o + 1], realItems[o + 2], realItems[o + 3]),
                desc.Items[i]);
        }
    }

    [Fact]
    public void LoadFromMission_Cact0x5B_SameIdNonTactPrecedingSection_IsSkipped()
    {
        const uint reqId = 0x22;

        // Preceding section with the SAME id 0x22 and a well-formed type-0x5B layout, but a non-tACT
        // tag ('TEST'). func_80019C38 (gFindSectionPayload.c:53) matches only when both the +8 id
        // equals arg3 AND the +0 word equals the tag arg2 (0x74414354 'tACT', passed by
        // func_8003BDA0 at gLoadActorDef5B.c:41-42), so this section is skipped via its +4 length
        // (gFindSectionPayload.c:55-56) and must not install slot 2.
        var decoyItems = new byte[20];
        for (int i = 0; i < decoyItems.Length; i++) decoyItems[i] = (byte)(0x10 + i);
        byte[] preceding = BuildTactType5BSection(
            sectionId: reqId,
            slot: 2,
            overrideColumn: 0x41,
            slotFlags: 0x0002,
            columnKind: 0x21,
            spawnColumn: 0x22,
            itemBytes20: decoyItems);
        BinaryPrimitives.WriteUInt32LittleEndian(preceding.AsSpan(0x00), TagTest);

        // Real matching tACT type-0x5B section with the same id after it.
        var realItems = new byte[20];
        for (int i = 0; i < realItems.Length; i++) realItems[i] = (byte)(0x70 + i);
        byte[] real = BuildTactType5BSection(
            sectionId: reqId,
            slot: 7,
            overrideColumn: 0x55,
            slotFlags: 0x0005,
            columnKind: 0x61,
            spawnColumn: 0x62,
            itemBytes20: realItems);

        var sdatPayload = new byte[preceding.Length + real.Length];
        preceding.CopyTo(sdatPayload, 0);
        real.CopyTo(sdatPayload, preceding.Length);

        byte[] mission = BuildCactShdrSdat(reqId, sdatPayload);

        var registry = new MapObjectRegistry();
        int loaded = registry.LoadFromMission(mission);

        Assert.Equal(1, loaded);
        for (int s = 0; s < MapObjectRegistry.SlotTableSize; s++)
        {
            if (s != 7) Assert.Null(registry.GetSlotDescriptor((byte)s));
        }

        SlotSpawnDescriptor? installed = registry.GetSlotDescriptor(7);
        Assert.NotNull(installed);
        SlotSpawnDescriptor desc = installed.Value;
        Assert.Equal((byte)0x61, desc.ColumnKind);
        Assert.Equal((byte)0x62, desc.SpawnColumn);
        Assert.Equal((ushort)0x0005, desc.SlotFlags);
        Assert.Equal((byte)0x55, desc.OverrideColumn);
        Assert.NotNull(desc.Items);
        Assert.Equal(5, desc.Items.Count);
        for (int i = 0; i < 5; i++)
        {
            int o = i * 4;
            Assert.Equal(new SlotSpawnItem(realItems[o], realItems[o + 1], realItems[o + 2], realItems[o + 3]),
                desc.Items[i]);
        }
    }

    [Fact]
    public void LoadFromMission_Cact0x5B_MissOrZeroId_InstallsNothing()
    {
        var items = new byte[20];
        byte[] tact = BuildTactType5BSection(
            sectionId: 0x22,
            slot: 9,
            overrideColumn: 0x11,
            slotFlags: 0x0001,
            columnKind: 0x33,
            spawnColumn: 0x44,
            itemBytes20: items);

        // Managed deviation from func_80019C38:60: a miss returns empty and installs no slot
        // instead of reading from an out-of-range end+0xC pointer.
        byte[] missMission = BuildCactShdrSdat(reqId: 0x99, tact);
        var missRegistry = new MapObjectRegistry();
        Assert.Equal(0, missRegistry.LoadFromMission(missMission));
        for (int s = 0; s < MapObjectRegistry.SlotTableSize; s++)
            Assert.Null(missRegistry.GetSlotDescriptor((byte)s));

        // func_80019C38 (gFindSectionPayload.c:47-49): arg3 == 0 immediately returns null.
        byte[] zeroTact = BuildTactType5BSection(
            sectionId: 0,
            slot: 10,
            overrideColumn: 0x12,
            slotFlags: 0x0003,
            columnKind: 0x34,
            spawnColumn: 0x45,
            itemBytes20: items);
        byte[] zeroMission = BuildCactShdrSdat(reqId: 0, zeroTact);
        var zeroRegistry = new MapObjectRegistry();
        Assert.Equal(0, zeroRegistry.LoadFromMission(zeroMission));
        Assert.Null(zeroRegistry.GetSlotDescriptor(10));
    }
}
