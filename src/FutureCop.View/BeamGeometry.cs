using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;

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
public sealed record RibbonParams(
    int Segments, int Strips, byte R, byte G, byte B, short Divisor,
    int Arg9, short Arg10, int Arg11, int StartWidth, int EndWidth, byte EffectColumn)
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
    /// update reads: unk15 at +0x15, unk36/unk38 at +0x36/+0x38, unk3B..unk3D at +0x3B..+0x3D,
    /// unk3E/unk40/unk42/unk44 at +0x3E/+0x40/+0x42/+0x44, unk48/unk4A at +0x48/+0x4A.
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
            EffectColumn: p[0x15]);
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

/// <summary>A gCreateRibbonBeam strip: <see cref="RibbonParams.Segments"/> quads from Start to End.</summary>
public sealed record RibbonBeam(RibbonParams Params, (int X, int Y, int Z) Start, (int X, int Y, int Z) End)
    : BeamPrimitive(Start, End);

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

/// <summary>One gSpawnChainBeamArcs arc (func_8006A524): a ribbon from the hit object to a candidate.</summary>
public sealed record ChainArcBeam(RibbonParams Params, (int X, int Y, int Z) Start, (int X, int Y, int Z) End)
    : BeamPrimitive(Start, End);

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
    /// and one ribbon with the s1 parameters, or the fixed default set without s1.
    /// </summary>
    public static RibbonBeam Ribbon(Beam beam, RibbonParams? s1)
    {
        ArgumentNullException.ThrowIfNull(beam);
        var p = s1 ?? RibbonParams.Default;
        return new RibbonBeam(p, (beam.X, beam.Y, beam.Z), (beam.End.X, beam.End.Y, beam.End.Z));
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
    /// gSpawnChainBeamArcs (func_8006A524) with params: one arc ribbon per candidate, from the hit
    /// object's position to the candidate's, with the segment count halved. Without params the
    /// fixed set is 6 segments, 1 strip, 0x7F/0x7F/0xFF, divisor 0x4B0, 0x7FFF, -0x1800 and both
    /// widths 0x30.
    /// </summary>
    public static List<ChainArcBeam> Arcs(RibbonParams? s1, (int X, int Y, int Z) from,
        IReadOnlyList<(int X, int Y, int Z)> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var p = s1 is null ? RibbonParams.DefaultArc : s1.ChainArc();
        var arcs = new List<ChainArcBeam>(targets.Count);
        foreach (var t in targets)
            arcs.Add(new ChainArcBeam(p, from, t));
        return arcs;
    }
}
