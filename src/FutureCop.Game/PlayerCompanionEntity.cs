namespace FutureCop.Game;

/// <summary>
/// The type-0x12 entity gInitPlayerUnit spawns with every player (gInitPlayerUnit.c:205-208 ->
/// gSpawnCompanionEntity, func_80057914) and keeps at the player's +0xDC. It has its own model
/// instance, so the pair sweep tests it next to its player; its handler func_80059ABC hands every hit
/// to the player.
/// </summary>
/// <remarks>
/// Like the player it stays outside <see cref="EntityWorld.Units"/>, and the scene draws it among the
/// player's five instances (func_800597C0). It lives as long as its player: a death clears neither id
/// (gRetirePlayerUnit.c:95 retires the player with argument 0).
/// </remarks>
public sealed class PlayerCompanionEntity : LiveEntity
{
    /// <summary>0xA20210 of gInitCompanionEntity.c:99 with the 0x10 and 8 of gInitPlayerUnit.c:206-208.</summary>
    private const uint SpawnFlags = 0xA20218;

    /// <summary>The bit of the id word +0x08 a death sets and the respawn clears (gRetirePlayerUnit.c:103).</summary>
    private const int DeadIdBit = 0x800000;

    internal PlayerCompanionEntity(PlayerUnit owner)
    {
        Owner = owner;
        // The words gSpawnCompanionEntity.c:94-107 copies; its slot and priority bytes are 0.
        Team18 = owner.Team18;
        Group17 = owner.Group17;
        Health = MaxHealth = owner.Health;
        Word1A = owner.Word1A;
        Uv92 = owner.Uv92;
        Uv93 = owner.Uv93;
        uint flags = owner.Flags & 0xFFBFFFFFu;                                   // gInitEntityBase.c:134
        if ((flags & IgnoreHitsFlag) != 0) flags |= RetiredFlag;                  // :135-137
        Flags = (flags & 0xBFFFFFFFu) | SpawnFlags;
    }

    /// <summary>obj+0xB4: the player.</summary>
    public PlayerUnit Owner { get; }

    /// <summary>obj+0x28 as gSlewEntityAim poses it. The scene owns the model and the pose.</summary>
    public Func<CollisionCoord?>? InstanceCoord { get; set; }

    /// <summary>obj+0x14: the player's own tag (gSpawnCompanionEntity.c:95).</summary>
    public override int RecordId => Owner.RecordId;

    /// <inheritdoc/>
    public override int DispatchType => 0x12;

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => InstanceCoord?.Invoke();

    /// <summary>obj+0x50/+0x58: point 0 of the player's main instance (gSlewEntityAim.c:118).</summary>
    public override (int X, int Z) GroundPosition =>
        PairCoord?.PartPose is { } pose ? (pose.Matrix.Tx, pose.Matrix.Tz) : Owner.GroundPosition;

    /// <inheritdoc/>
    public override int Word54 => PairCoord?.PartPose is { } pose ? pose.Matrix.Ty : Owner.Word54;

    /// <summary>obj+0x84: the player's speed (gSlewEntityAim.c:117).</summary>
    public override int Word84 => Owner.Word84;

    /// <summary>
    /// True once a non-session retirement (<c>gGameSession-&gt;active != 1</c>) replaced the companion's
    /// handler with <c>gDispatchRetiredPlayerChildMessage</c> (func_800578E4, gRetirePlayerUnit.c:137).
    /// </summary>
    public bool RetiredHandlerActive { get; private set; }

    /// <summary>
    /// True once <c>gSweepRetiredEntities</c> unlinked a retired (<c>RuntimeId == 0</c>) companion
    /// from <c>D_8009FA40</c> at frame end (gSweepRetiredEntities.c:50). Until swept, retail's
    /// <c>gSendMessageByTag</c> still visits the companion in list order without filtering on id.
    /// </summary>
    public bool SweptFromList { get; set; }

    /// <summary>gRetirePlayerUnit.c:103: sets bit 0x800000 on +0x08 id.</summary>
    internal void MarkRetiredIdBit() => RuntimeId |= DeadIdBit;

    /// <summary>gRetirePlayerUnit.c:107: flag 4 of 0xA5 takes it out of the sweep with the player.</summary>
    internal void ApplySessionDeadFlags() => Flags |= PlayerUnit.DeadFlags;

    /// <summary>gRetirePlayerUnit.c:137: installs gDispatchRetiredPlayerChildMessage.</summary>
    internal void InstallRetiredHandler() => RetiredHandlerActive = true;

    /// <summary>gUpdatePlayerEntity.c:233, then gRespawnPlayerEntity.c:132 and :163.</summary>
    internal void RespawnWithOwner()
    {
        Flags &= ~PlayerUnit.DeadFlags;                                           // -0xA6 is ~0xA5
        RuntimeId &= ~DeadIdBit;
        Flags &= 0xFCFFFFFFu;
        RetiredHandlerActive = false;
    }

    /// <summary>
    /// gHandleCompanionMessage (func_80059ABC). Messages 11 and 14 run the player's own
    /// gHandlePlayerHitMessage on the unchanged record. The C call also passes the part mask and a fifth
    /// argument 1, where the player's handler passes 0; func_800584BC reads neither (its asm loads no $a3
    /// and no stack argument).
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        // gDispatchRetiredPlayerChildMessage (func_800578E4, gRetirePlayerUnit.c:137): forwards
        // only message 5 to gEntityBaseHandler(5) (which returns 0) and returns 0 otherwise.
        if (RetiredHandlerActive) return 0;
        switch (message)
        {
            case 1: return 0xB8;
            case 2 or 6 or 9: return 0;
            case 3: return (Owner.Flags & 0x20) != 0 ? 0 : 5;                     // the scene draws it
            case 4 when Owner.SessionActive: return 0;                            // :92-95
            case 10: return ReferenceEquals(Owner, data) ? 0 : 1;                 // :81-82
            case 11 or 14: return Owner.HandleMessage(message, world, data);      // :89-91
            default: return BaseHandler(message, this, world, data);
        }
    }
}
