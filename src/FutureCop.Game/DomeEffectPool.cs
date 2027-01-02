namespace FutureCop.Assets;

/// <summary>
/// One 0x1B0-byte block gAllocDomeEffectBlock (func_8005D3FC) returns from D_800A22F0: the dome
/// field effect of one weapon slot of one owner. Of its fields the gameplay reads the owner
/// (+0x04), the toggle state (flags bit 0), the deadlines (+0x0C, +0x14), the upkeep interval
/// (+0x10) and the slot (+0x54) whose counter the upkeep spends
/// (gWeaponEffectUpdate.c:59-94, gUpdateDomeFieldEffect.c:251-289).
/// </summary>
/// <param name="owner">Block +0x04: the owning player object; the owner lookup compares this
/// pointer (gWeaponEffectUpdate.c:53-60). In the port the owner is the control block
/// (<see cref="WeaponSlots"/>) whose counters the upkeep reads.</param>
/// <param name="slot">Block +0x54: the loop index gResetPlayerWeaponLoadout passes for a kind-13
/// slot, or 0 for the lazy allocation of gWeaponEffectUpdate.</param>
public sealed class DomeEffectBlock
{
    public DomeEffectBlock(object owner, int slot)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Owner = owner;
        Slot = slot;
    }

    /// <summary>Block +0x04.</summary>
    public object Owner { get; }

    /// <summary>Block +0x54.</summary>
    public int Slot { get; }

    /// <summary>Flags bit 0: the dome is on (gWeaponEffectUpdate.c:62-66, gUpdateDomeFieldEffect.c:270).</summary>
    public bool Active;

    /// <summary>
    /// Flags bit 2 (the word at +0x52): the armed state gWeaponEffectUpdate.c:82-88 mirrors from the
    /// dome slot's <c>+0x8A</c> reserve word while the block is on - set while that word is positive,
    /// cleared otherwise. It selects the lobe sprite and the fixed 1000 damage of
    /// gUpdateDomeFieldEffect.c:350-376, the -0x50 radius kick of :341-346 and the cleared bit 2 of
    /// the dome mesh's +0x18 byte, so it is the state of the *firing* second ammunition half.
    /// </summary>
    public bool Armed;

    /// <summary>Block +0x0C: gFrameTime + 60 of the last toggle press; a press inside the window does not toggle.</summary>
    public int ToggleDeadline;

    /// <summary>Block +0x10: ticks between two upkeep spends.</summary>
    public int Interval;

    /// <summary>Block +0x14: gFrameTime + interval of the last upkeep spend.</summary>
    public int NextSpend;

    /// <summary>
    /// Block +0x4C: the radius the spring of gUpdateDomeFieldEffect.c:202-206 expands toward. Written
    /// by the arming branch of gWeaponEffectUpdate.c:89-91 from <c>extra-&gt;low</c> (def + 0x0E).
    /// </summary>
    public int TargetRadius;

    /// <summary>
    /// Block +0x4E: the broad-phase limit of the contact walk, <c>limit = unk4E * 16</c> at
    /// gUpdateDomeFieldEffect.c:314. Written from <c>extra-&gt;high</c> (def + 0x10), raised to
    /// <c>low * 8 / 5</c> when it is below the target radius (:91).
    /// </summary>
    public int ContactLimit;

    /// <summary>
    /// Block +0x50: the base damage the contact pins into message 0xE for every candidate kind but
    /// 2, 7 and 0xF (gUpdateDomeFieldEffect.c:363-365). Written from <c>extra-&gt;other</c>
    /// (def + 0x0C).
    /// </summary>
    public int Damage;

    /// <summary>Block +0x48: the spring radius (:202-206, zeroed while unarmed at :385-388).</summary>
    public int Radius;

    /// <summary>Block +0x4A: the radius velocity of the spring (:202-206, kicked at :341-346).</summary>
    public int RadiusVelocity;
}

/// <summary>
/// D_800A22F0: the mission-scoped table of the four dome effect blocks. gInitEffectPools.c:47
/// clears it at level init, gAllocDomeEffectBlock fills the first free entry, and
/// gWeaponEffectUpdate.c:53-60 selects the first entry whose owner matches.
/// </summary>
public sealed class DomeEffectPool
{
    /// <summary>Length of D_800A22F0.</summary>
    public const int Capacity = 4;

    private readonly DomeEffectBlock?[] _blocks = new DomeEffectBlock?[Capacity];

    /// <summary>The table in index order; a null entry is free.</summary>
    public IReadOnlyList<DomeEffectBlock?> Blocks => _blocks;

    /// <summary>gInitEffectPools.c:46-48: every entry becomes free.</summary>
    public void Clear() => Array.Clear(_blocks);

    /// <summary>
    /// The entries of one owner leave the table. Retail clears the whole table at level init,
    /// right before the loadout reset of every player (gPrepareAndSubmitFrame.c:150-157); the
    /// port re-runs the loadout reset when a loadout is equipped, so the owner's entries are
    /// dropped here to keep one block per kind-13 slot instead of filling the table with
    /// duplicates of the same owner, and the entries of the other player stay.
    /// </summary>
    /// <param name="owner">The owner pointer stored at +0x04.</param>
    public void Release(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        for (int i = 0; i < Capacity; i++)
            if (ReferenceEquals(_blocks[i]?.Owner, owner)) _blocks[i] = null;
    }

    /// <summary>
    /// gAllocDomeEffectBlock (gAllocDomeEffectBlock.c:104-161): stores a new block for the owner
    /// and the slot in the first free entry and returns it, or returns null when all four
    /// entries are taken.
    /// </summary>
    /// <param name="owner">Block +0x04.</param>
    /// <param name="slot">Block +0x54.</param>
    public DomeEffectBlock? Allocate(object owner, int slot)
    {
        ArgumentNullException.ThrowIfNull(owner);
        for (int i = 0; i < Capacity; i++)
        {
            if (_blocks[i] is not null) continue;
            var block = new DomeEffectBlock(owner, slot);
            _blocks[i] = block;
            return block;
        }
        return null;
    }

    /// <summary>
    /// gWeaponEffectUpdate.c:53-60, first half: the first block of the table whose owner is
    /// <paramref name="owner"/>, whatever slot it was allocated for, or null when the owner has
    /// none.
    /// </summary>
    public DomeEffectBlock? Find(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        foreach (var block in _blocks)
            if (block is not null && ReferenceEquals(block.Owner, owner)) return block;
        return null;
    }

    /// <summary>
    /// gWeaponEffectUpdate.c:53-60 in full: the owner's first block, or a lazy allocation for
    /// slot 0 when the owner has none - the path of a loadout without a kind-13 record. Null
    /// when the table is full (the caller then fails, as gWeaponEffectUpdate returns 0).
    /// </summary>
    public DomeEffectBlock? FindOrAllocate(object owner) => Find(owner) ?? Allocate(owner, 0);
}
