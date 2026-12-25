namespace FutureCop.Game;

/// <summary>
/// The pointer a rail mover keeps at <c>+0x5C</c>. Retail reads the target's id (<c>+0x08</c>) and
/// position (<c>+0x50/+0x58</c>) through it on every use (<c>gSelectNextPathNode.c:106,181-183</c>),
/// so both are live here as well.
/// </summary>
public sealed class RailTarget
{
    private readonly Func<int> _id;
    private readonly Func<(int X, int Z)> _position;

    public RailTarget(Func<int> id, Func<(int X, int Z)> position)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(position);
        _id = id;
        _position = position;
    }

    /// <summary>obj+0x08; 0 once the entity is retired (<c>gRetireEntity.c:59</c>).</summary>
    public int Id => _id();

    /// <summary>obj+0x50 and obj+0x58.</summary>
    public (int X, int Z) Position => _position();
}

/// <summary>The header words <c>gFindTargetEntity</c> reads of one D_800A8F90 entry.</summary>
/// <param name="Source">The entity behind the entry, compared with the seeker (<c>gFindTargetEntity.c:117</c>).</param>
/// <param name="Word14">obj+0x14 (u16), the record id.</param>
/// <param name="Type16">obj+0x16, the dispatch type.</param>
/// <param name="Group17">obj+0x17.</param>
/// <param name="Team18">obj+0x18.</param>
/// <param name="Flags24">obj+0x24.</param>
/// <param name="Target">The live id and position words.</param>
public readonly record struct RailTargetCandidate(object Source, int Word14, int Type16, int Group17, int Team18,
    uint Flags24, RailTarget Target);

/// <summary>
/// The one <c>gFindTargetEntity</c> (<c>func_8004E80C</c>) call of a path mover:
/// <c>gFindTargetEntity(seeker, type, value, 1, range &lt;&lt; 4, 0xFFFF0000, 0)</c>
/// (<c>gSelectNextPathNode.c:114-115</c>). Mode 1 keeps the nearest candidate, the facing constant
/// disables the cone test and the priority flag is 0, so an equal distance never replaces the earlier
/// entry.
/// </summary>
public static class RailTargetSearch
{
    /// <summary>
    /// <c>gFindTargetEntity.c:113-174</c> for mode 1. The list order decides ties. The filter value is
    /// compared as the s32 the mover passes, unlike <see cref="EnemyAttackScheduler.FindTargetEntity"/>,
    /// whose callers hand over the slot's unsigned words.
    /// </summary>
    public static RailTarget? FindNearest(object seeker, (int X, int Z) position,
        IEnumerable<RailTargetCandidate> active, int type, int value, int maxDist)
    {
        ArgumentNullException.ThrowIfNull(active);
        var self = new EnemyEntity { PositionX = position.X, PositionZ = position.Z };
        var other = new EnemyEntity();
        RailTarget? best = null;
        int bestValue = maxDist;                                                  // :109
        foreach (var o in active)
        {
            if (o.Target.Id <= 0 || ReferenceEquals(o.Source, seeker)) continue;  // :115-117
            if ((o.Flags24 & 1) != 0) continue;                                   // :118
            bool match;
            switch (type)                                                         // :120-141
            {
                case 1: match = o.Type16 == value; break;
                case 2: match = o.Word14 == value; break;
                case 3: match = o.Group17 == value; break;
                case 4: match = o.Team18 == value; break;
                case 5: match = ((1 << o.Team18) & value) != 0; break;
                case 7: match = (o.Word14 & 0x4000) != 0; break;
                default: return null;
            }
            if (!match) continue;
            (other.PositionX, other.PositionZ) = o.Target.Position;
            int r = EnemyAttackScheduler.CheckRangeAndCone(self, other, maxDist, unchecked((int)0xFFFF0000));
            if (r < 0 || r >= bestValue) continue;                                // :150-155
            bestValue = r;
            best = o.Target;
        }
        return best;
    }
}
