using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// State-machine cases of the retail texture-animation stepper func_800136C8
/// (src/game/gpu-2d-hud/gStepAnimations.c:65-173), taken from the C host suite's
/// @leaf 800136C8 vectors (tests/host/leaf_systems_harness.c:210-332; the suite prints
/// "LEAF func_800136C8 checks=50 failures=0" and "leaf_systems: all 567 checks PASS").
/// The port's TextureAnimationState.Advance (src/FutureCop.Assets/TextureAnimation.cs:69-102)
/// implements types 0, 1 and 2 plus the flag-4 skip; the production tick steps the whole set once
/// per frame (LevelScene.AdvanceSoloFrame -> TextureAnimationSet.Advance, LevelScene.cs:982).
/// The mech-light tests pin the type-1 reverse loop and the copy into the 3DTL record; these tests
/// pin the remaining branches of func_800136C8: the type-0 forward reload and wrap, both type-2
/// ping-pong endpoint reversals with the step after each, the pre-expiry no-step and the disabled
/// (flag 4) entry. Type 3 (random) and the 16+ sine modes are not ported and stay out of scope;
/// nothing here claims they occur in shipped archives.
/// </summary>
public class TextureAnimationStepTests
{
    /// <summary>
    /// Advance never reads the frame words — the dst copy of func_800136C8:155-170 is pinned by
    /// MechLightAnimationTests through CurrentUvPair and the draw path — so the rows are
    /// placeholders in the requested four-halfword form.
    /// </summary>
    private static ushort[][] Rows(int max) =>
        Enumerable.Range(0, max).Select(_ => new ushort[] { 0x1000, 0x1001, 0x1002, 0x1003 }).ToArray();

    /// <summary>
    /// C harness leaf_systems_harness.c:234-247 ("type 0, timer expires, flag 1 selects the
    /// 8-byte source stride"): max=4, cur=1, rate=20, timer=5, dt=10 -> timer 5-10 reloads with
    /// rate 20 to 15 and cur advances 1 -> 2 (gStepAnimations.c:92-97 countdown and reload,
    /// :99-104 case 0 increment). The harness pre-state (cur=1, timer=5) is reached from the
    /// on-disc start (cur=0, timer=0, TextureAnimation.cs:41-43) with one expiry step.
    /// </summary>
    [Fact]
    public void TypeZeroReloadsTheTimerAndAdvancesOneFrame()
    {
        var state = new TextureAnimationState(new TextureAnimation(4, 0, 1, 20, 0x14, Rows(4)));

        state.Advance(15);   // 0 - 15 <= 0: reload -15 + 20 = 5, frame 0 -> 1 (gStepAnimations.c:94-97)
        Assert.Equal(1, state.Frame);
        Assert.Equal(5, state.Timer);

        state.Advance(10);   // harness:242-243: timer 5 - 10 + 20 = 15, cur 1 -> 2
        Assert.Equal(2, state.Frame);
        Assert.Equal(15, state.Timer);
    }

    /// <summary>
    /// C harness leaf_systems_harness.c:259-267 ("type 0 wraps past max back to 0"): max=2, cur=1,
    /// rate=1, timer=1, dt=10 -> timer 1-10+1 = -8 and cur 1 -> 2 == max -> 0
    /// (gStepAnimations.c:99-104, the wrap of case 0). The pre-state is seeded with a zero delta:
    /// C steps whenever (s16)t <= 0, t = 0 included (gStepAnimations.c:94), landing cur=1, timer=1.
    /// </summary>
    [Fact]
    public void TypeZeroWrapsFromMaxBackToFrameZero()
    {
        var state = new TextureAnimationState(new TextureAnimation(2, 0, 0, 1, 0x14, Rows(2)));

        state.Advance(0);    // t = 0 <= 0: reload 0 + 1 = 1, frame 0 -> 1 (gStepAnimations.c:94-97)
        Assert.Equal(1, state.Frame);
        Assert.Equal(1, state.Timer);

        state.Advance(10);   // harness:264-265: timer 1 - 10 + 1 = -8, cur 1 -> 2 == max -> 0
        Assert.Equal(0, state.Frame);
        Assert.Equal(-8, state.Timer);
    }

    /// <summary>
    /// C harness leaf_systems_harness.c:249-257 ("type 0, timer survives: no copy at all"):
    /// cur=1, timer=50, dt=10 -> timer 40 without reload and cur untouched
    /// (gStepAnimations.c:92-94: the timer counts down by dt and only (s16)t <= 0 reloads and
    /// steps). The branch is rate-independent; rate=60 is the value that reloads the on-disc start
    /// (cur=0, timer=0) past the harness's timer=50 pre-state.
    /// </summary>
    [Fact]
    public void TheFrameDoesNotStepAndTheTimerDoesNotReloadBeforeExpiry()
    {
        var state = new TextureAnimationState(new TextureAnimation(4, 0, 0, 60, 0x14, Rows(4)));

        state.Advance(1);    // first expiry: reload -1 + 60 = 59, frame 0 -> 1
        Assert.Equal(1, state.Frame);
        Assert.Equal(59, state.Timer);
        state.Advance(9);    // 59 - 9 = 50 > 0: countdown only, no reload (gStepAnimations.c:92-94)
        Assert.Equal(1, state.Frame);
        Assert.Equal(50, state.Timer);

        state.Advance(10);   // harness:255-256: timer 50 - 10 = 40, cur untouched
        Assert.Equal(1, state.Frame);
        Assert.Equal(40, state.Timer);
    }

    /// <summary>
    /// C harness leaf_systems_harness.c:283-313, the type-2 ping-pong
    /// (gStepAnimations.c:105-120): forward steps inside the range keep the direction flag clear
    /// (:283-290), hitting max backs off to max-2 and sets flag 2 (:292-298), the reverse side
    /// steps down keeping flag 2 (:308-313) and frame 0 with flag 2 turns back up and clears the
    /// flag (:300-306). The port keeps the retail flag-2 direction bit private
    /// (TextureAnimation.cs:47,52), so both endpoint reversals and the step after each are pinned
    /// through the frame sequence: max=4, rate=1 and dt=1 step exactly one frame per call from the
    /// on-disc start.
    /// </summary>
    [Fact]
    public void ThePingPongTurnsAtBothEndpointsAndStepsBackAfterEach()
    {
        var state = new TextureAnimationState(new TextureAnimation(4, 2, 0, 1, 0x14, Rows(4)));

        state.Advance(1);
        Assert.Equal(1, state.Frame);             // forward step inside the range
        state.Advance(1);
        Assert.Equal(2, state.Frame);
        state.Advance(1);
        Assert.Equal(3, state.Frame);             // harness:288 "cur 2 -> 3, not yet max"
        state.Advance(1);
        Assert.Equal(2, state.Frame);             // harness:297-298: 3 -> 4 == max -> max-2, flag 2 set (top turn)
        state.Advance(1);
        Assert.Equal(1, state.Frame);             // harness:312-313: step after the top turn, reverse 2 -> 1
        state.Advance(1);
        Assert.Equal(0, state.Frame);
        state.Advance(1);
        Assert.Equal(1, state.Frame);             // harness:305-306: low turn 0 -> 1, flag 2 cleared
        state.Advance(1);
        Assert.Equal(2, state.Frame);             // step after the bottom turn: forward 1 -> 2
    }

    /// <summary>
    /// The harness pre-sets flag 2 for the reverse side (leaf_systems_harness.c:300-313); the port
    /// maps that on-disc direction bit onto the initial _reverse (TextureAnimation.cs:52). A
    /// ping-pong entry that starts with flag 2 therefore performs the low turn first: frame 0 -> 1
    /// and the direction flips back to forward (gStepAnimations.c:106-109; harness:305-306
    /// "reverse from 0 -> 1", "flag 2 cleared after the low turn").
    /// </summary>
    [Fact]
    public void AReverseFlaggedPingPongEntryTurnsAtFrameZeroFirst()
    {
        var state = new TextureAnimationState(new TextureAnimation(4, 2, 2, 1, 0x14, Rows(4)));

        state.Advance(1);
        Assert.Equal(1, state.Frame);             // harness:305: reverse from 0 -> 1, flag cleared
        state.Advance(1);
        Assert.Equal(2, state.Frame);             // forward again after the low turn
    }

    /// <summary>
    /// C harness leaf_systems_harness.c:324-332 ("flag 4 skips the entry completely"): a disabled
    /// entry keeps timer, cur and dst through dt=100 (gStepAnimations.c:86-88 "if (flags &amp; 4)
    /// continue"; the port's guard is TextureAnimation.cs:72). The enabled twin with the same
    /// fields steps on its first call, so the frozen state below is the skip and not an inert
    /// vector.
    /// </summary>
    [Fact]
    public void FlagFourLeavesFrameAndTimerCompletelyUntouched()
    {
        var disabled = new TextureAnimationState(new TextureAnimation(4, 0, 4, 1, 0x14, Rows(4)));
        var twin = new TextureAnimationState(new TextureAnimation(4, 0, 0, 1, 0x14, Rows(4)));

        disabled.Advance(100);
        disabled.Advance(100);
        Assert.Equal(0, disabled.Frame);          // harness:330-331: skipped entry keeps timer and cur
        Assert.Equal(0, disabled.Timer);

        twin.Advance(100);   // same fields without flag 4: the first expiry steps frame 0 -> 1
        Assert.Equal(1, twin.Frame);
    }
}