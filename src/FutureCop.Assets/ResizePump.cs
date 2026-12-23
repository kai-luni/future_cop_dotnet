namespace FutureCop.Assets;

/// <summary>
/// The event-kind filter of the boot-movie resize pump (tools/FcMainMenu Program.cs
/// <c>MenuWindow.PumpResize</c>): the pump drains ConfigureNotify (22) and Expose (12) off the
/// front of the X event queue and stops at the first other event, which stays queued for
/// <c>TakeSkipKeyPress</c> and Pump so the skip-key path is untouched. Pure, so the drain
/// decision is unit-tested without a live display; the X11 calls themselves stay in Program.cs.
/// </summary>
public sealed class ResizePump
{
    /// <summary>X event kind Expose: drained, asks for a redraw, leaves the window size alone.</summary>
    public const int Expose = 12;

    /// <summary>X event kind ConfigureNotify: drained, asks for a redraw and marks the size dirty.</summary>
    public const int ConfigureNotify = 22;

    /// <summary>How many events this drain has consumed off the queue so far, in queue order.</summary>
    public int DrainedCount { get; private set; }

    /// <summary>Whether a ConfigureNotify (a window resize) was among the drained events.</summary>
    public bool ResizeSeen { get; private set; }

    /// <summary>
    /// The pump's decision for the next queued event kind: true drains the event off the queue and
    /// records its flags; false stops the drain, leaving this event and everything behind it queued.
    /// </summary>
    public bool Next(int eventKind)
    {
        if (eventKind is not (Expose or ConfigureNotify))
            return false;
        DrainedCount++;
        if (eventKind == ConfigureNotify)
            ResizeSeen = true;
        return true;
    }
}
