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
    /// func_80017668 for a Cact linked prop (kinds 6/8/30/33/36): its obj +0x28 instance is the
    /// prop's own model (<see cref="CactLinkedPropEntity.Model"/>) under the live +0x2C matrix
    /// the prop tick rebuilds (<see cref="LinkedPropPlacement.Pose"/>), with the tracked frame.
    /// The fallback is the entity origin, like the spawned-unit path.
    /// </summary>
    internal static (int X, int Y, int Z) UnitPartVertex(CactLinkedPropEntity prop, int part)
    {
        if (prop.Model is { } model)
        {
            int frame = Math.Max(0, (int)(prop.Animation?.Frame ?? 0));
            return PointVertex(model, frame, part, new Gte.Mat(prop.Placement.Pose.W, prop.X, prop.Y, prop.Z), (prop.X, prop.Y, prop.Z));
        }
        return (prop.X, prop.Y, prop.Z);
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
        var origin = Pass.Origin;
        int lx = (shot.X - origin.X) >> 4;
        int ly = (shot.Y - origin.Y) >> 4;
        int lz = (shot.Z - origin.Z) >> 4;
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
        var pass = Pass;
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
                    new[] { boltVerts[poly.V0], boltVerts[poly.V1] }, Focal, pass.Ofx, Ofy, pass.PlayerCount);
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
    private readonly Dictionary<(int Row, byte Column), DomePatchMesh?> _domeMeshCache = new();
    private readonly List<DomeMuzzleEffect> _domeMuzzleEffects = new();
    private const ushort GreyAdditivePage = 0x13E; // gFinishLevelLoad.c:91-103

    /// <summary>
    /// One func_8006D520 call of the last tick: the node and the words of the flat branch it asked
    /// for (gDrawGroundMarker.c:131-134), plus the source word the branch selected for the blast
    /// (:115-129) - the tagged player's +0x14 word, the linked anchor's +0x04 owner word while
    /// anchor +0x38 == 0, or 0 otherwise.
    /// </summary>
    internal readonly record struct GroundMarkerCall(int Row, byte Column, int Strength, int Radius,
        int DeadZone, uint SourceWord);

    /// <summary>
    /// The func_8006D520 calls of the last <see cref="AdvanceEnemyMuzzleEffects"/>, in tick order
    /// (gTickEffectNodes.c:116, :144 and :146). Diagnostic surface for the tests.
    /// </summary>
    internal List<GroundMarkerCall> LastGroundMarkerCalls { get; } = new();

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
        if (dt > 0)
        {
            // gTickEffectNodes.c:116/:144/:146 read the node's sub-block word +0x2E through the live
            // source record the spawn installed at +0x20 (gSpawnObjectFromTable.c:347), so a stored
            // cell-event value changes the gate of a node that is already alive.
            if (_spawnFactory is { } factory)
                foreach (var effect in _domeMuzzleEffects)
                    effect.Strength = factory.GetCell(effect.Row, effect.Column) is { } cell
                        ? cell.Unk2E
                        : effect.Strength;
            LastGroundMarkerCalls.Clear();
            // D_8009FA50: incremented at the round start (gRunGameFrameLoop.c:128) before any pass
            // in the frame runs, so :144 fires on the exact retail frame phase.
            if (_domeMuzzleEffects.Count > 0)
            {
                // gRunEntityWorldTick.c:79 runs gSyncAttachedNodes (gSyncAttachedNodes.c:118-171)
                // before gRunSceneListPassesOnScratch -> gTickEffectNodes (:101), detaching any
                // anchor whose linked owner's +0x08 word diverged by setting anchor +0x38 = 1.
                foreach (var effect in _domeMuzzleEffects)
                    effect.Link?.Sync();
                int frame = unchecked((int)SpawnFactory.ParticlePoolState.FrameCounter);
                _domeMuzzleEffects.RemoveAll(effect => !effect.Advance(dt, frame, DrawGroundMarker));
            }
        }
        if (fireTicks > 0 && _enemyFire is { MuzzleEffectCount: > 0 } fire)
        {
            foreach (var effect in fire.MuzzleEffects)
            {
                if (effect.Age != fireTicks) continue;
                byte column = (byte)effect.Column;
                var record = ResolveEffectRecord(0, column);
                if (record is not { Kind: SpawnTableEntry.KindDomeMeshEffect, Payload.Length: >= 0x54 })
                    continue;
                _domeMuzzleEffects.Add(new DomeMuzzleEffect(record, DomeMeshOf(record), effect.X,
                    effect.Y, effect.Z));
            }
        }
    }

    /// <summary>
    /// The player half of the bucket-2 node list: a weapon's kind-0x5C spawn goes through
    /// gSpawnTypeAtOwner into gSpawnDomeMeshEffect (gSpawnObjectFromTable.c:322-324), so it is a node
    /// of <c>D_800A1070[2]</c> (gPrependSpawnNodeByKind.c:41-49) that gRunSceneListPasses ticks with
    /// gTickEffectNodes, and nothing in retail keeps it out of that tick because a player fired it.
    /// The node's position is the spawn position, the words 9..11 of the placement
    /// gSpawnObjectFromTable.c:386-388 copies into the object. The tick of the frame runs before the
    /// fire, so the node is first stepped in the next frame. <paramref name="teamFlags"/> is the
    /// node's +0x10 team byte: the impact spawns carry the bits gSpawnBeamContactImpact.c:102-125
    /// tagged, every other spawn passes 0. <paramref name="linkOwner"/> is the owner entity passed to
    /// gSpawnTypeAtOwner (<c>gWriteCellEventValue.c:58</c> -&gt; <c>gCreateModelNode.c:174-180</c>
    /// with anchor <c>+0x38 = 0</c>, or <c>null</c> for <c>gSpawnTypeAtOwner(0, ...)</c> with anchor
    /// <c>+0x38 = 1</c> at <c>gCreateModelNode.c:185-212</c>), stored at marker <c>+0x1C</c> by
    /// <c>gSpawnObjectFromTable.c:352</c>.
    /// </summary>
    internal void AddCellEventNode(byte column, int x, int y, int z, short nodeWidth, byte teamFlags,
        LiveEntity? linkOwner = null)
    {
        var record = ResolveEffectRecord(1, column);
        if (record is not { Kind: SpawnTableEntry.KindDomeMeshEffect, Payload.Length: >= 0x54 }) return;
        _domeMuzzleEffects.Add(new DomeMuzzleEffect(record, DomeMeshOf(record), x, y, z, nodeWidth,
            teamFlags, new MarkerAnchorLink(linkOwner)));
    }

    private DomePatchMesh? DomeMeshOf(SpawnTableRecord record)
    {
        if (_domeMeshCache.TryGetValue((record.Row, record.Column), out var cached)) return cached;
        var mesh = DomePatchMesh.FromEffectRecord(record);
        _domeMeshCache.Add((record.Row, record.Column), mesh);
        return mesh;
    }

    /// <summary>
    /// func_8006D520 gDrawGroundMarker (gDrawGroundMarker.c:88-138): the node's contact field, the
    /// reader the cell-event word of gWriteCellEventValue finally reaches. The centre is the node's
    /// own translation (<c>base + 0x24</c>; gResolveNodeTransform.c:57,79,100 answers the caller's
    /// own block while the record's +0x32 has no 0x100 bit, and gSpawnObjectFromTable.c:386-388
    /// writes that block's words 9..11 from the placement), the strength is <c>+0x2E</c> (:103,
    /// :131), the radius <c>(+0x12 + +0x70) &lt;&lt; 4</c> - doubled under flags bit 0x10 - and the
    /// flat branch's inner dead zone <c>+0x9A &lt;&lt; 4</c> (:131-134), banded mode 2 under bit 0x40.
    /// Colour: the flat branch (:108-129) passes the blast's source record selected by the node's
    /// +0x10 flags byte - bit 0x08 answers D_8009FA58[0] (player 1), bit 0x10 D_8009FA58[1]
    /// (player 2, the D_8009FA5C slot), else <c>e-&gt;unk1C-&gt;unk04</c> when the anchor link exists
    /// and its <c>+0x38</c> byte is 0, else 0 (:115-129). func_800410BC then reads the record's +0x14
    /// as the message word and passes the record itself as the message source
    /// (gApplyRadialContactDamage.c:177-183). Action-0x0F spawns pass the firing owner through
    /// gWriteCellEventValue.c:58 -&gt; gCreateModelNode.c:174-180 (+0x38 = 0) -&gt;
    /// gSpawnObjectFromTable.c:352 (+0x1C), while beam-impact spawns tag team bits
    /// (gSpawnBeamContactImpact.c:102-125) on a source-less anchor (+0x38 = 1). A player's +0x14 word
    /// follows the port's standing convention (LevelWeapons.OwnerSourceWord, pinned by the
    /// message-0x0E and D_8009F374 rows of BeamSweepEffectTests). The tilted cone branch (:95-107) is
    /// shipped-unreachable (0 of 604 reassembled kind-0x5C records carry +0x52 bit 0x400) and stays
    /// unported.
    /// </summary>
    private void DrawGroundMarker(DomeMuzzleEffect effect)
    {
        int radius = ((effect.Flags & 0x10) != 0
            ? effect.Size + effect.Thickness * 2
            : effect.Size + effect.Thickness) << 4;
        // :133: the dead zone is +0x9A, the width the previous marker call left, not the live one.
        int deadZone = effect.PreviousWidth << 4;
        // gDrawGroundMarker.c:115-129, flat branch only: +0x10 team bits select P1/P2 first;
        // otherwise a live anchor link (e->unk1C != 0 && e->unk1C->unk38 == 0) supplies e->unk1C->unk04,
        // else 0 (:121-127).
        uint sourceWord = 0;
        LiveEntity? source = null;
        if ((effect.Flags & 0x400) == 0)
        {
            if ((effect.TeamFlags & 0x08) != 0)
                source = _playerUnit;
            else if ((effect.TeamFlags & 0x10) != 0)
                source = _secondPlayerUnit;
            else if (effect.Link is { Unk38: 0, Owner: { } linkOwner })
                source = linkOwner;

            if (source is not null)
                sourceWord = MarkerSourceWord(source);
        }
        LastGroundMarkerCalls.Add(new GroundMarkerCall(effect.Row, effect.Column, effect.Strength,
            radius, deadZone, sourceWord));
        // :95: bit 0x400 selects the tilted gApplyConeContactDamage branch, shipped-unreachable
        // (0 of 604 reassembled kind-0x5C records carry +0x52 bit 0x400); gDrawGroundMarker.c:108-135
        // is the branch of every shipped kind-0x5C cell.
        if ((effect.Flags & 0x400) != 0) return;
        if (Entities is not { } world) return;
        int mode = (effect.Flags & 0x40) != 0 ? 2 : 0;
        RadialContactDamage.ApplyBandedRadialDamage(world,
            new[] { effect.X, effect.Y, effect.Z }, effect.Strength, radius, sourceWord, source,
            deadZone, (byte)mode);
    }

    // gApplyRadialContactDamage.c:177-180 reads arg3->unk14 as the message word. Player +0x14
    // follows the port's standing OwnerSourceWord convention (RecordId | 0x8000); other entities
    // carry their plain +0x14 RecordId (gInitEntityBase.c:119).
    private static uint MarkerSourceWord(LiveEntity source) =>
        source is PlayerUnit player
            ? unchecked((uint)player.RecordId) | 0x8000u
            : unchecked((uint)(ushort)source.RecordId);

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
            var (mx, my, mz) = Pass.Origin;
            int x = (effect.X - mx) >> 4, y = (effect.Y - my) >> 4, z = (effect.Z - mz) >> 4;
            int reach = 0x1FFFF + (effect.Size << 4);
            // gDrawShadedModel.c:286-300: the node basis turns the patch only with mesh flag 8;
            // the other meshes take the camera rotation alone.
            int[] basis = effect.Mesh is { } m && (m.Flags & 8) != 0 && effect.Rotation is { } rotation
                ? rotation.W : IdentityRotation;
            var local = new Gte.Mat(basis, x << 4, y << 4, z << 4);
            // gDrawAttachedModelList.c:89-94 and gDrawFlatRing.c:137 measure from the argument of the pass.
            var centre = SceneCentre(Pass);
            long dx = (effect.X - centre.X) >> 4, dy = (effect.Y - centre.Y) >> 4, dz = (effect.Z - centre.Z) >> 4;
            if (reach < 0 || dx * dx + dy * dy + dz * dz > (long)(reach >> 4) * (reach >> 4))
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
        var pass = Pass;
        foreach (var (a, b, c, d) in effect.RingQuads())
        {
            var v = ModelRender.Project(matrix, new[] { a, b, c, d }, Focal, pass.Ofx, Ofy, pass.PlayerCount);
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

    /// <summary>
    /// gDrawShadedModel (func_8006CB58) for one dome-patch mesh. gScaleVertexStream (func_8006CAAC)
    /// scales the patch into <c>gTableBuffer</c> once per mirrored corner point (mesh flag 4 drops
    /// the far z half, flag 2 the lower hemisphere), the whole stream is projected in one batch, and
    /// every face of every copy whose vertices are all on screen (clip byte 0xC0) becomes one gouraud
    /// packet on the grey additive page keyed by the face's minimum depth. The colour steps from the
    /// record's base RGB toward its target every <see cref="DomePatchMesh.Height"/> faces in
    /// <see cref="DomePatchMesh.MeshWidth"/> steps; vertices 0 and 2 carry the previous step, 1 and 3
    /// the new one. Mesh flag 1 starts the countdown at height * width, so the leading faces are
    /// skipped exactly as in the original.
    /// </summary>
    private int QueueDomePatch(DomeMuzzleEffect effect, DomePatchMesh mesh, Gte.Loaded matrix,
        ref int drawOrder)
    {
        // gDrawShadedModel.c:138-245: the corner points, +-size with the x/z swap selectors.
        int size = effect.Size, neg = -size;
        var corners = new (short X, short Y, short Z, byte A, byte B)[16];
        corners[0] = ((short)size, (short)size, (short)size, 0, 2);
        corners[1] = ((short)size, (short)size, (short)size, 2, 0);
        corners[2] = ((short)neg, (short)size, (short)size, 0, 2);
        corners[3] = ((short)neg, (short)size, (short)size, 2, 0);
        int n = 4;
        if ((mesh.Flags & 4) == 0)
        {
            n = 8;
            corners[4] = ((short)size, (short)size, (short)neg, 0, 2);
            corners[5] = ((short)neg, (short)size, (short)neg, 0, 2);
            corners[6] = ((short)size, (short)size, (short)neg, 2, 0);
            corners[7] = ((short)neg, (short)size, (short)neg, 2, 0);
        }
        if ((mesh.Flags & 2) == 0)
        {
            corners[n] = ((short)size, (short)neg, (short)size, 0, 2);
            corners[n + 1] = ((short)size, (short)neg, (short)size, 2, 0);
            corners[n + 2] = ((short)neg, (short)neg, (short)size, 0, 2);
            corners[n + 3] = ((short)neg, (short)neg, (short)size, 2, 0);
            n += 4;
            if ((mesh.Flags & 4) == 0)
            {
                corners[12] = ((short)size, (short)neg, (short)neg, 0, 2);
                corners[13] = ((short)neg, (short)neg, (short)neg, 0, 2);
                corners[14] = ((short)size, (short)neg, (short)neg, 2, 0);
                corners[15] = ((short)neg, (short)neg, (short)neg, 2, 0);
                n += 4;
            }
        }

        // gScaleVertexStream.c:61-63: x' = corner.x * vertex[corner.a] >> 12, y' = corner.y * y >> 12,
        // z' = corner.z * vertex[corner.b] >> 12, the table being the mesh's own 4-s16 vertex stride.
        int stride = mesh.VertexCount;
        var verts = new Vertex[stride * n];
        for (int k = 0; k < n; k++)
        {
            var corner = corners[k];
            for (int j = 0; j < stride; j++)
            {
                var v = mesh.Vertices[j];
                verts[k * stride + j] = new Vertex(
                    (short)((corner.X * (corner.A == 0 ? v.X : v.Z)) >> 12),
                    (short)((corner.Y * v.Y) >> 12),
                    (short)((corner.Z * (corner.B == 0 ? v.X : v.Z)) >> 12));
            }
        }
        var pass = Pass;
        var projected = ModelRender.Project(matrix, verts, Focal, pass.Ofx, Ofy, pass.PlayerCount);

        // gDrawShadedModel.c:246-282: the per-step delta toward the target colour, by mesh width.
        int div = mesh.MeshWidth, cnt = mesh.Height;
        int Step(int from, int to) => div switch
        {
            8 => (to - from) << 1,
            2 => (to - from) << 3,
            4 => (to - from) << 2,
            _ => ((to - from) << 4) / div,
        };
        int b0 = (int)(effect.InnerColour & 0xFF), b1 = (int)((effect.InnerColour >> 8) & 0xFF), b2 = (int)((effect.InnerColour >> 16) & 0xFF);
        int d0 = (ushort)Step(b0, (int)(effect.OuterColour & 0xFF));
        int d1 = (ushort)Step(b1, (int)((effect.OuterColour >> 8) & 0xFF));
        int d2 = (ushort)Step(b2, (int)((effect.OuterColour >> 16) & 0xFF));
        int cur0 = b0 << 4, cur1 = b1 << 4, cur2 = b2 << 4;
        uint colour = effect.InnerColour, hi = 0, lo = 0;
        int countdown = (mesh.Flags & 1) != 0 ? cnt * div : 0;
        bool flagged = false;

        int prims = 0;
        for (int i = 0; i < mesh.FaceCount; i++)
        {
            // gDrawShadedModel.c:325-360: the step fires when the low byte of the countdown goes
            // negative; cur accumulates the u16 deltas, the packet takes cur >> 4 per channel.
            int rest = countdown - 1;
            countdown = rest;
            if ((sbyte)rest < 0)
            {
                flagged = true;
                hi = colour;
                cur0 = (ushort)(cur0 + d0);
                cur1 = (ushort)(cur1 + d1);
                cur2 = (ushort)(cur2 + d2);
                colour = (uint)(byte)((uint)cur0 >> 4) | (uint)(byte)((uint)cur1 >> 4) << 8
                    | (uint)(byte)((uint)cur2 >> 4) << 16;
                lo = colour;
                countdown = cnt - 1;
            }
            if (!flagged) continue;
            var face = mesh.Faces[i];
            for (int j = 0; j < n; j++)
            {
                int o = j * stride;
                var a = projected[o + face.I0];
                var b = projected[o + face.I1];
                var c = projected[o + face.I2];
                var d = face.Count == 4 ? projected[o + face.I3] : c;
                int union = a.Clip | b.Clip | c.Clip | (face.Count == 4 ? d.Clip : 0);
                if ((union & 1) != 0 || union != 0xC0) continue;
                int depth = (Math.Min(Math.Min(a.Z, b.Z), Math.Min(c.Z, d.Z)) - 0x100) & 0xFFFFFF;
                // Vertices 0 and 2 take the previous step, 1 and 3 the new one; the quad submits
                // (0, 1, 3, 2) as the GPU order of gDrawShadedModel.c:395-433.
                uint[] packet;
                if (face.Count == 4)
                {
                    packet = AdditiveQuad(a, b, d, c, hi, lo);
                    packet[7] = packet[1]; // C stores the same colour/opcode word at both inner vertices.
                }
                else
                {
                    packet = new uint[] { 0, 0x36000000u | hi, (uint)a.Xy, 0,
                        lo, (uint)b.Xy, ((uint)GreyAdditivePage << 16) | 0x101,
                        lo, (uint)c.Xy, 1 };
                }
                _drawQueue.Add(new DrawItem { Key = depth, Order = drawOrder++, Packet = packet });
                prims++;
            }
        }
        return prims;
    }

    private static readonly byte[] MuzzleFlashColour = { 0xFF, 0xC0, 0x40 };

    private static readonly byte[] BoltLineColour = { 0xFF, 0xD8, 0x60 };
}
