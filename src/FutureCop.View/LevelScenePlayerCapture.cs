using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    private readonly WeaponInput _playerWeaponInput = new();

    /// <summary>
    /// The second player's control-block decoder, the P2 counterpart of <see cref="_playerWeaponInput"/>.
    /// Retail gives every player entity its own control block (entity +0xAC): gWeaponSlotInput
    /// (80055E10.c:55-80) decodes that player's own translated word (control +0x30, seeded from
    /// D_8009F7C0[port] by gTranslatePadButtons / func_800576A8) into the special/fire/weapon phases,
    /// and the pad gate reads the contacted player's own special phase (control +0x40) -
    /// gTestMapZoneTrigger.c:102 (`other->ptrAC->unk40`) and gTestEntityFieldMatch.c:110-125 (the
    /// per-entry `(*p)->unkAC->unk40` sweep). Only the special phase is decoded here because the pad
    /// gate is its only reader for P2; P2 has no ported weapon slots.
    /// </summary>
    private readonly WeaponInput _secondPlayerWeaponInput = new();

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
            // 8002D1A0.c:141-144 swaps in +0xB4 right after the team check (:138). The port's companion
            // entity (PlayerCompanionEntity) is offered for contacts only, not as a capture candidate.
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
