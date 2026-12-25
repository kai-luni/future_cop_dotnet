using System.Globalization;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Weapon visual/effect passes: the two downstream passes of the kind-0xF projectile that todo 97 carried, driven from the
/// shipped static lob (id 0x22, action 0x05) through the production frame
/// (pad -&gt; LevelScene.AdvanceSoloFrame -&gt; LevelWeapons.AdvanceKind15).
/// <list type="bullet">
/// <item>the spin rotation matrix of gStepProjectileMotion.c:215-217, which orients the shot draw
/// (+0x2C, loaded by gHandleProjectileMessage.c:72-73);</item>
/// <item>the contact's gSpawnEntityPrimaryType(self) (:204), decoded from the shipped spawn desc and
/// shown to be a no-op.</item>
/// </list>
/// </summary>
public sealed class Kind15SpinAndOccupancyTests
{
    /// <summary>
    /// The scene of <see cref="Kind15ProximityTests"/>: the lane east of outpost 113, walker facing +x.
    /// </summary>
    private static LevelScene NewScene(out LevelWeapons weapons)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var walker = scene.Walker!;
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

    /// <summary>Fires id 0x22 through the pad and returns the live shot, still on its launch frame.</summary>
    private static Shot FireStaticLob(LevelScene scene, LevelWeapons weapons)
    {
        weapons.Equip(new byte[] { 0x22, 1, 0 });
        Shot? shot = null;
        for (int i = 0; i < 6 && shot is null; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
            shot = weapons.Shots.FirstOrDefault();
        }
        Assert.NotNull(shot);
        return shot;
    }

    private static void AdvanceOneFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    /// <summary>The retail basis builder's nine words for one axis, from the qemu-mipsel
    /// unit-movers run (tests/golden/unit-movers.vectors: label, three axis words, nine basis
    /// words; func_800193F8 with the reciprocal table the real func_80019828 initialized).</summary>
    private static int[] HostBasisWords(string label)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "unit-movers.vectors");
        var line = File.ReadLines(path).First(l => l.StartsWith(label + " ", StringComparison.Ordinal));
        return line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(4).Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>
    /// The contact of gStepProjectileMotion.c:196-203 sets control bit 1, so the motion block of :215-217
    /// spins the shot and rebuilds the instance matrix at +0x2C as a pure x-rotation of the angle
    /// <c>unkD1 &lt;&lt; 4</c> (gBuildRotationMatrix.c:39-52, the z == 0 / y == 0 branch). The draw reads
    /// exactly that matrix (gHandleProjectileMessage.c:72-73), so the falling shot tumbles instead of
    /// keeping the spawn basis gInitKind15Projectile.c:155 wrote.
    /// </summary>
    [ConftFact]
    public void ContactRebuildsTheShotBasisAsAnXSpin()
    {
        // A candidate 0x4E20 below the launch point: inside the combined radii of :190-195, so the
        // contact lands on the first motion frame at the launch point (Kind15ProximityTests).
        var probe = NewScene(out var probeWeapons);
        var shot0 = FireStaticLob(probe, probeWeapons);
        var spawn = (shot0.X, shot0.Y, shot0.Z);

        var scene = NewScene(out var weapons);
        scene.Entities!.Spawn(new Candidate(9401, (spawn.Item1, spawn.Item2 - 0x4E20, spawn.Item3)));
        var shot = FireStaticLob(scene, weapons);

        // Spawn state: the mover has not spun yet, so the draw still uses the flight basis.
        // The expected words are the retail builder's own output for this axis (the qemu
        // unit-movers run, tests/golden/unit-movers.vectors basis_axis_posz), not another call
        // to FlightBasis.
        Assert.Null(weapons.ShotBasis(shot));
        Assert.Equal(new[] { 0, 0, 0x10000 }, shot.Direction);
        Assert.Equal(HostBasisWords("basis_axis_posz"), scene.ShotDrawBasis(shot));

        int step = RetailClock.TicksPerFrame;
        for (int frame = 1; frame <= 6 && weapons.Shots.Contains(shot); frame++)
        {
            AdvanceOneFrame(scene);
            var (sin, cos) = MechMath.SinCos(frame * step << 4);
            var basis = weapons.ShotBasis(shot);
            Assert.NotNull(basis);
            // gBuildRotationMatrix.c:46-54: m[0] = m[8] = cos, m[6] = sin, m[2] = -sin, m[4] = 0x10000,
            // m[1] = m[3] = m[5] = m[7] = 0.
            Assert.Equal(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, basis);
            // The draw of this frame loads that very matrix, not the flight basis.
            Assert.Same(basis, scene.ShotDrawBasis(shot));
            Assert.NotEqual(ShotMotion.FlightBasis(shot.Direction), scene.ShotDrawBasis(shot));
        }
    }

    /// <summary>
    /// The contact closes with gSpawnEntityPrimaryType(self) (:204). Its spawn desc is decoded from the
    /// shipped record: the +0x20 slot index is the spawner's <c>args.unk48</c>, i.e.
    /// <c>obj + 0x0E</c> (gSpawnStaticProjectile.c:137, whose <c>obj</c> is <c>def + 0x0C</c>,
    /// gWeaponFireDispatch.c:256-259), laid at +0x20 by gInitKind15Projectile.c:122 - the half's
    /// <c>def + 0x1A</c>, 0xA2 for the first trigger half of id 0x22. The call still spawns nothing:
    /// gInitKind15Projectile.c:144 stamps <c>(flags | 0x840002) &amp; 0xFFFFDFFF</c> on +0x24, and bit
    /// 0x40000 of that word is the self-positioned guard of gGetSpawnDescColumn.c:59, so the column is
    /// never resolved and gSpawnEntityPrimaryType.c:55-58 never reaches gSpawnTypeAtOwner.
    /// </summary>
    [ConftFact]
    public void ContactOccupancySpawnIsMaskedByTheSpawnFlag()
    {
        var probe = NewScene(out var probeWeapons);
        var shot0 = FireStaticLob(probe, probeWeapons);
        var spawn = (shot0.X, shot0.Y, shot0.Z);

        var scene = NewScene(out var weapons);
        scene.Entities!.Spawn(new Candidate(9402, (spawn.Item1, spawn.Item2 - 0x4E20, spawn.Item3)));
        var shot = FireStaticLob(scene, weapons);
        AdvanceOneFrame(scene);
        Assert.NotNull(weapons.ShotBasis(shot));            // the contact of :196-204 ran

        // The decoded spawn desc of the fired half: def + 0x1A of the first trigger half.
        Assert.Equal(0, shot.Definition.Half);
        Assert.Equal(0xA2, shot.Definition.ObjWord0E);

        // gSpawnEntityPrimaryType.c:50-59 with the flag word of gInitKind15Projectile.c:144. The slot
        // descriptor is installed here so the flag, not a missing table entry, is what masks it.
        var registry = new MapObjectRegistry();
        registry.SetSlotDescriptor(0xA2, new SlotSpawnDescriptor(ColumnKind: 0x5C, SpawnColumn: 0));
        var subject = new MapOccupancySubject { Id = 1, EntityType = 0x0F, TableIndex = 0xA2, Flags = 0x840002 };
        Assert.Equal(0, registry.GetSpawnDescColumn(subject));           // func_8003B838, :59
        Assert.Equal(0, registry.ApplyPrimaryOccupancy(subject));        // func_8003BC0C, :55-58

        // The same slot answers without the self-positioned bit, so the guard above is the flag.
        var withoutFlag = new MapOccupancySubject { Id = 1, EntityType = 0x0F, TableIndex = 0xA2, Flags = 0 };
        Assert.Equal(0x5C, registry.GetSpawnDescColumn(withoutFlag));
    }

    /// <summary>
    /// A live candidate of the entity list with the words the proximity walk reads: a positive runtime
    /// id, the kind byte +0x16, the flag word +0x24 and the +0x5C centre with the +0x6E radius. The zero
    /// width and height keep the region-pass pair test of gTestEntityPairCollision.c:92/94 away, so only
    /// the proximity stage can take the shot (see <see cref="Kind15ProximityTests"/>).
    /// </summary>
    private sealed class Candidate : LiveEntity
    {
        private readonly int _recordId;
        private readonly int _x, _y, _z;

        internal Candidate(int recordId, (int X, int Y, int Z) at)
        {
            _recordId = recordId;
            (_x, _y, _z) = at;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(at.X, at.Y, at.Z, 0x400, 0, 0);
        }

        public override int RecordId => _recordId;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }
}
