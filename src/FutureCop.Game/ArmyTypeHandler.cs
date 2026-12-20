using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>The per-type handler an army unit's dispatch type selects (func_8002AE54, 8002AE54.c).</summary>
public enum ArmyTypeHandlerKind
{
    /// <summary>No army handler: the record keeps the plain locomotion the spawner already wired.</summary>
    None,

    /// <summary>Type 5 rail vehicle: func_800382B4 msg 2 -> gInitRailMoverEntity (800378BC.c:96-104).</summary>
    RailVehicle,

    /// <summary>Type 9 hover drone: func_80032F3C msg 2 -> gInitHoverEnemy (80032180.c:195-206).</summary>
    HoverDrone,

    /// <summary>Type 26 actor: func_8002C3F0 msg 2 -> gSetupType26Entity (gSetupType26Entity.c:68 -> gInitRailMoverEntity.c:103).</summary>
    Type26Actor,

    /// <summary>Type 28 multi-turret tank: func_800398EC msg 2 -> func_800397AC (800397AC.c:31-38).</summary>
    MultiTurretTank,

    /// <summary>
    /// Kind-0x15 mounted-part child: func_80039298 msg 2 -> gInitActorFromSpawn (80038754.c),
    /// whose +0xA0 slot is the copy of the carrier's slot gInitActorFromSpawn.c makes unless the
    /// per-slot flag byte carries bit 0x4. The port initializes the same slot directly from the
    /// descriptor the copy would carry (nothing writes the carrier's slot between its class-5 init
    /// and the copy), so the child never shares the carrier's slot object.
    /// </summary>
    MountedPartChild,
}

/// <summary>
/// The type half of the general entity handler switch of the port's army units: which retail
/// handler a dispatch type resolves to and the attack scheduler work every mobile type shares.
/// </summary>
/// <remarks>
/// <para>
/// All mobile/armed army types own the same 0x28-byte attack scheduler slot at entity + 0xA0:
/// type 5, type 26 and type 28 initialize it from the record descriptor at source + 0x24 in
/// gInitRailMoverEntity (800378BC.c:103; gSetupType26Entity.c:68), type 9 in gInitHoverEnemy
/// (80032180.c:205). The slot is stepped once per frame by func_80060238 - type 5/28 from their
/// message-6/9/10 arm (800382B4.c:292-293, type 28 delegates to the same class-5 tick at
/// 800398EC.c), type 26 from gUpdateType26Actor (gUpdateType26Actor.c:141,158) and type 9 from
/// the end of func_800324E0 (800324E0.c:372-373).
/// </para>
/// </remarks>
public sealed class ArmyTypeHandler
{
    private ArmyTypeHandler(ArmyTypeHandlerKind kind)
    {
        Kind = kind;
    }

    /// <summary>Which handler func_8002AE54 installs for this dispatch type.</summary>
    public ArmyTypeHandlerKind Kind { get; }

    /// <summary>Entity + 0xA0: the attack/weapon scheduler slot of the unit.</summary>
    public AttackSlot Slot { get; } = new();

    /// <summary>True when the descriptor resolved to a definition of D_800A2300.</summary>
    public bool HasAttack => Slot.Definition is not null;

    /// <summary>
    /// Maps the dispatch type through the port's func_8002AE54 switch
    /// (<see cref="EntityTypeDispatch.ResolveHandler"/>) to an armed handler, or null when the type
    /// is not one of the three mobile army classes.
    /// </summary>
    public static ArmyTypeHandler? Create(EntityRecord record, AttackDefinitionTable? table)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArmyTypeHandlerKind kind = EntityTypeDispatch.ResolveHandler(record.Type) switch
        {
            EntityHandlerKind.Type5Vehicle => ArmyTypeHandlerKind.RailVehicle,       // func_800382B4
            EntityHandlerKind.TumblingFlyer => ArmyTypeHandlerKind.HoverDrone,       // func_80032F3C
            EntityHandlerKind.Type26 => ArmyTypeHandlerKind.Type26Actor,             // func_8002C3F0
            EntityHandlerKind.Type28MultiTurret => ArmyTypeHandlerKind.MultiTurretTank, // func_800398EC
            _ => ArmyTypeHandlerKind.None,
        };
        if (kind == ArmyTypeHandlerKind.None) return null;

        var handler = new ArmyTypeHandler(kind);
        handler.InitAttackSlot(record, table);
        return handler;
    }

    /// <summary>
    /// Message 2 half: gInitAttackSchedulerSlot from the record's 16-byte descriptor
    /// (800378BC.c:103, 80032180.c:205, 80060668.c:77-107).
    /// </summary>
    private void InitAttackSlot(EntityRecord record, AttackDefinitionTable? table, int descriptorOffset = 0x24)
    {
        if (table is null) return;
        AttackDescriptorConfig config = ReadDescriptor(record, descriptorOffset);
        // The install always runs: func_80060668 clears the pointer only for a negative key
        // (asm 93829-93830) and otherwise looks the key up, so a key the mission never loaded
        // yields &D_800A2300[-1] - the zero-filled pre-table entry modelled as
        // AttackDefinition.Phantom (EnemyEntities.cs). Its descriptor type 0 and its +0x20 gate
        // word 0 then stop the scheduler (80060238.c:169-176), i.e. the unit is installed but
        // incapable of firing.
        EnemyAttackScheduler.InitSlot(Slot, config, table);
    }

    /// <summary>
    /// Message 6/9 half: func_80060238 (scheduler step), with the
    /// fireFlag the army handlers pass (800382B4.c:292-293).
    /// </summary>
    public int Step(int frameDelta, EnemyEntity owner, EnemyWorld env) =>
        Step(frameDelta, owner, env, fireFlag: 1);

    /// <summary>
    /// Message 6/9 half: func_80060238 (scheduler step) with an explicit <paramref name="fireFlag"/>
    /// (e.g. <c>gUpdateType26Actor.c:141</c> passes 0 on animation event 1, <c>:158</c> passes 1 when idle).
    /// </summary>
    public int Step(int frameDelta, EnemyEntity owner, EnemyWorld env, int fireFlag)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(env);
        if (Slot.Definition is null) return 0;
        // The scheduler owns acquisition. Calling it here would clear a cached target
        // without 0x4000 whenever the acquisition timer has not expired (800600E8:71-86).
        // The pending shot would then never reach the weapon's +0x22 clear (8005F6E8:426,457).
        return EnemyAttackScheduler.Step(Slot, frameDelta, owner, null, fireFlag, env);
    }

    /// <summary>
    /// The kind-0x15 child's +0xA0 slot (gInitActorFromSpawn.c, the copy of the carrier's slot):
    /// initialized directly from the 16-byte descriptor the copy would carry - the class-5
    /// descriptor at tACT +0x24 for the type-20 child and the type-28 slot 0, or the per-slot
    /// attack config at tACT +0x44+0x10i that gInitType28Entity re-installs into the carrier's
    /// slot before spawning child i (800397AC.c:64-66). The caller applies the per-slot flag-byte
    /// bit-0x4 gate (no copy, no slot) before calling this.
    /// </summary>
    internal static ArmyTypeHandler CreateMountedPartSlot(EntityRecord record, AttackDefinitionTable? table,
        int descriptorOffset)
    {
        ArgumentNullException.ThrowIfNull(record);
        var handler = new ArmyTypeHandler(ArmyTypeHandlerKind.MountedPartChild);
        handler.InitAttackSlot(record, table, descriptorOffset);
        return handler;
    }

    /// <summary>
    /// The 16-byte descriptor (struct Unk60668In, 80060668.c:15-25) at source + <paramref name="o"/>:
    /// s16 key, u16 flags, u8 search, u8 class, u16 range, u16 angle, u16 angle, u16 field, s16 rate.
    /// </summary>
    private static AttackDescriptorConfig ReadDescriptor(EntityRecord record, int o = 0x24)
    {
        byte[] s = record.Source;
        return new AttackDescriptorConfig
        {
            Key = o + 2 <= s.Length ? BinaryPrimitives.ReadInt16LittleEndian(s.AsSpan(o)) : unchecked((short)-1),
            FlagsF02 = o + 4 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(o + 2)) : (ushort)0,
            SearchF04 = o + 5 <= s.Length ? s[o + 4] : (byte)0,
            TargetClassF05 = o + 6 <= s.Length ? s[o + 5] : (byte)0,
            RangeF06 = o + 8 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(o + 6)) : (ushort)0,
            AngleF08 = o + 10 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(o + 8)) : (ushort)0,
            AngleF0A = o + 12 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(o + 10)) : (ushort)0,
            Field0C = o + 14 <= s.Length ? BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(o + 12)) : (ushort)0,
            RateF0E = o + 16 <= s.Length ? BinaryPrimitives.ReadInt16LittleEndian(s.AsSpan(o + 14)) : (short)0,
        };
    }
}
