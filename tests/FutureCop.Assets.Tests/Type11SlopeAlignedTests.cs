using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regression tests for the default-set slope-aligned type-11 spawn branch
/// (<c>gInitType11Entity.c:163-169</c>) on <see cref="CsacUnitSpawner"/> /
/// <see cref="SpawnedCsacUnit"/>. The synthetic tests use synthetic records and synthetic
/// surface/probe delegates and make no shipped-record claim (every shipped record carries
/// <c>+0x25 == 0</c>, pinned separately by
/// <see cref="DeferredScenePropTests.NoShippedType11RecordTakesTheSlopeAlignedBranch"/>).
/// The one retail-driven test, <see cref="FlaggedSceneRecord_TakesTheSlopeBranchThroughTheRealLevelSceneSetup"/>,
/// patches a disc copy to prove the production <see cref="LevelScene"/> setup binds the terrain
/// probe (PR #93 review finding 4, todo 184b).
/// </summary>
public sealed class Type11SlopeAlignedTests
{
    private static EntityRecord MakeSyntheticType11Record(
        int id,
        int x,
        int y,
        int z,
        sbyte selector,
        byte flag25,
        short angle26,
        int lift28,
        int modelId = 1)
    {
        var source = new byte[0x2C];
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0x00), (ushort)id);
        source[0x04] = SpawnedCsacUnit.Type11EntityType;
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x0C), y);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x10), z);
        source[0x1C] = 1;
        source[0x24] = unchecked((byte)selector);
        source[0x25] = flag25;
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(0x26), angle26);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x28), lift28);

        return new EntityRecord(
            Id: id,
            Type: SpawnedCsacUnit.Type11EntityType,
            X: x,
            Y: y,
            Z: z,
            Flags: 0,
            Health: 0x100,
            Team: 1,
            Container: EntityContainer.Csac,
            HeaderOffset: 0,
            ChunkOffset: 0,
            Source: source,
            Scripts: Array.Empty<int>(),
            Resources: new[] { new ResourceReference("Cobj", modelId) });
    }

    /// <summary>
    /// Synthetic-record proof of <c>gInitType11Entity.c:163-169</c> on the production
    /// <see cref="CsacUnitSpawner"/> spawn path (<c>Register</c> -&gt; <c>ApplyCommandById</c> -&gt;
    /// <c>Drain</c> -&gt; <see cref="SpawnedCsacUnit"/>):
    /// <list type="number">
    /// <item>Maps <c>tACT +0x24</c> selector <c>2</c> to rank <c>0</c> (<c>:153-161</c>) and runs
    /// <c>pos.y = gQuerySurfaceHeight(&amp;pos, sel) + base</c> (<c>:162</c>) before probing.</item>
    /// <item>When <c>tACT +0x25 &amp; 1 != 0</c>, calls <c>gGetGroundHeight(&amp;pos, &amp;out, 0, 0)</c>
    /// at that <c>(X, surfaceY + lift, Z)</c> and overwrites <c>pos.y = probe.Height + lift</c>
    /// (<c>:163-164</c>).</item>
    /// <item>Builds <c>_type11Basis</c> via <c>gBuildBasisFromPair(&amp;out, &amp;vec, basis)</c>
    /// (<c>func_800192AC</c>, <c>gBuildBasisFromPair.c:49-55</c>) with <c>vec = (cos, 0, sin)</c>
    /// from <c>gSinCos(angle)</c> (<c>func_8001846C</c>, <c>:165-169</c>), and publishes that basis
    /// through <see cref="SpawnedCsacUnit.FillBasis"/>, <see cref="SpawnedCsacUnit.CollisionCoordOf"/>,
    /// and <see cref="SpawnedCsacUnit.GroundObjectPose"/>.</item>
    /// </list>
    /// </summary>
    [Fact]
    public void SyntheticSlopeBitRecord_DrivesCsacSpawnerDrain_WithCArithmeticSlopeBasisAndHeight()
    {
        const int recordX = 0x123400;
        const int recordY = 0x7777;
        const int recordZ = 0x234500;
        const sbyte selector = 2; // :153-161 -> rank 0
        const int surfaceHeightAtRank0 = 0x12000;
        const int lift = -0x0400;
        const int probedGroundHeight = 0x15400;
        const short angle = 0x317; // non-axis-aligned angle so sin and cos are both non-trivial

        // Genuine PS1 16.16 unit surface normal on a tilted slope, normalized by func_8001A180.
        int[] rawNormal = { 18000, 61000, -15500 };
        COracle.Normalize(rawNormal);
        var slopeNormal = new Vec3(rawNormal[0], rawNormal[1], rawNormal[2]);

        var model = new Model { Id = 1 };
        model.FrameBounds.Add(new short[] { 120, -240, 360, 0, 0, 0, 0, 64 });

        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var world = new EntityWorld();

        Vec3? probedInput = null;
        int surfaceRankSeen = int.MinValue;
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x457), world)
        {
            ResolveModel = id => id == 1 ? model : null,
            QuerySurfaceHeight = (x, z, rank) =>
            {
                surfaceRankSeen = rank;
                Assert.Equal((recordX, recordZ), (x, z));
                return rank == 0 ? surfaceHeightAtRank0 : -999999;
            },
            ProbeGround = pos =>
            {
                probedInput = pos;
                return new GroundProbe(probedGroundHeight, slopeNormal, Attribute: 0, SurfaceWritten: true);
            },
        };

        var record = MakeSyntheticType11Record(
            id: 901,
            x: recordX,
            y: recordY,
            z: recordZ,
            selector: selector,
            flag25: 0x01,
            angle26: angle,
            lift28: lift);

        var slot = spawner.Register(record, new CsacSpawnerParameters(
            RespawnDelayRaw: -1, MaxConcurrent: 1, InitialFlags: 0, InitialCount: 1));
        Assert.NotNull(slot);
        Assert.True(spawner.ApplyCommandById(901, CsacUnitSpawner.CommandQueueBurst, 1));
        Assert.Equal(1, spawner.Drain(0));

        var unit = Assert.Single(spawner.SpawnedUnits);
        Assert.Equal(SpawnedCsacUnit.Type11EntityType, unit.EntityType);
        Assert.Equal(1, registry.LiveObjects.Count);
        Assert.Contains(unit, world.Units);

        // :153-162 ran before :164 and passed (X, surfaceY + lift, Z) into gGetGroundHeight.
        Assert.Equal(0, surfaceRankSeen);
        Assert.Equal(new Vec3(recordX, surfaceHeightAtRank0 + lift, recordZ), probedInput);

        // :164: pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base.
        int expectedY = unchecked(probedGroundHeight + lift);
        Assert.Equal(expectedY, unit.Y);

        // :165-169: independent C transcription of gSinCos + gBuildBasisFromPair.
        int[] expectedBasis = COracle.SlopeBasis(rawNormal, angle);
        int[] actualBasis = new int[9];
        unit.FillBasis(actualBasis);
        Assert.Equal(expectedBasis, actualBasis);
        Assert.Equal(expectedBasis, unit.GroundObjectPose().Basis);

        // Non-vacuity: the slope basis differs from both the :171-180 yaw basis and identity.
        int[] yawOnlyBasis = COracle.YawBasis(angle);
        Assert.NotEqual(yawOnlyBasis, actualBasis);
        Assert.NotEqual(ModelPartPose.Identity, actualBasis);

        // CollisionCoordOf transforms the frame-0 bound centre through FillBasis.
        var expectedCoord = CollisionCoord.FromModel(recordX, expectedY, recordZ, model, 0, expectedBasis);
        var actualCoord = unit.CollisionCoordOf();
        Assert.Equal((expectedCoord.X, expectedCoord.Y, expectedCoord.Z), (actualCoord.X, actualCoord.Y, actualCoord.Z));
        Assert.Equal(expectedBasis, actualCoord.PartPose!.Value.Matrix.W);
    }

    /// <summary>
    /// <c>gInitType11Entity.c:163</c> gates specifically on <c>flag &amp; 1</c> (bit 0 of
    /// <c>tACT +0x25</c>). When bit 0 is clear (even if another bit such as <c>0x02</c> is set),
    /// <c>gGetGroundHeight</c> must not run and the unit must keep the <c>:162</c> ranked surface
    /// height and the <c>:171-180</c> yaw basis.
    /// </summary>
    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0x02)]
    public void SyntheticSlopeBitCleared_TakesYawOnlyBranch_WithoutCallingProbeGround(byte flag25)
    {
        const sbyte selector = 1; // :153-161 -> rank -2
        const int surfaceHeightAtRankMinus2 = -0x2000;
        const int lift = 0x0500;
        const short angle = 0x620;

        int probeCalls = 0;
        var spawner = new CsacUnitSpawner(new MapObjectRegistry(), new RetailRandom(0x457), new EntityWorld())
        {
            QuerySurfaceHeight = (_, _, rank) => rank == -2 ? surfaceHeightAtRankMinus2 : -999999,
            ProbeGround = _ =>
            {
                probeCalls++;
                return new GroundProbe(0x99999, new Vec3(0, 0x10000, 0), 0, true);
            },
        };

        var record = MakeSyntheticType11Record(
            id: 902,
            x: 0x100000,
            y: 0,
            z: 0x100000,
            selector: selector,
            flag25: flag25,
            angle26: angle,
            lift28: lift);

        var slot = spawner.Register(record, new CsacSpawnerParameters(-1, 1, 0, 1))!;
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, spawnMode: 1));

        Assert.Equal(0, probeCalls);
        Assert.Equal(surfaceHeightAtRankMinus2 + lift, unit.Y);

        var actualBasis = new int[9];
        unit.FillBasis(actualBasis);
        Assert.Equal(COracle.YawBasis(angle), actualBasis);
    }

    /// <summary>
    /// When <c>+0x25 &amp; 1 != 0</c>, if <c>gGetGroundHeight</c> returns early without writing a
    /// normal (<see cref="GroundProbe.Normal"/> is null) or if the caller did not supply a
    /// normal probe (<see cref="CsacUnitSpawner.ProbeGround"/> is null), the unit falls back
    /// cleanly to the <c>:171-180</c> yaw basis without throwing.
    /// </summary>
    [Fact]
    public void SyntheticSlopeBitSet_FallsBackToYawMatrix_WhenNormalIsNullOrProbeIsAbsent()
    {
        const short angle = 0x400;
        const int surfaceY = 0x4000;
        const int probedY = 0x6000;
        const int lift = 0x0100;
        var expectedYaw = COracle.YawBasis(angle);

        var record = MakeSyntheticType11Record(
            id: 903,
            x: 0x100000,
            y: 0,
            z: 0x100000,
            selector: 0,
            flag25: 0x01,
            angle26: angle,
            lift28: lift);

        // Case 1: probe returns null Normal (gGetGroundHeight early return) -> probed Y + lift, yaw basis.
        var spawnerNullNormal = new CsacUnitSpawner
        {
            QuerySurfaceHeight = (_, _, _) => surfaceY,
            ProbeGround = _ => new GroundProbe(probedY, Normal: null, Attribute: 0, SurfaceWritten: false),
        };
        var slot1 = spawnerNullNormal.Register(record, new CsacSpawnerParameters(-1, 1, 0, 1))!;
        var unit1 = spawnerNullNormal.TrySpawn(slot1, spawnMode: 1)!;
        Assert.Equal(probedY + lift, unit1.Y);
        var basis1 = new int[9];
        unit1.FillBasis(basis1);
        Assert.Equal(expectedYaw, basis1);

        // Case 2: ProbeGround is null -> ranked surface Y + lift, yaw basis.
        var spawnerNoProbe = new CsacUnitSpawner
        {
            QuerySurfaceHeight = (_, _, _) => surfaceY,
        };
        var slot2 = spawnerNoProbe.Register(record, new CsacSpawnerParameters(-1, 1, 0, 1))!;
        var unit2 = spawnerNoProbe.TrySpawn(slot2, spawnMode: 1)!;
        Assert.Equal(surfaceY + lift, unit2.Y);
        var basis2 = new int[9];
        unit2.FillBasis(basis2);
        Assert.Equal(expectedYaw, basis2);
    }

    /// <summary>
    /// PR #93 review finding 4 (todo 184b): the slope-aligned arm must be reachable from the
    /// production scene setup, not only from a synthetic spawner. The test copies OVMP.MIS, sets
    /// tACT <c>+0x25</c> bit 0 on the Csac type-11 sign record 50 (the record
    /// <see cref="DeferredScenePropTests.OvmpType11Sign_SnapsToTheQueriedSurfaceHeightInsteadOfTheRecordY"/>
    /// drives) and runs the same Cfun-gate drive against the patched copy through the scene's own
    /// <see cref="CsacUnitSpawner"/> bindings: <c>gInitType11Entity.c:162</c> queries the ranked
    /// surface, <c>:163-164</c> re-derives pos.y with the scene-bound <c>gGetGroundHeight</c>
    /// (<c>func_80066F78</c>) probe at that height, and <c>:165-169</c> builds the basis with
    /// <c>gBuildBasisFromPair</c> (<c>func_800192AC</c>, <c>gBuildBasisFromPair.c:49-55</c>) from
    /// the probed normal. Without the LevelScene probe binding the same drive falls back to the
    /// <c>:171-180</c> yaw matrix, so this test fails there.
    /// </summary>
    [RetailFact]
    public void FlaggedSceneRecord_TakesTheSlopeBranchThroughTheRealLevelSceneSetup()
    {
        string mission = RetailMissions.Find("PA/OVMP.MIS")!;
        Assert.True(File.Exists(mission), "PA/OVMP.MIS is missing from the retail disc.");
        byte[] bytes = File.ReadAllBytes(mission);
        var shipped = MissionEntities.Parse(bytes).Single(r =>
            r.Id == 50 && r.Container == EntityContainer.Csac && r.Type == SpawnedCsacUnit.Type11EntityType);
        Assert.Equal(0, shipped.U8(0x25));               // the shipped byte (census-pinned)
        bytes[shipped.ChunkOffset + 8 + 0x25] |= 1;      // tACT +0x25 bit 0: the :163 slope gate
        string patched = Path.Combine(Path.GetTempPath(), $"ovmp-sign50-slope-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(patched, bytes);
            var scene = new LevelScene(patched) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableObjectives();
            var spawner = scene.CsacSpawner!;
            var slot = spawner.Slots.Single(s => s.Record.Id == 50);
            Assert.Equal(1, slot.Record.U8(0x25) & 1);   // the scene parsed the flagged record

            spawner.GatePredicate = (s, _) => s.Record.Id == 50;
            Assert.True(spawner.ApplyCommandById(50, CsacUnitSpawner.CommandQueueBurst, 1));
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

            var sign = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 50));
            // :162 ran first: pos.y = gQuerySurfaceHeight(&pos, sel) + base (selector 0 -> rank
            // -1, lift 0 on every PA record), and :163-164 probes gGetGroundHeight(&pos, &out, 0, 0)
            // at exactly that (X, surfaceY, Z) through the scene-bound func_80066F78 terrain probe.
            int surfaceY = LevelGround.PlacementHeight(scene.Map, sign.X, sign.Z, -1) ?? 0;
            var probe = MechGround.Probe(scene.Map, new Vec3(sign.X, surfaceY, sign.Z));
            Assert.True(probe.Normal.HasValue, "the terrain probe wrote no surface normal");
            Assert.Equal(probe.Height, sign.Y);
            // :165-169: gBuildBasisFromPair(&out, &vec, basis) from the probed normal and
            // vec = (cos, 0, sin) of the record yaw (tACT +0x26 = 0x800 here), checked against
            // the independent C transcription of the basis arithmetic.
            var normal = probe.Normal.Value;
            int[] expected = COracle.SlopeBasis(new[] { normal.X, normal.Y, normal.Z }, shipped.U16(0x26));
            int[] actual = LevelScene.UnitBasisOf(sign);
            Assert.Equal(expected, actual);
            // Non-vacuity: the :171-180 yaw matrix the unbound path falls back to differs.
            Assert.NotEqual(COracle.YawBasis(shipped.U16(0x26)), actual);
        }
        finally
        {
            File.Delete(patched);
        }
    }

    /// <summary>
    /// Independent C-arithmetic oracle for <c>gInitType11Entity.c:163-180</c>,
    /// <c>gBuildBasisFromPair.c:49-55</c> (<c>func_800192AC</c>),
    /// <c>gGteCrossProduct</c> (<c>func_80010974</c>), and
    /// <c>gNormalizeVector</c> (<c>func_8001A180</c>). Shares only the ROM trig lookup
    /// <see cref="RetailAngles.SinCos"/> (<c>func_8001846C</c>).
    /// </summary>
    private static class COracle
    {
        internal static int[] SlopeBasis(int[] normal, int angle)
        {
            var (sin, cos) = RetailAngles.SinCos(angle);
            int[] first = { normal[0], normal[1], normal[2] };
            int[] second = { cos, 0, sin };
            int[] row0 = GteCross(first, second);
            Normalize(row0);
            int[] row2 = GteCross(row0, first);
            return new[]
            {
                row0[0], row0[1], row0[2],
                first[0], first[1], first[2],
                row2[0], row2[1], row2[2],
            };
        }

        internal static int[] YawBasis(int angle)
        {
            var (sin, cos) = RetailAngles.SinCos(angle);
            return new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos };
        }

        /// <summary>func_80010974: operands >> 4 into s16 GTE registers, OP sf=1, MAC << 4 out.</summary>
        private static int[] GteCross(int[] a, int[] b)
        {
            long d1 = (short)(a[0] >> 4), d2 = (short)(a[1] >> 4), d3 = (short)(a[2] >> 4);
            long i1 = (short)(b[0] >> 4), i2 = (short)(b[1] >> 4), i3 = (short)(b[2] >> 4);
            return new[]
            {
                (int)((d2 * i3 - d3 * i2) >> 12) << 4,
                (int)((d3 * i1 - d1 * i3) >> 12) << 4,
                (int)((d1 * i2 - d2 * i1) >> 12) << 4,
            };
        }

        /// <summary>func_8001A180: leading-sign-bit scaling and reciprocal-root lookup.</summary>
        internal static void Normalize(int[] v)
        {
            int x = v[0], y = v[1], z = v[2];
            int m = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            int shift = m != 0 ? 0x1F - LeadingSignBits(m) : 0;
            if (shift >= 0x15)
            {
                shift -= 0x14;
                x >>= shift; y >>= shift; z >>= shift;
            }
            else
            {
                shift = 0x14 - shift;
                x <<= shift; y <<= shift; z <<= shift;
            }
            int sum = unchecked(Fmul(x, x) + Fmul(y, y) + Fmul(z, z));
            if (sum > 0)
            {
                int scale = ReciprocalRoot(sum);
                v[0] = Fmul(x, scale);
                v[1] = Fmul(y, scale);
                v[2] = Fmul(z, scale);
            }
        }

        private static int LeadingSignBits(int value)
        {
            uint u = value < 0 ? ~(uint)value : (uint)value;
            int n = 0;
            while (n < 32 && (u & 0x80000000u) == 0) { u <<= 1; n++; }
            return n;
        }

        private static int Fmul(int a, int b) => unchecked((int)(((long)a * b) >> 16));

        private static int ReciprocalRoot(int value)
        {
            int shift = 0x16 - (LeadingSignBits(value) & ~1);
            if (shift <= 0) shift = 0;
            int index = value >> (shift & 31);
            uint entry = RecipTable()[index];
            int mantissa = (int)((entry >> 5) << (int)(entry & 0x1F));
            return mantissa >> ((shift >> 1) & 31);
        }

        private static uint[]? _recip;
        private static uint[] RecipTable()
        {
            if (_recip is not null) return _recip;
            var table = new uint[0x400];
            for (uint input = 0; input < 0x400; input++)
            {
                uint remainder = 2, quotient = 0, carry = 0;
                for (int i = 32; i > 0; i--)
                {
                    quotient <<= 1;
                    if (carry != 0 || input < remainder) { remainder -= input; quotient |= 1; }
                    carry = remainder & 0x80000000u;
                    remainder <<= 1;
                }
                uint root = 0, rem2 = 0, val = quotient;
                int j = 0x17;
                do
                {
                    rem2 = (rem2 << 2) | (val >> 30);
                    root <<= 1;
                    uint trial = (root << 1) + 1;
                    val <<= 2;
                    if (rem2 >= trial) { rem2 -= trial; root++; }
                } while (--j != -1);
                uint value2 = root;
                int shift = 0x15;
                if (value2 != 0) shift -= LeadingSignBits(unchecked((int)value2));
                if (shift > 0) value2 >>= shift;
                table[input] = (value2 << 5) | unchecked((uint)shift);
            }
            return _recip = table;
        }
    }
}
