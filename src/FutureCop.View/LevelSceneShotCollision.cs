using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    // Retail links a separate type-11 base (gInitObjectFromDef.c:280-301), whose message 11
    // forwards to the type-8 gun (gHandleType11EntityMessages.c:84-90). Our base is only a pose,
    // so test its model here and let the same message reach the gun's existing base handler
    // (gHandleLinkedPropEntity.c:150-153 -> gEntityBaseHandler.c:98-100).
    private static bool ShotHitsLinkedTurretBase(LiveEntity entity, CollisionCoord shotCoord)
    {
        if (entity is not SpawnedCsacUnit { LinkedTurret: { } linked }) return false;

        var pose = linked.BasePose;
        var baseCoord = CollisionCoord.FromModel(pose.Tx, pose.Ty, pose.Tz, linked.BaseModel, basis: pose.W);
        return EntityPairCollision.ReachesPartTest(baseCoord, shotCoord)
            && EntityPairCollision.PartHitMask(baseCoord, shotCoord) != 0;
    }

    private CollisionCoord BindShotTargetPose(LiveEntity entity, CollisionCoord coord)
    {
        switch (entity)
        {
            case CaptureObjective objective:
                return Bind(objective.ModelId, 0, IdentityRotation, objective.X, objective.Y, objective.Z);
            case ObjectiveChildPart child when child.Parent is { } parent:
                return Bind(child.ModelId, 0, IdentityRotation, parent.X, parent.Y, parent.Z);
            case ObjectiveChildPart child:
                return Bind(child.ModelId, 0, IdentityRotation, coord.X, coord.Y, coord.Z);
            case SpawnedCsacUnit unit:
                return Bind(unit.ModelId, unit.Animation?.Frame ?? 0, UnitBasisOf(unit), unit.X, unit.Y, unit.Z);
            case SkyCaptainTarget when _skyCaptain is { Drone.Body: { } body } sky:
                var rows = body.BasisRows;
                return Bind(sky.ModelId, body.F12C,
                    new[] { rows[0][0], rows[0][1], rows[0][2], rows[1][0], rows[1][1], rows[1][2], rows[2][0], rows[2][1], rows[2][2] },
                    body.Pos[0], body.Pos[1], body.Pos[2]);
            default:
                return coord;
        }

        CollisionCoord Bind(int modelId, int frame, int[] basis, int originX, int originY, int originZ) =>
            _modelsById.TryGetValue(modelId, out var model)
                ? coord with { PartPose = new ModelPartPose(model, frame, new Gte.Mat(basis, originX, originY, originZ)) }
                : coord;
    }
}
