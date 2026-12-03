using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    private readonly WeaponInput _playerWeaponInput = new();

    private void AdvancePlayerCapture(MechBody walker, uint padWord, bool pollSpecial)
    {
        // The weapons path has already decoded the shared action if it ran. Like the retail
        // poll, the standalone path leaves the phase untouched while control +0x310 is locked.
        if (pollSpecial && walker.Frozen == 0)
            _playerWeaponInput.PollSpecial(padWord);

        // The region pass offers message 10 after gWeaponSlotInput updates control +0x40.
        // gTryCaptureObjective.c:140-148 requires that phase to be 0 for a player.
        if (_objectives is not { } objectives) return;

        if (!CaptureCandidate.IsSpecialActionBlocked(_playerWeaponInput.SpecialPhase))
        {
            // gTryCaptureObjective.c:169 adds the player's model instance radius to the distance limit.
            var player = new CaptureCandidate(Actor.Id, 1, _playerTeam, walker.X, walker.Y, walker.Z,
                PlayerCollisionRadius);
            objectives.Touch(player);
            // Retail's type-0x12 companion (gInitPlayerUnit.c:205 -> gSpawnCompanionEntity.c:94,97,102
            // -> gInitEntityBase.c:118) copies the player's own team (unk18) and +0xB4 owner, and
            // 8002D1A0.c:141-144 swaps in +0xB4 right after the team check (:138). The port spawns
            // no separate companion entity, so a second candidate cannot differ from Touch(player).
        }
    }

    /// <summary>
    /// The spawned type-5 units as gTryCaptureObjective (8002D1A0.c:150-152) reads them: entity id
    /// obj+0x14, team obj+0x18 and the obj+0x5C collision centre with the obj+0x68 radius. Retail's
    /// pair sweep offers every actor to a touching outpost through message 10; the strategic drone is
    /// offered by its own message-6 tick (<see cref="SkyCaptainSystem.Advance"/>).
    /// </summary>
    internal IReadOnlyList<CaptureCandidate> NonPlayerCaptureCandidates()
    {
        if (_csacSpawner is not { } spawner) return Array.Empty<CaptureCandidate>();
        List<CaptureCandidate>? candidates = null;
        foreach (var unit in spawner.SpawnedUnits)
        {
            if (unit.EntityType != 5 || unit.PairCoord is not { } centre) continue;
            (candidates ??= new()).Add(new CaptureCandidate(unit.Id, 5, unit.Team,
                centre.X, centre.Y, centre.Z, centre.Radius));
        }
        return candidates is { } list ? list : Array.Empty<CaptureCandidate>();
    }

    /// <summary>
    /// Offers <see cref="NonPlayerCaptureCandidates"/> to the outposts. Types 5 and 0x25 capture
    /// without the special press (8002D1A0.c:140-152), so this runs whether or not the player update
    /// polled this frame.
    /// </summary>
    private void AdvanceUnitCapture()
    {
        if (_objectives is not { } objectives) return;
        foreach (var candidate in NonPlayerCaptureCandidates()) objectives.Touch(candidate);
    }
}
