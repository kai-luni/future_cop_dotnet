using FutureCop.Game;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    /// <summary>
    /// Current view ground anchors reported by <see cref="ViewGroundAnchors"/> (projected from
    /// each active view's camera record into <see cref="ViewGroundAnchorTable"/>).
    /// </summary>
    internal IReadOnlyList<(int X, int Z)> CurrentViewGroundAnchors => ViewGroundAnchors();

    /// <summary>
    /// Port of the deferred-spawn tail of <c>gRunEntityWorldTick</c> (<c>func_8003F570</c>,
    /// <c>gRunEntityWorldTick.c:106-113</c>): when <c>D_8009F30C</c> (<see cref="MapObjectRegistry.DeferredSpawnNodes"/>)
    /// is non-empty, runs <c>gStreamDeferredSpawns</c> (<c>func_8003FF7C</c>) against
    /// <see cref="ViewGroundAnchors"/> and drains <c>D_8009F314</c> into <c>D_800A1070[0..6]</c>
    /// via <c>gPrependSpawnNodeByKind</c> (<c>func_8003B44C</c>).
    /// </summary>
    private void StepDeferredSpawns()
    {
        if (ObjectRegistry.DeferredSpawnNodes.Count == 0 && !ObjectRegistry.HasPendingSpawns)
            return;

        ObjectRegistry.StepDeferredSpawns(
            ViewGroundAnchors(),
            onCreated: spawned =>
            {
                if (spawned.SoundId != 0)
                    PlaySpawnCreationSound(spawned.Column, spawned.SoundId,
                        spawned.Position.X, spawned.Position.Y, spawned.Position.Z);
            });
    }
}
