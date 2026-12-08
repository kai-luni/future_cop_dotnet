namespace FutureCop.Game;

/// <summary>
/// The six camera-record words <c>gUpdateCameraAnchor</c> (<c>func_80066C9C</c>) reads from the
/// active <c>*gCamera</c> (<c>D_8009F9E4</c>) after <c>gSelectViewRecord</c> picked the view.
/// </summary>
/// <param name="AxisX">Camera <c>+0x70</c>: x of the camera's back-axis (row 2 of the transposed
/// rotation, 16.16), the axis <c>gUpdateChaseCamera</c> zooms the eye along.</param>
/// <param name="AxisY">Camera <c>+0x74</c>: y of that axis; the "rate" word the projection divides by.</param>
/// <param name="AxisZ">Camera <c>+0x78</c>: z of that axis.</param>
/// <param name="EyeX">Camera <c>+0x7C</c>: eye x (<c>gSetCameraPosition</c> publishes the position here).</param>
/// <param name="EyeY">Camera <c>+0x80</c>: eye y.</param>
/// <param name="EyeZ">Camera <c>+0x84</c>: eye z.</param>
public readonly record struct CameraGroundAnchorCamera(
    int AxisX, int AxisY, int AxisZ, int EyeX, int EyeY, int EyeZ);

/// <summary>
/// One <c>D_800A3190[index]</c> pair exactly as <c>func_80066C9C</c> stores it.
/// </summary>
/// <param name="First">Word 0: <c>eye(+0x84) - FMUL(a3, camera+0x78)</c>, the z-derived component.</param>
/// <param name="Second">Word 4: <c>eye(+0x7C) - FMUL(a3, camera+0x70)</c>, the x-derived component.</param>
public readonly record struct CameraGroundAnchorPair(int First, int Second)
{
    /// <summary>Ground z: the first word.</summary>
    public int Z => First;

    /// <summary>Ground x: the second word.</summary>
    public int X => Second;

    /// <summary>
    /// <c>gGetViewGroundAnchor</c> (<c>func_80069580</c>): the pair as an (x, y, z) triple with y
    /// forced to zero (<c>dest+0 &lt;- pair+4</c>, <c>dest+4 &lt;- 0</c>, <c>dest+8 &lt;- pair+0</c>).
    /// </summary>
    public (int X, int Y, int Z) ToTriple() => (Second, 0, First);

    /// <summary>The (x, z) pair the port's anchor consumers take.</summary>
    public (int X, int Z) ToXZ() => (Second, First);

    /// <summary>Cell-window origin along z: <c>(first >> 17) - 2</c> (arithmetic shift), the <c>arg0</c> of <c>gSampleCellWindow</c>.</summary>
    public int CellZ => unchecked((First >> 17) - 2);

    /// <summary>Cell-window origin along x: <c>(second >> 17) - 2</c>, the <c>arg1</c> of <c>gSampleCellWindow</c>.</summary>
    public int CellX => unchecked((Second >> 17) - 2);

    /// <summary><c>D_8009F834[index * 2]</c>: <c>sb</c> of <see cref="CellZ"/>.</summary>
    public byte OriginByteZ => unchecked((byte)CellZ);

    /// <summary><c>D_8009F834[index * 2 + 1]</c>: <c>sb</c> of <see cref="CellX"/>.</summary>
    public byte OriginByteX => unchecked((byte)CellX);
}

/// <summary>
/// Retail ground-anchor projection <c>gUpdateCameraAnchor</c> (<c>func_80066C9C</c>,
/// <c>src/game/gpu-2d-hud/gUpdateCameraAnchor.c:113-180</c>, instruction listing
/// <c>asm/us/main.s:101094-101240</c>): the eye ray along the camera's back-axis intersected with
/// the plane <c>y = v</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>v = ((-unk54 &gt;&gt; 31) &amp; -unk54) + unk54</c> (<c>80066CE8-80066CF8</c>): the entity's
/// <c>+0x54</c> word when it is negative, otherwise zero. The reference prose calls this an absolute
/// value; the instructions do not (<c>unk54 = INT_MIN</c> also wraps to zero).</item>
/// <item><c>dy = eye(+0x80) - v</c>. For <c>dy &gt; 0</c> the unsigned product is negated when the
/// rate <c>+0x74</c> is <c>&lt;= 0</c>; for <c>dy &lt;= 0</c> the magnitude <c>v - eye</c> is used and the
/// product is negated when the rate is <c>&gt; 0</c>.</item>
/// <item>The divisor is <c>|rate| &gt;&gt; 1</c> (arithmetic). A zero divisor (<c>|rate| &lt;= 1</c>) reaches
/// the compiler's <c>break 7</c> guard (<c>80066D44</c> / <c>80066D8C</c>): a CPU exception before any
/// store. The port throws <see cref="DivideByZeroException"/> for that input instead of inventing a value.</item>
/// <item><c>FMULU</c> is the unsigned 64-bit product shifted right by 16 and cut to 32 bits; <c>FMUL</c>
/// is the signed product shifted right by 16 (rounding toward negative infinity) and cut to 32 bits.</item>
/// </list>
/// This type only computes; nothing in the port writes the camera words yet (see
/// <c>docs/todo/181-camera-ground-anchor-projection.md</c>).
/// </remarks>
public static class CameraGroundAnchor
{
    /// <summary>Constant the retail divides by the half rate (<c>lui $v0, 0x8000</c>).</summary>
    private const uint HalfReciprocalNumerator = 0x80000000u;

    /// <summary>
    /// Projects the ground anchor of one view from its camera record and the entity's <c>+0x54</c>
    /// word, with the retail truncation, wrapping and sign handling.
    /// </summary>
    /// <exception cref="DivideByZeroException"><c>|camera.AxisY| &lt;= 1</c>: the retail's <c>break 7</c> guard.</exception>
    public static CameraGroundAnchorPair Project(in CameraGroundAnchorCamera camera, int height54)
    {
        // 80066CE8-80066CF8: negu d,t; sra m,d,31; and m,m,d; addu v,m,t.
        int t = height54;
        int d = unchecked(-t);
        int v = unchecked(((d >> 31) & d) + t);

        int rate = camera.AxisY;
        // Both halves divide 0x80000000 by |rate| >> 1; sign decides which product is negated.
        int magnitude;
        bool negate;
        bool breakAt78C;
        int dy = unchecked(camera.EyeY - v);
        if (dy > 0)
        {
            magnitude = dy;
            negate = rate <= 0;
            breakAt78C = rate > 0;
        }
        else
        {
            magnitude = unchecked(v - camera.EyeY);
            negate = rate > 0;
            breakAt78C = rate <= 0;
        }

        // negu/sra of the taken half: |rate| >> 1, arithmetic; INT_MIN stays INT_MIN here like the register.
        int den = (rate <= 0 ? unchecked(-rate) : rate) >> 1;
        if (den == 0)
        {
            throw new DivideByZeroException(
                $"func_80066C9C break 7 at {(breakAt78C ? "80066D8C" : "80066D44")}: camera +0x74 = {rate} " +
                "leaves a zero divisor (|rate| <= 1)");
        }

        uint reciprocal = HalfReciprocalNumerator / (uint)den;
        int a3 = Fmulu(magnitude, reciprocal);
        if (negate) a3 = unchecked(-a3);

        // 80066DD4-80066E54: first = eye(+0x84) - FMUL(a3, +0x78); second = eye(+0x7C) - FMUL(a3, +0x70).
        int first = unchecked(camera.EyeZ - Fmul(a3, camera.AxisZ));
        int second = unchecked(camera.EyeX - Fmul(a3, camera.AxisX));
        return new CameraGroundAnchorPair(first, second);
    }

    /// <summary>FMUL: middle 32 bits of the signed 64-bit product (<c>mult; mfhi &lt;&lt; 16 | mflo &gt;&gt;&gt; 16</c>).</summary>
    public static int Fmul(int a, int b) => unchecked((int)((long)a * b >> 16));

    /// <summary>FMULU: middle 32 bits of the unsigned 64-bit product (<c>multu</c>).</summary>
    public static int Fmulu(int a, uint b) => unchecked((int)((ulong)(uint)a * b >> 16));
}

/// <summary>
/// The per-view anchor storage of <c>D_800A3190</c> with the <c>gGetViewGroundAnchor</c> reader.
/// Index 0 is the first player's view and index 1 the second player's (<c>func_800271A4</c> calls
/// <c>func_80026E5C</c> with each player's entity). Callers fill it with
/// <see cref="CameraGroundAnchor.Project"/> from the view's own camera record; a view nobody
/// updated reads as (0, 0) like zeroed retail BSS.
/// </summary>
public sealed class CameraGroundAnchorTable
{
    private readonly CameraGroundAnchorPair[] _pairs;

    public CameraGroundAnchorTable(int viewCount)
    {
        if (viewCount < 0) throw new ArgumentOutOfRangeException(nameof(viewCount));
        _pairs = new CameraGroundAnchorPair[viewCount];
    }

    public int Count => _pairs.Length;

    /// <summary>The raw pair of one view (<c>D_800A3190[index]</c>).</summary>
    public CameraGroundAnchorPair this[int index] => _pairs[index];

    /// <summary>
    /// Stores the projected pair for one view, the store half of <c>func_80066C9C</c>; the cell
    /// origin bytes of <c>D_8009F834</c> derive from the stored pair (<see cref="CameraGroundAnchorPair.OriginByteZ"/>).
    /// </summary>
    public CameraGroundAnchorPair Update(int index, in CameraGroundAnchorCamera camera, int height54) =>
        _pairs[index] = CameraGroundAnchor.Project(camera, height54);

    /// <summary><c>gGetViewGroundAnchor</c>: entry <paramref name="index"/> as (x, 0, z).</summary>
    public (int X, int Y, int Z) Read(int index) => _pairs[index].ToTriple();

    /// <summary>Every view's (x, z) anchor in index order, the shape the port's consumers take.</summary>
    public IReadOnlyList<(int X, int Z)> ReadAll()
    {
        var result = new (int X, int Z)[_pairs.Length];
        for (var i = 0; i < _pairs.Length; i++) result[i] = _pairs[i].ToXZ();
        return result;
    }
}
