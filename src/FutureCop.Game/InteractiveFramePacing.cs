namespace FutureCop.Game;

/// <summary>
/// Port of the retail interactive-loop pacing function gWaitForInteractiveFrameTicks
/// (func_80027E68, gWaitForInteractiveFrameTicks.c:37-55), the frame wait the interactive screen
/// loop gRunInteractiveScreenLoop (func_80027EE4, gRunInteractiveScreenLoop.c:56-57) runs before
/// each frame's audio and display passes.
///
/// Each wait polls the mapped pads (gUpdateMappedPadWords, func_80057864 - an external hardware
/// callee kept as the injected <c>pollMappedPads</c> adapter) until the game clock (gGameClock,
/// D_8009FA60 - the injected <c>gameClock</c> reader; the retail VSync callback adds five ticks
/// per frame, gFrameCallback.c:60) advanced at least five ticks since the base (gFrameTickBase,
/// D_8009FA30). Every poll publishes the full current tick as the frame time (gFrameTime,
/// D_8009FAA4, gWaitForInteractiveFrameTicks.c:46). When the wait ends, only the stored delta
/// (gFrameDelta, D_8009F9FC) is capped: a diff of 0x12D or more stores 0x12C
/// (gWaitForInteractiveFrameTicks.c:49-51), while the base advances to the full current tick
/// (:54). All arithmetic is signed 32-bit like the C s32 locals and globals, so a clock behind
/// the base keeps polling instead of wrapping the comparison.
/// </summary>
public sealed class InteractiveFramePacing
{
    /// <summary>Ticks the clock must advance since the base before the wait ends (the diff &lt; 5 loop condition, gWaitForInteractiveFrameTicks.c:47).</summary>
    public const int WaitTicks = 5;

    /// <summary>Cap of the stored frame delta (0x12C, gWaitForInteractiveFrameTicks.c:49-51).</summary>
    public const int DeltaCap = 0x12C;

    private readonly Func<int> _gameClock;
    private readonly Action _pollMappedPads;

    /// <param name="gameClock">Reads gGameClock (D_8009FA60).</param>
    /// <param name="pollMappedPads">The mapped-pad poll gUpdateMappedPadWords (func_80057864), an explicit host adapter.</param>
    /// <param name="frameTickBase">Initial gFrameTickBase (D_8009FA30); the screen loop init sets it to the starting clock tick (gRunInteractiveScreenLoop.c:49-53).</param>
    public InteractiveFramePacing(Func<int> gameClock, Action pollMappedPads, int frameTickBase = 0)
    {
        _gameClock = gameClock ?? throw new ArgumentNullException(nameof(gameClock));
        _pollMappedPads = pollMappedPads ?? throw new ArgumentNullException(nameof(pollMappedPads));
        FrameTickBase = frameTickBase;
    }

    /// <summary>
    /// gFrameTickBase (D_8009FA30): the tick the current wait measures from. Writable like the C
    /// global - the round-8 harness sets it between calls (leaf_queue_r8_harness.c:1003).
    /// </summary>
    public int FrameTickBase { get; set; }

    /// <summary>gFrameTime (D_8009FAA4): the full current tick, published on every poll.</summary>
    public int FrameTime { get; private set; }

    /// <summary>gFrameDelta (D_8009F9FC): the stored frame delta, capped at <see cref="DeltaCap"/>.</summary>
    public int FrameDelta { get; private set; }

    /// <summary>Polls of the last <see cref="WaitForInteractiveFrameTicks"/> call (the harness ncalls, leaf_queue_r8_harness.c:127).</summary>
    public int LastPollCount { get; private set; }

    /// <summary>Total mapped-pad polls since construction.</summary>
    public int PollCount { get; private set; }

    /// <summary>
    /// One poll iteration of the func_80027E68 do-while (gWaitForInteractiveFrameTicks.c:42-47):
    /// polls the mapped pads, reads the clock, publishes the frame time and - once the diff
    /// reached <see cref="WaitTicks"/> - stores the capped delta and advances the base to the
    /// full current tick. A timer-driven host (the TV NUI timer) repeats this step where retail
    /// repeats the loop internally; <see cref="WaitForInteractiveFrameTicks"/> is the whole
    /// function.
    /// </summary>
    /// <returns>True when the wait completed on this poll.</returns>
    public bool PollInteractiveFrameTick()
    {
        _pollMappedPads();
        PollCount++;
        int current = _gameClock();
        int diff = current - FrameTickBase;
        FrameTime = current;
        if (diff < WaitTicks) return false;
        if (diff >= DeltaCap + 1) diff = DeltaCap;
        FrameDelta = diff;
        FrameTickBase = current;
        return true;
    }

    /// <summary>
    /// The whole gWaitForInteractiveFrameTicks (func_80027E68): repeats
    /// <see cref="PollInteractiveFrameTick"/> until five ticks passed since the base and returns
    /// the stored (capped) frame delta.
    /// </summary>
    public int WaitForInteractiveFrameTicks()
    {
        int start = PollCount;
        while (!PollInteractiveFrameTick()) { }
        LastPollCount = PollCount - start;
        return FrameDelta;
    }
}
