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
    /// :238-244 - the twelve lobe arcs. gSpawnLobeArc (func_8005D060) turns a lobe's direction into a
    /// world tip through the dome matrix of :209-237 and the radius the spring of :202-206 left
    /// behind, wanders its two angles by one primary draw each and emits the ribbon between the old
    /// and the new tip: 8 segments, colour 0x30/0x30/0x40, divisor 0x200, strip width 0x3000 and node
    /// half width 16 (gSpawnLobeArc.c:92). Every lobe starts at gResetMotionState's direction
    /// (0, 0, 0x10000), so the first twelve arcs share one tip on the field sphere.
    /// </summary>
    [ConftFact]
    public void DomeLobeArcsEmitTwelveRibbonsFromTheOwnerTip()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });

        // The dome is off: no field, so no lobe and no arc (:385-388 returns before :238-244).
        for (int i = 0; i < 4; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(weapons.BeamPrimitives);

        // Square arms the block after this frame's field update (gWeaponEffectUpdate.c:70-92).
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.True(block.Active);
        Assert.Empty(weapons.BeamPrimitives);

        // The next field update steps all twelve lobes: their schedule words are still zero. The pose
        // of the copy is the one the frame starts with, because :181 runs before the player update.
        int centreX = walker.X, centreY = walker.Y + 0x1000, centreZ = walker.Z;   // :222
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var arcs = weapons.BeamPrimitives.OfType<RibbonBeam>().ToArray();
        Assert.Equal(12, arcs.Length);
        Assert.True(block.Radius > 0);
        // ((dir >> 4) * radius) >> 8 with the initial dir 0x10000, i.e. 16 * radius (:63-65), and the
        // dome matrix carries the engine's +z onto the third row of the owner basis (:66-70): the
        // packing shifts the word right by four, func_80010820 loads (s16)(m >> 4), mvmva shifts the
        // product back by twelve and the store shifts the result left by four.
        int packed = (0x10000 >> 4) * block.Radius >> 8 >> 4;
        int Tip(int axisWord) => ((packed * (short)(axisWord >> 4)) >> 12) << 4;
        var tip = (centreX + Tip(walker.Basis[6]), centreY + Tip(walker.Basis[7]),
            centreZ + Tip(walker.Basis[8]));
        int reach = block.Radius * 16;
        foreach (var arc in arcs)
        {
            Assert.Equal(8, arc.Params.Segments);
            Assert.Equal(1, arc.Params.Strips);
            Assert.Equal(0x30, arc.Params.R);
            Assert.Equal(0x30, arc.Params.G);
            Assert.Equal(0x40, arc.Params.B);
            Assert.Equal(0x200, arc.Params.Divisor);
            Assert.Equal(0x3000, arc.Params.Arg9);
            Assert.Equal(0, arc.Params.Arg10);
            Assert.Equal(0x10, arc.Params.StartWidth);
            Assert.Equal(0x10, arc.Params.EndWidth);
            Assert.Equal(9, arc.Rings.Count);                            // 8 segments + 1
            // The first tip of every lobe: the fresh lobe direction crossed with the dome matrix.
            Assert.Equal(tip, arc.Start);
            int dx = arc.End.X - centreX, dy = arc.End.Y - centreY, dz = arc.End.Z - centreZ;
            int length = (int)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            Assert.InRange(length, reach - 32, reach + 32);              // the tip stays on the sphere
        }
        // One draw per lobe wandered the two angles on its own (:66-67), so the ends spread out.
        Assert.Equal(12, arcs.Select(a => a.End).Distinct().Count());

        // The ribbons are nodes of the beam list D_8009F38C (gCreateRibbonBeam.c:139-141) and
        // gDrawBeamNodeList draws that list per view (func_80073700).
        int best = 0;
        for (int yaw = 0; yaw < 360; yaw += 15)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            best = Math.Max(best, scene.BeamQuadPrimitives);
        }
        Assert.True(best >= 8, $"only {best} of the twelve lobe arcs reached the draw queue");
    }

    /// <summary>
    /// The schedule of gSpawnLobeArc.c:55-58 and the life of the node it creates. A lobe steps only
    /// once <c>D_8009FAA4</c> has passed its own word, which then becomes
    /// <c>D_8009FAA4 + (rand &amp; 0x7F) + 0x3F</c>: 63..190 ticks, i.e. 13..38 of the port's
    /// five-tick frames. The node is drawn on its creation frame and on the two passes that follow
    /// (gTickBeamNodeList.c:59-77: one pass sets the 0x800 bit, the next steps and retires it, the
    /// third unlinks it).
    /// </summary>
    [ConftFact]
    public void DomeLobeArcsKeepTheirScheduleAndTheirThreeFrameLife()
    {
        var scene = NewScene(out var weapons, out _);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);

        var spans = new Dictionary<RibbonBeam, (int First, int Last)>(ReferenceEqualityComparer.Instance);
        for (int frame = 0; frame < 43; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            foreach (var arc in weapons.BeamPrimitives.OfType<RibbonBeam>())
                spans[arc] = spans.TryGetValue(arc, out var span) ? (span.First, frame) : (frame, frame);
            if (frame < 12)
                Assert.Equal(12, spans.Count);       // the 63-tick floor keeps every lobe quiet
        }

        // Twelve lobes stepped at frame 0 and every one of them again inside the 190-tick ceiling.
        Assert.Equal(12, spans.Values.Count(s => s.First == 0));
        Assert.True(spans.Count >= 24, $"only {spans.Count} lobe ribbons were created");
        foreach (var span in spans.Values)
        {
            Assert.InRange(span.Last - span.First, 0, 2);    // never more than three draws
            if (span.First <= 40) Assert.Equal(2, span.Last - span.First);
        }
    }

    /// <summary>
    /// :370-376 - the armed-lobe sprite of gTakeArmedLobePoint (func_8005CED4) and its
    /// gCreateRibbonBeam. The branch is gated on bit 4 of the block's flags, and
    /// gWeaponEffectUpdate.c:82-88 only sets that bit while the dome slot's <c>+0x8A</c> reserve word
    /// is positive - the word gResetPlayerWeaponLoadout.c fills from the record's second ammunition
    /// half. Every kind-13 record of the five retail Precinct Assault missions carries an empty one,
    /// so the gate of the shipped dome never opens: the port records the condition instead of drawing
    /// a path retail never reaches. A record with a firing second half would wake the sprite, the
    /// 1000-damage branch of :353-355 and the mesh's cleared +0x18 bit 2 in one step.
    /// </summary>
    [RetailFact]
    public void NoShippedKind13RecordOpensTheArmedLobeSpriteGate()
    {
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(
            LevelSceneRetirementTests.FindMission()!))!;
        var missions = Directory.GetFiles(Path.Combine(disc, "PA"), "*.MIS");
        Assert.NotEmpty(missions);
        int records = 0;
        foreach (string path in missions)
        {
            var file = new MisFile(path);
            foreach (var record in WeaponCatalog.LoadRegistry(file).Values)
            {
                if (record.Kind != 13) continue;
                Assert.Equal(0, record.AmmoB);       // the reserve half of the shipped dome
                records++;
            }
        }
        Assert.True(records > 0, "no shipped kind-13 record was found");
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
