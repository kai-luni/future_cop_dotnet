using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>Player lock and arm slew (func_8006C34C, func_8006C3E0 and func_80057E40).</summary>
public sealed class PlayerAim
{
    private const int Range = 0x18000;
    private const int AcquireCone = 0xF9EE;
    private const int KeepCone = 0xE804;
    private LiveEntity? _excluded;
    private int _targetId;

    public LiveEntity? Target { get; private set; }
    public int Pitch { get; private set; }
    public int YawOffset { get; private set; }

    /// <summary>gAcquirePlayerLockOnTarget.c:51-68 and gFindNearestOpposingEntity.c:54-88.</summary>
    public void Acquire(MechBody body, int team, IEnumerable<(LiveEntity Entity, int Team, int Id)> candidates,
        bool automatic)
    {
        if (!automatic || Target is null) _excluded = Target;
        LiveEntity? best = null;
        int bestDistance = Range;
        int bestId = 0;
        foreach (var (candidate, candidateTeam, id) in candidates)
        {
            if (candidateTeam == team || id <= 0 || ReferenceEquals(candidate, _excluded) ||
                (candidate.Flags & (0x20005 | LiveEntity.RetiredFlag)) != 0)
                continue;
            int distance = RangeAndCone(body, candidate, AcquireCone);
            if (distance < 0 || distance >= bestDistance) continue;
            best = candidate;
            bestDistance = distance;
            bestId = id;
        }
        if (best is null) return;
        Target = best;
        _targetId = bestId;
        if (automatic) _excluded = null;
    }

    /// <summary>
    /// gDispatchQueuedPlayerCommands (800585B8, gDispatchQueuedPlayerCommands.c:83-85), case
    /// 0x5F: the queued reset command zeroes only the control block's current target pointer
    /// (+0x6C, the handle <see cref="Target"/> ports, written by gAcquirePlayerLockOnTarget.c:62).
    /// Retail leaves the exclusion pointer (+0x70) and unk68 alone, so the port clears only
    /// <see cref="Target"/> and keeps <c>_targetId</c> and <c>_excluded</c>.
    /// </summary>
    public void ClearTarget() => Target = null;

    /// <summary>gSlewEntityAim.c:120-191; the slew is per call, not scaled by elapsed ticks.</summary>
    public void Slew(int yaw, (int X, int Y, int Z) anchor, (int X, int Y, int Z)? target)
    {
        int pitch = 0, yawOffset = 0;
        if (target is { } point)
        {
            int dx = unchecked(point.X - anchor.X);
            int dy = unchecked(point.Y - anchor.Y);
            int dz = unchecked(point.Z - anchor.Z);
            int a = Math.Max(Math.Abs(dx), Math.Abs(dz));
            int b = Math.Min(Math.Abs(dx), Math.Abs(dz));
            if ((a >> 1) < b)
            {
                int sum = unchecked((a + b) * 74 + a + (b << 5));
                b = a - b;
                a = sum >> 7;
            }
            int planar = unchecked(a + (b >> 2) - (b >> 6));
            pitch = Math.Clamp(unchecked(-(LobMotion.Atan2(dy, planar) << 12)) >> 12, -400, 400);
            yawOffset = (LobMotion.Atan2(dx, dz) - yaw) & 0xFFF;
            if (yawOffset > 0x800) yawOffset -= 0x1000;
            yawOffset = Math.Clamp(yawOffset, -128, 128);
        }

        Pitch += Math.Clamp(pitch - Pitch, -24, 24);
        YawOffset += Math.Clamp(yawOffset - YawOffset, -24, 24);
    }

    /// <summary>gSlewEntityAim.c:120-126 checks identity before using the aim point.</summary>
    public void CheckIdentity(int id)
    {
        if (id != _targetId) Target = null;
    }

    /// <summary>gUpdatePlayerTargetLock.c:72-79 runs after the pose and before slot input.</summary>
    public void Validate(MechBody body)
    {
        if (Target is { } target && ((target.Flags & (0x20001 | LiveEntity.RetiredFlag)) != 0 ||
            RangeAndCone(body, target, KeepCone) < 0))
            Target = null;
    }

    /// <summary>gCheckTargetRangeAndCone (func_8004E5F0), fixed-point and strict range cap.</summary>
    private static int RangeAndCone(MechBody body, LiveEntity target, int threshold)
    {
        var (x, z) = target.GroundPosition;
        int dx = unchecked(x - body.X), dz = unchecked(z - body.Z);
        if (dx is < -Range or > Range || dz is < -Range or > Range) return -1;
        int distance = MechMath.Sqrt12(MechMath.SumSquares2(dx, dz)) << 2;
        if (distance >= Range) return -1;
        if (distance < 9) return distance;
        int dot = MechMath.Fmul(body.AxisX, dx) + MechMath.Fmul(body.AxisZ, dz);
        int score = MechMath.FmulU(Math.Abs(dot), unchecked((int)(0x80000000u / (uint)(distance >> 1))));
        if (dot <= 0) score = -score;
        return score >= threshold ? distance : -1;
    }
}
