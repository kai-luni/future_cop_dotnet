using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// The global fragment pool of the kind-<c>0x5A</c> objects: the 0x58-byte nodes behind
/// <c>D_8009F798</c> and the live counter <c>D_8009F9DC</c> (<c>gInitDebrisFragmentPool.c:54-69</c>).
/// </summary>
public sealed class DebrisFragmentPool
{
    /// <summary>The fragment budget <c>gSpawnMeshFractureDebris.c:263-266</c> clamps a request to.</summary>
    public const int Budget = 200;

    /// <summary>
    /// The nodes gPopFragmentFreeList hands out: 0x44C0 / 0x58 = 200 nodes are linked, but the pop
    /// answers 0 once the head has no successor (<c>gPopFragmentFreeList.c:37</c>), so the last one
    /// never leaves the list.
    /// </summary>
    public const int Capacity = Budget - 1;

    private readonly DebrisFragment[] _nodes = new DebrisFragment[Budget];
    private readonly int[] _next = new int[Budget];

    /// <summary>Index representation of the mission-boot pool: 199 links, leaving node 199 as sentinel
    /// (<c>gInitDebrisFragmentPool.c:54-69</c>; <c>gPopFragmentFreeList.c:32-45</c>).
    /// The managed pool does not model the C allocator, tag, raw zero-fill, or allocation failure.</summary>
    public DebrisFragmentPool()
    {
        for (int i = 0; i < Budget; i++)
        {
            _nodes[i] = new DebrisFragment(i);
            _next[i] = i < Capacity ? i + 1 : -1;
        }
    }

    /// <summary>Index of the allocation head, <c>D_8009F79C</c>.</summary>
    public int AllocationHeadIndex => 0;
    /// <summary>Index of the free-list head, <c>D_8009F798</c>.</summary>
    public int FreeHeadIndex { get; private set; }
    /// <summary>The next pointer at <c>+0x48</c>, as a pool index; -1 represents null.</summary>
    public int NextFreeIndex(int index) => _next[index];

    /// <summary><c>D_8009F9DC</c>: fragments currently owned by an entity.</summary>
    public int LiveCount { get; internal set; }

    internal DebrisFragment? Pop()
    {
        int next = _next[FreeHeadIndex];
        if (next < 0) return null;
        int index = FreeHeadIndex;
        FreeHeadIndex = next;
        return _nodes[index];
    }

    // gFreeDebrisFragment.c:55-61: caller unlinks first, then prepends to the free list.
    internal void Push(DebrisFragment fragment)
    {
        _next[fragment.PoolIndex] = FreeHeadIndex;
        FreeHeadIndex = fragment.PoolIndex;
    }
}

/// <summary>One 0x58-byte polygon fragment of a <see cref="MeshFractureEntity"/> (<c>gSpawnMeshFractureDebris.c:71-88</c>).</summary>
public sealed class DebrisFragment
{
    internal DebrisFragment(int poolIndex) => PoolIndex = poolIndex;
    /// <summary>Position within the allocation at stride 0x58.</summary>
    public int PoolIndex { get; }
    /// <summary>+0x00..+0x1F: the four corners, relative to the polygon centre (type 3 leaves the fourth unused).</summary>
    public Vertex[] Corners { get; } = new Vertex[4];
    /// <summary>+0x28 (low seven bits): 3 for a triangle, 4 for a quad.</summary>
    public int Type { get; internal set; }
    /// <summary>+0x29: the polygon's loaded flag byte.</summary>
    public byte Flags { get; internal set; }
    /// <summary>+0x2A: byte offset of the polygon's texture record.</summary>
    public ushort TextureOffset { get; internal set; }
    /// <summary>+0x2C / +0x2E: rotation angles, advanced by <see cref="SpinA"/> / <see cref="SpinB"/>.</summary>
    public short AngleA { get; set; }
    /// <inheritdoc cref="AngleA"/>
    public short AngleB { get; set; }
    /// <summary>+0x30 / +0x32: spin rates.</summary>
    public short SpinA { get; set; }
    /// <inheritdoc cref="SpinA"/>
    public short SpinB { get; set; }
    /// <summary>+0x34..+0x3C: velocity.</summary>
    public int[] Velocity { get; } = new int[3];
    /// <summary>+0x40: vertical acceleration (negative pulls down).</summary>
    public int Gravity { get; set; }
    /// <summary>+0x44: remaining ticks, 0 for "until it lands", negative once expired.</summary>
    public short Life { get; set; }
    /// <summary>+0x4C..+0x54: world position of the polygon centre.</summary>
    public int[] Position { get; } = new int[3];
}

/// <summary>
/// Port of the kind-<c>0x5A</c> object on its polygon-fracture path: the constructor
/// <c>gCreateMeshFractureEntity</c> (<c>func_8004C920</c>), message 0 and 10 of
/// <c>gHandleDebrisObjectMessage</c> (<c>func_8004C324</c>), <c>gSpawnMeshFractureDebris</c>
/// (<c>func_8004B5F8</c>), <c>gStepFracturedMeshDebris</c> (<c>func_8004BEE8</c>) and
/// <c>gRemoveExpiredDebrisNodes</c> (<c>func_8004C0C0</c>).
/// </summary>
/// <remarks>
/// <para>
/// The three message-0 variants (<c>gHandleDebrisObjectMessage.c:103-128</c>) are the burst of flag
/// 8 (gLaunchDebrisObject), the bone-piece entity of flag 0x10 (gCreateModelDebrisEntity) and the
/// polygon fracture. The bone-piece entity needs a scripted holder whose anchor is still attached
/// (<c>:105-107</c>, <c>link-&gt;flag38 == 0</c>). The one shipped object of this kind a live producer
/// reaches through a kind-0x59 timer is bank 1 column 0x08, the child of the retired player's
/// column 0x09, and its anchor is always detached by then: gRetirePlayerUnit.c:102-103 ORs
/// 0x800000 into the owner's <c>+0x08</c> word right after the spawn, gSyncAttachedNodes.c:118-126
/// compares that word in the same frame, takes a private copy of the instance and sets
/// <c>+0x38 = 1</c> (:170). So message 0 leaves through <c>failed</c> (:124-126) into the fracture,
/// 150 ticks later, on the pose the companion died in.
/// </para>
/// <para>
/// <see cref="Create"/> reports the other two variants, and the per-fragment child effects of
/// <c>+0x65</c> / <c>+0x64</c>, as not constructed. Kind59ChildRespawnTests walks every shipped mission
/// and pins that no kind-0x59 timer of a live producer reaches one of them.
/// </para>
/// </remarks>
public sealed class MeshFractureEntity
{
    /// <summary><c>gSpawnObjectFromTable.c:328-330</c> / <c>gPrependSpawnNodeByKind.c:46</c>: kind 0x5A, bucket 4.</summary>
    public const byte SpawnKind = 0x5A;

    private readonly Func<uint> _random;
    private readonly DebrisFragmentPool _pool;
    // The definition halfwords the constructor copies (gCreateMeshFractureEntity.c:98-117).
    private readonly short _speedMin, _speedMax, _pushMin, _pushMax, _spinMin, _spinMax;
    private readonly short _pushX, _pushY, _pushZ;
    private readonly sbyte _gravity;
    private readonly short _lifetime;

    private MeshFractureEntity(SpawnTableRecord record, SpawnAnchorNode anchor, int[] placement,
        Func<uint> random, DebrisFragmentPool pool)
    {
        Record = record;
        Anchor = anchor;
        _random = random;
        _pool = pool;
        Array.Copy(placement, Matrix, 12);                       // gSpawnObjectFromTable.c:368-381
        byte[] p = record.Payload;
        // gInitSpawnMotionState.c:93-129.
        Unk06 = p[0x15];
        Unk07 = unchecked((sbyte)p[0x28]);
        Unk18 = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x2C));
        Flags1A = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x32));
        _lifetime = unchecked((short)((BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(0x20)) * 75) >> 14));
        Unk04 = unchecked((short)((BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(0x24)) * 75) >> 14));
        // gCreateMeshFractureEntity.c:98-101.
        _speedMin = S16(p, 0x38);
        _speedMax = S16(p, 0x3A);
        _pushMin = S16(p, 0x3C);
        _pushMax = S16(p, 0x3E);
        // :102-105: gBuildRotationMatrix(unk40, -unk42, 0), third row >> 4.
        var work = new int[9];
        MechWalker.RotationMatrix(S16(p, 0x40), -S16(p, 0x42), 0, work);
        _pushX = unchecked((short)(work[6] >> 4));
        _pushY = unchecked((short)(work[7] >> 4));
        _pushZ = unchecked((short)(work[8] >> 4));
        _spinMin = S16(p, 0x44);                                 // :106-108
        _spinMax = S16(p, 0x46);
        _gravity = unchecked((sbyte)p[0x48]);
        Flags7B = p[0x4A];                                       // :113
        // :114-118: unsigned byte compare, so 0xFF ("all polygons") clamps to 0x32 as well.
        FragmentCap = p[0x49] >= 0x33 ? (sbyte)0x32 : unchecked((sbyte)p[0x49]);
        PrimReservation = FragmentCap < 0 || (Flags7B & 8) != 0 ? 0x14 : FragmentCap; // :119-123
    }

    /// <summary>The installed definition (<c>+0x20</c>).</summary>
    public SpawnTableRecord Record { get; }
    /// <summary>The anchor node at <c>+0x1C</c> (<c>gSpawnObjectFromTable.c:353</c>).</summary>
    public SpawnAnchorNode Anchor { get; }
    /// <summary><c>+0x34..+0x60</c>: basis and translation; the fracture overwrites it with the holder's (<c>gSpawnMeshFractureDebris.c:346-359</c>).</summary>
    public int[] Matrix { get; } = new int[12];
    /// <summary><c>+0x04</c>: child-spawn countdown.</summary>
    public short Unk04 { get; private set; }
    /// <summary><c>+0x06</c>: pending child column.</summary>
    public byte Unk06 { get; private set; }
    /// <summary><c>+0x07</c>: repeat count.</summary>
    public sbyte Unk07 { get; private set; }
    /// <summary><c>+0x0C</c>: lifetime countdown; cleared by a successful fracture (<c>gSpawnMeshFractureDebris.c:507</c>).</summary>
    public short Unk0C { get; private set; }
    /// <summary><c>+0x0F</c>: lifecycle flags (bit 0 retired, bit 1 child done, bit 3 suspended).</summary>
    public byte Flags0F { get; private set; }
    /// <summary><c>+0x18</c>: spawn cap, forwarded by <c>gUpdateSpawnNodeLifecycle.c:68</c>.</summary>
    public ushort Unk18 { get; internal set; }
    /// <summary><c>+0x1A</c>: the definition's <c>+0x32</c> flags.</summary>
    public ushort Flags1A { get; }
    /// <summary><c>+0x7B</c>: variant flags; the fallback of <c>gHandleDebrisObjectMessage.c:125</c> clears 0x18.</summary>
    public byte Flags7B { get; private set; }
    /// <summary><c>+0x7D</c>: the fragment cap of the definition (<c>gCreateMeshFractureEntity.c:114-118</c>).</summary>
    public sbyte FragmentCap { get; }
    /// <summary><c>+0x0A</c>: the 0x34-byte primitive reservation the pool guard checks (<c>:119-123</c>).</summary>
    public int PrimReservation { get; }
    /// <summary>The model whose polygons fly apart: the holder instance's own.</summary>
    public Model? Model { get; private set; }
    /// <summary>The <c>+0x84</c> list, newest fragment first (<c>gInsertNodeAfter.c:32-33</c>).</summary>
    public LinkedList<DebrisFragment> Fragments { get; } = new();

    /// <summary>
    /// The constructor and message 0 of <c>gSpawnObjectFromTable.c:328-330,383-386</c>. Null means the
    /// spawn failed: the pool guard, a missing holder or model, or an exhausted fragment budget
    /// (<c>gSpawnMeshFractureDebris.c:247-253,263-278,509-512</c>); message 10 has already run then.
    /// </summary>
    public static MeshFractureEntity? Create(SpawnTableRecord record, SpawnAnchorNode anchor, int[] placement,
        Func<uint> random, DebrisFragmentPool pool, PeriodicParticlePoolState poolState, bool lowDetail)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(placement);
        var entity = new MeshFractureEntity(record, anchor, placement, random, pool);
        if (entity.Initialize(poolState, lowDetail)) return entity;
        entity.Release();                                        // message 10, gSpawnObjectFromTable.c:384
        return null;
    }

    /// <summary>
    /// True when message 0 of this record takes the ported polygon fracture on
    /// <paramref name="anchor"/>: no burst flag, no live scripted holder under flag 0x10, and no
    /// per-fragment effect columns (see the remarks of the class).
    /// </summary>
    public static bool IsPortedVariant(SpawnTableRecord record, SpawnAnchorNode anchor)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(anchor);
        byte[] p = record.Payload;
        if (p.Length < 0x4B || p[0x34] != 0 || p[0x35] != 0 || (p[0x4A] & 8) != 0) return false;
        return (p[0x4A] & 0x10) == 0 || anchor.Detached || anchor.Holder?.Model is not { IsScripted: true };
    }

    // Message 0 of gHandleDebrisObjectMessage behind gGuardEffectPoolMessage.
    private bool Initialize(PeriodicParticlePoolState poolState, bool lowDetail)
    {
        // gGuardEffectPoolMessage.c:44-52; the packet test of :45 compares against +0x08, which
        // gCreateMeshFractureEntity.c:124 leaves 0, so it cannot fail.
        if ((uint)(poolState.PrimPoolFreeSlots - PeriodicParticlePoolState.GuardMargin) < (uint)PrimReservation)
            return false;
        Unk0C = _lifetime;
        Flags0F = 0;
        // gHandleDebrisObjectMessage.c:104-126: 0x10 without an attached scripted holder drops the
        // variant bits and fractures; 0x10 clear fractures directly.
        if ((Flags7B & 0x10) != 0) Flags7B &= 0xE7;
        return Fracture(lowDetail);
    }

    /// <summary>gSpawnMeshFractureDebris (<c>func_8004B5F8</c>).</summary>
    private bool Fracture(bool lowDetail)
    {
        if (Anchor.Holder is not { Model: { } model } holder) return false;                    // :243-253
        Model = model;
        int count = model.Polygons.Count;                                                      // :255
        int n = count;
        if (FragmentCap > 0 && FragmentCap < count) n = FragmentCap;                           // :257-259
        if (_pool.LiveCount + n > DebrisFragmentPool.Budget)
            n = DebrisFragmentPool.Budget - _pool.LiveCount;                                   // :263-267
        if (lowDetail) n >>= 1;                                                                // :273-275
        if (n == 0) return false;                                                              // :276-278
        int total = n;
        uint[] selected = SelectPolygons(count, n);

        // :345: gComputeForceImpulse answers 0 without a force block, and both callers of the ported
        // path pass none (gUpdateSpawnNodeLifecycle.c:65, gSpawnObjectFromTable.c:500).
        Array.Copy(holder.Basis, Matrix, 9);                                                   // :346-359
        Matrix[9] = holder.X;
        Matrix[10] = holder.Y;
        Matrix[11] = holder.Z;

        // The list of model +0x1C / +0x20 (:405-411): the first frame's vertices, which a scripted
        // model stores in bone space - the fracture does not pose them.
        var verts = model.Vertices[1];
        int cursor = -1;
        for (int i = 0; i < total; i++)
        {
            do cursor++;                                                                       // :371-387
            while ((selected[cursor / 32] & (0x80000000u >> (cursor & 0x1F))) == 0);
            var polygon = model.Polygons[cursor];
            int type = polygon.PrimitiveType;
            if ((uint)(type - 3) >= 2) continue;                                               // :389
            var fragment = _pool.Pop();                                                       // :390-393
            if (fragment is null) break;
            AddFragment(fragment, polygon, type, verts);
        }

        Unk0C = 0;                                                                             // :507
        if (Fragments.Count != 0) return true;
        Flags0F |= 1;                                                                          // :509-512
        return false;
    }

    /// <summary>
    /// <c>gSpawnMeshFractureDebris.c:279-344</c>: picks <paramref name="n"/> of
    /// <paramref name="count"/> polygons as a most-significant-bit-first mask, drawing the smaller of
    /// the wanted and the unwanted set. A <c>count</c> that is a multiple of 32 shifts by 32, which the
    /// MIPS <c>srlv</c>/<c>sllv</c> (and C#) take as 0, so that word reads all ones like in retail.
    /// </summary>
    private uint[] SelectPolygons(int count, int n)
    {
        var free = new uint[9];
        int words = count >> 5;
        for (int i = 0; i < words; i++) free[i] = 0xFFFFFFFFu;
        int cut = 32 - (count & 0x1F);
        free[words] = (0xFFFFFFFFu >> cut) << cut;
        int cursor = DrawCursor(count);                                                        // :293-296
        bool take = count / 2 >= n;
        var taken = new uint[9];
        for (int left = take ? n : count - n; left > 0;)
        {
            uint bit = 1u << (~cursor & 0x1F);
            if ((free[cursor / 32] & bit) != 0)
            {
                free[cursor / 32] ^= bit;
                taken[cursor / 32] |= bit;
                cursor = DrawCursor(count);
                left--;
            }
            else if (++cursor >= count) cursor = 0;
        }
        return take ? taken : free;
    }

    private int DrawCursor(int count)
    {
        int cursor = (int)(_random() & 0xFF);
        while (cursor >= count) cursor /= 2;
        return cursor;
    }

    // gSpawnMeshFractureDebris.c:413-487 for one polygon.
    private void AddFragment(DebrisFragment fragment, Polygon polygon, int type, List<Vertex> verts)
    {
        fragment.Type = type;
        fragment.Flags = ModelRender.RewriteFlags(polygon.Flags0);
        fragment.TextureOffset = polygon.TextureOffset;
        fragment.AngleA = 0;
        fragment.AngleB = 0;
        var corners = fragment.Corners;
        corners[0] = Rotate(verts[polygon.V0]);                                                // :416-432
        corners[1] = Rotate(verts[polygon.V1]);
        corners[2] = Rotate(verts[polygon.V2]);
        corners[3] = type == 3 ? corners[0] : Rotate(verts[polygon.V3]);
        short sumX = corners[0].X, sumY = corners[0].Y, sumZ = corners[0].Z;                   // :433-447
        for (int j = 1; j < 4; j++)
        {
            sumX = unchecked((short)(sumX + corners[j].X));
            sumY = unchecked((short)(sumY + corners[j].Y));
            sumZ = unchecked((short)(sumZ + corners[j].Z));
        }
        sumX >>= 2;
        sumY >>= 2;
        sumZ >>= 2;
        for (int j = type - 1; j >= 0; j--)                                                    // :448-452
            corners[j] = new Vertex(unchecked((short)(corners[j].X - sumX)),
                unchecked((short)(corners[j].Y - sumY)), unchecked((short)(corners[j].Z - sumZ)));
        int[] direction = { sumX << 4, sumY << 4, sumZ << 4 };                                 // :460-470
        fragment.Position[0] = unchecked(Matrix[9] + direction[0]);
        fragment.Position[1] = unchecked(Matrix[10] + direction[1]);
        fragment.Position[2] = unchecked(Matrix[11] + direction[2]);
        SampleLaunch(fragment, direction);                                                     // :474
        fragment.Life = _lifetime != 0 ? unchecked((short)(_lifetime + (int)(_random() & 0xFF))) : (short)0; // :475-479
        _pool.LiveCount++;                                                                     // :484
        Fragments.AddFirst(fragment);                                                          // :486
    }

    // gRotateS16PointArray (func_8001B148, gRotateS16PointArray.c:67-87) for one point.
    private Vertex Rotate(Vertex v)
    {
        int m0 = Matrix[0] >> 4, m1 = Matrix[1] >> 4, m2 = Matrix[2] >> 4;
        int m3 = Matrix[3] >> 4, m4 = Matrix[4] >> 4, m5 = Matrix[5] >> 4;
        int m6 = Matrix[6] >> 4, m7 = Matrix[7] >> 4, m8 = Matrix[8] >> 4;
        return new Vertex(unchecked((short)((v.X * m0 + v.Y * m3 + v.Z * m6) >> 12)),
            unchecked((short)((v.X * m1 + v.Y * m4 + v.Z * m7) >> 12)),
            unchecked((short)((v.X * m2 + v.Y * m5 + v.Z * m8) >> 12)));
    }

    // (u32)(range * (func_80019668() & 0xFFF)) >> 12, the draw gSampleDebrisLaunchParameters repeats.
    private int Draw(int range) => unchecked((int)((uint)(range * (int)(_random() & 0xFFF)) >> 12));

    /// <summary>gSampleDebrisLaunchParameters (<c>func_8004B310</c>) without a force impulse.</summary>
    private void SampleLaunch(DebrisFragment fragment, int[] direction)
    {
        int range = _spinMax - _spinMin;                                                       // :93-100
        if (range > 0)
        {
            fragment.SpinA = unchecked((short)(_spinMin + Draw(range)));
            fragment.SpinB = unchecked((short)(_spinMin + Draw(range)));
        }
        else
        {
            fragment.SpinA = _spinMax;
            fragment.SpinB = _spinMax;
        }
        int gravity = (int)((_random() & 0x1F) + 0xA0) << 3;                                   // :102-103
        fragment.Gravity = -((gravity * _gravity) / 100) * 16;

        MechMath.Normalize(direction);                                                         // :105
        int speed = _speedMax - _speedMin;                                                     // :107-112
        // :109 adds the draw to the range instead of replacing it, so the speed runs from the
        // maximum upwards.
        if (speed > 0) speed += _speedMin + Draw(speed);
        else speed = _speedMax;
        var velocity = fragment.Velocity;
        for (int i = 0; i < 3; i++) velocity[i] = unchecked((direction[i] >> 4) * speed) >> 8; // :114-116
        if (velocity[1] < 0) velocity[1] = -velocity[1];                                       // :118-120

        int push = _pushMax - _pushMin;                                                        // :122-133
        push = push > 0 ? _pushMin + Draw(push) : _pushMax;
        if (push != 0)
        {
            velocity[0] += (_pushX * push) >> 8;
            velocity[1] += (_pushY * push) >> 8;
            velocity[2] += (_pushZ * push) >> 8;
        }
        if ((Flags7B & 4) != 0) velocity[1] = 0;                                               // :141-143
    }

    /// <summary>
    /// gUpdateSpawnNodeLifecycle (<c>func_8003F2AC</c>) for this object; true once it leaves the
    /// bucket. The ported variant carries no child column (class remarks), so gStepSpawnNodeTimers
    /// only runs its countdowns here.
    /// </summary>
    public bool UpdateLifecycle(int dt)
    {
        if ((Flags0F & 1) == 0)
        {
            if ((Flags0F & 8) != 0 && (Unk07 == -1 || Unk04 <= 0)) Flags0F |= 1;               // :59-62
            if ((Flags1A & 0x800) == 0 && (Flags0F & 2) == 0 && Unk04 >= 0)                    // gStepSpawnNodeTimers.c:72-90
            {
                Unk04 = unchecked((short)(Unk04 - dt));
                if (Unk04 <= 0) Flags0F |= 2;
            }
            if (Unk0C > 0)                                                                     // gStepSpawnNodeTimers.c:124-129
            {
                Unk0C = unchecked((short)(Unk0C - dt));
                if (Unk0C <= 0) Flags0F |= 1;
            }
        }
        if ((Flags0F & 1) != 0 && (Unk07 >= 0 || Unk04 > 0))                                   // :79-81
            Flags0F = (byte)((Flags0F & ~1) | 8);
        return (Flags0F & 1) != 0;
    }

    /// <summary>
    /// gStepFracturedMeshDebris (<c>func_8004BEE8</c>) as gTickDebrisList reaches it
    /// (<c>gTickDebrisList.c:49-55</c>). A fragment is measured against the ground on every eighth
    /// frame of <c>D_8009FA50</c>, offset by its list index, and expires where it touches it.
    /// </summary>
    public void Step(int dt, uint sceneFrameCounter, Func<int, int, int, int> groundHeight)
    {
        ArgumentNullException.ThrowIfNull(groundHeight);
        if ((Flags0F & 8) != 0) return;
        if (Fragments.Count == 0)                                                              // :90-93
        {
            Flags0F |= 1;
            return;
        }
        int scale = dt * 218;                                                                  // :88
        uint index = 0;
        foreach (var fragment in Fragments)
        {
            var velocity = fragment.Velocity;
            var position = fragment.Position;
            velocity[1] = unchecked(velocity[1] + MechMath.Fmul(fragment.Gravity, scale));     // :99-108
            EnemyMath.AddScaled(position, velocity, scale, position);                          // :113
            fragment.AngleA = unchecked((short)(fragment.AngleA + (short)((fragment.SpinA * dt) >> 8)));
            fragment.AngleB = unchecked((short)(fragment.AngleB + (short)((fragment.SpinB * dt) >> 8)));
            if (((sceneFrameCounter ^ index) & 7) == 0
                && groundHeight(position[0], position[1], position[2]) >= position[1])         // :119-129
                fragment.Life = -1;
            if (fragment.Life > 0)                                                             // :131-136
            {
                fragment.Life = unchecked((short)(fragment.Life - dt));
                if (fragment.Life <= 0) fragment.Life = -1;
            }
            index++;
        }
    }

    /// <summary>
    /// gRemoveExpiredDebrisNodes (<c>func_8004C0C0</c>), reached from gUpdateDebrisOwners after the
    /// list passes (<c>gRunEntityWorldTick.c:103-104</c>). Emptying the list retires the object.
    /// </summary>
    public void RemoveExpired()
    {
        for (var node = Fragments.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Life < 0)
            {
                _pool.LiveCount--;
                Fragments.Remove(node);
                _pool.Push(node.Value);
                if (Fragments.Count == 0) Flags0F |= 1;
            }
            node = next;
        }
    }

    /// <summary>Message 10 (<c>gHandleDebrisObjectMessage.c:129-139</c>): returns every fragment to the pool.</summary>
    public void Release()
    {
        while (Fragments.First is { } node)
        {
            _pool.LiveCount--;
            Fragments.RemoveFirst();
            _pool.Push(node.Value);
        }
    }

    private static short S16(byte[] p, int offset) => BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset));
}
