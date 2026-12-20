using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>The kind-0x15 entity spawned by the type-20 handler at parent +0x158.</summary>
public sealed class MountedCarrierChildEntity : LiveEntity
{
    private readonly CactClassFiveEntity _parent;
    private readonly MountedTurretCarrier _carrier;
    private readonly MountedTurret _part;

    internal MountedCarrierChildEntity(CactClassFiveEntity parent, Func<int, Model?> resolveModel)
    {
        _parent = parent;
        _carrier = new MountedTurretCarrier(parent.Record, parent.RuntimeId);
        SyncCarrier();
        _part = _carrier.AttachChild();
        // gSetupMountedTurretCarrier.c:76: LSRa entry 3, not the second Cobj.
        var resources = parent.Record.Resources;
        if (resources.Count > 3 && resources[3].Type == "Cobj" && resources[3].Id != 0)
            _part.Model = resolveModel(resources[3].Id);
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
        SlotIndex = (byte)parent.Record.U8(0x4D);
        Uv92 = parent.Uv92;
        Uv93 = parent.Uv93;
        RefreshCoord();
    }

    public CactClassFiveEntity Parent => _parent;
    public MountedTurret Part => _part;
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

    internal void StepFromParent(int dt)
    {
        SyncCarrier();
        _part.Health = _parent.Health;
        Health = _part.Health;
        _part.Tick(dt);
        RefreshCoord();
    }

    internal void FinishSpawn() => Flags = _part.Flags & ~0x10u | (Flags & 0x10u);

    internal void SyncDamage(EntityWorld world)
    {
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
                if (ReferenceEquals(_parent.Children[0], this)) _parent.Children[0] = null;
                if ((_part.TurretFlags & 1) == 0) _parent.Health = -1;
                break;
        }
        return BaseHandler(message, this, world, data);
    }
}
