using FutureCop.Assets;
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
        var player = scene.PlayerUnit!;
        var companion = player.ChildDC!;
        var sources = new List<LiveEntity>();                             // of the current frame's hits
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (receiver == friendly) sources.Add(partner);
        };
        var playerHits = new List<int>();
        var companionHits = new List<int>();
        void Frame(uint pad)
        {
            sources.Clear();
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, pad, AnalogPad.Digital);
            playerHits.Add(sources.Count(s => s == player));
            companionHits.Add(sources.Count(s => s == companion));
            Assert.DoesNotContain(sources, s => s != player && s != companion);
        }

        Frame(WeaponInput.PrimaryMask);
        Assert.True(weapons.DomeActive);
        Assert.True(0x6000 >= weapons.DomePool.Find(weapons.Slots)!.ContactLimit * 16);
        for (int f = 0; f < 40; f++)
            Frame(0);

        Assert.Empty(beyond.Hits);                                        // :314-326
        Assert.Empty(ignored.Hits);                                       // :311
        // :308. The dome takes nothing; the player's hull, which stands in the objective, costs it his
        // +0x1A on each contact frame, whatever the team (gTestEntityPairCollision.c:98-100,
        // gApplyEntityBaseDamage.c:87-103). His companion (gInitPlayerUnit.c:205) stands higher and comes
        // down with him. The retail pair test over these poses has no companion pair record in frames
        // 1-3, a narrow-phase miss in frames 4-6 and a hit in frames 7-41. This trace sees delivered
        // callbacks only, so the first six frames all read 0 here.
        Assert.Equal((1, 1), ((int)player.Word1A, (int)companion.Word1A));
        Assert.Equal(Enumerable.Repeat(1, 41), playerHits);
        Assert.Equal(Enumerable.Repeat(0, 6).Concat(Enumerable.Repeat(1, 35)), companionHits);
        Assert.Equal((41, 35), (playerHits.Sum(), companionHits.Sum()));
        Assert.Equal(424, friendly.Health);                               // 500 - 41 - 35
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

    [ConftFact]
    public void ShippedDomeLobeArcDrainsOnListPassesAndUnlinksAfterItsBlackFrame()
    {
        var scene = NewScene(out var weapons, out _);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var arcs = weapons.BeamPrimitives.OfType<RibbonBeam>()
            .Where(a => a.Params == BeamGeometry.LobeArcParams).ToArray();
        Assert.Equal(12, arcs.Length);
        var arc = arcs[0];
        // gSpawnLobeArc.c:108 -> gCreateRibbonBeam.c:142-152 ->
        // gStepBeamNode.c:118-120: (0x180 * 5) >> 8 = 7 and (0x200 * 5) >> 8 = 10.
        // Creation is activated by the same frame's list pass (gRunEntityWorldTick.c:75,103).
        var colours = new (byte R, byte G, byte B)[]
        {
            (48, 48, 64), (41, 41, 54), (34, 34, 44), (27, 27, 34),
            (20, 20, 24), (13, 13, 14), (6, 6, 4), (0, 0, 0),
        };
        for (int frame = 0; frame < colours.Length; frame++)
        {
            if (frame != 0)
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Contains(weapons.BeamPrimitives, p => ReferenceEquals(p, arc));
            Assert.Equal(colours[frame], arc.EntryColour);
            Assert.Equal(colours[frame], (arc.DrawParams.R, arc.DrawParams.G, arc.DrawParams.B));
            Assert.Equal(frame == 7, arc.Retiring);
        }
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(weapons.BeamPrimitives, p => ReferenceEquals(p, arc));
    }

    /// <summary>
    /// gRunSoloSessionFrame.c:183 -&gt; gRunEntityWorldTick.c:103 -&gt; gRunSceneListPasses.c:43 -&gt;
    /// gTickBeamNodeList.c:58-73 -&gt; gStepBeamNode.c:118-142: dome lobe arcs activate on their
    /// creation world tick (0x800, unstepped 0x303040), step once per world tick by gFrameDelta
    /// regardless of locomotion substeps ((5,0) -&gt; 0x292936, (10,1) -&gt; 0x21212C, (5,2) -&gt;
    /// 0x292936), draw their black retiring frame (0x000000), and unlink on the following zero-
    /// substep world tick before drawing.
    /// </summary>
    [ConftTheory]
    [InlineData(5, 0, 0x292936u)]
    [InlineData(10, 1, 0x21212Cu)]
    [InlineData(5, 2, 0x292936u)]
    public void DomeLobeArcListPassUsesFrameDeltaAndUnlinksOnZeroSubstepFrames(
        int frameDelta, int steps, uint expectedSteppedColourWord)
    {
        var scene = NewScene(out var weapons, out _);
        var sink = new FlatColourSink();
        scene.Sink = sink;
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        scene.AdvanceSoloFrame(5, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.True(weapons.DomeActive);

        // Creation pass on a zero-substep frame: UpdateDomeAmmo(5) creates the 12 arcs and
        // gTickBeamNodeList(5) sets 0x800 without draining (0x303040).
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        var arcs = weapons.BeamPrimitives.OfType<RibbonBeam>()
            .Where(a => a.Params == BeamGeometry.LobeArcParams).ToArray();
        Assert.Equal(12, arcs.Length);
        var arc = arcs[0];
        Assert.Equal(0x303040u, PackRgb(arc.DrawParams.R, arc.DrawParams.G, arc.DrawParams.B));
        RenderAllYaws(scene, sink);
        Assert.Contains(0x303040u, sink.FlatColours);

        // Next world tick with (frameDelta, steps): runs gStepBeamNode once with dt = frameDelta.
        scene.AdvanceSoloFrame(frameDelta, steps, 0, AnalogPad.Digital);
        Assert.Contains(weapons.BeamPrimitives, p => ReferenceEquals(p, arc));
        Assert.Equal(expectedSteppedColourWord, PackRgb(arc.DrawParams.R, arc.DrawParams.G, arc.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(expectedSteppedColourWord, sink.FlatColours);

        // Drain the arc to its black retiring frame (0x000000) using zero-substep ticks and verify
        // it still draws black on that tick, then unlinks on the very next zero-substep tick.
        for (int guard = 0; guard < 10 && !arc.Retiring; guard++)
            scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.True(arc.Retiring);
        Assert.Contains(weapons.BeamPrimitives, p => ReferenceEquals(p, arc));
        Assert.Equal(0x000000u, PackRgb(arc.DrawParams.R, arc.DrawParams.G, arc.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(0x000000u, sink.FlatColours);

        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.DoesNotContain(weapons.BeamPrimitives, p => ReferenceEquals(p, arc));
    }

    /// <summary>
    /// gRunSoloSessionFrame.c:183 -&gt; gRunEntityWorldTick.c:103 -&gt; gRunSceneListPasses.c:43 -&gt;
    /// gTickBeamNodeList.c:58-73 -&gt; gStepBeamNode.c:118-142 for a shipped 0x0B ribbon shot
    /// (CONFT weapon id 0x03, col 0x32, RGB 0x60/0x60/0x60, divisor 0x198, gradient step 963):
    /// activation on (5,0) leaves 0x606060; (5,0) drains by (963*5)&gt;&gt;8 = 18 -&gt; 0x4E4E4E;
    /// (10,1) drains by (963*10)&gt;&gt;8 = 37 -&gt; 0x292929; (5,2) drains once by 18 -&gt; 0x171717;
    /// (10,2) clamps to 0x000000 and marks 0x1000; next (5,0) unlinks the node and retires the beam.
    /// </summary>
    [ConftFact]
    public void Weapon0x0BRibbonListPassUsesFrameDeltaAndUnlinksAcrossZeroAndMultiSubstepFrames()
    {
        var scene = NewScene(out var weapons, out _);
        var sink = new FlatColourSink();
        scene.Sink = sink;
        weapons.Equip(new byte[] { 0x03, 1, 0 });
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;

        // Fire on tick 0: FireBeam creates the node (flags 0x800 clear).
        scene.AdvanceSoloFrame(5, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.Single(weapons.Beams);

        // (5, 0) activation pass: sets 0x800 without draining -> 0x606060.
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(0x606060u, PackRgb(ribbon.DrawParams.R, ribbon.DrawParams.G, ribbon.DrawParams.B));
        RenderAllYaws(scene, sink);
        Assert.Contains(0x606060u, sink.FlatColours);

        // (5, 0) zero-substep drain: 96 - 18 = 78 -> 0x4E4E4E.
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Equal(0x4E4E4Eu, PackRgb(ribbon.DrawParams.R, ribbon.DrawParams.G, ribbon.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(0x4E4E4Eu, sink.FlatColours);

        // (10, 1) larger frameDelta: 78 - 37 = 41 -> 0x292929.
        scene.AdvanceSoloFrame(10, 1, 0, AnalogPad.Digital);
        Assert.Equal(0x292929u, PackRgb(ribbon.DrawParams.R, ribbon.DrawParams.G, ribbon.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(0x292929u, sink.FlatColours);

        // (5, 2) multi-substep frame: runs list pass ONCE with dt=5 -> 41 - 18 = 23 -> 0x171717.
        scene.AdvanceSoloFrame(5, 2, 0, AnalogPad.Digital);
        Assert.Equal(0x171717u, PackRgb(ribbon.DrawParams.R, ribbon.DrawParams.G, ribbon.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(0x171717u, sink.FlatColours);

        // (10, 2) drains to 0x000000 and marks 0x1000; node still draws black on this tick.
        scene.AdvanceSoloFrame(10, 2, 0, AnalogPad.Digital);
        Assert.True(ribbon.Retiring);
        Assert.Same(ribbon, Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(0x000000u, PackRgb(ribbon.DrawParams.R, ribbon.DrawParams.G, ribbon.DrawParams.B));
        sink.FlatColours.Clear();
        RenderAllYaws(scene, sink);
        Assert.Contains(0x000000u, sink.FlatColours);

        // (5, 0) zero-substep unlink pass removes the retiring node and retires the beam.
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Empty(weapons.BeamPrimitives);
        Assert.Empty(weapons.Beams);
    }

    private static uint PackRgb(byte r, byte g, byte b) => ((uint)r << 16) | ((uint)g << 8) | b;

    private static void RenderAllYaws(LevelScene scene, FlatColourSink sink)
    {
        for (int yaw = 0; yaw < 360; yaw += 30)
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
    }

    private sealed class FlatColourSink : IPrimitiveSink
    {
        internal List<uint> FlatColours { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) { }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2, byte red, byte green, byte blue) =>
            FlatColours.Add(((uint)red << 16) | ((uint)green << 8) | blue);

        public void SemiTransparentFlatTriangle(
            int x0, int y0, int x1, int y1, int x2, int y2, byte red, byte green, byte blue, int abr) { }
    }

    /// <summary>
    /// The schedule of gSpawnLobeArc.c:55-58 and the life of the node it creates. A lobe steps only
    /// once <c>D_8009FAA4</c> has passed its own word, which then becomes
    /// <c>D_8009FAA4 + (rand &amp; 0x7F) + 0x3F</c>: 63..190 ticks, i.e. 13..38 of the port's
    /// five-tick frames. The creation pass activates the node, seven colour-drain passes leave it
    /// black and mark it for retirement, and the following pass unlinks it (gTickBeamNodeList.c:58-73).
    /// </summary>
    [ConftFact]
    public void DomeLobeArcsKeepTheirScheduleAndTheirColourDrainedLife()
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
            Assert.InRange(span.Last - span.First, 0, 7);
            if (span.First <= 35) Assert.Equal(7, span.Last - span.First);
        }
    }

    /// <summary>
    /// :370-376 - the armed-lobe sprite of gTakeArmedLobePoint (func_8005CED4) and its
    /// gCreateRibbonBeam. The branch is gated on bit 2 of the block's flags, and
    /// gWeaponEffectUpdate.c:82-88 only sets that bit while the dome slot's <c>+0x8A</c> reserve word
    /// is positive - the word gResetPlayerWeaponLoadout.c fills from the record's second ammunition
    /// half. Every kind-13 record of the five retail Precinct Assault missions carries an empty one
    /// (<see cref="NoShippedKind13RecordOpensTheArmedLobeSpriteGate"/>), so the shipped dome runs the
    /// spent state: no sprite, the 1-in-8 0x12C draw of :356-361 instead of the fixed 1000 of :353-354
    /// and the -0x10 kick of :345. The generators are pinned so both branches are distinguishable.
    /// </summary>
    [ConftFact]
    public void ArmedLobeSpriteGateStaysShutForTheShippedDome()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        // (rand & 7) == 7 arms every lobe that steps (:94) and gives the 0x12C branch of :358 its draw.
        weapons.Random = () => 7u;
        Assert.Equal(0, weapons.Slots.Reserve[0]);      // the shipped second half
        // A kind-2 candidate: :352 selects the 1000/0x12C split for it, a kind-5 one would take the
        // block's base word in both states and prove nothing.
        var target = new DomeCandidate(9410, walker.X + 0x1000, walker.Y, walker.Z, kind: 2);
        scene.Entities!.Spawn(target);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.True(block.Active);
        Assert.False(block.Armed);                     // :85-88 with a spent reserve

        int hitFrame = -1;
        for (int f = 0; f < 40 && hitFrame < 0; f++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.DoesNotContain(weapons.BeamPrimitives.OfType<RibbonBeam>(),
                arc => arc.Params == BeamGeometry.ArmedLobeParams);
            Assert.False(block.Armed);
            if (target.Hits.Count > 0) hitFrame = f;
        }
        Assert.True(hitFrame >= 0, "the shipped dome never contacted its candidate");
        Assert.Equal(-0x10, block.RadiusVelocity);     // :345, the spent kick
        Assert.All(target.Hits, hit => Assert.Equal(0x12C, hit.Damage));   // :356-361, never 1000
    }

    /// <summary>
    /// The armed state of gWeaponEffectUpdate.c:82-88 and the four branches it selects
    /// (gUpdateDomeFieldEffect.c:327-331, :341-346, :350-376). No shipped record reaches it - the test
    /// supplies the reserve word the loadout reset would copy from a record with a firing second half -
    /// so the sprite, the 1000 damage word, the -0x50 kick and the cleared mesh bit are pinned here.
    /// The generators are pinned: every lobe that steps is armed (:94) and each step is 70 ticks
    /// (<c>(rand &amp; 0x7F) + 0x3F</c> of :57-58).
    /// </summary>
    [ConftFact]
    public void ArmedLobeSpriteDrawsFromTheFieldToTheContact()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        weapons.Random = () => 7u;
        // gWeaponEffectUpdate.c:78-88: *(s16 *)((u8 *)obj->data + slot * 2 + 0x8A) - the reserve
        // counter of the dome slot, i.e. the record's second ammunition half. A positive word arms
        // the block on the next press and clears bit 2 of the dome mesh.
        weapons.Slots.Reserve[0] = 9999;
        var front = new DomeCandidate(9411, walker.X + 0x1000, walker.Y, walker.Z, kind: 2);
        var second = new DomeCandidate(9412, walker.X + 0x1100, walker.Y, walker.Z, kind: 2);
        // Behind the owner: the facing test of :327-331 is skipped while the mesh bit is clear, so
        // the armed field contacts it where the spent one does not.
        var behind = new DomeCandidate(9413, walker.X - 0x1000, walker.Y, walker.Z, kind: 2);
        foreach (var candidate in new[] { front, second, behind }) scene.Entities!.Spawn(candidate);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.True(block.Active);
        Assert.True(block.Armed);                      // :82-84 with a positive reserve word

        // The first field update after the press steps all twelve lobes and the pinned draw arms every
        // one of them (:94). The check block then hands the first candidate that reaches it one ribbon
        // per armed lobe: :375 `goto send` skips the <c>notified = 0</c> of :377, so the branch runs
        // again until no lobe is left or the facing test rejects it. The twelve fresh lobes share the
        // gResetMotionState direction, so their points coincide.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var sprites = weapons.BeamPrimitives.OfType<RibbonBeam>()
            .Where(arc => arc.Params == BeamGeometry.ArmedLobeParams).ToArray();
        Assert.Equal(12, sprites.Length);
        var frontCentre = (front.Coord!.Value.X, front.Coord.Value.Y, front.Coord.Value.Z);
        // The same frame stepped the twelve lobe arcs, whose last tips are the fresh lobe directions of
        // the step (:82-91). The sprite takes the stored direction of an armed lobe, so its point is
        // the tip of that lobe's arc (gTakeArmedLobePoint.c:58-73 with :58's scale and :71-73's centre
        // are the same arithmetic).
        var lobeTips = weapons.BeamPrimitives.OfType<RibbonBeam>()
            .Where(arc => arc.Params == BeamGeometry.LobeArcParams).Select(arc => arc.End).Distinct().ToArray();
        var lobeTip = Assert.Single(lobeTips);
        foreach (var sprite in sprites)
        {
            // :372-374: 0x20 segments, colour 0x7F/0x7F/0xFF, divisor 0x2AA, 0x4000/-0x3000 and both
            // node half widths 0x18.
            Assert.Equal(0x20, sprite.Params.Segments);
            Assert.Equal((0x7F, 0x7F, 0xFF), (sprite.Params.R, sprite.Params.G, sprite.Params.B));
            Assert.Equal(0x2AA, sprite.Params.Divisor);
            Assert.Equal((0x4000, -0x3000), (sprite.Params.Arg9, sprite.Params.Arg10));
            Assert.Equal((0x18, 0x18), (sprite.Params.StartWidth, sprite.Params.EndWidth));
            Assert.Equal(0x21, sprite.Rings.Count);    // 0x20 segments + 1
            Assert.Equal(frontCentre, sprite.End);
            Assert.Equal(lobeTip, sprite.Start);
        }
        Assert.True(block.Radius > 0);
        // The same list also contains the armed sprite (:372-374, arg10 = -0x3000).
        // Preserve the constructor's velocity buffer and integrate it on later list passes.
        var spriteNode = sprites[0];
        var initialPoints = spriteNode.Rings.ToArray();
        var velocities = Assert.IsType<(short X, short Y, short Z)[]>(spriteNode.Velocities);
        // The later candidates of the frame get none: the twelve armed bits are spent.
        Assert.DoesNotContain(sprites, arc =>
            arc.End == (second.Coord!.Value.X, second.Coord.Value.Y, second.Coord.Value.Z)
            || arc.End == (behind.Coord!.Value.X, behind.Coord.Value.Y, behind.Coord.Value.Z));

        // The armed branches of the damage word and the spring, and the cleared facing gate.
        int perFrame = 0, hitFrame = -1;
        for (int f = 0; f < 40; f++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (f == 0)
            {
                Assert.Contains(weapons.BeamPrimitives, p => ReferenceEquals(p, spriteNode));
                Assert.Equal(((byte)113, (byte)113, (byte)226), spriteNode.EntryColour);
                Assert.Equal(initialPoints[0], spriteNode.Rings[0]);
                Assert.Equal(initialPoints[^1], spriteNode.Rings[^1]);
                for (int j = 1; j < initialPoints.Length - 1; j++)
                    Assert.Equal((initialPoints[j].X + ((velocities[j].X * 5) >> 3),
                        initialPoints[j].Y + ((velocities[j].Y * 5) >> 3),
                        initialPoints[j].Z + ((velocities[j].Z * 5) >> 3)), spriteNode.Rings[j]);
            }
            perFrame = Math.Max(perFrame, weapons.BeamPrimitives.OfType<RibbonBeam>()
                .Count(arc => arc.Params == BeamGeometry.ArmedLobeParams));
            if (hitFrame < 0 && front.Hits.Count > 0) hitFrame = f;
        }
        Assert.True(perFrame <= 12, $"{perFrame} armed-lobe sprites in one frame");   // twelve lobes
        Assert.True(hitFrame >= 0, "the armed dome never contacted its front candidate");
        Assert.All(front.Hits.Concat(second.Hits).Concat(behind.Hits),
            hit => Assert.Equal(1000, hit.Damage));    // :353-354, the armed branch
        Assert.NotEmpty(behind.Hits);                  // :327-331 skipped while the mesh bit is clear
    }

    /// <summary>
    /// The <c>goto check</c> of gUpdateDomeFieldEffect.c:348: a candidate the narrow phase of
    /// :332-340 rejects still reaches the check block of :369-377, so the armed-lobe sprite fires for
    /// it as well and :375 <c>goto send</c> then delivers the message. The candidate sits inside the
    /// broad phase (<c>unk4E * 16</c> of :314) but outside the narrow one of the launch frame, where
    /// the field radius v48 is still zero.
    /// </summary>
    [ConftFact]
    public void ArmedLobeSpriteFiresForACandidateTheNarrowPhaseRejects()
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        weapons.Random = () => 7u;
        weapons.Slots.Reserve[0] = 9999;
        var outside = new DomeCandidate(9414, walker.X + 0x4600, walker.Y, walker.Z, kind: 2);
        scene.Entities!.Spawn(outside);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.True(block.Armed);
        Assert.Equal(0, block.Radius);                 // :385-388, the unarmed field of the press

        // :314 vs :332-340 with v48 = 0 (scale 0, twice 0): the broad phase keeps the candidate and
        // the narrow phase rejects it.
        long dx = unchecked(outside.Coord!.Value.X - walker.X);
        long dy = unchecked(outside.Coord.Value.Y - (walker.Y + 0x1000));
        long dz = unchecked(outside.Coord.Value.Z - walker.Z);
        Assert.True(Math.Abs(dx) < block.ContactLimit * 16);
        int dist = (int)(((dx >> 4) * (dx >> 4)) >> 12) + (int)(((dy >> 4) * (dy >> 4)) >> 12)
            + (int)(((dz >> 4) * (dz >> 4)) >> 12);
        int threshold = (0x400 * 0x400) >> 12;         // (candidate radius + 0) * candidate radius
        Assert.True(dist >= threshold, $"distance {dist} of {threshold} did not miss the narrow phase");

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.NotEmpty(weapons.BeamPrimitives.OfType<RibbonBeam>()
            .Where(arc => arc.Params == BeamGeometry.ArmedLobeParams));
        Assert.NotEmpty(outside.Hits);                 // :375 goto send
    }

    /// <summary>
    /// The facing test of gTakeArmedLobePoint.c:64-66 measures the candidate's instance origin
    /// <c>+0x50/+0x54/+0x58</c>, not the <c>+0x5C</c> collision centre the narrow phase of
    /// gUpdateDomeFieldEffect.c:315-317 reads. The candidates here carry the pose a model instance
    /// with a non-zero frame centre binds (<see cref="CollisionCoord.FromModel"/>), so origin and
    /// centre sit apart and the two readings disagree: the one whose origin is behind the owner is
    /// rejected although its centre is in front, and the one whose origin is in front is accepted
    /// although its centre is behind. Both sit at 0x4600 from the field centre, outside the narrow
    /// phase of the first field update, so each reaches the check block through the
    /// <c>goto check</c> of :348.
    /// </summary>
    [ConftFact]
    public void ArmedLobeFacingTestMeasuresTheOriginNotTheCollisionCentre()
    {
        var model = new MisFile(LevelSceneRetirementTests.FindMission()!).Models
            .First(m => m.FrameBounds.Count > 0);

        // Walker faces +x (NewScene), the lobe offset a fresh lobe of :58-62 points along it.
        var rejected = RunArmedField(model, originOffset: -0x2000, centreOffset: 0x4600);
        Assert.Empty(ArmedSprites(rejected.Weapons));        // :64-69 rejects the point
        Assert.Empty(rejected.Candidate.Hits);                // and :377 keeps the message back

        var accepted = RunArmedField(model, originOffset: 0x2000, centreOffset: -0x4600);
        var sprites = ArmedSprites(accepted.Weapons);
        Assert.Equal(12, sprites.Length);                     // one per armed lobe, as in :370-376
        Assert.NotEmpty(accepted.Candidate.Hits);             // :375 goto send
        // The far end stays the candidate's attached +0x5C centre (gAllocAttachedEffectNode,
        // :373), which is the record the facing test no longer measures.
        var centre = (accepted.Candidate.Coord!.Value.X, accepted.Candidate.Coord.Value.Y,
            accepted.Candidate.Coord.Value.Z);
        Assert.All(sprites, arc => Assert.Equal(centre, arc.End));
    }

    /// <summary>
    /// One armed field update against a candidate whose origin is displaced from its +0x5C centre.
    /// Returns the weapons block after the field update so the caller can read the ribbons.
    /// </summary>
    private static (LevelWeapons Weapons, DomeCandidate Candidate) RunArmedField(Model model,
        int originOffset, int centreOffset)
    {
        var scene = NewScene(out var weapons, out var walker);
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        weapons.Random = () => 7u;                     // arms every lobe that steps (:94)
        weapons.Slots.Reserve[0] = 9999;                // gWeaponEffectUpdate.c:82-84
        var candidate = new DomeCandidate(9415, walker.X + centreOffset, walker.Y, walker.Z, kind: 2,
            origin: (walker.X + originOffset, walker.Y, walker.Z, model));
        scene.Entities!.Spawn(candidate);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var block = weapons.DomePool.Find(weapons.Slots)!;
        Assert.True(block.Armed);
        Assert.Equal(0, block.Radius);                 // :385-388, the unarmed field of the press

        // :314 keeps the centre inside the broad phase and :332-340 rejects it on this frame, so the
        // candidate is one the narrow phase misses and the check block of :369 is still reached.
        long dx = unchecked(candidate.Coord!.Value.X - walker.X);
        long dy = unchecked(candidate.Coord.Value.Y - (walker.Y + 0x1000));
        long dz = unchecked(candidate.Coord.Value.Z - walker.Z);
        Assert.True(Math.Abs(dx) < block.ContactLimit * 16);
        int dist = (int)(((dx >> 4) * (dx >> 4)) >> 12) + (int)(((dy >> 4) * (dy >> 4)) >> 12)
            + (int)(((dz >> 4) * (dz >> 4)) >> 12);
        int threshold = (0x400 * 0x400) >> 12;         // (candidate radius + 0) * candidate radius
        Assert.True(dist >= threshold, $"distance {dist} of {threshold} did not miss the narrow phase");

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        return (weapons, candidate);
    }

    private static RibbonBeam[] ArmedSprites(LevelWeapons weapons) => weapons.BeamPrimitives
        .OfType<RibbonBeam>().Where(arc => arc.Params == BeamGeometry.ArmedLobeParams).ToArray();

    /// <summary>
    /// The reachability search of the armed state: gWeaponEffectUpdate.c:78-88 reads the dome slot's
    /// <c>+0x8A</c> reserve word, which gResetPlayerWeaponLoadout copies from the record's second
    /// ammunition half (<c>AmmoB</c>). No kind-13 record of the five shipped Precinct Assault missions
    /// carries a positive one, so the armed branches of this class stay closed for retail data.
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
    /// the kind byte +0x16 (5 by default, i.e. outside the 2/7/0xF random-damage branch of :352-365)
    /// and the +0x5C centre with its +0x6E radius. <paramref name="origin"/> binds the instance pose
    /// the way <see cref="CollisionCoord.FromModel"/> does: its translation is obj+0x50/+0x54/+0x58,
    /// so the origin and the +0x5C centre can sit apart, as they do for a candidate whose frame
    /// centre is not zero.
    /// </summary>
    private sealed class DomeCandidate : LiveEntity
    {
        private readonly int _recordId;
        private readonly int _x, _y, _z;
        private readonly int _kind;

        internal List<DirectHit> Hits { get; } = new();

        internal DomeCandidate(int recordId, int x, int y, int z, int kind = 5,
            (int X, int Y, int Z, Model Model)? origin = null)
        {
            _recordId = recordId;
            _x = x;
            _y = y;
            _z = z;
            _kind = kind;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(x, y, z, 0x400, 0, 0);
            if (origin is { } pose)
            {
                // obj+0x50 is the origin the pose carries; the record keeps the +0x5C centre.
                _x = pose.X;
                _y = pose.Y;
                _z = pose.Z;
                Coord = Coord.Value with
                {
                    PartPose = new ModelPartPose(pose.Model, 0,
                        new Gte.Mat(ModelPartPose.Identity, pose.X, pose.Y, pose.Z)),
                };
            }
        }

        public override int RecordId => _recordId;
        public override int DispatchType => _kind;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 14 && data is DirectHit hit) Hits.Add(hit);
            return BaseHandler(message, this, world, data);
        }
    }
}
