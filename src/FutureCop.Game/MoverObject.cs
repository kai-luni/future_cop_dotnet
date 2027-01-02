using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// The type-25 scripted mover (<c>gHandleMoverEntityMsg</c>, <c>func_8002F7C8</c>): a placed prop
/// with one degree of freedom - a rotation (modes 0, 4, 5), a planar translation (modes 1, 2) or a
/// vertical lift (mode 3) - driven by script command <c>0x50</c>, with a looping travel sound while it
/// moves and an end sound when it stops.
/// </summary>
/// <remarks>
/// <para>
/// Message dispatch follows <c>gHandleMoverEntityMsg.c:38-53</c>: message 1 answers the 0xC4 block
/// size, message 2 is <c>gInitMoverObject</c> (<c>func_8002EED8</c>, run by the constructor), message
/// 6 is <c>gStepMoverObject</c> (<c>func_8002F30C</c>), message 5 removes the ground-table entry
/// when option bit 4 is set and falls through to the base handler. The other messages go to
/// <c>gEntityBaseHandler</c> (<c>func_8002AD58</c>), of which the port answers 0x0F (the heading
/// query of <c>gEntityBaseHandler.c:106-107</c>) and the constants of <c>:90-105</c>.
/// </para>
/// <para>
/// Block layout used here (<c>gStepMoverObject.c:7-24</c>, <c>gInitMoverObject.c:5</c>): +0x0C the
/// four command pairs, +0x21 the armed loop sound, +0x22 the loop channel index, +0x24 the flag word
/// (bit <c>0x400000</c> = loop channel running), +0x2C the 3x3 matrix, +0x50 the position, +0x5C the
/// transformed bound centre, +0x78 the saved matrix row 6..8, +0xA0 mode, +0xA1 direction, +0xA2
/// options, +0xA3 start sound, +0xA4 end sound, +0xA8 speed, +0xAC..+0xB4 start triple and
/// +0xB8..+0xC0 end triple.
/// </para>
/// <para>
/// The loop channel itself is started by the active-set cull, not by the mover:
/// <c>gCullActiveEntitiesSolo.c:150-157</c> / <c>gCullActiveEntitiesSplit.c:148-153</c> allocate a
/// positional channel for the +0x21 id within 0x21FFF and set flag <c>0x400000</c>
/// (<see cref="MapObjectRegistry.CullActiveElevators"/>). The step arms +0x21 while moving and, once
/// nothing moves, stops that channel, clears the flag and plays the +0xA4 end sound
/// (<c>gStepMoverObject.c:208-224</c>).
/// </para>
/// </remarks>
public sealed class MoverObject : IRegisteredMapObject, IGroundSurface, ISceneRenderProp
{
    /// <summary>Retail dispatch type of the mover (<c>gGetEntityHandlerForType.c</c>, D_8002F7C8).</summary>
    public const int EntityType = 25;

    /// <summary>Command opcode that sets the direction byte (<c>gProcessMoverCommands.c:47-50</c>).</summary>
    public const byte DirectionCommand = 0x50;

    /// <summary>Flag word bit of a running loop channel (<c>gStepMoverObject.c:219</c>).</summary>
    public const uint LoopChannelFlag = 0x400000;

    private readonly int[] _matrix = new int[9];
    private readonly (byte Op, byte Arg)[] _commands = new (byte, byte)[4];
    private readonly IReadOnlyList<short[]>? _frames;

    /// <summary>
    /// Message 2: gEntityBaseHandler's base init (<c>gInitEntityBase</c>, <c>func_8002A5F4</c>)
    /// followed by gInitMoverObject (<c>func_8002EED8</c>, <c>gInitMoverObject.c:117-199</c>).
    /// </summary>
    /// <param name="record">The tACT record (source block = tACT + 8).</param>
    /// <param name="runtimeId">Entity id (+0x08).</param>
    /// <param name="surfaceHeight">func_80067684 (gQuerySurfaceHeight): (x, z, rank) -&gt; height.</param>
    /// <param name="model">The record's Cobj, whose 3DBB records give the +0x5C centre and radius.</param>
    public MoverObject(EntityRecord record, int runtimeId, Func<int, int, int, int>? surfaceHeight, Model? model)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Type != EntityType)
            throw new ArgumentException("Expected a type-25 tACT record.", nameof(record));
        Record = record;
        Id = runtimeId;
        Model = model;
        ModelId = record.Model();
        _frames = model?.FrameBounds;

        // gInitEntityBase (8002A5F4.c:120-150): position from the source, +0x21 = src->unk21,
        // +0x22 = -1, flags without 0x400000 and with 0x01000000 for bit 0x80.
        X = record.X;
        Y = record.Y;
        Z = record.Z;
        SoundState = (byte)record.U8(0x21);
        SoundChannel = -1;
        Health = unchecked((short)record.Health);
        ObjectFlags = record.Flags & ~LoopChannelFlag;
        if ((ObjectFlags & 0x80) != 0) ObjectFlags |= 0x01000000;

        // gInitMoverObject.c:128-129: the selector byte +0x26 maps 0 -> -1, 1 -> -2, n -> n - 2,
        // and y = gQuerySurfaceHeight(&pos, sel) + (height << 4).
        int sel = unchecked((sbyte)record.U8(0x26));
        int rank = sel == 0 ? -1 : sel == 1 ? -2 : sel - 2;
        int angle = unchecked((short)record.U16(0x2A));
        int distance = I32(record, 0x2C);
        int angle2 = unchecked((short)record.U16(0x2E));
        Y = unchecked((surfaceHeight?.Invoke(X, Z, rank) ?? 0) + (unchecked((short)record.U16(0x28)) << 4));
        // :130-131: the base matrix from the angle, speed = st->speed / 300 (signed division).
        MechWalker.RotationMatrix(angle, 0, 0, _matrix);
        Speed = I32(record, 0x30) / 300;
        // :132-138: mode, start sound (the old +0x21), end sound (+0x27), options (+0x25).
        Mode = (byte)record.U8(0x24);
        StartSound = SoundState;
        EndSound = (byte)record.U8(0x27);
        Options = (byte)record.U8(0x25);

        if (Mode is 0 or 4 or 5)
        {
            if (Mode is 4 or 5)
            {
                // :140-145
                StartX = 0;
                StartZ = angle;
                EndX = angle2 & 0xFFF;
            }
            else
            {
                // :146-148
                StartX = angle;
                EndX = (angle + angle2) & 0xFFF;
            }
            if ((Options & 1) != 0)
            {
                // :150-158: start at the far angle with the matrix rebuilt for it.
                Direction = 1;
                StartY = EndX;
                if (Mode == 4) MechWalker.RotationMatrix(StartZ, StartY, 0, _matrix);
                else if (Mode == 5) MechWalker.RotationMatrix(StartZ, 0, StartY, _matrix);
                else MechWalker.RotationMatrix(StartY, 0, 0, _matrix);
            }
            else
            {
                Direction = 0;
                StartY = StartX;
            }
            UpdateCentre(); // :162-170
        }
        else
        {
            // :172-175
            if (Speed <= 0) Speed = 0;
            if (distance < 0) Speed = -Speed;
            (StartX, StartY, StartZ) = (X, Y, Z);
            UpdateCentre(); // :176-182
            switch (Mode)
            {
                case 2: // :184, gVectorMulAdd with the matrix row at +0x44 (words 6..8)
                    (EndX, EndY, EndZ) = (X + Mid(_matrix[6], distance), Y + Mid(_matrix[7], distance),
                        Z + Mid(_matrix[8], distance));
                    break;
                case 1: // :185, gVectorMulAdd with the matrix row at +0x2C (words 0..2)
                    (EndX, EndY, EndZ) = (X + Mid(_matrix[0], distance), Y + Mid(_matrix[1], distance),
                        Z + Mid(_matrix[2], distance));
                    break;
                case 3: // :186-190
                    EndX = StartX;
                    EndZ = StartZ;
                    EndY = unchecked(StartY + distance);
                    break;
            }
            if ((Options & 1) != 0)
            {
                (X, Y, Z) = (EndX, EndY, EndZ);
                Direction = 1;
            }
            else Direction = 0;
        }

        // :195-197: bit 8 starts the motion (and keeps the armed loop sound), otherwise +0x21 = 0.
        // The ground registration (bit 4, :195) is done by the registry that owns the table.
        if ((Options & 8) != 0) Direction = (byte)(1 - Direction);
        else SoundState = 0;
    }

    /// <summary>The tACT record the mover was placed from.</summary>
    public EntityRecord Record { get; }
    /// <inheritdoc/>
    public int Id { get; }
    int IRegisteredMapObject.EntityType => EntityType;
    /// <summary>The record's first Cobj id (obj +0x28 model).</summary>
    public int ModelId { get; }
    /// <summary>The model whose 3DBB records the ground query reads.</summary>
    public Model? Model { get; }
    /// <summary>World x (+0x50).</summary>
    public int X { get; private set; }
    /// <summary>World y (+0x54).</summary>
    public int Y { get; private set; }
    /// <summary>World z (+0x58).</summary>
    public int Z { get; private set; }
    /// <inheritdoc/>
    public int Row => X >> 17;
    /// <inheritdoc/>
    public int Column => Z >> 17;
    /// <summary>Flag word +0x24: the cull's 0x20000000 active bit and the 0x400000 loop latch.</summary>
    public uint ObjectFlags { get; set; }
    /// <summary>+0x21: the loop sound the cull starts while non-zero.</summary>
    public byte SoundState { get; private set; }
    /// <summary>+0x22: the channel index the cull's gAllocPositionalSoundChannel returned.</summary>
    public int SoundChannel { get; set; }
    /// <summary>+0xA0: motion mode 0..5.</summary>
    public byte Mode { get; }
    /// <summary>+0xA1: 0 moves toward the start triple, 1 toward the end triple.</summary>
    public byte Direction { get; private set; }
    /// <summary>+0xA2: option bits (1 start at the end, 2 ping-pong, 4 ground object, 8 start moving).</summary>
    public byte Options { get; }
    /// <summary>+0xA3: the loop sound the step arms while moving.</summary>
    public byte StartSound { get; }
    /// <summary>+0xA4: the positional sound played when the motion stops.</summary>
    public byte EndSound { get; }
    /// <summary>+0xA8: rate per tick (st-&gt;speed / 300).</summary>
    public int Speed { get; }
    /// <summary>+0xAC.</summary>
    public int StartX { get; }
    /// <summary>+0xB0: the start height, or the current angle of the rotation modes.</summary>
    public int StartY { get; private set; }
    /// <summary>+0xB4.</summary>
    public int StartZ { get; }
    /// <summary>+0xB8.</summary>
    public int EndX { get; }
    /// <summary>+0xBC.</summary>
    public int EndY { get; }
    /// <summary>+0xC0.</summary>
    public int EndZ { get; }
    /// <summary>+0x5C: the frame's 3DBB centre transformed by the current matrix and position.</summary>
    public Vec3 Centre { get; private set; }
    /// <summary>+0x78/+0x80: matrix words 6 and 8 cached by the last moving step.</summary>
    public (int X, int Y, int Z) SavedRow { get; private set; }
    /// <summary>The four command pairs at +0x0C.</summary>
    public IReadOnlyList<(byte Op, byte Arg)> CommandSlots => _commands;

    /// <summary>func_800457B8 (gStopSoundChannelByIndex): entity id and channel index.</summary>
    public Action<int, int>? StopSoundChannel { get; set; }
    /// <summary>func_80047284 (gPlayPositionalSoundEffect): id, x, z, channel (-1).</summary>
    public Action<int, int, int, int>? PlaySound { get; set; }
    internal Action<MoverObject>? Remove { get; set; }

    /// <summary>
    /// Appends a pair to the first free command slot, as gSendEntityCommand does; a full queue
    /// rejects it. Pairs other than <see cref="DirectionCommand"/> stay queued: gProcessMoverCommands
    /// only consumes 0x50 (<c>gProcessMoverCommands.c:41-56</c>).
    /// </summary>
    public bool TryQueueCommand(byte op, byte arg)
    {
        if (op == 0) return false;
        for (int i = 0; i < _commands.Length; i++)
        {
            if (_commands[i].Op != 0) continue;
            _commands[i] = (op, arg);
            return true;
        }
        return false;
    }

    /// <summary>
    /// obj+0x1C (s16): health. Messages 11 and 14 fall through to gEntityBaseHandler
    /// (gHandleMoverEntityMsg.c:47-52), whose damage arm the pair sweep reaches through the mover's
    /// <see cref="CollisionListProxy"/>; six shipped CW movers lack the ignore-hits bit 0x80.
    /// </summary>
    public short Health { get; internal set; }

    /// <inheritdoc/>
    public int OnMessage(int message, int arg2, int arg3)
    {
        switch (message)
        {
            case 1: return 0xC4; // gHandleMoverEntityMsg.c:40-41
            case 2: return 0;    // :42-43, run by the constructor
            case 6:
                // :44-46. gBroadcastEntityMessage reaches only the active table D_800A8F90, which the
                // cull fills with the entities it flagged 0x20000000 (gCullActiveEntitiesSolo.c:142-143).
                if ((ObjectFlags & 0x20000000) != 0) Step(arg2);
                return 0;
            case 5:
                // :47-52: remove the ground entry for option bit 4, then the base handler.
                Remove?.Invoke(this);
                return 0;
            case 15:
                return Yaw();
            case 10 or 16:
                return 1; // gEntityBaseHandler.c:103-105
            case 7 or 8 or 13:
                return 0; // gEntityBaseHandler.c:90-95
            default:
                return 0;
        }
    }

    /// <summary>gEntityBaseHandler.c:106-107: gAtan2(unk78, unk80) &amp; 0xFFF over the saved row.</summary>
    public int Yaw() => LobMotion.Atan2(SavedRow.X, SavedRow.Z) & 0xFFF;

    /// <summary>The current 3x3 matrix (+0x2C, row-major).</summary>
    public void Basis(int[] basis) => _matrix.CopyTo(basis, 0);

    /// <summary>
    /// The object fields of the ground query. The frame index at +0x70 stays 0: the mover is bound
    /// through <c>func_80013BD8</c> -> <c>func_80013AF0</c> (<c>gInitEntityBase.c:143</c>,
    /// <c>gInitModelInstance.c:87</c>) and <c>gStepMoverObject</c> never calls
    /// <c>func_800175F8</c>, so the box walk starts at frame 0.
    /// </summary>
    internal GroundObjectPose GroundPose() => new(ObjectFlags, _matrix, X, Y, Z, Centre,
        _frames is { Count: > 0 } f && f[0] is { Length: >= 8 } b ? b[7] : (short)0, 0);

    /// <summary>
    /// The instance coord (obj+0x28) of the pair sweep: frame 0 of the bound model through the live
    /// matrix, with the +0x5C centre of the last transform (<see cref="Centre"/>; gInitMoverObject.c
    /// :176-193 moves a mover that starts at its end point after that transform).
    /// </summary>
    internal CollisionCoord InstanceCoord() => Model is null
        ? CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>())
        : CollisionCoord.FromModel(X, Y, Z, Model, 0, _matrix) with { X = Centre.X, Y = Centre.Y, Z = Centre.Z };

    /// <summary>
    /// The cull's loop-channel arm (<c>gCullActiveEntitiesSolo.c:150-157</c>): records the channel
    /// index and sets <see cref="LoopChannelFlag"/> when the allocation succeeded.
    /// </summary>
    internal void StartLoopChannel(int channel)
    {
        SoundChannel = unchecked((sbyte)channel);
        if (SoundChannel >= 0) ObjectFlags |= LoopChannelFlag;
    }

    /// <summary>
    /// gStepMoverObject (<c>func_8002F30C</c>, <c>gStepMoverObject.c:103-225</c>) for one frame of
    /// <paramref name="dt"/> ticks.
    /// </summary>
    public void Step(int dt)
    {
        unchecked
        {
            // :120: a non-zero first opcode runs gProcessMoverCommands.
            if (_commands[0].Op != 0) ProcessCommands();
            int speed = Speed;
            if (Direction == 0) speed = -speed;
            bool changed;
            switch (Mode)
            {
                case 0:
                case 4:
                case 5:
                {
                    // :124-154
                    int old = StartY;
                    int target = Direction == 0 ? StartX : EndX;
                    changed = old != target;
                    if (!changed) goto stopped;
                    int delta = (target - old) & 0xFFF;
                    if (delta > 0x800) delta -= 0x1000;
                    int amount = Math.Abs((dt * speed) >> 16);
                    int absDelta = Math.Abs(delta);
                    if (absDelta < amount) amount = absDelta;
                    if (delta < 0) amount = -amount;
                    int next = (old + amount) & 0xFFF;
                    if (next == old) break;
                    StartY = next;
                    if ((Options & 2) != 0 && next == target) Direction = (byte)((Direction + 1) & 1);
                    if (Mode == 4) MechWalker.RotationMatrix(StartZ, next, 0, _matrix);
                    else if (Mode == 5) MechWalker.RotationMatrix(StartZ, 0, next, _matrix);
                    else MechWalker.RotationMatrix(next, 0, 0, _matrix);
                    UpdateCentre();
                    break;
                }
                case 1:
                case 2:
                {
                    // :155-188
                    int target = Direction == 0 ? StartX : EndX;
                    int destZ = Direction == 0 ? StartZ : EndZ;
                    changed = target != X || destZ != Z;
                    if (!changed) goto stopped;
                    int amount = speed * dt;
                    int xStep = Mid(Mode == 2 ? _matrix[6] : _matrix[0], amount);
                    int zStep = Mid(Mode == 2 ? _matrix[8] : _matrix[2], amount);
                    X += xStep;
                    if (xStep > 0 ? target < X : X < target) X = target;
                    Z += zStep;
                    if (zStep > 0 ? destZ < Z : Z < destZ) Z = destZ;
                    if ((Options & 2) != 0 && X == target && Z == destZ)
                        Direction = (byte)((Direction + 1) & 1);
                    UpdateCentre();
                    break;
                }
                case 3:
                {
                    // :189-207
                    int old = Y;
                    int target = Direction == 0 ? StartY : EndY;
                    changed = old != target;
                    if (!changed) goto stopped;
                    int next = old + dt * speed;
                    if ((next - target > 0 && speed > 0) || (next - target < 0 && speed < 0)) next = target;
                    if (next == old) break;
                    Y = next;
                    if ((Options & 2) != 0 && next == target) Direction = (byte)((Direction + 1) & 1);
                    UpdateCentre();
                    break;
                }
                default:
                    // No shipped record carries another mode (all 140 type-25 records use 0..5); the C
                    // reads an uninitialised `changed` here, which the port does not reproduce.
                    return;
            }

            // :208-216: while moving, arm the loop sound and cache matrix row 6..8.
            if (!changed) goto stopped;
            if ((ObjectFlags & LoopChannelFlag) == 0 && SoundState == 0 && StartSound != 0)
                SoundState = StartSound;
            SavedRow = (_matrix[6], _matrix[7], _matrix[8]);
            return;

        stopped:
            // :217-224: clear the armed sound; a running loop is stopped and cleared before the end
            // sound plays, so the end sound plays exactly once per stop.
            if (SoundState != 0) SoundState = 0;
            if ((ObjectFlags & LoopChannelFlag) != 0)
            {
                StopSoundChannel?.Invoke(Id, SoundChannel);
                ObjectFlags &= ~LoopChannelFlag;
                if (EndSound != 0) PlaySound?.Invoke(EndSound, X, Z, -1);
            }
        }
    }

    /// <summary>
    /// gProcessMoverCommands (<c>func_8002F280</c>, <c>gProcessMoverCommands.c:41-56</c>): every 0x50
    /// pair writes its argument to the direction byte and is removed (gRemoveEntityCommand shifts the
    /// later pairs down and clears the last opcode); other opcodes stay.
    /// </summary>
    private void ProcessCommands()
    {
        int i = 0;
        while (i < _commands.Length)
        {
            var (op, arg) = _commands[i];
            if (op == 0) break;
            if (op == DirectionCommand)
            {
                Direction = arg;
                Array.Copy(_commands, i + 1, _commands, i, _commands.Length - i - 1);
                _commands[^1] = (0, _commands[^1].Arg);
            }
            else i++;
        }
    }

    /// <summary>
    /// gGteLoadMatrix(obj + 0x2C) + gGteTransformVerticesWide(frames + frame * 16 + 8, obj + 0x5C, 1):
    /// the frame-0 3DBB centre in world space (the base init leaves the frame at 0).
    /// </summary>
    private void UpdateCentre()
    {
        if (_frames is { Count: > 0 } frames && frames[0] is { Length: >= 3 } bounds)
        {
            var (cx, cy, cz) = Gte.TransformWorld(Gte.Load(new Gte.Mat(_matrix, X, Y, Z)),
                bounds[0], bounds[1], bounds[2]);
            Centre = new Vec3(cx, cy, cz);
        }
    }

    private static int I32(EntityRecord record, int offset) => offset >= 0 && offset + 4 <= record.Source.Length
        ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(record.Source.AsSpan(offset)) : 0;

    /// <summary>The (hi &lt;&lt; 16) | (lo &gt;&gt; 16) product of gVectorMulAdd and the step's FIXMUL.</summary>
    private static int Mid(int a, int b) => unchecked((int)(((long)a * b) >> 16));
}
