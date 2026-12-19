using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The fire path in the viewer scene: a fired projectile starts at the alternating arm muzzle, flies
/// along the aim with the integrator's step, disappears at its retail range, and leaves the mech form
/// change untouched.
/// </summary>
public class ShotSceneTests
{
    private static WireframeScene Scene(double shotSlowMotion = 1.0, double fireRateScale = 0.1)
    {
        var mis = TextureGoldenTests.FindRetailMis();
        Assert.NotNull(mis);
        return new WireframeScene(mis!, new ViewerOptions(Assembly: true, ShotSlowMotion: shotSlowMotion,
            FireRateScale: fireRateScale), 320, 240);
    }

    [RetailFact]
    public void FiringStartsAtAMuzzleAndMovesAlongTheAim()
    {
        var scene = Scene();
        Assert.NotEmpty(scene.Weapons);
        Assert.Equal(0, scene.ShotCount);

        scene.Fire();
        var first = Assert.Single(scene.Shots);
        Assert.Equal(first.Muzzle.X, first.X);
        Assert.Equal(first.Muzzle.Y, first.Y);
        Assert.Equal(first.Muzzle.Z, first.Z);
        Assert.Equal(first.Definition.ModelId, first.Model.Id);
        Assert.True(first.StepUnits > 0);

        // One tick covers StepUnits along the aim, whatever angle the viewer fires at.
        scene.AdvanceShotTicks(1);
        Assert.Equal(first.Muzzle.X + (((long)first.Direction[0] * first.StepUnits) >> 16),
            (long)first.X);
        Assert.Equal(first.Muzzle.Z + (((long)first.Direction[2] * first.StepUnits) >> 16),
            (long)first.Z);

        // Both arm instances take turns, like the two model records at state + 0x178.
        scene.Fire();
        Assert.Equal(2, scene.ShotCount);
        Assert.NotEqual(scene.Shots[0].Muzzle, scene.Shots[1].Muzzle);
    }

    [RetailFact]
    public void AShotDisappearsAtItsRetailRange()
    {
        var scene = Scene();
        scene.Fire();
        var shot = scene.Shots[0];
        // AdvanceShotTicks steps one 60 Hz frame, i.e. five retail ticks. The mover ramps unk84 from
        // StepWord (def + 0x12 << 1 while the alternate word is set) toward the limit unkD4 << 4 by
        // (def + 0x14 * delta) / 16 per tick (func_80035B7C:441-450), so the flight lies between the
        // terminal step and the constant start step of the leash (arc << 4 >> 4, ShotMotion).
        int slowest = (shot.Range + shot.StepUnits - 1) / shot.StepUnits;
        int fastest = (shot.Range + 5 * shot.SpeedWord - 1) / (5 * shot.SpeedWord);
        Assert.InRange(slowest, 2, 5000);

        int ticks = 0;
        while (scene.ShotCount > 0 && ticks < 5000)
        {
            scene.AdvanceShotTicks(1);
            ticks++;
        }
        Assert.Empty(scene.Shots);
        Assert.InRange(ticks, fastest, slowest);
    }

    [RetailFact]
    public void AdvancingTicksMovesEveryLiveShot()
    {
        var scene = Scene();
        scene.Fire();
        scene.CycleWeapon(1);
        scene.Fire();
        Assert.Equal(2, scene.ShotCount);
        var start = scene.Shots.Select(s => (s.X, s.Y, s.Z)).ToArray();
        scene.AdvanceShotTicks(3);
        for (int i = 0; i < scene.ShotCount; i++)
            Assert.NotEqual(start[i], (scene.Shots[i].X, scene.Shots[i].Y, scene.Shots[i].Z));
    }

    [RetailFact]
    public void WeaponCycleVisitsEveryDefinitionAndWraps()
    {
        var scene = Scene();
        var seen = new List<ShotDefinition>();
        for (int i = 0; i < scene.Weapons.Count; i++)
        {
            seen.Add(scene.Weapon!);
            scene.CycleWeapon(1);
        }
        Assert.Equal(scene.Weapons.Count, seen.Distinct().Count());
        Assert.Equal(seen[0], scene.Weapon);
        scene.CycleWeapon(-1);
        Assert.Equal(seen[^1], scene.Weapon);
    }

    [RetailFact]
    public void FormChangeStillRunsWhileShotsAreInFlight()
    {
        var scene = Scene();
        scene.Fire();
        var framing = scene.Framing;
        scene.Select(-1);                       // left = hover
        Assert.Equal(PlayerForm.Hover, scene.Form!.Target);
        scene.AdvanceForm((PlayerForm.FullProgress + PlayerForm.ProgressPerTick - 1) /
                          PlayerForm.ProgressPerTick);
        Assert.True(scene.Form!.IsHover);
        scene.Fire();
        Assert.Equal(2, scene.ShotCount);
        Assert.Equal(framing, scene.Framing);   // the camera does not jump because of the shots
        scene.AdvanceShotTicks(4);
        Assert.NotEmpty(scene.Shots);
    }

    [RetailFact]
    public void ModelModeHasNoFirePath()
    {
        var mis = TextureGoldenTests.FindRetailMis();
        Assert.NotNull(mis);
        var scene = new WireframeScene(mis!, new ViewerOptions(ModelId: 30), 320, 240);
        Assert.False(scene.Assembly);
        Assert.Contains("player assembly", scene.Fire());
        Assert.Equal(0, scene.ShotCount);
    }

    [RetailFact]
    public void ShotsContributeFacesInWireframeAndTexturedRendering()
    {
        var mis = TextureGoldenTests.FindRetailMis();
        Assert.NotNull(mis);
        // This test covers the draw path, not the flight: Render advances the live shots by the wall
        // clock since the last one (WireframeScene.AdvanceShots), so at retail speed a loaded machine
        // would move the projectile out of the fitted view between Fire and Render and the face count
        // would depend on the frame time. The slow-motion knob divides that step and leaves the
        // spawn position in frame.
        var wire = new WireframeScene(mis!,
            new ViewerOptions(Assembly: true, CameraDistanceMetres: 0, ShotSlowMotion: 300), 320, 240);
        wire.Fire();
        wire.Render(0);
        Assert.True(wire.ShotFaceCount > 0, "the projectile contributed no wireframe faces");

        var textured = new WireframeScene(mis!,
            new ViewerOptions(Assembly: true, Textured: true, CameraDistanceMetres: 0, ShotSlowMotion: 300),
            320, 240);
        textured.Fire();
        textured.Render(0);
        Assert.True(textured.ShotFaceCount > 0, "the projectile contributed no textured faces");
    }

    [RetailFact]
    public void AutoFireUsesTheWeaponCadence()
    {
        var scene = Scene(fireRateScale: 1.0);
        Assert.Equal(0, scene.ShotCount);
        var weapon = scene.Weapon!;
        Assert.Equal(1, weapon.Burst);
        // The cached def + 0x08 is the file word 8 after the load rule (8 << 12) / 218 = 150
        // (gScaleRegistryObjectFields.c:44, gRegistryLoad.c:85-86).
        Assert.Equal(150, weapon.ReloadTicks);

        // The trigger runs one 60 Hz frame per 1/60 s and drains five ticks of the reload per frame,
        // so the 150-tick timer of the cached word fires on every 30th frame.
        var frames = new List<int>();
        for (int frame = 0; frame < 61; frame++)
        {
            if (scene.AdvanceAutoFire(1.0 / 60.0) is not null) frames.Add(frame);
        }
        Assert.Equal(new[] { 0, 30, 60 }, frames);
        Assert.True(scene.ShotCount > 0);
    }

    [RetailFact]
    public void AutoFireStaysOffWithoutTheAssembly()
    {
        var mis = TextureGoldenTests.FindRetailMis();
        Assert.NotNull(mis);
        var scene = new WireframeScene(mis!, new ViewerOptions(ModelId: 30), 320, 240);
        Assert.Null(scene.AdvanceAutoFire(5.0));
        Assert.Equal(0, scene.ShotCount);
    }
}
