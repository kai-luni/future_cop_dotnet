using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The lob arithmetic of func_8005E624 and the beam segment of func_8006B23C: both need the retail
/// arctangent table, so these tests pin the table down first and then the shapes it produces.
/// </summary>
public sealed class LobAndBeamTests
{
    [Fact]
    public void TheArctangentTableMatchesTheRetailImage()
    {
        // D_8009E0A0 is a 1025-entry half-word table of atan(i / 1024) in 12-bit units. Only a table
        // read from the image can satisfy all three anchors.
        // atan(i / 1024) in 12-bit units (4096 = full turn): 14.04 degrees at 0.25, 26.57 at 0.5,
        // 45 at 1.0 -> 160, 302, 512.
        Assert.Equal(0, MechTables.Atan(0));
        Assert.Equal(160, MechTables.Atan(256));
        Assert.Equal(302, MechTables.Atan(512));
        Assert.Equal(512, MechTables.Atan(1024));
        // Monotonically non-decreasing across the whole table.
        for (int i = 1; i <= 1024; i++)
            Assert.True(MechTables.Atan(i) >= MechTables.Atan(i - 1), $"table drops at {i}");
    }

    [Fact]
    public void Atan2FollowsTheFourQuadrants()
    {
        // func_80095C30: (x, y) -> 12-bit angle, 0 along +y, quarter turns at the axes.
        Assert.Equal(0x000, LobMotion.Atan2(0, 1024) & 0xFFF);
        Assert.Equal(0x400, LobMotion.Atan2(1024, 0) & 0xFFF);
        Assert.Equal(0x200, LobMotion.Atan2(1024, 1024) & 0xFFF);
        Assert.Equal(0x800, LobMotion.Atan2(0, -1024) & 0xFFF);
        Assert.Equal(0xC00, LobMotion.Atan2(-1024, 0) & 0xFFF);
    }

    [Fact]
    public void ASolvedLobPointsFromTheMuzzleTowardTheTarget()
    {
        // A flat lob over a distance of 2048 units: the horizontal velocity must point at the target
        // and the vertical one must be non-negative, i.e. the shot rises first.
        var src = new[] { 0, 0, 0 };
        var dst = new[] { 0, 0, 2048 };
        var v = LobMotion.Solve(16, src, dst, 0x40);

        Assert.True(v[2] > 0, $"planar velocity should aim along +z, got {v[2]}");
        Assert.True(v[1] > 0, $"a lobbed shot must rise, got y={v[1]}");
    }

    [Fact]
    public void ALobAlwaysRisesWhateverTheTargetHeight()
    {
        // func_8005E624:181-185 takes the cosine, negates it when negative and uses the absolute value,
        // so the vertical word is |cos| * speed and can never point down. A lob always arcs upward,
        // which is what the port reproduces - including for a target below the muzzle.
        var src = new[] { 0, 0, 0 };
        foreach (var dy in new[] { -1024, 0, 1024 })
        {
            var v = LobMotion.Solve(16, src, new[] { 0, dy, 2048 }, 0x40);
            Assert.True(v[1] > 0, $"target dy={dy}: a lob must rise, got y={v[1]}");
            Assert.True(v[0] != 0 || v[2] != 0, $"target dy={dy}: no horizontal velocity, got ({v[0]}, {v[2]})");
        }
    }

    [Theory]
    // Goldens of the retail machine code: each row is func_8005E624 of SLUS_007.39 executed
    // instruction by instruction (scratch MIPS interpreter over the unmodified EXE, GTE LZCS/LZCR
    // only - the one GTE use, in func_80095900) with these exact arguments; not derived from the port.
    // Row 1 is the production slot-3 call of GrenadeSlot3Tests (lifted muzzle -> muzzle + facing axis,
    // registry speed 13 << 4, arc 0xC00 << 4).
    [InlineData(208, 686888, 8982, 1022406, 752420, 7638, 1021602, 0xC000, 28821, 55344, -354)]
    [InlineData(208, 0, 0, 0, 0x40000, 0, 0x30000, 0xC000, 48514, 14697, 36385)]
    [InlineData(208, -0x200000, 0x30000, 0x150000, -0x1D0000, 0x10000, 0x138000, 0xC000, 52491, 21202, -26247)]
    [InlineData(16, 0x50000, -0x8000, -0x20000, 0x57000, 0x12000, -0x2C000, 0x8000, 2418, 58, -4146)]
    public void TheLobSolverMatchesTheRetailMachineCode(int angle, int sx, int sy, int sz, int dx, int dy,
        int dz, int scale, int vx, int vy, int vz)
    {
        var v = LobMotion.Solve(angle, new[] { sx, sy, sz }, new[] { dx, dy, dz }, scale);
        Assert.Equal(new[] { vx, vy, vz }, v);
    }

    [Theory]
    // gScaleDefinitionSubrecordFields.c:33 (func_800607B8, asm 0x800607BC-0x800607E8), run on both
    // registry halves by gRegistryLoad.c:85-86: def + 0x12 = (s16)def[0x12] / 300, a C division that
    // truncates toward zero. 4096 is the word every shipped 0x20 (mortar) record carries.
    [InlineData(4096, 13)]
    [InlineData(-4096, -13)]
    [InlineData(299, 0)]
    [InlineData(300, 1)]
    [InlineData(32767, 109)]
    [InlineData(-32768, -109)]
    public void TheRegistryHoldsTheSpeedWordDividedBy300(int fileWord, int registryWord)
    {
        var half = new ShotDefinition(
            SectionId: 0x49, Half: 0, Action: 4, Flags: 0, ModelId: 1, ObjWord00: 0,
            DamageWord: 0, SpeedWord: fileWord, AltSpeed: 0, ArcWord: 0xC00, ObjWord0E: 0, ObjWord12: 0,
            SoundId: 0, SecondaryColumn: 0, Burst: 0, ReloadTicks: 0, GapTicks: 0, RecordOffset: 0,
            Resources: Array.Empty<ResourceReference>());
        Assert.Equal(registryWord, half.RegistrySpeedWord);
    }

    [Fact]
    public void TheFileSpeedWordWouldReachTheGuardedZeroDivisor()
    {
        // With the unscaled file word (4096 << 4) the retail machine code executes `break 7` at
        // 0x8005E8B8 for this same production call (s0 = 0, negative a0 rescale). The port's Divu
        // continues with LO = 0xFFFFFFFF (deviation, the console locks up in the BIOS instead) and
        // lands on a flat launch; the registry word of the test above is what retail solves with.
        var v = LobMotion.Solve(4096 << 4, new[] { 686888, 8982, 1022406 },
            new[] { 752420, 7638, 1021602 }, 0xC000);
        Assert.Equal(0, v[1]);
    }

    [Fact]
    public void ABeamEndsAlongItsDirectionAtTheRequestedReach()
    {
        // The range is a raw word; the retail endpoint uses the shift order in func_8006B23C:340-342.
        var half = new ShotDefinition(
            SectionId: 0x3F, Half: 0, Action: 0x0A, Flags: 0, ModelId: 1, ObjWord00: 0,
            DamageWord: 0, SpeedWord: 0, AltSpeed: 0, ArcWord: 6144, ObjWord0E: 0, ObjWord12: 0,
            SoundId: 0, SecondaryColumn: 0, Burst: 0, ReloadTicks: 0, GapTicks: 0, RecordOffset: 0,
            Resources: Array.Empty<ResourceReference>());

        var beam = new Beam(half, 100, 200, 300, new[] { 0, 0, 0x10000 }, 6144);

        Assert.Equal(100, beam.End.X);
        Assert.Equal(200, beam.End.Y);
        Assert.Equal(300 + 98304, beam.End.Z);
        Assert.Equal(6144, beam.Length);
    }

    [Theory]
    // func_8006B23C:340-342: v38 = v58 + (((axis >> 4) * signedRange) >> 8).
    [InlineData(0, 65536, 6144, 0, 98304)]
    [InlineData(-12345, 23457, 17, -52, 97)]
    [InlineData(65536, -65536, -16, -256, 256)]
    [InlineData(1, -1, 255, 0, -1)]
    [InlineData(16777216, -16777216, 6144, -8388608, -8388608)]
    public void BeamEndUsesTheRetailShiftOrder(int axisX, int axisZ, int range, int dx, int dz)
    {
        var half = new ShotDefinition(
            SectionId: 0x3F, Half: 0, Action: 0x0A, Flags: 0, ModelId: 1, ObjWord00: 0,
            DamageWord: 0, SpeedWord: 0, AltSpeed: 0, ArcWord: range, ObjWord0E: 0, ObjWord12: 0,
            SoundId: 0, SecondaryColumn: 0, Burst: 0, ReloadTicks: 0, GapTicks: 0, RecordOffset: 0,
            Resources: Array.Empty<ResourceReference>());

        var beam = new Beam(half, 100, 200, 300, new[] { axisX, 0, axisZ }, range);

        Assert.Equal((100 + dx, 200, 300 + dz), beam.End);
        Assert.Equal(range, beam.Length);
    }

    [Fact]
    public void ABeamExpiresAfterItsVisibleFrames()
    {
        var half = new ShotDefinition(
            SectionId: 0x3F, Half: 0, Action: 0x0A, Flags: 0, ModelId: 1, ObjWord00: 0,
            DamageWord: 0, SpeedWord: 0, AltSpeed: 0, ArcWord: 8, ObjWord0E: 0, ObjWord12: 0,
            SoundId: 0, SecondaryColumn: 0, Burst: 0, ReloadTicks: 0, GapTicks: 0, RecordOffset: 0,
            Resources: Array.Empty<ResourceReference>());
        var beam = new Beam(half, 0, 0, 0, new[] { 0, 0, 0x10000 }, 8);

        for (int i = 0; i < Beam.LifeFrames; i++)
        {
            Assert.False(beam.Expired, $"beam expired after {i} of {Beam.LifeFrames} frames");
            beam.Advance();
        }
        Assert.True(beam.Expired);
    }
}
