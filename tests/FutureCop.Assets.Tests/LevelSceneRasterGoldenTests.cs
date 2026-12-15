using System.Buffers.Binary;
using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Pixel-level regression tests for <see cref="LevelScene.Rgb"/> and its software triangle
/// rasterizer (<see cref="LevelScene.Tri"/> / <see cref="LevelScene.FlatFace"/>), plus scratch
/// projection bounds (<see cref="LevelScene.QueueModel"/>). The SHA-256 digests pin the default
/// render at spawn and after a deterministic 120-frame replay.
///
/// Todo 239 runs each replay twice. orbit=true restores just the pre-239 yaw source and
/// retains the historical pins below. The chase pins come from 9be8b91 with the caller yaw
/// set to -A (CONFT 0/117, OVMP 1024/1178 steps at frames 0/120). This changes the entire
/// projection, including tile overlap (43 changed CONFT pixels) and UV coverage (2721 in OVMP).
///
/// The historical pixel counts below refer to the orbit control.
/// The diagnostic switches isolate the parent baselines. With the two todo-50 render passes
/// (type-0x60 scene props and type-11 signs) hidden, CONFT reproduces PR #27; the trigger overlay
/// stays off. Those passes change 2,076 CONFT pixels at spawn and 8,886 at frame 120, and no OVMP
/// pixels in this replay. The independent pad-sign probe checks the signs in close-up.
///
/// Freezing the 3DTA texture flipbooks instead reproduces the integration baselines: frame 0
/// is unchanged, while at frame 120 the mech light bar changes 10 pixels in CONFT at (151,104)
/// through (155,106), and 35 in OVMP at (156,105) through (164,113). The light submodel swaps two
/// 3DTL UV pairs every 35 and 60 retail ticks (func_800136C8:155-172, func_80012E48:66-73).
///
/// With flipbooks frozen, switching off ABR blending pins its independent contribution
/// (func_80015F38:73, tpage bits 5..6). Without the todo-50 passes, the original CONFT blend delta
/// is 14 pixels in an 8x5 box at spawn and none at frame 120. In OVMP it is 83 at spawn and 77
/// at frame 120. The unit-heading and other simulation changes stay active in all probes.
///
/// The frame-120 hashes were re-pinned for todos 83/84: the replay fires the beam weapon, and the
/// live muzzle/impact effect markers (LevelScene.DrawWeaponEffectMarkers) plus the beam quads
/// (QueueBeamGeometry) now change pixels at frame 120 - 176 pixels in a 23x30 box around the mech
/// in CONFT, 216 in a 35x49 box in OVMP. Verified by clearing LevelWeapons.EffectSpawns and
/// BeamPrimitives before the final Render, which reproduces the previous hashes exactly; frame 0
/// is untouched (no effects are live at spawn).
///
/// The seven CONFT frame-120 hashes were re-pinned for todo 180: the replay's beam impacts spawn the
/// shipped kind-0x5E emitters (bank 1, column 0x15), and their particles are drawn as point tiles
/// (gDrawObjectPointTiles, func_80044260): 66 opaque 1x1 tiles, 43 changed pixels (48 since todo 246). The
/// ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone theory pins both the old
/// and the new hash of every configuration: suppressing only the tile raster gives back the old one.
/// The OVMP frame-120 hashes and every frame-0 hash pass unchanged with the emitters on.
///
/// The seven CONFT frame-120 hashes were re-pinned again for todo 246: the level draws every
/// func_80019668 value from one primary stream, so the emitter particles of the beam impacts take
/// their draws behind the load, Sky Captain, map-zone and Cfun-timer draws of the same stream. A
/// per-draw probe of this replay puts every draw in its retail phase (gStepGameplayFrameTime.c:112,
/// gRunSoloSessionFrame.c:180-212) and chain order. The tile-free digests (the pre-todo-180 column of
/// the point-tile theory) and every frame-0 digest are unchanged, the 66 tiles stay, and 48 pixels
/// change instead of 43. Restoring one generator per consumer gives back every previous digest.
///
/// The three OVMP frame-120 hashes were re-pinned for todo 241: obj+0x92/+0x93 now carry the spawn
/// record's tACT+0x22/+0x23 (<c>gInitEntityBase.c:116-117</c>), and the spawned-unit pass applies
/// them (func_8002ACB4). The replay has 11 live Csac units of OVMP whose records carry a non-zero
/// +0x23. The attribution test below zeroes those 11 seeds, reproduces the previous OVMP frame-120
/// digest 7665BA1D... byte for byte, and splits the whole 5850-pixel delta onto the units; frame 0
/// draws none of them, so its hash is untouched.
///
/// The three OVMP orbit frame-0 hashes were re-pinned for todo 250: the type-0x24 outpost pair now
/// draws the platform on the child part's vertex 0 under the tACT +0x38 heading instead of both
/// models unrotated at the record origin (<c>gInitObjectFromDef.c:364-369,385-386</c>). Frame 0 of
/// this replay sees exactly one outpost - OVMP record 270 at the left edge, old platform footprint
/// x -27..2, y 2..20, new one x -35..-3, y -16..20 - and 23 pixels change inside that old
/// footprint; the other 31 outposts project outside the frame. The 120-frame hashes are unchanged
/// because the moved platform leaves no pixel of the replay frame, and so is the 5850-pixel
/// UV-seed delta. The chase projection (orbit=false) never saw record 270 and keeps its pins.
/// </summary>
public class LevelSceneRasterGoldenTests
{
    private const uint KeyEnter = 36, KeyRight = 114, KeyDown = 116;
    private const double FrameDt = 1.0 / 60.0;
    private const int ReplayFrames = 120;

    private static string ResolveFrontEnd()
    {
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc not found.");
        return Path.Combine(disc, "CW", "FE.MIS");
    }

    /// <summary>
    /// Opens the level the golden tests hash: menu down/down, three confirms, then <paramref name="zone"/>
    /// rights on the level selector and two confirms.
    /// </summary>
    private static (MenuFlow Flow, LevelScene Level) OpenLevel(int zone, string expectedMission)
    {
        var flow = new MenuFlow(ResolveFrontEnd(), SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        for (int i = 0; i < zone; i++) flow.HandleKey(KeyRight);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(expectedMission, Path.GetFileName(level.MissionPath));
        return (flow, level);
    }

    /// <summary>Steps the deterministic 120-frame play input over an opened level.</summary>
    private static void Replay(MenuFlow flow)
    {
        for (int f = 0; f < ReplayFrames; f++)
            flow.Advance(FrameDt, PlayButtonsForFrame(f), AnalogPad.Digital);
    }

    private static PadButtons PlayButtonsForFrame(int frame)
    {
        PadButtons b = PadButtons.Up;
        int cycle = frame % 120;
        if (cycle is >= 30 and < 60) b |= PadButtons.Right;
        else if (cycle is >= 90 and < 120) b |= PadButtons.Left;
        if ((frame % 40) < 12) b |= PadButtons.Square;
        return b;
    }

    private static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data));

    private static uint PackXy(int x, int y) =>
        ((uint)(ushort)(short)y << 16) | (ushort)(short)x;

    private static uint PackUv(int u, int v) =>
        (uint)((u & 0xFF) | ((v & 0xFF) << 8));

    private static ushort Abgr1555(int r5, int g5, int b5, bool stp = false) =>
        (ushort)((stp ? 0x8000 : 0) | ((b5 & 0x1F) << 10) | ((g5 & 0x1F) << 5) | (r5 & 0x1F));

    private static byte Expand5(int c5) =>
        (byte)((c5 << 3) | (c5 >> 2));

    private static ushort PackTpage(int pageXSlot, int pageYBit, int abr, int depthBits) =>
        (ushort)((pageXSlot & 0x0F) | ((pageYBit & 1) << 4) | ((abr & 3) << 5) | ((depthBits & 3) << 7));

    private static ushort PackClut(int clutXSlot, int clutY) =>
        (ushort)((clutXSlot & 0x3F) | ((clutY & 0x1FF) << 6));

    private static void WriteVram(Vram vram, int x, int y, params ushort[] cells)
    {
        var bytes = new byte[cells.Length * 2];
        for (int i = 0; i < cells.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2, 2), cells[i]);
        vram.LoadRect(x, y, cells.Length, 1, bytes);
    }

    private static (byte R, byte G, byte B) Pixel(byte[] rgb, int x, int y)
    {
        int o = (y * LevelScene.Width + x) * 3;
        return (rgb[o], rgb[o + 1], rgb[o + 2]);
    }

    private static void FillRgb(byte[] rgb, byte r, byte g, byte b)
    {
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = r;
            rgb[i + 1] = g;
            rgb[i + 2] = b;
        }
    }

    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "F4739454351EBE74C559CECC88884C15B689243261B0D94A915BC4B0B8CCE44A",
        "A88271B53FC794A91E35DC1E485B7C35758632C9B436A97E6D6187A4CA2602EB")]
    [InlineData(false, 0, "CONFT.MIS",
        "DCA443D1795D3F2DE3DA2CE735BCB3B6390614BD4ACFDFE99B57D17AEB869254",
        "B3DCD13DBEB3E099D97D9A129F7FFF3EDF1AC5F393F69A4D8061CF16CE1A0063")]
    [InlineData(true, 3, "OVMP.MIS",
        "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329",
        "8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B")]
    [InlineData(false, 3, "OVMP.MIS",
        "C17A83F992435C9CF0B1CE8A504B40448FFFD81586E7BD7BF245E3451CA61CB0",
        "453C4898EDC393498757A03F797E446687D60C249568C0827BD4093C0DFA8659")]
    public void LevelSceneRgbMatchesBaselineSha256AcrossDeterministicPlay(
        bool orbit, int zone, string expectedMission, string expectedFrame0Hash, string expectedFrameNHash)
    {
        var (flow, level) = OpenLevel(zone, expectedMission);
        level.UseOrbitYawForTests = orbit;

        level.Render(flow.Camera);
        string frame0Hash = Sha256Hex(level.Rgb);

        Replay(flow);

        level.Render(flow.Camera);
        string frameNHash = Sha256Hex(level.Rgb);

        Assert.Equal(expectedFrame0Hash, frame0Hash);
        Assert.True(expectedFrameNHash == frameNHash, $"Frame 120: expected {expectedFrameNHash}, got {frameNHash}");
    }

    /// <summary>
    /// Disabling just the flipbooks reproduces the integration parent's default frames.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "F4739454351EBE74C559CECC88884C15B689243261B0D94A915BC4B0B8CCE44A",
        "A2A95C5C8F964439183E375C7B0BFA84D079B8AEA05478B77BE227EE33175A8D")]
    [InlineData(false, 0, "CONFT.MIS",
        "DCA443D1795D3F2DE3DA2CE735BCB3B6390614BD4ACFDFE99B57D17AEB869254",
        "2BA9E0685D6096CB0B3938B35684E180A1F64D78CA3AB3F5E0824C6886C79D1E")]
    [InlineData(true, 3, "OVMP.MIS",
        "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329",
        "151F030EEF3071ACE504ADBD42286CAD33A79391EC3D3B18109F2F8816751EBA")]
    [InlineData(false, 3, "OVMP.MIS",
        "C17A83F992435C9CF0B1CE8A504B40448FFFD81586E7BD7BF245E3451CA61CB0",
        "453C4898EDC393498757A03F797E446687D60C249568C0827BD4093C0DFA8659")]
    public void WithoutTextureAnimationsTheSameReplayReproducesTheIntegrationDigests(
        bool orbit, int zone, string expectedMission, string expectedFrame0Hash, string expectedFrameNHash)
    {
        var (flow, level) = OpenLevel(zone, expectedMission);
        level.UseOrbitYawForTests = orbit;
        level.TextureAnimationsDisabled = true;

        level.Render(flow.Camera);
        Assert.Equal(expectedFrame0Hash, Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);
        Assert.Equal(expectedFrameNHash, Sha256Hex(level.Rgb));
    }

    /// <summary>
    /// With flipbooks held on their on-disc frame, disabling ABR blending reproduces the
    /// integration parent's blend-off hashes, including the pre-blend OVMP hashes of aa1d386.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "52B29872CC95AA27A3E51A38FEEC91B333CF0CF921ABCFE5241569614B065342",
        "7A9494591391CA5F99C05BCE9CB5F02E28BE6A2E7DC75B843E5AE751F0F3614A")]
    [InlineData(false, 0, "CONFT.MIS",
        "B178063AD528825B2740DCCFFCB9351BB92521CE8937EF9B0DA667848B2F2143",
        "295B210ACA2A6B143597278F1D7C8D9438494B7568B2DF1A507700CEBE16DE79")]
    [InlineData(true, 3, "OVMP.MIS",
        "2810450C6AD4157EE50A7634D0FC5468DD5024B1A98B4290C797D98EFB622B1B",
        "7BF2F5AD20A16271EF11A63865902F9454BB7571E6B7E119C8E03ABDED69215F")]
    [InlineData(false, 3, "OVMP.MIS",
        "37802197787FFDF16FC4EA1543FCAE158181E3642D4BE63B8D66CFFF8742FE01",
        "84FED0F345229156CE29827B5AFE7285FE38E01FEF6CC5E65DAACB03D709BB6F")]
    public void WithoutTheSemiBlendTheSameReplayReproducesThePreBlendDigests(
        bool orbit, int zone, string expectedMission, string expectedFrame0Hash, string expectedFrameNHash)
    {
        var (flow, level) = OpenLevel(zone, expectedMission);
        level.UseOrbitYawForTests = orbit;
        level.SemiBlendDisabled = true;
        level.TextureAnimationsDisabled = true;

        level.Render(flow.Camera);
        Assert.Equal(expectedFrame0Hash, Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);
        string frameNHash = Sha256Hex(level.Rgb);
        Assert.True(expectedFrameNHash == frameNHash, $"Frame 120: expected {expectedFrameNHash}, got {frameNHash}");
    }

    /// <summary>
    /// Todo 241 re-pinned the OVMP frame-120 digests: obj+0x92/+0x93 now hold the spawn record's
    /// tACT+0x22/+0x23 on every base spawn (<c>gInitEntityBase.c:116-117</c>), and the spawned-unit
    /// pass applies them through func_8002ACB4. The 120-frame replay has 19 live entities of
    /// OVMP whose records carry a non-zero +0x23: eight type-8 at 0x1800, the type-5 id 77 and two
    /// type-9s at 0x4C00, plus the eight type-11 bases each type-8 record spawns (todo 251,
    /// <c>gInitObjectFromDef.c:280-301</c>) - the base comes from the same tACT block
    /// (<c>:285</c> <c>def.state = st</c>), so <c>:116-117</c> seeds it with its unit's 0x1800.
    /// Frame 0 draws none of them, so its digest is unchanged. Zeroing those 19 seeds reproduces
    /// the unseeded digest (pre-todo-241 for orbit). The entity deltas cover the whole delta
    /// (5850 orbit, 2721 chase) and only a base and its own unit share three pixels, so nothing
    /// else moved.
    /// </summary>
    [ConftTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOvpmpFrame120DigestDeltaIsTheUvOffsetSpawnSeedOfTheLiveCsacUnitsAlone(bool orbit)
    {
        var (flow, level) = OpenLevel(3, "OVMP.MIS");
        level.UseOrbitYawForTests = orbit;
        level.Render(flow.Camera);
        Assert.Equal(orbit ? "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329"
            : "C17A83F992435C9CF0B1CE8A504B40448FFFD81586E7BD7BF245E3451CA61CB0",
            Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);
        Assert.Equal(orbit ? "8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B"
            : "453C4898EDC393498757A03F797E446687D60C249568C0827BD4093C0DFA8659",
            Sha256Hex(level.Rgb));
        byte[] seeded = (byte[])level.Rgb.Clone();

        var units = level.Entities!.Units.Where(u => u.ModelUvOffset != 0)
            .Select(u => (Unit: u, Uv: u.ModelUvOffset)).ToList();
        // Census per family. gInitObjectFromDef.c:280-301 spawns one type-11 base per type-8 record
        // on the unit's own tACT block (:285 def.state = st, :297 gSpawnQueuedEntity), and
        // gInitEntityBase.c:116-117 copies +0x22/+0x23 into obj+0x92/+0x93 for both, so each base
        // repeats its unit's 0x1800 seed as its own entity; gGetEntityHandlerForType.c:72-73 routes
        // dispatch type 11 to gHandleType11EntityMessages. The type-5 id 77 and the two type-9s keep
        // the 0x4C00 seed of their records.
        Assert.Equal(19, units.Count);
        Assert.Equal(8, units.Count(u => u.Unit.DispatchType == 8 && u.Uv == 0x1800));
        Assert.Equal(8, units.Count(u => u.Unit.DispatchType == 11 && u.Uv == 0x1800));
        Assert.Single(units, u => u.Unit.DispatchType == 5 && u.Uv == 0x4C00);
        Assert.Equal(2, units.Count(u => u.Unit.DispatchType == 9 && u.Uv == 0x4C00));
        Assert.All(units, u => Assert.Equal(0, u.Unit.Uv92));

        foreach (var (unit, _) in units)
        {
            unit.Uv92 = 0;
            unit.Uv93 = 0;
        }
        level.Render(flow.Camera);
        // The unseeded frame in each projection (orbit: before todo 241).
        Assert.Equal(orbit ? "7665BA1DC072B1AA4577143E8DDDF9FF93D03007B72745AADAC6CC12D5AC1E72"
            : "1B05ED71973ECC892986F8249D0C29F288965B0EB22B16CB07C80074A74EF88C",
            Sha256Hex(level.Rgb));
        byte[] zeroed = (byte[])level.Rgb.Clone();
        var whole = ChangedPixels(seeded, zeroed);
        Assert.Equal(orbit ? 5850 : 2721, whole.Count);

        var union = new HashSet<int>();
        var owner = new Dictionary<int, int>();
        for (int index = 0; index < units.Count; index++)
        {
            var (unit, uv) = units[index];
            unit.Uv92 = (byte)uv;
            unit.Uv93 = (byte)(uv >> 8);
            level.Render(flow.Camera);
            var mine = ChangedPixels(level.Rgb, zeroed);
            Assert.Subset(whole, mine);
            foreach (var pixel in mine)
            {
                if (!owner.TryGetValue(pixel, out int first))
                {
                    owner[pixel] = index;
                    continue;
                }
                // A type-11 base and its own type-8 unit stand at the same spot (gInitObjectFromDef.c:295-296
                // copies the record's +0x14 into the base's spawn word), so a seeded texel that samples
                // an empty one uncovers the surface underneath: three pixels of the orbit projection
                // flip under either seed. Every other pixel belongs to one entity.
                var other = units[first].Unit;
                Assert.True(
                    ((unit.DispatchType == 8 && other.DispatchType == 11)
                        || (unit.DispatchType == 11 && other.DispatchType == 8))
                    && unit.RecordId == other.RecordId,
                    $"pixel {pixel} is shared by type{other.DispatchType} id{other.RecordId} and type{unit.DispatchType} id{unit.RecordId}");
            }
            union.UnionWith(mine);
            unit.Uv92 = 0;
            unit.Uv93 = 0;
        }
        Assert.Equal(whole.Count, union.Count);
        Assert.True(union.SetEquals(whole));
    }

    /// <summary>Indices of the pixels that differ between two RGB buffers.</summary>
    private static HashSet<int> ChangedPixels(byte[] a, byte[] b)
    {
        var changed = new HashSet<int>();
        for (int i = 0; i < a.Length; i += 3)
        {
            if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2])
                changed.Add(i / 3);
        }
        return changed;
    }

    /// <summary>
    /// With neither todo-50 pass drawn, CONFT reproduces PR #27, or the pre-flipbook baseline
    /// with animations also disabled. Cact 12's load action makes the Cfun turret timers fire on
    /// their retail ticks (<c>gCreateModuleAssetFromHeader.c:77-83</c>), so frame 120 now holds
    /// the spawned turrets and the two pinned hashes differ by the semi-blend pass.
    /// </summary>
    [ConftTheory]
    [InlineData(true, false,
        "4FB35999D481382C4290BD66C012BCD7A680AD9D2C6D0BD5EC733899EAA58641",
        "DAD991B2DEEA1C19A797CD4C1EFD6174ADE9562682446E9859EEDC08A2F0B018")]
    [InlineData(false, false,
        "5FB8F3AF0B2253DF1309E86C9C21C5E6303EB6D498EB4EA1DD94130FBFCE0E0B",
        "8D7E98EFC6AAADE548E3C3C89301412F36787D6EA678E1A76703D9E5438E7303")]
    [InlineData(true, true,
        "AAF1F45A056BC9DE875AC1C91B7CF9B3755495F5225577E9D10F51316C05FD0E",
        "6B955BE4A306CDA3891876C752EDF4AE1DC99F5C60FF379AD1C43C99D69E298A")]
    [InlineData(false, true,
        "DBAF10885B6085C91F2525C21B7C2779FC30ACAE8A0FC788DAE05675FCB6DD59",
        "2EF345A26CD29F202349B9AB9B3B44A112255F37EAAC932C99B7FCAA656C3C56")]
    public void WithoutTheScenePropsAndTerrainSignsTheConftFrameIsThePreTodo50Frame(
        bool orbit, bool freezeFlipbooks, string expectedFrameNHash, string expectedBlendOnFrameNHash)
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        level.UseOrbitYawForTests = orbit;
        Assert.Equal(89, level.ObjectRegistry.SceneProps.Count);
        level.ScenePropsDisabled = true;
        level.TerrainSignsDisabled = true;
        level.TextureAnimationsDisabled = freezeFlipbooks;

        level.Render(flow.Camera);
        Assert.Equal(0, level.ScenePropPrimitives);
        Assert.Equal(0, level.VisibleSceneProps);
        Assert.Equal(0, level.PadMarkerLines);
        Assert.Equal(orbit ? "C8ACDF087AFC8E7F674E6155004BB027C5D9696D30436D41C79661A2449AB324"
            : "4BFA35734C21FF2D106E75184D6F38F917991304A3CDA94CF7E4F6331FCB1743",
            Sha256Hex(level.Rgb));

        level.SemiBlendDisabled = true;
        level.Render(flow.Camera);
        Assert.Equal(orbit ? "D756CAE99866A944B67649D9DB0F61DA0AE591A0E967AFFEA8BBFC450ECE0452"
            : "4BFA35734C21FF2D106E75184D6F38F917991304A3CDA94CF7E4F6331FCB1743",
            Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);
        Assert.Equal(expectedFrameNHash, Sha256Hex(level.Rgb));

        // At frame 120 the Cfun T27/T28/T29 spawns are on screen (16 turrets at the default
        // camera), so the semi-blend pass now changes pixels; both hashes are pinned exactly.
        level.SemiBlendDisabled = false;
        level.Render(flow.Camera);
        Assert.Equal(expectedBlendOnFrameNHash, Sha256Hex(level.Rgb));
    }

    /// <summary>
    /// Todo 180 attribution of the five re-pinned CONFT frame-120 digests: in every configuration the
    /// kind-0x5E emitters are spawned, stepped and queued exactly as in production, and suppressing
    /// only the point-tile raster (<c>LevelScene.PointTileRasterSuppressed</c>) gives back the digest
    /// pinned before todo 180. With the raster on, every changed pixel lies on a queued tile and has
    /// the colour of the last tile drawn there (all CONFT tiles are opaque 1x1 0x60 tiles), so the
    /// new digest differs from the old one by the point tiles alone.
    /// </summary>
    [ConftTheory]
    [InlineData(true, "default",
        "0BC2A5EA1767957DB7E4528ED23B4E3FEB645CF26F76A2F8BD53B56CA8820D18",
        "A88271B53FC794A91E35DC1E485B7C35758632C9B436A97E6D6187A4CA2602EB")]
    [InlineData(false, "default",
        "8A03CBCC0B13AE6453CB3DE24085E04E5B2D00B93CE80384BDA30F531E5B09C8",
        "B3DCD13DBEB3E099D97D9A129F7FFF3EDF1AC5F393F69A4D8061CF16CE1A0063")]
    [InlineData(true, "no-texture-animations",
        "8667E05AC0C59520FB019EEE81D5FFB1106700EE4F8CC5C8B54CB252B4ADB2C2",
        "A2A95C5C8F964439183E375C7B0BFA84D079B8AEA05478B77BE227EE33175A8D")]
    [InlineData(false, "no-texture-animations",
        "98C8CF404F46BF7007924ED27DF8FC62DF98E612117BF67C12C786F305A476EA",
        "2BA9E0685D6096CB0B3938B35684E180A1F64D78CA3AB3F5E0824C6886C79D1E")]
    [InlineData(true, "no-semi-blend",
        "33B88BAF4EE6F10557337143EBB0F10ACC80255CB97F3A1112212EC04DAEDC02",
        "7A9494591391CA5F99C05BCE9CB5F02E28BE6A2E7DC75B843E5AE751F0F3614A")]
    [InlineData(false, "no-semi-blend",
        "907CC61FDC105B3BDFBFBA49FBB6EAAEDF6A3AE40509F3A4376BA02563D878E0",
        "295B210ACA2A6B143597278F1D7C8D9438494B7568B2DF1A507700CEBE16DE79")]
    [InlineData(true, "no-props-animated",
        "395E190C7BA0908C75A544082940E6F1D82E529C3910EBBBF0BFEAD4D1F43CDA",
        "4FB35999D481382C4290BD66C012BCD7A680AD9D2C6D0BD5EC733899EAA58641")]
    [InlineData(false, "no-props-animated",
        "34CB29E67E766228A0984CFB5A13CEF47CD66A214FAA0F57DAB2226096ED1912",
        "5FB8F3AF0B2253DF1309E86C9C21C5E6303EB6D498EB4EA1DD94130FBFCE0E0B")]
    [InlineData(true, "no-props-animated-blend-on",
        "E953E3153FB978FC23516ADCBA1A74710144237A76A797F37822183C828851B9",
        "DAD991B2DEEA1C19A797CD4C1EFD6174ADE9562682446E9859EEDC08A2F0B018")]
    [InlineData(false, "no-props-animated-blend-on",
        "8176858CB450EE54399ECD6274B52C3B14F996A0ACAC1C356C3E4CA166AEE773",
        "8D7E98EFC6AAADE548E3C3C89301412F36787D6EA678E1A76703D9E5438E7303")]
    [InlineData(true, "no-props-frozen",
        "2A09F6454C096688C33CBC4D593EC03E0E30DCD35E02B6D2755027929C74554C",
        "AAF1F45A056BC9DE875AC1C91B7CF9B3755495F5225577E9D10F51316C05FD0E")]
    [InlineData(false, "no-props-frozen",
        "B4A1F6D77CBE3C09FB108D14F0D49CDD9F2BC468EA659D21D1DEE9EE6361C2EE",
        "DBAF10885B6085C91F2525C21B7C2779FC30ACAE8A0FC788DAE05675FCB6DD59")]
    [InlineData(true, "no-props-frozen-blend-on",
        "15DD1241270A7A7200527633CF6DF2EBCD3AE0F2708A427728EA684E4EAB6FC8",
        "6B955BE4A306CDA3891876C752EDF4AE1DC99F5C60FF379AD1C43C99D69E298A")]
    [InlineData(false, "no-props-frozen-blend-on",
        "ACCA070FA26D3642E3BCAEAC98019C87267936F9350DF868F986612063FBA549",
        "2EF345A26CD29F202349B9AB9B3B44A112255F37EAAC932C99B7FCAA656C3C56")]
    public void ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(
        bool orbit, string configuration, string preTodo180Hash, string expectedHash)
    {
        var (flow, level) = OpenLevel(0, "CONFT.MIS");
        level.UseOrbitYawForTests = orbit;
        bool blendOnAtEnd = configuration.EndsWith("-blend-on");
        switch (configuration)
        {
            case "no-texture-animations":
                level.TextureAnimationsDisabled = true;
                break;
            case "no-semi-blend":
                level.SemiBlendDisabled = true;
                level.TextureAnimationsDisabled = true;
                break;
            case "no-props-animated" or "no-props-animated-blend-on"
                or "no-props-frozen" or "no-props-frozen-blend-on":
                level.ScenePropsDisabled = true;
                level.TerrainSignsDisabled = true;
                level.TextureAnimationsDisabled = configuration.StartsWith("no-props-frozen");
                level.SemiBlendDisabled = true;
                break;
        }
        // The pinned tests render frame 0 before the replay; keep the same call sequence.
        level.Render(flow.Camera);
        Replay(flow);
        if (blendOnAtEnd) level.SemiBlendDisabled = false;

        level.PointTileRasterSuppressed = true;
        level.Render(flow.Camera);
        Assert.Equal(preTodo180Hash, Sha256Hex(level.Rgb));
        var before = (byte[])level.Rgb.Clone();

        level.PointTileRasterSuppressed = false;
        level.Render(flow.Camera);
        var after = level.Rgb;
        Assert.NotEmpty(level.LastPointTiles);
        var lastTile = new Dictionary<(int X, int Y), uint>();
        foreach (var (t, _) in level.LastPointTiles.Select((t, i) => (t, i))
                     .OrderByDescending(p => p.t.Key).ThenBy(p => p.i))
        {
            Assert.False(t.Semi);
            Assert.True(t.Sz3 >= 0x100,
                $"CONFT {configuration} point tile entered SZ3 < 0x100 window: SZ3=0x{t.Sz3:X}");
            Assert.Equal(LevelScene.PointTileOrderKey(t.Sz3), t.Key);
            for (int y = t.Y; y < t.Y + t.Size; y++)
                for (int x = t.X; x < t.X + t.Size; x++)
                    lastTile[(x, y)] = t.Colour;
        }
        int changed = 0;
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                if (before[o] == after[o] && before[o + 1] == after[o + 1] && before[o + 2] == after[o + 2]) continue;
                Assert.True(lastTile.TryGetValue((x, y), out uint colour), $"pixel {x},{y} changed off every tile");
                Assert.Equal(colour, (uint)((after[o] << 16) | (after[o + 1] << 8) | after[o + 2]));
                changed++;
            }
        // 66 queued tiles; 48 pixels change in the orbit control, 43 in the chase projection.
        Assert.Equal(66, level.LastPointTiles.Count);
        Assert.Equal(orbit ? 45 : 47, changed);
        Assert.Equal(expectedHash, Sha256Hex(after));
    }

    [ConftTheory]
    [InlineData(10, 40, 90.0, 164, 82, 198, 139)] // Home-base aircraft sign.
    [InlineData(11, 41, 0.0, 75, 87, 140, 144)] // Home-base tank sign.
    [InlineData(147, 29, 0.0, 92, 53, 150, 140)] // Neutral outpost claim sign.
    public void RetailPadSignsContributePixelsWithoutTheTriggerOverlay(
        int id, int modelId, double yaw, int left, int top, int right, int bottom)
    {
        var (_, level) = OpenLevel(0, "CONFT.MIS");
        var record = Assert.Single(MissionEntities.Load(new MisFile(level.MissionPath)),
            r => r.Container == EntityContainer.Cact && r.Type == 11 && r.Id == id);
        Assert.Equal(modelId, record.Model());

        int y = LevelGround.Height(level.Map, record.X, 0x100000, record.Z, out _);
        level.AttachWalker(new MechBody { X = record.X + 0x1600, Y = y, Z = record.Z - 0x1000,
            Angle = (ushort)((int)Math.Round(-yaw * 4096 / 360) & 0xFFF), Form = 0 });
        var camera = new LevelCamera(yaw, 20.0, 0x1200);
        level.Render(camera);
        Assert.Equal(0, level.PadMarkerLines);
        byte[] withSigns = (byte[])level.Rgb.Clone();

        level.TerrainSignsDisabled = true;
        level.Render(camera);
        int changed = 0;
        for (int py = top; py < bottom; py++)
            for (int px = left; px < right; px++)
                if (Pixel(level.Rgb, px, py) != Pixel(withSigns, px, py)) changed++;
        Assert.True(changed > 1000, $"Sign {id} changed only {changed} pixels in its view");
    }

    [ConftFact]
    public void TriSamples4Bit8BitAnd15BitTexelsIncludingNibbleByteOrderAndFallback()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        var vram = scene.Vram;
        const uint neutral = 0x808080;
        // Power-of-two area (4*4 = 16) makes inv = 1/16 exact in IEEE-754 so b0+b1+b2 == 1.0.
        uint p0 = PackXy(10, 10), p1 = PackXy(14, 10), p2 = PackXy(10, 14);

        // Distinct 5-bit colours for palette entries 1..4; entry 0 is transparent (0x0000).
        ushort c1 = Abgr1555(31, 0, 0);
        ushort c2 = Abgr1555(0, 31, 0);
        ushort c3 = Abgr1555(0, 0, 31);
        ushort c4 = Abgr1555(24, 16, 8);
        var expected = new[]
        {
            (Expand5(31), Expand5(0), Expand5(0)),
            (Expand5(0), Expand5(31), Expand5(0)),
            (Expand5(0), Expand5(0), Expand5(31)),
            (Expand5(24), Expand5(16), Expand5(8)),
        };

        // 1) 4-bit CLUT (depthBits = 0, fastVram = true): pack nibbles 1, 2, 3, 4 into one VRAM cell.
        ushort clut4 = PackClut(clutXSlot: 1, clutY: 480); // clutX = 16, clutY = 480
        WriteVram(vram, 16, 480, 0x0000, c1, c2, c3, c4);
        ushort tpage4 = PackTpage(pageXSlot: 2, pageYBit: 0, abr: 0, depthBits: 0); // pageX = 128, pageY = 0
        WriteVram(vram, 128, 0, unchecked((ushort)(1 | (2 << 4) | (3 << 8) | (4 << 12))));
        for (int tx = 0; tx < 4; tx++)
        {
            Array.Clear(scene.Rgb);
            uint uv = PackUv(tx, 0);
            scene.Tri(p0, uv, neutral, p1, uv, neutral, p2, uv, neutral, tpage4, clut4, semi: false);
            Assert.Equal(expected[tx], Pixel(scene.Rgb, 11, 11));
        }

        // 2) 8-bit CLUT (depthBits = 1, fastVram = true): pack low byte 1, high byte 2 into one VRAM cell.
        ushort clut8 = PackClut(clutXSlot: 2, clutY: 481); // clutX = 32, clutY = 481
        WriteVram(vram, 32, 481, 0x0000, c1, c2);
        ushort tpage8Fast = PackTpage(pageXSlot: 4, pageYBit: 0, abr: 0, depthBits: 1); // pageX = 256 (256+127 < 1024)
        WriteVram(vram, 256, 0, unchecked((ushort)(1 | (2 << 8))));
        for (int tx = 0; tx < 2; tx++)
        {
            Array.Clear(scene.Rgb);
            uint uv = PackUv(tx, 0);
            scene.Tri(p0, uv, neutral, p1, uv, neutral, p2, uv, neutral, tpage8Fast, clut8, semi: false);
            Assert.Equal(expected[tx], Pixel(scene.Rgb, 11, 11));
        }

        // 3) 8-bit CLUT (depthBits = 1, fastVram = false fallback: pageX = 15*64 = 960, 960+127 >= 1024).
        ushort tpage8Fallback = PackTpage(pageXSlot: 15, pageYBit: 0, abr: 0, depthBits: 1);
        WriteVram(vram, 960, 0, unchecked((ushort)(2 | (1 << 8))));
        Array.Clear(scene.Rgb);
        scene.Tri(p0, PackUv(0, 0), neutral, p1, PackUv(0, 0), neutral, p2, PackUv(0, 0), neutral, tpage8Fallback, clut8, semi: false);
        Assert.Equal(expected[1], Pixel(scene.Rgb, 11, 11));
        Array.Clear(scene.Rgb);
        scene.Tri(p0, PackUv(1, 0), neutral, p1, PackUv(1, 0), neutral, p2, PackUv(1, 0), neutral, tpage8Fallback, clut8, semi: false);
        Assert.Equal(expected[0], Pixel(scene.Rgb, 11, 11));

        // 4) 15-bit direct (depthBits = 2 fastVram = true, depthBits = 3 fastVram = false).
        ushort tpage15Fast = PackTpage(pageXSlot: 6, pageYBit: 0, abr: 0, depthBits: 2); // pageX = 384 (384+255 < 1024)
        WriteVram(vram, 384, 0, c3, c4);
        Array.Clear(scene.Rgb);
        scene.Tri(p0, PackUv(0, 0), neutral, p1, PackUv(0, 0), neutral, p2, PackUv(0, 0), neutral, tpage15Fast, 0, semi: false);
        Assert.Equal(expected[2], Pixel(scene.Rgb, 11, 11));
        Array.Clear(scene.Rgb);
        scene.Tri(p0, PackUv(1, 0), neutral, p1, PackUv(1, 0), neutral, p2, PackUv(1, 0), neutral, tpage15Fast, 0, semi: false);
        Assert.Equal(expected[3], Pixel(scene.Rgb, 11, 11));

        ushort tpage15Fallback = PackTpage(pageXSlot: 13, pageYBit: 0, abr: 0, depthBits: 3); // pageX = 832 (832+255 >= 1024)
        WriteVram(vram, 832, 0, c4);
        Array.Clear(scene.Rgb);
        // Also exercise reversed winding (negative area) on the fallback path.
        scene.Tri(p0, PackUv(0, 0), neutral, p2, PackUv(0, 0), neutral, p1, PackUv(0, 0), neutral, tpage15Fallback, 0, semi: false);
        Assert.Equal(expected[3], Pixel(scene.Rgb, 11, 11));
    }

    [ConftFact]
    public void TriSemiTransparencyModesAbr0To3AndTexelZeroTransparency()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        var vram = scene.Vram;
        const uint neutral = 0x808080;
        // Power-of-two area (4*4 = 16) makes inv = 1/16 exact in IEEE-754 so b0+b1+b2 == 1.0.
        uint p0 = PackXy(20, 20), p1 = PackXy(24, 20), p2 = PackXy(20, 24);

        // Background colour chosen to test clamping on both add (255) and subtract (0) channels.
        const byte bgR = 120, bgG = 60, bgB = 220;
        var bg = (bgR, bgG, bgB);

        // Texel 0x0000 is fully transparent across 4-bit, 8-bit, and 15-bit regardless of semi flag.
        ushort clut = PackClut(clutXSlot: 3, clutY: 482); // clutX = 48, clutY = 482
        WriteVram(vram, 48, 482, 0x0000);
        WriteVram(vram, 192, 0, 0x0000); // pageXSlot = 3 -> pageX = 192
        foreach (int depth in new[] { 0, 1, 2 })
        {
            ushort tpageZero = PackTpage(pageXSlot: 3, pageYBit: 0, abr: 1, depthBits: depth);
            foreach (bool semi in new[] { false, true })
            {
                FillRgb(scene.Rgb, bgR, bgG, bgB);
                scene.Tri(p0, PackUv(0, 0), neutral, p1, PackUv(0, 0), neutral, p2, PackUv(0, 0), neutral, tpageZero, clut, semi);
                Assert.Equal(bg, Pixel(scene.Rgb, 21, 21));
            }
        }

        // Foreground texel: r5=20 (165), g5=12 (99), b5=16 (132).
        int r5 = 20, g5 = 12, b5 = 16;
        byte fgR = Expand5(r5), fgG = Expand5(g5), fgB = Expand5(b5);
        ushort stpTexel = Abgr1555(r5, g5, b5, stp: true);
        ushort opaqueTexel = Abgr1555(r5, g5, b5, stp: false);
        WriteVram(vram, 256, 1, stpTexel, opaqueTexel); // pageXSlot = 4 -> pageX = 256, y = 1

        // All four ABR modes with semi = true and STP bit set.
        var expectedByAbr = new (byte R, byte G, byte B)[]
        {
            ((byte)((bgR + fgR) >> 1), (byte)((bgG + fgG) >> 1), (byte)((bgB + fgB) >> 1)),                       // abr 0: 50% + 50%
            ((byte)Math.Min(255, bgR + fgR), (byte)Math.Min(255, bgG + fgG), (byte)Math.Min(255, bgB + fgB)),     // abr 1: bg + fg (clamps R & B to 255)
            ((byte)Math.Max(0, bgR - fgR), (byte)Math.Max(0, bgG - fgG), (byte)Math.Max(0, bgB - fgB)),           // abr 2: bg - fg (clamps R & G to 0)
            ((byte)Math.Min(255, bgR + (fgR >> 2)), (byte)Math.Min(255, bgG + (fgG >> 2)), (byte)Math.Min(255, bgB + (fgB >> 2))), // abr 3: bg + fg/4
        };
        for (int abr = 0; abr < 4; abr++)
        {
            FillRgb(scene.Rgb, bgR, bgG, bgB);
            ushort tpage = PackTpage(pageXSlot: 4, pageYBit: 0, abr: abr, depthBits: 2);
            scene.Tri(p0, PackUv(0, 1), neutral, p1, PackUv(0, 1), neutral, p2, PackUv(0, 1), neutral, tpage, 0, semi: true);
            Assert.Equal(expectedByAbr[abr], Pixel(scene.Rgb, 21, 21));
        }

        // STP bit clear with semi = true writes opaque foreground (no blend).
        FillRgb(scene.Rgb, bgR, bgG, bgB);
        ushort tpageAbr0 = PackTpage(pageXSlot: 4, pageYBit: 0, abr: 0, depthBits: 2);
        scene.Tri(p0, PackUv(1, 1), neutral, p1, PackUv(1, 1), neutral, p2, PackUv(1, 1), neutral, tpageAbr0, 0, semi: true);
        Assert.Equal((fgR, fgG, fgB), Pixel(scene.Rgb, 21, 21));

        // semi = false with STP bit set writes opaque foreground (no blend).
        FillRgb(scene.Rgb, bgR, bgG, bgB);
        scene.Tri(p0, PackUv(0, 1), neutral, p1, PackUv(0, 1), neutral, p2, PackUv(0, 1), neutral, tpageAbr0, 0, semi: false);
        Assert.Equal((fgR, fgG, fgB), Pixel(scene.Rgb, 21, 21));

        // Non-neutral vertex colour modulation (0x4080FF = 0.5x R, 1.0x G, ~2.0x B clamped at 255).
        FillRgb(scene.Rgb, 0, 0, 0);
        const uint mod = 0x4080FF;
        scene.Tri(p0, PackUv(1, 1), mod, p1, PackUv(1, 1), mod, p2, PackUv(1, 1), mod, tpageAbr0, 0, semi: false);
        Assert.Equal(
            ((byte)Math.Min(255, (int)(fgR * 0x40 / 128.0)),
             (byte)Math.Min(255, (int)(fgG * 0x80 / 128.0)),
             (byte)Math.Min(255, (int)(fgB * 0xFF / 128.0))),
            Pixel(scene.Rgb, 21, 21));
    }

    [ConftFact]
    public void FlatFaceFillsTrianglesAndQuadsInBothWindingsAndClipsToViewport()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        Array.Clear(scene.Rgb);

        // Type-3 triangle with positive area, partially outside left/top viewport edges.
        var tri = new TexturedFace(3, 0, new Work(
            unchecked((int)PackXy(-4, -4)),
            unchecked((int)PackXy(8, -4)),
            unchecked((int)PackXy(-4, 8)),
            0, 100), 0);
        scene.FlatFace(tri, 0x123456);
        Assert.Equal((0x12, 0x34, 0x56), Pixel(scene.Rgb, 0, 0));
        Assert.Equal((0x12, 0x34, 0x56), Pixel(scene.Rgb, 1, 1));
        Assert.Equal((0, 0, 0), Pixel(scene.Rgb, 10, 10));

        // Type-4 quad with reversed (negative) winding in the interior.
        var quad = new TexturedFace(4, 0, new Work(
            unchecked((int)PackXy(40, 40)),
            unchecked((int)PackXy(40, 50)),
            unchecked((int)PackXy(50, 40)),
            unchecked((int)PackXy(50, 50)), 100), 0);
        scene.FlatFace(quad, 0xABCDEF);
        Assert.Equal((0xAB, 0xCD, 0xEF), Pixel(scene.Rgb, 42, 42));
        Assert.Equal((0xAB, 0xCD, 0xEF), Pixel(scene.Rgb, 48, 48));
        Assert.Equal((0, 0, 0), Pixel(scene.Rgb, 52, 52));
    }

    [ConftFact]
    public void QueueModelAndWalkTexturedRejectOutOfRangeVertexIndexAfterLargerModel()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        // First render populates _projectedScratch with many valid vertices (mech/map models).
        scene.Render(new LevelCamera());

        // Synthetic 3-vertex model whose triangle references vertex index 5 (outside verts.Count == 3,
        // but inside the grown _projectedScratch array). Must throw IndexOutOfRangeException instead
        // of silently reading stale ScreenVertex entries from the previously projected larger model.
        var badModel = new Model { Id = -9999 };
        var verts = new List<Vertex>
        {
            new(0, 0, 100),
            new(50, 0, 100),
            new(0, 50, 100),
        };
        badModel.Vertices[1] = verts;
        // Flags1 = 0x03 -> PrimitiveType 3 (triangle), PartGroup 0 (mask bit 0).
        badModel.Polygons.Add(new Polygon(0x03, 0x03, 0, V0: 0, V1: 1, V2: 5, V3: 0, 0, 0, 0, 0));

        var identity = new Gte.Mat(new[]
        {
            0x10000, 0, 0,
            0, 0x10000, 0,
            0, 0, 0x10000,
        }, 0, 0, 0x4000);
        int drawOrder = 0;

        Assert.Throws<IndexOutOfRangeException>(() =>
            scene.QueueModel(badModel, verts, 0, identity, 0xFF, ref drawOrder));

        // Direct bounded-span check on ModelRender.WalkTextured with a reused scratch buffer.
        var scratch = new ScreenVertex[10];
        for (int i = 0; i < scratch.Length; i++)
            scratch[i] = new ScreenVertex(unchecked((int)PackXy(100 + i * 10, 100 + (i & 1) * 10)), 200, 0xC0);
        var faces = new List<TexturedFace>();
        Assert.Throws<IndexOutOfRangeException>(() =>
            ModelRender.WalkTextured(badModel.Polygons, scratch.AsSpan(0, verts.Count), Array.Empty<short>(), 0xFF, 0, faces));
    }
}
