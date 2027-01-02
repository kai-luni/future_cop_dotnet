using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

public class MechAnimationSelectionTests
{
    // func_800448D8: tests/host/leaf_more_harness.c @leaf 800448D8.
    [Fact]
    public void MissingTableLeavesEveryTrackFieldUnchanged()
    {
        var track = new AnimTrack { ClipIndex = 1, Elapsed = 96, Frame = 7, Target = 8,
            Step = -1, Index = 9, Count = 2, Flags = 0x80 };
        Assert.False(MechAnimation.Play(track, 0, 1, 1));
        Assert.Null(track.Clips);
        AssertState(track, 1, 9, 7, 8, -1, 96, 0x80, 2);
    }

    [Fact]
    public void HostClipSelectionVectors()
    {
        var track = new AnimTrack {
            Clips = new[] { new AnimationClip(0, 0, 0, 0, 3, 15, 0, 0, 0, 0),
                            new AnimationClip(0, 0, 0, 0, 50, 20, 0, 0, 0, 0) },
            Count = 2, Elapsed = 96, Flags = 0x80
        };
        Assert.True(MechAnimation.Play(track, 0, 1, 4));
        AssertState(track, 0, 0, 3, 15, 1, 0, 0x84, 2);
        track.Elapsed = 96;
        Assert.True(MechAnimation.Play(track, 0, -1, 0));
        AssertState(track, 0, 0, 3, 3, -1, 0, 0x84, 2);
        track.Elapsed = 700;
        Assert.True(MechAnimation.Play(track, 1, 2, 2));
        AssertState(track, 1, 1, 50, 20, -1, 700, 0x86, 2);
    }

    private static void AssertState(AnimTrack track, int clip, byte index, short frame, short target,
        sbyte step, int elapsed, byte flags, byte count)
    {
        Assert.Equal(clip, track.ClipIndex);
        Assert.Equal(index, track.Index);
        Assert.Equal(frame, track.Frame);
        Assert.Equal(target, track.Target);
        Assert.Equal(step, track.Step);
        Assert.Equal(elapsed, track.Elapsed);
        Assert.Equal(flags, track.Flags);
        Assert.Equal(count, track.Count);
    }
}
