namespace FutureCop.Game;

/// <summary>
/// The type-26 words the target pass reads and writes, wherever the entity class keeps them. The attack
/// slot at obj+0xA0 already holds obj+0xB8 (<see cref="AttackSlot.Target18"/>), +0xBC
/// (<see cref="AttackSlot.Target18Value"/>) and +0xC0 (<see cref="AttackSlot.AmmoGate20"/>); the rail
/// block at +0xDC holds +0x138/+0x13C as its cached target (+0x5C/+0x60).
/// </summary>
internal interface IType26Actor
{
    /// <summary>obj+0x15F.</summary>
    byte State15F { get; set; }

    /// <summary>obj+0x160.</summary>
    byte Flags160 { get; }

    /// <summary>obj+0x158.</summary>
    short SpeedLimit158 { get; }

    /// <summary>obj+0xA0, or null when the actor has no attack slot.</summary>
    AttackSlot? TargetSlot { get; }

    /// <summary>The attack world whose entity blocks the slot's target pointer refers to.</summary>
    EnemyWorld? TargetWorld { get; }
}

/// <summary>gHandleType26Contact (func_8002C3B0) and gConsiderType26Target (func_8002BFB4).</summary>
internal static class Type26TargetContact
{
    /// <summary>
    /// Message 11 of gHandleType26Entity.c:103-108: nothing in state 7, else the rail contact followed
    /// by the target pass over the same partner.
    /// </summary>
    internal static void Handle(int message, LiveEntity self, IType26Actor actor, RailPathMover rail,
        EntityWorld world, object? data)
    {
        if (actor.State15F == 7) return;
        RailMoverContact.Resolve(message, self, rail, world, data);
        if (data is LiveEntity candidate) Consider(self, actor, rail, world, candidate);
    }

    /// <summary>func_8002BFB4: takes or upgrades the target of a type-26 actor.</summary>
    internal static void Consider(LiveEntity self, IType26Actor actor, RailPathMover rail, EntityWorld world,
        LiveEntity candidate)
    {
        // The registry proxy of the drone stands for the drone's own block.
        if (candidate is CollisionListProxy { Source: LiveEntity source }) candidate = source;
        if (actor.TargetSlot is not { } slot) return;
        short health = self.Health;
        if (health < 0 || candidate.RuntimeId < 0) return;                       // :57-68
        if (candidate.Team18 == self.Team18) return;                             // :70-72
        if (slot.AmmoGate20 == 0) return;                                        // :74-76
        byte state = actor.State15F;
        if (state == 4 && slot.Target18 is not null) return;                     // :78-80

        if ((actor.Flags160 & 2) == 0 && health < 5 && state != 4)               // :82-101
        {
            if (state == 2 && rail.CachedTargetEntity is { } held && Priority(held) >= Priority(candidate)) return;
            // :92 issues command 1 first, which func_8002B1DC refuses for a health below 5.
            rail.Flags = (rail.Flags & 0xF0FFFFFFu) | 0x0A000000u;
            actor.State15F = 2;
            rail.TargetArg = unchecked((short)(candidate.RecordId & 0x7FFF));
            rail.SetCachedTarget(candidate);
            SyncCountdown(actor, rail);
            return;
        }
        if (state == 0)                                                          // :103-104
        {
            Acquire(self, actor, rail, slot, candidate);
        }
        else if (state == 1 && slot.Target18 is { } current                      // :105-110
                 && Priority(current, world) < Priority(candidate))
        {
            Point(actor, slot, candidate);
        }
    }

    /// <summary>
    /// Command 1 of gDispatchType26Command (func_8002B1DC, :113-150) from state 0, its only live caller
    /// here: a new target also selects path mode 2 when the mode is 0 or 9..14 (jtbl_80010FEC).
    /// </summary>
    private static void Acquire(LiveEntity self, IType26Actor actor, RailPathMover rail, AttackSlot slot,
        LiveEntity candidate)
    {
        if (self.Health < 5) return;
        if (slot.Target18 is not { } current || !ReferenceEquals(current, ViewOf(actor, candidate)))
        {
            Point(actor, slot, candidate);
            uint mode = (rail.Flags >> 24) & 0xF;
            if (mode is 0 or (>= 9 and < 15))
            {
                rail.Flags = (rail.Flags & 0xF0FFFFFFu) | 0x02000000u;
                rail.TargetArg = unchecked((short)(candidate.RecordId & 0x7FFF));
            }
        }
        actor.State15F = 1;
        SyncCountdown(actor, rail);
    }

    private static void Point(IType26Actor actor, AttackSlot slot, LiveEntity candidate)
    {
        var view = ViewOf(actor, candidate);
        slot.Target18 = view;
        slot.Target18Value = view.Id;
    }

    private static EnemyEntity ViewOf(IType26Actor actor, LiveEntity candidate) =>
        actor.TargetWorld is { } world ? world.TargetViewOf(candidate) : EnemyEntity.DetachedViewOf(candidate);

    /// <summary>gSyncCountdownFields (func_8002B1AC).</summary>
    private static void SyncCountdown(IType26Actor actor, RailPathMover rail)
    {
        rail.BaseSpeed = actor.SpeedLimit158;
        rail.TargetSpeed = rail.BaseSpeed;
    }

    /// <summary>obj+0x19 &amp; 0xF.</summary>
    private static int Priority(LiveEntity entity) => entity.Flags19 & 0xF;

    private static int Priority(EnemyEntity view, EntityWorld world) =>
        view.ResolveSource(world) is { } entity ? Priority(entity) : view.Prio19 & 0xF;
}
