using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 97, family 0x0D: the dome field of the shipped id 0x05 (CONFT kind 13, action 0x0D) for the
/// part that dispatch tests never reached - the per-frame gUpdateDomeFieldEffect (func_8005D8F4) of
/// gUpdateWorldEffects (func_8005E0AC), i.e. the spring of :202-206, the owner-centred volume of
/// :209-237 and the contact walk of :302-368 that sends message 0xE with the block's damage word.
/// Everything runs the production frame (pad -> LevelScene.AdvanceSoloFrame -> LevelWeapons); the
/// candidates are the fixture.
/// </summary>
public sealed class DomeFieldContactTests
{
    private static LevelScene NewScene(out LevelWeapons weapons, out MechBody walker)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        weapons.LockedTarget = () => null;
        return scene;
    }

    /// <summary>
    /// The shipped dome carries target radius 0x333 (def + 0x0E), contact limit 0x51E (def + 0x10,
    /// raised to 0x333 * 8 / 5 = 0x51E by gWeaponEffectUpdate.c:91) and base damage 0x14 (def +
    /// 0x0C). A candidate at 0x5000 from the centre is outside the narrow phase until the spring has
    /// expanded the field, so the first message 0xE arrives several frames after the activation.
    /// </summary>
    [ConftFact]
    public void DomeFieldContactExpandsWithTheSpringAndDeliversTheBaseDamage()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        var target = new DomeCandidate(9401, walker.X + 0x5000, walker.Y, walker.Z);
        scene.Entities!.Spawn(target);

        // The dome is off: nothing touches the candidate.
        for (int i = 0; i < 4; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(target.Hits);

        // Square fires slot 0 and arms the block (gWeaponEffectUpdate.c:59-92).
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.Equal(0x333, block.TargetRadius);
        Assert.Equal(0x51E, block.ContactLimit);
        Assert.Equal(0x14, block.Damage);
        // The narrow phase of :332-340 needs a radius: the launch-frame field is still empty.
        Assert.Empty(target.Hits);

        int firstHit = -1;
        for (int f = 0; f < 40 && firstHit < 0; f++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (target.Hits.Count > 0) firstHit = f;
        }
        // A constant radius of the target word would reach the candidate on the first armed frame
        // (its narrow-phase threshold is 0x33C already); only the spring delays the contact until
        // the radius has grown (:202-206, :332-340). The third armed frame is the exact one the
        // shipped spring and the shipped 0x51E contact limit produce.
        Assert.Equal(3, firstHit);
        Assert.True(block.Radius > 0 && block.Radius < block.TargetRadius,
            "the spring radius " + block.Radius + " of " + block.TargetRadius + " did not expand");

        // Every hit carries the block's base damage word and the player's source word.
        var hit = target.Hits[0];
        Assert.Equal(0x14, hit.Damage);
        Assert.Equal(weapons.BeamSourceWord & 0xFFFFu, hit.SourceWord);

        // The contact repeats every frame the candidate stays inside, like the walk of :302-368.
        int before = target.Hits.Count;
        for (int f = 0; f < 4; f++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(before + 4, target.Hits.Count);
    }

    /// <summary>
    /// :327-331 - the owner-facing test. +0x18 bit 4 of the dome mesh is set while the slot counter is
    /// spent (gWeaponEffectUpdate.c:82-88), so a candidate behind the owner is skipped:
    /// <c>gVectorDot(delta, &amp;self->unk30) &lt; 0</c> for an offset against the owner's
    /// +0x44/+0x48/+0x4C axis. Both candidates of this frame sit at the same distance, so only the
    /// direction can tell them apart.
    /// </summary>
    [ConftFact]
    public void DomeFieldContactSkipsTheCandidatesBehindTheOwner()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        // walker.AxisX = 0x10000: the frame faces +x, so -x is behind the owner. At 0x1000 the
        // distance count of :332-339 is 16, inside the 256 the combined radius keeps even while the
        // field is contracted around its own owner.
        var behind = new DomeCandidate(9405, walker.X - 0x1000, walker.Y, walker.Z);
        var front = new DomeCandidate(9406, walker.X + 0x1000, walker.Y, walker.Z);
        scene.Entities!.Spawn(behind);
        scene.Entities!.Spawn(front);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);
        for (int f = 0; f < 40; f++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        Assert.Empty(behind.Hits);                                        // :327-331
        Assert.NotEmpty(front.Hits);                                      // and the same field hits in front
    }

    /// <summary>
    /// The rejections of the contact walk: the broad phase of :314-326 (<c>+0x4E * 16</c>), the team
    /// byte of :308 and the flag word of :311. None of these candidates is ever contacted.
    /// </summary>
    [ConftFact]
    public void DomeFieldContactSkipsRejectedCandidates()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        var limit = weapons.Registry[0x05].HalfA;   // the shipped half, read through the dispatch
        Assert.Equal(0x0D, limit.Action);

        var beyond = new DomeCandidate(9402, walker.X, walker.Y, walker.Z + 0x6000);
        var ignored = new DomeCandidate(9403, walker.X, walker.Y, walker.Z) { Flags = 4 };
        var friendly = new CaptureObjective(9404, walker.X, walker.Y, walker.Z, 0x7E, 0x7D, 0, 0, 0, 0, 0,
            team: weapons.OwnerTeam, flags: 1, health: 500)
        {
            Coord = new CollisionCoord(walker.X, walker.Y, walker.Z, 0x400, 0, 0),
        };
        friendly.Flags &= ~1u;   // the "not targetable" bit of gInitActorFromSpawn.c:236-241
        foreach (var candidate in new LiveEntity[] { beyond, ignored, friendly })
            scene.Entities!.Spawn(candidate);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);
        Assert.True(0x6000 >= weapons.DomePool.Find(weapons.Slots)!.ContactLimit * 16);
        for (int f = 0; f < 40; f++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        Assert.Empty(beyond.Hits);                                        // :314-326
        Assert.Empty(ignored.Hits);                                       // :311
        Assert.Equal(500, friendly.Health);                               // :308
    }

    /// <summary>
    /// A candidate of the entity list with the words the contact walk reads: a positive runtime id,
    /// the kind byte +0x16 (5, i.e. outside the 2/7/0xF random-damage branch of :352-365) and the
    /// +0x5C centre with its +0x6E radius.
    /// </summary>
    private sealed class DomeCandidate : LiveEntity
    {
        private readonly int _recordId;
        private readonly int _x, _y, _z;

        internal List<DirectHit> Hits { get; } = new();

        internal DomeCandidate(int recordId, int x, int y, int z)
        {
            _recordId = recordId;
            _x = x;
            _y = y;
            _z = z;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(x, y, z, 0x400, 0, 0);
        }

        public override int RecordId => _recordId;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 14 && data is DirectHit hit) Hits.Add(hit);
            return BaseHandler(message, this, world, data);
        }
    }
}
