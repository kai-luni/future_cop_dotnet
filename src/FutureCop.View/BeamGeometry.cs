using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// The parameter set of one gCreateRibbonBeam call (func_8007377C): two position nodes plus the
/// strip tessellation words. Read from a kind-0x58 spawn record exactly where gBeamPartUpdate
/// reads them as <c>s1</c> (struct Unk6B23C_S1, gBeamPartUpdate.c:252-257, :392-397), or the
/// fixed constants the original uses when no record is installed (gBeamPartUpdate.c:398-401).
/// </summary>
/// <param name="Segments">a2: strip segment count (s1-&gt;unk36, record +0x36).</param>
/// <param name="Strips">count: number of strips/entries (s1-&gt;unk38, record +0x38).</param>
/// <param name="R">r base colour (s1-&gt;unk3B, record +0x3B).</param>
/// <param name="G">g base colour (s1-&gt;unk3C, record +0x3C).</param>
/// <param name="B">b base colour (s1-&gt;unk3D, record +0x3D).</param>
/// <param name="Divisor">Gradient divisor (s1-&gt;unk3E, record +0x3E); below 0x10 the gradient steps are 0.</param>
/// <param name="Arg9">arg9 (s1-&gt;unk40, record +0x40).</param>
/// <param name="Arg10">arg10 (s1-&gt;unk42, record +0x42); also enables the s16 vertex buffers when non-zero.</param>
/// <param name="Arg11">arg11 (s1-&gt;unk44, record +0x44).</param>
/// <param name="StartWidth">half-width word of the muzzle position node (s1-&gt;unk48, record +0x48; gAllocPositionNode arg2).</param>
/// <param name="EndWidth">half-width word of the far position node: (s1-&gt;unk4A &amp; 8) ? 0 : s1-&gt;unk48 (gBeamPartUpdate.c:393).</param>
/// <param name="EffectColumn">s1-&gt;unk15, the muzzle effect column (record +0x15, the child column).</param>
/// <param name="AimPart">s1-&gt;unk1E, the locked-beam aim selector (record +0x1E): below 4 the far
/// end is that part vertex of the lock's instance, otherwise the scatter radius below applies
/// (gBeamPartUpdate.c:272-281).</param>
/// <param name="RadiusWord">s1-&gt;unk34, the locked-beam scatter radius word (record +0x34): the
/// radius is the word &lt;&lt; 4, or the lock's own instance radius &gt;&gt; 1 when the word is negative
/// (gBeamPartUpdate.c:277-281).</param>
public sealed record RibbonParams(
    int Segments, int Strips, byte R, byte G, byte B, short Divisor,
    int Arg9, short Arg10, int Arg11, int StartWidth, int EndWidth, byte EffectColumn,
    byte AimPart = 0xFF, short RadiusWord = 0)
{
    /// <summary>
    /// gBeamPartUpdate.c:398-401: without an s1 record the ribbon is built from the fixed set
    /// 0x20 segments, 1 strip, colour 0x7F/0x7F/0xFF, divisor 0x2AA, 0x4000, -0x3000, with node
    /// widths 0x18 at the muzzle and 0 at the far end.
    /// </summary>
    public static RibbonParams Default { get; } = new(
        Segments: 0x20, Strips: 1, R: 0x7F, G: 0x7F, B: 0xFF, Divisor: 0x2AA,
        Arg9: 0x4000, Arg10: -0x3000, Arg11: 0, StartWidth: 0x18, EndWidth: 0, EffectColumn: 0);

    /// <summary>
    /// Parses a kind-0x58 spawn record (D_800A7040[1][column]) in the Unk6B23C_S1 layout the beam
    /// update reads: unk15 at +0x15, unk1E at +0x1E, unk34 at +0x34, unk36/unk38 at +0x36/+0x38,
    /// unk3B..unk3D at +0x3B..+0x3D, unk3E/unk40/unk42/unk44 at +0x3E/+0x40/+0x42/+0x44,
    /// unk48/unk4A at +0x48/+0x4A.
    /// </summary>
    public static RibbonParams? FromSpawnRecord(SpawnTableRecord? record)
    {
        if (record is null || record.Kind != 0x58 || record.Payload.Length < 0x4C) return null;
        var p = record.Payload;
        short S16(int o) => BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(o));
        int startWidth = S16(0x48);
        return new RibbonParams(
            Segments: S16(0x36), Strips: S16(0x38),
            R: p[0x3B], G: p[0x3C], B: p[0x3D], Divisor: S16(0x3E),
            Arg9: S16(0x40), Arg10: S16(0x42), Arg11: S16(0x44),
            StartWidth: startWidth,
            EndWidth: (BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x4A)) & 8) != 0 ? 0 : startWidth,
            EffectColumn: p[0x15], AimPart: p[0x1E], RadiusWord: S16(0x34));
    }

    /// <summary>
    /// gSpawnChainBeamArcs with params (func_8006A524): the arc ribbon reuses the s1 words but
    /// halves the segment count, <c>(s16)params-&gt;unk36 &gt;&gt; 1</c>.
    /// </summary>
    public RibbonParams ChainArc() => this with { Segments = Segments >> 1 };

    /// <summary>
    /// gSpawnChainBeamArcs without params (func_8006A524, the L_else branch): 6 segments, 1 strip,
    /// colour 0x7F/0x7F/0xFF, divisor 0x4B0, 0x7FFF, -0x1800, both node widths 0x30.
    /// </summary>
    public static RibbonParams DefaultArc { get; } = new(
        Segments: 6, Strips: 1, R: 0x7F, G: 0x7F, B: 0xFF, Divisor: 0x4B0,
        Arg9: 0x7FFF, Arg10: -0x1800, Arg11: 0, StartWidth: 0x30, EndWidth: 0x30, EffectColumn: 0);

    /// <summary>
    /// gCreateRibbonBeam's gradient step of one channel in 12.12 fixed point:
    /// <c>(channel &lt;&lt; 12) / divisor</c>, or 0 when the divisor is below 0x10
    /// (gCreateRibbonBeam.c, the divisor &lt; 0x10 branch).
    /// </summary>
    public int GradientStep(byte channel) => Divisor < 0x10 ? 0 : (channel << 12) / Divisor;

    /// <summary>
    /// The channel value of segment <paramref name="index"/> along the strip: the base colour in
    /// 12.12 fixed point plus one gradient step per segment, shifted back down.
    /// </summary>
    public byte ChannelAt(byte channel, int index)
    {
        int step = GradientStep(channel);
        return (byte)Math.Clamp(((channel << 12) + step * index) >> 12, 0, 0xFF);
    }
}

/// <summary>One piece of beam geometry between two world positions, fed into the scene draw queue.</summary>
/// <param name="Start">Muzzle end (v58) or the arc's source object position.</param>
/// <param name="End">Far end (v38) or the arc's candidate object position.</param>
public abstract record BeamPrimitive((int X, int Y, int Z) Start, (int X, int Y, int Z) End);

/// <summary>
/// A gCreateRibbonBeam strip (func_8007377C → func_80070E48): the tessellated ring positions from
/// the muzzle node (Start) to the far node (End); the draw queue builds one quad per ring pair.
/// </summary>
public sealed record RibbonBeam(RibbonParams Params, IReadOnlyList<(int X, int Y, int Z)> Rings)
    : BeamPrimitive(Rings[0], Rings[Rings.Count - 1])
{
    /// <summary>
    /// The entry colour bytes (+0x0C/+0x0D/+0x0E) of the node's strip. gBuildRibbonBeamStrip.c:184-186
    /// copies the node colour into them at build time, gStepBeamEntryTimers.c:69-92 drains them by the
    /// node's gradient steps on every list pass, and gDrawBeamNode.c:300-360 draws them - so the fade
    /// lives here while <see cref="Params"/> keeps the creation-time node colour.
    /// </summary>
    internal (byte R, byte G, byte B) EntryColour { get; set; } = (Params.R, Params.G, Params.B);

    /// <summary>
    /// The s16 side buffer of the strip (entry +0x04, gBuildRibbonBeamStrip.c:377-384), present only
    /// when node +0x14 (arg10) is non-zero; gStepBeamNode.c:132-136 integrates the interior vertices
    /// from it each list pass.
    /// </summary>
    internal (short X, short Y, short Z)[]? Velocities { get; set; }

    /// <summary>
    /// The 0x800 active flag gTickBeamNodeList.c:66-73 sets on a node's first list pass so
    /// subsequent passes step it with gStepBeamNode (gTickBeamNodeList.c:64-66).
    /// </summary>
    internal bool Activated { get; set; }

    /// <summary>
    /// The 0x1000 retire flag gStepBeamNode.c:139-142 raises once no entry timer still runs;
    /// gTickBeamNodeList.c:58-63 unlinks the node on the next pass.
    /// </summary>
    internal bool Retiring { get; set; }

    /// <summary>
    /// The params the draw queue colours from: the creation record with the drained entry colour as
    /// its base. At creation the entry colour equals the node colour, so this is <see cref="Params"/>
    /// itself until the first list pass drains it.
    /// </summary>
    internal RibbonParams DrawParams => Params with { R = EntryColour.R, G = EntryColour.G, B = EntryColour.B };
}

/// <summary>
/// A gSpawnTracerBeam band (func_8006F0E8 → func_8006EEF8): one camera-facing band from Start to
/// End with the core colour at +0x40 and the width word at +0x44.
/// </summary>
/// <param name="Scale">arg0: 0x300 for the second half, 0x200 for the first (gBeamPartUpdate.c:411/:414).</param>
/// <param name="Width">arg1 stored at node +0x44: always 0x30 from the beam path.</param>
/// <param name="FlagsWord">arg2 stored for the duration: 0x60000 | (rand &amp; 0x1F000) or 0x30000 + (rand &amp; 0x1F000).</param>
/// <param name="CoreColourWord">arg3 stored at node +0x40: D_8009F380 (red) or D_8009F384 (green), the
/// packet colour shifted left by 8 (gDrawTracerBand.c:93 reads it as field40 &gt;&gt; 8, 0x00BBGGRR).</param>
public sealed record TracerBeam(int Scale, short Width, int FlagsWord, uint CoreColourWord,
    (int X, int Y, int Z) Start, (int X, int Y, int Z) End)
    : BeamPrimitive(Start, End)
{
    /// <summary>The core colour as 0xRRGGBB for the flat-quad rasterizer.</summary>
    public uint CoreRgb => BeamGeometry.CoreRgb(CoreColourWord);
}

/// <summary>
/// One gSpawnChainBeamArcs arc (func_8006A524): a tessellated ribbon from the hit object's
/// position (Start) to a candidate's (End).
/// </summary>
public sealed record ChainArcBeam(RibbonParams Params, IReadOnlyList<(int X, int Y, int Z)> Rings)
    : BeamPrimitive(Rings[0], Rings[Rings.Count - 1])
{
    /// <summary>
    /// The entry colour bytes (+0x0C/+0x0D/+0x0E) of the arc's strip, initialised from the node
    /// colour by gBuildRibbonBeamStrip.c:184-186 and drained per list pass by
    /// gStepBeamEntryTimers.c:69-92; gDrawBeamNode.c:300-360 draws them.
    /// </summary>
    internal (byte R, byte G, byte B) EntryColour { get; set; } = (Params.R, Params.G, Params.B);

    /// <summary>
    /// The s16 side buffer of the arc's strip (gBuildRibbonBeamStrip.c:377-384), present only when
    /// node +0x14 (arg10) is non-zero; gStepBeamNode.c:132-136 integrates the interior vertices.
    /// </summary>
    internal (short X, short Y, short Z)[]? Velocities { get; set; }

    /// <summary>
    /// The 0x800 active flag gTickBeamNodeList.c:66-73 sets on a node's first list pass so
    /// subsequent passes step it with gStepBeamNode (gTickBeamNodeList.c:64-66).
    /// </summary>
    internal bool Activated { get; set; }

    /// <summary>
    /// The 0x1000 retire flag gStepBeamNode.c:139-142 raises once no entry timer still runs;
    /// gTickBeamNodeList.c:58-63 unlinks the node on the next pass.
    /// </summary>
    internal bool Retiring { get; set; }

    /// <summary>
    /// The params the draw queue colours from: the creation record with the drained entry colour as
    /// its base (equal to <see cref="Params"/> until the first list pass drains it).
    /// </summary>
    internal RibbonParams DrawParams => Params with { R = EntryColour.R, G = EntryColour.G, B = EntryColour.B };
}

/// <summary>
/// The per-type beam geometry of gBeamPartUpdate's dispatch (func_8006B23C, gBeamPartUpdate.c:389-422)
/// with the constants of the builders it calls: gCreateRibbonBeam (func_8007377C), gSpawnTracerBeam
/// (func_8006F0E8), gSpawnChainBeamArcs (func_8006A524) and gAllocPositionNode (func_80073500).
/// </summary>
public static class BeamGeometry
{
    /// <summary>D_8009F380 gTracerRedCoreColour, read from SLUS_007.39 at 0x8009F380 (file 0x8FB80):
    /// 0x0808FF00, i.e. packet colour 0x0808FF = red shifted left by 8.</summary>
    public const uint TracerRedCoreColourWord = 0x0808FF00;
    /// <summary>D_8009F384 gTracerGreenCoreColour, read from SLUS_007.39 at 0x8009F384 (file 0x8FB84):
    /// 0x0CFF0C00, i.e. packet colour 0x0CFF0C = green shifted left by 8.</summary>
    public const uint TracerGreenCoreColourWord = 0x0CFF0C00;

    /// <summary>gBeamPartUpdate.c:411/:414 arg1, stored at tracer node +0x44.</summary>
    public const short TracerWidth = 0x30;

    /// <summary>local.unk49 of the muzzle effect spawn, gBeamPartUpdate.c:435.</summary>
    public const int MuzzleEffectParam = 0x60;
    /// <summary>local.unk49 of the impact effect spawn, gBeamPartUpdate.c:426.</summary>
    public const int ImpactEffectParam = 5;
    /// <summary>local.unk00 of the impact effect spawn, gBeamPartUpdate.c:427.</summary>
    public const int ImpactEffectFlag = 0x800;
    /// <summary>node-&gt;unk18 lifetime of the near-player effect node, gAttachNearPlayerEffect.c step 5 (0x32).</summary>
    public const int NearPlayerLifetime = 0x32;
    /// <summary>The proximity gate of gAttachNearPlayerEffect: gVectorLength3D(diff) &lt;= 0x1FFFF against a player anchor.</summary>
    public const int NearPlayerGate = 0x1FFFF;
    /// <summary>The per-axis delta limit of a chain-arc candidate, gSpawnChainBeamArcs (ABS(delta) &gt; 0x7FFF rejects).</summary>
    public const int ArcDeltaLimit = 0x7FFF;
    /// <summary>The attempt budget of gSpawnChainBeamArcs: at most two accepted candidates.</summary>
    public const int ArcAttempts = 2;

    /// <summary>
    /// Converts a tracer node +0x40 colour word to 0xRRGGBB: gDrawTracerBand.c:93 uses
    /// <c>field40 &gt;&gt; 8</c> as the packet colour (PS1 0x00BBGGRR), so the stored word is the
    /// colour shifted left by 8.
    /// </summary>
    public static uint CoreRgb(uint word)
    {
        uint c = word >> 8;
        return ((c & 0xFF) << 16) | (c & 0xFF00) | (c >> 16);
    }

    /// <summary>
    /// gBeamPartUpdate.c:266-268: the muzzle effect column is s1-&gt;unk15 when a kind-0x58 record
    /// resolved for a 0x0B beam, else the definition's own +0x1B byte (the secondary column).
    /// </summary>
    public static byte MuzzleEffectColumn(ShotDefinition definition, RibbonParams? s1) =>
        s1 is not null ? s1.EffectColumn : (byte)definition.SecondaryColumn;

    /// <summary>
    /// gBeamPartUpdate.c:389-402, the 0x0B branch: two position nodes (muzzle v58, far end v38)
    /// and one ribbon with the s1 parameters, or the fixed default set without s1. The strip of
    /// <see cref="Beam.Rings"/> was tessellated (func_80070E48 → <see cref="TessellateStrip"/>) by the
    /// shot's own gBeamPartUpdate call from the level's primary Prng; retail then draws that stored
    /// strip every frame (<c>gDrawRibbonList</c>), so nothing here draws.
    /// </summary>
    public static RibbonBeam Ribbon(Beam beam, RibbonParams? s1)
    {
        ArgumentNullException.ThrowIfNull(beam);
        var p = s1 ?? RibbonParams.Default;
        var rings = beam.Rings
            ?? throw new InvalidOperationException("a 0x0B beam carries the strip of its firing call");
        return new RibbonBeam(p, rings) { Velocities = beam.RingVelocities };
    }

    /// <summary>
    /// func_80070E48 gBuildRibbonBeamStrip (gBuildRibbonBeamStrip.c), the tessellation of one strip
    /// between the two 0x0B position nodes. Both end points resolve through func_80070730's
    /// copy_target branch (base 0, range 0, flags 0, so no Prng is drawn for them): verts[0] and
    /// verts[count] are the node positions themselves. The interior rings walk the segment in
    /// arr[1] steps while three primary-Prng draws per ring (mod 5, mod 5, mod 3) pick a
    /// cross-section offset from q, one from w and an arr row; the never-reset accumulators acc1
    /// and acc2 apply the rem-tapered wobble <c>(((acc1 + acc2) &gt;&gt; 4) * rem) &gt;&gt; 8</c>.
    /// <paramref name="width"/> is node +0x16 (s1-&gt;unk40): s0 = (width &lt;&lt; 16) &gt;&gt; 23 scales
    /// the cross-section frame. <paramref name="side"/> is node +0x14 (s1-&gt;unk42): when it is
    /// non-zero the C unit also fills the entry's s16 side buffer
    /// (<c>shorts[i] = ((wobble &gt;&gt; 4) * side) &gt;&gt; 12</c>, gBuildRibbonBeamStrip.c:377-384), which
    /// gStepBeamNode.c:132-136 integrates into the interior vertices on every later list pass; the
    /// overload with the <c>out</c> parameter returns that buffer.</summary>
    public static (int X, int Y, int Z)[] TessellateStrip(int count, int width, short side,
        (int X, int Y, int Z) start, (int X, int Y, int Z) end, Func<uint> draw)
        => TessellateStrip(count, width, side, start, end, draw, out _);

    /// <summary>
    /// <see cref="TessellateStrip(int,int,short,(int X, int Y, int Z),(int X, int Y, int Z),Func{uint})"/>
    /// plus the s16 side buffer of gBuildRibbonBeamStrip.c:377-384 in <paramref name="velocities"/>:
    /// <c>null</c> when <paramref name="side"/> is zero (the C unit allocates the buffer only then,
    /// gCreateRibbonBeam.c:158-163), otherwise one s16 triple per vertex with the interior entries
    /// filled from the same wobble the vertex took (the end entries are never written or read).
    /// </summary>
    internal static (int X, int Y, int Z)[] TessellateStrip(int count, int width, short side,
        (int X, int Y, int Z) start, (int X, int Y, int Z) end, Func<uint> draw,
        out (short X, short Y, short Z)[]? velocities)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        var verts = new (int X, int Y, int Z)[count + 1];
        velocities = side != 0 ? new (short X, short Y, short Z)[count + 1] : null;
        verts[0] = start;
        verts[count] = end;
        unchecked
        {
            // s0 = (node->field16 << 16) >> 23: the width word divided by 128.
            int s0 = ((int)(ushort)width << 16) >> 23;

            // L.v = verts[count] - verts[0], normalised in place by func_8001A314.
            var v = new[] { end.X - start.X, end.Y - start.Y, end.Z - start.Z };
            int len = MechMath.NormalizeGetLength(v);
            int scale = (len >> 4) / count;

            // arr[0] = ((v >> 4) * scale) >> 9 per component, then the pointer walk
            // arr[j] = arr[0] + arr[j-1]: arr[1] = 2 * arr[0], arr[2] = 3 * arr[0].
            var arr = new (int X, int Y, int Z)[3];
            arr[0] = ((v[0] >> 4) * scale >> 9, (v[1] >> 4) * scale >> 9, (v[2] >> 4) * scale >> 9);
            arr[1] = (arr[0].X + arr[0].X, arr[0].Y + arr[0].Y, arr[0].Z + arr[0].Z);
            arr[2] = (arr[0].X + arr[1].X, arr[0].Y + arr[1].Y, arr[0].Z + arr[1].Z);

            // q[1] holds the absolute components of v; q[0] is v crossed with the world axis whose
            // absolute component is smallest (0xCCCB tested on x, then y, then z - a normalised
            // v always has one).
            int ax = v[0] < 0 ? -v[0] : v[0], ay = v[1] < 0 ? -v[1] : v[1], az = v[2] < 0 ? -v[2] : v[2];
            int q0x, q0y, q0z;
            if (ax <= 0xCCCB) { q0x = 0; q0y = -v[2]; q0z = v[1]; }
            else if (ay <= 0xCCCB) { q0x = v[2]; q0y = 0; q0z = -v[0]; }
            else { q0x = -v[1]; q0y = v[0]; q0z = 0; }

            // w[0] = v x q[0] with the >> 4 and >> 12 scaling written out per term.
            int w0x = ((v[2] * (q0y >> 4)) >> 12) - ((v[1] * (q0z >> 4)) >> 12);
            int w0y = ((v[0] * (q0z >> 4)) >> 12) - ((v[2] * (q0x >> 4)) >> 12);
            int w0z = ((v[1] * (q0x >> 4)) >> 12) - ((v[0] * (q0y >> 4)) >> 12);

            // Negate, scale by s0 and expand each axis into five evenly spaced cross-section
            // offsets: q[j] = off + q[j-1] with off = -(q[0] >> 1), same for w.
            var q = new (int X, int Y, int Z)[5];
            var w = new (int X, int Y, int Z)[5];
            q[0] = (-((q0x * s0) >> 12), -((q0y * s0) >> 12), -((q0z * s0) >> 12));
            w[0] = (-((w0x * s0) >> 12), -((w0y * s0) >> 12), -((w0z * s0) >> 12));
            var qOff = (X: -(q[0].X >> 1), Y: -(q[0].Y >> 1), Z: -(q[0].Z >> 1));
            var wOff = (X: -(w[0].X >> 1), Y: -(w[0].Y >> 1), Z: -(w[0].Z >> 1));
            for (int j = 1; j < 5; j++)
            {
                q[j] = (qOff.X + q[j - 1].X, qOff.Y + q[j - 1].Y, qOff.Z + q[j - 1].Z);
                w[j] = (wOff.X + w[j - 1].X, wOff.Y + w[j - 1].Y, wOff.Z + w[j - 1].Z);
            }

            var pos = start;
            int acc1x = 0, acc1y = 0, acc1z = 0, acc2x = 0, acc2y = 0, acc2z = 0;
            int rem = 0x1000;
            int step = 0x1000 / count;
            for (int i = 1; i < count; i++)
            {
                // The pointer walk reads q[i0], w[i1] and arr[i2] (12-byte stride over the local
                // frame v, arr[3], q[5], w[5]).
                int i0 = (int)(draw() % 5);
                int i1 = (int)(draw() % 5);
                int i2 = (int)(draw() % 3);
                acc1x += q[i0].X; acc1y += q[i0].Y; acc1z += q[i0].Z;
                acc2x += w[i1].X; acc2y += w[i1].Y; acc2z += w[i1].Z;
                int tx = (((acc1x + acc2x) >> 4) * rem) >> 8;
                int ty = (((acc1y + acc2y) >> 4) * rem) >> 8;
                int tz = (((acc1z + acc2z) >> 4) * rem) >> 8;
                verts[i] = (pos.X + arr[i2].X + tx, pos.Y + arr[i2].Y + ty, pos.Z + arr[i2].Z + tz);
                // gBuildRibbonBeamStrip.c:377-384: the s16 side buffer takes the same wobble,
                // scaled by node +0x14 and shifted down by 12, stored as s16.
                if (velocities is not null)
                    velocities[i] = ((short)(((tx >> 4) * side) >> 12),
                        (short)(((ty >> 4) * side) >> 12), (short)(((tz >> 4) * side) >> 12));
                pos = (pos.X + arr[1].X, pos.Y + arr[1].Y, pos.Z + arr[1].Z);
                rem -= step;
            }
        }
        return verts;
    }

    /// <summary>
    /// gBeamPartUpdate.c:409-416, the 0x0C branch: gSpawnTracerBeam with the scale 0x300/0x200 by
    /// half, width 0x30, the randomised flags word and the red/green core colour.
    /// </summary>
    public static TracerBeam Tracer(Beam beam, uint random)
    {
        ArgumentNullException.ThrowIfNull(beam);
        // flag is the second-half selector (unk8A &gt; 0 → the item + 0x24 half, gBeamPartUpdate.c:240-247).
        bool secondHalf = beam.Definition.Half == 1;
        int scale = secondHalf ? 0x300 : 0x200;
        int flagsWord = secondHalf
            ? 0x60000 | (int)(random & 0x1F000)
            : 0x30000 + (int)(random & 0x1F000);
        uint core = secondHalf ? TracerRedCoreColourWord : TracerGreenCoreColourWord;
        return new TracerBeam(scale, TracerWidth, flagsWord, core,
            (beam.X, beam.Y, beam.Z), (beam.End.X, beam.End.Y, beam.End.Z));
    }

    /// <summary>
    /// The ribbon of one dome lobe arc, gSpawnLobeArc.c:92:
    /// <c>gCreateRibbonBeam(node, gAllocPositionNode(&amp;v, 0, 16, 0), 8, 1, 0x30, 0x30, 0x40, 0x200,
    /// 0x3000, 0, 0, 0, 0, 1)</c> - eight segments, one strip, colour 0x30/0x30/0x40, gradient divisor
    /// 0x200, strip width 0x3000, no s16 side buffer, no damage word and node flag bit 0. Both end
    /// nodes carry 16 at +0x1C, the half width gDrawBeamNode interpolates per ring from
    /// <c>a-&gt;f1C</c>/<c>b-&gt;f1C</c>, and the strip is tessellated once at creation from the same
    /// primary stream (gCreateRibbonBeam.c:132-135 -> gBuildRibbonBeamStrip.c).
    /// </summary>
    public static RibbonBeam LobeArc((int X, int Y, int Z) start, (int X, int Y, int Z) end, Func<uint> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        var p = LobeArcParams;
        return new RibbonBeam(p, TessellateStrip(p.Segments, p.Arg9, p.Arg10, start, end, draw));
    }

    /// <summary>The fixed parameter set of the lobe arc gCreateRibbonBeam call in gSpawnLobeArc.c:92.</summary>
    public static RibbonParams LobeArcParams { get; } = new(
        Segments: 8, Strips: 1, R: 0x30, G: 0x30, B: 0x40, Divisor: 0x200,
        Arg9: 0x3000, Arg10: 0, Arg11: 0, StartWidth: 0x10, EndWidth: 0x10, EffectColumn: 0);

    /// <summary>
    /// The ribbon the armed-lobe sprite of gUpdateDomeFieldEffect.c:372-374 creates:
    /// <c>gCreateRibbonBeam(gAllocPositionNode(delta, 0, 0x18, 0),
    /// gAllocAttachedEffectNode(cand, 0, -1, 0, 0x18, 0), 0x20, 1, 0x7F, 0x7F, 0xFF, 0x2AA, 0x4000,
    /// -0x3000, 0, 0, 0, 1)</c> - 0x20 segments, one strip, colour 0x7F/0x7F/0xFF, divisor 0x2AA,
    /// strip width 0x4000 with the -0x3000 gradient step and node flag bit 0. Both ends carry 0x18 at
    /// +0x1C: 0x18 is arg2 of gAllocPositionNode (the lobe point, its half width) and arg4 of
    /// gAllocAttachedEffectNode (the candidate's +0x5C centre, kind 0xFF and range 0).
    /// </summary>
    public static RibbonBeam ArmedLobeBeam((int X, int Y, int Z) start, (int X, int Y, int Z) end,
        Func<uint> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        var p = ArmedLobeParams;
        var rings = TessellateStrip(p.Segments, p.Arg9, p.Arg10, start, end, draw, out var velocities);
        return new RibbonBeam(p, rings) { Velocities = velocities };
    }

    /// <summary>The fixed parameter set of the armed-lobe gCreateRibbonBeam call (gUpdateDomeFieldEffect.c:372-374).</summary>
    public static RibbonParams ArmedLobeParams { get; } = new(
        Segments: 0x20, Strips: 1, R: 0x7F, G: 0x7F, B: 0xFF, Divisor: 0x2AA,
        Arg9: 0x4000, Arg10: -0x3000, Arg11: 0, StartWidth: 0x18, EndWidth: 0x18, EffectColumn: 0);

    /// <summary>
    /// gSpawnChainBeamArcs (func_8006A524) with params: one arc ribbon per candidate, from the hit
    /// object's position to the candidate's, with the segment count halved. Without params the
    /// fixed set is 6 segments, 1 strip, 0x7F/0x7F/0xFF, divisor 0x4B0, 0x7FFF, -0x1800 and both
    /// widths 0x30. Called once by the shot's own gBeamPartUpdate call
    /// (gBeamPartUpdate.c:403-404); the caller stores the result on <see cref="Beam.ChainArcs"/>.
    /// </summary>
    /// <param name="arcCreated">Called with the index of each arc right after its ribbon is built,
    /// which is where gSpawnChainBeamArcs.c:200-205 sends the candidate's message 0x0E - before the
    /// next candidate's gCreateRibbonBeam, so a handler that draws or retires a candidate interleaves
    /// with the remaining arcs exactly as in the original.</param>
    public static List<ChainArcBeam> Arcs(RibbonParams? s1, (int X, int Y, int Z) from,
        IReadOnlyList<(int X, int Y, int Z)> targets, Func<uint> draw, Action<int>? arcCreated = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(draw);
        var p = s1 is null ? RibbonParams.DefaultArc : s1.ChainArc();
        // The level's primary Prng, advanced per arc: gSpawnChainBeamArcs runs after the strip of
        // the same gBeamPartUpdate call and each gCreateRibbonBeam it makes draws again.
        var arcs = new List<ChainArcBeam>(targets.Count);
        foreach (var t in targets)
        {
            var rings = TessellateStrip(p.Segments, p.Arg9, p.Arg10, from, t, draw, out var velocities);
            arcs.Add(new ChainArcBeam(p, rings) { Velocities = velocities });
            arcCreated?.Invoke(arcs.Count - 1);
        }
        return arcs;
    }

    /// <summary>
    /// func_800193F8 gBuildBasisFromAxis (gBuildBasisFromAxis.c:53-59): orthonormal 3x3 basis whose
    /// third row is <paramref name="axis"/>, first row is <c>normalize(axis.z, 0, -axis.x)</c>, and
    /// second row is <c>gGteCrossProduct(axis, row0)</c>. Used by gAttachPartEffect.c:221 for the
    /// locked-target orientation of an action-0x11 attachment.
    /// </summary>
    internal static int[] BuildBasisFromAxis(int[] axis)
    {
        var row0 = new[] { axis[2], 0, unchecked(-axis[0]) };
        MechMath.Normalize(row0);
        var row1 = new int[3];
        MechMath.GteCross(axis, row0, row1);
        return new[]
        {
            row0[0], row0[1], row0[2],
            row1[0], row1[1], row1[2],
            axis[0], axis[1], axis[2],
        };
    }

    /// <summary>
    /// D_8009AF94 (SLUS_007.39 file offset 0x8B794): the three color words func_800596C4 picks
    /// with <c>func_80019668() % 3</c> (gEmitObjectBeamSegment.c:86). The word is stored at
    /// descriptor +0x10 (D_8009AF88) and gDrawBeamQuad reads those four bytes as the UV bytes
    /// b10..b13 of the packet.
    /// </summary>
    public static readonly uint[] BeamSparkColorTable = { 0x34E316D7u, 0x34F016E5u, 0x34FE16F2u };

    /// <summary>D_8009AF78 +0x00/+0x04 (file offset 0x8B778): the descriptor's two color words.</summary>
    public const uint BeamDescriptorColor = 0x7F7F7F00u;
    /// <summary>D_8009AF78 +0x08/+0x0C: the descriptor's width words a8/aC.</summary>
    public const int BeamDescriptorWidth = 0x40;
    /// <summary>D_8009AF78 +0x14: the descriptor's texture page byte (page 9).</summary>
    public const int BeamDescriptorTex = 0x09;
    /// <summary>D_8009AF78 +0x18: the descriptor's flags word (3: textured, gouraud, code 0x3E).</summary>
    public const uint BeamDescriptorFlags = 3u;

    /// <summary>
    /// func_80014C64 gDrawBeamQuad with the D_8009AF78 descriptor (flags 3), the packet shape of
    /// gDrawBeamQuad.c for <c>flags &amp; 1</c> and <c>flags &amp; 2</c> (texture code 0x3E, the
    /// POLY_GT4): both points are already projected by the caller (the func_8001047C batch of
    /// gDrawBeamQuad.c, whose clip bytes reject the call when bit 0 is set). The width math is
    /// transcribed from gDrawBeamQuad.c:14-66 - half width <c>(width &lt;&lt; 9) / SZ3</c> per end,
    /// the approximate segment length <c>a2 + (a0 &gt;&gt; 2) - (a0 &gt;&gt; 6)</c> with the
    /// <c>74 * (a2 + a0) + a2 + 32 * a0</c> refinement, and the per-end perpendicular offsets
    /// scaled by <c>&lt;&lt; 10 / length</c>. Returns null when the IN() test
    /// (<c>(s16)x &lt; 0x140 &amp;&amp; (s16)y &lt; 0xF0</c>) rejects all four corners.
    /// </summary>
    /// <param name="from">The projected muzzle point (screen xy packed, SZ3 depth).</param>
    /// <param name="to">The projected end point.</param>
    /// <param name="colorWord">The D_8009AF94 word stored at descriptor +0x10; its four bytes are
    /// the packet's UV bytes b10..b13.</param>
    public static uint[]? BeamQuadPacket(ScreenVertex from, ScreenVertex to, uint colorWord)
    {
        unchecked
        {
            int ppx = (short)(from.Xy & 0xFFFF), ppy = (short)((uint)from.Xy >> 16);
            int ppz = (short)from.Z;
            int qqx = (short)(to.Xy & 0xFFFF), qqy = (short)((uint)to.Xy >> 16);
            int qqz = (short)to.Z;

            int fromWidth = (BeamDescriptorWidth << 9) / ppz;
            int toWidth = (BeamDescriptorWidth << 9) / qqz;
            int tag = ((ppz + qqz) >> 1) - 200;
            int dy = qqy - ppy;
            int dxn = ppx - qqx;
            int t0 = dy, t1 = dxn, t3 = dy, t5 = dxn;
            int a2 = dy < 0 ? -dy : dy;
            int a0 = dxn < 0 ? -dxn : dxn;
            if (a2 < a0) (a2, a0) = (a0, a2);
            if ((a2 >> 1) < a0)
            {
                int a1 = a2 + a0;
                a1 = (a1 << 6) + (a1 << 3) + (a1 << 1) + a2 + (a0 << 5);
                a0 = a2 - a0;
                a2 = a1 >> 7;
            }
            int length = a2 + (a0 >> 2) - (a0 >> 6);
            if (length > 0)
            {
                int fromScale = (fromWidth << 10) / length;
                int toScale = (toWidth << 10) / length;
                t0 = (t0 * fromScale) >> 10;
                t1 = (t1 * fromScale) >> 10;
                t3 = (t3 * toScale) >> 10;
                t5 = (t5 * toScale) >> 10;
            }
            else
            {
                t0 = t1 = t3 = t5 = 0;
            }

            // flags 3: flags & 1 and flags & 2 both set, so code = 0x3E and the color words keep
            // their low 24 bits under the code byte (gDrawBeamQuad.c:67-73).
            uint code = 0x3E000000u;
            uint c0 = (BeamDescriptorColor >> 8) | code;
            uint c4 = c0;
            byte b10 = (byte)colorWord, b11 = (byte)(colorWord >> 8);
            byte b12 = (byte)(colorWord >> 16), b13 = (byte)(colorWord >> 24);
            int tex = BeamDescriptorTex;
            int clut = ((((tex & 3) + ((tex << 5) | 0xFC)) << 6) | ((((tex << 6) & 0x100) + 0x180) >> 4)) << 16;
            int tpage = ((((tex & 1) << 4) | (((((tex >> 1) << 7) + 0x180) & 0x3FF) >> 6) | 0xA0)) << 16;

            // The four corners of the flags-3 branch (gDrawBeamQuad.c:104-125): the to end takes
            // the from-end offsets at p+0x08 and the to-end offsets at p+0x20, exactly as written.
            int x0 = qqx + t0, y0 = qqy + t1;
            int x1 = ppx + t0, y1 = ppy + t1;
            int x2 = qqx - t3, y2 = qqy - t5;
            int x3 = ppx - t0, y3 = ppy - t1;
            static bool In(int x, int y) => (short)x < 0x140 && (short)y < 0xF0;
            if (!In(x0, y0) && !In(x1, y1) && !In(x2, y2) && !In(x3, y3))
                return null;

            static uint Xy(int x, int y) => (uint)((ushort)(short)y << 16 | (ushort)(short)x);
            return new uint[]
            {
                // B3(p) = 0xC then FIN: (word & 0xFF000000) | ((s16)tag & 0xFFFFFF).
                0x0C000000u | (uint)((short)tag & 0xFFFFFF),
                c4, Xy(x0, y0), (uint)(b10 | (b11 << 8)) | (uint)clut,
                c0, Xy(x1, y1), (uint)(b10 | (b13 << 8)) | (uint)tpage,
                c4, Xy(x2, y2), (uint)(b12 | (b11 << 8)),
                c0, Xy(x3, y3), (uint)(b12 | (b13 << 8)),
            };
        }
    }
}

/// <summary>
/// The twelve lobe emitters of one dome field block (block +0x58, stride 0x1C) and the step of
/// gSpawnLobeArc (func_8005D060): the per-lobe schedule word of <c>D_8009FAA4</c>, the two wandering
/// angles that rebuild the lobe direction and the ribbon between the old and the new tip.
/// </summary>
/// <remarks>
/// <para>
/// State, gAllocDomeEffectBlock.c:158-160 through gResetMotionState (func_8005CEA8):
/// <c>state-&gt;x = state-&gt;y = 0</c>, <c>state-&gt;scale = 0x10000</c>, <c>angle = 0</c>,
/// <c>velocity = 0</c>, <c>timer = 0</c>, <c>enabled = 1</c> and <c>state = 0</c>. The three words
/// at +0x58 are gSpawnLobeArc's direction vector (<see cref="Lobe.DirX"/>..<see cref="Lobe.DirZ"/>
/// holding that x, y and scale), +0x64/+0x68 the two angle pairs, +0x6C the next step time, +0x70
/// the slot index and +0x71 the flags byte whose bit 0 is the armed bit of gTakeArmedLobePoint. The
/// <c>enabled</c> byte at +0x18 lands on the index, so a fresh lobe starts at index 1 and its first
/// step writes slot 1 from slot 0. The padding halves a[1] and b[1] (+0x66/+0x6A) stay
/// uninitialised in retail; they are written before they are read, and the port keeps them at zero.
/// </para>
/// <para>
/// The step is the original's order (gSpawnLobeArc.c:55-95): the schedule gate of :55, the interval
/// <c>(rand &amp; 0x7F) + 0x3F</c> of :57-58, the current tip of :63-70, one primary draw per angle
/// at :66-67, the two optional clamps of :68-81, the direction rebuilt from the third row of
/// gBuildRotationMatrix(a, b, 0) at :82-83, the new tip of :84-91, the ribbon of :92, the slot swap
/// of :93 and the 1-in-8 armed bit of :94. The arm draw is the last one, after the strip's own
/// <c>3 * (segments - 1)</c> tessellation draws.
/// </para>
/// </remarks>
internal sealed class DomeLobeField
{
    /// <summary>Number of lobes a block carries (gAllocDomeEffectBlock.c:158).</summary>
    internal const int LobeCount = 12;

    private readonly Lobe[] _lobes = new Lobe[LobeCount];
    private readonly int[] _rotation = new int[9];

    /// <summary>All twelve lobes at their gResetMotionState values.</summary>
    internal DomeLobeField()
    {
        for (int i = 0; i < LobeCount; i++) _lobes[i] = new Lobe();
    }

    /// <summary>
    /// One step of gSpawnLobeArc for every lobe of the block, in index order.
    /// </summary>
    /// <param name="frameTime">D_8009FAA4, the frame clock the schedule compares against (:55).</param>
    /// <param name="radius">The field radius at block +0x48 (:63-65 read it as the object's scale, and
    /// the copy of :202-206 has already advanced it).</param>
    /// <param name="basis">The dome matrix at block +0x18 - the owner's 3x3 block at +0x2C, copied at
    /// :209-237; its translation is not used (func_80010820 zeroes it).</param>
    /// <param name="centreX">Block +0x3C, the centre of the copy.</param>
    /// <param name="centreY">Block +0x40.</param>
    /// <param name="centreZ">Block +0x44.</param>
    /// <param name="meshFlags">The +0x18 byte of the block's dome mesh, read as
    /// <c>obj-&gt;flags-&gt;flags</c> by :68 and :75.</param>
    /// <param name="random">func_80019668, the level's primary generator.</param>
    /// <param name="arcs">Receives one ribbon per lobe that was due this frame, in lobe order.</param>
    internal void Step(int frameTime, int radius, int[] basis, int centreX, int centreY, int centreZ,
        int meshFlags, Func<uint> random, List<RibbonBeam> arcs)
    {
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(arcs);
        unchecked
        {
            foreach (var st in _lobes)
            {
                if (frameTime <= st.Time) continue;                        // :55
                int other = st.Index ^ 1;                                  // :56
                st.Time = frameTime + (int)(random() & 0x7F) + 0x3F;       // :57-58
                var start = Tip(st.DirX, st.DirY, st.DirZ, radius, basis, centreX, centreY, centreZ);
                // :66-67: one draw per angle, (s32) >> 22 added to the other slot and stored as s16.
                st.A[st.Index] = (short)(st.A[other] + ((int)random() >> 22));
                st.B[st.Index] = (short)(st.B[other] + ((int)random() >> 22));
                if ((meshFlags & 4) != 0) st.A[st.Index] = WrapAngle(st.A[st.Index], 0x400);  // :68-74
                if ((meshFlags & 1) != 0) st.B[st.Index] = WrapAngle(st.B[st.Index], 0x200);  // :75-81
                // :82-83: gBuildRotationMatrix(a, b, 0) and the direction is its third row (m.t).
                MechWalker.RotationMatrix(st.A[st.Index], st.B[st.Index], 0, _rotation);
                st.DirX = _rotation[6];
                st.DirY = _rotation[7];
                st.DirZ = _rotation[8];
                var end = Tip(st.DirX, st.DirY, st.DirZ, radius, basis, centreX, centreY, centreZ);
                arcs.Add(BeamGeometry.LobeArc(start, end, random));        // :92
                st.Index = (sbyte)other;                                   // :93
                if ((random() & 7) == 7) st.Flags |= 1;                    // :94
            }
        }
    }

    /// <summary>
    /// gTakeArmedLobePoint (func_8005CED4) for the check block of gUpdateDomeFieldEffect.c:370-376: the
    /// first lobe whose +0x71 bit 0 is set gives the sprite's far-end point. Its stored direction is
    /// scaled by the field radius and rotated by the dome matrix exactly like the arc tips (:58-62),
    /// the facing test of :63-70 compares that offset with the candidate's instance origin
    /// <c>+0x50/+0x54/+0x58</c> minus the block centre - and is skipped entirely while the dome mesh
    /// keeps bit 2 of +0x18 - and the block centre is added at :71-73. The lobe's armed bit is cleared
    /// at :74. Only the facing test reads the origin: the far end of the ribbon the caller draws is
    /// the candidate's attached <c>+0x5C</c> centre (gAllocAttachedEffectNode, gUpdateDomeFieldEffect.c:373).
    /// </summary>
    /// <param name="radius">Block +0x48, the radius the spring left behind.</param>
    /// <param name="basis">The dome matrix at block +0x18.</param>
    /// <param name="centreX">Block +0x3C, the centre the offset is added to.</param>
    /// <param name="centreY">Block +0x40.</param>
    /// <param name="centreZ">Block +0x44.</param>
    /// <param name="meshFlags">The dome mesh's +0x18 byte: bit 2 skips the facing test.</param>
    /// <param name="originX">The candidate's instance position +0x50 (:64).</param>
    /// <param name="originY">The candidate's +0x54 (:65).</param>
    /// <param name="originZ">The candidate's +0x58 (:66).</param>
    /// <param name="point">The world point the sprite starts from.</param>
    /// <returns>True when a lobe was taken, false when none is armed or the facing test rejects it.</returns>
    internal bool TakeArmedLobePoint(int radius, int[] basis, int centreX, int centreY, int centreZ,
        int meshFlags, int originX, int originY, int originZ, out (int X, int Y, int Z) point)
    {
        ArgumentNullException.ThrowIfNull(basis);
        unchecked
        {
            foreach (var st in _lobes)
            {
                if ((st.Flags & 1) == 0) continue;                          // :57
                var offset = Tip(st.DirX, st.DirY, st.DirZ, radius, basis, 0, 0, 0);   // :58-62
                if ((meshFlags & 4) == 0)                                   // :63
                {
                    // :64-69: gVectorDot(offset, candidate origin - centre) < 0 rejects the point.
                    // The vector is the candidate's instance origin +0x50/+0x54/+0x58, not its
                    // collision centre +0x5C/+0x60/+0x64 (the one the narrow phase of
                    // gUpdateDomeFieldEffect.c:315-317 measures).
                    if (MechMath.Dot(offset.X, offset.Y, offset.Z,
                            unchecked(originX - centreX), unchecked(originY - centreY),
                            unchecked(originZ - centreZ)) < 0)
                    {
                        point = default;
                        return false;
                    }
                }
                st.Flags &= 0xFE;                                           // :74
                point = (unchecked(centreX + offset.X), unchecked(centreY + offset.Y),
                    unchecked(centreZ + offset.Z));                          // :71-73
                return true;
            }
        }
        point = default;
        return false;
    }

    /// <summary>
    /// gUpdateDomeFieldEffect.c:379-384: when no candidate of the frame reached the check block, every
    /// lobe's armed bit is cleared (<c>byte[0x71] &amp;= 0xFE</c> over the twelve records).
    /// </summary>
    internal void ClearArmedLobes()
    {
        foreach (var st in _lobes) st.Flags &= 0xFE;
    }

    /// <summary>
    /// gSpawnLobeArc.c:63-70 and :84-91: the lobe tip in world units. The direction is scaled by the
    /// field radius as <c>((dir &gt;&gt; 4) * scale) &gt;&gt; 8</c>, transformed by the dome matrix
    /// (func_80010820 loads it with a zero translation, func_8001006C batch-transforms: VX0 keeps
    /// bits 4..19 of the word, VY0/VZ0 are the words shifted right by four, the result is
    /// <c>(IR1 &lt;&lt; 4, -IR2 &lt;&lt; 4, IR3 &lt;&lt; 4)</c>) and added to the centre.
    /// </summary>
    private static (int X, int Y, int Z) Tip(int dirX, int dirY, int dirZ, int radius, int[] basis,
        int centreX, int centreY, int centreZ)
    {
        unchecked
        {
            int vx = (dirX >> 4) * radius >> 8;
            int vy = (dirY >> 4) * radius >> 8;
            int vz = (dirZ >> 4) * radius >> 8;
            var rotation = Gte.Load(new Gte.Mat(basis, 0, 0, 0));
            var (x, y, z, _) = Gte.Mvmva(rotation, (short)((vx >> 4) & 0xFFFF), (short)(vy >> 4),
                (short)(vz >> 4));
            return (centreX + (x << 4), centreY + (y << 4), centreZ + (z << 4));
        }
    }

    /// <summary>
    /// gSpawnLobeArc.c:68-81: the angle wrapped into <c>[-limit, limit)</c> by the original's two
    /// branches (<c>t = limit - value; if (t &lt; 0) value = t + limit; else { t = value + limit;
    /// if (t &lt; 0) value = -limit - t; }</c>) with its s16 stores.
    /// </summary>
    private static short WrapAngle(short value, short limit)
    {
        unchecked
        {
            short t = (short)(limit - value);
            if (t < 0) return (short)(t + limit);
            t = (short)(value + limit);
            return t < 0 ? (short)(-limit - t) : value;
        }
    }

    /// <summary>
    /// One 0x1C-byte lobe of the block: the direction triple (+0x58..+0x60, gResetMotionState's
    /// x/y/scale), the two angle pairs (+0x64 and +0x68), the next step time (+0x6C), the slot index
    /// (+0x70) and the flags byte (+0x71, bit 0 armed).
    /// </summary>
    internal sealed class Lobe
    {
        internal int DirX;          // +0x58
        internal int DirY;          // +0x5C
        internal int DirZ = 0x10000; // +0x60, gResetMotionState's scale
        internal readonly short[] A = new short[2];   // +0x64/+0x66
        internal readonly short[] B = new short[2];   // +0x68/+0x6A
        internal int Time;          // +0x6C
        internal sbyte Index = 1;   // +0x70, gResetMotionState's enabled byte
        internal byte Flags;        // +0x71
    }
}

/// <summary>
/// One dome-patch mesh exactly as <c>gBuildDomePatchMesh</c> (func_8006C84C) builds it for the
/// kind-0x5C effect objects that <c>gHandleDomeMeshEffect</c> (func_8006E814, message 0) allocates
/// with the fixed step 0x100: the header arithmetic of gBuildDomePatchMesh.c, the spherical-octant
/// vertex grid of gGenDomePatchVertices.c (func_8006C4C4, Q12 sine/cosine of gSinCos func_8001846C)
/// and the 5-byte face records of gBuildDomeFaceIndices.c (func_8006C768). Drawn by
/// gDrawAttachedModelList (func_8006E988) through gDrawShadedModel (func_8006CB58).
/// </summary>
/// <param name="Step">Quantized angular step, a divisor of 0x200.</param>
/// <param name="Count">0x200 / step.</param>
/// <param name="Rows">Count + 1 vertices per radial rib.</param>
/// <param name="Stride">Rows * 2.</param>
/// <param name="Cols">Stride - 1 (unused by the face builder).</param>
/// <param name="Width">Stride - 2 before the flags bit-0 halving.</param>
/// <param name="Height">Count.</param>
/// <param name="VertexCount">Rows * Width + 1.</param>
/// <param name="FaceCount">Rows + Count * (Stride - 3) - 1.</param>
/// <param name="Flags">The flags argument gBuildDomePatchMesh received.</param>
/// <param name="MeshWidth">Width after the flags bit-0 halving (mesh-&gt;width).</param>
/// <param name="Vertices">The 4-s16-stride vertex grid, (x, y, z) of each entry.</param>
/// <param name="Faces">5-byte face records: vertex count plus up to four byte vertex indices.</param>
public sealed record DomePatchMesh(
    int Step, int Count, int Rows, int Stride, int Cols, int Width, int Height,
    int VertexCount, int FaceCount, int Flags, int MeshWidth,
    IReadOnlyList<(short X, short Y, short Z)> Vertices,
    IReadOnlyList<(byte Count, byte I0, byte I1, byte I2, byte I3)> Faces)
{
    /// <summary>gBuildDomePatchMesh.c:70-95: step quantization and the header arithmetic.</summary>
    public static DomePatchMesh Build(int stepArg, int flags)
    {
        int step;
        if ((ushort)(stepArg - 1) >= 0x200) step = 0x200;
        else step = 0x200 / (0x200 / stepArg);
        int count = 0x200 / step;
        int rows = count + 1;
        int stride = rows * 2;
        int cols = stride - 1;
        int width = stride - 2;
        int height = count;
        int vertexCount = rows * width + 1;
        int faceCount = rows + (count * (stride - 3) - 1);
        int meshWidth = (flags & 1) != 0 ? width >> 1 : width;
        return new DomePatchMesh(step, count, rows, stride, cols, width, height,
            vertexCount, faceCount, flags, meshWidth,
            GenVertices(step, flags & 0x10), BuildFaces(rows, cols, vertexCount));
    }

    /// <summary>gGenDomePatchVertices.c: apex plus latitude rows 0..0x400 and longitude 0..0x200.</summary>
    private static List<(short X, short Y, short Z)> GenVertices(int step, int expand)
    {
        var verts = new List<(short, short, short)>();
        int n = 0;
        short total;
        int inc = 0;
        if (expand != 0)
        {
            inc = 0x800 / (0x400 / step);
            total = 0x800;
            verts.Add((0, total, 0));
        }
        else
        {
            total = 0x1000;
            verts.Add((0, 0x1000, 0));
        }
        n++;
        for (int row = step; row < 0x401; row += step)
        {
            var (sineRow, cosineRow) = RetailAngles.SinCos(row);
            sineRow >>= 4;
            cosineRow >>= 4;
            if (expand != 0)
            {
                for (int col = 0; col < 0x201; col += step)
                {
                    var (s, c) = RetailAngles.SinCos(col);
                    s >>= 4;
                    c >>= 4;
                    verts.Add(((short)((sineRow * s) >> 12),
                        (short)((total * cosineRow) >> 12),
                        (short)((sineRow * c) >> 12)));
                    n++;
                }
                total = (short)(total + inc);
            }
            else
            {
                for (int col = 0; col < 0x201; col += step)
                {
                    var (s, c) = RetailAngles.SinCos(col);
                    s >>= 4;
                    c >>= 4;
                    verts.Add(((short)((sineRow * s) >> 12),
                        (short)((0x1000 * cosineRow) >> 12),
                        (short)((sineRow * c) >> 12)));
                    n++;
                }
            }
        }
        return verts;
    }

    /// <summary>gBuildDomeFaceIndices.c: pole triangle fan plus quad strips, 5 bytes per face.</summary>
    private static List<(byte Count, byte I0, byte I1, byte I2, byte I3)> BuildFaces(
        int rows, int cols, int count)
    {
        var faces = new List<(byte, byte, byte, byte, byte)>();
        int index = 0;
        int first = 1;
        int second = first;
        for (int i = 0; i < rows - 1; i++)
        {
            byte s = (byte)second++;
            faces.Add(((byte)3, (byte)0, s, (byte)second, (byte)0));
            index++;
        }
        second = first + rows;
        while (second < count)
        {
            for (int i = 0; i < rows - 1; i++)
            {
                int f = first++;
                int s = second++;
                faces.Add(((byte)4, (byte)f, (byte)s, (byte)second, (byte)first));
                index++;
            }            second++;
            first++;
        }
        return faces;
    }

    /// <summary>gHandleDomeMeshEffect.c:74-80: no mesh unless flags98 bit 0x40 is set.</summary>
    internal static DomePatchMesh? FromEffectRecord(SpawnTableRecord record)
    {
        var p = record.Payload;
        int flags98 = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x52));
        if ((flags98 & 0x40) == 0) return null;
        int flags1A = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x32));
        int flags = (flags98 & 0x100) != 0 ? 0x12 : 2;
        if ((flags98 & 0x80) != 0) flags |= 1;
        if ((flags1A & 0x104) != 0) flags |= 8;
        return Build(0x100, flags);
    }
}

/// <summary>
/// The 0x4C-byte anchor node <c>e-&gt;unk1C</c> (<c>struct Unk3D680</c> / <c>struct Unk8006D52_1C</c>)
/// built by <c>gCreateModelNode</c> (<c>gCreateModelNode.c:163-254</c>), stored on the spawned
/// effect by <c>gSpawnObjectFromTable.c:352</c> (<c>object-&gt;parent1C = parent</c>), synced by
/// <c>gSyncAttachedNodes</c> (<c>gSyncAttachedNodes.c:118-171</c>), and read by
/// <c>gDrawGroundMarker.c:121-127</c> when the node's <c>+0x10</c> team bits are clear.
/// </summary>
internal sealed class MarkerAnchorLink
{
    internal MarkerAnchorLink(LiveEntity? owner)
    {
        if (owner is not null)
        {
            // gCreateModelNode.c:174-180: source != 0 stores source at +0x04, caches source->unk08
            // at +0x08 (or -1 when zero), and clears +0x38 to 0.
            Owner = owner;
            int word08 = EntityWord08(owner);
            OwnerWord08 = word08 == 0 ? -1 : word08;
            Unk38 = 0;
        }
        else
        {
            // gCreateModelNode.c:185-212: source == 0 writes a 3x3 basis into +0x04..+0x24 and
            // sets +0x38 = 1.
            Unk38 = 1;
        }
    }

    /// <summary>Anchor <c>+0x04</c>: the linked source entity while <see cref="Unk38"/> is 0 (<c>gCreateModelNode.c:175</c>).</summary>
    internal LiveEntity? Owner { get; }

    /// <summary>Anchor <c>+0x08</c>: cached <c>source-&gt;unk08</c> (<c>-1</c> when zero, <c>gCreateModelNode.c:176-179</c>).</summary>
    internal int OwnerWord08 { get; }

    /// <summary>
    /// Anchor <c>+0x38</c>: <c>0</c> while attached to <see cref="Owner"/>, <c>1</c> when spawned
    /// without a source (<c>gCreateModelNode.c:212</c>) or detached by <c>gSyncAttachedNodes</c>
    /// (<c>gSyncAttachedNodes.c:170</c>).
    /// </summary>
    internal byte Unk38 { get; set; }

    /// <summary>
    /// <c>gSyncAttachedNodes.c:118-171</c> (run by <c>gRunEntityWorldTick.c:79</c> before
    /// <c>gTickEffectNodes</c>): while <c>unk38 == 0</c>, compares <c>owner-&gt;unk08</c> against
    /// the cached <c>+0x08</c> and detaches the anchor with <c>unk38 = 1</c> once they diverge.
    /// </summary>
    internal void Sync()
    {
        if (Unk38 != 0 || Owner is null) return;
        if (EntityWord08(Owner) != OwnerWord08)
            Unk38 = 1;
    }

    /// <summary>
    /// Retail entity <c>+0x08</c> word: <see cref="LiveEntity.RuntimeId"/> with bit <c>0x800000</c>
    /// set while a player unit is retired (<c>gRetirePlayerUnit.c:102</c>, cleared by
    /// <c>gRespawnPlayerEntity.c:127</c>).
    /// </summary>
    internal static int EntityWord08(LiveEntity entity) =>
        entity is PlayerUnit player && player.Dead
            ? entity.RuntimeId | 0x800000
            : entity.RuntimeId;
}

/// <summary>
/// Live kind-0x5C state initialized by gSpawnDomeMeshEffect and stepped by gTickEffectNodes
/// (<c>func_8006D770</c>, the second list pass of gRunSceneListPasses over <c>D_800A1070[2]</c>).
/// </summary>
internal sealed class DomeMuzzleEffect
{
    private readonly byte[] _colours;
    private readonly short _fade;
    private readonly short _limit;
    private short _growth, _damping, _yaw, _pitch;
    private readonly short _yawRate, _pitchRate;
    private int _animationFrame, _animationTimer = 20;
    // +0x9A: the width the last func_8006D520 call saw (gDrawGroundMarker.c:137).
    private short _previousWidth;

    internal DomeMuzzleEffect(SpawnTableRecord record, DomePatchMesh? mesh, int x, int y, int z,
        short? nodeWidth = null, byte teamFlags = 0, MarkerAnchorLink? link = null)
    {
        Mesh = mesh;
        (X, Y, Z) = (x, y, z);
        Row = record.Row;
        Column = record.Column;
        TeamFlags = teamFlags;
        Link = link;
        var p = record.Payload;
        short S16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset));
        _growth = S16(0x34);
        _damping = S16(0x36);
        _limit = S16(0x38);
        Thickness = S16(0x3A);
        _yaw = S16(0x3C);
        _pitch = S16(0x3E);
        Sectors = Math.Max(8, S16(0x40) / 8 * 8) / 8;
        _colours = p.AsSpan(0x42, 6).ToArray();
        int rawFade = S16(0x48);
        // gInitDomeEffectFadeRate.c:55-74; +0x48 is not a countdown.
        _fade = rawFade < 0x10 ? (short)0 :
            (short)(((0x80000000u / (uint)(rawFade * 80 * 30) >> 4) * _colours.Max()) >> 4);
        // gSpawnObjectFromTable.c:380 overwrites object->unk12 with gBuildNodePlacement's *o16
        // before message 0 runs; direct unit/golden callers without a placement pass keep +0x4C.
        Size = nodeWidth ?? S16(0x4C);
        _yawRate = S16(0x4E);
        _pitchRate = S16(0x50);
        Flags = (ushort)S16(0x52);
        Strength = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x2E));
        // gHandleDomeMeshEffect.c:73: the object's +0x9A copies the built width at initialization,
        // so the terminal marker call of gTickEffectNodes.c:146 needs a width change first.
        _previousWidth = Size;
    }

    internal int X { get; }
    internal int Y { get; }
    internal int Z { get; }
    internal DomePatchMesh? Mesh { get; }
    internal int Flags { get; }

    /// <summary>
    /// The node's <c>+0x10</c> flags byte team bits (<c>0x08</c> P1 / <c>0x10</c> P2) that
    /// <c>gSpawnBeamContactImpact.c:102-125</c> and <c>gSweepBeamSegments.c:327-354</c> write into
    /// <c>res-&gt;flags</c> after the impact spawn, and that <c>gDrawGroundMarker.c:115-129</c>
    /// reads to select the flat branch's source record. Zero for every other kind-0x5C node.
    /// </summary>
    internal byte TeamFlags { get; }

    /// <summary>
    /// The node's <c>+0x1C</c> anchor link (<c>e-&gt;unk1C</c>, <c>gSpawnObjectFromTable.c:352</c>):
    /// when <see cref="TeamFlags"/> has bits <c>0x08</c> and <c>0x10</c> clear and this anchor's
    /// <c>+0x38</c> is 0, <c>gDrawGroundMarker.c:121-125</c> selects its <c>+0x04</c> owner entity
    /// as the flat-branch source record.
    /// </summary>
    internal MarkerAnchorLink? Link { get; }

    /// <summary>Spawn-table bank of the source record, the row the installed cell word is read from.</summary>
    internal int Row { get; }

    /// <summary>Spawn-table column of the source record.</summary>
    internal byte Column { get; }

    /// <summary>
    /// The node's <c>+0x2E</c> strength word, i.e. <c>node-&gt;sub-&gt;field2e</c> of
    /// gTickEffectNodes.c:116, :144 and :146. The spawn stores the source record at the node's
    /// <c>+0x20</c> (gSpawnObjectFromTable.c:347, <c>object-&gt;source20 = source</c>), so the word is
    /// the live installed record halfword that gWriteCellEventValue writes
    /// (gWriteCellEventValue.c:58-60); the level refreshes it from the installed cell every frame.
    /// </summary>
    internal int Strength { get; set; }
    internal int Sectors { get; }
    internal short Thickness { get; }
    internal short Size { get; private set; }

    /// <summary>
    /// <c>+0x9A</c>: the width the last func_8006D520 call left, initialized to the width at the
    /// handler's message 0 (gHandleDomeMeshEffect.c:73). gDrawGroundMarker reads it as the flat
    /// branch's inner dead zone (<c>+0x9A &lt;&lt; 4</c>, gDrawGroundMarker.c:133) and
    /// gTickEffectNodes.c:146 compares the live width against it.
    /// </summary>
    internal short PreviousWidth => _previousWidth;
    internal Gte.Mat? Rotation { get; private set; }
    internal int TextureU => _animationFrame * 0x20;
    internal uint InnerColour => (uint)(_colours[0] | (_colours[1] << 8) | (_colours[2] << 16));
    internal uint OuterColour => (uint)(_colours[3] | (_colours[4] << 8) | (_colours[5] << 16));

    // gTickEffectNodes.c:106-148. Equality with the fade amount reaches zero without
    // setting the underflow mask; the next positive fade step sets the retirement bit.
    /// <summary>
    /// One tick of gTickEffectNodes (<c>func_8006D770</c>, gTickEffectNodes.c:102-149).
    /// </summary>
    /// <param name="dt">Frame delta in 1/256 units.</param>
    /// <param name="sceneFrameCounter"><c>D_8009FA50</c>, read by the fourth-frame arm of :144.</param>
    /// <param name="drawGroundMarker">func_8006D520 (<c>gDrawGroundMarker.c:88-138</c>), called by
    /// :116 while the colour drain retires the node, by :144 every fourth frame and by :146 once more
    /// when the width reaches the record's limit. It applies the node's contact field, so it needs
    /// the level's entity world.</param>
    internal bool Advance(int dt, int sceneFrameCounter, Action<DomeMuzzleEffect> drawGroundMarker)
    {
        ArgumentNullException.ThrowIfNull(drawGroundMarker);
        bool retired = false;
        if ((Flags & 1) == 0 && _fade != 0)
        {
            int amount = (_fade * dt) >> 8;
            bool drained = true;
            for (int i = 0; i < _colours.Length; i++)
            {
                drained &= _colours[i] < amount;
                _colours[i] = (byte)Math.Max(0, _colours[i] - amount);
            }
            if (drained)
            {
                // :115-118: the mask of all six colour bytes retires the node, and the sub-block's
                // +0x2E gate decides whether the last field is applied first.
                if (Strength != 0) ApplyGroundMarker(drawGroundMarker);
                retired = true;
            }
        }
        _animationTimer = (short)(_animationTimer - dt);
        if (_animationTimer <= 0)
        {
            _animationFrame = (_animationFrame + 1 - _animationTimer / 20) % 5;
            _animationTimer = 20 + _animationTimer % 20;
        }

        Size = (short)(Size + ((_growth * dt) >> 8));
        if (_yawRate != 0 || _pitchRate != 0)
        {
            _yaw = (short)((_yaw + (short)((dt * _yawRate) >> 8)) % 4096);
            _pitch = (short)((_pitch + (short)((dt * _pitchRate) >> 8)) % 4096);
            Rotation = ScriptRender.Rotation(_yaw, 1024 - _pitch, 0);
        }
        if (_damping > 0)
        {
            _growth = (short)(_growth - ((_damping * dt) >> 7));
            if (_growth < 4096)
            {
                _growth = 4096;
                _damping = 0;
            }
        }
        // :144: the trail. gSceneFrameCounter is D_8009FA50, the round counter of
        // gRunGameFrameLoop.c:51.
        if (Strength != 0 && (sceneFrameCounter & 3) == 3) ApplyGroundMarker(drawGroundMarker);
        // :145-148: the terminal marker, only when the width moved since the previous marker call.
        if (Size >= _limit)
        {
            if (Strength != 0 && _previousWidth != Size) ApplyGroundMarker(drawGroundMarker);
            retired = true;
        }
        return !retired;
    }

    /// <summary>
    /// The <c>e-&gt;unk9A = e-&gt;unk12</c> store that closes func_8006D520
    /// (<c>gDrawGroundMarker.c:137</c>): the width the terminal call of :146 compares against.
    /// </summary>
    private void ApplyGroundMarker(Action<DomeMuzzleEffect> drawGroundMarker)
    {
        drawGroundMarker(this);
        _previousWidth = Size;
    }

    // D_8009B214: swap X/Z in bit 2; negate X/Z in bits 0/1.
    private static readonly byte[] Mirror = { 0, 1, 4, 5, 3, 7, 2, 6 };

    internal IEnumerable<(Vertex A, Vertex B, Vertex C, Vertex D)> RingQuads()
    {
        int angle = 0, step = 0x200 / Sectors;
        int count = (Flags & 0x200) != 0 ? Sectors >> 1 : Sectors;
        int octants = (Flags & 0x400) != 0 ? 2 : 8;
        int bands = (Flags & 0x10) != 0 ? 2 : 1;
        for (int sector = 0; sector < count; sector++)
        {
            int next = sector == Sectors - 1 ? 0x200 : angle + step;
            var (sinA, cosA) = RetailAngles.SinCos(angle);
            var (sinB, cosB) = RetailAngles.SinCos(next);
            for (int octant = 0; octant < octants; octant++)
            {
                int mirror = Mirror[octant];
                Vertex Point(int radius, int sin, int cos)
                {
                    int x = (radius * (sin >> 4)) >> 12, z = (radius * (cos >> 4)) >> 12;
                    if ((mirror & 4) != 0) (x, z) = (z, x);
                    return new Vertex((short)((mirror & 1) == 0 ? x : -x), 0,
                        (short)((mirror & 2) == 0 ? z : -z));
                }
                int mid = (short)(Size + Thickness);
                yield return (Point(Size, sinA, cosA), Point(mid, sinA, cosA),
                    Point(Size, sinB, cosB), Point(mid, sinB, cosB));
                if (bands == 2)
                {
                    int outer = (short)(mid + Thickness);
                    yield return (Point(outer, sinB, cosB), Point(mid, sinB, cosB),
                        Point(outer, sinA, cosA), Point(mid, sinA, cosA));
                }
            }
            angle = next;
        }
    }
}

/// <summary>Kind 0x57 source record (gCreateEmitterObject.c:4-12, 132-206).</summary>
public sealed class EmitterEffectParams
{
    private EmitterEffectParams(byte[] p)
    {
        short S16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(p.AsSpan(offset));
        Size = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x34));
        TextureMode = (sbyte)p[0x41];
        short[] times = { S16(0x42), S16(0x44), S16(0x46) };
        int total = times.Sum(t => (int)t);
        short duration = (short)total;
        SizeRate = duration == 0 ? 0 : (short)((S16(0x36) << 12) / duration);
        Limit = S16(0x48);
        Yaw = S16(0x4A);
        Pitch = S16(0x4C);
        Radius = S16(0x4E);
        Jitter = S16(0x50);
        Gravity = S16(0x52);
        Drag = S16(0x54);
        Flags = BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(0x56));
        if (Radius != 0 || Jitter != 0 || Gravity != 0) Flags |= 0x8000;
        if (Limit < ((Radius * total) >> 12)) Flags |= 0x4000;

        for (int i = 0; i < Frames.Length; i++)
        {
            int offset = 0x38 + 3 * i;
            Frames[i] = (p[offset], p[offset + 1], p[offset + 2]);
        }
        for (int i = 0; i < Frames.Length; i++)
        {
            if (times[i] < 16) continue;
            var (r, g, b) = Frames[i];
            var (nextR, nextG, nextB) = i == 2 ? default : Frames[i + 1];
            Slopes[i] = ((short)(((nextR - r) << 12) / times[i]),
                (short)(((nextG - g) << 12) / times[i]),
                (short)(((nextB - b) << 12) / times[i]));
        }
    }

    public int Size { get; }
    public (byte R, byte G, byte B)[] Frames { get; } = new (byte, byte, byte)[3];
    internal (short R, short G, short B)[] Slopes { get; } = new (short, short, short)[3];
    internal sbyte TextureMode { get; }
    internal int SizeRate { get; }
    internal short Limit { get; }
    internal short Yaw { get; }
    internal short Pitch { get; }
    internal short Radius { get; }
    internal short Jitter { get; }
    internal short Gravity { get; }
    internal short Drag { get; }
    internal int Flags { get; }

    public static EmitterEffectParams? FromRecord(SpawnTableRecord? record) =>
        record is { Kind: SpawnTableEntry.KindEmitter, Payload.Length: >= 0x58 }
            ? new EmitterEffectParams(record.Payload) : null;
}

/// <summary>
/// One live dynamic light node allocated from D_8009F784 for a particle of an emitter whose
/// flag word +0x8E has bit 1 (value 2) set (gSpawnParticleLight.c:85-107, gUpdateParticleLight.c:67-81).
/// </summary>
public sealed class ParticleLight
{
    /// <summary>gInitMapLighting.c:44: D_8009F784 FixedPool capacity (0x180 nodes of 0x44 bytes).</summary>
    public const int MaxLiveLights = 0x180;
    /// <summary>gSpawnParticleLight.c:90: request.kind = 0x16 (flat/billboard light node).</summary>
    public const byte BillboardKind = 0x16;
    /// <summary>gSpawnDynamicLightNode.c:108-112: minimum unshifted width/depth (size &lt;&lt; 1 &gt;= 0x40).</summary>
    internal const int MinExtent = 0x40;
    /// <summary>gUpdateParticleLight.c:78: world-extent threshold (size &lt;&lt; 5 &gt; 0x500) to spawn lazily.</summary>
    internal const int UpdateSpawnThreshold = 0x500;

    /// <summary>
    /// The original kind-0x5D request, including the descriptor, extent, surface and both angle
    /// words consumed by gSpawnDynamicLightEffect.c:54-60 and gSpawnDynamicLightNode.c:142-185.
    /// Particle-emitter lights do not use this request.
    /// </summary>
    public LightRequest? ObjectLightRequest { get; internal set; }
    internal LightObjectEffect? ObjectLight { get; set; }
    /// <summary>
    /// Answers the current model instance of the entity the light's anchor node hangs on and whether
    /// that entity is still in the world. Set only for lights whose position is parent-relative
    /// (<see cref="LightObjectEffect.Parent"/>).
    /// </summary>
    internal Func<(SpawnModelInstance Instance, bool Live)>? ParentOwner { get; set; }
    /// <summary>The requested spawn column, whose record decides the detach (gCreateModelNode.c:238-248).</summary>
    internal byte ParentColumn { get; set; }
    /// <summary>
    /// Todo 323: the D_8009F780 grid node this kind-0x5D light materialized through
    /// gSpawnDynamicLightEffect/gSpawnDynamicLightNode (MapLightGrid.SpawnFromRequest), linked
    /// into the map cell grid by gUpdateDynamicLightNode and released by gFreeLightGridNode when
    /// the owning effect retires (gHandleLightObjectMsg.c:77-83). Null for emitter particle
    /// lights and until the grid exists.
    /// </summary>
    internal MapLightNode? MapLightNode { get; set; }
    public int X { get; internal set; }
    public int Y { get; internal set; }
    public int Z { get; internal set; }
    public byte Red { get; internal set; }
    public byte Green { get; internal set; }
    public byte Blue { get; internal set; }
    /// <summary>World-space light extent <c>size &lt;&lt; 5</c> (gUpdateParticleLight.c:71, gSpawnDynamicLightNode.c:184).</summary>
    public int Radius { get; internal set; }
    /// <summary>Random 12-bit heading <c>func_80019668() &amp; 0xFFF</c> (gSpawnParticleLight.c:92).</summary>
    public int Angle { get; internal set; }
    /// <summary>request.kind: 0x16 for emitter particle lights, object-&gt;unk66 | 0x40 for kind-0x5D light objects.</summary>
    public byte Kind { get; internal set; } = BillboardKind;
    /// <summary>Negative <c>node-&gt;unk04</c> from <c>scale = -1</c> (gSpawnParticleLight.c:95, gSpawnDynamicLightNode.c:151-154): bound to particle lifetime.</summary>
    public int Lifetime { get; internal set; } = -1;
}

/// <summary>The gDrawRibbonList.c:319-347 texture handle packed for the port's VRAM sampler.</summary>
internal readonly record struct EmitterRibbonTexture(int Page, int U, int V, int Width, int Height)
{
    // D_8009B234, the two fixed selections and four animated selections used by kind 0x57.
    private static readonly EmitterRibbonTexture[] Table =
    {
        new(9, 144, 84, 19, 64),
        new(8, 0, 167, 25, 43),
        new(8, 25, 167, 25, 43),
        new(8, 50, 167, 25, 43),
        new(8, 75, 167, 25, 43),
    };

    internal static EmitterRibbonTexture Resolve(int mode, int frame) =>
        Table[mode < 0 ? frame : mode == 1 ? 1 : 0];

    internal ushort Tpage =>
        (ushort)(((Page & 1) << 4) | ((((Page >> 1) * 128 + 384) & 0x3FF) >> 6) | 0xA0);
    internal ushort Clut =>
        (ushort)((((Page & 3) + ((Page << 5) | 0xFC)) << 6) | (((Page << 6 & 0x100) + 384) >> 4));
}

/// <summary>
/// One 0x60-byte sprite/beam-sweep driver node of <c>D_800A22B0</c> (<c>gOwnerNodeListB</c>,
/// <c>gInitEffectPools.c:45</c>, capacity 0xA), allocated by <c>gAttachPartEffect</c>
/// (<c>gAttachPartEffect.c:199</c>), swept by <c>gSweepSpritePool</c> (<c>gSweepSpritePool.c:51-72</c>)
/// and driven by <c>gHandleBeamSweepEffect</c> (<c>D_8005CA04</c>, <c>gHandleBeamSweepEffect.c:92-129</c>).
/// </summary>
internal sealed class BeamSweepNode
{
    /// <summary>gInitEffectPools.c:45: gInitIntrusiveNodePool(&amp;gOwnerNodeListB, 0x60, 0xA).</summary>
    internal const int PoolCapacity = 0x0A;
    /// <summary>gAttachPartEffect.c:265: node-&gt;unk18 = 0x96 (150 retail ticks).</summary>
    internal const int InitialLifetime = 0x96;
    /// <summary>gInsertSweepHitTarget.c:38: 10-entry deduplicating hit set.</summary>
    internal const int MaxHitTargets = 0x0A;
    /// <summary>gSpawnBeamContactImpact.c:127: node-&gt;unk29 = 5 (one spawn per 6 calls).</summary>
    internal const byte ImpactCooldownReload = 5;
    /// <summary>node-&gt;flags bit 0: release in gSweepSpritePool (gHandleBeamSweepEffect.c:125, gSweepSpritePool.c:60).</summary>
    internal const byte FlagRelease = 0x01;
    /// <summary>node-&gt;flags bit 1: retiring / excluded from gFindActivePartEffectByOwner (gHandleBeamSweepEffect.c:111,:118, gFindActivePartEffectByOwner.c:46).</summary>
    internal const byte FlagRetiring = 0x02;
    /// <summary>node-&gt;flags bit 3: skip candidate scan (gSweepBeamSegments.c:284).</summary>
    internal const byte FlagSkipCandidates = 0x08;

    private readonly List<LiveEntity> _hitTargets = new(MaxHitTargets);

    /// <summary>node +0x04 (<c>first</c>): locked target at attach/refresh time (gAttachPartEffect.c:266).</summary>
    internal LiveEntity? Target { get; set; }
    /// <summary>node +0x10 (<c>unk10</c>): cached <c>Target.RuntimeId</c> (gAttachPartEffect.c:268, gSweepSpritePool.c:64).</summary>
    internal int TargetRuntimeId { get; set; }
    /// <summary>node +0x08 (<c>second</c> / <c>unk08</c>): owner entity (gAttachPartEffect.c:255).</summary>
    internal LiveEntity? Owner { get; set; }
    /// <summary>node +0x14 (<c>unk14</c>): cached <c>Owner.RuntimeId</c> (gAttachPartEffect.c:260, gSweepSpritePool.c:68).</summary>
    internal int OwnerRuntimeId { get; set; }
    /// <summary>node +0x18 (<c>unk18</c>): target lifetime countdown (gAttachPartEffect.c:265, gHandleBeamSweepEffect.c:107-115).</summary>
    internal int Lifetime { get; set; }
    /// <summary>node +0x1C (<c>unk1C</c>): damage word <c>arg5-&gt;unk00</c> = <c>def + 0x0C</c> (gAttachPartEffect.c:254).</summary>
    internal ushort Damage { get; set; }
    /// <summary>node +0x1E (<c>unk1E</c>): impact column <c>arg5-&gt;unk0E</c> = <c>def + 0x1A</c> (gAttachPartEffect.c:256).</summary>
    internal byte ImpactColumn { get; set; }
    /// <summary>node +0x24 (<c>callback</c>): true when <c>D_8005CA04</c> is installed (gAttachPartEffect.c:244).</summary>
    internal bool CallbackInstalled { get; set; }
    /// <summary>node +0x28 (<c>flags</c>): bit 0 release, bit 1 retiring, bit 3 skip candidates.</summary>
    internal byte Flags { get; set; }
    /// <summary>node +0x29 (<c>unk29</c>): rate-limit counter for gSpawnBeamContactImpact (gAttachPartEffect.c:262, gSpawnBeamContactImpact.c:89-93,:127).</summary>
    internal byte ImpactCooldown { get; set; }
    /// <summary>node +0x2B (<c>unk2B</c>): hit kind byte <c>arg5-&gt;unk13</c> = <c>def + 0x1F</c> (gAttachPartEffect.c:253).</summary>
    internal byte HitKind { get; set; }
    /// <summary>node +0x2C..+0x34 (<c>vec</c>): part vertex captured at attach time (gAttachPartEffect.c:205-206).</summary>
    internal (int X, int Y, int Z) Pos { get; set; }
    /// <summary>node +0x2A/<c>+0x38</c>: deduplicated hit targets (up to 10, gInsertSweepHitTarget.c:34-49).</summary>
    internal IReadOnlyList<LiveEntity> HitTargets => _hitTargets;

    /// <summary>
    /// Port of gInsertSweepHitTarget (<c>func_8005C2C8</c>, <c>gInsertSweepHitTarget.c:34-49</c>):
    /// returns 0 if <paramref name="candidate"/> was newly inserted, or 1 if the 10-entry set is
    /// full or already contains <paramref name="candidate"/>.
    /// </summary>
    internal byte InsertSweepHitTarget(LiveEntity candidate)
    {
        if (_hitTargets.Count >= MaxHitTargets) return 1;
        for (int i = 0; i < _hitTargets.Count; i++)
            if (ReferenceEquals(_hitTargets[i], candidate))
                return 1;
        _hitTargets.Add(candidate);
        return 0;
    }

    internal void ClearHitTargets() => _hitTargets.Clear();
}

/// <summary>
/// The 40-node pool of gCreateEmitterObject.c:132-140. Message 0 seeds the first node;
/// gRunPolygonPass.c:198-305 emits at the anchor, then advances the newest-first chain.
/// </summary>
internal sealed class WeaponRibbonEmitter
{
    private readonly List<Particle> _active = new(0x28);
    private readonly (int X, int Y, int Z) _offset;
    private readonly int[] _basis;
    private readonly Func<uint> _random;
    private readonly IList<ParticleLight>? _lights;
    private int _flags;
    internal EmitterEffectParams Parameters { get; }
    internal int Flags => _flags;
    /// <summary>obj +0x10 (<c>unk10</c>): bit 0 set by gHandleBeamSweepEffect msg 3 (gHandleBeamSweepEffect.c:102).</summary>
    internal byte RuntimeFlags10 { get; private set; }
    /// <summary>obj +0x0F bit 0 (<c>unkF &amp; 1</c>): retirement requested for next gUpdateSpawnNodeLifecycle pass (gRunPolygonPass.c:182,:291, gHandleBeamSweepEffect.c:119).</summary>
    internal bool RetireRequested { get; set; }
    internal (int X, int Y, int Z) Anchor { get; private set; }
    internal IReadOnlyList<Particle> Particles => _active;

    internal WeaponRibbonEmitter(EmitterEffectParams parameters, (int X, int Y, int Z) anchor,
        Gte.Mat basis, Func<uint> random, IList<ParticleLight>? lights = null,
        Action<WeaponRibbonEmitter>? onBeforeSeed = null)
    {
        Parameters = parameters;
        Anchor = anchor;
        _basis = basis.W;
        _random = random;
        _lights = lights;
        _flags = parameters.Flags;
        int yaw = parameters.Yaw < 0 ? (int)(random() % (uint)-parameters.Yaw) : parameters.Yaw;
        int pitch = parameters.Pitch < 0 ? (int)(random() % (uint)-parameters.Pitch) : parameters.Pitch;
        // gBuildRotationMatrix(yaw, -pitch, 0), third row (its zero-roll branch).
        int[] row = ScriptRender.Rotation(yaw, -pitch, 0).W;
        int Offset(int index) => ((row[index] >> 4) * parameters.Radius) >> 12;
        _offset = (Offset(6), Offset(7), Offset(8));
        // gInitEmitterParticle.c:344-346 invokes sub->callback(3, object, 0, 0) before seeding.
        onBeforeSeed?.Invoke(this);
        Spawn();
    }

    // gHandleBeamSweepEffect.c:99-101: msg 3 clears bit 3 (ground clip) and sets bit 0 (retire when empty).
    internal void ApplyBeamSweepInitFlags() => _flags = (_flags & ~8) | 1;

    // gHandleBeamSweepEffect.c:102: msg 3 sets obj->unk10 |= 1.
    internal void SetRuntimeFlag10(byte mask) => RuntimeFlags10 |= mask;

    // gInitEmitterParticle.c:391-393: msg 8 stops emission without message 7's immediate 0x4000 teardown.
    internal void StopEmission() => _flags |= 0x2001;

    // gSweepBeamSegments.c:250,:270,:278: moves segment node position to the map raycast contact point.
    internal void SetParticlePosition(int index, int x, int y, int z)
    {
        var p = _active[index];
        p.X = x;
        p.Y = y;
        p.Z = z;
        _active[index] = p;
    }

    // gSweepBeamSegments.c:247,:251,:267,:276: sets node->flags |= 1 (p->flags bit 0, HitGround).
    internal void MarkParticleClipped(int index)
    {
        var p = _active[index];
        p.HitGround = true;
        _active[index] = p;
    }

    internal bool Advance(int step, (int X, int Y, int Z) ownerPosition, bool ownerRetired,
        LevelMap? ground)
    {
        if (ownerRetired)
        {
            _flags |= 0x2001; // gInitEmitterParticle.c:383-387, message 7.
            if ((_flags & 0x4000) != 0)
            {
                ReleaseAllLights();
                return false;
            }
        }
        if (_active.Count == 0) return (_flags & 1) == 0;
        if ((_flags & 0x10) == 0) Anchor = ownerPosition;
        var head = _active[0];
        short distance = (short)(EnemyMath.ApproxVectorLength(
            new[] { Anchor.X - head.X, Anchor.Y - head.Y, Anchor.Z - head.Z }) >> 4);
        if ((_flags & 0x2000) == 0 && Parameters.Limit > 0)
            for (; distance >= Parameters.Limit && _active.Count < 0x28; distance -= Parameters.Limit)
                Spawn();

        int shift = step << 4;
        short scale = (short)((Parameters.SizeRate * shift) >> 12);
        int previousStage = 3;
        bool hit = false;
        for (int i = 0; i < _active.Count;)
        {
            var particle = _active[i];
            hit |= particle.HitGround;
            particle.StepColour(Parameters, step);
            particle.Size = (ushort)(particle.Size + scale);
            if ((_flags & 0x8000) != 0) particle.Move(Parameters, shift);
            if ((_flags & 2) != 0) UpdateParticleLight(ref particle);
            if (hit || previousStage + particle.Stage == 6)
            {
                if ((_flags & 2) != 0) ReleaseParticleLight(ref particle);
                _active.RemoveAt(i);
            }
            else
            {
                if ((_flags & 8) != 0 && ground is not null)
                    particle.HitGround =
                        particle.Y < LevelGround.Height(ground, particle.X, particle.Y, particle.Z, out _);
                _active[i++] = particle;
            }
            previousStage = particle.Stage;
        }
        return _active.Count != 0 || (_flags & 1) == 0;
    }

    private void Spawn()
    {
        // gInitEmitterParticle.c:206-267; func_8001B148 rotates the short velocity by the owner basis.
        short Velocity(int row)
        {
            int sum = (_basis[row] >> 4) * _offset.X + (_basis[row + 3] >> 4) * _offset.Y
                + (_basis[row + 6] >> 4) * _offset.Z;
            int jitter = Parameters.Jitter == 0 ? 0 : ((unchecked((int)_random()) >> 20) * Parameters.Jitter) >> 12;
            return (short)((sum >> 12) + jitter);
        }
        var (r, g, b) = Parameters.Frames[0];
        var particle = new Particle
        {
            X = Anchor.X, Y = Anchor.Y, Z = Anchor.Z, Size = (ushort)Parameters.Size,
            R = r, G = g, B = b, Vx = Velocity(0), Vy = Velocity(1), Vz = Velocity(2),
            TextureFrame = Parameters.TextureMode < 0 ? 1 : 0,
            TextureTimer = Parameters.TextureMode < 0 ? 75 : 0,
        };
        if ((_flags & 2) != 0) SpawnParticleLight(ref particle);
        _active.Insert(0, particle);
    }

    // gSpawnParticleLight.c:85-107, gSpawnDynamicLightNode.c:108-154, gInitMapLighting.c:44.
    private void SpawnParticleLight(ref Particle particle)
    {
        if (_lights is null || _lights.Count >= ParticleLight.MaxLiveLights) return;
        int extent = particle.Size << 1;
        if (extent < ParticleLight.MinExtent) return;
        var light = new ParticleLight
        {
            X = particle.X,
            Y = particle.Y,
            Z = particle.Z,
            Red = particle.R,
            Green = particle.G,
            Blue = particle.B,
            Radius = particle.Size << 5,
            Angle = (int)(_random() & 0xFFF),
        };
        _lights.Add(light);
        particle.Light = light;
    }

    // gUpdateParticleLight.c:67-81.
    private void UpdateParticleLight(ref Particle particle)
    {
        int size = particle.Size << 5;
        if (particle.Light is { } light)
        {
            light.Red = particle.R;
            light.Green = particle.G;
            light.Blue = particle.B;
            light.X = particle.X;
            light.Y = particle.Y;
            light.Z = particle.Z;
            light.Radius = size;
        }
        else if (size > ParticleLight.UpdateSpawnThreshold)
        {
            SpawnParticleLight(ref particle);
        }
    }

    // gReleaseParticleLight.c:38-44.
    private void ReleaseParticleLight(ref Particle particle)
    {
        if (particle.Light is not { } light) return;
        _lights?.Remove(light);
        particle.Light = null;
    }

    // gInitEmitterParticle.c:372-377 (case 10 teardown).
    internal void ReleaseAllLights()
    {
        if ((_flags & 2) == 0 || _lights is null) return;
        for (int i = 0; i < _active.Count; i++)
        {
            var particle = _active[i];
            ReleaseParticleLight(ref particle);
            _active[i] = particle;
        }
    }

    internal struct Particle
    {
        internal int X, Y, Z;
        internal ushort Size;
        internal byte R, G, B;
        internal short Vx, Vy, Vz;
        internal int Stage, TextureFrame, TextureTimer;
        internal bool HitGround;
        internal ParticleLight? Light;
        internal readonly uint PacketColour => (uint)(R | (G << 8) | (B << 16));

        internal void StepColour(EmitterEffectParams p, int step)
        {
            if (p.TextureMode < 0 && (TextureTimer -= step) <= 0)
            {
                TextureFrame = TextureFrame == 4 ? 1 : TextureFrame + 1;
                TextureTimer = 75;
            }
            if (Stage >= 3) return;
            var (r, g, b) = Stage == 2 ? default : p.Frames[Stage + 1];
            var (dr, dg, db) = p.Slopes[Stage];
            // gStepParticleColorChannels.c:43-96: snap each moving channel at its target;
            // a zero delta also counts as complete.
            bool moving = StepChannel(ref R, r, (dr * step) >> 8)
                | StepChannel(ref G, g, (dg * step) >> 8)
                | StepChannel(ref B, b, (db * step) >> 8);
            if (!moving && ++Stage < 3) (R, G, B) = p.Frames[Stage];
        }

        internal void Move(EmitterEffectParams p, int shift)
        {
            Vy = (short)(Vy + ((p.Gravity * shift) >> 12));
            Vx = (short)(Vx - ((Vx * p.Drag) >> 12));
            Vy = (short)(Vy - ((Vy * p.Drag) >> 12));
            Vz = (short)(Vz - ((Vz * p.Drag) >> 12));
            X += (Vx * shift) >> 8;
            Y += (Vy * shift) >> 8;
            Z += (Vz * shift) >> 8;
        }

        private static bool StepChannel(ref byte current, byte target, int delta)
        {
            if (delta == 0) return false;
            int next = current + delta;
            bool moving = delta > 0 ? next < target : next > target;
            current = moving ? (byte)next : target;
            return moving;
        }
    }
}

/// <summary>
/// Port of the kind-<c>0x59</c> glow draw primitives:
/// <list type="bullet">
/// <item><c>gTestFrustumFixedNear</c> (<c>func_80019D90</c>, <c>gTestFrustumFixedNear.c:45-72</c>)</item>
/// <item><c>gEmitGouraudDisc</c> (<c>func_8001484C</c>, <c>gEmitGouraudDisc.c:75-207</c>)</item>
/// <item><c>gEmitRayBurst</c> (<c>func_80014490</c>, <c>gEmitRayBurst.c:146-299</c>)</item>
/// <item><c>gDrawGlowNodeList</c> dispatch (<c>func_80070158</c>, <c>gDrawGlowNodeList.c:134-142</c>)</item>
/// </list>
/// </summary>
internal static class GlowNodeGeometry
{
    /// <summary>GP0 draw-mode word emitted before every Gouraud disc / ray burst (ABR 1 additive, <c>gEmitGouraudDisc.c:120</c>, <c>gEmitRayBurst.c:206</c>).</summary>
    public const uint AdditiveDrawModeWord = 0xE10006A0u;

    /// <summary>Near-depth offset passed by <c>gDrawGlowNodeList.c:134,137,140</c>.</summary>
    public const int DepthOffset = 0x200;

    /// <summary>
    /// Port of <c>gTestFrustumFixedNear</c> (<c>func_80019D90</c>, <c>gTestFrustumFixedNear.c:45-72</c>):
    /// returns 1 when <c>(pz &lt;&lt; 4) &lt;= 0x1000</c>, 0 when outside horizontal/vertical bounds,
    /// and 2 when inside the view frustum.
    /// </summary>
    public static int TestFrustumFixedNear(short px, short py, short pz, int margin, int playerCount)
    {
        int depth = pz << 4;
        if (depth <= 0x1000)
            return 1;
        int limit, extentX;
        if (playerCount == 1)
        {
            limit = depth + ((pz << 6) + (margin << 4) + ((margin + margin * 2) >> 2));
            extentX = px << 8;
        }
        else
        {
            limit = depth + ((pz << 6) + (margin << 5) + ((margin + margin * 2) >> 3));
            extentX = px << 9;
        }
        if (extentX < 0)
            extentX = -extentX;
        if (limit < extentX)
            return 0;
        int extentY = py << 10;
        if (extentY < 0)
            extentY = -extentY;
        depth = (depth << 4) - depth + (margin << 6)
            + (((margin * 8 - margin) * 16 - margin) >> 6);
        return (depth >= extentY ? 1 : 0) << 1;
    }

    /// <summary>
    /// Selects <see cref="EmitGouraudDisc"/> or <see cref="EmitRayBurst"/> for <paramref name="actor"/>
    /// per <c>gDrawGlowNodeList.c:134-142</c>: <c>unk8C &amp; 2</c> -&gt; Gouraud disc with packed
    /// angle, <c>unk8C &amp; 4</c> -&gt; ray burst with packed angle/shift, else Gouraud disc with angle 0.
    /// </summary>
    public static IReadOnlyList<uint[]> EmitForNode(Kind59GlowActor actor, short sx, short sy, short depth)
    {
        short size = unchecked((short)actor.Unk12);
        int packedAngle = (unchecked((short)actor.Unk90) << 8) | (actor.Unk8F & 0xFF);
        if ((actor.Unk8C & 2) != 0)
            return EmitGouraudDisc(sx, sy, depth, actor.Color0Word, actor.Color1Word,
                actor.Unk8E, size, DepthOffset, packedAngle);
        if ((actor.Unk8C & 4) != 0)
            return EmitRayBurst(sx, sy, depth, actor.Color0Word, actor.Color1Word,
                actor.Unk8E, size, DepthOffset, packedAngle);
        return EmitGouraudDisc(sx, sy, depth, actor.Color0Word, actor.Color1Word,
            actor.Unk8E, size, DepthOffset, 0);
    }

    /// <summary>
    /// Port of <c>gEmitGouraudDisc</c> (<c>func_8001484C</c>, <c>gEmitGouraudDisc.c:75-207</c>):
    /// emits one <c>0xE10006A0</c> draw-mode packet followed by <c>fp</c> semi-transparent
    /// <c>POLY_G3</c> (<c>0x32</c>) triangles fanning around <c>(vx, vy)</c>.
    /// </summary>
    public static IReadOnlyList<uint[]> EmitGouraudDisc(short vx, short vy, short depth,
        uint color0, uint color1, int count, int scale, int offsetZ, int angle)
    {
        int key = depth - offsetZ;
        if (key <= 0)
            return Array.Empty<uint[]>();

        int scaled = (scale << 9) / depth;                                 // :107-109
        int i = (scaled / 4) * 4;                                          // :125
        if (i < 4) i = 4;                                                  // :126-128
        int diff = i - count;
        int fp = count + ((diff >> 31) & diff);                            // :129-130 min(count, i)
        if (fp < 4)
            return Array.Empty<uint[]>();

        uint col0 = (color0 >> 8) | 0x32000000u;                           // :133-134
        uint col1 = color1 >> 8;                                           // :135
        uint tag = (uint)(key & 0xFFFFFF) | 0x06000000u;                   // :136
        uint xy0 = PackXy(vx, vy);

        var packets = new List<uint[]>(fp + 1);
        packets.Add(new uint[] { 0x01000000u | (uint)(key & 0xFFFFFF), AdditiveDrawModeWord }); // :120-123

        var tris = new uint[fp][];
        for (int t = 0; t < fp; t++)
        {
            tris[t] = new uint[] { tag, col0, xy0, col1, 0u, col1, 0u };
            packets.Add(tris[t]);
        }

        int q0 = 0;
        int q1 = fp / 4;
        int q2 = fp / 2;
        int q3 = (fp * 3) / 4;

        int angleHi = angle >> 8;                                          // :160
        int angleLo = angle & 0xFF;                                        // :161
        var (sin0, cos0) = RetailAngles.SinCos(angleHi);                   // :162
        cos0 = unchecked(cos0 * scaled) >> 16;                             // :164
        sin0 = unchecked(sin0 * scaled) >> 16;                             // :165
        int step = 0x20000 / fp;                                           // :166

        for (int k = 1; k <= fp / 4; k++)
        {
            var (sin1, cos1) = RetailAngles.SinCos(angleHi + (((k + angleLo) * step) / 32)); // :171

            short c0s = unchecked((short)cos0);
            short s0s = unchecked((short)sin0);
            tris[q0][4] = PackXy(unchecked((short)(c0s + vx)), unchecked((short)(s0s + vy)));
            tris[q1][4] = PackXy(unchecked((short)(vx - s0s)), unchecked((short)(c0s + vy)));
            tris[q2][4] = PackXy(unchecked((short)(vx - c0s)), unchecked((short)(vy - s0s)));
            tris[q3][4] = PackXy(unchecked((short)(s0s + vx)), unchecked((short)(vy - c0s)));

            cos1 = unchecked(cos1 * scaled) >> 16;                         // :182
            sin1 = unchecked(sin1 * scaled) >> 16;                         // :183
            cos0 = cos1;
            sin0 = sin1;

            short c1s = unchecked((short)cos1);
            short s1s = unchecked((short)sin1);
            tris[q0++][6] = PackXy(unchecked((short)(c1s + vx)), unchecked((short)(s1s + vy)));
            tris[q1++][6] = PackXy(unchecked((short)(vx - s1s)), unchecked((short)(c1s + vy)));
            tris[q2++][6] = PackXy(unchecked((short)(vx - c1s)), unchecked((short)(vy - s1s)));
            tris[q3++][6] = PackXy(unchecked((short)(s1s + vx)), unchecked((short)(vy - c1s)));
        }

        return packets;
    }

    /// <summary>
    /// Port of <c>gEmitRayBurst</c> (<c>func_80014490</c>, <c>gEmitRayBurst.c:146-299</c>):
    /// emits one <c>0xE10006A0</c> draw-mode packet followed by <c>fp</c> semi-transparent
    /// <c>POLY_G3</c> (<c>0x32</c>) spike triangles swept in four mirrored quadrants around
    /// <c>(sx, sy)</c>.
    /// </summary>
    public static IReadOnlyList<uint[]> EmitRayBurst(short sx, short sy, short len,
        uint p1, uint p2, int p3, int p4, int p5, int p6)
    {
        int key = len - p5;
        if (key <= 0)
            return Array.Empty<uint[]>();

        int quot = (p4 << 9) / len;                                        // :197-198
        int i = quot << 2;                                                 // :211
        if (i < 4) i = 4;                                                  // :212-214
        int delta = i - p3;
        int fp = p3 + ((delta >> 31) & delta);                             // :215-218
        if (fp < 4)
            return Array.Empty<uint[]>();

        uint c2 = (p2 >> 8) | 0x32000000u;                                 // :220-222 tip colour
        uint c1 = p1 >> 8;                                                 // :223 base colour
        uint c0 = (uint)(key & 0xFFFFFF) | 0x06000000u;                    // :224

        var packets = new List<uint[]>(fp + 1);
        packets.Add(new uint[] { 0x01000000u | (uint)(key & 0xFFFFFF), AdditiveDrawModeWord }); // :206-209

        var tris = new uint[fp][];
        for (int t = 0; t < fp; t++)
        {
            tris[t] = new uint[] { c0, c2, 0u, c1, 0u, c1, 0u };
            packets.Add(tris[t]);
        }

        int q0 = 0;
        int q1 = fp / 4;
        int q2 = fp / 2;
        int q3 = (fp * 3) / 4;

        int step = 0x20000 / fp;                                           // :247
        int accu = step;                                                   // :248
        int angle = p6 >> 8;                                               // :251
        int shift = p6 & 0xFF;                                             // :252

        for (int k = 1; k <= fp / 4; k++)
        {
            var (sine, cosine) = RetailAngles.SinCos(angle + accu / 32);   // :254
            int va = unchecked(cosine * quot) >> 16;                       // :255-257
            cosine = va;
            va >>= shift;                                                  // :259
            int vb = unchecked(sine * quot) >> 16;                         // :260-261
            sine = vb;
            vb >>= shift;                                                  // :263
            accu += step;                                                  // :265

            SetRayTri(tris[q0++],
                unchecked((short)(cosine + sx)), unchecked((short)(sine + sy)),
                unchecked((short)(sx - vb)), unchecked((short)(sy + va)),
                unchecked((short)(sx + vb)), unchecked((short)(sy - va)));
            SetRayTri(tris[q1++],
                unchecked((short)(sx - sine)), unchecked((short)(cosine + sy)),
                unchecked((short)(sx + va)), unchecked((short)(sy + vb)),
                unchecked((short)(sx - va)), unchecked((short)(sy - vb)));
            SetRayTri(tris[q2++],
                unchecked((short)(sx - cosine)), unchecked((short)(sy - sine)),
                unchecked((short)(sx + vb)), unchecked((short)(sy - va)),
                unchecked((short)(sx - vb)), unchecked((short)(sy + va)));
            SetRayTri(tris[q3++],
                unchecked((short)(sine + sx)), unchecked((short)(sy - cosine)),
                unchecked((short)(sx - va)), unchecked((short)(sy - vb)),
                unchecked((short)(sx + va)), unchecked((short)(sy + vb)));
        }

        return packets;
    }

    private static void SetRayTri(uint[] tri, short x0, short y0, short x1, short y1, short x2, short y2)
    {
        tri[2] = PackXy(x0, y0);
        tri[4] = PackXy(x1, y1);
        tri[6] = PackXy(x2, y2);
    }

    private static uint PackXy(short x, short y) =>
        (uint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
}
