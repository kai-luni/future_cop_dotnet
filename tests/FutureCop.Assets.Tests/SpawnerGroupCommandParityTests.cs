using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Parity tests for RPNS opcode 61 (<c>gSendSpawnerCommandByGroup</c>, 0x80061600,
/// marker tests/host/leaf_century_d_harness.c:669) against the production binding that
/// <see cref="PurchasePadSystem"/> installs as <see cref="RpnsVmState.OnSpawnerCommandByGroup"/>
/// (PurchasePadSystem.cs:370-380): the real <see cref="CsacUnitSpawner.Slots"/> registry
/// (D_8009F800) is walked and every slot whose group byte <c>slot.Record.U8(0x1D)</c>
/// (tACT +0x1D, 80060E74.c:144) matches receives <see cref="CsacUnitSpawner.ApplyCommand"/>
/// (func_800614BC). The original <c>(group, command, arg2)</c> tuples are sent through
/// <see cref="RpnsScriptVm.Execute"/> on the bound VM state and slot flags/timers are
/// inspected immediately, before any <c>Drain</c> could change them.
/// </summary>
public sealed class SpawnerGroupCommandParityTests
{
    // Group bytes and command transferred verbatim from the C group fixture
    // (leaf_century_d_harness.c:669-684): matching 0x22, other registered 0x33,
    // unmatched 0x77, command 0x46 with arg2 = 1.
    private const byte GroupA = 0x22;
    private const byte GroupB = 0x33;
    private const byte GroupUnmatched = 0x77;
    private const int Command0x46 = 0x46;

    private static EntityRecord MakeGroupRecord(int id, byte group)
    {
        var source = new byte[0x54];
        source[0x1D] = group; // tACT +0x1D group byte compared by gSendSpawnerCommandByGroup
        return new EntityRecord(id, 5, 0x100000, 0x10000, 0x200000, 0, 0x100, 2,
            EntityContainer.Csac, 0, 0, source,
            new[] { 0x10, 0x20, 0x30 },
            new[] { new ResourceReference("Cobj", 30) });
    }

    /// <summary>
    /// Builds a <see cref="CsacUnitSpawner"/> with three registered slots — 0x22, 0x33, 0x22,
    /// so the second 0x22 slot is separated from the first by the 0x33 slot and a
    /// first-match-only dispatch would miss it — and binds a <see cref="PurchasePadSystem"/>
    /// to it. Registration order is preserved as-is; no ordering between the independent
    /// slot writes is asserted.
    /// </summary>
    private static (PurchasePadSystem System, CsacUnitSpawner Spawner) BuildBoundSystem()
    {
        var spawner = new CsacUnitSpawner(random: new RetailRandom(0x457));
        var parameters = new CsacSpawnerParameters(RespawnDelayRaw: -10, MaxConcurrent: 4, InitialFlags: 0, InitialCount: -1);
        Assert.NotNull(spawner.Register(MakeGroupRecord(10, GroupA), parameters));
        Assert.NotNull(spawner.Register(MakeGroupRecord(11, GroupB), parameters));
        Assert.NotNull(spawner.Register(MakeGroupRecord(12, GroupA), parameters));
        Assert.Equal(3, spawner.Count);

        var state = new RpnsVmState();
        var system = new PurchasePadSystem(new RpnsPool(Array.Empty<byte>()), vmState: state, spawner: spawner);
        return (system, spawner);
    }

    /// <summary>
    /// RPNS bytecode for opcode 61 (0x3D): pushes group, command, arg2 as 0x80|value
    /// immediates, then op 61 pops c, b, a and invokes OnSpawnerCommandByGroup(c, b, a)
    /// (80069D68.c:398-400). Values must be &lt; 0x80.
    /// </summary>
    private static byte[] Op61Script(int group, int command, int arg2) => new byte[]
    {
        (byte)(0x80 | group),
        (byte)(0x80 | command),
        (byte)(0x80 | arg2),
        0x3D,
        0x00,
    };

    [Fact]
    public void Op61_MatchingGroup_ClearsBit0AndZeroesTimerOnBothMatchingSlotsOnly()
    {
        var (system, spawner) = BuildBoundSystem();
        var slots = spawner.Slots;
        Assert.Equal(new[] { GroupA, GroupB, GroupA }, slots.Select(s => (byte)s.Record.U8(0x1D)).ToArray());

        // Positive case the C group fixture does not observe: bit 0 set plus unrelated flag
        // bits and a nonzero timer (unk14) on each matching slot; the 0x33 slot carries
        // sentinels with bit 0 also set, so a missing group comparison would clear it too.
        slots[0].Flags = 0x0101;
        slots[0].Timer = 0x12;
        slots[1].Flags = 0x0001;
        slots[1].Timer = 0x56;
        slots[2].Flags = 0x0201;
        slots[2].Timer = 0x34;

        // (0x22, 0x46, 1) through the VM on the bound state (gSendSpawnerCommandByGroup).
        RpnsScriptVm.Execute(Op61Script(GroupA, Command0x46, arg2: 1), system.VmState);

        // func_800614BC 0x46 with arg2 != 0 clears only bit 0 and zeroes unk14
        // (leaf_century_d_harness.c:628-641); both matching 0x22 slots change, the
        // unrelated flag bits survive, and the 0x33 slot stays untouched.
        Assert.Equal(0x0100, slots[0].Flags);
        Assert.Equal(0, slots[0].Timer);
        Assert.Equal(0x0200, slots[2].Flags);
        Assert.Equal(0, slots[2].Timer);
        Assert.Equal(0x0001, slots[1].Flags);
        Assert.Equal(0x56, slots[1].Timer);
    }

    [Fact]
    public void Op61_UnmatchedGroup_LeavesAllSlotsUnchanged()
    {
        var (system, spawner) = BuildBoundSystem();
        var slots = spawner.Slots;

        slots[0].Flags = 0x0101;
        slots[0].Timer = 0x12;
        slots[1].Flags = 0x0001;
        slots[1].Timer = 0x56;
        slots[2].Flags = 0x0201;
        slots[2].Timer = 0x34;

        // (0x77, 0x46, 1): no registered slot carries group 0x77 (leaf_century_d_harness.c:680-684).
        RpnsScriptVm.Execute(Op61Script(GroupUnmatched, Command0x46, arg2: 1), system.VmState);

        Assert.Equal(0x0101, slots[0].Flags);
        Assert.Equal(0x12, slots[0].Timer);
        Assert.Equal(0x0001, slots[1].Flags);
        Assert.Equal(0x56, slots[1].Timer);
        Assert.Equal(0x0201, slots[2].Flags);
        Assert.Equal(0x34, slots[2].Timer);
    }
}
