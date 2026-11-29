using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>Spawn pose of the visible type-11 base and its type-8 turret, not a second live entity.</summary>
public sealed record LinkedTurretPlacement(Model BaseModel, Gte.Mat BasePose, Gte.Mat TurretPose)
{
    internal static LinkedTurretPlacement? Create(EntityRecord record, Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight)
    {
        // gInitObjectFromDef also links other types. This covers the static, yaw-only
        // type-8 defenders shipped in Precinct Assault, not slope-aligned or animated bases.
        if (record.Type != 8 || record.Source.Length < 0x48 || (record.U8(0x44) & 1) != 0)
            return null;

        int baseId = record.Model(1);
        if (baseId == 0 || resolveModel(baseId) is not { IsScripted: false } model
            || model.AnimationClips.Count != 0 || model.Header.Length <= 9
            || !model.Vertices.TryGetValue(1, out var vertices))
            return null;

        // gTransformPartVertex (80017668) reads part 0 from the low byte of model+0x30,
        // i.e. byte 0 of 4DGI word 9, and uses it to index the first 4DVL frame.
        int vertexIndex = (byte)model.Header[9];
        if (vertexIndex >= vertices.Count) return null;
        var vertex = vertices[vertexIndex];

        // gInitType11Entity:137-180 uses the alternate tACT fields for a linked type 8.
        int selector = (sbyte)record.U8(0x34);
        int rank = selector == 0 ? -1 : selector == 1 ? -2 : selector - 2;
        int lift = (short)record.U16(0x3A) << 4;
        var basePose = ScriptRender.Rotation(record.U16(0x46), 0, 0) with
        {
            Tx = record.X, Ty = querySurfaceHeight(record.X, record.Z, rank) + lift, Tz = record.Z,
        };

        // gInitObjectFromDef:364,385-386: the parent has its own heading, but its
        // world origin comes from the base's transformed attachment (including GTE rounding).
        var (x, y, z) = Gte.TransformWorld(Gte.Load(basePose), vertex.X, vertex.Y, vertex.Z);
        var turretPose = ScriptRender.Rotation(record.U16(0x38), 0, 0) with { Tx = x, Ty = y, Tz = z };
        return new LinkedTurretPlacement(model, basePose, turretPose);
    }
}
