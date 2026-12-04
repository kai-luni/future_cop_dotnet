using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// One live beam of a type 0x0A/0x0B/0x0C weapon (func_8006B23C), kept in world position units.
/// </summary>
/// <remarks>
/// <para>
/// func_8006B23C does not spawn a projectile: it computes a second end point and hands both ends to
/// the per-type builders of gBeamPartUpdate.c:389-422 (ribbon for 0x0B, tracer for 0x0C, arm sprite
/// for 0x0E, nothing for 0x0A). <see cref="LevelWeapons.BeamPrimitives"/> carries the resulting
/// geometry; this type carries the segment itself:
/// </para>
/// <para>
/// With no target object (c == 0) the far end is
/// <c>v38 = v58 + ((owner-&gt;axis &gt;&gt; 4) * s3-&gt;unk16 &gt;&gt; 8)</c> (func_8006B23C:340-342) -
/// the muzzle pushed out along the owner's unnormalised facing axis. The original then clips that segment with
/// <c>gTraceMapRay</c> (func_8006B23C:346) and uses the hit point when it hits; the port clips against
/// the level height field's floor along the same line, which is the same limit for an exactly
/// horizontal beam over ground.
/// </para>
/// </remarks>
public sealed class Beam
{
    /// <summary>How long one pull of the trigger keeps the beam on screen, in frames.</summary>
    public const int LifeFrames = 4;

    public Beam(ShotDefinition definition, int x, int y, int z, int[] direction, int length,
        int armSide = 0)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(direction);
        Definition = definition;
        X = x;
        Y = y;
        Z = z;
        Direction = direction;
        Length = length;
        ArmSide = armSide;
        End = (
            unchecked(x + Offset(direction[0], length)),
            unchecked(y + Offset(direction[1], length)),
            unchecked(z + Offset(direction[2], length)));
        _rawEnd = End;
    }

    /// <summary>
    /// A beam with a locked target object (func_8006B23C:270-337, <c>c = b-&gt;unk6C</c> non-zero): the
    /// far end is the aim point the caller derived from <c>c-&gt;vec</c> rather than the owner axis.
    /// </summary>
    /// <param name="definition">The firing half of the weapon record.</param>
    /// <param name="x">Muzzle x (<c>v58</c>).</param>
    /// <param name="y">Muzzle y.</param>
    /// <param name="z">Muzzle z.</param>
    /// <param name="end">The unclipped far end <c>v38</c>.</param>
    /// <param name="armSide">The s7 muzzle side.</param>
    /// <param name="lockedTarget">The locked target <c>c</c> the callback of :366-385 is sent to.</param>
    /// <param name="scattered">True when the far end came from the random offset of :295-336, which
    /// sets <c>fp = 1</c> (:296); false for the 0x0C branch of :284-288 and the s1 part-vertex branch
    /// of :273-276, which leave fp clear (:270).</param>
    /// <param name="origin">The target's <c>c + 0x50</c> position record, the centre of the locked
    /// radial spread of :358; null when the caller has no such record.</param>
    public Beam(ShotDefinition definition, int x, int y, int z, (int X, int Y, int Z) end, int armSide,
        LiveEntity lockedTarget, bool scattered, (int X, int Y, int Z)? origin = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(lockedTarget);
        Definition = definition;
        X = x;
        Y = y;
        Z = z;
        Direction = new[] { 0, 0, 0 };
        // Any non-zero length keeps the per-frame map trace of ClipToGround running.
        Length = 1;
        ArmSide = armSide;
        End = end;
        _rawEnd = end;
        LockedTarget = lockedTarget;
        LockScatter = scattered;
        LockedOrigin = origin;
    }

    /// <summary>
    /// The locked target <c>c</c> (player control + 0x6C, written by gAcquirePlayerLockOnTarget.c:62)
    /// this beam was aimed at, or null for a beam fired without a lock (the c == 0 branch of :338-342).
    /// </summary>
    public LiveEntity? LockedTarget { get; }

    /// <summary>
    /// The <c>c + 0x50</c> position record of the locked target (gBeamPartUpdate.c:358), where the
    /// locked second-half radial spread is centred, or null when the caller wired no such record.
    /// </summary>
    public (int X, int Y, int Z)? LockedOrigin { get; }

    /// <summary>The fp = 1 of func_8006B23C:296 for a locked beam that took the random-offset branch.</summary>
    public bool LockScatter { get; }

    // func_8006B23C:340-342: the MIPS multiply keeps the low signed 32 bits before shifting.
    private static int Offset(int axis, int length) => unchecked(((axis >> 4) * length) >> 8);

    // The unclipped far end of func_8006B23C:340-342 (:272-336 for a locked beam). The original
    // recomputes v38 on every frame before it traces (:after_movement), so the trace always sees the
    // full segment; the port re-derives the same segment here instead of remembering a shortened End.
    private (int X, int Y, int Z) _rawEnd;

    /// <summary>
    /// Re-derives the far end of a locked beam for this frame's gBeamPartUpdate call: retail
    /// recomputes the aim point and its random scatter (:270-343) on every call, so a moving lock
    /// moves the beam. The caller traces the new segment right after this.
    /// </summary>
    internal void Reaim((int X, int Y, int Z) end) => _rawEnd = end;

    /// <summary>The firing half of the weapon record.</summary>
    public ShotDefinition Definition { get; }

    /// <summary>Muzzle, world position units (func_8006B23C:262-267 <c>v58</c>).</summary>
    public int X { get; }
    public int Y { get; }
    public int Z { get; }

    /// <summary>Owner's facing axis, in 16.16 per axis (not renormalized).</summary>
    public int[] Direction { get; }

    /// <summary>Signed range word from the definition (<c>s3-&gt;unk16</c>), in 1/16 position units.</summary>
    public int Length { get; }

    /// <summary>Far end of the beam, world position units (<c>v38</c>).</summary>
    public (int X, int Y, int Z) End { get; private set; }

    /// <summary>
    /// True when the last <see cref="ClipToGround"/> call found the far end below the level surface and
    /// pulled it back onto it. This is the port's <c>s5 &amp; 0xFF</c> of func_8006B23C:346-350, the map-hit
    /// word the radial spread of :356 tests. Retail recomputes the segment and re-traces it on every
    /// frame of the beam's life, so <see cref="LevelWeapons.AdvanceBeams"/> calls the clip again each
    /// frame; this flag always describes that call's trace.
    /// </summary>
    public bool ClippedToGround { get; private set; }

    /// <summary>
    /// Which arm record the beam left from (the s7 muzzle side, state + 0x178 + side * 0x4C of
    /// func_8006B23C:258-264): the muzzle effect's <c>local.unk44 = instance</c> anchor and the
    /// 0x0E near-player effect's arm instance both point here.
    /// </summary>
    public int ArmSide { get; }

    /// <summary>
    /// Set by <see cref="LevelWeapons.DeliverBeamHits"/> when this frame's segment reached an
    /// entity: the port's stand-in for retail's locked target handle <c>c</c> (b-&gt;unk6C), which
    /// gates the impact effect (<c>fp</c>) and feeds gSpawnChainBeamArcs as the arc source. For a
    /// beam with a <see cref="LockedTarget"/> it is the retail fp of :294 (<see cref="LockScatter"/>).
    /// </summary>
    public bool HitEntityThisFrame { get; internal set; }

    /// <summary>The first entity this frame's segment reached, or null (the retail <c>c</c>).</summary>
    public LiveEntity? LastHitEntity { get; internal set; }

    /// <summary>
    /// Seed of the func_80070E48 strip tessellation (the primary-Prng draws of
    /// gBuildRibbonBeamStrip), drawn once when the beam is fired so the wobble stays
    /// stable for the beam's life like the retail strip built once per shot.
    /// </summary>
    public int WobbleSeed { get; set; } = 0x457;

    /// <summary>Frames this beam has been on screen.</summary>
    public int Age { get; private set; }

    /// <summary>True once <see cref="LifeFrames"/> frames have passed.</summary>
    public bool Expired => Age >= LifeFrames;

    /// <summary>Short label for the log line.</summary>
    public string Name => $"beam {Definition.SectionId:X2} action {Definition.Action:X2}";

    /// <summary>Advances the beam clock by one frame.</summary>
    public void Advance() => Age++;

    /// <summary>
    /// func_8006B23C:346-349: the far end is pulled back to the level surface when the beam hits it.
    /// The port samples the floor along the segment and keeps the first point strictly below it;
    /// <see cref="ClippedToGround"/> records that the clip fired, which is the trace result the
    /// radial spread of :356 needs. A segment that only grazes the surface or starts on it is not a
    /// hit: gTraceMapRay (func_800684AC) reports a crossing, and a beam fired at floor height from a
    /// mech standing on that floor must not count as a map hit on its first sample.
    /// </summary>
    /// <param name="map">The mission map.</param>
    public void ClipToGround(LevelMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (Length == 0) return;
        // Walk the actual start-to-end segment in sixteen steps; the first floor contact is kept.
        const int Steps = 16;
        var far = _rawEnd;
        End = far;
        ClippedToGround = false;
        for (int i = 1; i <= Steps; i++)
        {
            int x = X + (int)(((long)far.X - X) * i / Steps);
            int y = Y + (int)(((long)far.Y - Y) * i / Steps);
            int z = Z + (int)(((long)far.Z - Z) * i / Steps);
            int ground = LevelGround.Height(map, x, y + 0x1000, z, out _);
            if (y < ground)
            {
                End = (x, ground, z);
                ClippedToGround = true;
                return;
            }
        }
    }
}
