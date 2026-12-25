using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// The model instance at an entity's <c>+0x28</c>, the <c>holder34</c> of an anchor node: the model, its
/// 16.16 basis (<c>+0x04</c>), the world position (<c>+0x28</c>) and the frame (<c>+0x48</c>).
/// </summary>
public sealed record SpawnModelInstance(Model? Model, int[] Basis, int X, int Y, int Z, int Frame)
{
    private short[]? Bounds => Model is { } model && (uint)Frame < (uint)model.FrameBounds.Count
        && model.FrameBounds[Frame].Length >= 7 ? model.FrameBounds[Frame] : null;

    /// <summary><c>+0x40 &gt;&gt; 4</c> (<c>gCreateModelNode.c:235</c>): the frame's bounding radius.</summary>
    public short Scale => Bounds is { } bounds ? bounds[6] : (short)0;

    /// <summary>
    /// gResolveModelEffectPoint (<c>func_8003D0F0</c>, <c>gResolveModelEffectPoint.c:57-95</c>) in the
    /// instance's own space: slots 0..3 name an attachment point, which reads (0, 0, 0) when the
    /// model has none (<c>gGetAnimatedModelAttachmentPoint.c:52-87</c>), every other id the centre of the
    /// frame's bounding record. The random-vertex arm of <c>:67-76</c> (record flag 0x80) is not
    /// modelled: only bank-1 requests pass an instance, and the one bank-1 record with the flag, column
    /// 0x0B, is neither an impact column nor a child (Kind59ChildRespawnTests pins that).
    /// </summary>
    public (int X, int Y, int Z) EffectPoint(sbyte slot)
    {
        if ((uint)slot < 4)
        {
            if (Model is not { } model) return (0, 0, 0);
            Vertex point;
            if (model.IsScripted)
            {
                // gGetAnimatedModelAttachmentPoint.c:61: the range pointer advances by
                // frame * count * 8 only; every in-range selector reads the frame's first triple.
                int index = Frame * model.AttachmentPointCount;
                if (slot >= model.AttachmentPointCount || (uint)index >= (uint)model.AttachmentPoints.Count)
                    return (0, 0, 0);
                point = model.AttachmentPoints[index];
            }
            else
            {
                int index = model.Header.Length > 9 ? (int)((model.Header[9] >> (slot * 8)) & 0xFF) : 0xFF;
                if (index == 0xFF || !model.Vertices.TryGetValue(Frame + 1, out var verts) || index >= verts.Count)
                    return (0, 0, 0);
                point = verts[index];
            }
            return (point.X << 4, point.Y << 4, point.Z << 4);
        }
        return Bounds is { } bounds ? (bounds[0] << 4, bounds[1] << 4, bounds[2] << 4) : (0, 0, 0);
    }
}

/// <summary>
/// The 0x4C-byte anchor node <c>gCreateModelNode</c> builds for an owner entity
/// (<c>gCreateModelNode.c:174-184,228-236</c>) and every object of the request keeps at <c>+0x1C</c>. It
/// outlives the owner, so a timed child is still placed by it.
/// </summary>
public sealed class SpawnAnchorNode
{
    public SpawnAnchorNode(SpawnModelInstance holder)
    {
        ArgumentNullException.ThrowIfNull(holder);
        Holder = holder;
        Basis = holder.Basis;
        (X, Y, Z) = (holder.X, holder.Y, holder.Z);
        Scale = holder.Scale;
    }

    /// <summary><c>+0x34</c>: the owner's instance, its private copy after the detach, or null.</summary>
    public SpawnModelInstance? Holder { get; private set; }

    /// <summary><c>+0x04..+0x24</c>, read only without a holder.</summary>
    public int[] Basis { get; }

    /// <summary><c>+0x28..+0x30</c>, read only without a holder.</summary>
    public int X { get; private set; }

    /// <inheritdoc cref="X"/>
    public int Y { get; private set; }

    /// <inheritdoc cref="X"/>
    public int Z { get; private set; }

    /// <summary><c>+0x3C</c>, latched when the node is created.</summary>
    public short Scale { get; }

    /// <summary><c>+0x38</c>: set once the owner's <c>+0x08</c> word no longer matches the node's copy.</summary>
    public bool Detached { get; private set; }

    /// <summary>
    /// <c>+0x34</c> points into the owner (<c>gCreateModelNode.c:181</c>, <c>:215-217</c>), so an attached
    /// node always reads the owner's current instance.
    /// </summary>
    public void FollowOwner(SpawnModelInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!Detached) Holder = instance;
    }

    /// <summary>
    /// The detach of <c>gSyncAttachedNodes.c:118-171</c>. Without node flag 4 the node takes a private
    /// copy of the instance (<c>:120-127</c>); with it - or when that allocation fails, which is not
    /// modelled - it freezes basis and effect point and drops the holder (<c>:129-168</c>).
    /// </summary>
    internal void Detach(bool keepInstance)
    {
        if (Detached || Holder is not { } holder) return;
        Detached = true;                                          // :170
        if (keepInstance) return;
        var point = holder.EffectPoint(-1);                       // :153
        X = unchecked(holder.X + point.X);                        // :163-166
        Y = unchecked(holder.Y + point.Y);
        Z = unchecked(holder.Z + point.Z);
        Holder = null;                                            // :167
    }
}
