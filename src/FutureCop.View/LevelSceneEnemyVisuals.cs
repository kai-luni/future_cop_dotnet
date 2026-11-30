using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// Todo 81/82 scene-side visuals: the enemy bolt draw pass helpers and the func_80017668
/// part-vertex muzzle transform shared by the army and headless fire bindings. Partial of
/// <see cref="LevelScene"/> so the helpers reuse the unit basis and the projection of the main
/// file; the draw loops themselves sit in <c>LevelScene.Render</c>.
/// </summary>
public sealed partial class LevelScene
{
    /// <summary>
    /// func_80017668 gTransformPartVertex (8005F6E8.c:191) for a spawned unit: the slot's +0x23
    /// byte indexes the model's part-vertex table (model +0x30, the low bytes of 4DGI word 9) of
    /// the current frame, transformed by the unit's world matrix. A linked turret's instance is
    /// its gun object at obj +0x28, so the matrix is the live <see cref="LinkedTurretPlacement.TurretPose"/>
    /// the prop tick aims; other units use the same basis the draw pass places them with. The
    /// fallback is the entity origin, the pre-82 behaviour, for units without a resolvable model.
    /// </summary>
    internal static (int X, int Y, int Z) UnitPartVertex(SpawnedCsacUnit unit, int part, Func<int, Model?>? resolveModel)
    {
        if (unit.LinkedTurret is { GunModel: { } gun } linked)
            return PointVertex(gun, 0, part, linked.TurretPose, (unit.X, unit.Y, unit.Z));
        if (resolveModel?.Invoke(unit.ModelId) is { } model)
        {
            var basis = new int[9];
            FillUnitBasis(unit, basis);
            int frame = Math.Max(0, (int)(unit.Animation?.Frame ?? 0));
            return PointVertex(model, frame, part, new Gte.Mat(basis, unit.X, unit.Y, unit.Z), (unit.X, unit.Y, unit.Z));
        }
        return (unit.X, unit.Y, unit.Z);
    }

    /// <summary>
    /// PlayerAssembly.Point with the shipped models' unused part slots guarded: model->parts[part]
    /// is a u8 that retail reads as 0xFF for unused slots (past the frame data), so the port falls
    /// back to part 0 and then to the entity origin instead of throwing on the out-of-range index.
    /// </summary>
    private static (int X, int Y, int Z) PointVertex(Model model, int frame, int part, Gte.Mat matrix,
        (int X, int Y, int Z) fallback)
    {
        if (model.Header.Length > 9 && part is >= 0 and < 4
            && model.Vertices.TryGetValue(frame + 1, out var verts)
            && ((model.Header[9] >> (part * 8)) & 0xFF) < verts.Count)
            return PlayerAssembly.Point(model, frame, part, matrix);
        if (part != 0 && model.Header.Length > 9
            && model.Vertices.TryGetValue(frame + 1, out var frameVerts)
            && (model.Header[9] & 0xFF) < frameVerts.Count)
            return PlayerAssembly.Point(model, frame, 0, matrix);
        return fallback;
    }

    /// <summary>
    /// View matrix of one enemy bolt, the same path as <see cref="ShotMatrix"/> for the player's
    /// shots: the retail flight basis of func_800193F8 built from the direction, placed at the
    /// shot's world position relative to the mech origin.
    /// </summary>
    private Gte.Mat EnemyShotMatrix(EnemyShotView shot, Gte.Mat view)
    {
        var basis = ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ });
        int lx = (shot.X - MechWorld.X) >> 4;
        int ly = (shot.Y - MechWorld.Y) >> 4;
        int lz = (shot.Z - MechWorld.Z) >> 4;
        var local = new Gte.Mat(new[]
        {
            basis[0], basis[1], basis[2],
            basis[3], basis[4], basis[5],
            basis[6], basis[7], basis[8],
        }, lx << 4, ly << 4, lz << 4);
        return ScriptRender.Compose(local, view);
    }

    /// <summary>
    /// Queues the enemy bolts in flight (func_8005E47C, 8005F6E8.c:414) into the draw queue with
    /// the player shots' matrix path: the bolt model of the attack definition's +0x20 aRSL entry at
    /// the shot's live position with the flight basis of its direction. Returns the queued faces.
    /// </summary>
    private int QueueEnemyShots(Gte.Mat view, ref int drawOrder)
    {
        if (_enemyFire is not { ShotCount: > 0 } fire) return 0;
        int prims = 0;
        foreach (var shot in fire.ShotViews)
        {
            if (!_modelsById.TryGetValue(shot.ModelId, out var boltModel)
                || !boltModel.Vertices.TryGetValue(1, out var boltVerts) || boltVerts.Count == 0) continue;
            prims += QueueModel(boltModel, boltVerts, 0, EnemyShotMatrix(shot, view), 0xFF, ref drawOrder);
        }
        return prims;
    }

    /// <summary>
    /// Draws the type-7 (tapered-line, gBuildLineQuad) primitives of the enemy bolt models as
    /// on-top segments between their two projected endpoints - the port's part walk only queues
    /// the 3/4/5/6 face primitives, so a line-only bolt (CONFT Cobj 12/14/54) would otherwise be
    /// invisible. Viewer presentation like the beam lines, not the retail quad emission.
    /// Returns the number of lines drawn.
    /// </summary>
    private int DrawEnemyShotLines(Gte.Mat view)
    {
        if (_enemyFire is not { ShotCount: > 0 } fire) return 0;
        int lines = 0;
        foreach (var shot in fire.ShotViews)
        {
            if (!_modelsById.TryGetValue(shot.ModelId, out var boltModel)
                || !boltModel.Vertices.TryGetValue(1, out var boltVerts) || boltVerts.Count == 0) continue;
            var matrix = Gte.Load(EnemyShotMatrix(shot, view));
            foreach (var poly in boltModel.Polygons)
            {
                if ((poly.Flags1 & 0xF) != 7) continue;
                if (poly.V0 >= boltVerts.Count || poly.V1 >= boltVerts.Count) continue;
                var projected = ModelRender.Project(matrix,
                    new[] { boltVerts[poly.V0], boltVerts[poly.V1] }, Focal, Ofx, Ofy, 1);
                if (projected.Length < 2 || (projected[0].Clip & 1) != 0 || (projected[1].Clip & 1) != 0)
                    continue;
                Line((short)projected[0].Xy, (short)(projected[0].Xy >> 16),
                    (short)projected[1].Xy, (short)(projected[1].Xy >> 16), BoltLineColour);
                lines++;
            }
        }
        return lines;
    }

    /// <summary>
    /// Draws the live enemy muzzle effects (the gSpawnTypeAtOwner spawns of 8005F6E8.c:431-441)
    /// as a small on-top cross at each muzzle position, like the beam lines: retail's surface for
    /// the CONFT column 0xDC record is the kind-0x5C procedural dome patch of gBuildDomePatchMesh,
    /// which this port does not build, so the marker is viewer presentation, not retail geometry.
    /// Returns the number of lines drawn.
    /// </summary>
    private int DrawEnemyMuzzleEffects(Gte.Mat view)
    {
        if (_enemyFire is not { MuzzleEffectCount: > 0 } fire) return 0;
        int lines = 0;
        foreach (var effect in fire.MuzzleEffects)
        {
            var centre = ProjectWorld(effect.X, effect.Y, effect.Z, view);
            if (centre is null) continue;
            int cx = centre.Value.X, cy = centre.Value.Y;
            Line(cx - 5, cy, cx + 5, cy, MuzzleFlashColour);
            Line(cx, cy - 5, cx, cy + 5, MuzzleFlashColour);
            Line(cx - 3, cy - 3, cx + 3, cy + 3, MuzzleFlashColour);
            lines += 3;
        }
        return lines;
    }

    private static readonly byte[] MuzzleFlashColour = { 0xFF, 0xC0, 0x40 };

    private static readonly byte[] BoltLineColour = { 0xFF, 0xD8, 0x60 };
}
