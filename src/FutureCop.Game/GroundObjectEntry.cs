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
    private readonly Func<GroundObjectPose>? _livePose;

    private GroundObjectEntry(IGroundSurface surface, Model? model, byte id, Func<Vec3, GroundObjectHit?>? customProbe,
        Func<GroundObjectPose>? livePose = null)
    {
        Surface = surface ?? throw new ArgumentNullException(nameof(surface));
        Model = model;
        Id = id;
        _customProbe = customProbe;
        _livePose = livePose;
    }

    /// <summary>Creates a general ground-object entry backed by a <see cref="Model"/>'s 3DBB box table.</summary>
    public GroundObjectEntry(IGroundSurface surface, Model? model, byte id)
        : this(surface, model, id, null)
    {
    }

    /// <summary>Wraps a type-10 <see cref="Elevator"/> while preserving its existing probe numbers.</summary>
    internal static GroundObjectEntry ForElevator(Elevator lift) =>
        new(lift, null, lift.GroundKind, lift.Probe);

    /// <summary>
    /// Creates the entry of a live entity that registered itself from its message-2 arm (the
    /// type-5 rail mover and the <c>unk40 &amp; 0x10</c> linked prop). The C stores only the object
    /// key (<c>8006314C.c:36-48</c>) and dereferences it at probe time (<c>8006320C.c:56-58</c>:
    /// <c>obj-&gt;flags</c>, <c>obj-&gt;matrix</c>, <c>matrix + 0x30</c>), so this entry refreshes those
    /// fields from <paramref name="pose"/> on every probe. <see cref="LiveEntity.Flags"/> is
    /// therefore read live, and the active-set cull (<c>EntityWorld.CullActive</c>) is the only
    /// writer of the <c>0x20000000</c> bit the gate tests.
    /// </summary>
    internal static GroundObjectEntry ForEntity(IGroundSurface surface, Model? model, byte id,
        Func<GroundObjectPose> pose) => new(surface, model, id, null, pose);

    /// <summary>The registered ground surface (<c>Entry.obj</c>).</summary>
    public IGroundSurface Surface { get; }
    /// <summary>Model supplying the 3DBB box table (<c>Transform.model</c>, +0x34).</summary>
    public Model? Model { get; }
    /// <summary>Entry identifier (<c>Entry.id</c>, returned as <see cref="GroundObjectHit.Id"/>).</summary>
    public byte Id { get; }
    /// <summary>Object flags at +0x24; bit <c>0x20000000</c> enables ground probing.</summary>
    public uint Flags { get; set; }
    /// <summary>Transform matrix words 0..11 (3x3 rotation + world translation at 9..11).</summary>
    public int[] Matrix { get; } = new int[12];
    /// <summary>World-space coarse radius center (<c>matrix + 0x30</c>, <c>Transform.radius_center</c>).</summary>
    public Vec3 RadiusCenter { get; set; }
    /// <summary>Coarse radius in 1/16 world units (<c>Transform.radius</c>, tested against <c>Radius &lt;&lt; 4</c>).</summary>
    public short Radius { get; set; }
    /// <summary>
    /// Base box index into the 3DBB table (<c>Transform.index</c>, obj +0x70): the live model frame
    /// index, refreshed from <see cref="GroundObjectPose.Frame"/> on every probe of a live entry.
    /// </summary>
    public short BoxIndex { get; set; }

    /// <summary>
    /// Evaluates <c>gFindGroundObjectAtPosition</c> (<c>func_8006320C</c>, <c>8006320C.c:55-84</c>)
    /// for this entry at <paramref name="position"/>.
    /// </summary>
    internal GroundObjectHit? Probe(Vec3 position)
    {
        if (_customProbe is not null) return _customProbe(position);

        // Live entry: copy the object fields the C dereferences through Entry.obj on this call.
        if (_livePose is { } live)
        {
            var pose = live();
            Flags = pose.Flags;
            Array.Copy(pose.Basis, Matrix, 9);
            Matrix[9] = pose.X;
            Matrix[10] = pose.Y;
            Matrix[11] = pose.Z;
            RadiusCenter = pose.Center;
            Radius = pose.Radius;
            // 8006320C.c:61: offset = (t->index << 4) + 8, i.e. the box walk starts at the instance
            // frame index lh(obj + 0x70), the field func_80013AF0 zeroes (gInitModelInstance.c:87)
            // and func_800175F8 advances on every frame change (gSetModelFrame.c:70-76).
            BoxIndex = pose.Frame;
        }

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

/// <summary>
/// The object fields <c>func_8006320C</c> dereferences through <c>Entry.obj</c> on every probe
/// (<c>8006320C.c:56-58</c>) for an entity that registered itself: the +0x24 flag word, the 3x3
/// basis of the matrix at +0x2C with the world origin at +0x50, the transformed frame vertex at
/// +0x5C (the coarse radius centre, <c>matrix + 0x30</c>), the probe radius halfword at +0x6E
/// (asm 0x80063280-0x8006328C: <c>lh 0x46(obj + 0x28)</c>, shifted left by four by the probe itself)
/// and the frame index at +0x70 (asm 0x800632B4, the base of the box walk).
/// That radius halfword is instance +0x46, the frame-0 word 7 <c>func_80013AF0</c> copies
/// (<c>gInitModelInstance.c:85</c>), i.e. <see cref="CollisionCoord.Width"/>; it is not the
/// +0x68 culling radius (frame-0 word 6 &lt;&lt; 4, <see cref="CollisionCoord.Radius"/>).
/// </summary>
/// <param name="Frame">
/// obj +0x70: the instance frame index <c>func_80013AF0</c> resets to 0
/// (<c>gInitModelInstance.c:87</c>) and <c>func_800175F8</c> advances together with the +0x68
/// radius and the +0x6E halfword (<c>gSetModelFrame.c:70-76</c>). <c>func_8006320C</c> uses it as
/// the base of the strided box walk (<c>offset = (t->index &lt;&lt; 4) + 8</c>), so it is the live
/// animation frame a registered object is posed at, not a static model property.
/// </param>
public readonly record struct GroundObjectPose(
    uint Flags, int[] Basis, int X, int Y, int Z, Vec3 Center, short Radius, short Frame);
