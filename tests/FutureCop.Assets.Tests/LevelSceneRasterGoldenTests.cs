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
/// The three OVMP orbit frame-0 hashes were re-pinned for the captured-tower symptom: the type-0x24 outpost pair now
/// draws the platform on the child part's vertex 0 under the tACT +0x38 heading instead of both
/// models unrotated at the record origin (<c>gInitObjectFromDef.c:364-369,385-386</c>). Frame 0 of
/// this replay sees exactly one outpost - OVMP record 270 at the left edge, old platform footprint
/// x -27..2, y 2..20, new one x -35..-3, y -16..20 - and 23 pixels change inside that old
/// footprint; the other 31 outposts project outside the frame. The 120-frame hashes are unchanged
/// because the moved platform leaves no pixel of the replay frame, and so is the 5850-pixel
/// UV-seed delta. The chase projection (orbit=false) never saw record 270 and keeps its pins.
///
/// Todo 312 re-pinned 17 distinct digests (every CONFT frame-120 digest with the point tiles drawn,
/// the OVMP chase frame-120 digest and its unseeded chase control): the Captain's strategy level is
/// now the live session round word +0x4C (gInitStrategicDrone.c:134-139) instead of the former fixed
/// level 4, and these key sequences start a fresh 1P session at round word 0 (gGameMain.c:207;
/// <c>PrecinctAssaultSession.LevelRow</c> stays 0 for CONFT zone 0 and OVMP zone 3). Round 0 skips
/// the (rng &amp; 3) draw of gInitStrategicDrone.c:216-217 and seeds no Captain production stock
/// (:228-233), so the CONFT emitter particles shift by one primary-stream draw (52/54 changed tile
/// pixels instead of 45/49) and the three Captain-side OVMP units are not built. Every frame-0 digest
/// and every tile-suppressed / unseeded orbit digest is unchanged. Forcing the former level 4 through
/// the test-visible <c>LevelScene.CaptainStrategyLevelOverride</c> reproduces each previous digest in
/// the same replay (<see cref="TheRoundWordStrategyLevelAloneMovesTheFrame120Digests"/>).
///
/// Todo 313 re-pinned 38 distinct frame-120 digests (all 36 frame-120 theory cases; every frame-0
/// digest and the 52/54 point-tile diff counts are unchanged): <c>LevelScene.DrawWeaponEffectMarkers</c>
/// now retires the stand-in debug cross for kind-0x5D light objects (<c>gCreateLightObject</c>,
/// <c>gPrependSpawnNodeByKind.c:42</c> bucket 0, never drawn by <c>gRunViewScenePasses.c:90-94</c>).
/// The deterministic replay holds Square (laser, slot 0, id 0x00), leaving 22 live column-0x14
/// kind-0x5D muzzle spawns (66 cross lines -> 0) at frame 120 in both CONFT and OVMP; retiring them
/// changes 190/174 pixels in CONFT (orbit/chase) and 216/208 in OVMP (orbit/chase), every changed
/// pixel matching <c>WeaponMuzzleEffectColour</c> (0xFF, 0xD0, 0x50). Setting the test-only
/// <c>LevelScene.KeepLightObjectMarkersForTests</c> reproduces every previous digest byte for byte
/// (<see cref="RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests"/>).
///
/// The record-driven camera (PR #90 r1 Finding 1) re-pinned every chase (orbit=false) digest in this
/// file - frame 0 and frame 120, CONFT and OVMP, every configuration: the drawn view is now built
/// directly from the chase-camera record's retail rotation (<c>gSetCameraRotation.c:49-53</c> ->
/// <c>gBuildRotationMatrix</c> / <c>gBuildViewMatrix.c:56</c>) and retail eye
/// (<see cref="ChaseCameraState.Eye"/>, <c>gComputeCameraEye.c</c> plus zoom and shake in
/// <c>gUpdateChaseCamera.c:511-533</c>, translated via <c>gSetCameraPosition.c:54-59</c>
/// <c>gMulMatrixVector</c>) instead of the caller's elevation/distance or the intermediate 310
/// radial-boom approximation. Every orbit=true digest is unchanged (the orbit control restores the
/// caller yaw, elevation and boom - the pre-239 camera); <see cref="LevelScene.UseBoomApproximationForTests"/>
/// reproduces each intermediate 310 chase digest and <see cref="LevelScene.UseOrbitElevationAndBoomForTests"/>
/// reproduces each pre-310 chase digest byte for byte in the same replay
/// (<see cref="TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests"/>). Projection-dependent counts
/// moved with the retail view: the CONFT frame-120 point tiles queue 65 instead of 66 (one tile
/// culls) and change 53 chase pixels (50 under the 310 boom approximation), the kind-0x5D cross
/// deltas are 101/196 chase pixels (216/214 under 310), and the OVMP UV-seed delta is 2121 chase
/// pixels (1198 under 310). With the retail C eye pulling back to the true retail height and
/// distance, the OVMP chase frame-120 strategy-level, texture-animation and semi-blend differences
/// (and the CONFT no-props frame-0 semi-blend difference) are all distinct again.
///
/// Todo 316 (N2) re-pinned every chase (orbit=false) digest in this file - frame 0 and frame 120,
/// CONFT and OVMP, every configuration: <c>LevelScene.EnableMechMovement</c> now passes the
/// pre-lift <c>gGetGroundHeight(&amp;arg1-&gt;position, 0, 0, 0)</c> ground height
/// (<c>gResetActorAndPlaceView.c:250</c>, 7424 on CONFT, 16384 on OVMP) to
/// <see cref="ChaseCameraState.PlaceAtSpawn"/> instead of the post-<c>+0x200</c> <c>body.Y</c>
/// (<c>gInitPlayerUnit.c:216</c>, 7936 on CONFT, 16896 on OVMP). That shifts the frame-0 eye by
/// (0, -256, -462) on CONFT and (-462, -256, 0) on OVMP, and seeds <c>FollowHeight</c> (+0xD4) 512
/// units lower so the nonlinear cubic spring (<c>gSpringFollowHeight.c:44-89</c>) arrives at
/// frame 120 with <c>FollowHeight</c> 1794 vs 161 on CONFT and -7916 vs -8192 on OVMP. Every
/// orbit=true, pre-310 and intermediate-310 boom digest is unchanged;
/// <see cref="LevelScene.UseLiftedSpawnEyeForTests"/> reproduces every pre-316 chase digest byte
/// for byte in the same replay (<see cref="TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests"/>).
/// Projection-dependent chase counts moved with the retail spawn height: CONFT frame-120 point
/// tiles queue 64 instead of 65 and change 54 chase pixels (53 pre-316), CONFT kind-0x5D cross
/// delta is 23 chase pixels (101 pre-316; OVMP 196 unchanged), and OVMP UV-seed delta is 2153
/// chase pixels (2121 pre-316).
///
/// Todo 255b re-pinned every frame-120 digest that sees the shipped kind-0x5D laser-impact
/// emitters: the port now builds the retail owner-block placement basis of
/// <c>gBuildNodePlacement</c> (func_8003DB70) for the flagged no-holder records, so the CONFT
/// row-1 column-0x15 record (flags32 0x0406, rot_b 0x800/0x400) draws its burst through the anchor
/// basis (-65536,0,0, 0,0,-65536, 0,-65536,0) at the impact point instead of the identity basis at
/// the synced position. Every frame-0 digest, every tile-suppressed (pre-todo-180) digest and the
/// unseeded orbit control are unchanged, and the OVMP orbit digests do not move (that view never
/// sees the relocated bursts). Projection-dependent counts moved with the retail anchor: CONFT
/// frame-120 point tiles queue 66 orbit / 65 chase (66/64 pre-255b) and change 54 orbit / 57 chase
/// pixels (52/54 pre-255b; 12/8 covered), the opaque-tile tie groups collapse to one equal-key
/// pair at key 0x10E2 (three pairs pre-255b), the kind-0x5D cross deltas stay 190/23/216/196 and
/// the OVMP UV-seed delta stays 5850/2153 (only its chase unseeded control digest re-pins).
/// Dropping the basis write in <c>SpawnPeriodicEmitter</c> gives back every previous digest byte
/// for byte (mutation proof, see docs/todo/255-periodic-emitter-draw-and-pool-residuals.md).
///
/// Todo 323 colour stepping (<c>gUpdateObjectLights.c:84-95</c> -&gt; <c>gStepObjectLightColor</c> /
/// <c>gDrainObjectLightColor</c>, called once per world tick with <c>gFrameDelta</c> by
/// <c>gRunSoloSessionFrame.c:183</c> -&gt; <c>gRunEntityWorldTick.c:103</c> -&gt;
/// <c>gRunSceneListPasses.c:47</c>): the replay's Square presses (frames 0..11, 40..51, 80..91)
/// spawn kind-0x5D column-0x14 lights (<c>flags66 = 0x001A</c>, <c>count94 = 1228</c>,
/// <c>unk04 = 0</c>, <c>unk07 = -1</c> so <c>flags0F</c> bit 3 is never set in retail). Each 5-tick
/// world tick steps RGB (127,32,32) toward (0,0,0) by (-9,-3,-3) (<c>ColourSteps = (-423,-106,-106)</c>,
/// <c>gInitObjectLightColorSteps.c:59-61</c>), reaching (0,0,0) after 15 world ticks (75 ticks). By
/// frame 120 (29 frames / 145 ticks after frame 91), every column-0x14 light is (0,0,0), so its
/// emitted ABR-1 additive <c>POLY_GT4</c> (<c>0x3E000000</c>) adds 0 to every pixel in blend-on
/// views (reproducing the map-cell-layer-off frame-120 digests while still submitting 22/22/22/8
/// black packets) and draws opaque black when <c>SemiBlendDisabled</c> is forced on in the blend-off
/// diagnostic configurations. <see cref="TheMapCellLightLayerAloneMovesTheFrame120Digests"/> pins
/// the exact frame-120 packet counts and <c>0x3E000000</c> colour words plus the frame-92 bright
/// controls, and <see cref="ObjectLightColourSteppingAloneMovesTheRePinnedFrame120Digests"/> freezes
/// only colour stepping (<see cref="LevelScene.ObjectLightColourSteppingDisabledForTests"/>) to
/// reproduce every pre-colour-stepping frame-120 digest byte for byte.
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
    private static (MenuFlow Flow, LevelScene Level) OpenLevel(int zone, string expectedMission,
        int? strategyLevelOverride = null)
    {
        var flow = new MenuFlow(ResolveFrontEnd(), SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        if (strategyLevelOverride is int forced)
            flow.LevelCreated += scene => scene.CaptainStrategyLevelOverride = forced;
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

    // The CONFT frame-120 digests of this file were re-pinned for the negative-heading start: the spawn reset now
    // stores the func_800518A8 wall-test corners (gUpdateMorphBounds.c:129-130), removing the
    // phantom origin-ray wall push of the walker; frame 0 and every OVMP digest are unchanged.
    // Todo 323 re-pinned the frame-120 digests once gUpdateObjectLights.c:84-95 colour stepping
    // drained the replay's Square muzzle lights to (0,0,0) before frame 120; frame 0 is unchanged.
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "F4739454351EBE74C559CECC88884C15B689243261B0D94A915BC4B0B8CCE44A",
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8")]
    [InlineData(false, 0, "CONFT.MIS",
        "70826077B1D0AE4C540E505E70C2A4049545A38FCD0248FC53B926CAEB73515F",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, 3, "OVMP.MIS",
        "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS",
        "82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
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
    /// Todo 323 attribution: the replay's Square presses (frames 0..11, 40..51, 80..91) spawn
    /// kind-0x5D column-0x14 muzzle lights, and <c>gRunSoloSessionFrame.c:183</c> -&gt;
    /// <c>gRunEntityWorldTick.c:103</c> -&gt; <c>gRunSceneListPasses.c:47</c> -&gt;
    /// <c>gUpdateObjectLights.c:84-95</c> steps their colour (-9,-3,-3 per 5-tick world tick,
    /// independent of locomotion substeps) to (0,0,0) in 15 world ticks (75 ticks).
    /// <list type="bullet">
    /// <item>At frame 120 (29 ticks after frame 91), the layer STILL submits every visible-black
    /// <c>POLY_GT4</c> packet (22 CONFT orbit, 8 CONFT chase, 22 OVMP orbit, 22 OVMP chase), every
    /// vertex colour word carrying <c>0x3E000000</c> (<c>gDrawMapCellNode.c:331-338</c>); ABR-1
    /// additive blending of (0,0,0) leaves the blend-on RGB equal to the layer-off digest.</item>
    /// <item>At frame 92 (immediately after the frames 80..91 Square burst), lights spawned on
    /// frames 81, 83, 84, 86, 87, 89, 91 have stepped 11, 9, 8, 6, 5, 3, 1 world ticks respectively
    /// (PR #93 Finding 1 re-pinned the three frame-92 digests because the former locomotion-substep
    /// gate skipped <c>gUpdateObjectLights</c> on the five zero-substep frames 80, 82, 85, 88, 90,
    /// leaving those lights 2..4 steps too bright: e.g. 64/11/11 instead of 28/0/0 for the frame-81
    /// light). CONFT chase (33 bright packets, 0x3E00001C..0x3E1D1D76) and OVMP orbit (33 bright
    /// packets) brighten the terrain; OVMP chase sees the 4 oldest burst lights (frames 81, 83, 84,
    /// 86 at 0x3E00001C, 0x3E05052E, 0x3E080837, 0x3E0E0E49).</item>
    /// </list>
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS", 120, 22,
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8",
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8")]
    [InlineData(false, 0, "CONFT.MIS", 120, 16,
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, 3, "OVMP.MIS", 120, 22,
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS", 120, 22,
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
    // Per-pin Finding 1 re-pins (gRunSoloSessionFrame.c:183 -> gRunEntityWorldTick.c:103 ->
    // gRunSceneListPasses.c:47 -> gUpdateObjectLights.c:84-95): previous digests
    // 06ABBD99... / 8A420837... / 8448EF37... skipped gUpdateObjectLights on zero-substep
    // frames 80, 82, 85, 88, 90.
    [InlineData(false, 0, "CONFT.MIS", 92, 33,
        "1BA897D960C88928F65EEBFF60F36BDC8BC025D243FFA06AE11868DAE3093470",
        "D1C5F056223BB99530225E63C532A52AF2650585B5D49137F0C6BC8FDBA7C3EF")]
    [InlineData(true, 3, "OVMP.MIS", 92, 33,
        "C62022BACECACE6EDE9EC8394A864BA32BEF082B6BBCA8913C10F684967CFF2D",
        "4BAF644DC24EB243E6823A110B286905D94E33468F8C49BB8653DD13DC2036EC")]
    [InlineData(false, 3, "OVMP.MIS", 92, 16,
        "0658D3AF64D0F335AF07234A66CE428A0ED10F2D88DE1EA1C5C31BCDAF3738B6",
        "32B4BFE33D80468BF6F1D5AFBE418C4FF944D697E87C510DADC60B85898182B5")]
    public void TheMapCellLightLayerAloneMovesTheFrame120Digests(
        bool orbit, int zone, string expectedMission, int frames, int expectedPackets,
        string withoutLayerFrameNHash, string frameNHash)
    {
        (string Frame0, string FrameN, uint[][] Packets) Run(bool layerDisabled)
        {
            var (flow, level) = OpenLevel(zone, expectedMission);
            level.UseOrbitYawForTests = orbit;
            level.MapCellNodesDisabledForTests = layerDisabled;
            level.Render(flow.Camera);
            string frame0 = Sha256Hex(level.Rgb);
            for (int f = 0; f < frames; f++)
                flow.Advance(FrameDt, PlayButtonsForFrame(f), AnalogPad.Digital);
            level.Render(flow.Camera);
            return (frame0, Sha256Hex(level.Rgb), level.MapCellNodePackets.Select(p => (uint[])p.Clone()).ToArray());
        }

        var without = Run(layerDisabled: true);
        var with = Run(layerDisabled: false);
        Assert.Equal(without.Frame0, with.Frame0);
        Assert.Equal(withoutLayerFrameNHash, without.FrameN);
        Assert.Equal(frameNHash, with.FrameN);
        Assert.Empty(without.Packets);
        // Every visible map-cell light (including drained black lights at frame 120) must still
        // emit its POLY_GT4 packet into the render queue (gDrawCellWindowObjects.c:85-95).
        Assert.Equal(expectedPackets, with.Packets.Length);
        if (frames == 120)
        {
            Assert.All(with.Packets, p =>
            {
                Assert.Equal(0x3E000000u, p[1]);
                Assert.Equal(0x3E000000u, p[4]);
                Assert.Equal(0x3E000000u, p[7]);
                Assert.Equal(0x3E000000u, p[10]);
            });
        }
        else
        {
            Assert.All(with.Packets, p =>
            {
                uint word = p[1];
                Assert.Equal(0x3E000000u, word & 0xFF000000u);
                Assert.NotEqual(0u, word & 0x00FFFFFFu);
                Assert.Equal(word, p[4]);
                Assert.Equal(word, p[7]);
                Assert.Equal(word, p[10]);
            });
            if (!orbit && zone == 3 && frames == 92)
            {
                // The four lights of the pre-323 pins (frames 81, 83, 84, 86) now step 10, 8, 7, 5 world
                // ticks of dt=5 from (127,32,32): the retail frame order (gRunEntityWorldTick.c:103
                // updates the active bucket before the :109-112 pending drain) delays each light's
                // first integration by one frame. The placement-size quad (gSpawnObjectFromTable.c:380,
                // arm radius 93 -> extent 186) also passes the window gates for twelve more live
                // lights, at 8, 8, 7, 7, 7, 5, 5, 5, 4, 4, 4, 2 steps.
                Assert.Equal(new[] { 0x3E020225u, 0x3E080837u, 0x3E080837u, 0x3E080837u,
                    0x3E0B0B40u, 0x3E0B0B40u, 0x3E0B0B40u, 0x3E0B0B40u,
                    0x3E111152u, 0x3E111152u, 0x3E111152u, 0x3E111152u,
                    0x3E14145Bu, 0x3E14145Bu, 0x3E14145Bu, 0x3E1A1A6Du },
                    with.Packets.Select(p => p[1]).ToArray());
            }
        }
    }

    /// <summary>
    /// Todo 323 per-pin colour-stepping attribution (<c>gUpdateObjectLights.c:84-95</c> -&gt;
    /// <c>gStepObjectLightColor.c:29-56</c>, <c>gInitObjectLightColorSteps.c:59-61</c>): for every
    /// frame-120 replay configuration re-pinned by kind-0x5D colour stepping (default, blend-off,
    /// no-texture-animations, no-props animated/frozen blend-off/on, point-tile-suppressed emitter
    /// variants, strategy-level-4, chase camera stages, kind-0x5D crosses kept, and OVMP unseeded
    /// UV controls), freezing only object-light colour stepping
    /// (<see cref="LevelScene.ObjectLightColourSteppingDisabledForTests"/>) keeps every visible
    /// column-0x14 packet at its spawn colour <c>0x3E20207F</c> (RGB 127,32,32) and reproduces the
    /// prior pre-colour-stepping digest byte for byte, while production drains every packet to
    /// <c>0x3E000000</c> (RGB 0,0,0) with the exact same packet count and matches the re-pinned digest.
    /// </summary>
    [ConftTheory]
    [InlineData(false, 0, "CONFT.MIS", "default", 16,
        "BB4658DCB5456FDCF5AC7E2F6141FA53A429B1D451AB0C5CA1A2B67D2F53730F",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, 3, "OVMP.MIS", "default", 22,
        "96302996AFF8E2D2A9177EE004527E415BF5C51C24C622FD87DFF8310E026E23",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS", "default", 22,
        "3793DF91026D2B416033754D9B41D406BCD058CB452D8A584E3DA5A312516568",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
    [InlineData(false, 0, "CONFT.MIS", "strategy-4", 16,
        "1EF73293AB1E1E212DDDC708EDE0B911F606D85279E5EC859E99F9F1F8EE2D0C",
        "A6437712E2B4B1281C799F28F0FFEA1F276F9F938976A9BFB8298AE3E10F68FF")]
    [InlineData(true, 3, "OVMP.MIS", "strategy-4", 22,
        "96302996AFF8E2D2A9177EE004527E415BF5C51C24C622FD87DFF8310E026E23",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS", "strategy-4", 22,
        "900EA42CCB87705F2DBA246D1536ACE9BC46B12362191925951DF2BCA683176A",
        "5E749DC03AE7301B9DCE1F5D3B2F8A7272E09D475BCA2786D59946A432EDC13B")]
    [InlineData(false, 0, "CONFT.MIS", "camera-pre310", 22,
        "897876E7F3D5B85B0F1D0AAA21EDBFBC5ACFA477465B095F8A1085DA839AA803",
        "F9007B3281E503C6AB0FEFA04AF98FE23B3348F0357AF1E249279CF779139475")]
    [InlineData(false, 0, "CONFT.MIS", "camera-boom", 22,
        "9362CDD983F0DE6B7AD3C1239F71864FAC85903B6BF88989F88142544BE92F4B",
        "0A9647113A1259E9D27D66CF3C9889994F1F01B24C706DE5FF225A64338EF157")]
    [InlineData(false, 0, "CONFT.MIS", "camera-lifted", 22,
        "ACE25538236DC358205620BDBAEC001C9A4D974651F2A674B08036E13D04BD76",
        "DEE8E5825627D18CEA1A7E23E335275019ABC1F6904163FB4CF5B45A8E93233D")]
    [InlineData(false, 3, "OVMP.MIS", "camera-pre310", 22,
        "D1CA627C98FFBBDC2CABC88AA277BCBD5AA1732F250A7D1DC87169E610403233",
        "F9ECB4C3DFDD3A3BD9DDEB01A5E35BF109237F022E4F47F31423DC5CCACB7B43")]
    [InlineData(false, 3, "OVMP.MIS", "camera-boom", 22,
        "5F7AF7A414D3E8D291173C4FF5345F3E15D484A6FAB41B135B2B32CADBD2159E",
        "D755431F3F76E6063436FBEB7AE8726AD3845CD90FCF39E89B371657EC0A66B2")]
    [InlineData(false, 3, "OVMP.MIS", "camera-lifted", 22,
        "33216C38645344BF6E9082A0BD5ED231A764FB5C86D2F0F81620C91D7CF42AB7",
        "FA317B1F7C72DC3864547EEDB2BCC44A2665215F7396AE1BA1EC8C9DBD805C39")]
    [InlineData(false, 0, "CONFT.MIS", "keep-5d-markers", 16,
        "CDA696BBAA0A93D9FE6704E1C4CC7A48299C1D9C5DEAC185E1DCBA3E11556E4B",
        "CC16790DBD03C1B827BBC58A7B570756996C5ED9E3C3DF8DBB466B98CD5C82A7")]
    [InlineData(true, 3, "OVMP.MIS", "keep-5d-markers", 22,
        "F832DF34B4752AC7A2F9587CE7E5875F4E02F4F8B27501075933E70A143C0764",
        "8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B")]
    [InlineData(false, 3, "OVMP.MIS", "keep-5d-markers", 22,
        "B678D0283F074FCE440153E787E9CE1972E8A9268EFD71CA9456BE99155CEDB4",
        "24E9D34E21B5288EA167BF21534A53A170685455628CF4B28C14A6BD4978B21E")]
    [InlineData(false, 0, "CONFT.MIS", "no-texture-animations", 16,
        "90ECA66CDD00A7924A76753529017700B4A3F5C579783673E0A1D451B9DC33F5",
        "EF3C2DC156A2551A9648240B24BF864833CF6A9751D7DAF72391AD6818622FDB")]
    [InlineData(true, 3, "OVMP.MIS", "no-texture-animations", 22,
        "5FA11428DED9E9F56ADC0A20C650C6DA3DCD2289D539751BE8938862C60B2987",
        "8E2AB503EF1E3C91B35C6DB55F3BAFA937993CA5E2C54075027DC8B75342B9E5")]
    [InlineData(false, 3, "OVMP.MIS", "no-texture-animations", 22,
        "953041EAFB82E0D153475C49EB3CBB404F4394133ACF210F710460682B7E3CFF",
        "8FE4040CA45446B0E543F889C57A8D204E1B4E330D3AC8C664846574C0A0874A")]
    [InlineData(false, 0, "CONFT.MIS", "no-semi-blend", 16,
        "05377CE8C6A1293412A9B1479BBD44C96878D58B25FFCC10871BB4432B8129D4",
        "C3A31628EE8B4CEFED1881BC5812D241C32478F830801BCCBBFE4D8FC24D411C")]
    [InlineData(true, 3, "OVMP.MIS", "no-semi-blend", 22,
        "01A4D3B94F6B34B6479C8E61E2711942D20E5A6248F72B0CA20B914C3B024D1C",
        "AAED4B6CEBAC8885CCD8218C38DA0473003AE043CAEF7454D8913307F2CCD620")]
    [InlineData(false, 3, "OVMP.MIS", "no-semi-blend", 22,
        "3399844F245F8ADB2FF1DFD67CC795394AA6DB5C2FE24BF6CB1164381761E892",
        "61378B48C3314FE5EBFF3A1A52BB5DFBE38C97C33759614D45477C7945C2805F")]
    [InlineData(true, 3, "OVMP.MIS", "unseeded-uv", 22,
        "6C2F2A2E7FD258064DFECDD07E31B1D28A0DEE82CECC11B771EDBF1659418B07",
        "1443E44286414570EB3E700C29BBA93A5BA0E0F98FD3F146F0B9E8B4D68E8B70")]
    [InlineData(false, 3, "OVMP.MIS", "unseeded-uv", 22,
        "80CDD3D28CD884E0D8899B31ECA5A723F14DC8D29F319B742025CD5560A81259",
        "4394A75DBB44235142FB43A135D2A4314EB3B05A8EBB4AD8CEFB07CDFBA02C02")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-animated", 16,
        "A1A3DC68B3B6AC62779B0429AB1400C78665BC0F6EE0D51C65C8544F100AAB8C",
        "00690674C695E597112A15CE0B16E6688B53A08515BECEFE298ECB74BFAF7130")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-animated-blend-on", 16,
        "A04DAA28BAC945F661E2F893782E7E3052D4CF6D0BF18AAAE844CF47B3EDDDAD",
        "6DAE10E361E7D113D3F39853B90DC670439C576472AB8846858F807D83494994")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-frozen", 16,
        "4DC298BBBCC87186E06BD595AEE46BD3F0B0D483EA324BB345C2151B1DE63047",
        "49FB6007AB5A1F1379BA818E3C543F64EA705770012C4F1AEC2D3043A05D6971")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-frozen-blend-on", 16,
        "04046FC7A1C90E5E376ECF0EA5D9CC238F9E08E5A9A9A35D6E30EF8A32781A87",
        "0E58AAAFE3025B3EC973FC18472571007BDB78905B1C035A233E1E73B6706DEA")]
    [InlineData(false, 0, "CONFT.MIS", "default+no-tiles", 16,
        "6637E357CB5D222AC7C4F2211BF316A37AB2518829A7C8BF1CC7CB684D402B17",
        "A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0")]
    [InlineData(false, 0, "CONFT.MIS", "no-texture-animations+no-tiles", 16,
        "910E1BD50D00F91FBD0B5638E51DFA38E76557F395FB30AB568904BBBD7BA908",
        "708E777CDDD43C8062E18650BAFAA074AC7D780FD93E324912B43C18B79076A6")]
    [InlineData(false, 0, "CONFT.MIS", "no-semi-blend+no-tiles", 16,
        "A32E06AAC8949B8610F26FB27B469A739CE91C29BC45398EA6DB3BA04454A1B9",
        "7BACD069D7F472EFE5E26036A0A8B6123AB3FD5E146C1B322209AF7F3207E86D")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-animated+no-tiles", 16,
        "3916ADB8EF3A4B3A85105CFF9AE9F7591BAE08C443AB90DE3E3C0A5CBE4231EC",
        "F33220915674BAC144B8ED93B6C1859FF3111630A2B4603B69A5AD4D27B61102")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-animated-blend-on+no-tiles", 16,
        "66FB74EB8F0F2242EBD065762D3946A5345AC3F93D89F8D0CD8BADABF5291DB7",
        "DD95ECF11D3604D4ED2869C8CABAA8B1FF94DFFBD725345FB66697508A5E2EB2")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-frozen+no-tiles", 16,
        "2102C28321703510146565512DD734A3447522A21063059E30D492A9BCE20331",
        "C786DD77A6F414BCD3B1F6579EAD3D14DDE2079AF2E0DCAE6CE898F4C8883F4C")]
    [InlineData(false, 0, "CONFT.MIS", "no-props-frozen-blend-on+no-tiles", 16,
        "C064CBAF1C39777D9219252DEAE16788321FCF7242E60DD4C86290BA1C642F66",
        "FACBC6FFB570A8F5FA32852519824C26905646048503980AFA768D7D1CDBF511")]
    public void ObjectLightColourSteppingAloneMovesTheRePinnedFrame120Digests(
        bool orbit, int zone, string expectedMission, string configuration, int expectedPackets,
        string unsteppedFrame120Hash, string steppedFrame120Hash)
    {
        (string Frame0, string Frame120, uint[][] Packets) Run(bool steppingDisabled)
        {
            bool suppressTiles = configuration.EndsWith("+no-tiles", StringComparison.Ordinal);
            string baseConfig = suppressTiles ? configuration[..^"+no-tiles".Length] : configuration;
            int? strategyOverride = baseConfig == "strategy-4" ? 4 : null;
            bool liftedSpawnEye = baseConfig == "camera-lifted";

            var flow = new MenuFlow(ResolveFrontEnd(), SceneKind.Level, TextWriter.Null, TextWriter.Null,
                enableLevelMovement: true);
            flow.LevelCreated += scene =>
            {
                if (strategyOverride is int forced) scene.CaptainStrategyLevelOverride = forced;
                if (liftedSpawnEye) scene.UseLiftedSpawnEyeForTests = true;
            };
            flow.HandleKey(KeyDown);
            flow.HandleKey(KeyDown);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            for (int i = 0; i < zone; i++) flow.HandleKey(KeyRight);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            var level = Assert.IsType<LevelScene>(flow.Level);
            Assert.Equal(expectedMission, Path.GetFileName(level.MissionPath));

            level.UseOrbitYawForTests = orbit;
            level.ObjectLightColourSteppingDisabledForTests = steppingDisabled;
            bool blendOnAtEnd = baseConfig.EndsWith("-blend-on", StringComparison.Ordinal);
            switch (baseConfig)
            {
                case "camera-pre310":
                    level.UseOrbitElevationAndBoomForTests = true;
                    break;
                case "camera-boom":
                    level.UseBoomApproximationForTests = true;
                    break;
                case "keep-5d-markers":
                    level.KeepLightObjectMarkersForTests = true;
                    break;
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
                    level.TextureAnimationsDisabled = baseConfig.StartsWith("no-props-frozen", StringComparison.Ordinal);
                    level.SemiBlendDisabled = true;
                    break;
            }

            level.Render(flow.Camera);
            string frame0 = Sha256Hex(level.Rgb);
            Replay(flow);
            if (blendOnAtEnd) level.SemiBlendDisabled = false;
            if (suppressTiles) level.PointTileRasterSuppressed = true;
            if (baseConfig == "unseeded-uv")
            {
                foreach (var unit in level.Entities!.Units.Where(u => u.ModelUvOffset != 0))
                {
                    unit.Uv92 = 0;
                    unit.Uv93 = 0;
                }
            }
            level.Render(flow.Camera);
            return (frame0, Sha256Hex(level.Rgb), level.MapCellNodePackets.Select(p => (uint[])p.Clone()).ToArray());
        }

        var unstepped = Run(steppingDisabled: true);
        var stepped = Run(steppingDisabled: false);
        Assert.Equal(unstepped.Frame0, stepped.Frame0);
        Assert.Equal(unsteppedFrame120Hash, unstepped.Frame120);
        Assert.Equal(steppedFrame120Hash, stepped.Frame120);
        Assert.NotEqual(unstepped.Frame120, stepped.Frame120);
        Assert.Equal(expectedPackets, unstepped.Packets.Length);
        Assert.Equal(expectedPackets, stepped.Packets.Length);
        Assert.All(unstepped.Packets, p => Assert.Equal(0x3E20207Fu, p[1]));
        Assert.All(stepped.Packets, p => Assert.Equal(0x3E000000u, p[1]));
    }

    /// <summary>
    /// Todo 312 attribution: the same replay, once with the Captain spawn reading the live round word
    /// (0 on these fresh 1P sessions, gGameMain.c:207) and once with the former fixed strategy level 4
    /// forced through <see cref="LevelScene.CaptainStrategyLevelOverride"/>. Both load the same round-0
    /// ladder record (the walk runs its load scripts at round word 0 either way), so the strategy level
    /// read by gInitStrategicDrone.c:134-233 is the only difference: level 4 gives back the pre-312
    /// frame-120 digest byte for byte, the live word gives the re-pinned one, and frame 0 is identical.
    /// The OVMP orbit frame never shows the difference and keeps one digest. Under the retail C eye,
    /// both CONFT chase (0C670876 vs 6A0C0FA0) and OVMP chase (325135A8 vs 4BF5A3EB) show the
    /// strategy-level difference again.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "6F75F797036605D5D9CF96F7E0A71394D91B3A1243C010649829F5C43D66B4AB",
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8")]
    [InlineData(false, 0, "CONFT.MIS",
        "A6437712E2B4B1281C799F28F0FFEA1F276F9F938976A9BFB8298AE3E10F68FF",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, 3, "OVMP.MIS",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS",
        "5E749DC03AE7301B9DCE1F5D3B2F8A7272E09D475BCA2786D59946A432EDC13B",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
    public void TheRoundWordStrategyLevelAloneMovesTheFrame120Digests(
        bool orbit, int zone, string expectedMission, string levelFourFrameNHash, string roundWordFrameNHash)
    {
        (string Frame0, string FrameN, int Level, int RecordId) Run(int? forced)
        {
            var (flow, level) = OpenLevel(zone, expectedMission, forced);
            level.UseOrbitYawForTests = orbit;
            Assert.Equal(0, flow.FrontEnd.Session.LevelRow);
            var sky = Assert.IsType<SkyCaptainSystem>(level.SkyCaptain);
            level.Render(flow.Camera);
            string frame0 = Sha256Hex(level.Rgb);
            Replay(flow);
            level.Render(flow.Camera);
            return (frame0, Sha256Hex(level.Rgb), sky.Difficulty, sky.Record!.Id);
        }

        var levelFour = Run(4);
        var live = Run(null);
        Assert.Equal(4, levelFour.Level);
        Assert.Equal(0, live.Level);
        Assert.Equal(levelFour.RecordId, live.RecordId);
        Assert.Equal(levelFour.Frame0, live.Frame0);
        Assert.Equal(levelFourFrameNHash, levelFour.FrameN);
        Assert.Equal(roundWordFrameNHash, live.FrameN);
    }

    /// <summary>
    /// Record-driven camera and todo-316 N2 attribution: the same replay across all four chase-view
    /// stages: (1) pre-310 (<see cref="LevelScene.UseOrbitElevationAndBoomForTests"/>, record yaw +
    /// caller elevation/boom), (2) intermediate 310 radial-boom approximation
    /// (<see cref="LevelScene.UseBoomApproximationForTests"/>), (3) pre-316 post-lift spawn eye
    /// (<see cref="LevelScene.UseLiftedSpawnEyeForTests"/>, <c>PlaceAtSpawn</c> at <c>body.Y</c>),
    /// and (4) production retail C eye (<c>PlaceAtSpawn</c> at pre-lift <c>gGetGroundHeight</c>,
    /// <c>gResetActorAndPlaceView.c:250</c>). Each test-only switch reproduces its previous chase
    /// digests byte for byte in the same replay.
    /// </summary>
    [ConftTheory]
    [InlineData(0, "CONFT.MIS",
        "DCA443D1795D3F2DE3DA2CE735BCB3B6390614BD4ACFDFE99B57D17AEB869254",
        "46B097056DEF1FA46CDA33D385FBFA68832D4527FA427922983C1947879189FB",
        "34E5092DC91D9115B49ECD4345AD95615173448DB539915BCA06318A1010DE52",
        "70826077B1D0AE4C540E505E70C2A4049545A38FCD0248FC53B926CAEB73515F",
        "F9007B3281E503C6AB0FEFA04AF98FE23B3348F0357AF1E249279CF779139475",
        "0A9647113A1259E9D27D66CF3C9889994F1F01B24C706DE5FF225A64338EF157",
        "DEE8E5825627D18CEA1A7E23E335275019ABC1F6904163FB4CF5B45A8E93233D",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(3, "OVMP.MIS",
        "C17A83F992435C9CF0B1CE8A504B40448FFFD81586E7BD7BF245E3451CA61CB0",
        "8A1DE5185040675F83773D246312DA12BEDD65B6A228D015D5A3EF647CEC8D5E",
        "335506CA6F9371B7FF75C90CB4A0D161682309169397DB74069053D05364E25A",
        "82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08",
        "F9ECB4C3DFDD3A3BD9DDEB01A5E35BF109237F022E4F47F31423DC5CCACB7B43",
        "D755431F3F76E6063436FBEB7AE8726AD3845CD90FCF39E89B371657EC0A66B2",
        "FA317B1F7C72DC3864547EEDB2BCC44A2665215F7396AE1BA1EC8C9DBD805C39",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
    public void TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(
        int zone, string expectedMission,
        string preFrame0Hash, string boomApproxFrame0Hash, string liftedFrame0Hash, string frame0Hash,
        string preFrameNHash, string boomApproxFrameNHash, string liftedFrameNHash, string frameNHash)
    {
        (string F0, string FN) Run(bool pre310, bool boomApprox, bool liftedSpawnEye)
        {
            var flow = new MenuFlow(ResolveFrontEnd(), SceneKind.Level, TextWriter.Null, TextWriter.Null,
                enableLevelMovement: true);
            if (liftedSpawnEye)
                flow.LevelCreated += scene => scene.UseLiftedSpawnEyeForTests = true;
            flow.HandleKey(KeyDown);
            flow.HandleKey(KeyDown);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            for (int i = 0; i < zone; i++) flow.HandleKey(KeyRight);
            flow.HandleKey(KeyEnter);
            flow.HandleKey(KeyEnter);
            var level = Assert.IsType<LevelScene>(flow.Level);
            Assert.Equal(expectedMission, Path.GetFileName(level.MissionPath));
            level.UseOrbitElevationAndBoomForTests = pre310;
            level.UseBoomApproximationForTests = boomApprox;
            level.Render(flow.Camera);
            string f0 = Sha256Hex(level.Rgb);
            Replay(flow);
            level.Render(flow.Camera);
            return (f0, Sha256Hex(level.Rgb));
        }

        var pre = Run(pre310: true, boomApprox: false, liftedSpawnEye: false);
        var boom = Run(pre310: false, boomApprox: true, liftedSpawnEye: false);
        var lifted = Run(pre310: false, boomApprox: false, liftedSpawnEye: true);
        var live = Run(pre310: false, boomApprox: false, liftedSpawnEye: false);
        Assert.Equal((preFrame0Hash, preFrameNHash), pre);
        Assert.Equal((boomApproxFrame0Hash, boomApproxFrameNHash), boom);
        Assert.Equal((liftedFrame0Hash, liftedFrameNHash), lifted);
        Assert.Equal((frame0Hash, frameNHash), live);
    }

    /// <summary>
    /// Todo 313 attribution: retiring the kind-0x5D debug crosses (<c>gCreateLightObject</c>,
    /// column 0x14, bucket 0, never drawn by <c>gRunViewScenePasses.c:90-94</c>) alone moves the
    /// frame-120 digests. Setting <see cref="LevelScene.KeepLightObjectMarkersForTests"/> restores
    /// only those 22 kind-0x5D crosses (66 lines) and reproduces every pre-retirement digest byte
    /// for byte; every changed pixel carries <c>WeaponMuzzleEffectColour</c> (0xFF, 0xD0, 0x50),
    /// and frame 0 is identical.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS", 190,
        "5C4BE2E4D96C3AB1503184B8455161268BB51CC189F340C2D3B345977F55B2FE",
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8")]
    [InlineData(false, 0, "CONFT.MIS", 23,
        "CC16790DBD03C1B827BBC58A7B570756996C5ED9E3C3DF8DBB466B98CD5C82A7",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, 3, "OVMP.MIS", 216,
        "8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B",
        "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352")]
    [InlineData(false, 3, "OVMP.MIS", 196,
        "24E9D34E21B5288EA167BF21534A53A170685455628CF4B28C14A6BD4978B21E",
        "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD")]
    public void RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests(
        bool orbit, int zone, string expectedMission, int expectedChangedPixels,
        string withCrossesFrameNHash, string retiredFrameNHash)
    {
        var (flow, level) = OpenLevel(zone, expectedMission);
        level.UseOrbitYawForTests = orbit;

        level.KeepLightObjectMarkersForTests = true;
        level.Render(flow.Camera);
        string frame0With = Sha256Hex(level.Rgb);
        level.KeepLightObjectMarkersForTests = false;
        level.Render(flow.Camera);
        Assert.Equal(frame0With, Sha256Hex(level.Rgb));

        Replay(flow);
        var retiredKind5D = level.Weapons!.EffectSpawns
            .Where(e => e.Kind == LightObjectEffect.SpawnKind && e.LightObject is not null).ToList();
        Assert.Equal(22, retiredKind5D.Count);
        Assert.All(retiredKind5D, e => Assert.Equal(0x14, e.Column));

        level.KeepLightObjectMarkersForTests = true;
        level.Render(flow.Camera);
        Assert.Equal(66, level.WeaponEffectLines);
        Assert.Equal(withCrossesFrameNHash, Sha256Hex(level.Rgb));
        byte[] withCrosses = (byte[])level.Rgb.Clone();

        level.KeepLightObjectMarkersForTests = false;
        level.Render(flow.Camera);
        Assert.Equal(0, level.WeaponEffectLines);
        Assert.Equal(retiredFrameNHash, Sha256Hex(level.Rgb));
        var diff = ChangedPixels(withCrosses, level.Rgb);
        Assert.Equal(expectedChangedPixels, diff.Count);
        foreach (int pixel in diff)
        {
            int o = pixel * 3;
            Assert.Equal((0xFF, 0xD0, 0x50), (withCrosses[o], withCrosses[o + 1], withCrosses[o + 2]));
        }
    }

    /// <summary>
    /// Disabling just the flipbooks reproduces the integration parent's default frames.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "F4739454351EBE74C559CECC88884C15B689243261B0D94A915BC4B0B8CCE44A",
        "04293A15B3FD4F6D7DFFDC77BA62A3D86AD123788C5B5FB967DEC1B54E7E3A06")]
    [InlineData(false, 0, "CONFT.MIS",
        "70826077B1D0AE4C540E505E70C2A4049545A38FCD0248FC53B926CAEB73515F",
        "EF3C2DC156A2551A9648240B24BF864833CF6A9751D7DAF72391AD6818622FDB")]
    [InlineData(true, 3, "OVMP.MIS",
        "DE8B52036A532A0243514ACCD3768E681E0BFC88D3161AD0617C9B5D1189D329",
        "8E2AB503EF1E3C91B35C6DB55F3BAFA937993CA5E2C54075027DC8B75342B9E5")]
    [InlineData(false, 3, "OVMP.MIS",
        "82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08",
        "8FE4040CA45446B0E543F889C57A8D204E1B4E330D3AC8C664846574C0A0874A")]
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
    /// Under the retail C eye, both CONFT and OVMP chase rows differ with the semi-blend pass off.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 0, "CONFT.MIS",
        "52B29872CC95AA27A3E51A38FEEC91B333CF0CF921ABCFE5241569614B065342",
        "958AECA527DD91C10C15C2636CF09BA5BBBA53F9620999DCF131208E1A6F3FD5")]
    [InlineData(false, 0, "CONFT.MIS",
        "56A4180AE4627CBD2657EE2A7F91B803E19A081CC49B388234E7573DC359DBFE",
        "C3A31628EE8B4CEFED1881BC5812D241C32478F830801BCCBBFE4D8FC24D411C")]
    [InlineData(true, 3, "OVMP.MIS",
        "2810450C6AD4157EE50A7634D0FC5468DD5024B1A98B4290C797D98EFB622B1B",
        "AAED4B6CEBAC8885CCD8218C38DA0473003AE043CAEF7454D8913307F2CCD620")]
    [InlineData(false, 3, "OVMP.MIS",
        "6E8A1A819E363D7A4FD41FDDE080D01B1B075D51F2D844FDCD69D2D219686BA6",
        "61378B48C3314FE5EBFF3A1A52BB5DFBE38C97C33759614D45477C7945C2805F")]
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
    /// (5850 orbit, 2121 chase under the retail C eye; 1198 under the 310 boom approximation)
    /// and only a base and its own unit share three pixels, so nothing else moved.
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
            : "82DE32DF66A0B04EF9EA89FF2D2749656074FE0E83D3C35BEEE3A294E3E3CB08",
            Sha256Hex(level.Rgb));

        Replay(flow);
        level.Render(flow.Camera);
        Assert.Equal(orbit ? "D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352"
            : "0EB17CCA245483BB0D09BB106A2E387226A9729D7906D1D07C28261A6AAD4CFD",
            Sha256Hex(level.Rgb));
        byte[] seeded = (byte[])level.Rgb.Clone();

        var units = level.Entities!.Units.Where(u => u.ModelUvOffset != 0)
            .Select(u => (Unit: u, Uv: u.ModelUvOffset)).ToList();
        // Census per family. gInitObjectFromDef.c:280-301 spawns one type-11 base per type-8 record
        // on the unit's own tACT block (:285 def.state = st, :297 gSpawnQueuedEntity), and
        // gInitEntityBase.c:116-117 copies +0x22/+0x23 into obj+0x92/+0x93 for both, so each base
        // repeats its unit's 0x1800 seed as its own entity; gGetEntityHandlerForType.c:72-73 routes
        // dispatch type 11 to gHandleType11EntityMessages. Todo 312: the fresh session's round word is
        // 0, so gInitStrategicDrone.c:228-233 seeds no Sky Captain tank/helicopter stock
        // (+0xB0/+0xB4/+0x74/+0x78 = 0) and the Captain-side type-5 id 77 and the two type-9s with the
        // 0x4C00 seed - spawned from that stock at the former fixed strategy level 4 - are not built.
        Assert.Equal(16, units.Count);
        Assert.Equal(8, units.Count(u => u.Unit.DispatchType == 8 && u.Uv == 0x1800));
        Assert.Equal(8, units.Count(u => u.Unit.DispatchType == 11 && u.Uv == 0x1800));
        Assert.DoesNotContain(units, u => u.Unit.DispatchType is 5 or 9);
        Assert.All(units, u => Assert.Equal(0, u.Unit.Uv92));

        foreach (var (unit, _) in units)
        {
            unit.Uv92 = 0;
            unit.Uv93 = 0;
        }
        level.Render(flow.Camera);
        // The unseeded frame in each projection (orbit: before todo 241; chase: post-255b with
        // drained kind-0x5D lights).
        Assert.Equal(orbit ? "1443E44286414570EB3E700C29BBA93A5BA0E0F98FD3F146F0B9E8B4D68E8B70"
            : "4394A75DBB44235142FB43A135D2A4314EB3B05A8EBB4AD8CEFB07CDFBA02C02",
            Sha256Hex(level.Rgb));
        byte[] zeroed = (byte[])level.Rgb.Clone();
        var whole = ChangedPixels(seeded, zeroed);
        Assert.Equal(orbit ? 5850 : 2153, whole.Count);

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
        "B3071D530E72464364027049CE93A61042FDBCC0933DA6534A1337E17F5B9903",
        "76663DC76E5855FF54710A9A8E50962E95E829895972B948F97DDDE54C78563C")]
    [InlineData(false, false,
        "00690674C695E597112A15CE0B16E6688B53A08515BECEFE298ECB74BFAF7130",
        "6DAE10E361E7D113D3F39853B90DC670439C576472AB8846858F807D83494994")]
    [InlineData(true, true,
        "3C670755807067B5E7981B4EBB0A3D8F8E0746B48D8B24ECAE22D0006D02DF51",
        "331C715623A602C2B58F298045450F051373FE961D9F083ACD48C72E7F504AA7")]
    [InlineData(false, true,
        "49FB6007AB5A1F1379BA818E3C543F64EA705770012C4F1AEC2D3043A05D6971",
        "0E58AAAFE3025B3EC973FC18472571007BDB78905B1C035A233E1E73B6706DEA")]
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
            : "1BCE82FB4455824A53A64165267D66A79324351AE79574AE509FB27E3C0A0831",
            Sha256Hex(level.Rgb));

        level.SemiBlendDisabled = true;
        level.Render(flow.Camera);
        Assert.Equal(orbit ? "D756CAE99866A944B67649D9DB0F61DA0AE591A0E967AFFEA8BBFC450ECE0452"
            : "98B9AD3514C30F1501C5C37E68FC9771B02BD917966023C34E38F5B5047B2D08",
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
        "9607AA6AEB2CD3241D81B9D50BB151E6265ABDD2E75B5AD802A9DF162B4F8721",
        "9F66E93758290ECEDB8C7558616F5FD4964D561A87AEBF915EA1CEBEE4679BD8")]
    [InlineData(false, "default",
        "A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0",
        "D35FD90A77184EF5CFCFAACDC313DA5DF3DB06072B388B4C5FFD2144B53EE041")]
    [InlineData(true, "no-texture-animations",
        "2491AB5B1DAE0DC8C3E5CE7CF922A4EFA7704AF2E1E28BBFB9E0C3E7A94498CB",
        "04293A15B3FD4F6D7DFFDC77BA62A3D86AD123788C5B5FB967DEC1B54E7E3A06")]
    [InlineData(false, "no-texture-animations",
        "708E777CDDD43C8062E18650BAFAA074AC7D780FD93E324912B43C18B79076A6",
        "EF3C2DC156A2551A9648240B24BF864833CF6A9751D7DAF72391AD6818622FDB")]
    [InlineData(true, "no-semi-blend",
        "F15F82F5B32901A886656ABC988CB3F4C33A94546DB2ED73C9CDC8873983FD44",
        "958AECA527DD91C10C15C2636CF09BA5BBBA53F9620999DCF131208E1A6F3FD5")]
    [InlineData(false, "no-semi-blend",
        "7BACD069D7F472EFE5E26036A0A8B6123AB3FD5E146C1B322209AF7F3207E86D",
        "C3A31628EE8B4CEFED1881BC5812D241C32478F830801BCCBBFE4D8FC24D411C")]
    [InlineData(true, "no-props-animated",
        "9D1193BE32E27EEBFBA847494BF12FF2EB60C2BDC46FFBCEC037DBF4C4E44EF7",
        "B3071D530E72464364027049CE93A61042FDBCC0933DA6534A1337E17F5B9903")]
    [InlineData(false, "no-props-animated",
        "F33220915674BAC144B8ED93B6C1859FF3111630A2B4603B69A5AD4D27B61102",
        "00690674C695E597112A15CE0B16E6688B53A08515BECEFE298ECB74BFAF7130")]
    [InlineData(true, "no-props-animated-blend-on",
        "2947A736DCF9272061FCBE42F740153F8163F58BD6096BA26B43D857521400C1",
        "76663DC76E5855FF54710A9A8E50962E95E829895972B948F97DDDE54C78563C")]
    [InlineData(false, "no-props-animated-blend-on",
        "DD95ECF11D3604D4ED2869C8CABAA8B1FF94DFFBD725345FB66697508A5E2EB2",
        "6DAE10E361E7D113D3F39853B90DC670439C576472AB8846858F807D83494994")]
    [InlineData(true, "no-props-frozen",
        "3395492C69102A32F2CD68D17BF3C5F44A53DDDF7F50D49EF1572E0335AA3A67",
        "3C670755807067B5E7981B4EBB0A3D8F8E0746B48D8B24ECAE22D0006D02DF51")]
    [InlineData(false, "no-props-frozen",
        "C786DD77A6F414BCD3B1F6579EAD3D14DDE2079AF2E0DCAE6CE898F4C8883F4C",
        "49FB6007AB5A1F1379BA818E3C543F64EA705770012C4F1AEC2D3043A05D6971")]
    [InlineData(true, "no-props-frozen-blend-on",
        "68782734870E3394EAB219FC5EF661030A6AE7537C97ACD89F7091F113017B1D",
        "331C715623A602C2B58F298045450F051373FE961D9F083ACD48C72E7F504AA7")]
    [InlineData(false, "no-props-frozen-blend-on",
        "FACBC6FFB570A8F5FA32852519824C26905646048503980AFA768D7D1CDBF511",
        "0E58AAAFE3025B3EC973FC18472571007BDB78905B1C035A233E1E73B6706DEA")]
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
        // Todo 255b ports the retail owner-block placement basis (gBuildNodePlacement), so the shipped
        // kind-0x5D laser-impact emitters draw from their retail anchor: 66 queued tiles in the orbit
        // control, 65 in the chase projection (64 pre-255b); 54 pixels change in the orbit control,
        // 57 in the chase projection (52/54 pre-255b).
        Assert.Equal(orbit ? 66 : 65, level.LastPointTiles.Count);
        Assert.Equal(orbit ? 54 : 57, changed);
        Assert.Equal(expectedHash, Sha256Hex(after));
    }

    [ConftTheory]
    [InlineData(10, 40, 90.0, 169, 142, 320, 220)] // Home-base aircraft sign (retail C eye).
    [InlineData(11, 41, 0.0, 113, 147, 143, 200)]  // Home-base tank sign (retail C eye).
    [InlineData(147, 29, 0.0, 100, 118, 151, 210)] // Neutral outpost claim sign (retail C eye).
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
