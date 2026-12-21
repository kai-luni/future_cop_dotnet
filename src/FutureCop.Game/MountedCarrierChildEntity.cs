using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>The kind-0x15 entity spawned by the type-20 handler at parent +0x158 (one child) or by
/// the type-28 handler at parent +0x158+4*slot (up to four children, gInitType28Entity.c:60-75).</summary>
public sealed class MountedCarrierChildEntity : LiveEntity
{
    private readonly CactClassFiveEntity _parent;
    private readonly MountedTurretCarrier _carrier;
    private readonly MountedTurret _part;
    private readonly byte[] _animCommands = new byte[8];
    private EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;
    private EnemyEntity? _carrierOwner;
    private Func<int>? _nextRandom;

    internal MountedCarrierChildEntity(CactClassFiveEntity parent, Func<int, Model?> resolveModel,
        int slot = 0, ArmyTypeHandler? attack = null)
    {
        _parent = parent;
        // CactClassFiveEntity stores the spawn team/group separately; seed the mutable entity-byte
        // views before any child snapshots them (gInitEntityBase.c:118-120, gSpawnMountedPartChild.c:103-105).
        parent.Team18 = (byte)parent.Team;
        parent.Group17 = (byte)parent.Group;
        _carrier = new MountedTurretCarrier(parent.Record, parent.RuntimeId);
        SyncCarrier();
        _part = _carrier.AttachChild(slot);
        // gSetupMountedTurretCarrier.c:76 / gInitType28Entity.c:71: the child's model holder is the
        // resolved aRSL entry 3+slot (LSRa entry 3 for the type-20 child), not the second Cobj.
        var resources = parent.Record.Resources;
        int modelIndex = 3 + slot;
        if (resources.Count > modelIndex && resources[modelIndex].Type == "Cobj" && resources[modelIndex].Id != 0)
            _part.Model = resolveModel(resources[modelIndex].Id);
        _part.ResolvePartPosition = (_, part) => ParentPartPosition(part);
        _part.InitializePose();
        Flags = parent.Flags & 0x7FFFDFFFu; // gInitEntityBase.c:133,135-137, before actor setup.
        Flags &= ~0x400000u;
        if ((Flags & 0x80) != 0) Flags |= RetiredFlag;
        Health = MaxHealth = parent.Health;
        Word1A = parent.Word1A;
        Group17 = (byte)parent.Group;
        Team18 = (byte)parent.Team;
        Flags19 = (byte)(parent.Flags19 & 15);
        // gSpawnMountedPartChild.c:114 / gInitType28Entity.c:71: args.unk20 = the per-slot column
        // byte (tACT +0x4D for type 20, +0x50+slot for type 28) lands at child +0x20.
        SlotIndex = _part.DamageResponse;
        Uv92 = parent.Uv92;
        Uv93 = parent.Uv93;
        Attack = attack;
        RefreshCoord();
    }

    public CactClassFiveEntity Parent => _parent;
    public MountedTurret Part => _part;

    /// <summary>
    /// The child's +0xA0 attack slot (gInitActorFromSpawn.c: the copy of the carrier's slot unless
    /// the per-slot flag byte carries bit 0x4), or null when the gate closed. Initialized directly
    /// from the descriptor the copy would carry - nothing writes the carrier's slot between its
    /// class-5 init and the copy.
    /// </summary>
    public ArmyTypeHandler? Attack { get; }

    public override int RecordId => _parent.RecordId;
    public override int DispatchType => 0x15;
    public override (int X, int Z) GroundPosition => (_part.Position.X, _part.Position.Z);

    private Vec3 ParentPartPosition(byte part)
    {
        if (_parent.Model is not { } model) return new Vec3(_parent.X, _parent.Y, _parent.Z);
        int frame = Math.Max(0, (int)(_parent.Animation?.Frame ?? 0));
        var point = PlayerAssembly.Point(model, frame, part,
            new Gte.Mat(_parent.Basis, _parent.X, _parent.Y, _parent.Z));
        return new Vec3(point.X, point.Y, point.Z);
    }

    private void SyncCarrier()
    {
        _carrier.Position = new Vec3(_parent.X, _parent.Y, _parent.Z);
        Array.Copy(_parent.Basis, _carrier.Basis, 9);
        _carrier.Health = _parent.Health;
        _carrier.Flags = _parent.Flags;
        _carrier.ActiveWord = _parent.RuntimeId;
        _carrier.SteeringFlags = _parent.RailMover?.Flags ?? 0;
        _carrier.YawBias = unchecked((short)(_parent.RailMover?.OldYaw ?? 0));
        _carrier.GroundHeight = _parent.RailMover?.BaseSpeed ?? 0;
        _carrier.GroundLimit = _parent.RailMover?.CurrentSpeed ?? 0;
    }

    private void RefreshCoord()
    {
        var p = _part.Position;
        Coord = _part.Model is { } model
            ? CollisionCoord.FromModel(p.X, p.Y, p.Z, model, _part.Frame, _part.Basis)
            : CollisionCoord.FromFrameBounds(p.X, p.Y, p.Z, Array.Empty<short[]>());
    }

    /// <summary>
    /// Binds the child's attack world for gUpdateMountedTurret.c:348-364. Bit 8 selects the
    /// carrier actor and no secondary actor; otherwise the child is primary and carrier secondary.
    /// gStepAttackScheduler.c:162-167 consumes the secondary queue first and the primary queue last.
    /// </summary>
    internal void ArmChildAttack(EnemyWorld? attackWorld, Func<int>? nextRandom)
    {
        if (Attack is not { HasAttack: true } handler || attackWorld is null) return;
        _attackWorld = attackWorld;
        _nextRandom = nextRandom;
        _attackOwner = attackWorld.NewOwner();
        _attackOwner.Id = RuntimeId;
        _attackOwner.Mode16 = (byte)DispatchType;
        _attackOwner.Type18 = (byte)Team18;
        _attackOwner.Word14 = (ushort)RecordId;
        _attackOwner.LineOfSightProbe = attackWorld.DefaultLineOfSightProbe;
        // This is a view of the existing carrier, not an extra target-table entity.
        _carrierOwner = new EnemyEntity { LineOfSightProbe = attackWorld.DefaultLineOfSightProbe };
        _part.StepAttack = (part, dt, parentOnly, fireFlag) =>
        {
            if (_attackOwner is null || _carrierOwner is null || _attackWorld is null) return 0;
            SyncAttackOwner();
            SyncCarrierOwner();
            int result = EnemyAttackScheduler.Step(handler.Slot, dt,
                parentOnly ? _carrierOwner : _attackOwner, parentOnly ? null : _carrierOwner,
                fireFlag, _attackWorld);
            SyncTargeting();
            return result;
        };
        _part.FireAttack = part =>
        {
            if (_attackOwner is null || _carrierOwner is null || _attackWorld is null) return;
            SyncAttackOwner();
            SyncCarrierOwner();
            EnemyWeaponFire.FireUnchecked(handler.Slot, _attackOwner, _carrierOwner, 1, _attackWorld);
        };
        if (nextRandom is not null)
            _part.AdvanceAnimation = (part, dt) =>
                MechAnimation.Advance(_animCommands, part.Track, nextRandom, dt, 0);
        SyncAttackOwner();
        SyncTargeting();
    }

    /// <summary>
    /// The child's targeting bytes alias its attack slot: +0xA6 is slot +0x06 (TargetClass06),
    /// +0xB8/+0xBC are slot +0x18/+0x1C (the cached target and its id, gAcquireAttackTarget.c:49).
    /// gUpdateMountedTurret.c:192-240 reads them when aiming, so the port copies the slot views
    /// onto the part before each tick and after each scheduler step.
    /// </summary>
    private void SyncTargeting()
    {
        if (Attack is not { } handler) return;
        var slot = handler.Slot;
        _part.Targeting = slot.TargetClass06 != 0;
        _part.TargetId = slot.Target18Value;
        _part.Target = slot.Target18 is { } target
            ? (target.Id, new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ))
            : null;
    }

    // Actor view of the carrier passed as info by gUpdateMountedTurret.c:350-364. The command
    // queue aliases the carrier's obj+0x0C slots, and its pose comes from the live carrier.
    private void SyncCarrierOwner()
    {
        if (_carrierOwner is null) return;
        int x = _parent.X, y = _parent.Y, z = _parent.Z;
        int team = _parent.Team18; // gDispatchQueuedEntityCommands.c:148-150 can change +0x18 after spawn
        EntityCommandQueue? commands = _parent.CommandQueue;
        var basis = _parent.Basis;
        _carrierOwner.Id = _parent.RuntimeId;
        _carrierOwner.Mode16 = (byte)_parent.DispatchType;
        _carrierOwner.Type17 = _parent.Group17;
        _carrierOwner.Type18 = (byte)team;
        _carrierOwner.Prio19 = _parent.Flags19;
        _carrierOwner.Word14 = _carrierOwner.Team14 = (ushort)_parent.RecordId; // gInitEntityBase.c:118-119, +0x14 tag
        if (commands is not null) _carrierOwner.BindCommandQueue(commands);
        _carrierOwner.PositionX = x;
        _carrierOwner.PositionY = y;
        _carrierOwner.PositionZ = z;
        _carrierOwner.Vec5CX = _parent.Coord?.X ?? x;
        _carrierOwner.Vec5CY = _parent.Coord?.Y ?? y;
        _carrierOwner.Vec5CZ = _parent.Coord?.Z ?? z;
        _carrierOwner.FacingX = basis[6];
        _carrierOwner.FacingY = basis[7];
        _carrierOwner.FacingZ = basis[8];
        _carrierOwner.HeadingX = _parent.DirX;
        _carrierOwner.HeadingY = 0;
        _carrierOwner.HeadingZ = _parent.DirZ;
        _carrierOwner.Radius68 = _parent.Coord?.Radius ?? 0;
        _carrierOwner.State84 = _parent.RailMover?.CurrentSpeed ?? 0;
        _carrierOwner.FlagWord24 = _parent.Flags;
        _carrierOwner.State1C = _parent.Health;
    }

    private void SyncAttackOwner()
    {
        if (_attackOwner is null) return;
        _attackOwner.PositionX = _part.Position.X;
        _attackOwner.PositionY = _part.Position.Y;
        _attackOwner.PositionZ = _part.Position.Z;
        _attackOwner.Vec5CX = _part.ReferenceVertex.X;
        _attackOwner.Vec5CY = _part.ReferenceVertex.Y;
        _attackOwner.Vec5CZ = _part.ReferenceVertex.Z;
        _attackOwner.FacingX = _part.Basis[6];
        _attackOwner.FacingY = _part.Basis[7];
        _attackOwner.FacingZ = _part.Basis[8];
        _attackOwner.HeadingX = _part.Basis[6];
        _attackOwner.HeadingY = _part.Basis[7];
        _attackOwner.HeadingZ = _part.Basis[8];
        _attackOwner.Radius68 = Coord?.Radius ?? 0;
        _attackOwner.Team14 = unchecked((ushort)Team18);
        _attackOwner.FlagWord24 = Flags;
        _attackOwner.State1C = (Flags & RetiredFlag) != 0 ? unchecked((short)-1) : (short)0;
    }

    internal void StepFromParent(int dt, bool copyHealthBeforeTick = true)
    {
        SyncCarrier();
        if (copyHealthBeforeTick)
        {
            // gHandleMountedTurretCarrierMessages.c:96-99 (type 20 msg 6): child +0x1C = parent +0x1C
            // before gUpdateMountedTurret. The type-28 msg-6 arm ticks first and syncs after.
            _part.Health = _parent.Health;
            Health = _part.Health;
        }
        SyncAttackOwner();
        SyncTargeting();
        _part.Tick(dt);
        SyncAttackOwner();
        RefreshCoord();
    }

    internal void FinishSpawn() => Flags = _part.Flags & ~0x10u | (Flags & 0x10u);

    /// <summary>
    /// The parent-side damage sync of gHandleMountedTurretCarrierMessages.c:101-113 (type 20) and
    /// gHandleType28Entity.c:127-141 (type 28): copy the parent's flag bit 0x02000000 and health word
    /// onto the child and run gFlagQuartileChange when the child's column byte is nonzero and its
    /// flags lack 0x40000. The type-28 arm additionally skips children whose per-slot flag byte
    /// carries bit 0x1 (child +0xE8 &amp; 1).
    /// </summary>
    internal void SyncDamage(EntityWorld world, bool gateOnSlotFlagBit0 = false)
    {
        if (gateOnSlotFlagBit0 && (_part.TurretFlags & 1) != 0) return;
        Flags = (Flags & ~DamagedFlag) | (_parent.Flags & DamagedFlag);
        short previous = Health;
        Health = _parent.Health;
        if (SlotIndex != 0 && (Flags & SelfPositionedFlag) == 0)
            FlagQuartileChange(this, world, previous);
    }

    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        switch (message)
        {
            case 1: return 0xF0;
            case 2 or 3 or 6: return 0;
            case 10: return ReferenceEquals(data, _parent) ? 0 : 1;
            case 9 when (_part.TurretFlags & 1) == 0: return 0;
            case 11 or 14 when (_part.TurretFlags & 1) == 0:
                _parent.HandleMessage(message, world, data);
                return 0;
            case 5:
                // gHandleMountedPartMsg.c:103-121: a type-0x1C parent drops this child from its
                // +0x158 slot array, any other parent clears the first entry.
                for (int i = 0; i < _parent.Children.Length; i++)
                {
                    if (!ReferenceEquals(_parent.Children[i], this)) continue;
                    _parent.Children[i] = null;
                    break;
                }
                if ((_part.TurretFlags & 1) == 0) _parent.Health = -1;
                break;
        }
        return BaseHandler(message, this, world, data);
    }
}
