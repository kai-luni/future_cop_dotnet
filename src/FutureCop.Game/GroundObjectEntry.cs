using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// One entry of the 24-slot ground-object table <c>D_800A31A0</c> walked by
/// <c>gFindGroundObjectAtPosition</c> (<c>func_8006320C</c>, <c>8006320C.c:39-90</c>).
/// </summary>
public sealed class GroundObjectEntry
{
    private readonly Func<Vec3, GroundObjectHit?>? _customProbe;
    private readonly Func<uint>? _liveFlags;

    private GroundObjectEntry(IGroundSurface surface, Model? model, byte id, Func<Vec3, GroundObjectHit?>? customProbe,
        Func<uint>? liveFlags)
    {
        Surface = surface ?? throw new ArgumentNullException(nameof(surface));
        Model = model;
        Id = id;
        _customProbe = customProbe;
        _liveFlags = liveFlags;
    }

    /// <summary>Creates a general ground-object entry backed by a <see cref="Model"/>'s 3DBB box table.</summary>
    public GroundObjectEntry(IGroundSurface surface, Model? model, byte id)
        : this(surface, model, id, null, null)
    {
    }

    /// <summary>Wraps a type-10 <see cref="Elevator"/> while preserving its existing probe numbers.</summary>
    internal static GroundObjectEntry ForElevator(Elevator lift) =>
        new(lift, null, lift.GroundKind, lift.Probe, null);

    /// <summary>
    /// Creates the entry of a registered non-elevator object (<c>gRegisterGroundObject(obj, id)</c> at
    /// <c>gHandlePlacedPropMsg.c:86</c>, <c>gInitObjectFromDef.c:400</c>, <c>gInitRailMoverEntity.c:125</c>
    /// and <c>gInitMoverObject.c:195</c>). Retail stores only the object pointer and reads
    /// <c>obj-&gt;flags</c> live at <c>func_8006320C:56</c>; the port mirrors that through
    /// <paramref name="liveFlags"/>, so the active-set cull of the owning object is seen without a copy.
    /// </summary>
    internal static GroundObjectEntry ForRegisteredObject(IGroundSurface surface, Model? model, byte id,
        Func<uint> liveFlags) =>
        new(surface, model, id, null, liveFlags ?? throw new ArgumentNullException(nameof(liveFlags)));

    /// <summary>The registered ground surface (<c>Entry.obj</c>).</summary>
    public IGroundSurface Surface { get; }
    /// <summary>Model supplying the 3DBB box table (<c>Transform.model</c>, +0x34).</summary>
    public Model? Model { get; }
    /// <summary>Entry identifier (<c>Entry.id</c>, returned as <see cref="GroundObjectHit.Id"/>).</summary>
    public byte Id { get; }
    /// <summary>
    /// Object flags at +0x24; bit <c>0x20000000</c> enables ground probing. An entry built by
    /// <see cref="ForRegisteredObject"/> reads the owning object's flags live (<c>func_8006320C:56</c>
    /// dereferences the stored object), so the active-set cull is reflected without a refresh;
    /// otherwise this is a copy the caller keeps current.
    /// </summary>
    public uint Flags
    {
        get => _liveFlags?.Invoke() ?? _flags;
        set => _flags = value;
    }

    private uint _flags;
    /// <summary>Transform matrix words 0..11 (3x3 rotation + world translation at 9..11).</summary>
    public int[] Matrix { get; } = new int[12];
    /// <summary>World-space coarse radius center (<c>matrix + 0x30</c>, <c>Transform.radius_center</c>).</summary>
    public Vec3 RadiusCenter { get; set; }
    /// <summary>Coarse radius in 1/16 world units (<c>Transform.radius</c>, tested against <c>Radius &lt;&lt; 4</c>).</summary>
    public short Radius { get; set; }
    /// <summary>Base box index into the 3DBB table (<c>Transform.index</c>).</summary>
    public short BoxIndex { get; set; }

    /// <summary>
    /// Refreshes <see cref="Matrix"/>, <see cref="RadiusCenter"/> and <see cref="Radius"/> from the
    /// owning object before a probe; retail reads <c>t-&gt;matrix</c> and <c>matrix + 0x30</c> from the
    /// stored object on every query (<c>func_8006320C:58-61</c>). Null for a plain entry.
    /// </summary>
    internal Action? RefreshTransform { get; set; }

    /// <summary>
    /// Evaluates <c>gFindGroundObjectAtPosition</c> (<c>func_8006320C</c>, <c>8006320C.c:55-84</c>)
    /// for this entry at <paramref name="position"/>.
    /// </summary>
    internal GroundObjectHit? Probe(Vec3 position)
    {
        if (_customProbe is not null) return _customProbe(position);
        RefreshTransform?.Invoke();

        // 8006320C.c:56: require object flag 0x20000000.
        if ((Flags & 0x20000000u) == 0) return null;

        // 8006320C.c:58: func_8001A750(matrix + 0x30, pos) >= (radius << 4) rejects strictly.
        if (ApproxDistanceXz(RadiusCenter, position) >= (Radius << 4)) return null;

        var model = Model;
        if (model is null || model.FrameBounds.Count == 0) return null;
        int n = model.CollisionPartCount;
        if (n <= 0) return null;
        int step = model.CollisionPartStride >> 4;

        // 8006320C.c:59-60: gBuildViewMatrix (func_80018860) transposes the 3x3 rotation via
        // gTransposeMatrix3x3 (func_80019470) and sets translation to -(R^T * t) via
        // gMulMatrixVector (func_8001A81C), then gTransformPointQ16 (func_8001A970) maps
        // world position to local using the column-major view matrix [R^T | -(R^T * t)].
        var m = Matrix;
        int v0 = m[0], v1 = m[3], v2 = m[6];
        int v3 = m[1], v4 = m[4], v5 = m[7];
        int v6 = m[2], v7 = m[5], v8 = m[8];
        int tx = unchecked(-(MechMath.Fmul(m[9], v0) + MechMath.Fmul(m[10], v3) + MechMath.Fmul(m[11], v6)));
        int ty = unchecked(-(MechMath.Fmul(m[9], v1) + MechMath.Fmul(m[10], v4) + MechMath.Fmul(m[11], v7)));
        int tz = unchecked(-(MechMath.Fmul(m[9], v2) + MechMath.Fmul(m[10], v5) + MechMath.Fmul(m[11], v8)));

        int localX = unchecked(MechMath.Fmul(position.X, v0) + MechMath.Fmul(position.Y, v3) + MechMath.Fmul(position.Z, v6) + tx);
        int localY = unchecked(MechMath.Fmul(position.X, v1) + MechMath.Fmul(position.Y, v4) + MechMath.Fmul(position.Z, v7) + ty);
        int localZ = unchecked(MechMath.Fmul(position.X, v2) + MechMath.Fmul(position.Y, v5) + MechMath.Fmul(position.Z, v8) + tz);

        // 8006320C.c:61-67: index into 3DBB table; skip first box when count >= 2.
        int boxIndex = BoxIndex;
        if (n >= 2)
        {
            boxIndex += step;
            n--;
        }

        // 8006320C.c:68-84: first matching box wins.
        do
        {
            if ((uint)boxIndex >= (uint)model.FrameBounds.Count) break;
            var box = model.FrameBounds[boxIndex];
            if (Math.Abs(localX - (box[0] << 4)) <= (box[3] << 4) &&
                Math.Abs(localZ - (box[2] << 4)) <= (box[5] << 4) &&
                localY + 0x200 >= ((box[1] - box[4]) << 4))
            {
                int hitLocalY = (box[1] + box[4]) << 4;
                int worldY = unchecked(
                    MechMath.Fmul(localX, m[1]) +
                    MechMath.Fmul(hitLocalY, m[4]) +
                    MechMath.Fmul(localZ, m[7]) +
                    m[10]);
                int height = (worldY + 0x80) & -0x100;
                var normal = new Vec3(m[3], m[4], m[5]);
                return new GroundObjectHit(Surface, height, normal, Id);
            }
            boxIndex += step;
        } while (--n > 0);

        return null;
    }

    /// <summary>func_8001A750 gApproximateDistanceXzHalfMin (8001A750.c:33-53).</summary>
    private static int ApproxDistanceXz(Vec3 a, Vec3 b)
    {
        int x = a.X - b.X;
        if (x < 0) x = -x;
        int z = unchecked(a.Z - b.Z);
        if (z < 0) z = -z;
        int sum = unchecked(x + z);
        int d = unchecked(x - z);
        int min = unchecked(((d >> 31) & d) + z);
        return unchecked(sum - (min >> 1));
    }
}
