using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// The two collision answers of a rail mover (types 5, 20, 26 and 28): the message-11 speed exchange
/// gResolveRailMoverContact (func_800379D4) and the message-13 approach speed gUpdateChaseApproachSpeed
/// (func_80037B28). The rail block sits at obj+0xDC, so obj+0x118 is its flag word (+0x3C), +0x120 and
/// +0x124 the current and previous node (+0x44, +0x48), +0x10C the base speed (+0x30), +0x10E the target
/// speed (+0x32) and +0x11C the hold timer (+0x40).
/// </summary>
internal static class RailMoverContact
{
    /// <summary>obj+0x24 bit of an entity with a rail block (gInitRailSegment.c:220).</summary>
    internal const uint RailEntityFlag = 0x80000000;

    /// <summary>
    /// func_800379D4. Two rail movers trade speed instead of damage: the one ahead takes half of the
    /// other's speed. Everything else, and a mover with rail flag 0x80, goes to the base handler.
    /// </summary>
    internal static void Resolve(int message, LiveEntity self, RailPathMover rail, EntityWorld world, object? data)
    {
        uint flags = rail.Flags;
        if (flags >> 30 == 1)                                                     // gResolveRailMoverContact.c:87-90
        {
            self.Health = -1;
            rail.Flags |= 0xC0000000u;
        }
        // :92-97: rail flag 8, or a partner without a rail block, goes straight to the base handler.
        if ((flags & 8) != 0 || data is not LiveEntity { ContactRail: { } partner } other
            || (other.Flags & RailEntityFlag) == 0)
        {
            LiveEntity.BaseHandler(message, self, world, data);
            return;
        }
        // :98-103. The swap of :115-118 reuses the argument registers, so the base handler of :139 then
        // gets the partner as the receiver and as the hit record (asm 0x80037B10: $a1 swapped, $a2 not).
        var receiver = (flags & 0x40) == 0 && partner.HoldTimer >= 0 && ExchangeSpeed(rail, partner) ? other : self;
        if ((flags & 0x80) != 0) LiveEntity.BaseHandler(message, receiver, world, data); // :136-141
    }

    /// <summary>
    /// gResolveRailMoverContact.c:104-134, after the guards. Returns whether the partner took the role
    /// of the mover in front.
    /// </summary>
    private static bool ExchangeSpeed(RailPathMover self, RailPathMover partner)
    {
        unchecked
        {
            var (front, back) = (self, partner);                                  // object, other
            bool swap = partner.CurIndex == self.CurIndex
                ? Remaining(partner) < Remaining(self)                            // :104-110
                : partner.OldIndex == self.CurIndex;                              // :112-114
            if (swap) (front, back) = (partner, self);                            // :115-118
            if (back.CurIndex != front.CurIndex && front.OldIndex != back.CurIndex) return swap; // :119-125

            int sum = front.CurrentSpeed + (back.CurrentSpeed >> 1);              // :127-133
            int range = front.BaseSpeed << 1;
            front.CurrentSpeed = range < sum ? range : sum;
            front.HoldTimer = -300;
            back.HoldTimer = 300;
            back.CurrentSpeed >>= 1;
            return swap;
        }
    }

    /// <summary>The distance left on the segment, (obj+0xFC &lt;&lt; 8) - obj+0xF8.</summary>
    private static int Remaining(RailPathMover rail) => unchecked((rail.SegLength << 8) - rail.Progress);

    /// <summary>
    /// func_80037B28: slows <paramref name="self"/> for the closest entity ahead (obj+0x88/+0x90) for 300
    /// ticks. Behind another rail mover it takes half of that mover's speed; before anything else it
    /// slows down, or stops when close (a type 26 keeps a quarter of its speed).
    /// </summary>
    internal static void UpdateApproachSpeed(LiveEntity self, RailPathMover rail)
    {
        unchecked
        {
            uint flags = rail.Flags;
            if (self.Distance90 >= 0x4000 || (flags & 0x48) != 0 || flags >> 30 == 1) return;
            if (self.Closest88 is not { } target) return;
            var from = self.QueryCoord;
            var to = target.QueryCoord;
            int dx = to.X - from.X, dy = to.Y - from.Y, dz = to.Z - from.Z;
            int sign = dy >> 31;
            if (((sign + dy) ^ sign) - ((to.Height - from.Height) << 4) >= 0x1401) return;

            int length = MechMath.VectorLength3D(dx, dy, dz);
            int facing = 0x10000;
            if (length >= 16)
            {
                int dot = MechMath.Dot(rail.Dir[0], rail.Dir[1], rail.Dir[2], dx, dy, dz);
                int scale = (int)(0x80000000u / (uint)(length >> 1));
                facing = dot > 0 ? MechMath.FmulU(dot, scale) : -MechMath.FmulU(-dot, scale);
            }
            if (facing <= 0xF600 && (self.Distance90 >= 0x2000 || facing <= 0x8000)) return;

            if ((target.Flags & RailEntityFlag) != 0 && target.ContactRail is { } ahead)
            {
                if (ReferenceEquals(ahead.Network, rail.Network))
                {
                    if (ahead.CurIndex == rail.CurIndex)
                    {
                        if (Remaining(ahead) >= Remaining(rail)) return;
                    }
                    else if (rail.CurIndex != ahead.OldIndex && rail.NextIndex != ahead.CurIndex)
                    {
                        rail.HoldTimer = 1;
                        return;
                    }
                }
                rail.TargetSpeed = (short)(ahead.CurrentSpeed >> 1);
                if (rail.BaseSpeed < rail.TargetSpeed) rail.TargetSpeed = rail.BaseSpeed;
                rail.HoldTimer = 300;
                if (ahead.HoldTimer > 0) ahead.HoldTimer = 1;
                return;
            }

            if (facing > 0xF5FF && length < 0x4000)
                rail.TargetSpeed = (short)(self.DispatchType == 26 ? rail.BaseSpeed >> 2 : 0);
            else
                rail.TargetSpeed = (short)((rail.CurrentSpeed >> 1) + (rail.BaseSpeed >> 2));
            rail.HoldTimer = 300;
        }
    }
}
