using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253 residual: the base-damage arm of <see cref="PlacedProp.OnMessage"/> for a type-12 record
/// WITHOUT the obj+0x24 0x80 bit - <c>gApplyEntityBaseDamage</c> (<c>8002AA1C.c:79-134</c>), reached
/// from <c>gHandlePlacedPropMsg</c> messages 11/14 through <c>gEntityBaseHandler</c>
/// (<c>8002AD58.c:98-100</c>; asm <c>jtbl_80010E2C</c> indices 10 and 13 -> <c>func_8002AA1C</c>).
/// Every shipped type-12 record carries the 0x80 bit (22 records, pinned by
/// PlacedPropEntityDrawTests.ShippedType12Records_CarryTheIgnoreHitsBit), so the flag-clear arm below
/// is SYNTHETIC-RECORD behaviour, not a shipped-record claim: no shipped record reaches it, and the
/// shipped records keep their early return (last test). Message 10 is not a damage message - the
/// base handler answers 1 for it (<c>8002AD58.c:103-105</c>, asm 0x8002AE20).
/// </summary>
public sealed class PlacedPropBaseDamageTests
{
    private const string M2C = "CW/M2C.MIS";

    /// <summary>
    /// The message-11 payload: the colliding entity laid over the <c>Unk2AA1CHit</c> layout
    /// (<c>800620D8.c:99-100</c>) - contact damage s16 at +0x1A (<see cref="LiveEntity.Word1A"/>),
    /// source u16 at +0x14 (the record id) and the id word at +0x08 (<see cref="LiveEntity.RuntimeId"/>).
    /// </summary>
    private sealed class ContactEntity : LiveEntity
    {
        private readonly int _recordId;

        public ContactEntity(int recordId, int runtimeId, short contactDamage)
        {
            _recordId = recordId;
            RuntimeId = runtimeId;
            Word1A = contactDamage;
        }

        public override int RecordId => _recordId;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    /// <summary>A synthetic type-12 record; the source bytes mirror the words the constructor reads.</summary>
    private static EntityRecord Record(uint flags, int health, byte byte1F, byte byte20, int script)
    {
        var source = new byte[0x2C];
        source[0x18] = (byte)health;
        source[0x19] = (byte)(health >> 8);
        source[0x1F] = byte1F;
        source[0x20] = byte20;
        return new EntityRecord(Id: 15, Type: PlacedProp.EntityType, X: 0x100000, Y: 0, Z: 0x200000,
            Flags: flags, Health: health, Team: 0, Container: EntityContainer.Cact, HeaderOffset: 0,
            ChunkOffset: 0, Source: source, Scripts: new[] { script, 0, 0 },
            Resources: new[] { new ResourceReference("Cobj", 34) });
    }

    /// <summary>Places the record through the production loader (<see cref="MapObjectRegistry.PlaceMissionObjects"/>).</summary>
    private static PlacedProp Place(EntityRecord record)
    {
        var registry = new MapObjectRegistry();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = _ => null;
        registry.GroundHeight = _ => 0;
        Assert.Equal(1, registry.PlaceMissionObjects(new[] { record }));
        return Assert.Single(registry.PlacedProps);
    }

    [Fact]
    public void FlagClearRecord_Message14_AppliesTheDirectHitWords()
    {
        // 8002AA1C.c:91-129, message 0xE layout: amount = hit+0x04, source = hit+0x00 & 0x7FFF.
        var prop = Place(Record(flags: 0u, health: 100, byte1F: 0x28, byte20: 7, script: 0x1234));
        Assert.Equal(0u, prop.ObjectFlags);
        Assert.Equal(100, prop.Health);
        Assert.Equal(0x28, prop.Flags19); // max(0x28, 15), 8002A5F4.c:122-126
        Assert.Equal(7, prop.SlotIndex);
        Assert.Equal(0x1234, prop.DamageScript);
        var quartile = new List<int>();
        var scripts = new List<(int Script, int Dead, int Source)>();
        prop.QuartileChange = (_, oldHealth) => quartile.Add(oldHealth);
        prop.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));

        // kind 3 >= 2 packs (3 << 3) & 0x7F0 = 0x18 into obj+0x19 (:106-108); source 0x800002AB
        // masks to 0x2AB (:98); health 100 - 30 = 70 stays non-negative, so the quartile guard
        // (tableIndex 7 != 0, no 0x40000) runs gFlagQuartileChange with the OLD health (:123-124).
        Assert.Equal(0, prop.OnMessage(14, new DirectHit(SourceWord: 0x800002ABu, Damage: 30, Kind: 3, Attacker: null)));
        Assert.Equal(0x02000000u, prop.ObjectFlags); // :101
        Assert.Equal(70, prop.Health);               // :102-103
        Assert.Equal(0x38, prop.Flags19);            // 0x28 | 0x18, :107-108
        Assert.Equal(0u, prop.SourceUnitWord);        // health >= 0: no kill credit, :114
        Assert.Equal(new[] { 100 }, quartile);
        Assert.Equal(new[] { (0x1234, 0, 0x2AB) }, scripts); // :128-129, dead = health < 0 = 0
    }

    [Fact]
    public void FlagClearRecord_Message14Lethal_StoresTheAttackerKillCredit()
    {
        var prop = Place(Record(flags: 0u, health: 20, byte1F: 0x28, byte20: 7, script: 0x55));
        var quartile = new List<int>();
        var scripts = new List<(int Script, int Dead, int Source)>();
        prop.QuartileChange = (_, oldHealth) => quartile.Add(oldHealth);
        prop.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));
        var attacker = new ContactEntity(recordId: 77, runtimeId: 0x123, contactDamage: 0);

        // health 20 - 30 = -10 < 0: the kill credit is attacker->id | 0x40000000 (:116-117) and the
        // quartile call is skipped (:114). kind 1 < 2 leaves obj+0x19 untouched (:106-108).
        Assert.Equal(0, prop.OnMessage(14, new DirectHit(SourceWord: 0x999u, Damage: 30, Kind: 1, Attacker: attacker)));
        Assert.Equal(-10, prop.Health);
        Assert.Equal(0x123u | 0x40000000u, prop.SourceUnitWord);
        Assert.Equal(0x28, prop.Flags19);
        Assert.Empty(quartile);
        Assert.Equal(new[] { (0x55, 1, 0x999) }, scripts); // dead = 1, source masked 0x999 & 0x7FFF
    }

    [Fact]
    public void FlagClearRecord_Message14LethalWithoutAttacker_LeavesTheKillCreditWord()
    {
        var prop = Place(Record(flags: 0u, health: 20, byte1F: 0, byte20: 0, script: 0));
        Assert.Equal(15, prop.Flags19); // max(0, 15)

        // hit+0x08 == 0: the C skips the kill-credit write entirely (asm 0x8002AAFC beqz), so
        // obj+0x8C keeps its previous value; kind 2 packs (2 << 3) & 0x7F0 = 0x10 (:107-108).
        Assert.Equal(0, prop.OnMessage(14, new DirectHit(SourceWord: 0u, Damage: 30, Kind: 2, Attacker: null)));
        Assert.Equal(-10, prop.Health);
        Assert.Equal(0u, prop.SourceUnitWord);
        Assert.Equal(15 | 0x10, prop.Flags19);
    }

    [Fact]
    public void FlagClearRecord_Message11_ClearsTheKindBitsAndReadsTheCollidingEntity()
    {
        // Message 11 layout over the colliding entity: amount = +0x1A, source = +0x14 (record id),
        // kill credit = +0x08 (runtime id) - 8002AA1C.c:95-96,120; 800620D8.c:99-100.
        var prop = Place(Record(flags: 0u, health: 100, byte1F: 0x28, byte20: 0, script: 0x77));
        var scripts = new List<(int Script, int Dead, int Source)>();
        prop.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));
        prop.Flags19 = 0xFF; // runtime kind bits from an earlier hit; message 11 clears them (:111)

        // Non-lethal: amount = Word1A 25, source = record id 0xABCD & 0x7FFF = 0x2BCD (:95-98);
        // SlotIndex 0 keeps the quartile guard closed (:123).
        Assert.Equal(0, prop.OnMessage(11, new ContactEntity(recordId: 0xABCD, runtimeId: 0x77, contactDamage: 25)));
        Assert.Equal(0x02000000u, prop.ObjectFlags);
        Assert.Equal(75, prop.Health);
        Assert.Equal(0x0F, prop.Flags19); // 0xFF & 0xF, the flag-clear of :111
        Assert.Equal(0u, prop.SourceUnitWord);
        Assert.Equal(new[] { (0x77, 0, 0x2BCD) }, scripts);

        // Lethal second contact: health 75 - 200 < 0 stores the colliding entity's id word (:120).
        Assert.Equal(0, prop.OnMessage(11, new ContactEntity(recordId: 1, runtimeId: 0x5A, contactDamage: 200)));
        Assert.Equal(unchecked((short)(75 - 200)), prop.Health);
        Assert.Equal(0x5Au, prop.SourceUnitWord);
        Assert.Equal(0x0F, prop.Flags19);
    }

    [Fact]
    public void FlagClearRecord_HealthSubtraction_WrapsAt16Bits()
    {
        // asm 0x8002AA88-0x8002AA94: lhu/lh 0x1C, subu, sh - the new health is the 16-bit word
        // (u16)old - amount, so 0x8000 - 1 wraps to 0x7FFF (32767), which is non-negative again.
        var prop = Place(Record(flags: 0u, health: 0x8000, byte1F: 0, byte20: 0, script: 0));
        Assert.Equal(unchecked((short)0x8000), prop.Health);
        Assert.Equal(0, prop.OnMessage(14, new DirectHit(SourceWord: 0u, Damage: 1, Kind: 0, Attacker: null)));
        Assert.Equal(32767, prop.Health);
        Assert.Equal(0u, prop.SourceUnitWord); // the wrapped health is not negative: no kill credit
    }

    [Fact]
    public void IgnoreHitsBitAndNonPositiveAmounts_WriteNothing()
    {
        // The 0x80 guard (:87-89) fires before any write - the shipped-record early return,
        // reproduced here on a synthetic flagged record with real payloads.
        var guarded = Place(Record(flags: 0x80u, health: 100, byte1F: 0x28, byte20: 7, script: 0x1234));
        Assert.Equal(0x01000080u, guarded.ObjectFlags); // 0x80 promotes 0x01000000, 8002A5F4.c:136-137
        var quartile = new List<int>();
        var scripts = new List<(int Script, int Dead, int Source)>();
        guarded.QuartileChange = (_, oldHealth) => quartile.Add(oldHealth);
        guarded.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));
        var flags = guarded.ObjectFlags;
        Assert.Equal(0, guarded.OnMessage(14, new DirectHit(SourceWord: 0xFFFFFFFFu, Damage: 100, Kind: 5,
            Attacker: new ContactEntity(1, 0x123, 0))));
        Assert.Equal(0, guarded.OnMessage(11, new ContactEntity(recordId: 0xABCD, runtimeId: 0x77, contactDamage: 100)));
        Assert.Equal(0, guarded.OnMessage(14, 0, 0)); // the int broadcast interface, null payload
        Assert.Equal(flags, guarded.ObjectFlags);
        Assert.Equal(100, guarded.Health);
        Assert.Equal(0x28, guarded.Flags19);
        Assert.Equal(0u, guarded.SourceUnitWord);
        Assert.Empty(quartile);
        Assert.Empty(scripts);

        // amount <= 0 returns before any write (:100, asm 0x8002AA70 blez), on a flag-clear record.
        var open = Place(Record(flags: 0u, health: 100, byte1F: 0x28, byte20: 7, script: 0x1234));
        open.QuartileChange = (_, oldHealth) => quartile.Add(oldHealth);
        open.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));
        Assert.Equal(0, open.OnMessage(14, new DirectHit(SourceWord: 0xFFFFFFFFu, Damage: 0, Kind: 5, Attacker: null)));
        Assert.Equal(0, open.OnMessage(14, new DirectHit(SourceWord: 0xFFFFFFFFu, Damage: -5, Kind: 5, Attacker: null)));
        Assert.Equal(0, open.OnMessage(11, new ContactEntity(recordId: 0xABCD, runtimeId: 0x77, contactDamage: 0)));
        Assert.Equal(0, open.OnMessage(14, (object?)null)); // no payload: the port's shared convention
        Assert.Equal(0, open.OnMessage(11, (object?)null));
        Assert.Equal(0u, open.ObjectFlags);
        Assert.Equal(100, open.Health);
        Assert.Equal(0x28, open.Flags19);
        Assert.Equal(0u, open.SourceUnitWord);
        Assert.Empty(quartile);
        Assert.Empty(scripts);
    }

    [RetailFact]
    public void ShippedType12Record_KeepsTheEarlyReturnUnderPayloadMessages()
    {
        // The census half of the residual: all 22 shipped type-12 records carry 0x80 (pinned by
        // PlacedPropEntityDrawTests.ShippedType12Records_CarryTheIgnoreHitsBit), so the new arm must
        // still answer 0 without writes when a real payload arrives - this is the shipped-record
        // claim; the flag-clear tests above are synthetic-record behaviour only.
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        var prop = Assert.Single(scene.ObjectRegistry.PlacedProps, p => p.Id == 284);
        Assert.NotEqual(0u, prop.ObjectFlags & 0x80u);
        var quartile = new List<int>();
        var scripts = new List<(int Script, int Dead, int Source)>();
        prop.QuartileChange = (_, oldHealth) => quartile.Add(oldHealth);
        prop.RunDamageScript = (_, script, dead, source) => scripts.Add((script, dead, source));
        var flags = prop.ObjectFlags;
        var health = prop.Health;
        var flags19 = prop.Flags19;

        Assert.Equal(0, prop.OnMessage(14, new DirectHit(SourceWord: 0xFFFFFFFFu, Damage: 100, Kind: 5,
            Attacker: new ContactEntity(1, 0x123, 0))));
        Assert.Equal(0, prop.OnMessage(11, new ContactEntity(recordId: 0xABCD, runtimeId: 0x77, contactDamage: 100)));
        Assert.Equal(flags, prop.ObjectFlags);
        Assert.Equal(health, prop.Health);
        Assert.Equal(flags19, prop.Flags19);
        Assert.Equal(0u, prop.SourceUnitWord);
        Assert.Empty(quartile);
        Assert.Empty(scripts);
    }
}
