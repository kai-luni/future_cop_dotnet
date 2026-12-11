using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// One scene prop the last <see cref="LevelScene.Render"/> node pass considered, exposed so a
/// regression test can read what the pass measured without pixels.
/// </summary>
/// <param name="Id">Node id (<c>node +0x54</c>, the record's <c>+0x00</c>).</param>
/// <param name="ModelId">Resolved <c>Cobj</c> id of the node's model.</param>
/// <param name="Drawn">True when the pass queued the node's model into the frame.</param>
public readonly record struct SceneNodePass(int Id, int ModelId, bool Drawn);

/// <summary>
/// Mutable state of one Cact type-0x60 scene node: the node words the retail drawer reads and writes
/// every frame (<c>gDrawCellWindowModels.c:9-26</c>, <c>node +0x48..+0x57</c>), which script op 62
/// rewrites through <c>gSendSceneNodeCommandById</c> (<c>func_800841C4</c>).
/// </summary>
/// <remarks>
/// <c>MapObjectRegistry</c> keeps the immutable record data (<see cref="SceneProp"/>); the fields here
/// are the ones retail copies out of that record at spawn and then mutates. The node's flag byte is
/// the record's <c>+0x1D</c> with bit <c>0x80</c> added, because <c>gLoadDeferredSceneAsset.c:58-59</c>
/// spawns every deferred asset with <c>z2 = -1</c> and <c>gSpawnSceneNode.c:268-270</c> then sets
/// <c>flags4C |= 0x80</c> (the sweep form). Bit <c>0x10</c> of the same byte hides the node
/// (<c>gDrawCellWindowModels.c:150</c>) and command <c>0x1B</c> toggles it.
/// </remarks>
public sealed class SceneNodeState
{
    internal SceneNodeState(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);
        Prop = prop;
        // gSpawnSceneNode.c:246-248 (flags4C = req byte +0x1D) and :268-270 (the static-node bit).
        Flags = (byte)(prop.Flags | 0x80);
        // gSpawnSceneNode.c:255-265: animation delay +0x4D = 300 / rate, 0xFF when the rate is 1 and 0
        // when it is 0 (static).
        Timer = prop.AnimateRate switch { 0 => (byte)0, 1 => (byte)0xFF, var rate => (byte)(300 / rate) };
    }

    /// <summary>The registry prop this node state belongs to.</summary>
    public SceneProp Prop { get; }

    /// <summary>Node id (<c>node +0x54</c>, the record's <c>+0x00</c>).</summary>
    public int Id => Prop.Id;

    /// <summary>
    /// Node flag byte <c>+0x4C</c>: the record's <c>+0x1D</c> plus the static-node bit <c>0x80</c>.
    /// </summary>
    public byte Flags { get; set; }

    /// <summary>True when <see cref="Flags"/> carries the hide bit <c>0x10</c> (<c>:150</c>).</summary>
    public bool Hidden => (Flags & 0x10) != 0;

    /// <summary>
    /// Animation delay <c>node +0x4D</c>: the frame dwell the drawer divides the clock by
    /// (<c>gDrawCellWindowModels.c:154-183</c>). Command <c>0x1A</c> rewrites it with
    /// <c>0x12C / index</c> (<c>gSendSceneNodeCommandById.c:115</c>).
    /// </summary>
    public byte Timer { get; set; }

    /// <summary>
    /// Scheduled positional-sound deadline <c>node +0x50</c> that
    /// <c>gReclaimStaleSceneNodes.c:83-84</c> compares with <c>gFrameTime</c>; negative means the
    /// node is never due. Command <c>0x19</c> rewrites it (<c>gSendSceneNodeCommandById.c:101-107</c>).
    /// The port has no scheduled-sound reclaimer, so this is state only - no sound is stopped or
    /// started from it.
    /// </summary>
    public int SoundTime { get; set; } = -1;

    /// <summary>
    /// True once command <c>0x19</c> with a zero index ran: retail unlinks the node from its cell
    /// bucket and frees the block there (<c>gSendSceneNodeCommandById.c:93-100</c>), so it is gone from
    /// the pass and from later id lookups. The registry prop stays, because
    /// <c>MapObjectRegistry</c> owns the load-time lists.
    /// </summary>
    public bool Retired { get; set; }
}
