namespace FutureCop.Game;

/// <summary>
/// Optional placement record (<c>struct Other</c>, <c>+0x18</c> on <see cref="DeferredSpawnNode"/>)
/// carried by <c>gQueueDeferredGroundSpawn</c> (<c>func_8003FE0C</c> / <c>gStreamDeferredSpawns.c:48-55,169-172</c>):
/// world position at <c>+0x10/+0x14/+0x18</c> and flag byte at <c>+0x49</c> (bit 2 = <c>4</c> selects this position).
/// </summary>
public sealed class DeferredSpawnPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }

    /// <summary>Placement flag byte (<c>+0x49</c>); bit 2 (<c>0x04</c>) enables placement coordinates.</summary>
    public byte Flags { get; set; }

    /// <summary>Opaque argument forwarded in <see cref="DeferredSpawnRequest.Arg3"/>.</summary>
    public int Arg3 { get; init; }
}

/// <summary>
/// One <c>D_8009F30C</c> deferred spawn request wrapper (<c>struct Node</c> / <c>Unk3FD74Node</c>,
/// <c>gQueueDeferredSpawnRequest.c:9-20</c>, <c>gStreamDeferredSpawns.c:26-37</c>, <c>struct Target</c> in
/// <c>gRetireDeferredNodes.c:3</c>).
/// </summary>
public sealed class DeferredSpawnNode
{
    /// <summary>Flag bit 0 (<c>0x01</c>) at <c>+0x1C</c>: set while instantiated in <c>D_800A1070</c>.</summary>
    public const byte LiveFlag = 0x01;

    public DeferredSpawnNode(
        byte column,
        int row,
        MapOccupancySubject? owner,
        int cachedOwnerId,
        DeferredSpawnPlacement? placement = null)
    {
        Column = column;
        Row = row;
        Owner = owner;
        CachedOwnerId = cachedOwnerId;
        Placement = placement;
    }

    /// <summary>Spawn table column (<c>+0x04 type</c>).</summary>
    public byte Column { get; }

    /// <summary>Spawn table bank row (<c>+0x08 arg08</c>).</summary>
    public int Row { get; }

    /// <summary>Optional owner/active block (<c>+0x10 active/source</c>).</summary>
    public MapOccupancySubject? Owner { get; }

    /// <summary>Cached owner <c>+0x08</c> id at queue time (<c>+0x14 id/sourceValue</c>).</summary>
    public int CachedOwnerId { get; }

    /// <summary>Optional placement record (<c>+0x18 other/arg18</c>).</summary>
    public DeferredSpawnPlacement? Placement { get; }

    /// <summary>Node status flags (<c>+0x1C</c>); bit 0 marks a live spawn.</summary>
    public byte Flags { get; set; }

    /// <summary>Whether bit 0 of <see cref="Flags"/> is set.</summary>
    public bool IsLive => (Flags & LiveFlag) != 0;

    /// <summary>Whether this wrapper is still linked in <c>D_8009F30C</c> (false once unlinked/freed).</summary>
    public bool IsLinked { get; internal set; }
}

/// <summary>
/// <c>0x4C</c>-byte model anchor created by <c>gCreateModelNode</c> (<c>func_8003D680</c>) in
/// <c>gSpawnDeferredNode</c> (<c>func_8003FE0C</c>, <c>gSpawnDeferredNode.c:19-22,62</c>):
/// holds the back-pointer <c>+0x44</c> (<see cref="Target"/>) to the <see cref="DeferredSpawnNode"/>.
/// </summary>
public sealed class DeferredSpawnModelAnchor
{
    public DeferredSpawnModelAnchor(DeferredSpawnNode? target, byte column, int row, byte cellOverrideFlag = 4)
    {
        Target = target;
        Column = column;
        Row = row;
        CellOverrideFlag = cellOverrideFlag;
    }

    /// <summary>Owning deferred spawn node (<c>+0x44 owner/target</c>).</summary>
    public DeferredSpawnNode? Target { get; set; }

    /// <summary>Spawn table column used when constructing the anchor.</summary>
    public byte Column { get; }

    /// <summary>Spawn table row used when constructing the anchor.</summary>
    public int Row { get; }

    /// <summary>Anchor cell flag byte (<c>+0x39</c>): <c>4</c> when <c>arg5 != 0</c> or cell flags carry bit 2.</summary>
    public byte CellOverrideFlag { get; }
}

/// <summary>
/// One instantiated object queued on <c>D_8009F314</c> by <c>gSpawnObjectFromTable</c>
/// (<c>func_8003E984</c>) and moved into <c>D_800A1070[0..6]</c> by <c>gPrependSpawnNodeByKind</c>
/// (<c>func_8003B44C</c>). Matches <c>struct Node</c> of <c>gRetireDeferredNodes.c:5-11</c>.
/// </summary>
public sealed class DeferredSpawnObjectNode
{
    /// <summary>Singly-linked next pointer within <c>D_8009F314</c> or <c>D_800A1070[bucket]</c> (<c>+0x00</c>).</summary>
    public DeferredSpawnObjectNode? Next { get; set; }

    /// <summary>Spawn table column.</summary>
    public byte Column { get; set; }

    /// <summary>Spawn table bank row (0 or 1).</summary>
    public int Row { get; set; }

    /// <summary>Source definition kind (<c>+0x04</c>: <c>0x57..0x5A</c>, <c>0x5C..0x5E</c>).</summary>
    public byte Kind { get; set; }

    /// <summary>Definition creation sound id (<c>+0x16</c> -> <c>soundId11</c>).</summary>
    public byte SoundId { get; set; }

    /// <summary>Object flags byte (<c>+0x10</c>) from <c>gApplySpawnTypeFlags</c> and <c>row == 1</c> bit 1.</summary>
    public byte Flags10 { get; set; }

    /// <summary>Parent anchor (<c>+0x1C parent1C/owner</c>) whose <see cref="DeferredSpawnModelAnchor.Target"/> is the deferred node.</summary>
    public DeferredSpawnModelAnchor? Owner { get; set; }

    /// <summary>Recursion depth in the child chain (0 for root, 1.. for children).</summary>
    public int Depth { get; set; }

    /// <summary>Resolved world position of the spawn.</summary>
    public (int X, int Y, int Z) Position { get; set; }

    /// <summary>Lifecycle callback (<c>+0x24 func24</c>); receives <c>(10, node, 0, 0)</c> on retirement.</summary>
    public Action<int, DeferredSpawnObjectNode, int, int>? Callback { get; set; }
}

/// <summary>
/// Retail <c>gStreamDeferredSpawns</c> (<c>func_8003FF7C</c>), <c>gSpawnDeferredNode</c> (<c>func_8003FE0C</c>),
/// <c>gRetireDeferredNodes</c> (<c>func_8003FE90</c>), and <c>gPrependSpawnNodeByKind</c> (<c>func_8003B44C</c>)
/// mechanics over <c>D_8009F30C</c>, <c>D_8009F314</c>, and <c>D_800A1070[0..6]</c>.
/// </summary>
public static class DeferredSpawnStreaming
{
    /// <summary>Inclusive 3D range threshold of <c>gStreamDeferredSpawns.c:179,196</c>.</summary>
    public const int PlayerRange = SpawnTableFactory.PlayerRange;

    /// <summary>Number of entity bucket lists in <c>D_800A1070[0..6]</c>.</summary>
    public const int BucketCount = MapObjectRegistry.ListHeadCount;

    /// <summary>Callback message sent by <c>gRetireDeferredNodes</c> (<c>gRetireDeferredNodes.c:58</c>).</summary>
    public const int RetireMessage = 10;

    /// <summary>True when <paramref name="kind"/> selects a constructor in <c>gSpawnObjectFromTable.c:315-341</c>.</summary>
    public static bool IsSupportedKind(byte kind) =>
        kind is 0x57 or 0x58 or 0x59 or 0x5A or 0x5C or 0x5D or 0x5E;

    /// <summary>
    /// Port of <c>gPrependSpawnNodeByKind</c> (<c>func_8003B44C</c>, <c>gPrependSpawnNodeByKind.c:41-49</c>):
    /// maps definition kinds <c>0x5D, 0x59, 0x5C, 0x5E, 0x5A, 0x57, 0x58</c> to bucket indices <c>0..6</c>.
    /// </summary>
    public static int BucketForKind(byte kind, int fallbackIndex = 0) => kind switch
    {
        0x5D => 0,
        0x59 => 1,
        0x5C => 2,
        0x5E => 3,
        0x5A => 4,
        0x57 => 5,
        0x58 => 6,
        _ => fallbackIndex,
    };

    /// <summary>
    /// Port of <c>gPrependSpawnNodeByKind</c> (<c>func_8003B44C</c>, <c>gPrependSpawnNodeByKind.c:38-52</c>):
    /// clears <see cref="DeferredSpawnObjectNode.Next"/> and prepends <paramref name="node"/> to the selected bucket head.
    /// </summary>
    public static void PrependSpawnNodeByKind(
        DeferredSpawnObjectNode node,
        DeferredSpawnObjectNode?[] bucketHeads,
        int fallbackIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(bucketHeads);
        if (bucketHeads.Length != BucketCount)
            throw new ArgumentException($"Expected {BucketCount} bucket heads.", nameof(bucketHeads));

        node.Next = null;
        int index = BucketForKind(node.Kind, fallbackIndex);
        node.Next = bucketHeads[index];
        bucketHeads[index] = node;
    }

    /// <summary>
    /// True when <paramref name="position"/> lies within <see cref="PlayerRange"/> (<c>0x1FFFF</c>) of
    /// ground anchor <c>(anchor.X, 0, anchor.Z)</c> via <c>gVectorLength3D</c>.
    /// </summary>
    public static bool IsWithinGroundRange((int X, int Y, int Z) position, (int X, int Z) anchor) =>
        SpawnTableFactory.IsWithinGroundRange(position, anchor);

    /// <summary>
    /// True when at least one view ground anchor <c>(x, 0, z)</c> lies within <see cref="PlayerRange"/>
    /// of <paramref name="position"/> (<c>gStreamDeferredSpawns.c:179-199</c>).
    /// </summary>
    public static bool IsInRange((int X, int Y, int Z) position, IReadOnlyList<(int X, int Z)> viewAnchors)
    {
        ArgumentNullException.ThrowIfNull(viewAnchors);
        if (viewAnchors.Count == 0) return false;
        bool inRange = IsWithinGroundRange(position, viewAnchors[0]);
        if (viewAnchors.Count >= 2 && IsWithinGroundRange(position, viewAnchors[1]))
            inRange = true;
        return inRange;
    }

    /// <summary>
    /// Port of <c>gRetireDeferredNodes</c> (<c>func_8003FE90</c>, <c>gRetireDeferredNodes.c:35-69</c>):
    /// walks all seven <c>D_800A1070</c> buckets, unlinks every node whose <c>owner-&gt;target == target</c>,
    /// clears its <c>next</c> pointer, invokes <c>callback(10, node, 0, 0)</c> while bit 0 of
    /// <paramref name="target"/> is still intact, and clears only bit 0 of <c>target.Flags</c> afterwards.
    /// </summary>
    public static void RetireDeferredNodes(
        DeferredSpawnNode target,
        DeferredSpawnObjectNode?[] bucketHeads,
        Action<DeferredSpawnObjectNode>? onRetired = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(bucketHeads);
        if (bucketHeads.Length != BucketCount)
            throw new ArgumentException($"Expected {BucketCount} bucket heads.", nameof(bucketHeads));

        for (int i = 0; i < bucketHeads.Length; i++)
        {
            var node = bucketHeads[i];
            DeferredSpawnObjectNode? prev = null;
            while (node is not null)
            {
                var next = node.Next;
                if (ReferenceEquals(node.Owner?.Target, target))
                {
                    if (prev is not null) prev.Next = next;
                    else bucketHeads[i] = next;

                    node.Next = null;
                    node.Callback?.Invoke(RetireMessage, node, 0, 0);
                    onRetired?.Invoke(node);
                }
                else
                {
                    prev = node;
                }
                node = next;
            }
        }

        target.Flags = (byte)(target.Flags & 0xFE);
    }
}
