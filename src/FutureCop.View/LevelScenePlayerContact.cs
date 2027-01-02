using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    private readonly Dictionary<object, CollisionListProxy> _collisionProxies = new(ReferenceEqualityComparer.Instance);
    private readonly List<(long Position, CollisionListEntry Entry)> _collisionList = new();
    private Dictionary<int, int>? _playerRecordOffsets;

    /// <summary>
    /// func_80026D5C -> func_80062FB4 (gRunSoloSessionFrame.c:191-193, gRunSessionFrame.c:235): after
    /// the entity world tick and the view anchors of the frame, the region gather and pair sweep refill
    /// the per-player actor buckets D_800A8DC0. func_8005220C reads them in the next frame's message 6.
    /// </summary>
    private void UpdatePlayerCollisionCandidates()
    {
        if (_entities is not { } world || _walkerWorld is not { } walkers || !ChaseCamera.HasCamera) return;
        int players = walkers.Players;
        if (players != 1 && !SecondChaseCamera.HasCamera) return;
        var view0 = CollisionViewOf(0, ChaseCamera, players);
        var view1 = players == 1 ? default : CollisionViewOf(1, SecondChaseCamera, players);
        var header = Map.Header;
        var session = new CollisionGridSession(_sessionMode, players, header.CellLimitX, header.CellLimitZ, header.Border);
        walkers.Candidates.Update(world, BuildCollisionList(world), session, view0, view1);
    }

    /// <summary>
    /// The coverage half of func_80066C9C (gUpdateCameraAnchor.c): the view's camera rotation in the
    /// GTE, then func_80064460 over the 5x5 window at the anchor origin. The renderer samples the same
    /// window from the same record.
    /// </summary>
    private CollisionView CollisionViewOf(int view, ChaseCameraState chase, int players)
    {
        var pair = _viewGroundAnchors[view];
        var rot = chase.Rotation;
        var rotation = Gte.Load(new Gte.Mat(new[]
        {
            rot[0], rot[3], rot[6],
            rot[1], rot[4], rot[7],
            rot[2], rot[5], rot[8],
        }, 0, 0, 0));
        var eye = chase.Eye;
        var window = CellWindow.Sample(Map, eye.X, eye.Y, eye.Z, pair.CellZ, pair.CellX, players, rotation,
            skipMissing: true);
        var masks = new int[window.Length];
        for (int i = 0; i < masks.Length; i++) masks[i] = window[i].Mask;
        return new CollisionView(pair, masks);
    }

    /// <summary>
    /// D_800A8F90 for the gather: the members of the frame's cull that the port keeps in
    /// <see cref="EntityWorld"/>, in the map-object registry, in the Sky Captain system and in the two
    /// player slots, in the order retail appended them to D_8009FA40.
    /// </summary>
    /// <remarks>
    /// gAppendEntityToList appends, so a Cact actor sits at its archive position (the loader walks the
    /// archive once, 8004D6D4.c) and everything a spawner or script creates follows in spawn order. The
    /// sort is stable, which keeps the child-before-parent order of <see cref="EntityWorld"/> and a
    /// player's companion before the player: gInitPlayerUnit spawns and so appends it inside the player's
    /// own message 2 (gInitPlayerUnit.c:205, gSpawnQueuedEntity.c:55-59). Entity classes the port does
    /// not model are absent: static type-11 scenery, types 27 and 31 and the wreck of func_80031690
    /// (kind 0x17, flags 0xD1). The projectiles are absent too, <see cref="DeliverShotContacts"/> pairs
    /// them; they append no candidate, carrying neither gate bit 0x40 nor 0x40000000
    /// (gFireEntityWeapon.c:193-199, gWeaponFireDispatch.c:178-179).
    /// </remarks>
    internal IReadOnlyList<CollisionListEntry> BuildCollisionList(EntityWorld world)
    {
        _collisionList.Clear();
        var active = world.Active;
        for (int i = 0; i < active.Count; i++)
        {
            var entity = active[i];
            if (entity.RuntimeId <= 0 || InstanceCoordOf(entity) is not { } coord) continue;
            _collisionList.Add((ArchiveOffset(entity) ?? (1L << 32) + i, new CollisionListEntry(entity, coord)));
        }
        foreach (var item in ObjectRegistry.LiveObjects.Entries)
        {
            if (CollisionListProxy.Describe(item) is not { } described) continue;
            // The cull's 0x20000000 bit is the membership of D_800A8F90 (gCullActiveEntitiesSolo.c:142).
            if (item.Id <= 0 || (described.Flags & 0x20000000) == 0) continue;
            var proxy = ProxyOf(item, described.Record);
            proxy.Refresh(item.Id, described.Flags, described.Coord);
            _collisionList.Add((described.Record.HeaderOffset, new CollisionListEntry(proxy, described.Coord)));
        }
        if (_skyCaptain is { Record: { } record } sky && RefreshCaptainProxy(sky, record) is { Coord: { } body } captain)
            _collisionList.Add((record.HeaderOffset, new CollisionListEntry(captain, body)));
        foreach (var player in _playerEntitySlots)
        {
            // Flag 8 of gInitPlayerUnit.c:207-208 keeps both players and their companions in the table.
            if (player is null) continue;
            long position = PlayerRecordOffset(player.RecordId);
            if (player.ChildDC is { RuntimeId: > 0 } companion && InstanceCoordOf(companion) is { } companionCoord)
                _collisionList.Add((position, new CollisionListEntry(companion, companionCoord)));
            if (InstanceCoordOf(player) is { } coord)
                _collisionList.Add((position, new CollisionListEntry(player, coord)));
        }
        return _collisionList.OrderBy(e => e.Position).Select(e => e.Entry).ToList();
    }

    private static long? ArchiveOffset(LiveEntity entity)
    {
        var record = entity switch
        {
            CactLinkedPropBase prop => prop.Record,
            LinkedPropBaseEntity linkedBase => linkedBase.Record,
            CactType11Entity type11 => type11.Record,
            CactClassFiveEntity classFive => classFive.Record,
            MountedCarrierChildEntity { CactParent: { } parent } => parent.Record,
            ResupplyActorEntity pad => pad.Record,
            _ => null,
        };
        return record is { Container: EntityContainer.Cact } ? record.HeaderOffset : null;
    }

    private long PlayerRecordOffset(int recordId)
    {
        if (_playerRecordOffsets is null)
        {
            _playerRecordOffsets = new Dictionary<int, int>();
            foreach (var record in MissionEntities.Load(_file))
                if (record.Type == 1) _playerRecordOffsets.TryAdd(record.Id, record.HeaderOffset);
        }
        return _playerRecordOffsets.TryGetValue(recordId, out int offset) ? offset : 0;
    }

    private CollisionListProxy ProxyOf(object source, EntityRecord record)
    {
        if (!_collisionProxies.TryGetValue(source, out var proxy))
            _collisionProxies[source] = proxy = new CollisionListProxy(source, record.Id, record.Type,
                unchecked((short)record.U16(0x1A)));
        return proxy;
    }

    /// <summary>
    /// The drone's entry: its flag word is the body's +0x24, and its id is the one the lock search
    /// uses, 0 while the grounded corpse is out of the pair pass.
    /// </summary>
    private CollisionListProxy? RefreshCaptainProxy(SkyCaptainSystem sky, EntityRecord record)
    {
        if (sky.Target is not { } target || sky.Drone is not { } drone) return null;
        var proxy = ProxyOf(target, record);
        var coord = target.PairCoord;
        proxy.Refresh(coord is null ? 0 : LockIdentity(target), drone.Body.Flags24, coord);
        return proxy;
    }

    /// <summary>
    /// obj+0x28 of a list member: the matrix, the +0x5C centre and the bounds of the displayed frame
    /// with the bound model.
    /// </summary>
    private CollisionCoord? InstanceCoordOf(LiveEntity entity)
    {
        switch (entity)
        {
            case PlayerUnit player:
                var body = ReferenceEquals(player, _secondPlayerUnit) ? _secondPlayer : _walker;
                return body is null ? null : CollisionCoord.FromModel(body.X, body.Y, body.Z, _parts[0].Model,
                    body.InstanceFrame, body.Basis);
            case CaptureObjective or ObjectiveChildPart:
                return EntityAimPoint(entity);
            case CactClassFiveEntity { Model: { } model } mover:
                return CollisionCoord.FromModel(mover.X, mover.Y, mover.Z, model, mover.Animation?.Frame ?? 0, mover.Basis);
            default:
                return entity.PairCoord;
        }
    }

    /// <summary>
    /// The placement of gSlewEntityAim (gSlewEntityAim.c:118, :191): the companion stands on point 0 of
    /// the player's main instance and turns with the player's yaw and roll and its own aim.
    /// </summary>
    private Gte.Mat CompanionMatrix(MechBody body, PlayerActor actor, PlayerAim aim)
    {
        var anchor = PlayerAssembly.Point(PlayerForm.ModelOf(actor, _file.Models, 0), body.InstanceFrame, 0,
            new Gte.Mat(body.Basis, body.X, body.Y, body.Z));
        var basis = new int[9];
        MechWalker.RotationMatrix(body.Angle + aim.YawOffset, aim.Pitch, body.Lift, basis);
        return new Gte.Mat(basis, anchor.X, anchor.Y, anchor.Z);
    }

    /// <summary>
    /// obj+0x28 of the player's companion: its model (LSRa slot 2) in the frame of its own track, which
    /// func_80055988:247 and func_80051AF8:139 commit whenever they move the track.
    /// </summary>
    private CollisionCoord? CompanionPairCoord(PlayerUnit unit)
    {
        int slot = ReferenceEquals(unit, _secondPlayerUnit) ? 1 : 0;
        if ((slot == 1 ? _secondPlayer : _walker) is not { } body) return null;
        if ((slot == 1 ? SecondActor : Actor) is not { } actor) return null;
        var matrix = _respawnCompanion[slot] ?? CompanionMatrix(body, actor, slot == 1 ? _secondPlayerAim : _playerAim);
        var coord = CollisionCoord.FromModel(matrix.Tx, matrix.Ty, matrix.Tz,
            PlayerForm.ModelOf(actor, _file.Models, 2), body.CompanionTrack.Frame, matrix.W);
        return _respawnCompanion[slot] is not null && _respawnCompanionCentre[slot] is { } stale
            ? coord with { X = stale.X, Y = stale.Y, Z = stale.Z } : coord;
    }

    /// <summary>
    /// The entity behind a candidate as func_8005220C:129-131 reads it at the contact: a retired entity
    /// answers id 0 and fails the id match, a live one brings its current pose.
    /// </summary>
    private MechContactTarget? ContactTargetOf(LiveEntity target)
    {
        if (target is CollisionListProxy proxy)
        {
            if (proxy.Source is SkyCaptainTarget)
            {
                if (_skyCaptain is { Record: { } record } sky) RefreshCaptainProxy(sky, record);
            }
            else if (proxy.Source is IRegisteredMapObject item && ObjectRegistry.LiveObjects.Entries.Contains(item)
                && CollisionListProxy.Describe(item) is { } described)
                proxy.Refresh(item.Id, described.Flags, described.Coord);
            else
                proxy.Refresh(0, proxy.Flags, proxy.Coord);
        }
        return target.RuntimeId > 0 && InstanceCoordOf(target) is { } coord
            ? new MechContactTarget(
                new MechEntityWords(target.RuntimeId, target.Word1A, unchecked((int)target.Flags)), coord)
            : null;
    }
}
