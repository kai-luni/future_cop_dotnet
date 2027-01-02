using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Collision coordinate of an entity (<c>obj + 0x28 + 0x34</c>, the <c>Coord</c> record of
/// 800620D8.c:4): position <c>+0x5C/+0x60/+0x64</c>, instance radius <c>+0x68</c>, height <c>+0x6C</c>
/// and width <c>+0x6E</c>, as gInitModelInstance (func_80013AF0) fills them from frame 0 of the model.
/// </summary>
/// <param name="X">obj+0x5C.</param>
/// <param name="Y">obj+0x60.</param>
/// <param name="Z">obj+0x64.</param>
/// <param name="Radius">obj+0x68: the frame radius shifted left by four.</param>
/// <param name="Height">obj+0x6C (s16 in 800620D8.c:4).</param>
/// <param name="Width">obj+0x6E (s16 in 800620D8.c:4).</param>
public readonly record struct CollisionCoord(int X, int Y, int Z, int Radius, int Height, int Width)
{
    public ModelPartPose? PartPose { get; init; } = null;

    /// <summary>Binds the live model pose and retail coarse box center (obj+0x5C) from the instance origin (obj+0x50).</summary>
    public static CollisionCoord FromModel(int x, int y, int z, Model model, int frame = 0, int[]? basis = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var matrix = new Gte.Mat(basis ?? ModelPartPose.Identity, x, y, z);
        var pose = new ModelPartPose(model, frame, matrix);
        int cx = x, cy = y, cz = z;
        if ((uint)frame < (uint)model.FrameBounds.Count && model.FrameBounds[frame].Length >= 3)
        {
            var center = model.FrameBounds[frame];
            (cx, cy, cz) = Gte.TransformWorld(Gte.Load(matrix), center[0], center[1], center[2]);
        }
        // The three bound words follow the instance's frame: gSetModelFrame.c:70-76 rewrites radius,
        // unk44 and unk46 from frames[frame] on every frame change, so a frame past the table keeps
        // the first record (retail would read outside it).
        int record = (uint)frame < (uint)model.FrameBounds.Count ? frame : 0;
        return FromFrameBounds(cx, cy, cz, model.FrameBounds, record) with { PartPose = pose };
    }

    /// <summary>
    /// The coordinate of a model instance at a world position. func_80013AF0 reads the frame table
    /// pointer at model + 0x34 and takes <c>lh +0x14</c> &lt;&lt; 4 as the radius, <c>lhu +0x10</c> as the
    /// height and <c>lhu +0x16</c> as the width (asm func_80013AF0 at 0x80013B08-0x80013B44).
    /// func_800518A8:100-101 reads frame records at that pointer + 8, so those three are the s16
    /// words 4, 6 and 7 of the 3DBB record (<c>Model.FrameBounds[record]</c>); the instance starts on
    /// record 0 and gSetModelFrame.c:74-76 moves all three to the record of the committed frame. A
    /// model without a record binds with radius, height and width 0, like the null-model branch of
    /// func_80013AF0.
    /// </summary>
    public static CollisionCoord FromFrameBounds(int x, int y, int z, IReadOnlyList<short[]> frameBounds,
        int record = 0)
    {
        ArgumentNullException.ThrowIfNull(frameBounds);
        if ((uint)record >= (uint)frameBounds.Count || frameBounds[record].Length < 8)
            return new CollisionCoord(x, y, z, 0, 0, 0);
        var b = frameBounds[record];
        return new CollisionCoord(x, y, z, b[6] << 4, (short)(ushort)b[4], (short)(ushort)b[7]);
    }
}

/// <summary>
/// Message 14 payload (the direct-hit record of 8002AA1C.c:9-22): source word <c>+0x00</c>, damage
/// s16 <c>+0x04</c>, kind u8 <c>+0x06</c> and the attacking entity at <c>+0x08</c>.
/// </summary>
public sealed record DirectHit(uint SourceWord, short Damage, byte Kind, LiveEntity? Attacker);

/// <summary>
/// Message 9 payload of gStepEntityBaseCountdown (8002A940.c, struct Unk2A940Arg2): source word
/// <c>+0x00</c>, source entity <c>+0x08</c> and the u16 amount <c>+0x0E</c>.
/// </summary>
public sealed record AreaHit(uint SourceWord, LiveEntity? Source, ushort Amount);

/// <summary>
/// One D_8009FA58 player slot as gQueryBaseEntityField selector 5 reads it
/// (gQueryBaseEntityField.c:72-85): the +0x5C position vector (X/Y/Z at +0x5C/+0x60/+0x64) and
/// the +0x68 instance radius of <c>gPlayerEntities[slot]</c>. The level scene binds
/// <see cref="EntityWorld.PlayerEntitySlot"/> to its real player slots and their live
/// model-derived collision coordinates; a null answer is the empty slot (the solo second
/// entry), which retail dereferences anyway - see the selector-5 arm of the base handler.
/// </summary>
public readonly record struct PlayerQuerySlot(int X, int Y, int Z, int Radius);

/// <summary>
/// The entity header words the damage and retirement chain reads and writes, with the shared base
/// handler gEntityBaseHandler (func_8002AD58) for the messages of that chain.
/// </summary>
public abstract class LiveEntity
{
    /// <summary>obj+0x24 bit: hits are ignored (8002AA1C.c:87).</summary>
    public const uint IgnoreHitsFlag = 0x80;

    /// <summary>obj+0x24 bit set by a hit (8002AA1C.c:101, 8002A940.c) and cleared by the cull (8004DF28.c:143).</summary>
    public const uint DamagedFlag = 0x2000000;

    /// <summary>obj+0x24 bit: already retired, set with 0x10 by gRetireEntityBase (8002A810.c:101-105).</summary>
    public const uint RetiredFlag = 0x01000000;

    /// <summary>obj+0x24 bits gRetireEntityBase sets (8002A810.c:105).</summary>
    public const uint RetireFlags = 0x01000010;

    /// <summary>obj+0x24 bit set by the level reset before it retires an entity (8004CCDC.c:53).</summary>
    public const uint ResetFlag = 0x4000000;

    /// <summary>obj+0x24 bit: skip the retire script notification (8004D958.c:53).</summary>
    public const uint NoRetireScriptFlag = 0x8000000;

    /// <summary>obj+0x24 bit of an entity spawned by gSpawnTargetableEntityId (8004D4F8.c:59).</summary>
    public const uint SpawnedUnitFlag = 0x10000000;

    /// <summary>obj+0x24 bit: the quartile latch for slot spawns (8003BA50.c, 8004CE04.c:61-63).</summary>
    public const uint QuartileFlag = 0x4000;

    /// <summary>obj+0x24 bit that keeps the entity out of slot bookkeeping (8002AA1C.c:123, 8002A940.c).</summary>
    public const uint SelfPositionedFlag = 0x40000;

    /// <summary>obj+0x24 bit: always in the active list (8004DF28.c:142).</summary>
    public const uint AlwaysActiveFlag = 8;

    /// <summary>obj+0x24 bit: messages 10 gate each collision pair (800623FC.c, 8002C584.c:299-301).</summary>
    public const uint PairGateFlag = 0x800000;

    /// <summary>obj+0x08: the runtime id (<c>++D_8009F7A0</c>, 8004D444.c); 0 once retired (8004D958.c:59).</summary>
    public int RuntimeId { get; internal set; }

    /// <summary>obj+0x14 (u16): the record id.</summary>
    public abstract int RecordId { get; }

    /// <summary>obj+0x16: the dispatch type byte.</summary>
    public abstract int DispatchType { get; }

    /// <summary>obj+0x19: the low nibble is the slot column, bits 3.. hold the hit kind (8002AA1C.c:106-111).</summary>
    public byte Flags19 { get; set; }

    /// <summary>obj+0x1A (s16): the contact damage another entity takes from this one (8002AA1C.c:95).</summary>
    public short Word1A { get; set; }

    /// <summary>obj+0x78 (s32): the projectile flight axis x. gInitKind15Projectile.c:147-152 copies
    /// the spawn direction to unk78 and normalizes it (16.16); only a type-2 entity carries it.
    /// gRetireEntityBase (8002A810.c:119,124) lends it to the retire record's +0x04.</summary>
    public int Word78 { get; set; }

    /// <summary>obj+0x7C (s32): the projectile flight axis y; the retire record's +0x08 (8002A810.c:118,120).</summary>
    public int Word7C { get; set; }

    /// <summary>obj+0x80 (s32): the projectile flight axis z; the retire record's +0x0C (8002A810.c:121).</summary>
    public int Word80 { get; set; }

    /// <summary>obj+0x1C (s16): health; below 0 the frame sweep sends message 4 (8004CE04.c:59-60).</summary>
    public virtual short Health { get; set; }

    /// <summary>obj+0x1E (s16): the spawn health (8002A5F4.c:134), the range of the quartile index.</summary>
    public short MaxHealth { get; set; }

    /// <summary>obj+0x20: the slot index into D_800A0C70 (8002A5F4.c:127).</summary>
    public byte SlotIndex { get; set; }

    /// <summary>obj+0x17: the group byte gSendCommandByGroup matches (8004DD68.c:43); the 0x42 arm of the entry pass writes it (8004CECC.c:145-147).</summary>
    public byte Group17 { get; set; }

    /// <summary>obj+0x18: the team byte gSendCommandByTeam matches (8004DDF4.c:43); the 0x43 arm of the entry pass writes it (8004CECC.c:148-150).</summary>
    public byte Team18 { get; set; }

    /// <summary>obj+0x21: written by the 0x39 arm of the entry pass (8004CECC.c:83-89).</summary>
    public byte Word21 { get; set; }

    /// <summary>
    /// obj+0x23: the radar blip kind byte. Both retail radar walks read it live: the production HUD
    /// walk func_8004EDC8 (gDrawTargetMarkers.c:73, asm main.s:73933) gates on it and forwards it to
    /// func_8005B088, and the map-screen walk func_8004ED18 (gDrawMapRadarBlips.c:44) gates on it
    /// before func_80065834. Seeded from tACT +0x1E by gInitEntityBase (8002A5F4.c:132) and written
    /// by the 0x3E arm of the entry pass (8004CECC.c:111-113).
    /// </summary>
    public byte Word23 { get; set; }

    /// <summary>obj+0x24: the flag word.</summary>
    public uint Flags { get; internal set; }

    /// <summary>obj+0x8C: who dealt the lethal hit (8002AA1C.c:114-121, 8002A940.c).</summary>
    public uint SourceUnitWord { get; set; }

    /// <summary>
    /// obj+0x92: the low byte of the model UV offset gSubmitModelWithUvOffset applies
    /// (gInitEntityBase.c:116, gSubmitModelWithUvOffset.c:63-67). The 0x44 arm zeroes it and mirrors it
    /// onto the children of kinds 1/20/28 (8004CECC.c:151-174).
    /// </summary>
    public byte Uv92 { get; set; }

    /// <summary>obj+0x93: the high byte of the model UV offset; the 0x44 arm writes the argument (8004CECC.c:151-174).</summary>
    public byte Uv93 { get; set; }

    /// <summary>
    /// Packed 16-bit model UV offset <c>(Uv93 &lt;&lt; 8) | Uv92</c> passed to
    /// <c>gSetModelUvOffset(+0x92, +0x93)</c> when the high half of obj+0x90 is non-zero
    /// (<c>gSubmitModelWithUvOffset.c:62-64</c>, <c>gSetModelUvOffset.c:39</c>).
    /// </summary>
    public ushort ModelUvOffset => (ushort)((Uv93 << 8) | Uv92);

    /// <summary>obj+0x94: the damage script, an RPNS offset (8002A5F4.c:108; 8002AA1C.c:128-130).</summary>
    public int DamageScript { get; set; }

    /// <summary>obj+0x98: the retire script, an RPNS offset (8002A5F4.c:109; 8004D958.c:53-55).</summary>
    public int RetireScript { get; set; }

    /// <summary>
    /// obj+0x9C: the frame script, an RPNS offset - the third word of the spawn offset triple
    /// gInitEntityBase copies to +0x94..+0x9C (gInitEntityBase.c:70,108-110). gRunEntityScript
    /// (func_8004DEE0, gRunEntityScript.c:37-42) runs it per frame on the cull-selected entity;
    /// Its bytecode is run by the proximity cull through LevelScene.RunFrameEntityScript.
    /// </summary>
    public int FrameScript { get; set; }

    /// <summary>
    /// obj+0xDC: the linked child of a kind-1 entity, which the propagation arms of the entry pass
    /// reach (8004CECC.c:154-174, :190-205): the player's <see cref="PlayerCompanionEntity"/>.
    /// </summary>
    public LiveEntity? ChildDC { get; set; }

    /// <summary>
    /// obj+0x158..+0x167: the four child slots (obj+0xE0 + 0x78) of a kind-20 or kind-28 entity, which
    /// the propagation arms of the entry pass walk one pointer at a time (8004CECC.c:129-140,
    /// :159-170, :195-202). No class of this port links them yet.
    /// </summary>
    public LiveEntity?[] Children { get; } = new LiveEntity?[4];

    /// <summary>The collision coordinate, or null when the entity takes no part in pair collisions.</summary>
    public CollisionCoord? Coord { get; set; }

    /// <summary>
    /// obj+0x5C as its two consumers read it: the projectile pair pass (800620D8.c:45-94) and the
    /// banded radial walk, whose band test takes the record's y and radius
    /// (gApplyRadialContactDamage.c:203-205). Retail keeps one field: the mover writes the live matrix
    /// applied to the selected 3DBB frame centre (gUpdateHoverEnemy.c:381-384). The port keeps
    /// <see cref="Coord"/> on the origin-based record, so a moving target answers both consumers with
    /// the transformed centre here; every other entity takes the same record for both.
    /// </summary>
    public virtual CollisionCoord? PairCoord => Coord;

    /// <summary>obj+0x50 / +0x58: the position the active-list cull measures (8004DF28.c:119-129).</summary>
    public abstract (int X, int Z) GroundPosition { get; }

    /// <summary>obj+0x50, the x word of the position vector.</summary>
    public virtual int Word50 => GroundPosition.X;

    /// <summary>
    /// obj+0x54, the y word of the position vector: gInitEntityBase.c:159 copies the spawn source's
    /// position triple and the class initializers and movers rewrite it. Every class of the port
    /// that carries the position vector overrides this.
    /// </summary>
    public virtual int Word54 => 0;

    /// <summary>obj+0x58, the z word of the position vector.</summary>
    public virtual int Word58 => GroundPosition.Z;

    /// <summary>
    /// obj+0x84, the speed word. gInitEntityBase.c:164 stores 0 for every entity (asm 0x8002A7E4),
    /// and the only entity writers after it are the rail mover (gStepPathMover.c:183,
    /// gResolveRailMoverContact.c, gUpdateType26Actor.c), the hover flyer (gInitHoverEnemy.c:233),
    /// the player locomotion (gTickOnFootPhysics.c:912, gTickHoverPhysics.c:498), the projectiles
    /// (gProjectileInit.c:198 and their movers) and the unported type-27 actor (gSetActorMode.c:134).
    /// Those classes override this; for every other class 0 is the retail word.
    /// </summary>
    public virtual int Word84 => 0;

    /// <summary>
    /// obj+0x5C..+0x68 as gQueryBaseEntityField selector 5 reads it, for every entity. gInitEntityBase
    /// seeds +0x5C with the source position (gInitEntityBase.c:160) and a model-less instance has
    /// radius 0 (gInitModelInstance.c); the class initializers then store the transformed frame
    /// centre. <see cref="PairCoord"/> is the same field for the collision passes, which the port
    /// takes an entity out of by answering null there.
    /// </summary>
    public virtual CollisionCoord QueryCoord =>
        PairCoord ?? Coord ?? new CollisionCoord(Word50, Word54, Word58, 0, 0, 0);

    /// <summary>
    /// The team and group bytes of gInitEntityBase.c:118,120: source +0x1C to obj+0x18 and +0x1D to
    /// obj+0x17, for every entity whose message 2 runs the base create. Each is one byte in retail:
    /// the 0x42/0x43 command arms (gDispatchQueuedEntityCommands.c:145-150) and the outpost capture
    /// (gTryCaptureObjective.c) overwrite it, so the class views read the live byte.
    /// </summary>
    protected void SeedTeamAndGroup(EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Team18 = unchecked((byte)record.Team);
        Group17 = unchecked((byte)record.U8(0x1D));
    }

    /// <summary>obj+0x04: the retail address of the message handler (<see cref="RetailEntityHandler"/>).</summary>
    public virtual uint HandlerAddress => RetailEntityHandler.AddressOf(this);

    /// <summary>
    /// obj+0x88: the nearest entity with flag 0x2000 the pair sweep found without a hit
    /// (gTestEntityPairCollision.c:102-105), handed to message 13 and cleared by gDispatchEntityMsg0D.c:49-54.
    /// </summary>
    public LiveEntity? Closest88 { get; internal set; }

    /// <summary>obj+0x90 (s16): the distance to <see cref="Closest88"/> &gt;&gt; 8; 0x7F00 without one (gInitEntityBase.c:166).</summary>
    public short Distance90 { get; internal set; } = NoClosestDistance;

    /// <summary>The +0x90 word of an entity without a closest partner.</summary>
    public const short NoClosestDistance = 0x7F00;

    /// <summary>The rail block at obj+0xDC of an entity that carries flag 0x80000000, else null.</summary>
    internal virtual RailPathMover? ContactRail => null;

    /// <summary>The entity's message handler (the function pointer at obj+0x04).</summary>
    public abstract int HandleMessage(int message, EntityWorld world, object? data);

    /// <summary>Called after the sweep unlinked the entity, where retail frees it (8004D598.c:66).</summary>
    protected internal virtual void OnFreed()
    {
    }

    /// <summary>
    /// gEntityBaseHandler (8002AD58.c:75-111) for the messages of the damage and retirement chain:
    /// 4 retires (:88-89), 5/6/7/8/13 return 0 (:90-95), 9 steps the countdown damage (:96-97), 11/14
    /// apply a hit (:98-100), 12 reads the header fields (:101-102), 10/16 return 1 (:103-105) and
    /// every other message returns -1 (:108-109). Spawn (2), draw (3) and the heading (15) are not
    /// routed here: the port's own classes build and draw the entity.
    /// </summary>
    public static int BaseHandler(int message, LiveEntity entity, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case 4: return RetireBase(entity, world, true, true);
            case 5: case 6: case 7: case 8: case 13: return 0;
            case 9: return data is AreaHit area ? StepCountdown(entity, world, area) : 0;
            case 11: case 14: return ApplyBaseDamage(message, entity, world, data);
            case 12: return QueryBaseField(entity, world, data);                     // :101-102
            case 10: case 16: return 1;
            default: return -1;
        }
    }

    /// <summary>
    /// gQueryBaseEntityField (<c>func_8002AB8C</c>, gQueryBaseEntityField.c:61-94), the message-12
    /// field query of the base handler. Selector 0 sign-extends the s16 health at +0x1C (:62-63),
    /// 1/2/3/4 read the s32 words at +0x50/+0x54/+0x58/+0x84 (:64-71, the asm cases at
    /// 0x8002ABDC-0x8002AC08), 7 and 8 read the unsigned group/team bytes at +0x17/+0x18 (:86-89),
    /// and an unsupported selector returns 0 (:90-93, case 6/9/default). Selector 5 is the
    /// two-player surface distance of :72-85. The reads have no side effects (:48-49).
    /// </summary>
    private static int QueryBaseField(LiveEntity entity, EntityWorld world, object? data)
    {
        if (data is not int selector) return 0;
        switch (selector)
        {
            case 0: return entity.Health;      // :62-63, s16 +0x1C sign-extended
            case 1: return entity.Word50;      // :64-65, s32 +0x50
            case 2: return entity.Word54;      // :66-67, s32 +0x54
            case 3: return entity.Word58;      // :68-69, s32 +0x58
            case 4: return entity.Word84;      // :70-71, s32 +0x84
            case 5: return QueryPlayerSurfaceGap(entity, world); // :72-85
            case 7: return entity.Group17;     // :86-87, u8 +0x17
            case 8: return entity.Team18;      // :88-89, u8 +0x18
            default: return 0;                 // :90-93
        }
    }

    /// <summary>
    /// The selector-5 arm of gQueryBaseEntityField (gQueryBaseEntityField.c:72-85, asm
    /// func_8002AB8C at 0x8002AC0C-0x8002AC74): for both entries of D_8009FA58 the distance
    /// func_8001A4E8 (gApproximateDistance3, <see cref="ShotMotion.OctagonalDistance"/>) between
    /// the object's +0x5C vector and the player's +0x5C vector, minus both +0x68 radii, keeps the
    /// minimum (:77-81, strict less-than, so a tie keeps the earlier slot), and the result is
    /// returned with its sign cleared - <c>min - ((min &gt;&gt; 31) &amp; min)</c> (:83), which is
    /// <c>max(min, 0)</c>: an overlapping (negative) gap answers 0.
    /// </summary>
    /// <remarks>
    /// Retail dereferences both gPlayerEntities entries unconditionally (asm 0x8002AC20-0x8002AC64:
    /// <c>lw $a1, 0($s0)</c> then <c>addiu $a1, $a1, 0x5C</c> with no null check). In a solo
    /// session the second entry is null - gRetireAndFreeAllEntities (func_8004CCDC) clears both
    /// slots and only gInitPlayerUnit (func_800579D4) writes the slot of a spawned player unit,
    /// one per solo session - so a solo selector-5 query reads the words at absolute addresses
    /// 0x5C..0x64 and 0x68 of the null page. The kernel owns that page: the psx-spx memory map gives
    /// 0x60 = 2 (RAM megabytes), 0x64 = 0 and 0x68 = 0xFF, but documents no value for 0x5C, the last
    /// word of the unused debug-break vector, and the game writes none (its only absolute low stores
    /// are 0x80..0x8C, asm func_80077340). The x of that phantom player is therefore unknown. No
    /// shipped script issues selector 5 (pkg-1229 census), so the port refuses the read instead of
    /// inventing a value: an empty slot throws.
    /// </remarks>
    private static int QueryPlayerSurfaceGap(LiveEntity entity, EntityWorld world)
    {
        var coord = entity.QueryCoord;
        int[] self = { coord.X, coord.Y, coord.Z };
        int selfRadius = coord.Radius;
        int min = int.MaxValue;                                        // :73
        for (int slot = 0; slot < 2; slot++)                           // :74-82, two iterations
        {
            PlayerQuerySlot? player = world.PlayerEntitySlot?.Invoke(slot);
            if (player is null)
                throw new InvalidOperationException(
                    "gQueryBaseEntityField selector 5 dereferences both D_8009FA58 entries "
                    + "unconditionally (asm func_8002AB8C at 0x8002AC20-0x8002AC64); slot "
                    + slot + " is empty, which retail reads through the null pointer (absolute "
                    + "0x5C/0x68) - contents outside the port's evidence, no shipped script "
                    + "reaches this (todo 344 census).");
            int[] other = { player.Value.X, player.Value.Y, player.Value.Z };
            int dist = unchecked(ShotMotion.OctagonalDistance(self, other)
                - (selfRadius + player.Value.Radius));                 // :77-78
            if (dist < min)                                            // :79-81
                min = dist;
        }
        return min - ((min >> 31) & min);                              // :83, sign cleared
    }

    /// <summary>
    /// gApplyEntityBaseDamage (8002AA1C.c:79-134). Message 14 reads the <see cref="DirectHit"/> record,
    /// message 11 reads the other entity's +0x1A, +0x14 and +0x08 (the <c>Unk2AA1CHit</c> layout laid
    /// over the colliding entity by 800620D8.c:99-100).
    /// </summary>
    public static int ApplyBaseDamage(int message, LiveEntity entity, EntityWorld world, object? hit)
    {
        if ((entity.Flags & IgnoreHitsFlag) != 0) return 0;                       // :87-89
        int amount;
        uint source;
        var direct = hit as DirectHit;
        var other = hit as LiveEntity;
        if (message == 0xE)
        {
            if (direct is null) return 0;
            amount = direct.Damage;                                               // :92
            source = direct.SourceWord;                                           // :93
        }
        else
        {
            if (other is null) return 0;
            amount = other.Word1A;                                                // :95
            source = (uint)(other.RecordId & 0xFFFF);                             // :96
        }
        source &= 0x7FFF;                                                         // :98
        if (amount <= 0) return 0;                                                // :100

        entity.Flags |= DamagedFlag;                                              // :101
        int oldHealth = entity.Health;                                            // :102
        entity.Health = unchecked((short)(entity.Health - amount));               // :103
        if (message == 0xE)
        {
            int kind = direct!.Kind;                                              // :106
            if (kind >= 2) entity.Flags19 = (byte)(entity.Flags19 | ((kind << 3) & 0x7F0)); // :107-108
        }
        else
        {
            entity.Flags19 &= 0xF;                                                // :111
        }

        if (entity.Health < 0)                                                    // :114
        {
            if (message == 0xE)
            {
                if (direct!.Attacker is { } attacker)                             // :116
                    entity.SourceUnitWord = (uint)attacker.RuntimeId | 0x40000000; // :117
            }
            else
            {
                entity.SourceUnitWord = (uint)other!.RuntimeId;                   // :120, from.source = +0x08
            }
        }
        else if (entity.SlotIndex != 0 && (entity.Flags & SelfPositionedFlag) == 0) // :123
        {
            FlagQuartileChange(entity, world, oldHealth);                         // :124
        }

        if (entity.DamageScript != 0)                                             // :128
            world.OnScript?.Invoke(entity, entity.DamageScript, entity.Health < 0 ? 1 : 0, (int)source); // :129
        return 0;
    }

    /// <summary>gStepEntityBaseCountdown (func_8002A940): the message-9 damage, without the 0x80 guard.</summary>
    public static int StepCountdown(LiveEntity entity, EntityWorld world, AreaHit hit)
    {
        int delta = hit.Amount;                                                   // delta = arg->unk0E
        if (delta <= 0) return delta;
        int previous = entity.Health;
        entity.Health = unchecked((short)((ushort)entity.Health - delta));        // (u16)unk1C - delta
        if (entity.Health < 0)
        {
            if (hit.Source is { } source) entity.SourceUnitWord = (uint)source.RuntimeId; // arg->unk08->unk08
        }
        else if (entity.SlotIndex != 0 && (entity.Flags & SelfPositionedFlag) == 0)
        {
            FlagQuartileChange(entity, world, previous);
        }
        entity.Flags |= DamagedFlag;
        if (entity.DamageScript != 0)
            world.OnScript?.Invoke(entity, entity.DamageScript, entity.Health < 0 ? 1 : 0, (int)(hit.SourceWord & 0x7FFF));
        return delta;
    }

    /// <summary>gQuarterIndex (8003B65C.c): which quarter of <paramref name="range"/> holds <paramref name="value"/>.</summary>
    public static int QuarterIndex(int value, int range)
    {
        if (value <= range >> 2) return 0;
        if (value < range >> 1) return 1;
        if (value < (range * 3) >> 2) return 2;
        return 3;
    }

    /// <summary>
    /// gFlagQuartileChange (8003BA50.c): sets <see cref="QuartileFlag"/> when the health crossed a
    /// quarter of <see cref="MaxHealth"/> and the slot has a descriptor in D_800A0C70.
    /// </summary>
    public static void FlagQuartileChange(LiveEntity entity, EntityWorld world, int value)
    {
        if (entity.Health < 0) return;
        int previous = QuarterIndex(value, entity.MaxHealth);
        int current = QuarterIndex(entity.Health, entity.MaxHealth);
        if (world.HasSlotDescriptor?.Invoke(entity.SlotIndex) == true && current != previous)
            entity.Flags |= QuartileFlag;
    }

    /// <summary>
    /// gRetireEntityBase (8002A810.c:91-144): the message-4 retire. Returns 0 when the entity was
    /// already retired, otherwise 1.
    /// </summary>
    public static int RetireBase(LiveEntity entity, EntityWorld world, bool retire, bool footprint)
    {
        if ((entity.Flags & RetiredFlag) != 0) return 0;                          // :101-103
        entity.Flags |= RetireFlags;                                              // :105
        LiveEntity? owner = entity.SourceUnitWord != 0
            ? world.FindUnitById((int)(entity.SourceUnitWord & 0x3FFFFFFF))        // :107-110
            : null;
        if (entity.SlotIndex != 0)                                                // :112
        {
            // :113-127: only a type-2 owner (a projectile) lends its +0x78..+0x80 and +0x1A words;
            // a2 stays null otherwise (:113). Build the stack record the C forwards as arg2.
            var record = owner is { DispatchType: 2 } ? RetireOwnerRecord.FromOwner(owner) : null;
            if (footprint)                                                        // :128
                world.OnRetireFootprint?.Invoke(entity, record, (entity.Flags19 >> 3) & 0x1E); // :131-132, mode 2
        }
        // :136-138 (+0x74 -> func_80031690) is not modelled: no ported entity carries a +0x74 block.
        if (retire) Retire(entity, world);                                        // :140-142
        return 1;
    }

    /// <summary>
    /// gRetireEntity (8004D958.c:48-60): notifies the retire script and clears the runtime id. The
    /// looping-sound stop of :56-58 has no counterpart: the port allocates no positional channels.
    /// </summary>
    public static void Retire(LiveEntity entity, EntityWorld world)
    {
        if (entity.RuntimeId == 0) return;                                        // :50-52
        if ((entity.Flags & NoRetireScriptFlag) == 0 && entity.RetireScript != 0)  // :53
            world.OnScript?.Invoke(entity, entity.RetireScript, (int)(((entity.Flags >> 26) ^ 1) & 1), -1); // :54
        entity.RuntimeId = 0;                                                     // :59
    }
}

/// <summary>
/// The message-4 blast words of the direct-shot projectile (func_80036624:164-174), as func_80035904
/// copies them from the spawn block of 8005E47C.c:99-108: the radius word <c>+0xD0</c>
/// (args + 0x44 = def + 0x0E &lt;&lt; 4, then <c>&gt;&gt; 8</c>), the leash <c>+0xA6</c>
/// (args + 0x3C = def + 0x16 &lt;&lt; 4, then <c>&gt;&gt; 8</c>), the spawn words
/// <c>+0xA0/+0xA2/+0xA4</c> (the muzzle <c>&gt;&gt; 8</c>, s16) and bit 0 of <c>+0xE4</c>
/// (args + 0x54 bit 0, set from bit 1 of the definition's flags byte).
/// </summary>
/// <param name="RadiusWord">+0xD0 (s16): the blast radius <c>&lt;&lt; 8</c>; a non-positive word means
/// the projectile does not blast at all.</param>
/// <param name="ScaleRadius">+0xA6 (s16): the leash radius the distance scaling divides by.</param>
/// <param name="ScaleByDistance">+0xE4 bit 0: drop the amount by the distance from the spawn words.</param>
/// <param name="HomeX">+0xA0 (s16): the spawn position x &gt;&gt; 8.</param>
/// <param name="HomeY">+0xA2 (s16): the spawn position y &gt;&gt; 8.</param>
/// <param name="HomeZ">+0xA4 (s16): the spawn position z &gt;&gt; 8.</param>
public readonly record struct ProjectileBlast(short RadiusWord, short ScaleRadius, bool ScaleByDistance,
    short HomeX, short HomeY, short HomeZ)
{
    /// <summary>A projectile without a blast: every word zero, which fails the +0xD0 gate.</summary>
    public static ProjectileBlast None => default;

    /// <summary>
    /// The spawn words func_80035904 stores for a direct shot fired at <paramref name="x"/>,
    /// <paramref name="y"/>, <paramref name="z"/> (the muzzle): the two shifted definition words and
    /// the spawn position, as above.
    /// </summary>
    public static ProjectileBlast FromDefinition(ShotDefinition definition, int x, int y, int z)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new ProjectileBlast(
            unchecked((short)((definition.DamageWord << 4) >> 8)),
            unchecked((short)((definition.ArcWord << 4) >> 8)),
            (definition.Flags & 2) != 0,
            unchecked((short)(x >> 8)), unchecked((short)(y >> 8)), unchecked((short)(z >> 8)));
    }
}

/// <summary>
/// The type-2 owner record gRetireEntityBase builds on its stack (Unk8002A810Local,
/// 8002A810.c:19-29) and forwards as arg2 of gSpawnEntitySlotTypes (func_8003B898, 8002A810.c:131).
/// Filled at 8002A810.c:117-125 only for a type-2 owner: <c>+0x49</c> = the owner type (2),
/// <c>+0x04/+0x08/+0x0C</c> = owner <c>+0x78/+0x7C/+0x80</c> (the projectile flight axis) and
/// <c>+0x40</c> = owner <c>+0x1A</c> (contact damage). A non-type-2 or missing owner passes null
/// (8002A810.c:113 <c>a2 = 0</c>). gSpawnTypeAtOwner (func_800402DC) hands it to gCreateModelNode as
/// parent and to gSpawnObjectFromTable (func_8003E984) as arg3, reaching the object's func24 init.
/// </summary>
public sealed class RetireOwnerRecord
{
    /// <summary>+0x49 (u8): the owner dispatch type, 2 for the projectile that lends the record.</summary>
    public byte Word49 { get; init; }

    /// <summary>+0x04 (s32): owner +0x78, the flight axis x.</summary>
    public int Word04 { get; init; }

    /// <summary>+0x08 (s32): owner +0x7C, the flight axis y.</summary>
    public int Word08 { get; init; }

    /// <summary>+0x0C (s32): owner +0x80, the flight axis z.</summary>
    public int Word0C { get; init; }

    /// <summary>+0x40 (s16): owner +0x1A, the contact damage.</summary>
    public short Word40 { get; init; }

    /// <summary>
    /// Builds the record from a type-2 owner exactly as 8002A810.c:117-125: the type byte, the three
    /// flight-axis words and the contact damage. The caller gates on <c>DispatchType == 2</c>.
    /// </summary>
    public static RetireOwnerRecord FromOwner(LiveEntity owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new RetireOwnerRecord
        {
            Word49 = (byte)owner.DispatchType,                  // :117 local.unk49 = type
            Word08 = owner.Word7C,                              // :118,120
            Word0C = owner.Word80,                              // :121
            Word40 = owner.Word1A,                              // :122,125
            Word04 = owner.Word78,                              // :119,124
        };
    }
}

/// <summary>
/// The player projectile as the collision pass sees it: a type-2 entity (gSpawnDirectShot,
/// 8005E47C.c) whose handler func_80036624 answers messages 4, 5 and 11. The port's shots live in
/// <c>LevelWeapons</c>; a shot becomes this entity when it touches an entity of the
/// <see cref="EntityWorld"/>, which is the only moment retail reads it.
/// </summary>
public sealed class ProjectileContact : LiveEntity
{
    private readonly int _recordId;
    private readonly int _y;
    private readonly (int X, int Z) _position;
    private readonly int _blastSourceId;
    private LiveEntity? BlastSource { get; set; }

    /// <param name="shooterRecordId">The firing entity's +0x14: args.flags = ent-&gt;unk14 | 0x8000 (8005E47C.c:73), stored to +0x14 by 8002A5F4.c:119.</param>
    /// <param name="damage">Weapon obj+0x00: args.unk1A (8005E47C.c:101), copied to +0x1A by 8002A5F4.c:131 and again by 80035904.c:209.</param>
    /// <param name="slotIndex">Weapon obj+0x0E: args.unk4C (8005E47C.c:106), copied to +0x20 by 80035904.c:180.</param>
    /// <param name="x">Projectile position x (obj+0x50).</param>
    /// <param name="z">Projectile position z (obj+0x58), the ground position the cull and the blast use.</param>
    /// <param name="y">Projectile position y (obj+0x54); only the message-4 blast centre reads it.</param>
    /// <param name="blast">The message-4 blast words; <see cref="ProjectileBlast.None"/> for a shot without one.</param>
    /// <param name="flightAxis">The normalized 16.16 flight direction (obj+0x78/+0x7C/+0x80) the shot
    /// flies along; gInitKind15Projectile.c:147-152 stores it to unk78. The retire record lends these
    /// words (8002A810.c:118-124). Null leaves them zero.</param>
    /// <param name="fromCompanion">
    /// True when the firing entity is a type-0x12 companion (<c>gWeaponFireDispatch.c:231</c> passes
    /// <c>owner-&gt;unkDC</c>): <c>gSpawnDirectShot.c:73-74</c> sets bit <c>0x4000</c> alongside
    /// <c>0x8000</c> on <c>+0x14</c> (<c>&amp; 0x3FFF</c> still equals the owner tag).
    /// </param>
    /// <param name="blastSource">Spawn-time +0xC8 linked source, if represented.</param>
    /// <param name="blastSourceId">Its +0xCC runtime-id snapshot from projectile creation.</param>
    public ProjectileContact(int shooterRecordId, short damage, byte slotIndex, int x, int z,
        int y = 0, ProjectileBlast blast = default, int[]? flightAxis = null, bool fromCompanion = false,
        LiveEntity? blastSource = null, int blastSourceId = 0)
    {
        BlastSource = blastSource;
        _blastSourceId = blastSourceId;
        _recordId = (shooterRecordId | 0x8000 | (fromCompanion ? 0x4000 : 0)) & 0xFFFF;
        Word1A = damage;
        SlotIndex = slotIndex;
        Health = MaxHealth = SpawnHealth;
        _y = y;
        Blast = blast;
        _position = (x, z);
        if (flightAxis is { Length: >= 3 })
        {
            Word78 = flightAxis[0];
            Word7C = flightAxis[1];
            Word80 = flightAxis[2];
        }
        // args.unk14 = flags | 8 (8005E47C.c:85) and 80035904.c:239 adds 0x800002.
        Flags = 0x800002 | AlwaysActiveFlag;
    }

    /// <inheritdoc/>
    public override int RecordId => _recordId;

    /// <summary>Entity type 2 (8005E47C.c: args.kind = 2).</summary>
    public override int DispatchType => 2;

    /// <summary>
    /// args.unk18 of the direct and lob spawners (gSpawnDirectShot.c:91, gSpawnLobShot.c), the spawn
    /// health. The two kind-0xF spawners pass their own words.
    /// </summary>
    public const short SpawnHealth = 0x28;

    /// <summary>
    /// obj+0x18, the shooter's team byte (gSpawnDirectShot.c:77 <c>args.unk1C = ent-&gt;unk18</c>),
    /// compared for type-2 pairs (gHandleDirectShotProjectile.c:141).
    /// </summary>
    public byte Kind { get => Team18; init => Team18 = value; }

    /// <summary>
    /// obj+0x84: the projectile's speed scale (gProjectileInit.c:198, the kind-7/15 movers store
    /// <c>length(velocity) / 300</c>, gStepProjectileMotion.c:264).
    /// </summary>
    public int Speed { get; init; }

    /// <inheritdoc/>
    public override int Word84 => Speed;

    /// <summary>
    /// obj+0x5C/+0x68 of the projectile's model instance. Kept apart from <see cref="LiveEntity.Coord"/>:
    /// the port runs the projectile's own pair pass before it is spawned and it must not join another.
    /// </summary>
    public CollisionCoord? InstanceCoord { get; init; }

    /// <inheritdoc/>
    public override CollisionCoord QueryCoord => InstanceCoord ?? base.QueryCoord;

    /// <summary>obj+0x50/+0x54/+0x58: the position the message-4 blast is centred on.</summary>
    public (int X, int Y, int Z) Position => (_position.X, _y, _position.Z);

    /// <summary>The message-4 blast words of func_80036624:164-174 (see <see cref="ProjectileBlast"/>).</summary>
    public ProjectileBlast Blast { get; }

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => _position;

    /// <inheritdoc/>
    public override int Word54 => _y;

    /// <summary>
    /// func_80036624 for the chain's messages. Message 11 sets the health to -1 so the next frame
    /// sweep retires the projectile (80036624.c:155-156); the penetrating class 0x15 of :146-154 is
    /// not modelled. Message 4 runs the radial blast of :164-174 and retires through the base handler
    /// (:175, :179). Message 5 returns 0 (:176-177).
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        switch (message)
        {
            case 6:
                // gGuidedProjectileUpdate.c:348-351 clears a recycled +0xC8 link before message 4.
                if (BlastSource is { } source && source.RuntimeId != _blastSourceId) BlastSource = null;
                return BaseHandler(message, this, world, data);
            case 11:
                Health = -1;
                return 0;
            case 5:
                return 0;
            case 4:
                FireBlast(world);
                return BaseHandler(message, this, world, data);
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// The radial blast of a projectile impact (func_80036624:164-174): with a positive <c>+0xD0</c>
    /// radius word the amount starts at the <c>+0x1A</c> damage and, when bit 0 of <c>+0xE4</c> is set,
    /// drops by <c>((len &lt;&lt; 2) &gt;&gt; 8) * damage / +0xA6</c>; len is the length of the vector from
    /// the spawn words <c>+0xA0/+0xA2/+0xA4</c> back to the current position. A positive amount calls
    /// gApplyRadialContactDamage at the projectile position with <c>+0xD0 &lt;&lt; 8</c> as the radius.
    /// </summary>
    /// <remarks>
    /// arg3 (<c>+0xC8</c>) is the spawn-time shooter, cleared by the message-6 id check;
    /// func_800410BC uses its own <c>+0x14</c> when present and 0 when null.
    /// </remarks>
    private void FireBlast(EntityWorld world)
    {
        if (Blast.RadiusWord <= 0) return;                                    // :164-165
        int amount = Word1A;
        if (Blast.ScaleByDistance)                                            // :166-169
        {
            if (Blast.ScaleRadius == 0)
                throw new InvalidOperationException("func_80036624 divides by the zero leash word +0xA6");
            var (x, y, z) = Position;
            int vx = unchecked((Blast.HomeX << 8) - x);
            int vy = unchecked((Blast.HomeY << 8) - y);
            int vz = unchecked((Blast.HomeZ << 8) - z);
            int length = MechMath.Sqrt12(MechMath.SumSquares3(vx, vy, vz));
            int scaled = unchecked(((length << 2) >> 8) * Word1A) / Blast.ScaleRadius;
            // :171-172: the multiply keeps the signed +0x1A, the subtraction reads it as u16.
            amount = unchecked((short)((ushort)Word1A - scaled));
        }
        if (amount > 0)                                                       // :173-174
            RadialContactDamage.Apply(world, new[] { Position.X, Position.Y, Position.Z }, amount,
                unchecked(Blast.RadiusWord << 8), unchecked((uint)(BlastSource?.RecordId ?? 0)), BlastSource);
    }
}

/// <summary>
/// The entity list D_8009FA40 with its active subset D_800A8F90 and the frame stages of the solo
/// session (800271A4.c:178-212) that carry an entity from a lethal hit to message 5: the cull, the
/// deferred updates that send message 4, the retirement sweep that sends message 5, and the level
/// reset that retires everything without scoring.
/// </summary>
public sealed class EntityWorld
{
    /// <summary>The 2D distance below which the cull keeps an entity active (8004DF28.c:101,142).</summary>
    public const int ActiveRange = 0x38000;

    private readonly List<LiveEntity> _units = new();
    private readonly List<LiveEntity> _active = new();

    /// <summary>D_8009FA40 in list order.</summary>
    public IReadOnlyList<LiveEntity> Units => _units;

    /// <summary>D_800A8F90: the entities the last <see cref="CullActive"/> kept.</summary>
    public IReadOnlyList<LiveEntity> Active => _active;

    /// <summary>
    /// The D_800A8F98 members the port keeps outside <see cref="Units"/> - the Sky Captain's target
    /// block: retail's cull admits the type-0x25 drone to the same list func_800410BC walks
    /// (gCullActiveEntitiesSolo fills D_800A8F98 from D_8009FA40, the drone included), so the radial
    /// pass reaches these through here. Unlike list members they carry no runtime id (the drone is
    /// never spawned into the list), so the radial walk gates only their +0x24 flag word.
    /// </summary>
    public List<LiveEntity> ExtraRadialRecipients { get; } = new();

    /// <summary>The scene's player slots, which retail's culled radial list also includes.</summary>
    public IReadOnlyList<PlayerUnit?>? RadialPlayerSlots { get; set; }

    /// <summary>D_8009F7A0: the last runtime id handed out.</summary>
    public int IdCounter { get; private set; }

    /// <summary>
    /// The D_8009FA58 player table behind gQueryBaseEntityField selector 5
    /// (gQueryBaseEntityField.c:22,72-85): <c>slot</c> is 0 or 1 and the answer carries that
    /// entry's +0x5C vector and +0x68 radius, or null for an empty slot. The level scene binds
    /// this to its real <c>_playerEntitySlots</c> and their live model-derived collision
    /// coordinates (the same coord <c>PlayerPairCoord</c> builds); a world without the binding
    /// answers null for both slots, which the selector-5 arm refuses like retail's null-page
    /// read (no shipped script reaches it - pkg-1229 census).
    /// </summary>
    public Func<int, PlayerQuerySlot?>? PlayerEntitySlot { get; set; }

    /// <summary>
    /// <c>gInterpretEntityScript(script, arg1, arg2, entity)</c> (func_80069D68) for the damage script
    /// (8002AA1C.c:128-130, 8002A940.c) and the retire script (8004D958.c:53-55). A hook because the
    /// RPNS VM is not ported.
    /// </summary>
    public Action<LiveEntity, int, int, int>? OnScript { get; set; }

    /// <summary>D_800A0C70[slot] != 0, read by gFlagQuartileChange (8003BA50.c).</summary>
    public Func<byte, bool>? HasSlotDescriptor { get; set; }

    /// <summary>
    /// gSpawnEntitySlotTypes(entity-&gt;unk20, entity, record, mask, 2) (func_8003B898, 8002A810.c:128-133):
    /// the retire footprint. The second argument is the <see cref="RetireOwnerRecord"/> the type-2 owner
    /// lends (8002A810.c:117-125), or null for a non-type-2/missing owner; the third is
    /// <c>(+0x19 &gt;&gt; 3) &amp; 0x1E</c>.
    /// </summary>
    public Action<LiveEntity, RetireOwnerRecord?, int>? OnRetireFootprint { get; set; }

    /// <summary>gRefreshEntitySlotSpawns(entity, (+0x19 &gt;&gt; 3) &amp; 0x1E) (func_8003BAE4, 8004CE04.c:61-63).</summary>
    public Action<LiveEntity, int>? OnRefreshSlotSpawns { get; set; }

    /// <summary>
    /// gSpawnEntitySlotTypes(entity-&gt;unk20, entity, 0, (+0x19 &gt;&gt; 3) &amp; 0x1E, 0) (func_8003B898, mode 0):
    /// invoked by the class-5 message-4 activation arm (<c>gHandleType5Entity.c:240</c>,
    /// <c>asm/us/main.s:47490</c>).
    /// </summary>
    public Action<LiveEntity, int>? OnActivateSlotTypes { get; set; }

    /// <summary>gRecordSpawnedUnitRetirement (func_80061020), run before message 5 for 0x10000000 entities (8004D598.c:51-53).</summary>
    public Action<LiveEntity>? OnSpawnedUnitRetired { get; set; }

    /// <summary>
    /// gDispatchSpawnCommand (func_8003FD10, called by the 0x64/0x65 arms of the entry pass,
    /// 8004CECC.c:176-179): <c>0x64</c> runs <c>gSpawnTypeAtOwner(object, kind, 0, 0, 0)</c>
    /// (func_800402DC) and <c>0x65</c> runs <c>gRetireEntitiesByOwnerAndKind(object, kind)</c>
    /// (func_8003FB90). Both work on the spawn cell table D_800A7040 and the deferred spawn list
    /// D_8009F30C, which no ported subsystem owns yet, so the pass only reports the pair here; the
    /// pair is consumed either way, as retail's gRemoveEntityCommand does.
    /// </summary>
    public Action<int, LiveEntity, int>? OnSpawnCommand { get; set; }

    /// <summary>
    /// Spawns <paramref name="entity"/> like gSpawnQueuedEntity (8004D444.c): the next runtime id, then
    /// the list append of gAppendEntityToList (8004D3D4.c). <paramref name="targetable"/> adds
    /// <see cref="LiveEntity.SpawnedUnitFlag"/> as gSpawnTargetableEntityId does (8004D4F8.c:59).
    /// </summary>
    public LiveEntity Spawn(LiveEntity entity, bool targetable = false)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.RuntimeId = ++IdCounter;
        _units.Add(entity);
        if (targetable) entity.Flags |= LiveEntity.SpawnedUnitFlag;
        return entity;
    }

    /// <summary>
    /// The id half of gSpawnQueuedEntity (<c>gSpawnQueuedEntity.c:57</c>, <c>entity-&gt;id =
    /// ++gEntityIdCounter</c>) for an entity the port keeps outside <see cref="Units"/>: the player units
    /// of D_8009FA58 with their companions, whose list walks (cull, sweep, radial pass) the viewer runs. The
    /// id comes from the same counter as every listed entity, so it is positive, unique and newer
    /// than every entity spawned before it.
    /// </summary>
    public void AssignRuntimeId(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.RuntimeId = ++IdCounter;
    }

    /// <summary>
    /// Spawns an outpost and its child part in retail order: the outpost takes its id first, its
    /// message 2 spawns the child (8002C584.c:297), which therefore takes the next id and is linked
    /// in before the outpost itself (8004D444.c: id, message 2, then append).
    /// </summary>
    public CaptureObjective SpawnObjective(CaptureObjective objective, bool targetable = false)
    {
        ArgumentNullException.ThrowIfNull(objective);
        objective.RuntimeId = ++IdCounter;
        if (objective.ChildPart is { } child)
        {
            child.RuntimeId = ++IdCounter;
            _units.Add(child);
        }
        _units.Add(objective);
        if (targetable) objective.Flags |= LiveEntity.SpawnedUnitFlag;
        return objective;
    }

    /// <summary>
    /// Spawns a parent whose message-2 init spawns children, in the order gSpawnQueuedEntity uses
    /// (<c>8004D444.c:54-60</c>): the parent takes its id first (<c>:57</c> <c>entity-&gt;id =
    /// ++gEntityIdCounter</c>), <paramref name="spawnChildren"/> runs the handler(2) spawn case
    /// (<c>:58</c>) so every child it creates takes the next id and is linked in by its own
    /// gSpawnQueuedEntity, and the parent is appended last (<c>:59</c> gAppendEntityToList). The
    /// list therefore holds the children before the parent while the ids run parent N, child N+1.
    /// </summary>
    public T SpawnBeforeAppend<T>(T entity, Action spawnChildren) where T : LiveEntity
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(spawnChildren);
        entity.RuntimeId = ++IdCounter;
        spawnChildren();
        _units.Add(entity);
        return entity;
    }

    /// <summary>gFindUnitById (8004D664.c:36-46): the first entity whose runtime id is <paramref name="id"/>.</summary>
    public LiveEntity? FindUnitById(int id)
    {
        // Player companions and players are outside _units in the port, but retail's
        // gFindUnitById.c:36-46 walks them in D_8009FA40 as well.
        if (id != 0 && RadialPlayerSlots is { } players)
            foreach (var player in players)
            {
                if (player?.ChildDC is { } companion && companion.RuntimeId == id) return companion;
                if (player is not null && player.RuntimeId == id) return player;
            }
        foreach (var entity in _units)
            if (entity.RuntimeId == id) return entity;
        return null;
    }

    /// <summary>
    /// gSendMessageByTag (func_8004DE80, <c>gSendMessageByTag.c:40-49</c>): walks D_8009FA40 in list
    /// order, sends message 12 (<c>entity-&gt;update(0xC, entity, arg, 0)</c>, the field query of
    /// gEntityBaseHandler case 12) to the first entity whose +0x14 tag equals
    /// <paramref name="tag"/> and returns its answer. The u16 tag matches only an argument in
    /// 0..0xFFFF; a list without a match answers 0. Like the C the walk keeps an entry whose runtime
    /// id is already 0 - only <see cref="SweepRetired"/> unlinks an entity.
    /// </summary>
    public int SendMessageByTag(int tag, int arg)
    {
        foreach (var entity in _units)
        {
            if ((entity.RecordId & 0xFFFF) != tag) continue;                      // :44
            return entity.HandleMessage(12, this, arg);                           // :45
        }
        return 0;                                                                 // :48
    }

    /// <summary>
    /// The membership rule of gCullActiveEntitiesSolo (8004DF28.c:113-143, 182-188): every entity with
    /// a runtime id that has <see cref="LiveEntity.AlwaysActiveFlag"/> or lies closer than
    /// <see cref="ActiveRange"/> (<c>adx + adz - min / 2</c>) joins D_800A8F90 with 0x20000000 set and
    /// <see cref="LiveEntity.DamagedFlag"/> cleared; the others lose 0x20000000. The capacity cap with
    /// its shrinking threshold (:171-178) and positional sounds are not modelled. The optional
    /// frame-script selection returns the nearest eligible member in list order (:144-148,201-203).
    /// </summary>
    /// <param name="splitPlayer">
    /// The second player of <c>gCullActiveEntitiesSplit</c> (<c>func_8004E248</c>): with it the
    /// distance is the one to the first player, and only when that exceeds <c>0x21FFF</c> the
    /// smaller of the two distances (<c>8004E248.c</c>, the <c>d &gt; 0x21FFF</c> branch).
    /// </param>
    public LiveEntity? CullActive(int x, int z, (int X, int Z)? splitPlayer = null, bool selectFrameScript = false)
    {
        _active.Clear();
        LiveEntity? best = null;
        int bestDistance = 0x40000000;
        foreach (var node in _units)
        {
            if (node.RuntimeId == 0) continue;
            var (nx, nz) = node.GroundPosition;
            int adx = Math.Abs(nx - x), adz = Math.Abs(nz - z);
            int dist = adx + adz - Math.Min(adx, adz) / 2;
            if (splitPlayer is { } second && dist > 0x21FFF)
            {
                int adx2 = Math.Abs(nx - second.X), adz2 = Math.Abs(nz - second.Z);
                int dist2 = adx2 + adz2 - Math.Min(adx2, adz2) / 2;
                if (dist2 < dist) dist = dist2;
            }
            if ((node.Flags & LiveEntity.AlwaysActiveFlag) != 0 || dist < ActiveRange)
            {
                node.Flags = (node.Flags | 0x20000000) & 0xFDFFFFFF;
                _active.Add(node);
                if (selectFrameScript && dist <= 0x21FFF && (node.Flags & 0x100000) != 0 &&
                    node.DispatchType != 0x24 && dist < bestDistance)
                {
                    bestDistance = dist;
                    best = node;
                }
            }
            else
            {
                node.Flags &= 0xDFFFFFFF;
            }
        }
        return best;
    }

    /// <summary>
    /// gProcessDeferredEntityUpdates (8004CE04.c:49-66): message 4 to every active entity whose health
    /// went below 0, otherwise the quartile latch is consumed.
    /// </summary>
    public void ProcessDeferredUpdates()
    {
        // D_800A8F90 is a frame snapshot: a retire inside the loop does not change its membership.
        foreach (var entity in _active.ToArray())
        {
            if (entity.RuntimeId <= 0) continue;                                  // :56-58
            ProcessDeferredUpdate(entity);
        }
    }

    /// <summary>
    /// Single-entity arm of <c>gProcessDeferredEntityUpdates</c> (8004CE04.c:59-64): sends message 4
    /// when <see cref="LiveEntity.Health"/> is negative, otherwise clears
    /// <see cref="LiveEntity.QuartileFlag"/> and invokes <see cref="OnRefreshSlotSpawns"/>. Used both
    /// by <see cref="ProcessDeferredUpdates"/> and by out-of-list entities such as the Sky Captain.
    /// </summary>
    public void ProcessDeferredUpdate(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity.Health < 0)                                                    // :59
        {
            entity.HandleMessage(4, this, null);                                  // :60
        }
        else if ((entity.Flags & LiveEntity.QuartileFlag) != 0)                   // :61
        {
            entity.Flags &= ~LiveEntity.QuartileFlag;                             // :62
            OnRefreshSlotSpawns?.Invoke(entity, (entity.Flags19 >> 3) & 0x1E);     // :63
        }
    }

    /// <summary>
    /// gBroadcastEntityMessage (func_8004CD6C, <c>gBroadcastEntityMessage.c:41-54</c>): every entry of
    /// the frame's active table D_800A8F90 with a positive runtime id receives
    /// <paramref name="message"/> with <paramref name="arg2"/> as the payload. D_800A8F90 is the cull
    /// snapshot, so an entity the frame's <see cref="CullActive"/> dropped is not reached. Returns the
    /// number of deliveries.
    /// </summary>
    public int BroadcastMessage(int message, int arg2)
    {
        int delivered = 0;
        // A snapshot keeps the walk stable when a handler retires or spawns; retail walks the same
        // table with a fixed count (:47-49).
        foreach (var entity in _active.ToArray())
        {
            if (entity.RuntimeId <= 0) continue;                              // :50
            entity.HandleMessage(message, this, arg2);
            delivered++;
        }
        return delivered;
    }

    /// <summary>
    /// gSweepRetiredEntities (8004D598.c:39-71): every entity whose runtime id is 0 gets message 5 and
    /// leaves the list. Returns the number of entities freed.
    /// </summary>
    public int SweepRetired()
    {
        int freed = 0;
        for (int i = 0; i < _units.Count;)
        {
            var entity = _units[i];
            if (entity.RuntimeId != 0) { i++; continue; }                         // :67-69
            if ((entity.Flags & LiveEntity.SpawnedUnitFlag) != 0)                 // :51
                OnSpawnedUnitRetired?.Invoke(entity);                             // :52
            entity.HandleMessage(5, this, null);                                  // :54
            _units.RemoveAt(i);                                                   // :55-64
            _active.Remove(entity);
            entity.OnFreed();                                                     // :66
            freed++;
        }
        return freed;
    }

    /// <summary>
    /// gRetireAndFreeAllEntities (8004CCDC.c:46-62): marks every live entity with
    /// <see cref="LiveEntity.ResetFlag"/>, retires it directly (no message 4) and sweeps, so outposts
    /// never score on a level reset (8002D664.c:183). Resets the id counter.
    /// </summary>
    public void RetireAndFreeAll()
    {
        foreach (var entity in _units.ToArray())
        {
            if (entity.RuntimeId == 0) continue;                                  // :52
            entity.Flags |= LiveEntity.ResetFlag;                                 // :53
            LiveEntity.Retire(entity, this);                                      // :54
        }
        SweepRetired();                                                           // :57
        IdCounter = 0;                                                            // :58
    }
}

/// <summary>
/// The pair test of gTestEntityPairCollision (800620D8.c:35-108) up to the narrow phase.
/// </summary>
public static class EntityPairCollision
{
    /// <summary>
    /// The 3D distance of the pair minus both radii (:45-72), or null when the ground distance (:59) or
    /// that result (:73) reaches 0x4000.
    /// </summary>
    internal static int? Separation(in CollisionCoord a, in CollisionCoord b)
    {
        int dist = CaptureObjective.OctagonalDistance(a.Z - b.Z, a.X - b.X);
        int radius = a.Radius + b.Radius;
        if (dist - radius >= 0x4000) return null;
        int d = CaptureObjective.OctagonalDistance(dist, a.Y - b.Y) - radius;
        return d < 0x4000 ? d : null;
    }

    /// <summary>
    /// True when the pair reaches gTestPartPairHit (800620D8.c:45-95) with pair flags that carry
    /// 0x200: the octagonal ground distance minus both radii below 0x4000 (:45-59), the 3D distance
    /// minus both radii below 0 (:60-73, :91) and the width and height boxes overlapping (:92-94).
    /// </summary>
    public static bool ReachesPartTest(CollisionCoord a, CollisionCoord b)
    {
        int dist = CaptureObjective.OctagonalDistance(a.Z - b.Z, a.X - b.X);    // :45-57
        int radius = a.Radius + b.Radius;                                        // :58
        if (dist - radius >= 0x4000) return false;                               // :59
        int dy = a.Y - b.Y;                                                      // :61
        int d = CaptureObjective.OctagonalDistance(dist, dy) - radius;           // :62-72
        if (d >= 0x4000 || d >= 0) return false;                                 // :73, :91
        int test = dist - ((a.Width + b.Width) << 4);                            // :92
        int absDy = ((dy >> 31) + dy) ^ (dy >> 31);                              // :94, |dy| as retail forms it
        return test < 0 && absDy - ((a.Height + b.Height) << 4) < 0;             // :94
    }

    /// <summary>The model-part hit bits, or zero when the pair does not contact.</summary>
    public static uint PartHitMask(CollisionCoord a, CollisionCoord b) => ModelPartCollision.HitMask(a, b);
}
