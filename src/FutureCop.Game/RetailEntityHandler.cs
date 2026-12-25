namespace FutureCop.Game;

/// <summary>
/// The message handler address gSpawnQueuedEntity stores at obj+0x04 (gSpawnQueuedEntity.c:55-56).
/// gHandlePlayerHitMessage lays its hit record over the colliding entity, so the "kind" byte it reads
/// at +0x06 (asm 0x80058598, <c>lbu $v1, 0x6($s0)</c>) is byte 2 of that little-endian pointer:
/// 0x02 for a handler at 0x8002xxxx, 0x05 for the player handler func_8005908C.
/// </summary>
/// <remarks>
/// The pointer changes in one place only: gRetirePlayerUnit.c:134-136 swaps the player and its companion
/// to D_800578B4 / D_800578E4 outside a Precinct Assault session. Both stay in 0x8005xxxx, so the byte
/// does not change, and gRetireEntityBase has already set the retired bits.
/// </remarks>
public static class RetailEntityHandler
{
    /// <summary>The handler of <paramref name="entity"/> as its spawner installs it.</summary>
    public static uint AddressOf(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        // gInitObjectFromDef.c:280-297 spawns the +0x104 child with the type-11 handler; the port's
        // class reports its parent's type 0x24.
        return AddressOfType(entity is ObjectiveChildPart ? 11 : entity.DispatchType);
    }

    /// <summary>
    /// gGetEntityHandlerForType (func_8002AE54) plus the three handlers a spawner names directly:
    /// type 2 (gSpawnDirectShot.c, func_80036624), 0x12 (gSpawnCompanionEntity.c, func_80059ABC) and
    /// 0x15 (gSpawnMountedPartChild.c, func_80039298).
    /// </summary>
    public static uint AddressOfType(int type) => type switch
    {
        1 => 0x8005908C,
        2 => 0x80036624,
        5 => 0x800382B4,
        6 or 8 or 30 or 33 or 36 => 0x8002D664,
        9 => 0x80032F3C,
        10 => 0x80041B6C,
        11 => 0x8002DEA8,
        12 => 0x80041C6C,
        13 => 0x8002DB9C,
        14 or 38 => 0x8003151C,
        16 => 0x8003015C,
        0x12 => 0x80059ABC,
        20 => 0x800395A8,
        0x15 => 0x80039298,
        25 => 0x8002F7C8,
        26 => 0x8002C3F0,
        27 => 0x8002ED7C,
        28 => 0x800398EC,
        29 => 0x80030D3C,
        31 => 0x8003A844,
        32 => 0x80030960,
        34 => 0x80042330,
        35 => 0x800426A8,
        37 => 0x800357C0,
        80 => 0x80039C58,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type,
            "func_8002AE54 answers 0 for this type; retail never spawns an entity with it."),
    };
}
