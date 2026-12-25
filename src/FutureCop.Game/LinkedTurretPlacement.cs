using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Snapshot of the assigned target of a linked turret: the obj +0xB8 pointer and +0xBC id pair
/// that gUpdatePropTick validates on every tick (gUpdatePropTick.c:183). The retail writer is the
/// attack scheduler's acquisition: the slot lives at obj +0xA0, so its +0x18/+0x1C words ARE
/// +0xB8/+0xBC, and func_800600E8 stores the found entity and its id there on a hit
/// (asm 0x80060208 sw a0,+0x18(s1) / 0x80060214 sw v0,+0x1C(s1)). The tick validates the pair
/// exactly like the original: a null target or an id that no longer matches the target's id falls
/// back to the authored heading.
/// </summary>
public sealed class LinkedTurretTarget
{
    public LinkedTurretTarget(int id, int x, int y, int z)
    {
        Id = id;
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>target +0x8, compared against the cached <see cref="LinkedTurretPlacement.TargetId"/>.</summary>
    public int Id { get; }
    /// <summary>target +0x5C x, re-read every tick so a moving target is tracked.</summary>
    public int X { get; }
    /// <summary>target +0x5C y.</summary>
    public int Y { get; }
    /// <summary>target +0x5C z.</summary>
    public int Z { get; }
}

/// <summary>
/// Spawn pose of the visible type-11 base and its type-8 turret, not a second live entity, plus
/// the linked-prop tracking state of the turret (gUpdatePropTick.c object fields).
/// </summary>
public sealed record LinkedTurretPlacement(Model BaseModel, Gte.Mat BasePose, Gte.Mat TurretPose)
{
    /// <summary>
    /// obj +0x28: the type-8 gun object's own model - the record's first Cobj
    /// (<see cref="EntityRecord.Model()"/>), resolved through the spawner's model resolver at
    /// spawn - or null when that id is 0 or unresolvable, a case <see cref="Create"/> tolerates
    /// (the frame vertex then stays zero). gUpdatePropTick.c:171 (`if (!self->model) return 0;`)
    /// returns before the scheduler step and all steering when this is null. Distinct from
    /// <see cref="BaseModel"/>, the separate type-11 base (record.Model(1)).
    /// </summary>
    public Model? GunModel { get; init; }
    /// <summary>obj +0xEC heading: the authored spawn heading (tACT +0x38), the fallback aim.</summary>
    public int Heading { get; private set; }
    /// <summary>obj +0xF2 yaw, stepped towards the desired angle each tick.</summary>
    public int Yaw { get; private set; }
    /// <summary>obj +0xF4 pitch, stepped towards the desired angle each tick.</summary>
    public int Pitch { get; private set; }
    /// <summary>obj +0xE8 speed: the per-tick angle step is dt * speed.</summary>
    public int Speed { get; private set; }
    /// <summary>obj +0xDF, derived from tACT +0x40 exactly like gInitObjectFromDef.c:357-378.</summary>
    public int PropFlags { get; private set; }
    /// <summary>
    /// obj +0xDC (gUpdatePropTick.c struct Obj +0xDC <c>type</c>, gDispatchModelVariantCommands.c
    /// <c>unkDC</c>): the search class the +0xC opcodes 0x29..0x2C store (func_8002CB20, asm
    /// 0x8002CB88 <c>sh arg, 0xDC($s0)</c>). Seeded from tACT +0x36 when the record steers
    /// (gInitObjectFromDef.c:378). Read as the class value of the prop's own gFindTargetEntity
    /// search (gUpdatePropTick.c:195, <see cref="FindPropTarget"/>): the mode byte selects the
    /// class (1 entity type, 2 tag, 3 group, 4 team) and this halfword is the value compared.
    /// </summary>
    public int Kind { get; private set; }
    /// <summary>
    /// obj +0xDE (<c>mode</c>): the mode byte the opcodes 0x29..0x2C store as opcode - 0x28, i.e.
    /// 1..4 (asm 0x8002CB80 <c>sb (op - 0x28), 0xDE($s0)</c>). Seeded from tACT +0x35
    /// (gInitObjectFromDef.c:377). Read by the steering half at gUpdatePropTick.c:188: a steering
    /// prop without a fixed target (flag 1, no flag 0x10) whose mode is 0 turns by one rate-limited
    /// step towards yaw + 0x800 every tick instead of running the target search.
    /// </summary>
    public int Mode { get; private set; }
    /// <summary>
    /// obj +0xEA (<c>range</c>): tACT +0x3E, seeded with the steering flag (gInitObjectFromDef.c:373).
    /// Read by the prop's own search branch as the search radius and the post-search limit, both
    /// as <c>range &lt;&lt; 4</c> (gUpdatePropTick.c:195, :206).
    /// </summary>
    public int Range { get; private set; }
    /// <summary>
    /// obj +0xF0 (<c>timer</c>): seeded to 0 with the steering flag (gInitObjectFromDef.c:375);
    /// the search branch subtracts dt every tick and runs gFindTargetEntity when it is not
    /// positive, then reloads 1500 (gUpdatePropTick.c:193-196). With the spin flag (tACT +0x40
    /// bit 8) it is instead seeded to the heading (gInitObjectFromDef.c:382) and read as the x
    /// angle of the spin block's gBuildRotationMatrix(timer, 0, yaw) (gUpdatePropTick.c:176).
    /// </summary>
    public int Timer { get; private set; }
    /// <summary>
    /// obj +0xE0 (<c>found</c>): the entity the prop's own gFindTargetEntity search
    /// (gUpdatePropTick.c:195) returned, validated against <see cref="FoundId"/> every tick
    /// (:200). Cleared at spawn (gInitObjectFromDef.c:376). Distinct from the obj +0xB8 pair the
    /// attack scheduler writes (<see cref="Target"/>).
    /// </summary>
    public EnemyEntity? Found { get; private set; }
    /// <summary>obj +0xE4 (<c>foundId</c>): the id of <see cref="Found"/> at the search that found it (:197).</summary>
    public int FoundId { get; private set; }
    /// <summary>
    /// obj +0xA0: the 0x28-byte attack scheduler slot the linked-prop spawn initializes from the
    /// tACT source descriptor at +0x24 (asm 0x8002CA44-0x8002CA4C) via func_80060668. Its +0x18/+0x1C
    /// words are obj +0xB8/+0xBC: acquisition (func_800600E8, asm 0x80060208/0x80060214) writes the
    /// target entity and its id there, and the spawn clears the pair (asm 0x80060774/0x80060778).
    /// </summary>
    public AttackSlot Slot { get; } = new();
    /// <summary>
    /// obj +0xB8 (= <see cref="Slot"/> +0x18): the acquired target, or null when absent.
    /// </summary>
    public LinkedTurretTarget? Target => Slot.Target18 is { } t
        ? new LinkedTurretTarget(t.Id, t.Vec5CX, t.Vec5CY, t.Vec5CZ)
        : null;
    /// <summary>
    /// obj +0xBC (= <see cref="Slot"/> +0x1C): the cached target id, validated against
    /// <see cref="Target"/>'s id.
    /// </summary>
    public int TargetId => Slot.Target18Value;
    /// <summary>
    /// obj +0x5C: world position of the turret model's current frame vertex
    /// (<c>frame[self-&gt;frame]</c>) under the current pose, recomputed at spawn and whenever an
    /// angle moved (gInitObjectFromDef.c:395-397, gUpdatePropTick.c:283-288).
    /// </summary>
    public (int X, int Y, int Z) ReferenceVertex { get; private set; }

    /// <summary>
    /// Spawn poses of the type-11 base a kinds 8/33/36 record spawns at obj +0x104
    /// (gInitObjectFromDef.c:280-297 -&gt; gInitType11Entity, mode 8 taking the alternate tACT fields
    /// at gInitType11Entity.c:139-148) and of the parent over it: the base sits on the ranked
    /// surface plus the lift with the tACT +0x46 heading (:160-180, the yaw-only branch for
    /// <c>flag &amp; 1 == 0</c>, tACT +0x44), and the parent's own heading matrix (tACT +0x38) is
    /// translated to the base's frame vertex 0 - part 0 of model +0x30 - under that pose
    /// (gInitObjectFromDef.c:385-386, including the GTE rounding of gGteTransformVerticesWide).
    /// With tACT +0x44 bit 0 set and a surface-normal probe supplied, the base instead takes the
    /// slope branch of gInitType11Entity.c:163-169: the height is refined by gGetGroundHeight
    /// (func_80066F78, a3 = 0 so no dynamic-object search) probing at the ranked height plus the
    /// lift, and the basis is gBuildBasisFromPair (func_800192AC) of the surface normal and the
    /// (cos, 0, sin) direction of the tACT +0x46 angle. <paramref name="probeGround"/> is the
    /// func_80066F78 query over the loaded map (the scene passes <c>p =&gt; MechGround.Probe(Map, p)</c>);
    /// a null probe keeps the yaw-only base, the pre-todo-231 port behaviour for callers without
    /// a map.
    /// </summary>
    internal static (Gte.Mat BasePose, Gte.Mat ParentPose) LinkedBasePoses(EntityRecord record,
        Func<int, Model?> resolveModel, Func<int, int, int, int> querySurfaceHeight, Model baseModel,
        int vertexIndex, Func<Vec3, GroundProbe>? probeGround = null)
    {
        int selector = (sbyte)record.U8(0x34);
        int rank = selector == 0 ? -1 : selector == 1 ? -2 : selector - 2;
        int lift = (short)record.U16(0x3A) << 4;
        // gInitType11Entity.c:162: pos.y = gQuerySurfaceHeight(&pos, sel) + base runs first in
        // both branches; the slope branch then probes with that refined y as the ceiling.
        int baseY = querySurfaceHeight(record.X, record.Z, rank) + lift;
        Gte.Mat basePose;
        if ((record.U8(0x44) & 1) != 0 && probeGround is not null)
        {
            // :163-164: pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base. a3 = 0 skips the
            // dynamic-object search func_8006320C, so the terrain normal always stands.
            var probe = probeGround(new Vec3(record.X, baseY, record.Z));
            baseY = probe.Height + lift;
            if (probe.Normal is { } normal)
            {
                // :165-169: vec = (cos, 0, sin) of the angle (gSinCos, func_8001846C), then
                // gBuildBasisFromPair(&out, &vec, basis) (func_800192AC,
                // gBuildBasisFromPair.c:49-55): rows[0] = normalize(first x second),
                // rows[2] = rows[0] x first (NOT normalised again), rows[1] = first. The cross
                // products are the GTE op of gGteCrossProduct (func_80010974, MechMath.GteCross)
                // and the normalisation is gNormalizeVector (func_8001A180, MechMath.Normalize).
                var (sin, cos) = MechMath.SinCos(unchecked((short)record.U16(0x46)));
                int[] first = { normal.X, normal.Y, normal.Z };
                int[] second = { cos, 0, sin };
                var row0 = new int[3];
                MechMath.GteCross(first, second, row0);
                MechMath.Normalize(row0);
                var row2 = new int[3];
                MechMath.GteCross(row0, first, row2);
                basePose = new Gte.Mat(
                    new[] { row0[0], row0[1], row0[2], first[0], first[1], first[2], row2[0], row2[1], row2[2] },
                    record.X, baseY, record.Z);
            }
            else
            {
                // func_80066F78 returns 0 without writing the normal on its early returns
                // (gGetGroundHeight.c:137-157,192); retail then builds the basis from the
                // unwritten stack vector (undefined). The port tolerates that case with the
                // yaw-only basis at the refined height; no shipped bit-set record hits it.
                basePose = ScriptRender.Rotation(record.U16(0x46), 0, 0) with
                {
                    Tx = record.X, Ty = baseY, Tz = record.Z,
                };
            }
        }
        else
        {
            // :170-180: the explicit yaw matrix [cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos].
            basePose = ScriptRender.Rotation(record.U16(0x46), 0, 0) with
            {
                Tx = record.X, Ty = baseY, Tz = record.Z,
            };
        }
        var vertex = baseModel.Vertices[1][vertexIndex];
        var (x, y, z) = Gte.TransformWorld(Gte.Load(basePose), vertex.X, vertex.Y, vertex.Z);
        var parentPose = ScriptRender.Rotation(record.U16(0x38), 0, 0) with { Tx = x, Ty = y, Tz = z };
        return (basePose, parentPose);
    }

    internal static LinkedTurretPlacement? Create(EntityRecord record, Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight, AttackDefinitionTable? attackTable = null,
        Func<Vec3, GroundProbe>? probeGround = null)
    {
        // gInitObjectFromDef also links other types. A slope-aligned base (tACT +0x44 bit 0)
        // needs the surface-normal probe; without one it cannot be placed faithfully. No shipped
        // Csac record sets the bit (todo 231 census), so the probe-less rejection is latent; the
        // Cact loader's scene path supplies the probe. A base model with a clip table is accepted:
        // gInitType11Entity.c:181-183 starts its track at spawn and message 6 advances it
        // (8002DEA8.c:91-96), which CsacLinkedBaseEntity.StepAnimation now runs. No shipped base
        // model carries one (todo 251 census of every Cact kind-8/33/36 record), so the path is
        // latent in shipped data.
        if (record.Type != 8 || record.Source.Length < 0x48)
            return null;
        if ((record.U8(0x44) & 1) != 0 && probeGround is null)
            return null;

        int baseId = record.Model(1);
        if (baseId == 0 || resolveModel(baseId) is not { IsScripted: false } model
            || model.Header.Length <= 9
            || !model.Vertices.TryGetValue(1, out var vertices))
            return null;

        // gTransformPartVertex (80017668) reads part 0 from the low byte of model+0x30,
        // i.e. byte 0 of 4DGI word 9, and uses it to index the first 4DVL frame.
        int vertexIndex = (byte)model.Header[9];
        if (vertexIndex >= vertices.Count) return null;

        var (basePose, turretPose) = LinkedBasePoses(record, resolveModel, querySurfaceHeight, model, vertexIndex, probeGround);

        // gInitObjectFromDef:357-383 derives the prop flags and the turn speed from tACT.
        int tACT = record.U8(0x40);
        int propFlags = 0;
        int speed = 0;
        int mode = 0, kind = 0, range = 0, timer = 0;
        int heading = unchecked((short)record.U16(0x38));
        if ((tACT & 1) != 0) propFlags = 0x10;                                   // fixed target +0xB8
        if ((tACT & 2) != 0) propFlags |= 8;                                      // pitch aim
        if ((tACT & 4) != 0 || (tACT & 1) != 0)
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 218) >> 4;        // steering speed
            propFlags |= 1;
            // gInitObjectFromDef.c:373-378 seeds the range, the search timer, the found pair and
            // the mode byte and search class from tACT.
            range = record.U16(0x3E);
            mode = record.U8(0x35);
            kind = record.U16(0x36);
        }
        if ((tACT & 8) != 0)
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 300) >> 4;
            timer = heading;                                                      // gInitObjectFromDef.c:382: +0xF0 = st+0x38, the spin block's x angle
            propFlags |= 2;
        }
        if ((tACT & 0x10) != 0) propFlags |= 0x20;
        if ((tACT & 0x20) != 0) propFlags |= 0x40;                                // heading +-0x300 limit

        // obj +0x28: the gun object's own model is the record's first Cobj (record.Model()).
        // Retail binds it at spawn and gUpdatePropTick.c:171 returns when it is null; Create
        // tolerates a missing gun model and leaves the frame vertex at zero.
        int turretId = record.Model();
        Model? gunModel = turretId != 0 ? resolveModel(turretId) : null;
        // obj +0x5C at spawn: the turret model's frame-0 vertex (model+0x34 frames, +8 + frame*0x10)
        // transformed by the spawn matrix (gInitObjectFromDef.c:394-397).
        short frameX = 0, frameY = 0, frameZ = 0;
        if (gunModel is { FrameBounds.Count: > 0 } && gunModel.FrameBounds[0] is { Length: >= 3 } frame)
        {
            frameX = frame[0];
            frameY = frame[1];
            frameZ = frame[2];
        }

        var placement = new LinkedTurretPlacement(model, basePose, turretPose)
        {
            GunModel = gunModel,
            Heading = heading,
            Yaw = heading,
            Pitch = 0,
            Speed = speed,
            PropFlags = propFlags,
            Mode = mode,
            Kind = kind,
            Range = range,
            Timer = timer,
        };
        placement.ReferenceVertex = Gte.TransformWorld(Gte.Load(turretPose), frameX, frameY, frameZ);

        // asm 0x8002CA44-0x8002CA4C: the linked-prop spawn initializes the obj +0xA0 attack slot
        // from the 16-byte tACT source descriptor at +0x24 through func_80060668, which also clears
        // the +0xB8/+0xBC pair (asm 0x80060774/0x80060778 -> slot +0x18/+0x1C). The call is
        // unconditional like the C: an unknown key (the type-11 records of all five PA maps carry
        // key 0) addresses &D_800A2300[-1], the zero-filled pre-table entry modelled as
        // AttackDefinition.Phantom, whose descriptor type and +0x20 gate word are 0 and therefore
        // stop the scheduler (80060238.c:169-176). Such a turret is installed but never acquires
        // or fires.
        if (attackTable is not null)
        {
            AttackDescriptorConfig config = ReadDescriptor(record);
            EnemyAttackScheduler.InitSlot(placement.Slot, config, attackTable);
        }
        return placement;
    }

    /// <summary>
    /// The 16-byte descriptor (struct Unk60668In, 80060668.c:15-25) at source + 0x24, the argument
    /// the spawn passes to func_80060668 (asm 0x8002CA44-0x8002CA4C; the kind-6 prop through
    /// gInitObjectFromDef.c:393). Same layout as ArmyTypeHandler.ReadDescriptor.
    /// </summary>
    internal static AttackDescriptorConfig ReadDescriptor(EntityRecord record)
    {
        byte[] s = record.Source;
        int o = 0x24;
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
    /// <summary>
    /// Message-6 spin and steering half of gUpdatePropTick for a linked type-8 prop: the flag-2
    /// spin block (gUpdatePropTick.c:174-180) advances the yaw by dt * speed and rebuilds the
    /// turret matrix over the +0xF0 timer as the x angle, then the steering half
    /// (gUpdatePropTick.c:181-291) validates the acquired target pair (obj +0xB8/+0xBC =
    /// <see cref="Slot"/> +0x18/+0x1C, written by func_800600E8 at asm 0x80060208/0x80060214),
    /// computes the desired yaw and pitch from the delta between both entities' +0x5C vectors
    /// (asm 0x8002CD2C-0x8002CD48), steps both angles by at most dt * speed towards them and
    /// rebuilds the turret matrix when either moved.
    /// The base pose and the attachment translation are never touched. The scheduler itself is
    /// stepped by the caller before this (asm 0x8002CC84-0x8002CC94), exactly like retail.
    ///
    /// Retail +0x28 model guard, ported: gUpdatePropTick returns immediately when obj +0x28 -
    /// the type-8 GUN object's own model pointer (struct Obj field at gUpdatePropTick.c:10,
    /// documented at :50), not the type-11 base - is zero: gUpdatePropTick.c:171
    /// `if (!self->model) return 0;` (asm 0x8002CC60-68), right after the +0xC command dispatch
    /// at :170 and before the scheduler step at :172 (asm 0x8002CC84-0x8002CC94). The port
    /// records the resolved gun model as <see cref="GunModel"/> (record.Model(), the first Cobj -
    /// distinct from BaseModel, the type-11 base record.Model(1)); Create tolerates a missing gun
    /// model, and SpawnedCsacUnit.StepRetailMover then suppresses BOTH the scheduler step and
    /// this tick for that unit, because retail's single early return covers both. All 32 shipped
    /// CONFT type-8 records carry gun model id 20, so the guard only fires for records whose
    /// first Cobj is 0 or unresolvable.
    ///
    /// Both halves are pinned by LinkedTurretTrackingTests through
    /// <see cref="LevelScene.AdvanceSoloFrame"/>: LinkedTurretWithGunModelIdZero_SchedulerDoesNotStepAndTurretDoesNotSteer
    /// proves the scheduler half (no acquisition, no slot timeline movement; its yaw and basis
    /// assertions alone would be vacuous, since a turret without a target keeps the authored
    /// heading), and LinkedTurretWithGunModelIdZero_SeededValidTarget_DoesNotSteer_WhileSameRecordWithGunSteers
    /// proves the tick half (a valid target pair seeded into the slot moves neither yaw nor
    /// basis, while the same record with its gun steers every frame). The seeded test is guard
    /// coverage only: no test shows a gunless turret acquiring a target through the scene.
    ///
    /// Ported (todo 77): the +0xC command queue opcodes 0x29..0x2D of func_8002CB20
    /// (gDispatchModelVariantCommands.c:72-85, C harness leaf_fewmore_b_harness.c:131, marker
    /// 8002CB20). Ops 0x29..0x2C write <see cref="Mode"/> (+0xDE = op - 0x28) and
    /// <see cref="Kind"/> (+0xDC = argument). Op 0x2D sets flag 0x04 at +0xDF for a zero argument
    /// and clears it for a non-zero one. <see cref="DispatchModelVariantCommands"/> consumes all of
    /// them before the model guard, exactly like retail (gUpdatePropTick.c:170-171). The scheduler's
    /// own pass (8005FFB8.c, opcodes 0x1E..0x26) is the only other consumer of the queue.
    /// Readers in gUpdatePropTick: +0xDE at :188 (mode 0 turns to yaw + 0x800) and :195 (the class
    /// selector of the prop's gFindTargetEntity search), +0xDC at :195 (the class value), and flag
    /// 0x04 at :173. Bit 0x04 does not end the tick: it is tested after the scheduler step at :172
    /// and jumps only past the spin and steering blocks to the animation step at :293-296.
    /// Still unported for this type-8 Csac twin: the 0x2E model swap (it needs unk16 == 0x1E, asm
    /// 0x8002CBC4, which a type-8 gun never is, so the opcode is consumed without effect). Todo 251
    /// added the :293-296 animation step, which the kind-6/Cact twin
    /// (<see cref="LinkedPropPlacement"/>) already ran; see <see cref="StepAnimation"/>.
    ///
    /// Shipped-data reachability for a type-8 gun: none. Two independent decodes of every RPNS
    /// pool and every Cfun tEXT blob of the 15 shipped MIS files agree; the DEM files carry no
    /// Cact/Csac requests. Both decodes apply the operand-stack semantics of func_80069D68
    /// (gInterpretEntityScript.c:179-411; sends are op 56 tag or self, 57 group, 58 team). They start
    /// from every record script word (header +0x24/+0x28/+0x2C) and every post-NUL offset, fork at
    /// op 20, and add a brute-force decode from every byte of every file. The only sends with an
    /// opcode operand in 0x29..0x2D are four 0x2D sends, all with immediate operands, and no send
    /// has a computed opcode. Sites (op byte):
    /// - M3B pool 0x1fb (tag 55, arg 1) and 0x318 (tag 55, arg 0);
    /// - M4A1 pool 0x153 (tag 163, arg 0) and 0x580 (group 32, arg 0).
    /// Receivers are picked at send time from the unit list:
    /// - tag u16 obj +0x14 (func_8004DC64), group u8 obj +0x17 (func_8004DD68), team u8 obj +0x18
    ///   (func_8004DDF4). These are copied from the tACT record by func_8002A5F4
    ///   (gInitEntityBase.c:119-122).
    /// - Tag 55 (M3B) and tag 163 (M4A1) resolve to type-6 Cact records; group 32 resolves to the
    ///   type-6 records 396/421 and the type-20 Csac record 399.
    /// - M3B carries no type-8 record. No M4A1 type-8 record has id 163 or group 32.
    /// The only C producers of the +0xC slots go through func_8004DA84 (jal at 0x8004DC04 retry
    /// func_8004DB74, 0x8004DD30 tag, 0x8004DDBC group, 0x8004DE48 team, 0x8006A410 script VM).
    /// The type-6 receivers run the same gUpdatePropTick (gGetEntityHandlerForType.c:64-69) through
    /// LinkedPropPlacement, so the handler is live in shipped data there. Only an edited mission
    /// reaches it on a type-8 gun.
    ///
    /// Ported search branch (todo 77): the steering prop without a fixed target and a non-zero
    /// mode runs its own gFindTargetEntity search every 1500 ticks (gUpdatePropTick.c:192-233) over
    /// the entity's block in the attack world (<paramref name="ctx"/>/>, the port's entry of the
    /// D_800A8F90 table) and the candidate table (<paramref name="world"/>). Without an attack
    /// world the search finds nothing and the prop falls back to the heading. The range test of
    /// :206 subtracts both obj +0x68 radii (<see cref="EnemyEntity.Radius68"/>) from the vector
    /// length, exactly like the C.
    /// </summary>
    internal void Tick(int dt, EnemyEntity? ctx, EnemyWorld? world, UnitAnimation? animation)
    {
        // :173 (asm 0x8002CC9C): flag 0x04 skips the spin and steering blocks; the caller
        // already ran the scheduler step (:172) and retail still runs the animation step.
        if ((PropFlags & 4) != 0)
        {
            StepAnimation(dt, animation);                                        // :173 goto done
            return;
        }
        if ((PropFlags & 2) != 0)                                               // :174
        {
            // :175-178: the flag-2 spin, the same block as the kind-6 Cact twin
            // (LinkedPropPlacement.Tick): yaw += dt * speed wrapped into 0..0xFFF, then
            // gBuildRotationMatrix(timer, 0, yaw) (func_800188D0) over the nine rotation words
            // of TurretPose - the +0x50 attachment translation stands - and the current frame
            // vertex re-transformed into +0x5C. :179 goto done: the steering half never runs.
            Yaw = (Yaw + dt * Speed) & 0xFFF;
            MechWalker.RotationMatrix(Timer, 0, Yaw, TurretPose.W);
            var (spinX, spinY, spinZ) = LinkedPropPlacement.FrameVertex(GunModel, animation?.Frame ?? 0);
            ReferenceVertex = Gte.TransformWorld(Gte.Load(TurretPose), spinX, spinY, spinZ);
            StepAnimation(dt, animation);                                        // :179 goto done
            return;
        }
        if ((PropFlags & 1) == 0)                                                // idle prop (:193)
        {
            StepAnimation(dt, animation);
            return;
        }

        int desiredYaw = Heading, desiredPitch = 0;                            // fallback (:232-233)
        EnemyEntity? target = Slot.Target18;
        EnemyEntity? aim = null;
        if ((PropFlags & 0x10) != 0)
        {
            // :183: fixed target at +0xB8 while +0xBC still equals target->id.
            if (target is not null && Slot.Target18Value == target.Id)
                aim = target;
        }
        else if (Mode == 0)
        {
            // :188-191: a steering prop without a fixed target and mode 0 aims at yaw + 0x800
            // instead of running the 1500-tick target search; as the aim is relative to the live
            // yaw, the prop keeps turning by dt * speed every tick. The goto skips the yaw/pitch
            // derivation below (pitch stays 0).
            desiredYaw = (Yaw + 0x800) & 0xFFF;
        }
        else
        {
            // :193-198: the prop's own 1500-tick search. gFindTargetEntity(self, mode, type, 1,
            // range << 4, 0xffff0000, 0): the mode byte (+0xDE) selects the class filter and the
            // kind halfword (+0xDC) is the class value - both written by the opcodes 0x29..0x2C -
            // with the nearest candidate (search mode 1) inside range << 4 and no priority flag.
            Timer = unchecked((short)(Timer - dt));
            if (Timer <= 0)
            {
                Found = FindPropTarget(ctx, world);
                Timer = 1500;
                if (Found is not null) FoundId = Found.Id;
            }
            // :200-208: a stale found pair (the object was recycled) or a target outside
            // range << 4 falls back to the heading. gVectorLength3D(delta) - (target->radius +
            // self->radius) < range << 4: both radii are the candidates' and the turret's own
            // obj +0x68 (see <see cref="EnemyEntity.Radius68"/>).
            if (Found is { } found && found.Id == FoundId
                && unchecked(Mech.MechMath.VectorLength3D(found.Vec5CX - ReferenceVertex.X,
                    found.Vec5CY - ReferenceVertex.Y, found.Vec5CZ - ReferenceVertex.Z)
                    - (found.Radius68 + (ctx?.Radius68 ?? 0))) < (Range << 4))
                aim = found;
        }
        if (aim is not null)
        {
            // :184-186, :201-203: aim at the target's +0x5C vector (asm 0x8002CD2C-0x8002CD48
            // reads both entities' +0x5C).
            int dx = aim.Vec5CX - ReferenceVertex.X;
            int dy = aim.Vec5CY - ReferenceVertex.Y;
            int dz = aim.Vec5CZ - ReferenceVertex.Z;
            desiredYaw = LobMotion.Atan2(dx, dz) & 0xFFF;                       // :210
            // :211-214, :249: pitch only for the flag-8 prop, clamped to +-512.
            desiredPitch = (PropFlags & 8) != 0 ? PitchTowards(dx, dy, dz) : 0;
        }

        // rotate (:235-291)
        if (Yaw != desiredYaw && (PropFlags & 0x40) != 0)
        {
            int limit = (desiredYaw - Heading) & 0xFFF;
            if (limit > 0x800) limit -= 0x1000;
            if (limit < -0x300) desiredYaw = (Heading - 0x300) & 0xFFF;
            else if (limit > 0x300) desiredYaw = (Heading + 0x300) & 0xFFF;
        }
        if (Yaw != desiredYaw || Pitch != desiredPitch)
        {
            if (Yaw != desiredYaw)
                Yaw = (Yaw + StepAngle(dt, Speed, desiredYaw - Yaw)) & 0xFFF;
            if (Pitch != desiredPitch)
                Pitch = (Pitch + StepAngle(dt, Speed, desiredPitch - Pitch)) & 0xFFF;
            // gBuildRotationMatrix(yaw, pitch, 0, matrix): func_800188D0 with the yaw in the
            // first slot; the translation words (+0x50) keep the attachment, so only the nine
            // rotation words of TurretPose are rewritten.
            ScriptRender.Rotation(Yaw, Pitch, 0).W.CopyTo(TurretPose.W, 0);
            // gGteTransformVerticesWide of the current frame vertex into +0x5C (:283-288).
            var (frameX, frameY, frameZ) = LinkedPropPlacement.FrameVertex(GunModel, animation?.Frame ?? 0);
            ReferenceVertex = Gte.TransformWorld(Gte.Load(TurretPose), frameX, frameY, frameZ);
        }
        StepAnimation(dt, animation);                                            // :293-296 done:
    }

    /// <summary>
    /// gUpdatePropTick.c:293-296 (<c>done:</c>): when the model carries a clip table,
    /// <c>gAdvanceAnimTrack(self, self-&gt;anim, dt, 0)</c> (func_80044B34) steps the track and
    /// <c>gSetModelFrame(&amp;self-&gt;model, self-&gt;animFrame)</c> (func_800175F8) commits the frame to
    /// obj +0x70, which the next tick's spin (:178) and steering (:288) transform. Every behaviour
    /// branch reaches this label, flag 0x04 included (gUpdatePropTick.c:173).
    ///
    /// Latent in shipped data: the step only runs when the gun model carries clips
    /// (<see cref="UnitAnimation.IsAnimated"/>), and every shipped PA type-8 record's gun (Cobj 20)
    /// is static - the census of the CONFT defenders in <see cref="Create"/> is the same one the
    /// todo-232 spin note records. The kind-6/Cact twin runs the identical step through
    /// <see cref="LinkedPropPlacement.StepMessage6"/>.
    /// </summary>
    private static void StepAnimation(int dt, UnitAnimation? animation)
    {
        if (animation is { IsAnimated: true } anim)
            anim.Advance(dt, 0);
    }

    /// <summary>
    /// gUpdatePropTick.c:195: <c>gFindTargetEntity(self, self->mode, self->type, 1, self->range &lt;&lt; 4,
    /// 0xffff0000, 0)</c> through the port's func_8004E80C (EnemyAttackScheduler.FindTargetEntity):
    /// class filter = mode, class value = kind, nearest candidate, no priority flag.
    /// </summary>
    private EnemyEntity? FindPropTarget(EnemyEntity? ctx, EnemyWorld? world)
    {
        if (ctx is null || world is null) return null;
        return EnemyAttackScheduler.FindTargetEntity(ctx, world.Entities.ToArray(),
            Mode, Kind, 1, Range << 4, unchecked((int)0xFFFF0000), 0, () => (int)world.Random());
    }

    /// <summary>
    /// gUpdatePropTick.c:215-249: octagonal planar distance of the delta, then
    /// pitch = -(atan2(dy, planar) &lt;&lt; 12) &gt;&gt; 12 clamped to +-512.
    /// </summary>
    internal static int PitchTowards(int dx, int dy, int dz)
    {
        int a = Math.Abs(dx), b = Math.Abs(dz);
        if (a < b) (a, b) = (b, a);
        if ((a >> 1) < b)
        {
            int c = a + b;
            int v = (c << 6) + (c << 3) + (c << 1) + a + (b << 5);
            b = a - b;
            a = v >> 7;
        }
        int planar = a + (b >> 2) - (b >> 6);
        int pitch = (-(LobMotion.Atan2(dy, planar) << 12)) >> 12;
        return pitch < -512 ? -512 : pitch > 512 ? 512 : pitch;
    }

    /// <summary>
    /// func_8002CB20 gDispatchModelVariantCommands (gDispatchModelVariantCommands.c:61-88, asm
    /// 0x8002CB20-0x8002CC0C) on the owner's four +0xC slots: op 0 ends the walk; 0x29..0x2C store
    /// mode = op - 0x28 at +0xDE and the zero-extended argument as the +0xDC halfword; 0x2D sets
    /// flag 0x04 at +0xDF for argument 0 and clears it otherwise; 0x2E rebinds the model only for
    /// unk16 == 0x1E, which a type-8 gun never is, so it is consumed without effect here. Every
    /// consumed slot is removed through func_8002A5B4 without advancing the index, so the slot
    /// shifted into its place is examined next; an unknown opcode stays queued and advances.
    /// </summary>
    internal void DispatchModelVariantCommands(EntityCommandQueue commands)
    {
        for (int i = 0; i < EntityCommandQueue.SlotCount;)
        {
            var (op, arg) = commands[i];
            if (op == 0) break;                                               // asm 0x8002CB48
            switch (op)
            {
                case 0x29:
                case 0x2A:
                case 0x2B:
                case 0x2C:
                    Mode = op - 0x28;                                         // asm 0x8002CB80
                    Kind = arg;                                               // asm 0x8002CB88 (lbu -> sh)
                    break;
                case 0x2D:
                    if (arg != 0) PropFlags &= ~4;                            // asm 0x8002CB9C
                    else PropFlags |= 4;                                      // asm 0x8002CBB0
                    break;
                case 0x2E:
                    // asm 0x8002CBC4: unk16 (+0x16, the entity type) must be 0x1E; this
                    // placement only exists for type 8, so no model rebind can follow.
                    break;
                default:
                    i++;                                                     // asm 0x8002CBF0-F4
                    continue;
            }
            commands.RemoveAt(i);                                             // func_8002A5B4
        }
    }

    /// <summary>
    /// One rate-limited angle advance of gUpdatePropTick.c:250-258/273-281: the difference is
    /// wrapped into -0x800..0x800, the step is dt * speed clamped to the absolute difference and
    /// signed like it. Shared with the kind-6 prop (<see cref="LinkedPropPlacement"/>).
    /// </summary>
    internal static int StepAngle(int dt, int speed, int rawDiff)
    {
        int diff = rawDiff & 0xFFF;
        if (diff > 0x800) diff -= 0x1000;
        int step = dt * speed;
        int magnitude = Math.Abs(diff);
        if (magnitude < step) step = magnitude;
        return diff < 0 ? -step : step;
    }
}

/// <summary>
/// The live type-11 base a type-8 <c>Csac</c> unit spawns at <c>obj +0x104</c>
/// (<c>gInitObjectFromDef.c:280-301</c>): the Csac twin of the Cact path's
/// <see cref="LinkedPropBaseEntity"/>. <c>gSpawnQueuedEntity</c> gives it its own runtime id and
/// <c>D_8009FA40</c> membership, <c>gInitType11Entity</c> (<c>gInitType11Entity.c:119-189</c>) its
/// own model instance - so its own <c>+0x68</c> radius and its own pair collisions, which is how a
/// shot reaches the base of a standing turret - and <c>:298</c> the <c>+0xB4</c> back-link to the
/// unit. Messages 11/14 forward to that unit's <c>gHandleLinkedPropEntity</c> (<c>8002DEA8.c:84-90</c>),
/// message 9 is swallowed while the link is set (<c>:79-83</c>), message 10 answers the <c>:70-78</c>
/// identity test and message 6 runs the animation step of <c>:91-96</c>.
/// </summary>
public sealed class CsacLinkedBaseEntity : LiveEntity, ICsacNodeId
{
    internal CsacLinkedBaseEntity(
        EntityRecord record,
        Model model,
        Gte.Mat pose,
        SpawnedCsacUnit? parent,
        UnitAnimation? animation)
    {
        Record = record;
        Model = model;
        Basis = pose.W;
        X = pose.Tx;
        Y = pose.Ty;
        Z = pose.Tz;
        Team = record.Team;
        Group = record.U8(0x1D);
        // gInitEntityBase (8002A5F4.c:118,120): the live team/group bytes at obj +0x18/+0x17,
        // seeded from the same record words as the read-only views above; the 0x42/0x43 command
        // arms write the live bytes (gDispatchQueuedEntityCommands.c:145-150) and the message-12
        // selectors 7/8 read them.
        Team18 = (byte)record.Team;
        Group17 = (byte)record.U8(0x1D);
        Parent = parent;
        Animation = animation;

        // gInitEntityBase (8002A5F4.c:108-138) reads the type-11 spawn's source record - the same
        // st block as the parent unit (gInitObjectFromDef.c:285 def.state = st), except that the
        // parent's message-2 arm sets st+0x20 to 0 when tACT +0x40 bit 0x40 is set (:289-292) and
        // clears st+0x21 (:294) around the spawn, so +0x20/+0x21 differ from the parent's. The
        // base's def passes a zero offset word (:286 `def.zero = 0`, asm 0x8002C620
        // `sw $zero, 0x1C($sp)`), so the `off == 0` arm zeroes the script slots +0x94..+0x9C
        // (gInitEntityBase.c:108-114): the base runs no damage or retire script of its own.
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)((record.U8(0x40) & 0x40) != 0 ? 0 : record.U8(0x20));   // :289-292
        Word21 = 0;                                                              // :294
        Uv92 = (byte)record.U8(0x22);                                            // 8002A5F4.c:116-117
        Uv93 = (byte)record.U8(0x23);
        Flags = record.Flags & 0xFFBFFFFFu;                                       // 8002A5F4.c:133-135
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        Flags = (Flags | 0x11) & 0xFFEFDEF7u;                                     // gInitType11Entity.c:141
        Flags |= 0x200000u;                                                       // gInitObjectFromDef.c:299
        Flags |= PairGateFlag;                                                    // gInitObjectFromDef.c:300 (:301 on the unit)

        // gInitType11Entity.c:181-186: the clip table starts the base's own track, then frame
        // unk70 (0 at spawn) of the base model is transformed into obj +0x5C.
        Coord = CollisionCoord.FromModel(X, Y, Z, model, 0, pose.W);
    }

    /// <summary>Original <c>Csac</c> mission record (the unit's tACT block).</summary>
    public EntityRecord Record { get; }

    /// <summary>obj +0x28: the type-11 base model, <c>record.Model(1)</c>.</summary>
    public Model Model { get; }

    /// <summary>obj +0x2C matrix: the placement basis <c>gInitType11Entity</c> built.</summary>
    public int[] Basis { get; }

    /// <summary>World X (<c>obj +0x50</c>).</summary>
    public int X { get; }

    /// <summary>World Y (<c>obj +0x54</c>).</summary>
    public int Y { get; }

    /// <summary>World Z (<c>obj +0x58</c>).</summary>
    public int Z { get; }

    /// <summary>Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>).</summary>
    public int Team { get; }

    /// <summary>Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>).</summary>
    public int Group { get; }

    /// <summary>The type-8 unit this base belongs to (<c>obj +0xB4</c>, gInitObjectFromDef.c:298).</summary>
    public SpawnedCsacUnit? Parent { get; }

    /// <summary>
    /// The base's animation track (<c>gInitType11Entity.c:181-183</c> <c>gSetAnimClipTable</c>,
    /// stored at entity +0x120), or null when its model carries no clip table. No shipped Csac
    /// type-8 record has one (todo 251 census), so the step stays latent in shipped data.
    /// </summary>
    public UnitAnimation? Animation { get; }

    /// <summary>Number of message-6 ticks delivered to this entity.</summary>
    public int Message6Count { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => Record.Id;

    /// <summary>Dispatch type 11 (the byte <c>gGetEntityHandlerForType.c:72-73</c> routes here).</summary>
    public override int DispatchType => 11;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => Coord;

    int ICsacNodeId.RecordId => RecordId;
    short ICsacNodeId.NodeId => unchecked((short)RecordId);
    int ICsacNodeId.DispatchType => DispatchType;
    int ICsacNodeId.X => X;
    int ICsacNodeId.Y => Y;
    int ICsacNodeId.Z => Z;
    /// <summary>
    /// obj +0x68: answered as 0 like the Cact twin (<see cref="LinkedPropBaseEntity"/>), whose
    /// map-zone box test also reads 0; the frame radius stays in <see cref="Coord"/>.
    /// </summary>
    int ICsacNodeId.Radius => 0;
    int ICsacNodeId.Field17 => Group;
    int ICsacNodeId.Field18 => Team;

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case LiveObjectRegistry.MessageFrameTick:
                // 8002DEA8.c:91-96: while model->unk10 (the clip table) is set, gAdvanceAnimTrack
                // and gSetModelFrame run on the tick's delta. gInitType11Entity.c:181-183 gave the
                // base its own track, so this is the base's animation, not the unit's.
                Message6Count++;
                StepAnimation(data is int dt ? dt : 0);
                return 0;
            case 10:
                // 8002DEA8.c:70-78: child = obj +0xB4; the answer is child != data, cleared when
                // the child's own +0x100 is the payload. A type-8 unit leaves +0x100 at 0
                // (gInitObjectFromDef.c:337-339), so only the back-link can clear the answer.
                return ReferenceEquals(Parent, data) ? 0 : 1;
            case 9:
                // 8002DEA8.c:79-83: a base with a parent swallows the countdown message.
                if (Parent is not null) return 0;
                return BaseHandler(message, this, world, data);
            case 11:
            case 14:
                // 8002DEA8.c:84-90: the damage goes to the parent's gHandleLinkedPropEntity, which
                // applies it to the unit and mirrors flag/health back onto this slot.
                if (Parent is { } damageParent)
                {
                    _ = damageParent.HandleMessage(message, world, data);
                    return 0;
                }
                return BaseHandler(message, this, world, data);
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// 8002DEA8.c:91-96: <c>gAdvanceAnimTrack(self, self-&gt;unkA0, data, 0)</c> followed by
    /// <c>gSetModelFrame(&amp;self-&gt;model, self-&gt;unkAC)</c> - the same step
    /// <see cref="LinkedTurretPlacement.StepAnimation"/> runs for the type-8 gun. Latent in
    /// shipped data: every shipped type-8 record's second Cobj is static.
    /// </summary>
    private void StepAnimation(int dt)
    {
        if (Animation is { IsAnimated: true } anim)
            anim.Advance(dt, 0);
    }
}
