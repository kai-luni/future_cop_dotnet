using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The type-14 contact field test of <c>func_8002F8B8</c> (gTestEntityFieldMatch.c:58-130) as the
/// production trigger path (<see cref="PurchasePadSystem.TryTriggerPad"/>) applies it on message 10
/// (gDispatchTriggerAttachmentEntity.c:104-109). The vectors follow the C host suite
/// (<c>tests/host/leaf_systems_harness.c:539</c>, <c>@leaf 8002F8B8</c>).
/// </summary>
/// <remarks>
/// Shipped data: every type-14 record on the retail disc authors selector 1 (value 1, one record
/// value 20) or selector 2 (value 12 or 16); no record uses selector 3, 4, 5, 7 or 8, so those
/// cases are host-vector coverage, not retail visibility (<see cref="ShippedRecordsUseOnlySelectors1And2"/>).
/// </remarks>
public class TriggerFieldMatchTests
{
    /// <summary>An entity exposing the fields func_8002F8B8 reads: +0x14, +0x16, +0x17, +0x18, +0xC8 and unkAC-&gt;unk40.</summary>
    private sealed class FieldEntity : ICsacNodeId
    {
        public int RecordId { get; init; }
        public short NodeId => (short)RecordId;
        public int DispatchType { get; init; }
        public int X => 0;
        public int Y => 0;
        public int Z => 0;
        public int Radius => 0;
        public bool Busy { get; init; }
        public int Field17 { get; init; }
        public int Field18 { get; init; }
        public ICsacNodeId? Partner { get; init; }
    }

    private static PurchasePad Pad(byte selector, short value, byte flags = 0, PurchasePadKind kind = PurchasePadKind.TriggerAttachment) =>
        new(1, kind, 0, 0, 0, 16, 16, 16, flags, value, selector, 0, 0);

    private static PurchasePadSystem NewSystem() => new(new RpnsPool(new byte[] { 0 }));

    private static bool Fires(PurchasePad pad, ICsacNodeId target, IReadOnlyList<ICsacNodeId?>? slots = null) =>
        NewSystem().TryTriggerPad(pad, target, frameTime: 0, playerSlots: slots).Triggered;

    private static FieldEntity Entity(int kind, int id = 7, int f17 = 0, int f18 = 0, ICsacNodeId? partner = null, bool busy = false) =>
        new() { RecordId = id, DispatchType = kind, Field17 = f17, Field18 = f18, Partner = partner, Busy = busy };

    // Selector 1: raw kind (+0x16) comparison (8002F8B8.c:72-74; host :546-547).
    [Fact]
    public void Selector1_MatchesTheRawKind()
    {
        var entity = Entity(5);
        Assert.True(Fires(Pad(1, 5), entity));
        Assert.False(Fires(Pad(1, 6), entity));
    }

    // Selector 8: kind 0x12 reports as 1, other kinds pass through (8002F8B8.c:65-70; host :551-554).
    [Fact]
    public void Selector8_RemapsKind12ToOne()
    {
        Assert.True(Fires(Pad(8, 1), Entity(0x12)));
        Assert.False(Fires(Pad(8, 0x12), Entity(0x12)));
        Assert.True(Fires(Pad(8, 0x11), Entity(0x11)));
    }

    // Selector 2: kind 0x15 vetoes the +0x14 comparison (8002F8B8.c:76-81; host :558-560).
    [Fact]
    public void Selector2_ComparesNodeIdAndKind15Vetoes()
    {
        Assert.False(Fires(Pad(2, 9), Entity(0x15, id: 9)));
        Assert.True(Fires(Pad(2, 9), Entity(0x14, id: 9)));
        Assert.False(Fires(Pad(2, 9), Entity(0x14, id: 8)));
    }

    // Selector 2 has no wildcard in the C: the authored value is compared as is (8002F8B8.c:110).
    // The base port accepted every contact of a pad authored with value -1.
    [Fact]
    public void Selector2_ValueMinusOneIsNoWildcardForType14()
    {
        Assert.False(Fires(Pad(2, -1), Entity(1, id: 12)));
        Assert.False(Fires(Pad(2, -1), Entity(1, id: 0xFFFF)));
    }

    // Selector 3: +0x17 (8002F8B8.c:83-85; host :564).
    [Fact]
    public void Selector3_MatchesField17()
    {
        var entity = Entity(0, f17: 0x0A);
        Assert.True(Fires(Pad(3, 0x0A), entity));
        Assert.False(Fires(Pad(3, 0x0B), entity));
    }

    // Selector 4: +0x18 (8002F8B8.c:87-89; host :565).
    [Fact]
    public void Selector4_MatchesField18()
    {
        var entity = Entity(0, f18: 0x0B);
        Assert.True(Fires(Pad(4, 0x0B), entity));
        Assert.False(Fires(Pad(4, 0x0A), entity));
    }

    // Selector 5 masks the value with 1 << (+0x18) (8002F8B8.c:91-94; host :570-573).
    [Fact]
    public void Selector5_MasksTheValueWithTheField18Bit()
    {
        Assert.True(Fires(Pad(5, 0x10), Entity(0, f18: 0)));       // even value masks to 0 == +0x18
        Assert.False(Fires(Pad(5, 1), Entity(0, f18: 0)));         // odd value leaves 1 != 0
        Assert.False(Fires(Pad(5, 0x08), Entity(0, f18: 3)));      // 0x08 & 8 == 8 != 3
    }

    // Selector 7: kind 2 plus a +0xC8 partner of kind 0x12 (8002F8B8.c:96-103; host :579-586).
    [Fact]
    public void Selector7_NeedsKind2AndAKind12Partner()
    {
        var partner = Entity(0x12);
        Assert.True(Fires(Pad(7, 0x99), Entity(2, partner: partner)));
        Assert.False(Fires(Pad(7, 0x99), Entity(2, partner: Entity(0x11))));
        Assert.False(Fires(Pad(7, 0x99), Entity(2)));
        Assert.False(Fires(Pad(7, 0x99), Entity(3, partner: partner)));
    }

    // Selector 6 and the default assign no value in the C (8002F8B8.c:105-108); the port rejects them.
    [Theory]
    [InlineData(6)]
    [InlineData(0)]
    [InlineData(9)]
    public void UndefinedSelectors_RejectTheContact(byte selector)
    {
        Assert.False(Fires(Pad(selector, 0), Entity(1, id: 1)));
        Assert.False(Fires(Pad(selector, 1), Entity(1, id: 1)));
    }

    // Flag 0x04 walk (8002F8B8.c:111-126; host :600-602): a kind-5 caller consults both slots.
    [Fact]
    public void PlayerSlotGate_AnyBusySlotBlocksANonKind1Caller()
    {
        var self = Entity(5, id: 3);
        var other = Entity(5, busy: true);
        var slots = new ICsacNodeId?[] { self, other };
        Assert.False(Fires(Pad(1, 5, flags: 0x04), self, slots));   // second slot blocks
        Assert.True(Fires(Pad(1, 5, flags: 0x04), self, new ICsacNodeId?[] { self, Entity(5) }));
        Assert.True(Fires(Pad(1, 5, flags: 0x00), self, slots));    // filter off: slots not consulted
    }

    // Flag 0x04 walk: a kind-1 caller only consults the slot holding itself (host :614-616).
    [Fact]
    public void PlayerSlotGate_AKind1CallerSkipsOtherSlots()
    {
        var self = Entity(1, id: 12);
        var other = Entity(5, busy: true);
        Assert.True(Fires(Pad(1, 1, flags: 0x04), self, new ICsacNodeId?[] { null, self }));
        Assert.True(Fires(Pad(1, 1, flags: 0x04), self, new ICsacNodeId?[] { other, self }));
        // The skip is a pointer comparison (8002F8B8.c:118), not an id comparison: another kind-1
        // object with the same id is skipped, the caller itself in a slot is read.
        Assert.True(Fires(Pad(1, 1, flags: 0x04), self, new ICsacNodeId?[] { null, Entity(1, id: 12, busy: true) }));
        var hoveringSelf = Entity(1, id: 12, busy: true);
        Assert.False(Fires(Pad(1, 1, flags: 0x04), hoveringSelf, new ICsacNodeId?[] { null, hoveringSelf }));
    }

    // Flag 0x04 walk: the caller's own unkAC->unk40 blocks it (host :620-626).
    [Fact]
    public void PlayerSlotGate_TheCallersOwnBusyWordBlocks()
    {
        var self = Entity(5, id: 3, busy: true);
        Assert.False(Fires(Pad(1, 5, flags: 0x04), self, new ICsacNodeId?[] { null, self }));
        Assert.True(Fires(Pad(1, 5, flags: 0x00), self, new ICsacNodeId?[] { null, self }));
    }

    // Without a table the gate is the contacting entity's own slot (the PlayerTarget case).
    [Fact]
    public void PlayerSlotGate_WithoutATableOnlyTheCallerIsKnown()
    {
        Assert.False(Fires(Pad(1, 1, flags: 0x04), Entity(1, id: 12, busy: true)));
        Assert.True(Fires(Pad(1, 1, flags: 0x04), Entity(1, id: 12)));
        Assert.True(Fires(Pad(1, 5, flags: 0x04), Entity(5, busy: true)));
    }

    // Type 95 keeps its own gates: the walker gate and the node->id wildcard (80031DE8.c:126).
    [Fact]
    public void Type95MapZone_KeepsTheWildcardAndWalkerGate()
    {
        var zone = Pad(2, -1, flags: 0x04, kind: PurchasePadKind.MapZone);
        Assert.True(Fires(zone, Entity(1, id: 12)));
        Assert.False(Fires(zone, Entity(1, id: 12, busy: true)));
        var idle = Pad(2, -1, kind: PurchasePadKind.MapZone);
        Assert.True(Fires(idle, Entity(5, id: 99)));
    }

    // A kind other than the player on a retail selector-1 pad: the base accepted it, the port rejects it.
    [RetailFact]
    public void ConftSelector1Pad_RejectsANonPlayerEntityTheBaseAccepted()
    {
        var system = PurchasePadSystem.LoadFromMission(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!), groundHeight: (_, _, _) => 0)!;
        var pad = system.Pads.First(p => p.Kind == PurchasePadKind.TriggerAttachment && p.MatchSelector == 1 && p.TargetId == 1 && p.IsEnabled);
        Assert.Equal(0x06, pad.Flags);                                   // flag 4: the D_8009FA58 walk is on
        // P1 (kind 1) in slot 0 only consults its own slot; a hovering P2 in slot 1 does not block it.
        var p1 = new PlayerTarget(12, 0, 0, 0);
        var p2 = new PlayerTarget(16, 0, 0, 0, busy: true);
        Assert.True(system.TryTriggerPad(pad, p1, frameTime: 1, playerSlots: new ICsacNodeId?[] { p1, p2 }).Triggered);
        Assert.False(system.TryTriggerPad(pad, Entity(5, id: 12), frameTime: 2).Triggered);
    }

    // Shipped data: every type-14 record on the disc authors selector 1 or 2.
    [RetailFact]
    public void ShippedRecordsUseOnlySelectors1And2()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var selectors = new Dictionary<byte, int>();
        foreach (var file in Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories))
        {
            var system = PurchasePadSystem.LoadFromMission(File.ReadAllBytes(file), groundHeight: (_, _, _) => 0);
            if (system is null) continue;
            foreach (var pad in system.Pads)
            {
                if (pad.Kind != PurchasePadKind.TriggerAttachment) continue;
                selectors[pad.MatchSelector] = selectors.GetValueOrDefault(pad.MatchSelector) + 1;
            }
        }
        Assert.Equal(new byte[] { 1, 2 }, selectors.Keys.Order().ToArray());
        Assert.True(selectors[1] > 0 && selectors[2] > 0);
    }
}
