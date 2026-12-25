namespace FutureCop.View;

/// <summary>
/// The HUD layout mode gHudMode2 <c>D_8009FAB8</c> with its overlay timer gOverlayTimer
/// <c>D_8009F760</c>: gUpdateHudLayoutMode (<c>func_800487CC</c>,
/// <c>gUpdateHudLayoutMode.c:34-62</c>) and the advance probe it loops on,
/// gCheckHudLayoutNeedsAdvance (<c>func_80048790</c>, <c>gCheckHudLayoutNeedsAdvance.c:33-47</c>).
/// </summary>
/// <remarks>
/// Mode 2 is the state in which the frame-close hook draws the portrait panel
/// (<c>gUpdateFrameCloseHud.c:49-51</c>), and the frame switch <c>D_8009FAC8</c> forces it on its
/// rising edge. The port has no manual layout cycle input yet, so callers only pass the frame switch
/// and the screen state.
/// </remarks>
public sealed class HudLayoutMode
{
    /// <summary>gHudMode2 <c>D_8009FAB8</c>, 0..2.</summary>
    public int Mode { get; private set; }

    /// <summary>gOverlayTimer <c>D_8009F760</c>: the frame switch value of the previous frame.</summary>
    public int OverlayTimer { get; private set; }

    /// <summary>
    /// gCheckHudLayoutNeedsAdvance (<c>func_80048790</c>): 1 only in mode 2 once the overlay timer has
    /// run out (<c>:38-42</c>); modes 0 and 1 never report (<c>:36-37,44-45</c>).
    /// </summary>
    public bool NeedsAdvance => Mode == 2 && OverlayTimer == 0;

    /// <summary>
    /// gUpdateHudLayoutMode (<c>func_800487CC</c>): <paramref name="input"/> is the cycle request
    /// (suppressed in screen mode 5, <c>:41-43</c>), a frame switch that differs from
    /// <see cref="OverlayTimer"/> forces mode 2 (<c>:45-48</c>), and the do-while of <c>:54-61</c>
    /// advances the mode modulo 3 while <see cref="NeedsAdvance"/> keeps holding.
    /// </summary>
    public void Update(int input, int frameSwitch, int screenState)
    {
        int force = input;
        if ((byte)force != 0 && screenState == 5) force = 0;
        int current = frameSwitch;
        if (current != 0 && OverlayTimer != current)
        {
            Mode = 2;
            force = 0;
        }
        OverlayTimer = current;
        if (!(NeedsAdvance || (byte)force != 0)) return;
        do
        {
            Mode++;
            if (Mode >= 3) Mode = 0;
        } while (NeedsAdvance);
    }
}
