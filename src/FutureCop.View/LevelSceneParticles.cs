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

    private void RegisterPeriodicEmitter(PeriodicParticleEmitter emitter)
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
        pool.FrameCounter = unchecked(pool.FrameCounter + 1);

        _weapons?.SyncPeriodicEmitters(dt, advanceStandalone: false, Map);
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
    }

    private void FlushPendingPeriodicEmitters()
    {
        _pendingPeriodicEmitters.Clear();
    }

    /// <summary>
    /// Port of <c>gDrawPointTileList</c> (<c>func_800445B0</c>) and <c>gDrawObjectPointTiles</c>
    /// (<c>func_80044260</c>): projects each active particle node of every visible emitter in
    /// <see cref="_periodicEmitters"/> and queues a <c>size x size</c> point tile into <see cref="_drawQueue"/>.
    /// </summary>
    private int QueuePeriodicParticles(Gte.Mat view, ref int drawOrder)
    {
        if (PeriodicParticlesDisabled || _periodicEmitters.Count == 0) return 0;
        int tiles = 0;
        for (int e = 0; e < _periodicEmitters.Count; e++)
        {
            var emitter = _periodicEmitters[e];
            if ((emitter.Flags0F & 9) != 0) continue; // retired (1) or hidden (8)
            if ((emitter.Flags1A & 0x100) != 0)
            {
                int dist = MechMath.VectorLength3D(
                    unchecked(emitter.PosX - MechWorld.X),
                    unchecked(emitter.PosY - MechWorld.Y),
                    unchecked(emitter.PosZ - MechWorld.Z));
                if (dist > SpawnTableFactory.PlayerRange) continue;
            }

            bool semi = (emitter.Flags8D & 0x38) != 0;
            int abr = (emitter.Flags8D & 0x10) != 0 ? 1 : 0;
            for (var node = emitter.ActiveHead; node is not null; node = node.Next)
            {
                int wx = unchecked(emitter.PosX + (node.X4 << 4));
                int wy = unchecked(emitter.PosY + (node.Y6 << 4));
                int wz = unchecked(emitter.PosZ + (node.Z8 << 4));
                var projected = ProjectWorldVertex(wx, wy, wz, view);
                if (projected is null) continue;

                int sx = Sx((uint)projected.Value.Xy);
                int sy = Sy((uint)projected.Value.Xy);
                int sz = projected.Value.Z;
                if ((uint)sx >= Width || (uint)sy >= Height || sz < 0x41) continue;

                int size = Math.Max(1, node.SizeTier);
                uint colour = (uint)((node.R << 16) | (node.G << 8) | node.B);
                _drawQueue.Add(new DrawItem
                {
                    Key = sz - 0x100,
                    Order = drawOrder++,
                    PointTile = true,
                    BeamColour = colour,
                    TileX = sx,
                    TileY = sy,
                    TileSize = size,
                    TileSemi = semi,
                    TileAbr = abr,
                });
                tiles++;
            }
        }
        return tiles;
    }

    private void DrawPointTile(DrawItem item)
    {
        int x0 = item.TileX;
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
            Sink.FlatTriangle(x0, y0, x1, y0, x0, y1, r, g, b);
            Sink.FlatTriangle(x1, y0, x1, y1, x0, y1, r, g, b);
            return;
        }

        int maxX = Math.Min(Width - 1, x0 + size - 1);
        int maxY = Math.Min(Height - 1, y0 + size - 1);
        int minX = Math.Max(0, x0);
        int minY = Math.Max(0, y0);
        if (minX > maxX || minY > maxY) return;

        byte[] rgbBuf = Rgb;
        for (int y = minY; y <= maxY; y++)
        {
            int rowBase = (y * Width + minX) * 3;
            for (int x = minX; x <= maxX; x++, rowBase += 3)
            {
                if (item.TileSemi)
                {
                    int br = rgbBuf[rowBase], bg = rgbBuf[rowBase + 1], bb = rgbBuf[rowBase + 2];
                    if (item.TileAbr == 1)
                    {
                        rgbBuf[rowBase] = (byte)Math.Min(255, br + r);
                        rgbBuf[rowBase + 1] = (byte)Math.Min(255, bg + g);
                        rgbBuf[rowBase + 2] = (byte)Math.Min(255, bb + b);
                    }
                    else
                    {
                        rgbBuf[rowBase] = (byte)((br + r) >> 1);
                        rgbBuf[rowBase + 1] = (byte)((bg + g) >> 1);
                        rgbBuf[rowBase + 2] = (byte)((bb + b) >> 1);
                    }
                }
                else
                {
                    rgbBuf[rowBase] = r;
                    rgbBuf[rowBase + 1] = g;
                    rgbBuf[rowBase + 2] = b;
                }
            }
        }
    }
}
