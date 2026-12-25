using FutureCop.Assets;

namespace FutureCop.Game.Mech;

/// <summary>Static-terrain player initialization and compound reset from mission records.</summary>
public static class MechSpawn
{
    /// <param name="companion">
    /// The companion instance model (LSRa slot 2). func_80051AF8:138 starts clip (form == 1) on its
    /// track at +0xA0, which func_80055988:194-227 then drives through the transform; null leaves
    /// <see cref="MechBody.CompanionTrack"/> without a clip table (not driven).
    /// </param>
    public static MechBody CreateWalker(PlayerActor actor, Model model, LevelMap map, Model? companion = null)
    {
        if (actor.Spawn is not { } spawn)
            throw new InvalidDataException($"Actor {actor.Id} has no spawn record");

        // func_800579D4:216-220 selects a static surface and adds 0x200.
        int rank = spawn.GroundSelector switch { 0 => -1, 1 => -2, _ => spawn.GroundSelector - 2 };
        int ground = LevelGround.PlacementHeight(map, spawn.X, spawn.Z, rank)
            ?? throw new InvalidDataException($"Actor {actor.Id} has no spawn surface at rank {rank}");
        var body = new MechBody
        {
            X = spawn.X, Y = ground + 0x200, Z = spawn.Z,
            Health = (short)Math.Min(spawn.Health, (ushort)short.MaxValue),
        };
        bool hover = spawn.Heading < 0;
        int mainClip = hover ? 0xD : 0;
        int companionClip = hover ? 1 : 0;
        body.Track.Clips = model.AnimationClips;
        if (model.AnimationClips.Count <= mainClip)
            throw new InvalidDataException($"Model {model.Id} has no {(hover ? "hover" : "WALK")} animation clip {mainClip}");
        if (companion is { AnimationClips.Count: > 0 })
        {
            if (companion.AnimationClips.Count <= companionClip)
                throw new InvalidDataException($"Model {companion.Id} has no {(hover ? "hover" : "WALK")} animation clip {companionClip}");
            body.CompanionTrack.Clips = companion.AnimationClips;
        }
        // func_80055988 / func_800518A8 read the 3DBB record of the frame the body instance shows.
        body.FrameBounds = model.FrameBounds;
        // gInitPlayerUnit.c:172 -> gInitEntityBase.c:143 binds the body instance with
        // func_80013BD8, which copies gIdentityMatrix (D_8009AA38: 0x10000 diagonal) into the
        // instance matrix at entity + 0x2C (gBindModelInstanceWithMatrix.c:55-64). Nothing rebuilds
        // that rotation before gResetCompoundEntityAnimation (gInitPlayerUnit.c:250), so
        // func_800518A8:129-130 transforms the spawn footprint through the identity rotation and the
        // spawn position (+0x50, the matrix translation at +0x24) whatever the heading is.
        Array.Clear(body.Basis);
        body.Basis[0] = body.Basis[4] = body.Basis[8] = 0x10000;
        ResetCompoundState(body, spawn.Heading, model.Id);
        // The facing axis follows the stored heading at spawn (the CreateWalker behaviour from before the negative-heading start); the
        // respawn reset (gRespawnPlayerEntity.c:146-157) writes only the heading.
        (body.AxisX, body.AxisZ) = MechMath.SinCos(body.Angle);
        return body;
    }

    /// <summary>
    /// Applies the retail heading/form sign rule (<c>gResetActorAndPlaceView.c:209-219</c> /
    /// <c>gRespawnPlayerEntity.c:146-157</c>) and compound animation/bounds reset
    /// (<c>gResetCompoundEntityAnimation.c:107-156</c>, <c>gUpdateMorphBounds.c:83-159</c>).
    /// </summary>
    public static void ResetCompoundState(MechBody body, short signedHeading, int? modelId = null)
    {
        // Negative spawn heading negates the stored angle and starts in hover form (+0xAD/+0x2FD = 1,
        // clip 0xD / companion clip 1, progress 0x10000, body lift 0x1000).
        bool hover = signedHeading < 0;
        int rawHeading = hover ? -signedHeading : signedHeading;
        body.Angle = (ushort)(rawHeading & 0xFFF);
        body.Clip = 0;                                       // unkBA = 0
        body.Wall = 0;                                       // unkB8 = 0
        body.Bits = 1;                                       // unkB9 = 1
        body.State = 0;                                      // unkBB = 0
        body.Timer = 0;                                      // unkC2 = 0
        body.Idle = 0;                                       // unkC3 = 0
        body.Lift = 0;                                       // unkF0 = 0
        body.LiftHeight = (short)(hover ? 0x1000 : 0);       // unkF2
        body.VelocityX = body.VelocityY = body.VelocityZ = 0;
        body.Speed = 0;
        body.Platform = null;                                // unkC4 = 0
        body.Form = (sbyte)(hover ? 1 : 0);                  // unkAD
        body.Request = (byte)(hover ? 1 : 0);                // unk2FD
        body.Lock = 0;                                       // unkC0 = 0
        body.Progress = hover ? PlayerForm.FullProgress : 0; // unkBC
        body.Bank = 0;                                       // unkC2 = 0
        body.Throttle = 0;                                   // unkDC = 0
        body.ShiftX = body.ShiftY = body.ShiftZ = 0;         // unkE0..E8 = 0
        body.Grab = 0;                                       // unkDE = 0
        body.Hazard = 0;                                     // unk146 = 0
        body.Slow = 0;                                       // unk147 = 0
        body.ImpulseX = body.ImpulseY = body.ImpulseZ = 0;   // unk150..158 = 0
        body.MotionX = body.MotionY = body.MotionZ = 0;      // unk15C..164 = 0
        body.NormalX = 0; body.NormalY = 0x10000; body.NormalZ = 0; // unk168..170

        int mainClip = hover ? 0xD : 0;
        int companionClip = hover ? 1 : 0;
        if (body.Track.Clips is { } mainClips && mainClip < mainClips.Count)
            MechAnimation.Play(body.Track, mainClip, 1, 0);
        if (body.CompanionTrack.Clips is { } compClips && companionClip < compClips.Count)
            MechAnimation.Play(body.CompanionTrack, companionClip, 1, 0);
        body.InstanceFrame = body.Track.Frame;

        // func_80051AF8:142 runs func_800518A8 at state + 0xBC (0 for WALK, 0x10000 for hover),
        // which writes the footprint, bounds and contact radius words and transforms the corners
        // into the wall-test history at +0x10C (func_800518A8:129-130, read back as the previous
        // corners by gTestFootprintEdges). The reset does not rebuild the rotation at entity + 0x2C
        // (no func_80051C50 call): the transform uses the matrix already there - identity after the
        // spawn bind, the last locomotion basis on a respawn - and the current position.
        if (body.FrameBounds is { } bounds)
        {
            if ((uint)body.InstanceFrame >= (uint)bounds.Count)
            {
                string idLabel = modelId.HasValue ? $"Model {modelId.Value}" : "Model";
                throw new InvalidDataException($"{idLabel} has no 3DBB record for {(hover ? "hover" : "WALK")} rest frame {body.InstanceFrame}");
            }
            MechPlayer.MorphBounds(body, body.Progress);
        }
    }
}
