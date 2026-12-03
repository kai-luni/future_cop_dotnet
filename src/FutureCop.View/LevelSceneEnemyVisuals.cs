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
    /// Fallback overlay line for type-7 (gBuildLineQuad, func_80015830) enemy bolt parts whose
    /// endpoints were clipped by PartPrep. Unclipped type-7 parts are queued as real tapered quads
    /// by QueueEnemyShots -> QueueModel -> ModelRender.PartPrep case 7.
    /// Returns the number of fallback lines drawn.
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
                if (projected.Length < 2) continue;
                // Unclipped type-7 parts are already queued as tapered quads by QueueEnemyShots.
                if ((projected[0].Clip & 1) == 0 && (projected[1].Clip & 1) == 0)
                    continue;
                if (projected[0].Z <= 0 || projected[1].Z <= 0)
                    continue;
                Line((short)projected[0].Xy, (short)(projected[0].Xy >> 16),
                    (short)projected[1].Xy, (short)(projected[1].Xy >> 16), BoltLineColour);
                lines++;
            }
        }
        return lines;
    }

    private readonly Dictionary<int, Dictionary<byte, SpawnTableRecord>> _effectBanks = new();
    private readonly Dictionary<byte, DomePatchMesh?> _domeMeshCache = new();
    private readonly List<DomeMuzzleEffect> _domeMuzzleEffects = new();
    private const ushort GreyAdditivePage = 0x13E; // gFinishLevelLoad.c:91-103

    /// <summary>
    /// Resolves D_800A7040[<paramref name="row"/>][<paramref name="column"/>] with the raw payload,
    /// one bank per row cached on first use. gInstallSpawnRecord (func_8003C404) replaces the bank
    /// slot, so the last record in file order wins, exactly like the fire path's row-0 scan.
    /// </summary>
    private SpawnTableRecord? ResolveEffectRecord(int row, byte column)
    {
        if (!_effectBanks.TryGetValue(row, out var bank))
        {
            bank = new Dictionary<byte, SpawnTableRecord>();
            foreach (var record in EnemySpawnTable.ScanBankRecords(_file.Bytes, row))
                bank[record.Column] = record;
            _effectBanks[row] = bank;
        }
        return bank.GetValueOrDefault(column);
    }

    // Consume newborn fire-tail records before their short-lived marker window elapses.
    // The enemy-fire tick both appends them and increments their age by fireTicks.
    private void AdvanceEnemyMuzzleEffects(int dt, int fireTicks)
    {
        if (dt > 0) _domeMuzzleEffects.RemoveAll(effect => !effect.Advance(dt));
        if (fireTicks <= 0 || _enemyFire is not { MuzzleEffectCount: > 0 } fire) return;
        foreach (var effect in fire.MuzzleEffects)
        {
            if (effect.Age != fireTicks) continue;
            byte column = (byte)effect.Column;
            var record = ResolveEffectRecord(0, column);
            if (record is not { Kind: SpawnTableEntry.KindDomeMeshEffect, Payload.Length: >= 0x54 })
                continue;
            if (!_domeMeshCache.TryGetValue(column, out var mesh))
            {
                mesh = DomePatchMesh.FromEffectRecord(record);
                _domeMeshCache.Add(column, mesh);
            }
            _domeMuzzleEffects.Add(new DomeMuzzleEffect(record, mesh, effect.X, effect.Y, effect.Z));
        }
    }

    private int DrawEnemyMuzzleMarkers(Gte.Mat view)
    {
        if (_enemyFire is not { MuzzleEffectCount: > 0 } fire) return 0;
        int prims = 0;
        foreach (var effect in fire.MuzzleEffects)
        {
            if (effect.EffectKind == SpawnTableEntry.KindDomeMeshEffect) continue;
            var centre = ProjectWorld(effect.X, effect.Y, effect.Z, view);
            if (centre is null) continue;
            int cx = centre.Value.X, cy = centre.Value.Y;
            Line(cx - 5, cy, cx + 5, cy, MuzzleFlashColour);
            Line(cx, cy - 5, cx, cy + 5, MuzzleFlashColour);
            Line(cx - 3, cy - 3, cx + 3, cy + 3, MuzzleFlashColour);
            prims += 3;
        }
        return prims;
    }

    // gDrawAttachedModelList.c:83-98: only the flagged branch owns a mesh.
    private int QueueEnemyMuzzleEffects(Gte.Mat view, ref int drawOrder)
    {
        int prims = 0;
        foreach (var effect in _domeMuzzleEffects)
        {
            var (mx, my, mz) = MechWorld;
            int x = (effect.X - mx) >> 4, y = (effect.Y - my) >> 4, z = (effect.Z - mz) >> 4;
            int reach = 0x1FFFF + (effect.Size << 4);
            var local = new Gte.Mat(effect.Rotation?.W ?? IdentityRotation, x << 4, y << 4, z << 4);
            if (reach < 0 || (long)x * x + (long)y * y + (long)z * z > (long)(reach >> 4) * (reach >> 4))
                continue;
            var matrix = Gte.Load(ScriptRender.Compose(local, view));
            prims += effect.Mesh is { } mesh
                ? QueueDomePatch(effect, mesh, matrix, ref drawOrder)
                : QueueFlatRing(effect, matrix, ref drawOrder);
        }
        return prims;
    }

    private int QueueFlatRing(DomeMuzzleEffect effect, Gte.Loaded matrix, ref int drawOrder)
    {
        int prims = 0;
        foreach (var (a, b, c, d) in effect.RingQuads())
        {
            var v = ModelRender.Project(matrix, new[] { a, b, c, d }, Focal, Ofx, Ofy, 1);
            if (((v[0].Clip | v[1].Clip | v[2].Clip | v[3].Clip) & 1) != 0) continue;
            int depth = v.Min(point => point.Z) - 0x100;
            uint[] packet;
            if ((effect.Flags & 1) != 0)
            {
                // gDrawFlatRing.c:212-285: Cbmp slot 5, atlas cells 32x25, neutral tint.
                var page = _textures.Resources.FirstOrDefault(r => r.Id == 6);
                if (page is null) continue;
                uint uv = (uint)(effect.TextureU | (0xE2 << 8));
                packet = new uint[]
                {
                    0, 0x2E808080, (uint)v[0].Xy, (uv + 31) | ((uint)page.Clut << 16),
                    (uint)v[1].Xy, (uv + 31 + (24 << 8)) | ((uint)page.Tpage << 16),
                    (uint)v[2].Xy, uv, (uint)v[3].Xy, uv + (24 << 8),
                };
                depth = (v[0].Z + v[1].Z + v[2].Z + v[3].Z) / 4 - 0x100;
            }
            else
            {
                // gDrawFlatRing.c:287-338: RGB gradients across each band on the solid additive page.
                packet = AdditiveQuad(v[0], v[1], v[2], v[3], effect.InnerColour, effect.OuterColour);
                packet[7] = packet[1]; // C stores the same colour/opcode word at both inner vertices.
            }
            _drawQueue.Add(new DrawItem { Key = depth, Order = drawOrder++, Packet = packet });
            prims++;
        }
        return prims;
    }

    private static uint[] AdditiveQuad(ScreenVertex a, ScreenVertex b, ScreenVertex c, ScreenVertex d,
        uint inner, uint outer) => new uint[]
    {
        0, 0x3E000000u | inner, (uint)a.Xy, 0,
        outer, (uint)b.Xy, ((uint)GreyAdditivePage << 16) | 1,
        inner, (uint)c.Xy, 0x101,
        outer, (uint)d.Xy, 0x100,
    };

    private int QueueDomePatch(DomeMuzzleEffect effect, DomePatchMesh mesh, Gte.Loaded matrix,
        ref int drawOrder)
    {
        var verts = new Vertex[mesh.VertexCount];
        for (int i = 0; i < verts.Length; i++)
        {
            var v = mesh.Vertices[i];
            int size = effect.Size;
            verts[i] = new Vertex((short)((v.X * size) >> 12), (short)((v.Y * size) >> 12),
                (short)((v.Z * size) >> 12));
        }
        var projected = ModelRender.Project(matrix, verts, Focal, Ofx, Ofy, 1);
        int prims = 0;
        foreach (var face in mesh.Faces)
        {
            var a = projected[face.I0];
            var b = projected[face.I1];
            var c = projected[face.I2];
            var d = face.Count == 4 ? projected[face.I3] : c;
            if (((a.Clip | b.Clip | c.Clip | d.Clip) & 1) != 0) continue;
            uint[] packet = face.Count == 4
                ? AdditiveQuad(a, b, d, c, effect.InnerColour, effect.OuterColour)
                : new uint[] { 0, 0x36000000u | effect.InnerColour, (uint)a.Xy, 0,
                    effect.OuterColour, (uint)b.Xy, ((uint)GreyAdditivePage << 16) | 0x101,
                    effect.OuterColour, (uint)c.Xy, 1 };
            int depth = Math.Min(Math.Min(a.Z, b.Z), Math.Min(c.Z, d.Z)) - 0x100;
            _drawQueue.Add(new DrawItem { Key = depth, Order = drawOrder++, Packet = packet });
            prims++;
        }
        return prims;
    }

    private static readonly byte[] MuzzleFlashColour = { 0xFF, 0xC0, 0x40 };

    private static readonly byte[] BoltLineColour = { 0xFF, 0xD8, 0x60 };
}
