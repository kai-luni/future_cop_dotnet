using FutureCop.Assets;

namespace FutureCop.View;

/// <summary>
/// Screen placement of one HUD: the draw offset added to every x the HUD emits and the draw area
/// its pixels are clipped to. A split frame draws sub-screen <c>n</c> with the draw offset
/// <c>0xA0 * n</c> and the draw area <c>[0xA0 * n, 0xA0 * n + 0xA0)</c>
/// (gSubmitRenderFrame.c:251-289, parity from gEndSubScreenFrame.c:47-53), so the HUD of
/// sub-screen 1 emits local coordinates in <c>[0, 0xA0)</c> and lands in the right half.
/// </summary>
/// <param name="OffsetX">Draw offset x.</param>
/// <param name="ClipX0">First column of the draw area.</param>
/// <param name="ClipX1">One past the last column of the draw area.</param>
public readonly record struct HudViewport(int OffsetX, int ClipX0, int ClipX1)
{
    /// <summary>The one-player screen: no offset, all 0x140 columns.</summary>
    public static HudViewport Solo => new(0, 0, LevelScene.Width);

    /// <summary>Sub-screen <paramref name="subScreen"/> (0 or 1) of a two-player frame.</summary>
    public static HudViewport For(int subScreen)
    {
        if (subScreen is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(subScreen));
        int x = LevelScene.SubScreenWidth * subScreen;
        return new HudViewport(x, x, x + LevelScene.SubScreenWidth);
    }
}

/// <summary>
/// The in-game HUD rasteriser: an <see cref="IHudDevice"/> that paints the retail 2D calls into an
/// RGB frame. <see cref="HudDraw"/> decides what is drawn, this class only turns each call into
/// pixels.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Rect"/> mirrors <c>func_8001C214</c>: it halves the doubled coordinates and widens the
/// 15-bit colour word, then blends. <see cref="Bar"/> mirrors <c>func_80047BE8</c>: the blended plate,
/// the two 4-pixel gouraud columns and the five ticks.
/// </para>
/// <para>
/// <see cref="Text"/> mirrors <c>func_80049100</c>: each character is one glyph sprite of the loaded
/// font bank (<see cref="HudFont"/>), sampled from the bank's bitmap through its texpage and CLUT and
/// modulated by the text palette word of the colour index. <see cref="TextWidth"/> mirrors
/// <c>func_80049340</c>. Without a bank, both do what retail does with <c>D_8009F768 == 0</c>: the
/// string draws nothing and measures zero.
/// </para>
/// <para>
/// <see cref="SlotsBar"/> runs <c>func_8006C080</c>, <c>func_8006BF44</c> and <c>func_800491F8</c>:
/// the texpage state packet (<c>0xE1</c>) latches the texture page, and each <c>0x66</c> sprite
/// packet is textured from VRAM through that page (<see cref="SlotRasterSink"/>). Only when no
/// drawing page has been latched yet does the sink fall back to the packet's solid colour.
/// </para>
/// </remarks>
public sealed class InGameHud : IHudDevice
{
    /// <summary>Colour of the gauge plate (<c>0x2000</c> widened by the rectangle routine).</summary>
    public static readonly (int R, int G, int B) PlateColour = HudMath.Expand15(HudMath.BarBackdropColour);

    /// <summary>Colour of the gauge ticks (<c>0x7FFF</c> widened by the rectangle routine).</summary>
    public static readonly (int R, int G, int B) TickColour = HudMath.Expand15(0x7FFF);

    /// <summary>
    /// Size of an overlay layer: 320x240, 4 bytes per pixel. A target of exactly this size is not an
    /// RGB frame but a premultiplied layer for a GPU front end that draws the scene itself: rgb is
    /// the HUD colour already scaled by its coverage and alpha the coverage, so laying the layer
    /// over any frame as <c>rgb + frame * (1 - alpha)</c> gives what painting straight into that
    /// frame gives (up to the rounding of the halving). Clear it to zero before painting.
    /// </summary>
    public const int LayerBytes = LevelScene.Width * LevelScene.Height * 4;

    private readonly byte[] _rgb;
    private readonly bool _layer;
    private readonly int _frameTime;
    private readonly ISlotRegistry _registry;
    private readonly SlotRasterSink _slotSink;
    private readonly Vram? _vram;
    private readonly HudViewport _viewport;
    private readonly HudFont? _font;
    private ushort _radarPage;

    /// <summary>Creates a device that paints into <paramref name="rgb"/> (320x240, 3 bytes per pixel).</summary>
    /// <param name="rgb">Frame buffer, 3 bytes per pixel, top row first.</param>
    /// <param name="frameTime">
    /// D_8009FAA4. The gauge reads its low byte as u8 (80047BE8.c:18,78-79, lbu): when bit 0x80 is
    /// set the "busy" flag halves the colours.
    /// </param>
    public InGameHud(byte[] rgb, int frameTime = 0) : this(rgb, frameTime, null) { }

    /// <summary>
    /// Creates a device that paints into <paramref name="rgb"/> (320x240, 3 bytes per pixel) using
    /// <paramref name="registry"/> for slot icon lookups.
    /// </summary>
    public InGameHud(byte[] rgb, int frameTime, ISlotRegistry? registry) : this(rgb, frameTime, registry, null) { }

    /// <summary>
    /// Creates a device that paints into <paramref name="rgb"/> (320x240, 3 bytes per pixel) and
    /// textures the slot sprites from <paramref name="vram"/>.
    /// </summary>
    /// <param name="rgb">Frame buffer, 3 bytes per pixel, top row first.</param>
    /// <param name="frameTime">D_8009FAA4, the HUD frame stamp.</param>
    /// <param name="registry">Slot icon lookups; null uses <see cref="NullSlotRegistry"/>.</param>
    /// <param name="vram">
    /// The mission's texture memory (<c>TextureBank.Vram</c>). Null keeps the solid-colour fallback,
    /// which is what a HUD without a loaded mission archive gets.
    /// </param>
    public InGameHud(byte[] rgb, int frameTime, ISlotRegistry? registry, Vram? vram)
        : this(rgb, frameTime, registry, vram, HudViewport.Solo) { }

    /// <summary>
    /// Creates a device that paints into the sub-screen <paramref name="viewport"/> of
    /// <paramref name="rgb"/>: every pixel is moved by the viewport's draw offset and clipped to its
    /// draw area.
    /// </summary>
    public InGameHud(byte[] rgb, int frameTime, ISlotRegistry? registry, Vram? vram, HudViewport viewport)
        : this(rgb, frameTime, registry, vram, viewport, null) { }

    /// <summary>
    /// Creates a device that paints into the sub-screen <paramref name="viewport"/> of
    /// <paramref name="rgb"/> and draws its text with the loaded font bank
    /// <paramref name="font"/>.
    /// </summary>
    /// <param name="font">
    /// The bank the mission registered (<see cref="HudFont"/>, <c>D_8009F35C</c> with
    /// <c>D_8009F768</c> non-zero). Null is the state retail calls "no font loaded", where
    /// <c>func_80049100</c> returns before drawing and <c>func_80049340</c> reports zero width.
    /// </param>
    public InGameHud(byte[] rgb, int frameTime, ISlotRegistry? registry, Vram? vram, HudViewport viewport,
        HudFont? font)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        if (rgb.Length < LevelScene.Width * LevelScene.Height * 3)
            throw new ArgumentException("frame buffer is smaller than 320x240x3", nameof(rgb));
        _rgb = rgb;
        _layer = rgb.Length == LayerBytes;
        _frameTime = frameTime;
        _registry = registry ?? NullSlotRegistry.Instance;
        _slotSink = new SlotRasterSink(this, vram);
        _vram = vram;
        _viewport = viewport;
        _font = font;
    }

    /// <summary>Draws the HUD of <paramref name="game"/> over the finished frame.</summary>
    public static void Paint(byte[] rgb, HudGameBlock game, HudSession session, HudGlobals globals) =>
        Paint(rgb, game, session, globals, null);

    /// <summary>
    /// Draws the HUD of <paramref name="game"/> over the finished frame, texturing the slot sprites and
    /// the font glyphs of <see cref="HudGlobals.Font"/> from <paramref name="vram"/> when one is
    /// supplied.
    /// </summary>
    public static void Paint(byte[] rgb, HudGameBlock game, HudSession session, HudGlobals globals, Vram? vram) =>
        HudDraw.Draw(new InGameHud(rgb, globals.FrameTime, null, vram, HudViewport.Solo, globals.Font),
            game, session, globals);

    /// <summary>
    /// Draws the HUD of <paramref name="game"/> into the sub-screen <paramref name="viewport"/>
    /// (<c>gDrawInGameHud</c> once per view, gRunSessionFrame.c:250-251,288-289).
    /// </summary>
    public static void Paint(byte[] rgb, HudGameBlock game, HudSession session, HudGlobals globals, Vram? vram,
        HudViewport viewport) =>
        HudDraw.Draw(new InGameHud(rgb, globals.FrameTime, null, vram, viewport, globals.Font),
            game, session, globals);

    /// <summary>Texture page of the portrait panel: 15-bit at VRAM (0x3C0, 0x100) (func_800485AC TPAGE <c>0xE100011F</c>).</summary>
    public const ushort PanelTpage = 0x11F;

    /// <summary>
    /// gEmitHudPanelSprite (<c>func_800485AC</c>, gEmitHudPanelSprite.c:60-122): the portrait panel
    /// sprite. Nothing is drawn while the frame switch <c>D_8009FAC8</c> is 0 or
    /// <c>gStreamPreemptFlag[0]</c> is set; otherwise the TPAGE packet selects <see cref="PanelTpage"/>
    /// and an opaque SPRT <c>0x64</c> with the neutral <c>0x80</c> tint copies the frame at
    /// <c>(u, 0xCC)</c> to row <c>0xB2</c>. Solo: <c>x = 0xF4</c>, 0x40x0x30 from <c>u = 0</c>.
    /// Split screen: 0x20 wide at <c>x = (sub == 0) &lt;&lt; 7</c>, <c>u = 0x20</c> for sub-screen 1.
    /// </summary>
    /// <param name="rgb">Frame buffer, 320x240, 3 bytes per pixel.</param>
    /// <param name="vram">Texture memory holding the uploaded portrait frame.</param>
    /// <param name="subScreen">The argument: the sub-screen index (0 or 1).</param>
    /// <param name="playerCount"><c>gPlayerCount[0]</c>.</param>
    /// <param name="frameSwitch"><c>D_8009FAC8</c> (non-zero while a portrait frame plays).</param>
    /// <param name="streamPreempted"><c>gStreamPreemptFlag[0] != 0</c>.</param>
    public static void PaintPanelSprite(byte[] rgb, Vram vram, int subScreen, int playerCount,
        bool frameSwitch, bool streamPreempted) =>
        PaintPanelSprite(rgb, vram, subScreen, playerCount, frameSwitch, streamPreempted, HudViewport.Solo);

    /// <summary>
    /// <see cref="PaintPanelSprite(byte[], Vram, int, int, bool, bool)"/> into the sub-screen
    /// <paramref name="viewport"/>: the sprite position is the local one of gEmitHudPanelSprite.c,
    /// moved by the viewport's draw offset and clipped to its draw area, so sub-screen 1's half
    /// lands at <c>0xA0</c> next to sub-screen 0's half at <c>0x80</c>.
    /// </summary>
    public static void PaintPanelSprite(byte[] rgb, Vram vram, int subScreen, int playerCount,
        bool frameSwitch, bool streamPreempted, HudViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(vram);
        if (!frameSwitch || streamPreempted) return;                            // :69-74
        bool solo = playerCount == 1;
        int x = solo ? 0xF4 : (subScreen == 0 ? 1 : 0) << 7;                   // :76-79
        int width = solo ? 0x40 : 0x20;
        int u = !solo && subScreen == 1 ? 0x20 : 0;                            // :107-116
        const int y = 0xB2, height = 0x30, v = 0xCC;
        var device = new InGameHud(rgb, 0, null, null, viewport);
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
            {
                // SPRT 0x64: textured, opaque, tint 0x80 = unmodulated texels; 0x0000 is skipped.
                var (r, g, b, transparent) = vram.SampleRgb(PanelTpage, 0, u + col, v + row);
                if (!transparent) device.Put(x + col, y + row, r, g, b, opaque: true);
            }
    }

    /// <inheritdoc/>
    public void Marker() { }

    /// <summary>
    /// <c>func_8006C080</c>: draws the slot numbers and paints each emitted <c>0x66</c> sprite
    /// packet from the VRAM page latched by the preceding <c>0xE1</c> packet.
    /// </summary>
    public void SlotsBar(HudPlayerBlock player, HudGlobals globals) =>
        SlotsBarDraw.Draw(this, _registry, _slotSink, player, globals);

    /// <summary>
    /// Rasterises the primitive packets of <c>func_8006BF44</c>. The <c>0xE1</c> texpage packet
    /// carries the drawing page in its colour word (<c>gEmitStatusSlotIcon</c> packs
    /// <c>(texture &amp; 0x9FF) | 0xE1000600</c>), so the sink latches it and uses it for every
    /// following <c>0x66</c> sprite; the sprite's own <see cref="SlotPacket.Clut"/> selects the
    /// palette. Sampling goes through <see cref="Vram.SampleRgb"/>, and only non-transparent texels
    /// are written, which is the PS1 rule that texel <c>0x0000</c> leaves the destination untouched
    /// (LevelScene's terrain path uses the same test).
    /// </summary>
    /// <remarks>
    /// The packet's own R/G/B is the highlight tint, not the sprite colour: retail turns it into a
    /// <c>0x66</c> SPRT that the GPU multiplies against the texels. Multiplying here is what makes
    /// the lit/unlit phases of <c>func_8006C080</c> visible, and the idle value 0x60/0x60/0x60 is
    /// exactly the 37.5% dimming the retail sprite shows. Without a VRAM (or with a page that has no
    /// texel at the sprite's UV) the sink falls back to the solid block the previous revision drew.
    /// </remarks>
    private sealed class SlotRasterSink : ISlotPacketSink
    {
        /// <summary>Texpage bits of a PS1 drawing-mode word (<c>tpage</c> field of a 0xE1 packet).</summary>
        private const uint TexpageMask = 0x9FF;

        private readonly InGameHud _owner;
        private readonly Vram? _vram;
        private ushort? _page;

        public SlotRasterSink(InGameHud owner, Vram? vram)
        {
            _owner = owner;
            _vram = vram;
        }

        public void Emit(SlotPacket packet)
        {
            if (packet.Code == 0xE1)
            {
                // func_8006BF44:64 packs the page into the packet's colour word, so the low 16 bits
                // of that word are the tpage the following sprite is sampled through.
                uint page = packet.R | ((uint)packet.G << 8) | ((uint)packet.B << 16);
                _page = (ushort)(page & TexpageMask);
                return;
            }
            if (packet.Code != 0x66) return;

            if (_vram is { } vram && _page is ushort tpage)
            {
                if (DrawSprite(vram, tpage, packet)) return;
            }
            _owner.Fill(packet.X, packet.Y, packet.W, packet.H, packet.R, packet.G, packet.B, opaque: true);
        }

        /// <summary>
        /// Textures one 16x16 sprite. Returns false when the page carries no opaque texel at the
        /// packet's UV, so the caller can fall back to the solid block.
        /// </summary>
        private bool DrawSprite(Vram vram, ushort tpage, SlotPacket packet)
        {
            // A UV outside the 256x256 page window wraps in the hardware, so a quick probe is enough
            // to tell "nothing there" from "a real icon".
            int written = 0;
            for (int row = 0; row < packet.H; row++)
            {
                for (int col = 0; col < packet.W; col++)
                {
                    var (r, g, b, transparent) =
                        vram.SampleRgb(tpage, packet.Clut, packet.U + col, packet.V + row);
                    if (transparent) continue;
                    // The 2D packet is modulated by its colour, like the SPRT the retail code emits:
                    // 0x80 is unity, 0x60 the dim idle grey, 0xC0 the lit phase - which can exceed 255
                    // and therefore has to be clamped instead of wrapping.
                    _owner.Put(packet.X + col, packet.Y + row,
                        Modulate(r, packet.R), Modulate(g, packet.G), Modulate(b, packet.B), opaque: true);
                    written++;
                }
            }
            return written > 0;
        }
    }

    /// <summary>
    /// The SPRT colour modulation of one channel the GPU applies to a textured primitive: the 8-bit
    /// texel times the 8-bit tint, with 0x80 as unity and the result clamped to 8 bits.
    /// </summary>
    private static int Modulate(int texel, int tint) => Math.Min(0xFF, (texel * tint) / 0x80);

    /// <inheritdoc/>
    public void TargetPass() { }

    /// <inheritdoc/>
    public void Markers() { }

    /// <summary>
    /// <c>func_8004EDC8</c> -&gt; <c>func_8005A9C4</c> (<see cref="RadarMarkers.DrawRadarMarkers"/>):
    /// when <see cref="HudGameBlock.Radar"/> is populated, rasterises the player's heading line
    /// (<c>func_8005A740</c>, <c>8005A9C4.c:111-112</c>), optional 2P partner bearing line
    /// (<c>8005A9C4.c:114-122</c>), and any active target triangles emitted from
    /// <see cref="HudPlayerBlock.RadarMarkers"/> via <see cref="DrawRadarTriangle"/>.
    /// </summary>
    public void Markers(HudGameBlock game, HudSession session, HudGlobals globals)
    {
        if (game.Radar is not { } reference) return;

        var result = RadarMarkers.DrawRadarMarkers(
            reference,
            game.Player.ValueC1,
            globals.FrameTime,
            game.Player.RadarMarkers,
            globals.PlayerCount,
            session.Mode,
            game.Partner);

        // 8005A9C4.c:111-112 - heading indicator via func_8005A740 (LINE_F2, code 0x40808080).
        DrawRadarLine(result.HeadingLine);

        if (result.OtherPlayerBearingLine is { } otherLine)
            DrawRadarLine(otherLine);

        for (int i = 0; i < result.Triangles.Count; i++)
            DrawRadarTriangle(result.Triangles[i]);
    }

    /// <inheritdoc/>
    public void RadarPacket(RadarHudPacket packet)
    {
        static short Low(uint word) => unchecked((short)word);
        static short High(uint word) => unchecked((short)(word >> 16));

        uint code = packet.Command >> 24;
        int r = (byte)packet.Command, g = (byte)(packet.Command >> 8), b = (byte)(packet.Command >> 16);
        short x = Low(packet.Word2), y = High(packet.Word2);
        short x1 = Low(packet.Word3), y1 = High(packet.Word3);
        short x2 = Low(packet.Word4), y2 = High(packet.Word4);
        switch (code)
        {
            case 0xE1:
                _radarPage = (ushort)(packet.Command & 0x9FF);
                break;
            case 0x60:
            case 0x62:
                Fill(x, y, x1, y1, r, g, b, opaque: code == 0x60);
                break;
            case 0x66 when _vram is { } vram:
                var sampler = vram.Sampler(_radarPage, (ushort)y1);
                for (int dy = 0; dy < y2; dy++)
                for (int dx = 0; dx < x2; dx++)
                {
                    ushort texel = sampler.Sample((byte)x1 + dx, (byte)(x1 >> 8) + dy);
                    if (texel == 0) continue;
                    var (tr, tg, tb, _) = Vram.Abgr1555ToRgb(texel);
                    Put(x + dx, y + dy, Math.Min(255, tr * r / 128), Math.Min(255, tg * g / 128),
                        Math.Min(255, tb * b / 128), opaque: (texel & 0x8000) == 0);
                }
                break;
            case 0x42:
                DrawRadarLine(new RadarLinePacket(packet.Tag, packet.Command, x, y, x1, y1));
                break;
            case 0x20:
            case 0x28:
                DrawRadarTriangle(new RadarTrianglePacket(packet.Tag, packet.Command, x, y, x1, y1, x2, y2));
                if (code == 0x28)
                    DrawRadarTriangle(new RadarTrianglePacket(packet.Tag, packet.Command,
                        x1, y1, x2, y2, Low(packet.Word5), High(packet.Word5)));
                break;
        }
    }

    /// <summary>
    /// Rasterises one flat <c>LINE_F2</c> packet from <see cref="RadarMarkers.EmitAngledLine"/>
    /// (<c>func_8005A740</c>, <c>8005A740.c:41-58</c>) into the 320x240 RGB frame using <see cref="Put"/>.
    /// </summary>
    public void DrawRadarLine(RadarLinePacket packet)
    {
        int x0 = packet.X0, y0 = packet.Y0;
        int x1 = packet.X1, y1 = packet.Y1;
        bool opaque = (packet.GpuCode & 0x02) == 0;
        int r = packet.R, g = packet.G, b = packet.B;

        int dx = Math.Abs(x1 - x0);
        int dy = -Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;

        while (true)
        {
            Put(x0, y0, r, g, b, opaque);
            if (x0 == x1 && y0 == y1) break;
            int e2 = err * 2;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    /// <summary>
    /// Rasterises one flat-shaded <c>POLY_F3</c> packet from <see cref="RadarMarkers.EmitRadarTriangle"/>
    /// (<c>func_8005A828</c>) into the 320x240 RGB frame using <see cref="Put"/>.
    /// </summary>
    /// <remarks>
    /// Handles both clockwise and counter-clockwise vertex windings and respects the PS1
    /// semi-transparency bit (<c>0x02</c>) in <see cref="RadarTrianglePacket.GpuCode"/>.
    /// </remarks>
    public void DrawRadarTriangle(RadarTrianglePacket packet)
    {
        int x0 = packet.X0, y0 = packet.Y0;
        int x1 = packet.X1, y1 = packet.Y1;
        int x2 = packet.X2, y2 = packet.Y2;

        // The draw area in the HUD's own coordinates; Put adds the draw offset.
        int minX = Math.Max(_viewport.ClipX0 - _viewport.OffsetX, Math.Min(x0, Math.Min(x1, x2)));
        int maxX = Math.Min(_viewport.ClipX1 - _viewport.OffsetX - 1, Math.Max(x0, Math.Max(x1, x2)));
        int minY = Math.Max(0, Math.Min(y0, Math.Min(y1, y2)));
        int maxY = Math.Min(LevelScene.Height - 1, Math.Max(y0, Math.Max(y1, y2)));

        bool opaque = (packet.GpuCode & 0x02) == 0;
        int r = packet.R, g = packet.G, b = packet.B;

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                long e0 = (long)(x1 - x0) * (y - y0) - (long)(y1 - y0) * (x - x0);
                long e1 = (long)(x2 - x1) * (y - y1) - (long)(y2 - y1) * (x - x1);
                long e2 = (long)(x0 - x2) * (y - y2) - (long)(y0 - y2) * (x - x2);
                if ((e0 >= 0 && e1 >= 0 && e2 >= 0) || (e0 <= 0 && e1 <= 0 && e2 <= 0))
                    Put(x, y, r, g, b, opaque);
            }
        }
    }

    /// <inheritdoc/>
    public void Bar(int x, int y, int intensity, int p3, int p4, int p5, int flag)
    {
        var plate = HudMath.BarBackdrop(x, y);
        Fill(plate.X, plate.Y, plate.W, plate.H, PlateColour.R, PlateColour.G, PlateColour.B, opaque: false);

        // func_80047BE8 (80047BE8.c:18,78-79) reads D_8009FAA4 as u8 (lbu) and checks v >= 0x80,
        // which is equivalent to bit 0x80 being set regardless of upper frame-clock bits.
        var (top, bottom) = HudMath.BarColours(p3, p4, p5, flag != 0 && (_frameTime & 0x80) != 0);
        var (left, right) = HudMath.BarQuads(x, y, intensity, top, bottom);
        Quad(left);
        Quad(right);

        foreach (var tick in HudMath.BarTicks(x, y))
            Fill(tick.X, tick.Y, tick.W, tick.H, TickColour.R, TickColour.G, TickColour.B, opaque: true);
    }

    /// <inheritdoc/>
    public void Rect(uint colour, int x, int y, int w, int h, int blend)
    {
        // func_8001C214 halves all four coordinates with an arithmetic shift (it rounds towards
        // minus infinity, unlike a division) and widens the 15-bit colour word.
        var rgb = HudMath.Expand15(colour);
        Fill(Halve(x), Halve(y), Halve(w), Halve(h), rgb.R, rgb.G, rgb.B, opaque: blend == 0);
    }

    /// <inheritdoc/>
    public void Text(string text, int x, int y, int colour)
    {
        // func_80049100 (gDrawAlignedString.c:46-49): a string is dropped entirely when no font bank
        // is loaded, and the texpage packet it emits only latches the page the glyph sprites sample.
        if (_font is null || _vram is null || string.IsNullOrEmpty(text)) return;
        int pen = x;
        foreach (char character in text)
        {
            int code = (byte)character;
            if (code == 0) break;                                       // NUL terminates
            // The C compares the u32 `character - 10` against 0x16, so bytes 1..9 wrap and fall through
            // to the glyph emitter instead of switching the colour.
            if ((uint)(code - 10) < 0x16)
            {
                colour = code - 10;                                     // :56-58: bytes 10..0x1F set the colour
                continue;
            }
            pen += EmitGlyph(code, pen, y, colour);
        }
    }

    /// <inheritdoc/>
    public int TextWidth(string text) => MeasureTextWidth(_font, text);

    /// <summary>
    /// <c>func_80049340</c> (gMeasureTextWidthPx.c:38-55) over <paramref name="font"/>: bytes below 0x20
    /// are skipped, the per-glyph advances are summed with their sign and the total is returned
    /// doubled. Zero without a bank (<c>D_8009F35C == 0</c>), which is also what a HUD whose mission
    /// carries no font reports.
    /// </summary>
    public static int MeasureTextWidth(HudFont? font, string text)
    {
        if (font is null || string.IsNullOrEmpty(text)) return 0;
        int total = 0;
        foreach (char character in text)
        {
            int code = (byte)character;
            if (code == 0) break;
            if (code >= 0x20) total += font.Lookup((byte)code).Advance;
        }
        return total * 2;
    }

    /// <summary>
    /// <c>gEmitFontGlyphSprite</c> (<c>func_80048F98</c>): looks the character up in the loaded bank,
    /// draws its textured rectangle at <c>(x + offsetX, y + offsetY)</c> and returns the signed advance
    /// the string loop adds to the pen.
    /// </summary>
    private int EmitGlyph(int character, int x, int y, int colour)
    {
        var glyph = _font!.Lookup((byte)character);                      // func_800489C8 via 80048F98.c:133
        var (r, g, b) = TextColour(colour);                              // D_8009AAE0[colour], :137-146
        int left = x + glyph.OffsetX;                                    // :156-159 (signed bytes)
        int top = y + glyph.OffsetY;
        for (int row = 0; row < glyph.Height; row++)
        {
            for (int col = 0; col < glyph.Width; col++)
            {
                // SPRT 0x64 through the bank's page and CLUT; texel 0x0000 leaves the frame untouched.
                var (tr, tg, tb, transparent) = _vram!.SampleRgb(_font.Texpage, HudFont.Clut,
                    glyph.U + col, glyph.V + HudFont.BankVramY + row);
                if (transparent) continue;
                Put(left + col, top + row, Modulate(tr, r), Modulate(tg, g), Modulate(tb, b), opaque: true);
            }
        }
        return glyph.Advance;
    }

    /// <summary>Gouraud quad with bilinear corner colours, clipped to the frame.</summary>
    private void Quad(HudMath.BarQuad quad)
    {
        int width = quad.X1 - quad.X0;
        int height = quad.Y1 - quad.Y0;
        if (width <= 0 || height <= 0) return;
        for (int row = 0; row < height; row++)
        {
            // v = 0 on the top edge, 256 on the bottom one; the +128 samples the pixel centre.
            int v = height == 1 ? 0 : (row * 256 + 128) / height;
            for (int col = 0; col < width; col++)
            {
                int u = (col * 256 + 128) / width;
                int r = Lerp2(quad.TopLeft.R, quad.TopRight.R, quad.BottomLeft.R, quad.BottomRight.R, u, v);
                int g = Lerp2(quad.TopLeft.G, quad.TopRight.G, quad.BottomLeft.G, quad.BottomRight.G, u, v);
                int b = Lerp2(quad.TopLeft.B, quad.TopRight.B, quad.BottomLeft.B, quad.BottomRight.B, u, v);
                Put(quad.X0 + col, quad.Y0 + row, r, g, b, opaque: true);
            }
        }
    }

    /// <summary>func_8001C214 half: an arithmetic shift, so negative coordinates round down.</summary>
    private static int Halve(int value) => value >> 1;

    private static int Lerp2(int topLeft, int topRight, int bottomLeft, int bottomRight, int u, int v)
    {
        int top = (topLeft * (256 - u) + topRight * u) >> 8;
        int bottom = (bottomLeft * (256 - u) + bottomRight * u) >> 8;
        return (top * (256 - v) + bottom * v) >> 8;
    }

    private void Fill(int x, int y, int width, int height, int r, int g, int b, bool opaque)
    {
        for (int row = 0; row < height; row++)
            for (int col = 0; col < width; col++)
                Put(x + col, y + row, r, g, b, opaque);
    }

    private void Put(int x, int y, int r, int g, int b, bool opaque)
    {
        // Sub-screen draw offset and draw area; the solo viewport is offset 0 over [0, 0x140).
        x += _viewport.OffsetX;
        if (x < _viewport.ClipX0 || x >= _viewport.ClipX1 || (uint)y >= LevelScene.Height) return;
        if (_layer)
        {
            PutLayer((y * LevelScene.Width + x) * 4, r, g, b, opaque);
            return;
        }
        int offset = (y * LevelScene.Width + x) * 3;
        if (opaque)
        {
            _rgb[offset] = (byte)r;
            _rgb[offset + 1] = (byte)g;
            _rgb[offset + 2] = (byte)b;
            return;
        }
        // Retail blend mode 1: half destination plus half source.
        _rgb[offset] = (byte)((_rgb[offset] + r) / 2);
        _rgb[offset + 1] = (byte)((_rgb[offset + 1] + g) / 2);
        _rgb[offset + 2] = (byte)((_rgb[offset + 2] + b) / 2);
    }

    /// <summary>
    /// <see cref="Put"/> into an overlay layer (<see cref="LayerBytes"/>). The frame below shows
    /// through by <c>(255 - alpha) / 255</c>: an opaque write hides it, and blend mode 1's half/half
    /// average halves both the layer colour and that share, exactly as it halves the frame pixel.
    /// </summary>
    private void PutLayer(int offset, int r, int g, int b, bool opaque)
    {
        if (opaque)
        {
            _rgb[offset] = (byte)r;
            _rgb[offset + 1] = (byte)g;
            _rgb[offset + 2] = (byte)b;
            _rgb[offset + 3] = 0xFF;
            return;
        }
        _rgb[offset] = (byte)((_rgb[offset] + r) / 2);
        _rgb[offset + 1] = (byte)((_rgb[offset + 1] + g) / 2);
        _rgb[offset + 2] = (byte)((_rgb[offset + 2] + b) / 2);
        _rgb[offset + 3] = (byte)(0xFF - (0xFF - _rgb[offset + 3]) / 2);
    }

    /// <summary>
    /// The retail text palette <c>D_8009AAE0</c>: 20 words of 15-bit colour, read out of
    /// <c>SLUS_007.39</c> at file offset <c>0x8B2E0</c> (<c>0x8009AAE0 - 0x80010000 + 0x800</c>).
    /// <c>gSetTextPaletteEntry</c> (<c>func_800493C0</c>) writes one entry as
    /// <c>(blue &lt;&lt; 10) | (green &lt;&lt; 5) | red</c>, and <c>gEmitFontGlyphSprite</c>
    /// (<c>func_80048F98</c>, 80048F98.c:137-146) turns the selected word into the sprite colour:
    /// <c>R = (w &gt;&gt; 8) &amp; 0x7C</c>, <c>G = (w &gt;&gt; 3) &amp; 0x7C</c>,
    /// <c>B = (w &amp; 0x1F) &lt;&lt; 2</c>.
    /// </summary>
    private static readonly ushort[] TextPalette =
    {
        0x0000, 0x7E10, 0x2BEA, 0x421F, 0x4210, 0x7C00, 0x03E0, 0x211F, 0x7FFF, 0x7FE0,
        0x7C1F, 0x03FF, 0x6200, 0x5014, 0x0294, 0x3638, 0x331F, 0x7FFF, 0x7FFF, 0x7FFF,
    };

    /// <summary>
    /// The sprite colour of text colour <paramref name="index"/>, i.e. the
    /// <c>D_8009AAE0[index]</c> word split the way <c>gEmitFontGlyphSprite</c> splits it. The HUD only
    /// passes indices 0..0x15 (<c>gDrawAlignedString.c:57</c>: <c>character - 10</c>), and the words past
    /// the 20-entry table are zero, so an index above 0x13 is black.
    /// </summary>
    public static (int R, int G, int B) TextColour(int index)
    {
        int word = (uint)index < TextPalette.Length ? TextPalette[index] : 0;
        return ((word >> 8) & 0x7C, (word >> 3) & 0x7C, (word & 0x1F) << 2);
    }
}
