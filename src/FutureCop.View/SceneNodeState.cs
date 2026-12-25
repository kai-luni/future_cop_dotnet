using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// One scene prop the last <see cref="LevelScene.Render"/> node pass considered, exposed so a
/// regression test can read what the pass measured without pixels.
/// </summary>
/// <param name="Id">Node id (<c>node +0x54</c>, the record's <c>+0x00</c>).</param>
/// <param name="ModelId">Resolved <c>Cobj</c> id of the node's model.</param>
/// <param name="Drawn">True when the pass queued the node's model into the frame.</param>
/// <param name="Sin">Sine the pass stored in the drawn matrix (entry 6), <c>gDrawCellWindowModels.c:206-222</c>.</param>
/// <param name="Cos">Cosine the pass stored in the drawn matrix (entry 0), <c>gDrawCellWindowModels.c:206-222</c>.</param>
/// <param name="Frame">Animation frame the pass drew, <c>node +0x48</c> (<c>gDrawCellWindowModels.c:154-183</c>).</param>
/// <param name="Band">Sub-cell band word <c>node +0x4E</c> (<c>gSpawnSceneNode.c:358-431</c>).</param>
/// <param name="CellMask">Mask of the window cell the node fell in (<c>gDrawCellWindowModels.c:153</c>).</param>
public readonly record struct SceneNodePass(
    int Id, int ModelId, bool Drawn, int Sin, int Cos, int Frame, ushort Band, uint CellMask);

/// <summary>
/// One type-12 placed prop the last <see cref="LevelScene.Render"/> entity gather considered
/// (<c>gBuildSingleViewObjectGrid.c:136-190</c>), exposed so a regression test can read the
/// admission without pixels.
/// </summary>
/// <param name="Id">Entity id of the prop (<c>obj +0x14</c>, the record's id).</param>
/// <param name="InWindow">True when the disc point nearest the view anchor fell in the 5x5 block.</param>
/// <param name="SubcellHit">True when that point's own sub-cell bit is set in the cell word.</param>
/// <param name="CellMask">The 16-bit cell word of that block cell, 0 outside the block.</param>
/// <param name="Drawn">True when the region pass queued the prop's model into the frame.</param>
public readonly record struct PlacedPropPass(int Id, bool InWindow, bool SubcellHit, ushort CellMask, bool Drawn);

/// <summary>
/// Mutable state of one Cact type-0x60 scene node: the node words the retail drawer reads and writes
/// every frame (<c>gDrawCellWindowModels.c:9-26</c>, <c>node +0x48..+0x57</c>), which script op 62
/// rewrites through <c>gSendSceneNodeCommandById</c> (<c>func_800841C4</c>).
/// </summary>
/// <remarks>
/// <c>MapObjectRegistry</c> keeps the immutable record data (<see cref="SceneProp"/>); the fields here
/// are the ones retail copies out of that record at spawn and then mutates. The node's flag byte is
/// the record's <c>+0x1D</c> with bit <c>0x80</c> added, because <c>gLoadDeferredSceneAsset.c:58-59</c>
/// spawns every deferred asset with <c>z2 = -1</c> and <c>gSpawnSceneNode.c:268-270</c> then sets
/// <c>flags4C |= 0x80</c> (the sweep form). Bit <c>0x10</c> of the same byte hides the node
/// (<c>gDrawCellWindowModels.c:150</c>) and command <c>0x1B</c> toggles it.
/// </remarks>
public sealed class SceneNodeState
{
    internal SceneNodeState(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);
        Prop = prop;
        // gSpawnSceneNode.c:246-248 (flags4C = req byte +0x1D) and :268-270 (the static-node bit).
        Flags = (byte)(prop.Flags | 0x80);
        // gSpawnSceneNode.c:255-265: animation delay +0x4D = 300 / rate, 0xFF when the rate is 1 and 0
        // when it is 0 (static).
        Timer = prop.AnimateRate switch { 0 => (byte)0, 1 => (byte)0xFF, var rate => (byte)(300 / rate) };
    }

    /// <summary>The registry prop this node state belongs to.</summary>
    public SceneProp Prop { get; }

    /// <summary>Node id (<c>node +0x54</c>, the record's <c>+0x00</c>).</summary>
    public int Id => Prop.Id;

    /// <summary>
    /// Node flag byte <c>+0x4C</c>: the record's <c>+0x1D</c> plus the static-node bit <c>0x80</c>.
    /// </summary>
    public byte Flags { get; set; }

    /// <summary>True when <see cref="Flags"/> carries the hide bit <c>0x10</c> (<c>:150</c>).</summary>
    public bool Hidden => (Flags & 0x10) != 0;

    /// <summary>
    /// Animation delay <c>node +0x4D</c>: the frame dwell the drawer divides the clock by
    /// (<c>gDrawCellWindowModels.c:154-183</c>). Command <c>0x1A</c> rewrites it with
    /// <c>0x12C / index</c> (<c>gSendSceneNodeCommandById.c:115</c>).
    /// </summary>
    public byte Timer { get; set; }

    /// <summary>
    /// Scheduled positional-sound deadline <c>node +0x50</c> that
    /// <c>gReclaimStaleSceneNodes.c:83-84</c> compares with <c>gFrameTime</c>; negative means the
    /// node is never due. Command <c>0x19</c> rewrites it (<c>gSendSceneNodeCommandById.c:101-107</c>).
    /// The port has no scheduled-sound reclaimer, so this is state only - no sound is stopped or
    /// started from it.
    /// </summary>
    public int SoundTime { get; set; } = -1;

    /// <summary>
    /// True once command <c>0x19</c> with a zero index ran: retail unlinks the node from its cell
    /// bucket and frees the block there (<c>gSendSceneNodeCommandById.c:93-100</c>), so it is gone from
    /// the pass and from later id lookups. The registry prop stays, because
    /// <c>MapObjectRegistry</c> owns the load-time lists.
    /// </summary>
    public bool Retired { get; set; }

    /// <summary>
    /// Base yaw <c>node +0x50</c> of the sweep form: the record's first angle
    /// <c>(s16) +0x14</c> (<c>gSpawnSceneNode.c:269</c>, <c>unk50.half.low</c>).
    /// </summary>
    public int BaseAngle => Prop.Yaw;

    /// <summary>
    /// Sweep half-width <c>node +0x52</c>: <c>((s32) +0x23 &lt;&lt; 12) / 360</c> as a signed halfword
    /// (<c>gSpawnSceneNode.c:270</c>, <c>unk50.half.high</c>).
    /// </summary>
    public int Amplitude => unchecked((short)((Prop.Record.U8(0x23) << 12) / 360));

    /// <summary>
    /// Overwrites the four yaw entries of <paramref name="basis"/> with the rotation
    /// <c>gDrawCellWindowModels.c:184-223</c> derives from the frame clock, and returns the
    /// sine/cosine pair that was stored.
    /// </summary>
    /// <param name="frameTime">Frame clock <c>gFrameTime</c> (<c>D_8009FAA4</c>).</param>
    /// <param name="basis">
    /// Node matrix, row-major, 1.0 = 0x10000, as <see cref="SceneProp.Basis"/> filled it. Entries 0, 2, 6
    /// and 8 are the yaw; the other five stay untouched, exactly like the original's writes to
    /// <c>+0x04</c>/<c>+0x0C</c>/<c>+0x1C</c>/<c>+0x24</c>.
    /// </param>
    /// <returns>
    /// The stored <c>(sin, cos)</c>: entries 6 and 0 of the matrix, <c>(0, 0x10000)</c> for the
    /// zero-angle branch of <c>:212-218</c>, and the static basis entries when the spin byte is 0
    /// (<c>:185-187</c> leaves the node matrix alone).
    /// </returns>
    /// <remarks>
    /// <para>
    /// <c>d = node +0x56</c> (the record's <c>+0x22</c>) drives the turn: <c>e = ((gFrameTime &amp; 0xFFF) * d)
    /// &amp; 0xFFF</c> for a positive rate and the complement <c>~((gFrameTime &amp; 0xFFF) * -d) &amp; 0xFFF</c>
    /// for a negative one, so the two directions turn opposite ways.
    /// </para>
    /// <para>
    /// With flag <c>0x80</c> (every deferred scene node, <c>gSpawnSceneNode.c:268-270</c>) and a non-zero
    /// half-width the angle becomes the triangle sweep of <c>:191-210</c>: <c>e = (m * (e &lt;&lt; 1)) / 4096</c>
    /// folded at <c>e &gt; m</c> back through <c>m - (e - m)</c>, doubled and offset by the base yaw.
    /// </para>
    /// <para>
    /// The binary is <c>RetailAngles.SinCos</c> (<c>gSinCos</c>, <c>func_8001846C</c>), the same table
    /// <see cref="SceneProp.SoundPosition"/> uses for the emitter position.
    /// </para>
    /// </remarks>
    internal (int Sin, int Cos) StepRotation(int frameTime, int[] basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        int spin = unchecked((sbyte)Prop.Spin);
        if (spin == 0) return (basis[6], basis[0]); // :185-187: no spin byte, the static basis is drawn

        int t = frameTime & 0xFFF;
        int angle = spin >= 0 ? (t * spin) & 0xFFF : (~(t * -spin)) & 0xFFF;
        int amplitude = Amplitude;
        if ((Flags & 0x80) != 0 && amplitude != 0)
        {
            int doubled = angle << 1;
            angle = (amplitude * doubled) / 4096;
            if (amplitude < angle)
            {
                angle -= amplitude;
                if ((amplitude >> 1) < angle) angle = amplitude - angle;
                angle <<= 1;
            }
            else
            {
                if ((amplitude >> 1) < angle) angle = amplitude - angle;
                angle = -(angle << 1);
            }
            angle += BaseAngle;
        }

        if (angle != 0)
        {
            var (sin, cos) = RetailAngles.SinCos(angle);
            basis[0] = cos;
            basis[2] = -sin;
            basis[6] = sin;
            basis[8] = cos;
            return (sin, cos);
        }

        basis[0] = 0x10000;
        basis[2] = 0;
        basis[6] = 0;
        basis[8] = 0x10000;
        return (0, 0x10000);
    }

    /// <summary>Current frame <c>node +0x48</c>: the vertex chunk the pass draws (<c>chunk index = frame + 1</c>).</summary>
    public int CurrentFrame { get; private set; }

    /// <summary>
    /// Advances the animation of <c>gDrawCellWindowModels.c:154-183</c> and returns the frame the node
    /// draws.
    /// </summary>
    /// <param name="frameTime">Frame clock <c>gFrameTime</c> (<c>D_8009FAA4</c>).</param>
    /// <param name="model">The node's model; its frame count is the low half of the flag word (<c>model +0x0C</c>).</param>
    /// <param name="random"><c>func_800196C4</c>, the reload source of the ping-pong countdown; null reads 0.</param>
    /// <returns>The frame index, also stored as <see cref="CurrentFrame"/>.</returns>
    /// <remarks>
    /// <para>
    /// The advance only runs while flag <c>0x08</c> is clear and the delay <c>+0x4D</c> is non-zero. Three
    /// modes follow, selected by the node flags:
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>0x20</c> (<c>:157-170</c>): a random ping-pong. The delay loses the low three
    /// clock bits and, when it underflows or wraps past <c>0xF0</c>, the frame flips between 0 and 1 and
    /// the delay reloads from <c>func_800196C4</c> (<c>&amp; 0x7F</c> turning to 0, <c>&amp; 0xF</c> turning
    /// to 1).</description></item>
    /// <item><description><c>0x04</c> (<c>:171-177</c>): the triangle wave. The signed clock remainder over
    /// <c>2 * delay * (frames - 1)</c> is divided by the delay, and an index past the last frame folds back
    /// through <c>k = frames - 2; s = k - (s - frames)</c>.</description></item>
    /// <item><description>otherwise (<c>:178-181</c>): the plain loop over <c>delay * frames</c>, on the
    /// unsigned clock.</description></item>
    /// </list>
    /// <para>
    /// The frame count is the low 16 bits of the model flag word, which equals the number of <c>4DVL</c>
    /// vertex chunks on every shipped animated scene node (9 on HK models 61/62, 6 on M3A 42, 15 and 10 on
    /// JOKE and SLIM). A zero divisor, which would be the compiler's <c>break 7</c> trap in retail, leaves
    /// the frame unchanged here.
    /// </para>
    /// </remarks>
    internal int StepFrame(int frameTime, Model model, Func<int>? random)
    {
        ArgumentNullException.ThrowIfNull(model);
        if ((Flags & 0x08) != 0 || Timer == 0) return CurrentFrame; // :155-156
        int frames = (int)(model.Flags & 0xFFFFu);
        int s = CurrentFrame;
        if ((Flags & 0x20) != 0)
        {
            int w = unchecked((byte)(Timer - (frameTime & 7)));
            Timer = unchecked((byte)w);
            if ((byte)(w - 1) >= 0xF0)
            {
                if (s == 1)
                {
                    s = 0;
                    w = unchecked((byte)((random?.Invoke() ?? 0) & 0x7F));
                }
                else
                {
                    s = 1;
                    w = unchecked((byte)((random?.Invoke() ?? 0) & 0xF));
                }
                Timer = unchecked((byte)(w + 1));
            }
        }
        else if ((Flags & 0x04) != 0)
        {
            int span = (Timer << 1) * (frames - 1);
            if (span == 0) return CurrentFrame;
            s = frameTime % span / Timer;
            if (s >= frames)
            {
                int k = frames - 2;
                s = k - (s - frames);
            }
        }
        else
        {
            int span = Timer * frames;
            if (span == 0) return CurrentFrame;
            s = (int)((uint)frameTime % (uint)span) / Timer;
        }
        if (s != CurrentFrame) CurrentFrame = s; // :182-183: gSetModelFrame only on a change
        return CurrentFrame;
    }

    /// <summary>
    /// Sub-cell band word <c>node +0x4E</c>: the 4x4 coverage of the node's own footprint inside its map
    /// cell, which <c>gDrawCellWindowModels.c:153</c> intersects with the cell mask. Retail builds it once
    /// at spawn (<c>gSpawnSceneNode.c:358-431</c>) and stores it on the node, so it is cached here too.
    /// </summary>
    internal ushort SubcellBand(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return _band ??= BuildBand(model);
    }

    private ushort? _band;

    /// <summary>
    /// <c>gSpawnSceneNode.c:358-431</c>: the model's first <c>3DBB</c> record supplies the bound centre
    /// (three s16 at <c>model +0x34 + 8</c>) and the box half extents (the next three), each shifted left
    /// by four into world units. The centre is rotated into world space with the node matrix
    /// (<c>gGteLoadRotation</c> + <c>gGteTransformWords</c>, i.e. <see cref="Gte.Load"/> /
    /// <see cref="Gte.Mvmva"/>) and offset by the node origin; the extents are folded into <c>lo</c>/<c>hi</c>
    /// by sign and added to that centre; the four edges then go through <c>gBuildSubcellMask</c>
    /// (<c>func_80083764</c>).
    /// </summary>
    /// <remarks>
    /// The fold of <c>:392-410</c> reads <c>mtx[0]</c>, <c>mtx[3]</c> and <c>mtx[6]</c> for the x edges and
    /// <c>mtx[2]</c>, <c>mtx[5]</c>, <c>mtx[8]</c> for the z edges. <c>mtx[3]</c>, <c>mtx[5]</c> and
    /// <c>mtx[6]</c> are zero in the block the original builds, so the band is axis aligned: the rotated
    /// box is a diagonal, and only the two diagonal words contribute.
    /// </remarks>
    private ushort BuildBand(Model model)
    {
        var basis = new int[9];
        Prop.Basis(basis);
        var bounds = model.FrameBounds is { Count: > 0 } frames ? frames[0] : Array.Empty<short>();
        var rotation = Gte.Load(new Gte.Mat(basis, 0, 0, 0));
        var (offsetX, _, offsetZ, _) = bounds.Length >= 3
            ? Gte.Mvmva(rotation, bounds[0], bounds[1], bounds[2])
            : (0, (short)0, (short)0, 0u);
        int x = Prop.X + (offsetX << 4);
        int z = Prop.Z + (offsetZ << 4);
        int extentX = bounds.Length > 3 ? bounds[3] << 4 : 0;
        int extentZ = bounds.Length > 5 ? bounds[5] << 4 : 0;
        int lo = extentX > 0 ? -extentX : extentX;
        int hi = extentX > 0 ? extentX : -extentX;
        int lo2 = extentZ > 0 ? -extentZ : extentZ;
        int hi2 = extentZ > 0 ? extentZ : -extentZ;
        return SubcellMask(z, x, z + lo2, z + hi2, x + lo, x + hi);
    }

    /// <summary>
    /// <c>gBuildSubcellMask</c> (<c>func_80083764</c>): an edge is quantised with <c>(edge &gt;&gt; 15) &amp; 3</c>
    /// when it falls in the cell of <paramref name="x"/>/<paramref name="y"/> (<c>edge &gt;&gt; 17</c>),
    /// and clamps to subcell 0 (left/top) or 3 (right/bottom) when it does not; bit
    /// <c>0x8000 &gt;&gt; (row * 4 + col)</c> is then set for every covered subcell.
    /// </summary>
    internal static ushort SubcellMask(int x, int y, int left, int right, int top, int bottom)
    {
        left = (left >> 17) != (x >> 17) ? 0 : (left >> 15) & 3;
        right = (right >> 17) != (x >> 17) ? 3 : (right >> 15) & 3;
        top = (top >> 17) != (y >> 17) ? 0 : (top >> 15) & 3;
        bottom = (bottom >> 17) != (y >> 17) ? 3 : (bottom >> 15) & 3;
        int mask = 0;
        for (int i = left + top * 4; i < 16; i++)
        {
            if ((i & 3) >= left && (i & 3) <= right && (i >> 2) >= top && (i >> 2) <= bottom)
                mask |= 0x8000 >> i;
        }
        return (ushort)mask;
    }
}
