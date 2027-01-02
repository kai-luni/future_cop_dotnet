using System.Buffers.Binary;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class SpinningSceneVoiceFrameTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static string Joke => Path.Combine(Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!, "JOKE.MIS");

    private static LevelScene CreateScene(out SceneProp prop, out SoundMixer mixer)
    {
        var scene = new LevelScene(Joke);
        scene.EnableObjectives();
        prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 134);
        mixer = new SoundMixer(SoundBank.FromMisFile(Joke));
        scene.SfxMixer = mixer;
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        int x = prop.X, z = prop.Z;
        scene.SoundListener = () => (x, z, 0);
        return scene;
    }

    private static SceneNodePass DrawAt(LevelScene scene, int clock)
    {
        while (scene.PurchaseFrameTime < clock) scene.AdvanceDrawFrame();
        Assert.Equal(clock, scene.PurchaseFrameTime);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var pass = Assert.Single(scene.SceneNodePasses, p => p.Id == 134);
        Assert.NotEqual(0u, pass.Band & pass.CellMask);
        Assert.True(pass.Drawn);
        // QueueModel records actual submission, not just the admission flag.
        Assert.Contains(60, scene.LastPassModelIds);
        return pass;
    }

    private static (short X, short Y, short Z) Centre(byte[] disc, int frame)
    {
        var bytes = disc.AsSpan(0x193ec0 + 16 + frame * 16);
        return (BinaryPrimitives.ReadInt16LittleEndian(bytes),
            BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]),
            BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]));
    }

    // func_80010750 loads the transposed matrix as signed 1.3.12, and
    // func_80010234 stores the unsaturated MAC1/MAC3 shifted left four.
    // The drawn spinning node is upright, so its x/z columns contain only
    // (cos, 0, sin) and (-sin, 0, cos), respectively.
    private static (int X, int Z) Transform(SceneProp prop, SceneNodePass pass, (short X, short Y, short Z) centre)
    {
        long x = ((long)(prop.X >> 4) << 12) + (short)(pass.Cos >> 4) * (long)centre.X
            + (short)(pass.Sin >> 4) * (long)centre.Z;
        long z = ((long)(prop.Z >> 4) << 12) + (short)(-pass.Sin >> 4) * (long)centre.X
            + (short)(pass.Cos >> 4) * (long)centre.Z;
        return (unchecked((int)(x >> 12) << 4), unchecked((int)(z >> 12) << 4));
    }

    // Observe the actual mixer channel, not merely the voice node handed to it.
    private static (int X, int Z) ChannelPoint(SoundMixer mixer, int channel)
    {
        var channels = (Array)typeof(SoundMixer).GetField("_positionalChannels", PrivateInstance)!.GetValue(mixer)!;
        object state = channels.GetValue(channel)!;
        return ((int)state.GetType().GetField("X")!.GetValue(state)!,
            (int)state.GetType().GetField("Z")!.GetValue(state)!);
    }

    [RetailFact]
    public void DrawnFrameCentreDrivesRefreshAndFreshAllocation()
    {
        byte[] disc = File.ReadAllBytes(Joke);
        var c0 = Centre(disc, 0);
        var c1 = Centre(disc, 1);
        Assert.Equal(((short)0, (short)846, (short)9), c0);
        Assert.Equal(((short)-36, (short)846, (short)9), c1);

        var scene = CreateScene(out var prop, out var mixer);
        Assert.Equal(60, prop.ModelId);
        Assert.Equal(15, prop.AnimateRate);
        Assert.Equal(1, prop.Spin);
        Assert.Equal(0x55, prop.Voice);
        Assert.Equal(20, scene.SceneNodeStateOf(134)!.Timer);
        var pass19 = DrawAt(scene, 19);
        Assert.Equal(0, pass19.Frame);
        var node = scene.FindScenePropVoiceNode(prop);
        Assert.NotNull(node);
        int slot = node!.VoiceSlot;
        Assert.True(slot >= 0);
        var table = scene.SceneSoundVoices;
        int channel = table.Slots[slot].Voice;
        Assert.True(channel >= 0);
        Assert.Equal((0x40000000 | prop.Id, prop.Voice), mixer.PositionalChannel(channel));
        Assert.Same(node, table.Slots[slot].Owner);
        Assert.Equal(300, table.Slots[slot].Timer);
        var expected19 = Transform(prop, pass19, c0);
        Assert.Equal(expected19, (node.SoundX, node.SoundZ));
        Assert.Equal(expected19, ChannelPoint(mixer, channel));
        Assert.Contains(mixer.RecentPlays, p => p.Id == prop.Voice && p.Started && (p.SourceX, p.SourceZ) == expected19);

        int plays = mixer.RecentPlays.Count;
        uint free = table.FreeMask;
        var pass20 = DrawAt(scene, 20);
        Assert.Equal(1, pass20.Frame);
        var expected20 = Transform(prop, pass20, c1);
        Assert.NotEqual(Transform(prop, pass20, c0), expected20);
        Assert.Equal(expected20, (node.SoundX, node.SoundZ));
        Assert.Equal(expected20, ChannelPoint(mixer, channel));
        Assert.Equal(slot, node.VoiceSlot);
        Assert.Same(node, table.Slots[slot].Owner);
        Assert.Equal(channel, table.Slots[slot].Voice);
        Assert.Equal(900, table.Slots[slot].Timer);
        Assert.Equal(free, table.FreeMask);
        Assert.Equal(plays, mixer.RecentPlays.Count);

        var fresh = CreateScene(out var freshProp, out var freshMixer);
        var freshPass = DrawAt(fresh, 20);
        Assert.Equal(1, freshPass.Frame);
        var freshNode = fresh.FindScenePropVoiceNode(freshProp)!;
        int freshSlot = freshNode.VoiceSlot;
        Assert.True(freshSlot >= 0);
        int freshChannel = fresh.SceneSoundVoices.Slots[freshSlot].Voice;
        Assert.True(freshChannel >= 0);
        Assert.Equal(300, fresh.SceneSoundVoices.Slots[freshSlot].Timer);
        Assert.Equal((0x40000000 | freshProp.Id, freshProp.Voice), freshMixer.PositionalChannel(freshChannel));
        var freshExpected = Transform(freshProp, freshPass, c1);
        Assert.Equal(freshExpected, (freshNode.SoundX, freshNode.SoundZ));
        Assert.Equal(freshExpected, ChannelPoint(freshMixer, freshChannel));
        Assert.Contains(freshMixer.RecentPlays, p => p.Id == freshProp.Voice && p.Started && (p.SourceX, p.SourceZ) == freshExpected);
    }
}
