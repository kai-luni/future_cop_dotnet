using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// A linked prop of the kinds gGetEntityHandlerForType.c:64-69 routes to gHandleLinkedPropEntity
/// (6, 8, 30, 33, 36): the message-2 init of gInitObjectFromDef (func_8002C584) and the
/// message-6 tick gUpdatePropTick (func_8002CC30) over the fields that init writes. Kind 6
/// spawns no child entity; kinds 8/33/36 spawn the type-11 base at obj +0x104 (:280-299) whose
/// frame vertex 0 places the parent (:385-386), carried here as <see cref="BaseModel"/>/
/// <see cref="BasePose"/>; kind 30 spawns none and inits four model refs at +0x108 (:337-353).
/// Retail runs the same two functions for the Csac type-8 gun, which the port keeps in
/// <see cref="LinkedTurretPlacement"/> because that placement also carries the type-11 base the
/// scene draws for a spawned unit. The steering half of <see cref="Tick"/> and the queue walk of
/// <see cref="DispatchModelVariantCommands"/> are the type-8 twin's; the angle helpers are shared.
/// </summary>
public sealed class LinkedPropPlacement
{
    private LinkedPropPlacement() { }

    /// <summary>obj +0x28: the prop's own model, the record's first Cobj (<see cref="EntityRecord.Model()"/>).</summary>
    public Model? Model { get; private set; }
    /// <summary>obj +0x2C matrix and +0x50 position: the heading matrix over the ground placement.</summary>
    public Gte.Mat Pose { get; private set; }
    /// <summary>obj +0xEC heading: the authored spawn heading (tACT +0x38), the fallback aim.</summary>
    public int Heading { get; private set; }
    /// <summary>obj +0xF2 yaw, stepped towards the desired angle each tick.</summary>
    public int Yaw { get; private set; }
    /// <summary>obj +0xF4 pitch, stepped towards the desired angle each tick.</summary>
    public int Pitch { get; private set; }
    /// <summary>obj +0xE8 speed: the per-tick angle step is dt * speed.</summary>
    public int Speed { get; private set; }
    /// <summary>obj +0xDF, derived from tACT +0x40 exactly like gInitObjectFromDef.c:357-385.</summary>
    public int PropFlags { get; private set; }
    /// <summary>obj +0xDC: the search class the opcodes 0x29..0x2C store; seeded from tACT +0x36.</summary>
    public int Kind { get; private set; }
    /// <summary>obj +0xDE: the mode byte the opcodes 0x29..0x2C store; seeded from tACT +0x35.</summary>
    public int Mode { get; private set; }
    /// <summary>obj +0xEA range: tACT +0x3E, the search radius as <c>range &lt;&lt; 4</c>.</summary>
    public int Range { get; private set; }
    /// <summary>obj +0xF0 timer: the 1500-tick reload of the prop's own search.</summary>
    public int Timer { get; private set; }
    /// <summary>obj +0xE0 found: the entity the prop's own gFindTargetEntity returned.</summary>
    public EnemyEntity? Found { get; private set; }
    /// <summary>obj +0xE4 foundId: the id of <see cref="Found"/> at the search that found it.</summary>
    public int FoundId { get; private set; }
    /// <summary>obj +0xA0: the attack scheduler slot initialized from the tACT descriptor at +0x24.</summary>
    public AttackSlot Slot { get; } = new();
    /// <summary>obj +0xB8 (= <see cref="Slot"/> +0x18): the acquired target, or null when absent.</summary>
    public LinkedTurretTarget? Target => Slot.Target18 is { } t
        ? new LinkedTurretTarget(t.Id, t.Vec5CX, t.Vec5CY, t.Vec5CZ)
        : null;
    /// <summary>obj +0xBC (= <see cref="Slot"/> +0x1C): the cached target id.</summary>
    public int TargetId => Slot.Target18Value;
    /// <summary>
    /// obj +0x5C: the model's current frame vertex (frame[self->frame]) under the current pose,
    /// recomputed at spawn and whenever the spin or steering block rebuilds the matrix
    /// (gInitObjectFromDef.c:395-397, gUpdatePropTick.c:178/288).
    /// </summary>
    public (int X, int Y, int Z) ReferenceVertex { get; private set; }

    /// <summary>obj +0x104's type-11 base model (record.Model(1)) for kinds 8/33/36, else null.</summary>
    public Model? BaseModel { get; private set; }
    /// <summary>
    /// Instance matrix of <see cref="BaseModel"/> (<c>gInitType11Entity.c:160-180</c>) for
    /// kinds 8/33/36, else null. The parent's <see cref="Pose"/> origin is this base's frame vertex 0
    /// (<c>gInitObjectFromDef.c:385-386</c>).
    /// </summary>
    public Gte.Mat? BasePose { get; private set; }
    /// <summary>
    /// The second (type-6) child spawned at <c>obj +0x100</c> for kind 33 (<c>0x21</c>,
    /// <c>gInitObjectFromDef.c:303-325</c>), placed at the type-11 base's part-1 vertex with
    /// heading <c>tACT +0x42</c> and model <c>record.Model(2)</c>; null for every other kind.
    /// </summary>
    public LinkedPropPlacement? Child { get; private set; }

    /// <summary>
    /// gInitObjectFromDef for a Cact linked-prop record of kind 6, 8, 30, 33 or 36: the entity
    /// base the loader already built (gInitEntityBase through func_8002AD58 message 2), the child
    /// branch of the kind (none for 6 and 30, the type-11 base for 8/33/36, plus the second
    /// type-6 child for 33), the +0xDF flags and the steering fields from tACT +0x40, the heading
    /// matrix, the placement (the ground point of :387-391 without a child, the base's frame
    /// vertex 0 with one, :385-386), the unconditional attack slot (func_80060668 over st+0x24)
    /// and the frame vertex transformed into +0x5C (:395-397). Returns null for any other type,
    /// and for a kinds 8/33/36 record whose base model the port cannot place (missing or scripted
    /// base). The base's slope branch (tACT +0x44 bit 0, gInitType11Entity.c:163-169) runs
    /// when <paramref name="probeGround"/> supplies the func_80066F78 surface normal; without a
    /// probe the base keeps the yaw-only pose, the pre-todo-231 port behaviour.
    /// </summary>
    internal static LinkedPropPlacement? Create(EntityRecord record, Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight, AttackDefinitionTable? attackTable,
        Func<Vec3, GroundProbe>? probeGround = null)
    {
        if (record.Source.Length < 0x41)                                          // tACT +0x40 is the last byte read
            return null;
        // gGetEntityHandlerForType.c:64-69 routes kinds 6, 8, 30, 33 and 36 to gHandleLinkedPropEntity,
        // whose message 2 is this same gInitObjectFromDef; the child branches differ per kind.
        int kind = record.Type;
        bool childBase = kind is 8 or 33 or 36;                                   // :280 (0x24 = kind 36)
        if (kind != 6 && !childBase && kind != 30)
            return null;

        int modelId = record.Model();
        Model? model = modelId != 0 ? resolveModel(modelId) : null;
        int heading = unchecked((short)record.U16(0x38));

        Model? baseModel = null;
        Gte.Mat? basePose = null;
        List<Vertex>? baseVerts = null;
        Gte.Mat pose;
        if (childBase)
        {
            // :280-299: the type-11 child is spawned with the record's own def (base model =
            // record.Model(1)); :385-386 then takes the parent's position from its vertex 0.
            // The base is the live LinkedPropBaseEntity of CactLinkedPropLoader; the slope branch
            // of gInitType11Entity (tACT +0x44 bit 0, gGetGroundHeight basis) runs through
            // LinkedBasePoses when the caller supplies the surface-normal probe (todo 231). A base
            // model with a clip table is accepted: gInitType11Entity.c:181-183 starts its track at
            // spawn and message 6 advances it (8002DEA8.c:91-96).
            int baseId = record.Model(1);
            if (baseId == 0 || resolveModel(baseId) is not { IsScripted: false } bm
                || bm.Header.Length <= 9
                || !bm.Vertices.TryGetValue(1, out baseVerts)
                || (byte)bm.Header[9] >= baseVerts.Count)
                return null;
            baseModel = bm;
            var poses = LinkedTurretPlacement.LinkedBasePoses(
                record, resolveModel, querySurfaceHeight, bm, (byte)bm.Header[9], probeGround);
            pose = poses.ParentPose;
            basePose = poses.BasePose;
        }
        else
        {
            // gInitObjectFromDef.c:387-391: no child, so the position is the record's x/z on the
            // ranked surface plus the lift; the rank mapping of st+0x34 is the base's.
            int selector = (sbyte)record.U8(0x34);
            int rank = selector == 0 ? -1 : selector == 1 ? -2 : selector - 2;
            int lift = (short)record.U16(0x3A) << 4;
            pose = ScriptRender.Rotation(heading, 0, 0) with
            {
                Tx = record.X, Ty = querySurfaceHeight(record.X, record.Z, rank) + lift, Tz = record.Z,
            };
        }

        var placement = CreatePlacement(record, heading, model, baseModel, basePose, pose, attackTable);
        if (kind == 33)
        {
            // gInitObjectFromDef.c:303-321: swap st->unk38 with st->unk42, swap request +0x04
            // (aRSL entries 0..1) with +0x24 (aRSL entries 4..5 -> record.Model(2)), set
            // st->unk04 = 6, spawn child obj->unk100, and place it at the type-11 base's part-1
            // vertex (gTransformPartVertex(base + 0x28, 1, child + 0x50)) before transforming +0x5C.
            int childHeading = unchecked((short)record.U16(0x42));
            int childModelId = record.Model(2);
            Model? childModel = childModelId != 0 ? resolveModel(childModelId) : null;
            // gTransformPartVertex.c:86 indexes model->parts[part] - byte `part` of the 4DGI word
            // at +0x30 - with no bounds check, so retail reads past the frame's vertex list when
            // the record's part-1 index is out of range (undefined adjacent memory, not part 0).
            // Deviation: the port cannot reproduce that read and refuses the record instead of
            // substituting the part-0 index, which would place the child on a defined vertex
            // retail never uses.
            int part1Index = (byte)(baseModel!.Header[9] >> 8);
            if (part1Index >= baseVerts!.Count)
                return null;
            var part1Vertex = baseVerts[part1Index];
            var (cx, cy, cz) = Gte.TransformWorld(Gte.Load(basePose!.Value), part1Vertex.X, part1Vertex.Y, part1Vertex.Z);
            var childPose = ScriptRender.Rotation(childHeading, 0, 0) with { Tx = cx, Ty = cy, Tz = cz };
            placement.Child = CreatePlacement(record, childHeading, childModel, null, null, childPose, attackTable);
        }
        return placement;
    }

    private static LinkedPropPlacement CreatePlacement(
        EntityRecord record,
        int heading,
        Model? model,
        Model? baseModel,
        Gte.Mat? basePose,
        Gte.Mat pose,
        AttackDefinitionTable? attackTable)
    {
        int propFlags = 0;
        int speed = 0;
        int mode = 0, kindValue = 0, range = 0, timer = 0;
        int tACT = record.U8(0x40);
        if ((tACT & 1) != 0) propFlags = 0x10;                                   // fixed target +0xB8
        if ((tACT & 2) != 0) propFlags |= 8;                                      // pitch aim
        if ((tACT & 4) != 0 || (tACT & 1) != 0)
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 218) >> 4;        // steering speed
            propFlags |= 1;
            range = record.U16(0x3E);
            mode = record.U8(0x35);
            kindValue = record.U16(0x36);
        }
        if ((tACT & 8) != 0)
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 300) >> 4;
            timer = heading;                                                      // the spin block's x rotation
            propFlags |= 2;
        }
        if ((tACT & 0x10) != 0) propFlags |= 0x20;                                // ground object
        if ((tACT & 0x20) != 0) propFlags |= 0x40;                                // heading +-0x300 limit

        // Retail dereferences obj +0x28 for the frame table unconditionally (:395); the port
        // tolerates a record without a resolvable model and leaves the frame vertex at zero.
        short frameX = 0, frameY = 0, frameZ = 0;
        if (model is { FrameBounds.Count: > 0 } && model.FrameBounds[0] is { Length: >= 3 } frame)
        {
            frameX = frame[0];
            frameY = frame[1];
            frameZ = frame[2];
        }

        var placement = new LinkedPropPlacement
        {
            Model = model,
            BaseModel = baseModel,
            BasePose = basePose,
            Pose = pose,
            Heading = heading,
            Yaw = heading,
            Pitch = 0,
            Speed = speed,
            PropFlags = propFlags,
            Mode = mode,
            Kind = kindValue,
            Range = range,
            Timer = timer,
        };
        placement.ReferenceVertex = Gte.TransformWorld(Gte.Load(pose), frameX, frameY, frameZ);

        // gInitAttackSchedulerSlot(st+0x24, obj +0xA0) is unconditional (gInitObjectFromDef.c:393).
        if (attackTable is not null)
            EnemyAttackScheduler.InitSlot(placement.Slot, LinkedTurretPlacement.ReadDescriptor(record), attackTable);
        return placement;
    }

    /// <summary>
    /// Runs the full message-6 <c>gUpdatePropTick</c> (<c>func_8002CC30</c>) sequence shared by
    /// <c>Csac</c>-spawned and <c>Cact</c>-loaded type-6 linked props: variant command dispatch
    /// (<c>:170</c>), the <c>+0x28</c> model guard (<c>:171</c>), attack scheduler step (<c>:172</c>),
    /// steering (<c>:173-291</c>), and animation advance (<c>:293-296</c>).
    /// </summary>
    internal void StepMessage6(
        int dt,
        EntityCommandQueue? commands,
        EnemyEntity? attackOwner,
        EnemyWorld? attackWorld,
        UnitAnimation? animation,
        Action? syncAttackOwner)
    {
        // Both gDispatchModelVariantCommands (gUpdatePropTick.c:170) and the scheduler's own
        // +0xC pass (gUpdatePropTick.c:172 -> gStepAttackScheduler.c:165-167 -> func_8005FFB8)
        // operate on the same four obj +0x0C slots of the host entity.
        if (commands is not null && attackOwner is not null)
            attackOwner.BindCommandQueue(commands);
        if (commands is not null && commands[0].Kind != 0)
            DispatchModelVariantCommands(commands);
        if (Model is not null)
        {
            if (attackOwner is not null && attackWorld is not null && Slot.Definition is not null)
            {
                syncAttackOwner?.Invoke();
                EnemyAttackScheduler.Step(Slot, dt, attackOwner, null, 1, attackWorld);
            }
            Tick(dt, attackOwner, attackWorld, animation);
        }
        if (animation is { IsAnimated: true } anim)
            anim.Advance(dt, 0);
    }

    /// <summary>
    /// gUpdatePropTick.c:178 (spin) and :288 (steering) transform
    /// <c>&amp;self-&gt;model-&gt;frames-&gt;frame[self-&gt;frame]</c> - the frame the previous tick's
    /// animation step committed to obj +0x70 (<c>gSetModelFrame</c>, func_800175F8) - not the frame-0
    /// vertex the spawn seeded (gInitObjectFromDef.c:395-397). <paramref name="frame"/> is
    /// <c>self-&gt;frame</c> (<see cref="UnitAnimation.Frame"/>); a model without a 3DBB record, or an
    /// index past the table, keeps the zero vertex the port already tolerates.
    /// </summary>
    internal static (short X, short Y, short Z) FrameVertex(Model? model, int frame)
    {
        if (model is { } m && (uint)frame < (uint)m.FrameBounds.Count
            && m.FrameBounds[frame] is { Length: >= 3 } record)
            return (record[0], record[1], record[2]);
        return (0, 0, 0);
    }

    internal static EnemyEntity CreateAttackOwner(EnemyWorld attackWorld, int entityType, int team, int recordId)
    {
        var owner = attackWorld.NewOwner();
        owner.Mode16 = (byte)entityType;
        owner.Type18 = (byte)team;
        owner.Word14 = (ushort)recordId;
        owner.LineOfSightProbe = attackWorld.DefaultLineOfSightProbe;
        return owner;
    }

    internal void SyncAttackOwner(EnemyEntity owner, int x, int y, int z, int team, uint flags)
    {
        owner.PositionX = x;
        owner.PositionY = y;
        owner.PositionZ = z;
        // The same +0x5C / +0x44..+0x4C words of the kind-6 prop (gInitObjectFromDef.c:395-397,
        // gUpdatePropTick.c:283-291) over its own matrix.
        owner.Vec5CX = ReferenceVertex.X;
        owner.Vec5CY = ReferenceVertex.Y;
        owner.Vec5CZ = ReferenceVertex.Z;
        owner.FacingX = Pose.W[6];
        owner.FacingY = Pose.W[7];
        owner.FacingZ = Pose.W[8];
        owner.HeadingX = Pose.W[6];
        owner.HeadingY = Pose.W[7];
        owner.HeadingZ = Pose.W[8];
        owner.Team14 = unchecked((ushort)team);
        owner.FlagWord24 = flags;
        owner.State1C = (flags & LiveEntity.RetiredFlag) != 0 ? unchecked((short)-1) : (short)0;
        // obj +0x68 of the same block: the model-instance radius gInitModelInstance
        // (func_80013AF0) writes from frame 0 of obj +0x28, which the target search of
        // gUpdatePropTick.c:206 subtracts as self->radius.
        owner.Radius68 = Model is { } model
            ? CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Radius
            : 0;
    }

    /// <summary>
    /// gUpdatePropTick (func_8002CC30) for the kind-6 prop: the flag-0x04 early return of :173
    /// (the caller already ran the scheduler step at :172), the flag-2 spin block of :174-180,
    /// the mode-0 turn of :188-191, the fixed-target and 1500-tick search steering of :181-233
    /// and the rate-limited rotation of :235-291 that rebuilds the matrix and the +0x5C vertex.
    /// The animation step at :293-296 runs in the caller.
    /// </summary>
    internal void Tick(int dt, EnemyEntity? ctx, EnemyWorld? world, UnitAnimation? animation)
    {
        if ((PropFlags & 4) != 0) return;                                       // :173
        if ((PropFlags & 2) != 0)                                               // :174
        {
            // :175: the spin advances the yaw by the full dt * speed every tick - no difference
            // clamp like the steering half's rate limit - and wraps into 0..0xFFF.
            Yaw = (Yaw + dt * Speed) & 0xFFF;
            // :176 gBuildRotationMatrix(timer, 0, yaw) (func_800188D0): the +0xF0 timer (the
            // heading seed of gInitObjectFromDef.c:382) is the x angle and the yaw the z angle,
            // the reverse of the steering rebuild's (yaw, pitch, 0). Only the nine rotation
            // words of the +0x2C matrix are rewritten; the +0x50 translation stands.
            MechWalker.RotationMatrix(Timer, 0, Yaw, Pose.W);
            // :177-178: gGteLoadMatrix + gGteTransformVerticesWide of the current frame vertex
            // (frame[self->frame]).
            var (frameX, frameY, frameZ) = FrameVertex(Model, animation?.Frame ?? 0);
            ReferenceVertex = Gte.TransformWorld(Gte.Load(Pose), frameX, frameY, frameZ);
            return;                                                             // :179 goto done
        }
        if ((PropFlags & 1) == 0) return;                                        // idle prop (:193)

        int desiredYaw = Heading, desiredPitch = 0;                            // fallback (:232-233)
        EnemyEntity? aim = null;
        if ((PropFlags & 0x10) != 0)
        {
            // :183: fixed target at +0xB8 while +0xBC still equals target->id.
            if (Slot.Target18 is { } target && Slot.Target18Value == target.Id)
                aim = target;
        }
        else if (Mode == 0)
        {
            desiredYaw = (Yaw + 0x800) & 0xFFF;                                // :188-191
        }
        else
        {
            // :193-208: the prop's own search, then the id validation and the range limit.
            Timer = unchecked((short)(Timer - dt));
            if (Timer <= 0)
            {
                Found = FindPropTarget(ctx, world);
                Timer = 1500;
                if (Found is not null) FoundId = Found.Id;
            }
            if (Found is { } found && found.Id == FoundId
                && unchecked(Mech.MechMath.VectorLength3D(found.Vec5CX - ReferenceVertex.X,
                    found.Vec5CY - ReferenceVertex.Y, found.Vec5CZ - ReferenceVertex.Z)
                    - (found.Radius68 + (ctx?.Radius68 ?? 0))) < (Range << 4))
                aim = found;
        }
        if (aim is not null)
        {
            int dx = aim.Vec5CX - ReferenceVertex.X;
            int dy = aim.Vec5CY - ReferenceVertex.Y;
            int dz = aim.Vec5CZ - ReferenceVertex.Z;
            desiredYaw = LobMotion.Atan2(dx, dz) & 0xFFF;                       // :210
            desiredPitch = (PropFlags & 8) != 0 ? LinkedTurretPlacement.PitchTowards(dx, dy, dz) : 0;
        }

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
                Yaw = (Yaw + LinkedTurretPlacement.StepAngle(dt, Speed, desiredYaw - Yaw)) & 0xFFF;
            if (Pitch != desiredPitch)
                Pitch = (Pitch + LinkedTurretPlacement.StepAngle(dt, Speed, desiredPitch - Pitch)) & 0xFFF;
            ScriptRender.Rotation(Yaw, Pitch, 0).W.CopyTo(Pose.W, 0);
            // :283-288: gGteTransformVerticesWide of the current frame vertex (frame[self->frame])
            // into +0x5C.
            var (frameX, frameY, frameZ) = FrameVertex(Model, animation?.Frame ?? 0);
            ReferenceVertex = Gte.TransformWorld(Gte.Load(Pose), frameX, frameY, frameZ);
        }
    }

    /// <summary>
    /// gUpdatePropTick.c:195: <c>gFindTargetEntity(self, mode, kind, 1, range &lt;&lt; 4, 0xffff0000, 0)</c>
    /// through the port's func_8004E80C.
    /// </summary>
    private EnemyEntity? FindPropTarget(EnemyEntity? ctx, EnemyWorld? world)
    {
        if (ctx is null || world is null) return null;
        return EnemyAttackScheduler.FindTargetEntity(ctx, world.Entities.ToArray(),
            Mode, Kind, 1, Range << 4, unchecked((int)0xFFFF0000), 0, () => (int)world.Random());
    }

    /// <summary>
    /// func_8002CB20 gDispatchModelVariantCommands on the prop's four +0xC slots, the walk of
    /// <see cref="LinkedTurretPlacement.DispatchModelVariantCommands"/>: op 0 ends the walk;
    /// 0x29..0x2C store mode = op - 0x28 and the zero-extended argument as the kind halfword; 0x2D
    /// sets flag 0x04 for argument 0 and clears it otherwise; 0x2E rebinds the model only for
    /// unk16 == 0x1E, which a type-6 prop never is (asm 0x8002CBC4), so it is consumed without
    /// effect; an unknown opcode stays queued. Consumed slots are compacted without advancing.
    /// </summary>
    internal void DispatchModelVariantCommands(EntityCommandQueue commands)
    {
        for (int i = 0; i < EntityCommandQueue.SlotCount;)
        {
            var (op, arg) = commands[i];
            if (op == 0) break;
            switch (op)
            {
                case 0x29:
                case 0x2A:
                case 0x2B:
                case 0x2C:
                    Mode = op - 0x28;                                         // asm 0x8002CB80
                    Kind = arg;                                               // asm 0x8002CB88
                    break;
                case 0x2D:
                    if (arg != 0) PropFlags &= ~4;                            // asm 0x8002CB9C
                    else PropFlags |= 4;                                      // asm 0x8002CBB0
                    break;
                case 0x2E:
                    break;
                default:
                    i++;                                                     // asm 0x8002CBF0-F4
                    continue;
            }
            commands.RemoveAt(i);                                             // func_8002A5B4
        }
    }
}
