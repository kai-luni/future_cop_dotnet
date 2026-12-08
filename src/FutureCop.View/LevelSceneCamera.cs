using FutureCop.Game;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    private readonly CameraGroundAnchorTable _viewGroundAnchors = new(2);

    /// <summary>
    /// Second player's retail chase-camera state (<c>D_8009FA5C-&gt;unkAC</c>), stepped on every
    /// <see cref="AdvanceSplitFrame"/> call from P2's own pad word, position and heading.
    /// </summary>
    public ChaseCameraState SecondChaseCamera { get; } = new();

    /// <summary>Per-view retail ground-anchor table (<c>D_800A3190</c>), updated once per player per frame.</summary>
    internal CameraGroundAnchorTable ViewGroundAnchorTable => _viewGroundAnchors;

    /// <summary>
    /// <c>gUpdateViewAnchorsOnScratchpad</c> (<c>func_80026E5C</c> -&gt; <c>func_80066C9C</c>):
    /// projects each active player's ground anchor from its own camera record and <c>+0x54</c>
    /// height into <see cref="_viewGroundAnchors"/>.
    /// </summary>
    private void UpdateCameraGroundAnchors()
    {
        if (_walker is { } walker && ChaseCamera.HasCamera)
            _viewGroundAnchors.Update(0, ChaseCamera.AnchorCamera, _playerUnit?.WorldY ?? walker.Y);
        if (_secondPlayer is { } second && (_walkerWorld?.Players ?? 1) >= 2 && SecondChaseCamera.HasCamera)
            _viewGroundAnchors.Update(1, SecondChaseCamera.AnchorCamera, _secondPlayerUnit?.WorldY ?? second.Y);
    }

    /// <summary>
    /// <c>gGetViewGroundAnchor(i)</c> for <c>i &lt; gPlayerCount</c> (<c>D_800A3190</c>,
    /// <c>func_80069580</c>). Returns the per-frame projected ground anchors from
    /// <see cref="ViewGroundAnchorTable"/> (entry 0 for solo play, entries 0 and 1 for split play),
    /// falling back to the player pivot only before <c>AttachWalker</c> populates a camera record.
    /// </summary>
    private IReadOnlyList<(int X, int Z)> ViewGroundAnchors()
    {
        if (!ChaseCamera.HasCamera)
        {
            var first = _walker is { } walker ? (walker.X, walker.Z) : (MechWorld.X, MechWorld.Z);
            return _secondPlayer is { } second && (_walkerWorld?.Players ?? 1) >= 2
                ? new[] { first, (second.X, second.Z) }
                : new[] { first };
        }
        return _secondPlayer is not null && (_walkerWorld?.Players ?? 1) >= 2 && SecondChaseCamera.HasCamera
            ? _viewGroundAnchors.ReadAll()
            : new[] { _viewGroundAnchors[0].ToXZ() };
    }

    /// <summary>
    /// Coarse 5x5 cell-window origin <c>(cellZ, cellX)</c> (<c>D_8009F834</c> /
    /// <c>gSampleCellWindow</c>, <c>func_80066C9C</c>) from view 0's stored anchor pair. Falls back
    /// to the viewer pivot only when view 0 has no camera record yet (static preview without a walker).
    /// </summary>
    private (int CellZ, int CellX) CellWindowOrigin((int X, int Z) pivotWorld)
    {
        if (ChaseCamera.HasCamera)
        {
            var pair = _viewGroundAnchors[0];
            return (pair.CellZ, pair.CellX);
        }
        return ((pivotWorld.Z >> 17) - 2, (pivotWorld.X >> 17) - 2);
    }
}
