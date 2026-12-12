using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class GroundObjectQueryTests
{
    private sealed class StubSurface : IGroundSurface
    {
        public int X { get; init; }
        public int Z { get; init; }
        public int Yaw() => 0;
    }

    private static Model ReadReal3DbbModel(int frames, int parts, params short[][] boxes)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(ChunkReader.TagValue("Cobj"));
        writer.Write(new byte[52]);
        writer.Write(ChunkReader.TagValue("4DGI"));
        writer.Write(16);
        writer.Write(0);
        writer.Write(0x08000000 | frames);
        writer.Write(ChunkReader.TagValue("3DBB"));
        writer.Write(16 + boxes.Length * 16);
        writer.Write(parts);
        writer.Write(-1);
        foreach (var box in boxes)
            foreach (short value in box)
                writer.Write(value);

        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static GroundObjectEntry CreateEntry(IGroundSurface surface, Model model, byte id,
        uint flags = 0x20000000u, Vec3? radiusCenter = null, short radius = 16, int tx = 840, int ty = 151, int tz = -620)
    {
        var entry = new GroundObjectEntry(surface, model, id)
        {
            Flags = flags,
            RadiusCenter = radiusCenter ?? new Vec3(1000, 535, -300),
            Radius = radius,
            BoxIndex = 0,
        };
        entry.Matrix[0] = 0x10000;
        entry.Matrix[4] = 0x10000;
        entry.Matrix[8] = 0x10000;
        entry.Matrix[9] = tx;
        entry.Matrix[10] = ty;
        entry.Matrix[11] = tz;
        return entry;
    }

    [Fact]
    public void LiveEntry_BoxWalkStartsAtThePoseFrameIndex_NotAtFrameZero()
    {
        // 8006320C.c:61: offset = (t->index << 4) + 8, where t->index is the instance frame index
        // lh(obj + 0x70): func_80013AF0 zeroes it (gInitModelInstance.c:87) and func_800175F8
        // advances it (gSetModelFrame.c:70-76). Two frames, one part: stride 32 (one box per frame),
        // so base 0 walks frame 0's box and base 1 walks frame 1's box. Both boxes share their top
        // and half sizes; only the x centre differs (0 vs 200 << 4), so a probe distinguishes them.
        var model = ReadReal3DbbModel(2, 1,
            new short[] { 0, 16, 0, 1, 4, 1, 0, 0x100 },
            new short[] { 200, 16, 0, 1, 4, 1, 0, 0x100 });
        Assert.Equal((1, 32), (model.CollisionPartCount, model.CollisionPartStride));

        var surface = new StubSurface();
        short frame = 0;
        var identity = new int[9];
        identity[0] = identity[4] = identity[8] = 0x10000;
        var entry = GroundObjectEntry.ForEntity(surface, model, 55, () => new GroundObjectPose(
            0x20000000u, identity, 0, 0, 0, new Vec3(0, 0, 0), 400, frame));
        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(entry));

        var frame0Box = new Vec3(0, 0, 0);
        var frame1Box = new Vec3(200 << 4, 0, 0);

        // Frame 0: box 0 hits at its rounded top, the frame-1 box is out of reach.
        Assert.Equal(0, entry.BoxIndex);
        Assert.Equal(256, Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(frame0Box)).Height);
        Assert.Null(registry.ProbeGroundObjects(frame1Box));
        Assert.Equal(0, entry.BoxIndex);

        // Frame 1: the live pose moves the base of the walk - the frame-1 box hits and the frame-0
        // box must now miss (a fixed base of 0 would report the opposite on both probes).
        frame = 1;
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(frame1Box));
        Assert.Same(surface, hit.Surface);
        Assert.Equal(256, hit.Height);
        Assert.Null(registry.ProbeGroundObjects(frame0Box));
        Assert.Equal(1, entry.BoxIndex);

        // Back to frame 0: the base follows the live value again.
        frame = 0;
        Assert.Equal(256, Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(frame0Box)).Height);
        Assert.Null(registry.ProbeGroundObjects(frame1Box));
    }

    [Fact]
    public void FlagClearAndExactRadiusMissAndLeaveOutputVectorUntouched()
    {
        // Mirrors leaf_ai_r4_harness.c:600 (@leaf 8006320C): flagless and exact-radius candidates miss.
        var model = ReadReal3DbbModel(2, 2,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 60, 19, 1, 4, 1, 0, 0 }, new short[8]);
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var registry = new MapObjectRegistry();
        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);

        var noFlag = CreateEntry(new StubSurface(), model, 40, flags: 0x10000000u);
        var exactRadius = CreateEntry(new StubSurface(), model, 41, radiusCenter: pos with { X = pos.X + 256 }, radius: 16);
        Assert.True(registry.RegisterGroundObject(noFlag));
        Assert.True(registry.RegisterGroundObject(exactRadius));

        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);
    }

    [Fact]
    public void MultiBoxSkipsFirstBoxAndReturnsFirstHitWithRoundedHeightAndId()
    {
        // Strided 3DBB (2 frames per part -> stride 32): part 0 would match at height 512 but must be skipped.
        var multiModel = ReadReal3DbbModel(2, 4,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 5, 60, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 61, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 60, 19, 1, 4, 1, 0, 0 }, new short[8]);
        Assert.Equal((4, 32), (multiModel.CollisionPartCount, multiModel.CollisionPartStride));

        var secondModel = ReadReal3DbbModel(1, 1, new short[] { 9, 68, 19, 1, 12, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var firstSurface = new StubSurface();
        var secondSurface = new StubSurface();
        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(firstSurface, multiModel, 42)));
        Assert.True(registry.RegisterGroundObject(CreateEntry(secondSurface, secondModel, 43)));

        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(firstSurface, hit.Surface);
        Assert.Equal(1280, hit.Height);
        Assert.Equal((byte)42, hit.Id);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);

        // One unit below the vertical threshold misses and leaves normal untouched.
        var missNormal = new Vec3(-11, -22, -33);
        Assert.Null(registry.ProbeGroundObjects(pos with { Y = pos.Y - 1 }, ref missNormal));
        Assert.Equal(new Vec3(-11, -22, -33), missNormal);
    }

    [Fact]
    public void MultiBoxWithOnlyFirstBoxMatchingMissesBecauseFirstBoxIsSkipped()
    {
        var model = ReadReal3DbbModel(1, 2,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 },
            new short[] { 5, 60, 19, 1, 4, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(new StubSurface(), model, 44)));
        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);
    }

    [Fact]
    public void SingleBoxModelTestsBoxZeroWithoutSkipping()
    {
        var model = ReadReal3DbbModel(1, 1, new short[] { 9, 16, 19, 1, 4, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var surface = new StubSurface();
        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(surface, model, 42)));

        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(surface, hit.Surface);
        Assert.Equal(512, hit.Height);
        Assert.Equal((byte)42, hit.Id);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);
    }

    [Fact]
    public void RotatedPose_UsesTransposedViewMatrixAndMapsHitBackWithOriginalMatrix()
    {
        // C transfer (8006320C.c:59-60, func_80018860, func_80019470, func_8001A81C, func_8001A970):
        // Yaw 90 deg pose: m[2] = -0x10000, m[4] = 0x10000, m[6] = 0x10000, rest 0, t = (0, 0, 0).
        // gTransposeMatrix3x3 (func_80019470) produces view rotation:
        //   v[0..2] = (0, 0, 0x10000), v[3..5] = (0, 0x10000, 0), v[6..8] = (-0x10000, 0, 0).
        // With t = (0, 0, 0), tx = ty = tz = 0.
        // gTransformPointQ16(view, (1600, 512, -320), &local):
        //   local.x = Fmul(1600, 0) + Fmul(512, 0) + Fmul(-320, -0x10000) + 0 = 320
        //   local.y = Fmul(1600, 0) + Fmul(512, 0x10000) + Fmul(-320, 0) + 0 = 512
        //   local.z = Fmul(1600, 0x10000) + Fmul(512, 0) + Fmul(-320, 0) + 0 = 1600
        // Box 0 = (20, 16, 100, 1, 4, 1), single-box model (n = 1 -> box 0 is not skipped):
        //   |320 - (20 << 4)| = 0 <= 16, |1600 - (100 << 4)| = 0 <= 16, 512 + 0x200 = 1024 >= (16 - 4) << 4 = 192.
        //   (Forward rotation without transpose would give local = (-320, 512, -1600) and miss.)
        // Hit height via original matrix gTransformPointQ16(&t->matrix, &local, &result):
        //   local.y = (16 + 4) << 4 = 320
        //   result.y = Fmul(320, m[1]=0) + Fmul(320, m[4]=0x10000) + Fmul(1600, m[7]=0) + m[10]=0 = 320
        //   height = (320 + 0x80) & -0x100 = 448 & -256 = 256.
        var model = ReadReal3DbbModel(1, 1, new short[] { 20, 16, 100, 1, 4, 1, 0, 0 });
        var pos = new Vec3(1600, 512, -320);
        var surface = new StubSurface();
        var entry = new GroundObjectEntry(surface, model, 77)
        {
            Flags = 0x20000000u,
            RadiusCenter = pos,
            Radius = 16,
            BoxIndex = 0,
        };
        entry.Matrix[2] = -0x10000;
        entry.Matrix[4] = 0x10000;
        entry.Matrix[6] = 0x10000;

        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(entry));

        var normal = new Vec3(-11, -22, -33);
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(surface, hit.Surface);
        Assert.Equal((byte)77, hit.Id);
        Assert.Equal(256, hit.Height);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);
    }

    [Fact]
    public void RotatedAndTranslatedPose_AppliesNegatedTransposedTranslation()
    {
        // Proves the -(R^T * t) term of gBuildViewMatrix (func_80018860, func_8001A81C):
        // Same yaw 90 deg rotation (m[2]=-0x10000, m[4]=0x10000, m[6]=0x10000), t = (1000, 200, 500).
        // gMulMatrixVector(R^T, t):
        //   (R^T * t).x = Fmul(1000, 0) + Fmul(200, 0) + Fmul(500, -0x10000) = -500 -> tx = 500
        //   (R^T * t).y = Fmul(1000, 0) + Fmul(200, 0x10000) + Fmul(500, 0) = 200 -> ty = -200
        //   (R^T * t).z = Fmul(1000, 0x10000) + Fmul(200, 0) + Fmul(500, 0) = 1000 -> tz = -1000
        // World pos = (2600, 712, 180):
        //   local.x = -180 + 500 = 320, local.y = 712 - 200 = 512, local.z = 2600 - 1000 = 1600.
        //   (Dropping -(R^T * t) gives local.x = -180, wrong sign gives -680; both miss box 0 at x=320.)
        // Hit height via original matrix:
        //   local.y = (16 + 4) << 4 = 320, result.y = 320 + m[10](200) = 520
        //   height = (520 + 0x80) & -0x100 = 648 & -256 = 512.
        var model = ReadReal3DbbModel(1, 1, new short[] { 20, 16, 100, 1, 4, 1, 0, 0 });
        var pos = new Vec3(2600, 712, 180);
        var surface = new StubSurface();
        var entry = new GroundObjectEntry(surface, model, 88)
        {
            Flags = 0x20000000u,
            RadiusCenter = pos,
            Radius = 16,
            BoxIndex = 0,
        };
        entry.Matrix[2] = -0x10000;
        entry.Matrix[4] = 0x10000;
        entry.Matrix[6] = 0x10000;
        entry.Matrix[9] = 1000;
        entry.Matrix[10] = 200;
        entry.Matrix[11] = 500;

        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(entry));

        var normal = new Vec3(-11, -22, -33);
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(surface, hit.Surface);
        Assert.Equal((byte)88, hit.Id);
        Assert.Equal(512, hit.Height);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);
    }

    [Fact]
    public void MixedRotationPose_MapsHitBackWithRowOneAndReturnsMatrixWordsThreeToFive()
    {
        // Pitch-plus-yaw pose so that m[1] != m[3] and m[5] != m[7]; the pure-yaw cases above
        // cannot tell the row-1 words of the back-map (8006320C.c:75) from the normal words
        // (8006320C.c:77). cos 45 deg = sin 45 deg = 0xB504 = 46340 in Q16:
        //   m = [0, 0xB504, 0xB504, 0, 0xB504, -0xB504, -0x10000, 0, 0], t = (2000, 200, 500).
        // Fmul(a, b) = (a * b) >> 16 (floored for negative products).
        // View translation -(R^T * t) (gBuildViewMatrix, func_80018860 / func_8001A81C):
        //   vtx = -(Fmul(2000, 0) + Fmul(200, 0xB504) + Fmul(500, 0xB504)) = -(0 + 141 + 353) = -494
        //   vty = -(Fmul(2000, 0) + Fmul(200, 0xB504) + Fmul(500, -0xB504)) = -(141 - 354) = 213
        //   vtz = -(Fmul(2000, -0x10000) + Fmul(200, 0) + Fmul(500, 0)) = 2000
        // World pos = (400, 651, 500); gTransformPointQ16(view, pos, &local) (func_8001A970):
        //   local.x = Fmul(651, 0xB504) + Fmul(500, 0xB504) - 494 = 460 + 353 - 494 = 319
        //   local.y = Fmul(651, 0xB504) + Fmul(500, -0xB504) + 213 = 460 - 354 + 213 = 319
        //   local.z = Fmul(400, -0x10000) + 2000 = -400 + 2000 = 1600
        // Box 0 = (20, 16, 100, 1, 4, 1), single-box model: |319 - 320| = 1 <= 16,
        // |1600 - 1600| = 0 <= 16, 319 + 0x200 = 831 >= 192. local.y = (16 + 4) << 4 = 320.
        // Hit height via the original matrix, row 1 (m[1], m[4], m[7]) plus m[10]:
        //   result.y = Fmul(319, 0xB504) + Fmul(320, 0xB504) + Fmul(1600, 0) + 200
        //            = 225 + 226 + 0 + 200 = 651; height = (651 + 0x80) & -0x100 = 768.
        //   (Row 0 words m[3], m[5] instead: 0 + 226 + Fmul(1600, -0xB504) + 200 = -706 -> -768.)
        // Normal = matrix words 3..5 = (0, 0xB504, -0xB504); words 1, 4, 7 would give
        // (0xB504, 0xB504, 0). Without m[10] the height would be 512.
        var model = ReadReal3DbbModel(1, 1, new short[] { 20, 16, 100, 1, 4, 1, 0, 0 });
        var pos = new Vec3(400, 651, 500);
        var surface = new StubSurface();
        var entry = new GroundObjectEntry(surface, model, 99)
        {
            Flags = 0x20000000u,
            RadiusCenter = pos,
            Radius = 16,
            BoxIndex = 0,
        };
        entry.Matrix[1] = 0xB504;
        entry.Matrix[2] = 0xB504;
        entry.Matrix[4] = 0xB504;
        entry.Matrix[5] = -0xB504;
        entry.Matrix[6] = -0x10000;
        entry.Matrix[9] = 2000;
        entry.Matrix[10] = 200;
        entry.Matrix[11] = 500;

        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(entry));

        var normal = new Vec3(-11, -22, -33);
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(surface, hit.Surface);
        Assert.Equal((byte)99, hit.Id);
        Assert.Equal(768, hit.Height);
        Assert.Equal(new Vec3(0, 0xB504, -0xB504), normal);
    }
}
