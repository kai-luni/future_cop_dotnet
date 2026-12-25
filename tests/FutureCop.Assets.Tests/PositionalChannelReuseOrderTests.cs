using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PositionalChannelReuseOrderTests
{
    private static (LevelScene Scene, SoundMixer Mixer) CreateScene()
    {
        var mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0, 0, 0);
        return (scene, mixer);
    }

    [ConftFact]
    public void RegistryCallbacks_ReuseMostRecentlyStoppedChannel()
    {
        CheckReleaseOrder(0, 1);
        CheckReleaseOrder(1, 0);
    }

    private static void CheckReleaseOrder(int first, int second)
    {
        var (scene, mixer) = CreateScene();
        var alloc = Assert.IsType<Func<int, int, int, int, int>>(scene.ObjectRegistry.AllocPositionalSoundChannel);
        var stop = Assert.IsType<Action<int, int>>(scene.ObjectRegistry.StopSoundChannel);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(i, alloc(0x28, 0x40000001 + i, 0x800, 0));
            Assert.Equal((0x40000001 + i, (byte)0x28), mixer.PositionalChannel(i));
        }

        stop(0x40000001 + first, first);
        stop(0x40000001 + second, second);
        stop(0x40000001 + second, second);
        Assert.Equal(second, alloc(0x28, 0x40000004, 0x800, 0));
        Assert.Equal(first, alloc(0x28, 0x40000005, 0x800, 0));
        Assert.Equal((0x40000004, (byte)0x28), mixer.PositionalChannel(second));
        Assert.Equal((0x40000005, (byte)0x28), mixer.PositionalChannel(first));
        Assert.Equal((0x40000003, (byte)0x28), mixer.PositionalChannel(2));
        stop(0x40000004, second);
        Assert.Null(mixer.PositionalChannel(second));
        Assert.Equal((0x40000005, (byte)0x28), mixer.PositionalChannel(first));
        Assert.Equal((0x40000003, (byte)0x28), mixer.PositionalChannel(2));
    }

    [ConftFact]
    public void RegistryCallbacks_InitialAndResetOrderCapacityAndFailedLookup()
    {
        var (scene, mixer) = CreateScene();
        var alloc = Assert.IsType<Func<int, int, int, int, int>>(scene.ObjectRegistry.AllocPositionalSoundChannel);
        var stop = Assert.IsType<Action<int, int>>(scene.ObjectRegistry.StopSoundChannel);
        void Fill()
        {
            Assert.Equal(-1, alloc(0x01, 0x40000100, 0x50000, 0));
            for (int i = 0; i < SoundMixer.MaxPositionalChannels; i++)
            {
                int owner = 0x40000100 + i;
                Assert.Equal(i, alloc(0x28, owner, 0x50000, 0));
                Assert.Equal((owner, (byte)0x28), mixer.PositionalChannel(i));
            }
            Assert.Equal(-1, alloc(0x28, 0x40000200, 0x50000, 0));
        }
        Fill();
        stop(0x40000100, 0);
        stop(0x40000101, 1);
        Assert.Equal(-1, alloc(0x01, 0x40000200, 0x50000, 0));
        Assert.Equal(1, alloc(0x28, 0x40000201, 0x50000, 0));
        Assert.Equal(0, alloc(0x28, 0x40000202, 0x50000, 0));
        stop(0x40000201, 1);
        stop(0x40000202, 0);
        mixer.InitSoundState();
        Fill();
        stop(0x40000100, 0);
        stop(0x40000101, 1);
        mixer.StopAll();
        Fill();
    }
}
