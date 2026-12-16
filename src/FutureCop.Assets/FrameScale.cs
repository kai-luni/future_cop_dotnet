namespace FutureCop.Assets;

/// <summary>
/// XRender scale of the launcher's fixed frame size onto the current window
/// (tools/FcMainMenu Program.cs <c>MenuWindow.Present</c>). The transform sits on the source picture,
/// so it maps window pixels back onto the frame and scales by source/target in 16.16 fixed point.
/// The menu and the boot movie composite through this one calculation, so a window resize scales both
/// the same way.
/// </summary>
public readonly record struct FrameScale(
    int SourceWidth, int SourceHeight, int TargetWidth, int TargetHeight, int ScaleX, int ScaleY)
{
    /// <summary>16.16 fixed point one, the diagonal entry the 2D transform leaves untouched.</summary>
    public const int One = 1 << 16;

    /// <summary>
    /// The scale of a <paramref name="sourceWidth"/>x<paramref name="sourceHeight"/> frame onto a
    /// <paramref name="targetWidth"/>x<paramref name="targetHeight"/> window; both targets must be
    /// positive (the caller falls back to the frame size for an unmeasured geometry).
    /// </summary>
    public static FrameScale Compute(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        int sx = (int)(((long)sourceWidth << 16) / targetWidth);
        int sy = (int)(((long)sourceHeight << 16) / targetHeight);
        return new FrameScale(sourceWidth, sourceHeight, targetWidth, targetHeight, sx, sy);
    }

    /// <summary>True when the window is exactly the frame size, so the composite needs no resampling.</summary>
    public bool IsOneToOne => TargetWidth == SourceWidth && TargetHeight == SourceHeight;

    /// <summary>
    /// The XRender source filter: "nearest" for the 1:1 copy, "bilinear" whenever the transform
    /// resamples, so an enlarged or shrunk window keeps a smooth picture.
    /// </summary>
    public string Filter => IsOneToOne ? "nearest" : "bilinear";

    /// <summary>The 3x3 XRender picture transform (the XTransform layout Present uploads).</summary>
    public int[] Transform => new[] { ScaleX, 0, 0, 0, ScaleY, 0, 0, 0, One };

    /// <summary>
    /// True when <c>MenuWindow.Present</c> has to read the window size again before compositing: the
    /// resize/expose path marked it dirty, or nothing was measured yet (the first frame). A clean
    /// state with a known size keeps the current scale, so only the resize signal refreshes it.
    /// </summary>
    public static bool NeedsRefresh(bool sizeDirty, int targetWidth, int targetHeight) =>
        sizeDirty || targetWidth <= 0 || targetHeight <= 0;
}
