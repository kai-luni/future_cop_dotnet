using System.Globalization;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 349: the retail fixed-point flight basis in <see cref="ShotMotion.FlightBasis"/>
/// (func_800193F8, gBuildBasisFromAxis.c:52-60): row0 = normalize(dz, 0, -dx) through
/// func_8001A180 (gNormalizeVector.c:96-129, zero sum skips the store), row1 = the GTE cross
/// func_80010974(axis, row0) with the 4-bit shifts (gGteCrossProduct.c:9-14,29-68), row2 = the
/// axis unchanged. The expected words come from the real retail builder run under qemu-mipsel
/// in tests/host/unit-movers (run_basis_axes, with the reciprocal table the real func_80019828
/// initialized from the SLUS); the cross product there is the SOFTWARE GTE reference of
/// harness.c:113-123, not hardware. The old float path (double ratios with Math.Round and a +X
/// fallback at zero horizontal length) changes words on every one of these axes.
/// </summary>
public sealed class ShotFlightBasisFixedPointTests
{
    /// <summary>label -> (axis words, basis words) from the qemu unit-movers run.</summary>
    private static Dictionary<string, (int[] Axis, int[] Basis)> ReadBasisVectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "unit-movers.vectors");
        var result = new Dictionary<string, (int[], int[])>();
        foreach (var line in File.ReadLines(path))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length == 0 || !f[0].StartsWith("basis_", StringComparison.Ordinal))
                continue;
            var words = f[1..].Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            result[f[0]] = (words[..3], words[3..]);
        }
        return result;
    }

    [Fact]
    public void FlightBasisMatchesTheRetailBuilderOnAxialAndObliqueAxes()
    {
        var vectors = ReadBasisVectors();
        Assert.Equal(9, vectors.Count);
        foreach (var (label, (axis, expected)) in vectors)
            Assert.Equal(expected, ShotMotion.FlightBasis(axis));
        // Every one of these axes changes at least one word under the old float path, so the
        // comparison above fails when the double-ratio rounding is restored (mutation-proven).
    }

    [Fact]
    public void VerticalAxisLeavesTwoZeroRowsAndTheAxisUnchanged()
    {
        // func_8001A180 skips the store for a zero sum, so normalize(0, 0, 0) leaves row0 zero
        // and the GTE cross of anything with zero is zero - no invented horizontal row.
        var basis = ShotMotion.FlightBasis(new[] { 0, 0x10000, 0 });
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 0x10000, 0 }, basis);
        Assert.NotEqual(0x10000, basis[0]);   // the old +X fallback row
        Assert.NotEqual(-0x10000, basis[5]); // the old (0, 0, -65536) second row

        // Distinct from an all-zero launch vector: gInitKind15Projectile.c:150-156 replaces that
        // with (0, 0, 0x10000) before the builder is called, so retail never passes it here.
        Assert.Equal(new int[9], ShotMotion.FlightBasis(new[] { 0, 0, 0 }));
    }

    [ConftFact]
    public void LiveLobShotDrawBasisMatchesTheHostVerifiedWords()
    {
        // The production fire path (pad -> AdvanceSoloFrame -> LevelWeapons lob spawn), the same
        // lane scene as Kind15SpinAndOccupancyTests: walker east-facing south of outpost 113.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var walker = scene.Walker!;
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        weapons.LockedTarget = () => null;
        weapons.Equip(new byte[] { 0x20, 0x14, 0 });
        Shot? shot = null;
        for (int i = 0; i < 6 && shot is null; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
            shot = weapons.Shots.FirstOrDefault();
        }
        Assert.NotNull(shot);

        // The captured direction of this non-spinning lob shot (pinned scenario; the host run
        // basis_shot_lob0x20 carries the same axis).
        Assert.Equal(new[] { 30256, 58100, -372 }, shot.Direction);
        Assert.Null(weapons.ShotBasis(shot)); // the mover has not spun it yet

        // Compare the draw basis to the retail builder's own words for that axis (qemu run),
        // not to another call to FlightBasis.
        var expected = ReadBasisVectors()["basis_shot_lob0x20"].Basis;
        Assert.Equal(expected, scene.ShotDrawBasis(shot));
    }
}
