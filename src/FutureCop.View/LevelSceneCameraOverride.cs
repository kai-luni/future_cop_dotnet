using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// The readers of the focus entity <c>D_8009F9A0</c> beyond the listener records and the eye, the
/// order in which the players see it, and the target table of a type-80 rail.
/// </summary>
/// <remarks>
/// <para>
/// Census of the retail loads of <c>D_8009F9A0</c> (asm/us/main.s) and where the port reads it:
/// </para>
/// <list type="bullet">
/// <item><c>gPrepareAndSubmitFrame.c:161-164</c> (0x80025B30) with <c>gPlacePlayerViews.c:85-121</c>
/// (0x80056634): <see cref="PlaceFocusViews"/>, at the start of the first session frame.</item>
/// <item><c>gStepGameplayFrameTime.c:84-95</c> (0x800270AC): <see cref="ApplyFocusFrameDelta"/>.</item>
/// <item><c>gRunSoloSessionFrame.c:196-199</c> (0x80027400): <see cref="InGameHudHidden"/>.</item>
/// <item><c>gRunGameFrameLoop.c:152-158</c> (0x800286FC): the listener records.</item>
/// <item><c>gRunViewScenePasses.c:80-84</c> (0x8003F6E4): <see cref="SceneCentre"/>.</item>
/// <item><c>gCullActiveEntitiesSolo.c:93-99</c>, <c>gCullActiveEntitiesSplit.c:86-91</c> (0x8004DF30,
/// 0x8004E2A0): the two cull drivers.</item>
/// <item><c>gUpdatePlayerFormAndMotion.c:179,253,259</c> (0x80055A70, 0x80055D14):
/// <c>MechWorld.Focus</c>, bound in <see cref="PublishPlayerFocus"/>.</item>
/// <item><c>gComputeCameraEye.c:120</c>, <c>gUpdateChaseCamera.c:275</c> (0x80056268, 0x80056BA4):
/// the chase camera.</item>
/// </list>
/// <para>
/// Ownership and the single entity table. <c>gBroadcastEntityMessage.c:47-53</c> walks D_800A8F90,
/// which the cull fills in D_8009FA40 order, and that list is in append order
/// (<c>gSpawnQueuedEntity</c>, <c>gAppendEntityToList</c>): Cact actors at their archive position,
/// spawner units after all of them. The port splits the list over <see cref="EntityWorld"/>, the
/// map-object registry, the Sky Captain and the player units.
/// </para>
/// <list type="bullet">
/// <item>Several type-80 objects: each message 6 takes the global from the previous one
/// (<c>gHandleCameraOverrideMsg.c:122</c>), so the last one in the list owns it after the walk. Every
/// type-80 unit, placed or spawned, is appended to <see cref="EntityWorld.Units"/>, and the placed
/// ones are loaded before any spawner runs, so the owner after the walk is the retail one.</item>
/// <item>The players: message 6 of a type-1 entity is its whole update
/// (<c>gHandlePlayerEntityMsg.c:94-95</c>), inside the same walk. A player sees the global, and the
/// position, heading and state behind it, as the entries before it left them. A type-80 object behind
/// the player in the list - every spawned one - is therefore seen as of the previous frame. The port
/// updates the players after the walk, so <see cref="_playerFocus"/> keeps what each of them saw.</item>
/// <item>Not reproduced: a player who retires the focus with Start (<c>gUpdatePlayerFormAndMotion.c:
/// 258-261</c>) clears its id in mid-walk, and <c>gBroadcastEntityMessage.c:50</c> then skips a focus
/// that stands behind him. The port has stepped that object already; it moves one step more before the
/// sweep of the same frame sends message 5.</item>
/// </list>
/// </remarks>
public sealed partial class LevelScene
{
    /// <summary>What <c>gUpdatePlayerEntity</c> of one player reads through <c>D_8009F9A0</c>.</summary>
    private readonly record struct PlayerFocusView(LiveEntity? Entity,
        (int X, int Y, int Z, short Heading, sbyte State)? Chase);

    private readonly PlayerFocusView[] _playerFocus = new PlayerFocusView[2];

    /// <summary>The locomotion remainder <c>unkB6</c> once a delta override has run, else the host's.</summary>
    private int _focusStepRemainder;
    private bool _focusDeltaUsed;
    private Dictionary<(int Type, int Id), EntityRecord>? _actorRecords;

    /// <summary>The type-80 object behind the global, or null.</summary>
    private SpawnedCsacUnit? CameraOverrideUnit =>
        CameraOverrideFocus is SpawnedCsacUnit { Handler: EntityHandlerKind.CameraOverride } unit ? unit : null;

    /// <summary>
    /// <c>gRunSoloSessionFrame.c:196-199</c>: byte +0x11F of the focus hides <c>gDrawInGameHud</c>. Only
    /// the solo frame tests it; <c>gRunSessionFrame.c</c> does not read the global.
    /// </summary>
    public bool InGameHudHidden => _secondPlayer is null && CameraOverrideUnit is { } unit && unit.CameraControl[3] != 0;

    /// <summary>
    /// <c>gStepGameplayFrameTime.c:89-95</c>: with bytes +0x11C and +0x11D of the focus both set the
    /// frame delta is <c>+0x11D * 5</c>, capped at 0x3C like every delta. The locomotion substeps follow
    /// from it (<c>gUpdatePlayerEntity.c:238-242</c>: <c>(delta + unkB6) &gt;&gt; 3</c>, remainder
    /// <c>&amp; 7</c>), so the host's count, which it derived from its own delta, is replaced.
    /// </summary>
    /// <remarks>
    /// The focus override leaves <c>gFrameTime</c> alone and changes only <c>gFrameDelta</c>.
    /// Unported demo playback (<c>gStepGameplayFrameTime.c:98-107</c>) replaces the delta and
    /// rewrites both <c>gFrameTime</c> and <c>gGameClock</c>.
    /// </remarks>
    private (int Delta, int Steps) ApplyFocusFrameDelta(int dt, int steps)
    {
        if (CameraOverrideUnit is { } unit && unit.CameraControl[0] != 0 && unit.CameraControl[1] != 0)
        {
            dt = Math.Min(unit.CameraControl[1] * 5, 0x3C);
            _focusDeltaUsed = true;
        }
        else if (!_focusDeltaUsed)
        {
            // The remainder the host carries: the same accumulator, seen from the outside.
            _focusStepRemainder = unchecked(_focusStepRemainder + dt - steps * RetailClock.LocomotionTicks) & 7;
            return (dt, steps);
        }
        // From the first override on the host's accumulator no longer is unkB6.
        int total = dt + _focusStepRemainder;
        _focusStepRemainder = total & 7;
        return (dt, total >> 3);
    }

    /// <summary>
    /// <c>gPlacePlayerViews</c> (<c>func_80056634</c>): <c>gPrepareAndSubmitFrame.c:161-164</c> calls it
    /// once, after the asset queue has drained and before the frame clock starts, when the load left a
    /// focus entity. The port has no separate load end, so the start of the first session frame is it.
    /// </summary>
    private void PlaceFocusViews()
    {
        if (CameraOverrideUnit is not { } unit) return;
        if (_walker is { } first)
            ChaseCamera.PlaceAtFocus((unit.X, unit.Y, unit.Z), unit.CameraHeading, unit.CameraState, first.Progress);
        if (_secondPlayer is { } second)
            SecondChaseCamera.PlaceAtFocus((unit.X, unit.Y, unit.Z), unit.CameraHeading, unit.CameraState, second.Progress);
    }

    /// <summary>
    /// The centre <c>gRunViewScenePasses.c:80-94</c> hands to its nine list passes, which cull at
    /// 0x1FFFF from it: +0x50 of the focus entity while one is set.
    /// </summary>
    /// <remarks>
    /// Without a focus retail passes <c>gGetViewGroundAnchor(view)</c>, the point (x, 0, z) the view
    /// looks at. The port has always culled from the viewing player there; that arm is unchanged.
    /// </remarks>
    private (int X, int Y, int Z) SceneCentre(in ViewPass pass) => CameraOverrideFocus switch
    {
        null => pass.Origin,
        SpawnedCsacUnit unit => (unit.X, unit.Y, unit.Z),
        // The other entity classes publish +0x50 and +0x58 only.
        var focus => (focus.GroundPosition.X, pass.Origin.Y, focus.GroundPosition.Z),
    };

    /// <summary>The cull centre of <c>gCullActiveEntitiesSolo.c:92-99</c>: player 1, or the focus.</summary>
    private (int X, int Z) CullCentre() =>
        CameraOverrideFocus is { } focus ? focus.GroundPosition
        : _walker is { } body ? (body.X, body.Z) : (MechWorld.X, MechWorld.Z);

    private PlayerFocusView ReadFocus() => new(CameraOverrideFocus, ActiveChaseFocus);

    /// <summary>The state of the global before message 6 walks the table.</summary>
    private void BeginFocusWalk()
    {
        _playerFocus[0] = ReadFocus();
        _playerFocus[1] = _playerFocus[0];
    }

    /// <summary>
    /// A type-80 object has run its message 6: the players behind it in the list see the result. Only a
    /// Cact actor can stand before a player; a spawner unit is appended after the whole archive.
    /// </summary>
    private void AdvanceFocusWalk(LiveEntity self)
    {
        if (self is not SpawnedCsacUnit { SourceSlot.Record: { Container: EntityContainer.Cact } record }) return;
        for (int side = 0; side < _playerFocus.Length; side++)
            if (_playerEntitySlots[side] is { } player && record.HeaderOffset < PlayerRecordOffset(player.RecordId))
                _playerFocus[side] = ReadFocus();
    }

    /// <summary>Hands player <paramref name="side"/>'s view of the global to <c>MechWorld.Focus</c>.</summary>
    private void PublishPlayerFocus(int side)
    {
        if (_walkerWorld is not { } world) return;
        world.Focus = _playerFocus[side].Entity;
        world.RetireEntity ??= entity =>
        {
            if (_entities is { } entities && entity is LiveEntity live) LiveEntity.Retire(live, entities);
        };
    }

    /// <summary>
    /// <c>gFindTargetEntity</c> of a type-80 rail (<c>gSelectNextPathNode.c:114-115</c>) over
    /// D_800A8F90: the members of the frame's cull in list order, as <see cref="BuildCollisionList"/>
    /// orders them; before the first cull it is empty.
    /// </summary>
    /// <remarks>
    /// The link <c>gInitRailSegment.c:237</c> picks at the spawn is asked for with range 0 here: retail
    /// writes the range word +0x2E only afterwards (<c>:314-327</c>) and reads what the pool slot held.
    /// </remarks>
    private RailTarget? FindRailTarget(SpawnedCsacUnit seeker, int type, int value, int maxDist)
    {
        var position = seeker.RailMover is { Network: not null } rail ? (rail.X, rail.Z) : (seeker.X, seeker.Z);
        return RailTargetSearch.FindNearest(seeker, position, RailTargetTable(), type, value, maxDist);
    }

    private IEnumerable<RailTargetCandidate> RailTargetTable()
    {
        var table = new List<(long Position, RailTargetCandidate Entry)>();
        if (_entities is not { } world || _frameIndex == 0) return Array.Empty<RailTargetCandidate>();
        var active = world.Active;
        for (int i = 0; i < active.Count; i++)
        {
            var entity = active[i];
            var (group, team) = HeaderBytes(entity);
            table.Add((TablePosition(entity) ?? (1L << 32) + i, new RailTargetCandidate(entity,
                entity.RecordId & 0xFFFF, entity.DispatchType, group, team, entity.Flags,
                new RailTarget(() => entity.RuntimeId, () => entity.GroundPosition))));
        }
        foreach (var item in ObjectRegistry.LiveObjects.Entries)
        {
            if (CollisionListProxy.Describe(item) is not { } described || (described.Flags & 0x20000000) == 0) continue;
            var record = described.Record;
            // Elevators and movers only change their height or travel; the live centre is read again.
            table.Add((record.HeaderOffset, new RailTargetCandidate(item, record.Id & 0xFFFF, item.EntityType,
                record.U8(0x1D), record.Team, described.Flags,
                new RailTarget(() => item.Id, () => RegistryPosition(item)))));
        }
        if (_skyCaptain is { Record: { } captain, Target: { } target, Drone: { } drone })
            table.Add((captain.HeaderOffset, new RailTargetCandidate(target, captain.Id & 0xFFFF, captain.Type,
                captain.U8(0x1D), captain.Team, drone.Body.Flags24,
                new RailTarget(() => LockIdentity(target), () => target.GroundPosition))));
        foreach (var player in _playerEntitySlots)
        {
            if (player is null) continue;
            table.Add((PlayerRecordOffset(player.RecordId), new RailTargetCandidate(player,
                player.RecordId & 0xFFFF, player.DispatchType, HeaderBytes(player).Group, player.Team, player.Flags,
                new RailTarget(() => player.RuntimeId, () => player.GroundPosition))));
        }
        return table.OrderBy(e => e.Position).Select(e => e.Entry);
    }

    private long? TablePosition(LiveEntity entity) =>
        entity is SpawnedCsacUnit { SourceSlot.Record: { Container: EntityContainer.Cact } placed }
            ? placed.HeaderOffset
            : ArchiveOffset(entity);

    private static (int X, int Z) RegistryPosition(IRegisteredMapObject item) => item switch
    {
        Elevator lift => (lift.X, lift.Z),
        PlacedProp prop => (prop.X, prop.Z),
        MoverObject mover => (mover.X, mover.Z),
        _ => default,
    };

    /// <summary>
    /// obj+0x17 and obj+0x18 (<c>gInitEntityBase.c:118-120</c>: record +0x1D and +0x1C) of a list member.
    /// </summary>
    private (int Group, int Team) HeaderBytes(LiveEntity entity)
    {
        switch (entity)
        {
            case ICsacNodeId node: return (node.Field17, node.Field18);
            case CaptureObjective outpost: return (outpost.Group, outpost.Team);
            case ObjectiveChildPart { Parent: { } parent } part: return (parent.Group, part.Team);
            case MountedCarrierChildEntity child: return (child.Group17, child.Team18);
        }
        if (_actorRecords is null)
        {
            _actorRecords = new Dictionary<(int, int), EntityRecord>();
            foreach (var record in MissionEntities.Load(_file))
                if (record.Container == EntityContainer.Cact) _actorRecords.TryAdd((record.Type, record.Id), record);
        }
        return _actorRecords.TryGetValue((entity.DispatchType, entity.RecordId), out var source)
            ? (source.U8(0x1D), source.Team)
            : (entity.Group17, entity.Team18);
    }
}
