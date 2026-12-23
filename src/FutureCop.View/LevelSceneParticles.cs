using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// Scene-side driver and point-tile renderer for kind-<c>0x5E</c> <see cref="PeriodicParticleEmitter"/>
/// instances spawned through <see cref="SpawnTableFactory"/> (<c>gRunEntityWorldTick</c> bucket
/// <c>D_800A1070[3]</c>, <c>gTickChainEffectList</c> <c>func_800441DC</c>, and
/// <c>gDrawPointTileList</c> / <c>gDrawObjectPointTiles</c> <c>func_800445B0</c> / <c>func_80044260</c>).
/// </summary>
public sealed partial class LevelScene
{
    private readonly List<PeriodicParticleEmitter> _periodicEmitters = new();
    private readonly HashSet<PeriodicParticleEmitter> _pendingPeriodicEmitters = new();
    private bool _inEntityWorldTick;

    /// <summary>Live kind-<c>0x5E</c> periodic particle emitters registered with this scene.</summary>
    public IReadOnlyList<PeriodicParticleEmitter> PeriodicEmitters => _periodicEmitters;

    /// <summary>Shared global particle counter, frame counter, and packet-pool state of this scene.</summary>
    public PeriodicParticlePoolState PeriodicParticlePool => SpawnFactory.ParticlePoolState;

    /// <summary>Point tiles queued into the painter's-order pass during the last <see cref="Render"/>.</summary>
    public int PeriodicParticleTiles { get; private set; }

    /// <summary>
    /// When true, no kind-<c>0x5E</c> emitter is created or advanced and no point tile is queued: the
    /// whole feature is off, as before todo 180. Tests use it as the disable control that must
    /// reproduce the pre-todo digests; production leaves it false.
    /// </summary>
    internal bool PeriodicParticlesDisabled { get; set; }

    /// <summary>
    /// One point tile queued by the last <see cref="Render"/> (attribution diagnostics). <c>Abr</c>
    /// is the GPU semi-transparency mode the tile was drawn under: bits 5..6 of its own 0xE1
    /// draw-mode word, or the mode the preceding packet left active when it has none
    /// (<see cref="DrawPointTile"/> writes that resolved value back).
    /// </summary>
    internal readonly record struct PointTileRecord(int Emitter, int X, int Y, int Size, uint Colour,
        bool Semi, int Abr, int Key, int Sz3, ushort Flags1A, byte Flags8D);

    /// <summary>The point tiles the last <see cref="Render"/> queued, in queue order.</summary>
    internal List<PointTileRecord> LastPointTiles { get; } = new();

    /// <summary>
    /// Port-only diagnostic: when true the emitters are created, advanced and their tiles queued
    /// exactly as in production, but <see cref="DrawPointTile"/> writes no pixel. The golden
    /// attribution test uses it to show the point-tile raster is the only pixel change of the feature.
    /// </summary>
    internal bool PointTileRasterSuppressed { get; set; }

    internal void RegisterPeriodicEmitter(PeriodicParticleEmitter emitter)
    {
        if (PeriodicParticlesDisabled) return;
        if (_periodicEmitters.Contains(emitter)) return;
        if (_inEntityWorldTick) _pendingPeriodicEmitters.Add(emitter);
        _periodicEmitters.Add(emitter);
    }

    private void AdvancePeriodicEmitters(int dt)
    {
        if (PeriodicParticlesDisabled) return;
        if (_spawnFactory is null && _periodicEmitters.Count == 0) return;
        var pool = SpawnFactory.ParticlePoolState;

        _weapons?.SyncPeriodicEmitters(dt, advanceStandalone: false, Map);
        // gTickEffectNodes walks one scene-wide node list per frame (gRunSceneListPasses.c:45 passes
        // gListHeads[2]) and reads no owner, so the node a spawn created for either player's weapon
        // block is stepped by the same pass (gTickEffectNodes.c:102-149). The second block's emitters
        // sync in the same pass, after the first player's, the order the two blocks fire in this
        // frame (LevelScene.AdvanceFrame runs P1's Advance before P2's).
        _secondWeapons?.SyncPeriodicEmitters(dt, advanceStandalone: false, Map);
        if (_periodicEmitters.Count == 0) return;

        Func<int, int, int, int> groundHeight = (wx, wy, wz) => LevelGround.Height(Map, wx, wy, wz, out _);
        for (int i = _periodicEmitters.Count - 1; i >= 0; i--)
        {
            var emitter = _periodicEmitters[i];
            if (_pendingPeriodicEmitters.Contains(emitter)) continue;
            if (!emitter.AdvanceFrame(dt, pool, groundHeight))
                _periodicEmitters.RemoveAt(i);
        }
        _weapons?.SyncPeriodicEmitters(0, advanceStandalone: false, Map);
        _secondWeapons?.SyncPeriodicEmitters(0, advanceStandalone: false, Map);
    }

    private void FlushPendingPeriodicEmitters()
    {
        _pendingPeriodicEmitters.Clear();
    }

    private readonly List<MeshFractureEntity> _meshFractures = new();
    private readonly List<MeshFractureEntity> _pendingMeshFractures = new();

    /// <summary>Live kind-<c>0x5A</c> polygon fractures in bucket 4 (<c>D_800A1070[4]</c>, <c>gPrependSpawnNodeByKind.c:46</c>).</summary>
    public IReadOnlyList<MeshFractureEntity> MeshFractures => _meshFractures;

    /// <summary>Polygon fragments the last <see cref="Render"/> queued for <see cref="MeshFractures"/>.</summary>
    public int DebrisFragmentFaces { get; private set; }

    private void RegisterMeshFracture(MeshFractureEntity entity) => _pendingMeshFractures.Add(entity);

    /// <summary>
    /// Bucket 4 of the world tick: the lifecycle pass (<c>gRunEntityWorldTick.c:78-101</c>), then
    /// gTickDebrisList (<c>gRunSceneListPasses.c:49</c>), then gUpdateDebrisOwners
    /// (<c>gRunEntityWorldTick.c:104</c>).
    /// </summary>
    private void AdvanceMeshFractures(int dt)
    {
        if (_meshFractures.Count == 0) return;
        for (int i = 0; i < _meshFractures.Count;)
        {
            if (_meshFractures[i].UpdateLifecycle(dt))
            {
                _meshFractures[i].Release();
                _meshFractures.RemoveAt(i);
            }
            else i++;
        }
        uint frame = SpawnFactory.ParticlePoolState.FrameCounter;
        foreach (var entity in _meshFractures)
            entity.Step(dt, frame, (x, y, z) => LevelGround.Height(Map, x, y, z, out _));
        foreach (var entity in _meshFractures) entity.RemoveExpired();
    }

    /// <summary>
    /// gDrawDebrisFragments (<c>func_8004C5C8</c>, <c>gDrawDebrisFragments.c:176-243</c>): an object whose
    /// parent transform lies within 0x1FFFF of the view anchor draws each fragment under its own spin
    /// at its own position. Both sides are drawn, a corner with clip bit 0 drops the polygon
    /// (<c>:233</c>), and gEmitFlatShadedPoly sorts it by the first corner's depth alone
    /// (<c>gEmitFlatShadedPoly.c:99</c>).
    /// </summary>
    /// <remarks>
    /// The one normal of the flat shading call (gGteShadeNccs) has no counterpart: the port draws
    /// model faces unlit. The UV offset of the anchor (<c>:212-215</c>) stays out as well, like it does
    /// where the port draws the same companion alive.
    /// </remarks>
    private int QueueDebrisFragments(Gte.Mat view, ref int drawOrder)
    {
        if (_meshFractures.Count == 0) return 0;
        var pass = Pass;
        var origin = pass.Origin;
        var centre = SceneCentre(pass);                                                    // gRunViewScenePasses.c:80-84
        int faces = 0;
        var rotation = new int[9];
        var corners = new Vertex[4];
        foreach (var entity in _meshFractures)
        {
            if ((entity.Flags0F & 8) != 0 || (entity.Flags7B & 0x18) != 0 || entity.Model is not { } model)
                continue;                                                                      // :197-203
            // gGetObjectTransform.c:49-64: the anchor's holder, else the anchor's own block.
            var node = entity.Anchor;
            var (x, y, z) = node.Holder is { } holder ? (holder.X, holder.Y, holder.Z) : (node.X, node.Y, node.Z);
            if (MechMath.VectorLength3D(unchecked(x - centre.X), unchecked(y - centre.Y), unchecked(z - centre.Z))
                > SpawnTableFactory.PlayerRange) continue;                                     // :205-211
            foreach (var fragment in entity.Fragments)
            {
                MechWalker.RotationMatrix(fragment.AngleA, fragment.AngleB, 0, rotation);      // :218
                var position = fragment.Position;
                var placed = Gte.Load(PlacedMatrix(position[0], position[1], position[2], view, rotation));
                for (int i = 0; i < fragment.Type; i++) corners[i] = fragment.Corners[i];
                var screen = ModelRender.Project(placed, new ArraySegment<Vertex>(corners, 0, fragment.Type),
                    Focal, pass.Ofx, Ofy, pass.PlayerCount);                                   // :232
                bool clipped = false;
                foreach (var corner in screen) clipped |= (corner.Clip & 1) != 0;
                if (clipped) continue;                                                         // :233
                // The corner order of gEmitFlatShadedPoly.c:124-126,158-161 is the one Work keeps:
                // v0, v1, v3, v2 for a quad.
                var work = fragment.Type == 4
                    ? new Work(screen[0].Xy, screen[1].Xy, screen[3].Xy, screen[2].Xy, screen[0].Z)
                    : new Work(screen[0].Xy, screen[1].Xy, screen[2].Xy, 0, screen[0].Z);
                _drawQueue.Add(new DrawItem
                {
                    Key = work.Z,
                    Order = drawOrder++,
                    Face = new TexturedFace(fragment.Type, 0, work, fragment.TextureOffset, (fragment.Flags & 2) != 0),
                    Model = model,
                });
                faces++;
            }
        }
        return faces;
    }

    /// <summary>The GP0 <c>0xE1</c> draw-mode word <c>func_80044260</c> emits before a tile of an emitter with <c>flags8D &amp; 0x10</c>.</summary>
    internal const uint AdditiveDrawMode = 0xE10006A0;

    /// <summary>The GP0 <c>0xE1</c> draw-mode word <c>func_80044260</c> emits for <c>flags8D &amp; 0x20</c> (no <c>0x10</c>).</summary>
    internal const uint AverageDrawMode = 0xE1000680;

    /// <summary>
    /// The GPU's semi-transparency mode (bits 5..6 of the texture-page register) as the last
    /// packet of the painter's pass left it. Only a packet that carries the field changes it: a
    /// textured polygon's texture-page word (<see cref="Tri"/>) or an <c>0xE1</c> draw-mode word
    /// (<see cref="DrawPointTile"/>). A <c>0x62</c> TILE carries neither, so a tile without a
    /// draw-mode word (<c>flags8D &amp; 0x08</c> alone) blends with the mode the preceding packet
    /// left active, whatever packet that is. Like the register, the value survives from one
    /// <see cref="Render"/> to the next; it starts at the GPU reset value 0.
    /// </summary>
    private int _gpuAbr;

    /// <summary>
    /// The packet choice of <c>gDrawObjectPointTiles</c> (<c>func_80044260</c>, the <c>lbu 0x8D</c> block
    /// at <c>gDrawObjectPointTiles.c:159-178</c>): <c>flags8D &amp; 0x10</c> gives a <c>0x62</c> tile behind the
    /// draw-mode word <c>0xE10006A0</c>, else <c>&amp; 0x20</c> a <c>0x62</c> tile behind <c>0xE1000680</c>,
    /// else <c>&amp; 0x08</c> a <c>0x62</c> tile with no draw-mode word, else an opaque <c>0x60</c> tile.
    /// <c>Abr</c> is bits 5-6 of the draw-mode word (the GPU's semi-transparency field, the same
    /// field <see cref="Tri"/> reads from a tpage); -1 when there is no draw-mode word, because the
    /// TILE then blends with the mode of the preceding packet (<see cref="_gpuAbr"/>), which only
    /// the draw order decides.
    /// </summary>
    internal static (byte Code, uint DrawMode, bool Semi, int Abr) PointTileStyle(byte flags8D)
    {
        if ((flags8D & 0x10) != 0) return (0x62, AdditiveDrawMode, true, (int)(AdditiveDrawMode >> 5) & 3);
        if ((flags8D & 0x20) != 0) return (0x62, AverageDrawMode, true, (int)(AverageDrawMode >> 5) & 3);
        if ((flags8D & 0x08) != 0) return (0x62, 0, true, -1);
        return (0x60, 0, false, 0);
    }

    /// <summary>
    /// The projection and screen test of one node in <c>func_80044260</c>
    /// (<c>gDrawObjectPointTiles.c:206-227</c>): <c>rtps</c> on the placed vertex with the pass
    /// offset <paramref name="ofx"/> (<c>gRunScreenModule.c:80</c>), then accept only when the low
    /// and high halves of <c>SXY2</c> (<c>mfc2 $14</c>) are below <c>0x140</c> / <c>0xF0</c>
    /// unsigned (<c>sltiu</c> at <c>:218</c> and <c>:221</c>) and the signed <c>SZ3</c>
    /// (<c>mfc2 $19</c>) is at least <c>0x41</c>.
    /// The original reads neither the GTE FLAG word nor a clip byte, so unlike the model batch
    /// (<c>ModelRender.Project</c>, whose clip bit 0 also covers <c>SZ3 &lt; 0x400</c>) a near point
    /// between 0x41 and 0x3FF is drawn.
    /// </summary>
    /// <remarks>
    /// The <c>0x140</c> bound has no <c>gPlayerCount</c> branch (<c>gDrawObjectPointTiles.c:216-222</c>),
    /// so a split pass queues every tile with <c>sx &lt; 0x140</c>; a tile the sub-screen does not own
    /// writes no pixel because the GPU draw area is <c>0xA0</c> wide per pass
    /// (<c>gSubmitRenderFrame.c:251-264</c>), which the port applies in <see cref="DrawPointTile"/>
    /// (<c>Math.Max(pass.ClipX0, ...)</c> / <c>Math.Min(pass.ClipX1 - 1, ...)</c>). <paramref name="width"/>
    /// therefore only selects the GTE clip width the pass projects with (<c>func_8001047C</c>).
    /// </remarks>
    /// <param name="placed">Loaded GTE matrix: the camera rotation, or the camera-composed owner block.</param>
    /// <param name="vx">Node <c>+0x04</c>: the vertex <c>rtps</c> transforms, 0 when the port folded it
    /// into the translation as the flag-less branch does.</param>
    /// <param name="vy">Node <c>+0x06</c>.</param>
    /// <param name="vz">Node <c>+0x08</c>.</param>
    /// <param name="ofx">Pass GTE OFX (16.16): <c>0xA0 &lt;&lt; 16</c> solo, <c>0x50 &lt;&lt; 16</c> split.</param>
    /// <param name="width">Pass projection width: <c>0x140</c> solo, <c>0xA0</c> split. It picks the GTE
    /// clip width of the pass, not the reject bound, which is <c>0x140</c> either way.</param>
    internal static (int X, int Y, int Z)? ProjectPointTile(Gte.Loaded placed, short vx = 0, short vy = 0,
        short vz = 0, int ofx = Ofx, int width = Width)
    {
        int widthMode = width == Width ? 1 : 2;
        var (sxy, sz3, _, _, _) = Gte.Rtps(placed, vx, vy, vz, Focal, ofx, Ofy, widthMode);
        int sx = sxy & 0xFFFF, sy = (int)((uint)sxy >> 16);
        if (sx >= Width || sy >= 0xF0 || sz3 < 0x41) return null;
        return (sx, sy, sz3);
    }

    /// <summary>
    /// Computes the point-tile painter's-order key from projected <c>SZ3</c>, matching the low 16 bits
    /// of the retail packet tag word <c>0x03000000 | ((SZ3 - 0x100) &amp; 0xFFFF)</c>
    /// (<c>gDrawObjectPointTiles.c:224-232</c>).
    /// </summary>
    /// <remarks>
    /// In retail, <c>gDrawObjectPointTiles.c:226-227</c> rejects <c>SZ3 &lt; 0x41</c> and `:228-230`
    /// masks <c>(SZ3 - 0x100) &amp; 0xFFFF</c> into the packet tag; <c>gSubmitRenderFrame.c:146-147,
    /// 198-201, 207-249, 362</c> then compare the 24-bit key <c>tag &amp; 0xFFFFFF</c> as an unsigned
    /// index into the reverse ordering table (higher bucket drawn first). Consequently, tiles in
    /// <c>SZ3 in [0x41, 0xFF]</c> wrap to <c>[0xFF41, 0xFFFF]</c> and sort above e.g. <c>SZ3 = 0x200</c>
    /// (key <c>0x0100</c>), so retail draws the <c>0x80</c> tile before the <c>0x200</c> tile. An unmasked
    /// signed <c>sz - 0x100</c> would be negative and invert that order.
    /// <para>
    /// Difference from retail after this fix: a fully faithful port would bucket every primitive
    /// through the quantized reverse ordering table (<c>gSubmitRenderFrame.c:207-249, 362</c>);
    /// instead, <see cref="Render"/> (<c>LevelScene.cs:3301, 3401-3405</c>) sorts a flat
    /// <c>List&lt;DrawItem&gt;</c> by descending signed <c>Key</c> with submission-order tie-breaking.
    /// Masking here makes tile-vs-tile order match retail inside the <c>[0x41, 0xFF]</c> window without
    /// introducing an ordering table or disturbing other primitive kinds' keys.
    /// </para>
    /// </remarks>
    internal static int PointTileOrderKey(int sz3) => (sz3 - 0x100) & 0xFFFF;

    /// <summary>
    /// Port of <c>gDrawPointTileList</c> (<c>func_800445B0</c>) and <c>gDrawObjectPointTiles</c>
    /// (<c>func_80044260</c>): projects each active particle node of every emitter in
    /// <see cref="_periodicEmitters"/> and queues one <c>TILE</c> per node into <see cref="_drawQueue"/>.
    /// </summary>
    /// <remarks>
    /// Rules taken from the C, in order:
    /// <list type="bullet">
    /// <item>Emitters whose <c>+0x0F</c> flag byte has bit 3 set are skipped (<c>gDrawPointTileList.c</c>).</item>
    /// <item>With <c>flags1A &amp; 0x100</c> the transform block comes from
    /// <c>gGetObjectTransform</c> (<c>func_8003D9C4</c>): the owner's block at <c>+0x04</c> while the
    /// object has an owner node at <c>+0x1C</c> (<see cref="PeriodicParticleEmitter.OwnerBlock"/>),
    /// otherwise the object's own block at <c>+0x34</c> (<see cref="PeriodicParticleEmitter.Matrix"/>).
    /// Its position at words 9..11 is culled against the same view anchor at <c>0x1FFFF</c>
    /// (<c>gDrawObjectPointTiles.c:62-83</c>), the block basis composes with the camera rotation and
    /// the block position with its translation (<c>:84-105</c>, <c>func_8001006C(block, sp+0x10, 3)</c>
    /// rotates the basis rows into the matrix), and each node's <c>(+0x04, +0x06, +0x08)</c> stays the
    /// GTE vertex, so the block rotation turns it about the block origin.</item>
    /// <item>Without <c>flags1A &amp; 0x100</c> the translation is the emitter position <c>+0x28..+0x30</c>
    /// under the camera rotation, and each node's <c>(+0x04, +0x06, +0x08)</c> is the GTE vertex
    /// (world units &gt;&gt; 4, so the port projects <c>position + (node &lt;&lt; 4)</c>).</item>
    /// <item>Culling: <see cref="ProjectPointTile"/> (<c>sx &lt; 0x140</c>, <c>sy &lt; 0xF0</c> and
    /// <c>SZ3 &gt;= 0x41</c> only, whatever the pass); a tile past the sub-screen stays queued and
    /// <see cref="DrawPointTile"/> clips it away with the draw area.</item>
    /// <item>Colour: the three bytes at node <c>+0x15..+0x17</c> (<c>lw 0x14; srl 8</c>); size: width and
    /// height both <c>node+0x18 &gt;&gt; 13</c>; packet choice: <see cref="PointTileStyle"/>; order key
    /// <c>(SZ3 - 0x100) &amp; 0xFFFF</c> (<see cref="PointTileOrderKey"/>, matching the tag's 16-bit
    /// unsigned key at <c>gDrawObjectPointTiles.c:228-230</c>).</item>
    /// </list>
    /// Not modelled: the C reads the owner block through live pointers (<c>gGetObjectTransform</c>);
    /// the port keeps a copy on the emitter, refreshed by the spawning wiring. The spawn-time
    /// resolution of the emitter's own block is not modelled either: <c>gSpawnEmitterParticles.c:130-131</c>
    /// calls <c>func_8003D9F8</c> (<c>gResolveNodeTransform.c:51-101</c>) with <c>&amp;self-&gt;mat34</c>,
    /// which with <c>flags1A &amp; 0x100</c> and a parent rewrites that block to the parent's rotation
    /// and to <c>parentRot * mat34.translation + parent.translation</c> (<c>:57-78</c>); otherwise it
    /// hands the block back unchanged (<c>:100</c>). The port composes the owner block here instead
    /// and keeps the emitter block's words 9..11 at zero (<see cref="PeriodicParticleEmitter.Matrix"/>,
    /// <c>PeriodicParticleEmitter.cs:508</c>), so the resolved translation term reduces to the owner
    /// translation used below; a writer of the emitter block's words 9..11 would break that
    /// equivalence, and none is modelled.
    /// </remarks>
    private int QueuePeriodicParticles(Gte.Mat view, ref int drawOrder)
    {
        LastPointTiles.Clear();
        if (PeriodicParticlesDisabled || _periodicEmitters.Count == 0) return 0;
        // gRunViewScenePasses.c:84,92 passes the active view position; gRunScreenModule.c:80 sets OFX.
        var pass = Pass;
        var origin = pass.Origin;
        var centre = SceneCentre(pass);
        int passWidth = pass.ClipX1 - pass.ClipX0;
        int tiles = 0;
        for (int e = 0; e < _periodicEmitters.Count; e++)
        {
            var emitter = _periodicEmitters[e];
            if ((emitter.Flags0F & 8) != 0) continue; // gDrawPointTileList: node->flags & 8

            // gDrawObjectPointTiles.c:57-83: with flags1A & 0x100 the block comes from
            // gGetObjectTransform and its position at words 9..11 is what the 0x1FFFF view-anchor
            // cull measures; without the flag the object position at +0x28..+0x30 is used.
            Gte.Loaded? blockMatrix = null;
            if ((emitter.Flags1A & 0x100) != 0)
            {
                int[] block = emitter.HasOwner ? emitter.OwnerBlock : emitter.Matrix;
                int bx = block[9], by = block[10], bz = block[11];
                int dist = MechMath.VectorLength3D(
                    unchecked(bx - centre.X), unchecked(by - centre.Y), unchecked(bz - centre.Z));
                if (dist > SpawnTableFactory.PlayerRange) continue;
                // :84-105: the block rotation composes with the camera rotation and the block
                // position replaces the object position, exactly like the flag-less branch's
                // camera-only matrix. The nodes stay the GTE vertices, so this rotation applies to
                // them (func_8001006C(slot, sp+0x10, 3) rotates the three matrix rows the same way).
                blockMatrix = Gte.Load(ScriptRender.Compose(
                    new Gte.Mat(block[..9], unchecked(bx - origin.X), unchecked(by - origin.Y),
                        unchecked(bz - origin.Z)), view));
            }

            var style = PointTileStyle(emitter.Flags8D);
            for (var node = emitter.ActiveHead; node is not null; node = node.Next)
            {
                (int X, int Y, int Z)? tile;
                if (blockMatrix is { } placedByBlock)
                {
                    tile = ProjectPointTile(placedByBlock, node.X4, node.Y6, node.Z8, pass.Ofx, passWidth);
                }
                else
                {
                    int wx = unchecked(emitter.PosX + (node.X4 << 4));
                    int wy = unchecked(emitter.PosY + (node.Y6 << 4));
                    int wz = unchecked(emitter.PosZ + (node.Z8 << 4));
                    int lx = (wx - origin.X) >> 4, ly = (wy - origin.Y) >> 4, lz = (wz - origin.Z) >> 4;
                    tile = ProjectPointTile(PlacedPointMatrix(lx << 4, ly << 4, lz << 4, view),
                        ofx: pass.Ofx, width: passWidth);
                }
                if (tile is not { } projected) continue;
                var (sx, sy, sz) = projected;

                int size = node.SizeTier; // node+0x18 >> 13 for both width and height
                uint colour = (uint)((node.R << 16) | (node.G << 8) | node.B);
                int key = PointTileOrderKey(sz);
                _drawQueue.Add(new DrawItem
                {
                    Key = key,
                    Order = drawOrder++,
                    PointTile = true,
                    BeamColour = colour,
                    TileX = sx,
                    TileY = sy,
                    TileSize = size,
                    TileSemi = style.Semi,
                    TileAbr = style.Abr,
                    TileIndex = LastPointTiles.Count,
                });
                LastPointTiles.Add(new PointTileRecord(e, sx, sy, size, colour, style.Semi, style.Abr, key,
                    sz, emitter.Flags1A, emitter.Flags8D));
                tiles++;
            }
        }
        return tiles;
    }

    /// <summary>
    /// Rasterizes one queued point tile. A semi-transparent tile (<c>0x62</c>) blends with the mode
    /// of its own 0xE1 draw-mode word when it has one (<c>gDrawObjectPointTiles.c:182-193</c> takes
    /// the word's packet before the tile's and <c>gSubmitRenderFrame.c:207-224</c> links the pool so
    /// the lower address draws first), otherwise with the mode the preceding packet left active.
    /// The blend is the GPU's four-mode semi-transparency (<see cref="Tri"/> applies the same one
    /// to a texel).
    /// </summary>
    private void DrawPointTile(DrawItem item)
    {
        int abr = 0;
        if (item.TileSemi)
        {
            // The draw-mode word is drawn before its tile and sets the mode; a tile without one
            // inherits whatever the painter's pass left in the register.
            if (item.TileAbr >= 0) _gpuAbr = item.TileAbr;
            abr = _gpuAbr;
            var record = LastPointTiles[item.TileIndex];
            LastPointTiles[item.TileIndex] = record with { Abr = abr };
        }
        if (PointTileRasterSuppressed || item.TileSize <= 0) return; // a 0x0 TILE covers no pixel
        var pass = Pass;
        // Sub-screen draw offset and draw area (gSubmitRenderFrame.c:251-289); 0 and [0, 0x140) solo.
        int x0 = item.TileX + pass.OffsetX;
        int y0 = item.TileY;
        int size = item.TileSize;
        uint colour = item.BeamColour;
        byte r = (byte)(colour >> 16);
        byte g = (byte)(colour >> 8);
        byte b = (byte)colour;

        if (Sink is not null)
        {
            int x1 = x0 + size;
            int y1 = y0 + size;
            if (!item.TileSemi)
            {
                Sink.FlatTriangle(x0, y0, x1, y0, x0, y1, r, g, b);
                Sink.FlatTriangle(x1, y0, x1, y1, x0, y1, r, g, b);
            }
            else
            {
                Sink.SemiTransparentFlatTriangle(x0, y0, x1, y0, x0, y1, r, g, b, abr);
                Sink.SemiTransparentFlatTriangle(x1, y0, x1, y1, x0, y1, r, g, b, abr);
            }
            return;
        }

        int maxX = Math.Min(pass.ClipX1 - 1, x0 + size - 1);
        int maxY = Math.Min(Height - 1, y0 + size - 1);
        int minX = Math.Max(pass.ClipX0, x0);
        int minY = Math.Max(0, y0);
        if (minX > maxX || minY > maxY) return;

        byte[] rgbBuf = Rgb;
        for (int y = minY; y <= maxY; y++)
        {
            int rowBase = (y * Width + minX) * 3;
            for (int x = minX; x <= maxX; x++, rowBase += 3)
            {
                if (!item.TileSemi)
                {
                    rgbBuf[rowBase] = r;
                    rgbBuf[rowBase + 1] = g;
                    rgbBuf[rowBase + 2] = b;
                    continue;
                }
                int br = rgbBuf[rowBase], bg = rgbBuf[rowBase + 1], bb = rgbBuf[rowBase + 2];
                switch (abr)
                {
                    case 0:
                        rgbBuf[rowBase] = (byte)((br + r) >> 1);
                        rgbBuf[rowBase + 1] = (byte)((bg + g) >> 1);
                        rgbBuf[rowBase + 2] = (byte)((bb + b) >> 1);
                        break;
                    case 1:
                        rgbBuf[rowBase] = (byte)Math.Min(255, br + r);
                        rgbBuf[rowBase + 1] = (byte)Math.Min(255, bg + g);
                        rgbBuf[rowBase + 2] = (byte)Math.Min(255, bb + b);
                        break;
                    case 2:
                        rgbBuf[rowBase] = (byte)Math.Max(0, br - r);
                        rgbBuf[rowBase + 1] = (byte)Math.Max(0, bg - g);
                        rgbBuf[rowBase + 2] = (byte)Math.Max(0, bb - b);
                        break;
                    default:
                        rgbBuf[rowBase] = (byte)Math.Min(255, br + (r >> 2));
                        rgbBuf[rowBase + 1] = (byte)Math.Min(255, bg + (g >> 2));
                        rgbBuf[rowBase + 2] = (byte)Math.Min(255, bb + (b >> 2));
                        break;
                }
            }
        }
    }
}
