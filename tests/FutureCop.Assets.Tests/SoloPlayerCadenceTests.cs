using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public class SoloPlayerCadenceTests
{
    [ConftFact]
    public void HeldPrimaryMatchesRetailCadenceEvenWithoutLocomotionSubsteps()
    {
        // The PS1 cadence harness advances timers before polling slot 0 on each frame, and its 4Da row
        // is CONFT's 44a: the row carries that record's file words (reload 8, gap 0). The registry copy
        // the player fires from holds them after the load rule of
        // gScaleRegistryObjectFields.c:43-44, <c>(word &lt;&lt; 12) / 218</c>: 8 becomes 150 and 0 stays 0.
        string vectors = Path.Combine(AppContext.BaseDirectory, "golden", "cadence.vectors");
        int[] row = File.ReadLines(vectors).Single(line => line.StartsWith("4Da ", StringComparison.Ordinal))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(int.Parse).ToArray();
        var cadence = new WeaponCadence(row[0], WeaponCatalog.ScaleTimerWord(row[1]),
            WeaponCatalog.ScaleTimerWord(row[2]));
        int initialCycle = row[3], delta = row[4], frameCount = row[5];
        Assert.Equal(30, row[6]);                       // the harness row's raw-word rhythm
        Assert.Equal(150, cadence.ReloadTicks);
        Assert.Equal(0, cadence.GapTicks);
        // 150 ticks of reload at five ticks per frame: the second shot of the window lands on frame 30.
        int[] expectedFireFrames = { 0, 30 };
        int shotCount = expectedFireFrames.Length;

        string? mission = LevelSceneRetirementTests.FindMission();
        Assert.NotNull(mission);
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        const int slot = WeaponSlots.PrimarySlot;
        weapons.Equip(new byte[] { 0x10, 0x00, 0x20 });
        var record = weapons.RecordOf(slot);
        Assert.NotNull(record);
        Assert.Equal(0x44, record.HalfA.SectionId);
        Assert.Equal(0, record.HalfA.Half);
        Assert.Equal(cadence, record.HalfA.Cadence);
        weapons.Slots.Ammo[slot] = 100;
        weapons.Slots.Reserve[slot] = 0;
        weapons.Slots.Cycles[slot] = initialCycle;
        weapons.Slots.Timers[slot] = 0;

        var fireFrames = new List<int>();
        var seenShots = new HashSet<Shot>(ReferenceEqualityComparer.Instance);
        int carry = 0;
        for (int frame = 0; frame < frameCount; frame++)
        {
            // MenuFlow.Advance carries partial eight-tick locomotion steps between frames.
            carry += delta;
            int steps = carry / 8;
            carry %= 8;
            scene.HeldPadWord = WeaponInput.PrimaryMask;
            scene.AdvanceSoloFrame(delta, steps, scene.HeldPadWord, AnalogPad.Digital);

            // Older shots can expire in the same frame as a new dispatch.
            foreach (var shot in weapons.Shots)
                if (seenShots.Add(shot)) fireFrames.Add(frame);
        }

        Assert.True(expectedFireFrames.SequenceEqual(fireFrames),
            $"4Da: fired {fireFrames.Count} shots at [{string.Join(", ", fireFrames)}], " +
            $"expected {shotCount} at [{string.Join(", ", expectedFireFrames)}]");
    }

    [ConftFact]
    public void FrameTailRunsEveryFrameWithoutLocomotionSubsteps()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var walker = scene.Walker!;
        var pickups = scene.Pickups!;
        var pickup = Assert.Single(pickups.Items, item => item.SectionId == 100);
        (walker.X, walker.Y, walker.Z) = (pickup.X, pickup.Y, pickup.Z);

        // Keep this retail placement live and in contact for all 60 frames. An interval
        // longer than the run lets us observe each contact without a payout or retirement.
        const int frameCount = 60;
        pickup.Payload = WeaponPickups.Health;
        pickup.Accumulator = 0;
        pickup.Period = frameCount * pickups.FrameDelta + 1;

        var recoil = scene.Weapons!.Recoil;
        Assert.True(recoil.Trigger(WeaponRecoil.RecoilSlot, side: 0));
        int expectedRecoil = WeaponRecoil.Kick;
        int[] cameraPhases =
        {
            WeaponInput.PhasePressed, WeaponInput.PhaseHeld,
            WeaponInput.PhaseReleased, WeaponInput.PhaseIdle,
        };
        for (int frame = 0; frame < frameCount; frame++)
        {
            int delta = 1 + frame % 3; // Keep the kick positive throughout, with a varying delta.
            int phaseIndex = frame % cameraPhases.Length;
            uint flags = phaseIndex < 2 ? ChaseCameraState.CameraButtonMask : 0;

            scene.AdvanceSoloFrame(delta, steps: 0, flags, AnalogPad.Digital);

            expectedRecoil -= delta;
            Assert.Equal(expectedRecoil, recoil.Timers[0]);
            Assert.Equal((frame + 1) * pickups.FrameDelta, pickup.Accumulator);
            // Press, hold, release and idle are all distinct, so every frame must step the decoder.
            Assert.Equal(cameraPhases[phaseIndex], scene.ChaseCamera.ButtonPhase);
            Assert.Equal(0, scene.WalkerSteps);
        }
    }

    [ConftFact]
    public void ChaseCameraStepsWithoutFiringOrLocomotion()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();

        scene.AdvanceSoloFrame(1, steps: 0, ChaseCameraState.CameraButtonMask, AnalogPad.Digital);

        Assert.Equal(1, scene.ChaseCamera.State);
    }
}
