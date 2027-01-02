using System.Text;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// <see cref="CameraGroundAnchor"/> against the retail instruction words of
/// <c>gUpdateCameraAnchor</c> (<c>func_80066C9C</c>) and <c>gGetViewGroundAnchor</c>
/// (<c>func_80069580</c>) in <c>SLUS_007.39</c>.
/// </summary>
/// <remarks>
/// <para>
/// Every expected value in <see cref="RetailVectors"/> was produced by executing the retail
/// instruction words themselves, not by the C#: a scratch MIPS interpreter fetched the function
/// bytes from the disc image at <c>0x80066C9C</c> / <c>0x80069580</c> and ran them against synthetic
/// RAM (a <c>*gCamera</c> record carrying the six words below, an entity with <c>+0x54</c> and the
/// <c>+0xAC</c> sub-block, <c>D_800A3190</c>, <c>D_8009F834</c>; the three <c>jal</c> targets were
/// replaced by <c>jr $ra</c> and <c>gSampleCellWindow</c>'s <c>a0/a1</c> were recorded). The vectors
/// therefore carry retail truncation, 32-bit wrapping and the sign branch for each case.
/// </para>
/// <para>
/// <see cref="RetailInstructionWordsMatchThePortedListing"/> pins the disc bytes the port was read
/// from; it compares the exact words of the height clamp, the division guard, both multiplies,
/// the stores and the reader.
/// </para>
/// </remarks>
public sealed class CameraGroundAnchorTests
{
    /// <summary>
    /// Name, view index, entity +0x54, camera +0x70/+0x74/+0x78, eye +0x7C/+0x80/+0x84, then the
    /// retail results: pair word 0 (z), pair word 4 (x), gSampleCellWindow arg0 (cell z) and arg1
    /// (cell x), D_8009F834 bytes [0]/[1], reader triple x and z.
    /// </summary>
    public static IEnumerable<object[]> RetailVectors()
    {
        // Pitch 0x14A (sin 0x7C3B, cos 0xDFA7), yaw 0: back-axis along -z, positive height clamps to v = 0.
        yield return new object[] { "pitch29 yaw0 positive height", 0, 4096, 0, 31803, 57255, 73728, 106496, 212992, 21262, 73728, -2, -2, 254, 254, 73728, 21262 };
        // Same view, negative height: the plane moves down to y = -0x800, so the ground point moves away.
        yield return new object[] { "pitch29 yaw0 negative height", 0, -2048, 0, 31803, 57255, 73728, 106496, 212992, 17575, 73728, -2, -2, 254, 254, 73728, 17575 };
        // Eye below the plane (dy <= 0 half) with a positive rate: the magnitude is v - eye and the product is negated.
        yield return new object[] { "dy negative rate positive", 0, -1024, 4369, 31803, 8738, 209715, -2048, 279620, 279902, 209856, 0, -1, 0, 255, 209856, 279902 };
        // Yaw 0x400 (90 degrees): back-axis along -x; first stays at eye z and second moves.
        yield return new object[] { "pitch29 yaw1024", 0, 4096, 57255, 31803, 0, 73728, 106496, 212992, 212992, -118002, -1, -3, 255, 253, -118002, 212992 };
        // Second view: index 1 selects the other pair and the other 0x190-byte coverage block.
        yield return new object[] { "second view index 1", 1, 4096, 57255, 31803, 0, 73728, 106496, 212992, 212992, -118002, -1, -3, 255, 253, -118002, 212992 };
        // Negative rate with the eye above the plane: FMULU result negated (rate <= 0 branch).
        yield return new object[] { "rate negative dy positive", 0, 4096, 9029, -31803, 26505, 73728, 106496, 212992, 301750, 103964, 0, -2, 0, 254, 103964, 301750 };
        // dy == 0 takes the blez half with magnitude 0: the anchor is the eye itself.
        yield return new object[] { "dy zero rate positive", 0, -2048, 4369, 31803, 8738, 209715, -2048, 279620, 279620, 209715, 0, -1, 0, 255, 209715, 279620 };
        yield return new object[] { "dy negative rate negative", 0, -1024, 4369, -31803, 8738, 209715, -2048, 279620, 279339, 209575, 0, -1, 0, 255, 209575, 279339 };
        yield return new object[] { "dy zero rate negative", 0, -2048, 4369, -31803, 8738, 209715, -2048, 484675, 484675, 209715, 1, -1, 1, 255, 209715, 484675 };
        // rate = INT_MIN: divisor 0xC0000000, 0x80000000 / divisor = 0, so a3 = 0 and the anchor is the eye.
        yield return new object[] { "rate INT_MIN reciprocal zero", 0, 4096, 57255, -2147483648, 31803, 73728, 106496, 212992, 212992, 73728, -1, -2, 255, 254, 73728, 212992 };
        // Odd products: FMULU and FMUL both truncate the 64-bit product, the signed one toward negative infinity.
        yield return new object[] { "fmulu truncation", 0, 4096, 1267611, 149130, 619825, 19088743, 124076833, 36984440, -478709960, -1035563609, -3655, -7903, 185, 33, -1035563609, -478709960 };
        // rate 2 and 3: divisor 1, reciprocal 0x80000000; the 64-bit product exceeds bit 47 and wraps.
        yield return new object[] { "fmulu wrap rate 2", 0, 4096, 1267611, 2, 619825, 19088743, 124076833, 36984440, 2136661840, 599447402, 16299, 4571, 171, 219, 599447402, 2136661840 };
        yield return new object[] { "fmulu wrap rate 3 negative height", 0, -1024, 1267611, 3, 619825, 19088743, 124076833, 36984440, 1819311440, -49569430, 13878, -381, 54, 131, -49569430, 1819311440 };
        yield return new object[] { "fmul negative products", 0, 4096, -1267611, 149130, -619825, 19088743, 124076833, 36984440, 552678840, 1073741095, 4214, 8189, 118, 253, 1073741095, 552678840 };
        // Negative anchors: sra 17 then -2, and the stored bytes are the low 8 bits.
        yield return new object[] { "negative anchor origin bytes", 0, 4096, 65536, 65536, 65536, -3145728, 2097152, -3145728, -5242880, -5242880, -42, -42, 214, 214, -5242880, -5242880 };
        // +0x54 = INT_MIN: -t wraps to INT_MIN, the masked add wraps to 0 (not Math.Min).
        yield return new object[] { "height INT_MIN", 0, -2147483648, 57255, 31803, 0, 73728, 106496, 212992, 212992, -118002, -1, -3, 255, 253, -118002, 212992 };
        yield return new object[] { "height INT_MAX", 0, 2147483647, 57255, 31803, 0, 73728, 106496, 212992, 212992, -118002, -1, -3, 255, 253, -118002, 212992 };
        // Unit back-axes: first = -FMUL(a3, 0xFFFF), second = eye.x - FMUL(a3, 1) = -1 shows the signed shift rounds down.
        yield return new object[] { "axis odd product", 0, 4096, 1, 98304, 65535, 0, 196608, 0, -131068, -1, -3, -3, 253, 253, -1, -131068 };
    }

    [Theory]
    [MemberData(nameof(RetailVectors))]
    public void ProjectionMatchesRetailInstructions(
        string name, int index, int height54, int axisX, int axisY, int axisZ, int eyeX, int eyeY, int eyeZ,
        int first, int second, int cellZ, int cellX, int byteZ, int byteX, int tripleX, int tripleZ)
    {
        var camera = new CameraGroundAnchorCamera(axisX, axisY, axisZ, eyeX, eyeY, eyeZ);
        var table = new CameraGroundAnchorTable(2);
        var other = index ^ 1;

        var pair = table.Update(index, camera, height54);

        Assert.Equal((first, second), (pair.First, pair.Second));
        Assert.Equal(((first, second)), (table[index].First, table[index].Second));
        Assert.Equal(default(CameraGroundAnchorPair), table[other]);
        Assert.Equal((second, first), (pair.X, pair.Z));
        Assert.Equal((cellZ, cellX), (pair.CellZ, pair.CellX));
        Assert.Equal((byteZ, byteX), (pair.OriginByteZ, pair.OriginByteX));
        Assert.Equal((tripleX, 0, tripleZ), table.Read(index));
        Assert.Equal((tripleX, tripleZ), table.ReadAll()[index]);
    }

    /// <summary>
    /// <c>|rate| &lt;= 1</c> leaves the <c>sra 1</c> divisor at zero and the retail reaches its
    /// <c>break 7</c> guard (<c>80066D44</c> when the rate is positive on the dy &gt; 0 half or
    /// non-positive on the dy &lt;= 0 half, otherwise <c>80066D8C</c>) before storing anything.
    /// </summary>
    [Theory]
    [InlineData(0, 4096, 57255, 0, 31803, 73728, 106496, 212992, "80066D44")]
    [InlineData(0, 4096, 57255, -1, 31803, 73728, 106496, 212992, "80066D44")]
    [InlineData(0, 4096, 57255, 1, 57255, 73728, 106496, 212992, "80066D8C")]
    [InlineData(0, -1024, 4369, 0, 8738, 209715, -2048, 279620, "80066D8C")]
    [InlineData(0, -1024, 4369, -1, 8738, 209715, -2048, 279620, "80066D8C")]
    [InlineData(0, -1024, 4369, 1, 8738, 209715, -2048, 279620, "80066D44")]
    public void ZeroDivisorIsTheRetailBreak7Trap(int index, int height54, int axisX, int axisY, int axisZ,
        int eyeX, int eyeY, int eyeZ, string breakAddress)
    {
        var camera = new CameraGroundAnchorCamera(axisX, axisY, axisZ, eyeX, eyeY, eyeZ);

        var error = Assert.Throws<DivideByZeroException>(() => CameraGroundAnchor.Project(camera, height54));

        Assert.Contains("break 7 at " + breakAddress, error.Message);
        Assert.Contains("+0x74 = " + axisY, error.Message);
    }

    /// <summary>
    /// The trap fires before the store: a view whose camera record reaches the guard keeps its previous pair.
    /// </summary>
    [Fact]
    public void Break7LeavesThePreviousPairInTheTable()
    {
        var table = new CameraGroundAnchorTable(2);
        var before = table.Update(1, new CameraGroundAnchorCamera(57255, 31803, 0, 73728, 106496, 212992), 4096);

        Assert.Throws<DivideByZeroException>(() =>
            table.Update(1, new CameraGroundAnchorCamera(57255, 0, 31803, 73728, 106496, 212992), 4096));

        Assert.Equal(before, table[1]);
        Assert.Equal(new CameraGroundAnchorPair(0, 0), table[0]);
        Assert.Equal((0, 0), table.ReadAll()[0]);
    }

    /// <summary>
    /// The reader contract of <c>func_80069580</c>: the stored word 4 becomes x, word 0 becomes z
    /// and y is forced to zero; each view reads its own entry.
    /// </summary>
    [Fact]
    public void ReaderMapsSecondWordToXAndFirstWordToZ()
    {
        var table = new CameraGroundAnchorTable(2);
        table.Update(0, new CameraGroundAnchorCamera(57255, 31803, 0, 73728, 106496, 212992), 4096);
        table.Update(1, new CameraGroundAnchorCamera(0, 31803, 57255, 73728, 106496, 212992), -2048);

        // Both triples are retail vectors from RetailVectors ("pitch29 yaw1024" and "pitch29 yaw0 negative height").
        Assert.Equal((-118002, 0, 212992), table.Read(0));
        Assert.Equal((73728, 0, 17575), table.Read(1));
        Assert.Equal(new[] { (-118002, 212992), (73728, 17575) }, table.ReadAll());
    }

    /// <summary>
    /// Word-for-word check of the retail bytes the port follows: the height clamp
    /// (<c>negu/sra/and/addu/subu</c>), the divisor and its <c>break 7</c> guard, <c>multu</c> and
    /// <c>mult</c>, the <c>sra 17</c>/<c>-2</c> origins, the <c>sw</c>/<c>sb</c> stores and the
    /// reader's three stores. Without the executable the check returns unless FC_REQUIRE_RETAIL=1.
    /// </summary>
    [Fact]
    public void RetailInstructionWordsMatchThePortedListing()
    {
        var exe = LoadSlus();
        if (exe == null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }
        Assert.Equal("PS-X EXE", Encoding.ASCII.GetString(exe, 0, 8));
        (uint Address, uint Word)[] words =
        {
            (0x80066CE8u, 0x00041823u), // negu $v1, $a0
            (0x80066CECu, 0x000317C3u), // sra $v0, $v1, 31
            (0x80066CF0u, 0x00431024u), // and $v0, $v0, $v1
            (0x80066CF4u, 0x8CA60080u), // lw $a2, 0x80($a1)
            (0x80066CF8u, 0x00441021u), // addu $v0, $v0, $a0
            (0x80066CFCu, 0x00C22023u), // subu $a0, $a2, $v0
            (0x80066D00u, 0x18800007u), // blez $a0, .L80066D20
            (0x80066D10u, 0x1C600019u), // bgtz $v1, .L80066D78
            (0x80066D1Cu, 0x00031823u), // negu $v1, $v1
            (0x80066D30u, 0x00031843u), // sra $v1, $v1, 1
            (0x80066D38u, 0x0043001Bu), // divu $zero, $v0, $v1
            (0x80066D3Cu, 0x14600002u), // bnez $v1, .L80066D48
            (0x80066D44u, 0x0007000Du), // break 7
            (0x80066D54u, 0x00820019u), // multu $a0, $v0
            (0x80066D70u, 0x00023823u), // negu $a3, $v0
            (0x80066DD4u, 0x00E20018u), // mult $a3, $v0
            (0x80066DF4u, 0x00461023u), // subu $v0, $v0, $a2
            (0x80066DF8u, 0xACA20000u), // sw $v0, 0($a1)
            (0x80066E00u, 0x00118C43u), // sra $s1, $s1, 17
            (0x80066E04u, 0x8C820070u), // lw $v0, 0x70($a0)
            (0x80066E0Cu, 0x00E20018u), // mult $a3, $v0
            (0x80066E24u, 0x2631FFFEu), // addiu $s1, $s1, -2
            (0x80066E40u, 0x00621823u), // subu $v1, $v1, $v0
            (0x80066E44u, 0x00039443u), // sra $s2, $v1, 17
            (0x80066E48u, 0x2652FFFEu), // addiu $s2, $s2, -2
            (0x80066E54u, 0xACA30004u), // sw $v1, 4($a1)
            (0x80066E5Cu, 0x0C019118u), // jal func_80064460
            (0x80066E70u, 0xA2110000u), // sb $s1, 0($s0)
            (0x80066E74u, 0xA2120001u), // sb $s2, 1($s0)
            (0x80069590u, 0x8C820000u), // lw $v0, 0($a0)
            (0x80069594u, 0xACA00004u), // sw $zero, 4($a1)
            (0x80069598u, 0xACA20008u), // sw $v0, 8($a1)
            (0x8006959Cu, 0x8C820004u), // lw $v0, 4($a0)
            (0x800695A4u, 0xACA20000u), // sw $v0, 0($a1)
        };
        foreach (var (address, word) in words)
        {
            var actual = BitConverter.ToUInt32(exe, (int)(address - 0x80010000u + 0x800u));
            Assert.Equal(word, actual);
        }
    }

    private static byte[]? LoadSlus()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("FUTURECOP_SLUS"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "git", "future-cop-lapd-ps1", "baseroms", "us", "SLUS_007.39"),
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return File.ReadAllBytes(c);
        return null;
    }

    private static LevelScene StartConftScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    [ConftFact]
    public void AdvanceSoloFrameUpdatesCameraRecordAndProjectedAnchorOnPitchedAndRaisedView()
    {
        var scene = StartConftScene();
        Assert.True(scene.ChaseCamera.HasCamera);
        var spawnAnchor = scene.ViewGroundAnchorTable[0];

        // Cycle preset 0 -> 1 -> 2 -> 3 -> 4 (pitch 0x1AE, offsetY 0x5000) through AdvanceSoloFrame.
        for (int i = 0; i < 4; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, ChaseCameraState.CameraButtonMask, AnalogPad.Digital);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }
        Assert.Equal(4, scene.ChaseCamera.State);

        // Put the player on raised ground (Y > 0x1FFFF) and advance production frames so
        // gUpdateChaseCamera eases pitch toward 0x1AE and follows the elevated walker.
        scene.Walker!.Y = 0x30000;
        for (int i = 0; i < 60; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        var camera = scene.ChaseCamera.AnchorCamera;
        var expected = CameraGroundAnchor.Project(camera, scene.PlayerUnit!.WorldY);
        var actual = scene.ViewGroundAnchorTable[0];

        Assert.Equal(0x1AE, scene.ChaseCamera.CameraPitch);
        Assert.Equal(expected, actual);
        Assert.NotEqual(spawnAnchor, actual);
        Assert.Equal(scene.ChaseCamera.Eye, (camera.EyeX, camera.EyeY, camera.EyeZ));
        Assert.Equal(-RetailAngles.SinCos(0x1AE).Sin, camera.AxisY);
        Assert.NotEqual((scene.Walker.X, scene.Walker.Z), actual.ToXZ());
    }

    [ConftFact]
    public void RenderCellWindowOriginUsesProjectedAnchorInsteadOfPlayerPosition()
    {
        var scene = StartConftScene();
        // CONFT pad 47 sits amid visible type-0x60 scene props (see DeferredScenePropTests).
        // Find the furthest-south prop on that column or the furthest-north prop so placing the
        // player just south of a 0x20000 cell edge puts a visible prop in column 4 of the
        // projected window [pair.CellZ .. pair.CellZ + 4] while excluding it from [playerCellZ .. playerCellZ + 4].
        var pad = scene.PurchasePads!.FindPad(47)!;
        int padCellX = pad.WorldX >> 17;
        int padCellZ = pad.WorldZ >> 17;
        var prop = scene.ObjectRegistry.SceneRenderProps
            .OfType<SceneProp>()
            .First(p => p.ModelId > 0 && Math.Abs(p.Row - padCellX) <= 1 && Math.Abs(p.Column - padCellZ) <= 1);

        int boundaryZ = (prop.Column - 2) << 17;
        int walkerX = prop.Row << 17;
        int walkerZ = boundaryZ - 0x4000;
        int ground = LevelGround.Height(scene.Map, walkerX, 0x100000, walkerZ, out _);

        scene.AttachWalker(new MechBody { X = walkerX, Y = ground, Z = walkerZ, Angle = 0, Form = 0 });
        scene.Walker!.Y = 0x40000;
        for (int i = 0; i < 8; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        var pair = scene.ViewGroundAnchorTable[0];
        int playerCellZ = (scene.Walker.Z >> 17) - 2;
        Assert.Equal(prop.Column - 5, playerCellZ);
        Assert.True(pair.CellZ >= prop.Column - 4, $"Expected projected CellZ >= {prop.Column - 4}, got {pair.CellZ}");
        Assert.True(prop.Column - pair.CellZ < 5, "Prop should sit inside the projected 5x5 window.");

        // Render with the viewer camera looking toward +Z (Yaw 0): the projected origin brings
        // prop.Column into the 5x5 cell window while the player-position origin would exclude it.
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        int visibleAtProjected = scene.VisibleSceneProps;
        int playerCellX = (scene.Walker.X >> 17) - 2;
        var rotation = Gte.Load(scene.LastView!.Value with { Tx = 0, Ty = 0, Tz = 0 });
        var eye = scene.Eye;
        var playerWindow = CellWindow.Sample(scene.Map, eye.X, eye.Y, eye.Z, playerCellZ, playerCellX, 1, rotation);
        int visibleAtPlayer = 0;
        foreach (var candidate in scene.ObjectRegistry.SceneRenderProps)
        {
            if (candidate is PlacedProp placed && (placed.ObjectFlags & 0x20) != 0) continue;
            if (candidate is MoverObject mover && (mover.ObjectFlags & 0x20) != 0) continue;
            int row = candidate.Row - playerCellX;
            int col = candidate.Column - playerCellZ;
            if ((uint)row < 5 && (uint)col < 5 && playerWindow[row * 5 + col].Mask != 0)
                visibleAtPlayer++;
        }
        Assert.True(visibleAtProjected > visibleAtPlayer,
            $"Expected projected cell window ({pair.CellZ}, {pair.CellX}) to include more visible props than player window ({playerCellZ}, {playerCellX}): {visibleAtProjected} vs {visibleAtPlayer}");
    }

    [ConftFact]
    public void AdvanceSplitFrameUpdatesSecondPlayerAnchorFromItsOwnCamera()
    {
        var scene = StartConftScene();
        scene.EnableSecondPlayer();

        var p1 = scene.Walker!;
        var p2 = scene.SecondPlayer!;
        p2.X = p1.X + 0x40000;
        p2.Y = 0x30000;
        p2.Z = p1.Z + 0x20000;
        p2.Angle = 0x400; // 90 degrees yaw, distinct from P1

        // Press Select on port 1 only so P2 transitions to preset 1 while P1 stays at preset 0.
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital,
            ChaseCameraState.CameraButtonMask, AnalogPad.Digital);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Equal(0, scene.ChaseCamera.State);
        Assert.Equal(1, scene.SecondChaseCamera.State);
        Assert.True(scene.SecondChaseCamera.HasCamera);

        var p1Cam = scene.ChaseCamera.AnchorCamera;
        var p2Cam = scene.SecondChaseCamera.AnchorCamera;
        Assert.NotEqual(p1Cam, p2Cam);

        var expectedP1 = CameraGroundAnchor.Project(p1Cam, scene.PlayerUnit!.WorldY);
        var expectedP2 = CameraGroundAnchor.Project(p2Cam, scene.SecondPlayerUnit!.WorldY);
        Assert.Equal(expectedP1, scene.ViewGroundAnchorTable[0]);
        Assert.Equal(expectedP2, scene.ViewGroundAnchorTable[1]);
        Assert.NotEqual(expectedP1, expectedP2);
        Assert.NotEqual((p2.X, p2.Z), scene.ViewGroundAnchorTable[1].ToXZ());
    }

    [ConftFact]
    public void SpawnDistanceGateUsesProjectedAnchorInsteadOfPlayerPosition()
    {
        var scene = StartConftScene();
        var reg = scene.ObjectRegistry;

        // Elevate player onto raised ground (Y > 0x1FFFF) and settle the chase camera so the
        // projected anchor on y = 0 lies farther than 0x1FFFF from (walker.X, 0, walker.Z).
        scene.Walker!.Y = 0x30000;
        for (int i = 0; i < 60 && scene.ChaseCamera.FollowHeight != scene.Walker.Y; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(scene.Walker.Y, scene.ChaseCamera.FollowHeight);

        var anchor = scene.ViewGroundAnchorTable[0].ToXZ();
        Assert.Equal(anchor, Assert.Single(scene.CurrentViewGroundAnchors));
        Assert.False(SpawnTableFactory.IsWithinGroundRange((anchor.X, 0, anchor.Z), (scene.Walker.X, scene.Walker.Z)),
            "Expected elevated view anchor to sit outside 0x1FFFF of the walker's feet X/Z.");

        // Place a CONFT flag-4 deferred owner at the projected anchor (distance 0 <= 0x1FFFF from
        // the projected anchor, > 0x1FFFF from player X/Z) and drive one production frame.
        var owner = new MapOccupancySubject
        {
            Id = 5004,
            DeferSpawnWord = 99,
            X = anchor.X,
            Y = 0,
            Z = anchor.Z,
        };
        Assert.Equal(0, reg.TrySpawnAtOwner(owner, column: 0x1F, arg2: null, row: 0, arg4: 0));
        var wrapper = Assert.Single(reg.DeferredSpawnNodes);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, reg.ListHeads[5]);
    }
}
