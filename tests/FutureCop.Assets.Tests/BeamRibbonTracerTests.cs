using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 84: the per-type beam geometry of gBeamPartUpdate (func_8006B23C, gBeamPartUpdate.c:389-422)
/// that <see cref="LevelWeapons.AdvanceBeams"/> rebuilds into <see cref="LevelWeapons.BeamPrimitives"/>
/// every frame, and the scene draw queue that renders it (LevelScene.QueueBeamGeometry). Shipped PA
/// beam defs (identical in all five missions): id 0x00 = type 0x0A, 0x01 = 0x0C, 0x02 = 0x0E,
/// 0x03 = 0x0B with secondary column 0x32 resolving to a kind-0x58 ribbon record.
/// </summary>
public sealed class BeamRibbonTracerTests
{
    private static string FindMission()
    {
        foreach (var candidate in new[]
                 {
                     "build/disc/files/PA/CONFT.MIS", "../../../../build/disc/files/PA/CONFT.MIS",
                     "../../../../../build/disc/files/PA/CONFT.MIS",
                 })
            if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException("build/disc/files/PA/CONFT.MIS");
    }

    private static (LevelScene Scene, LevelWeapons Weapons, IReadOnlyList<PlayerPart> Parts) Level()
    {
        string mis = FindMission();
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var parts = PlayerAssembly.Build(scene.Actor, new MisFile(mis).Models, mainFrame: 0);
        return (scene, scene.Weapons!, parts);
    }

    /// <summary>
    /// gBeamPartUpdate.c:389-401: a 0x0B beam emits one ribbon from the muzzle (v58) to the far end
    /// (v38) with the s1 record's words. The shipped CONFT id 0x03 column 0x32 record is kind 0x58
    /// with unk36 = 0xF segments, unk38 = 1 strip, colour 0x60/0x60/0x60, divisor 0x198,
    /// arg9 = 0x7FD6, arg10 = 0xF000 (-0x1000), arg11 = 0, unk48 = 0x27 and unk4A = 0x2 (bit 3 clear,
    /// so the far node keeps the 0x27 width, :393). Its unk15 = 0, so the muzzle effect id of
    /// :266-268 is 0 and no muzzle spawn happens; the impact effect (s3->unk1A = 0x35, unk49 = 5,
    /// unk00 = 0x800, :424-429) fires when the trace clips - aimed straight down here.
    /// </summary>
    [ConftFact]
    public void Type0x0BEmitsOneRibbonWithTheShippedS1Record()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        var half = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(0x0B, half.Action);
        Assert.Equal(0x32, half.SecondaryColumn);
        Assert.Equal(0x35, half.ObjWord0E);

        // Odd counter: s7 parity 1, but a 0x0B beam always transforms the first arm record
        // (gBeamPartUpdate.c:259-261, instance = b + 0x178), so the beam side stays 0.
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;
        var body = scene.Walker!;
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
        Assert.Equal(1, weapons.MuzzleSide);
        var beam = Assert.Single(weapons.Beams);
        Assert.Equal(0, beam.ArmSide);

        weapons.AdvanceBeams();
        Assert.True(beam.ClippedToGround);

        var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(0xF, ribbon.Params.Segments);
        Assert.Equal(1, ribbon.Params.Strips);
        Assert.Equal(0x60, ribbon.Params.R);
        Assert.Equal(0x60, ribbon.Params.G);
        Assert.Equal(0x60, ribbon.Params.B);
        Assert.Equal(0x198, ribbon.Params.Divisor);
        Assert.Equal(0x7FD6, ribbon.Params.Arg9);
        Assert.Equal(-0x1000, ribbon.Params.Arg10);
        Assert.Equal(0, ribbon.Params.Arg11);
        Assert.Equal(0x27, ribbon.Params.StartWidth);
        Assert.Equal(0x27, ribbon.Params.EndWidth);
        Assert.Equal(0, ribbon.Params.EffectColumn);
        Assert.Equal((beam.X, beam.Y, beam.Z), ribbon.Start);
        Assert.Equal((beam.End.X, beam.End.Y, beam.End.Z), ribbon.End);

        // s1->unk15 = 0 clears the muzzle id (:266-268, :436 `if (id != 0)`), so the only spawn is
        // the impact effect at the clipped far end.
        var impact = Assert.Single(weapons.EffectSpawns);
        Assert.Equal(0x35, impact.Column);
        Assert.Equal(BeamGeometry.ImpactEffectFlag, impact.ParamWord);
        Assert.Equal(BeamGeometry.ImpactEffectParam, impact.LifetimeTicks);
        Assert.Equal((beam.End.X, beam.End.Y, beam.End.Z), (impact.X, impact.Y, impact.Z));
        Assert.False(impact.NearPlayer);
    }

    /// <summary>
    /// The temporal fade and auto-retire of a stored 0x0B ribbon node, driven through the
    /// production firing and advance entries (<see cref="LevelWeapons.TryFireSlot"/> and
    /// <see cref="LevelWeapons.AdvanceBeams"/>). gBuildRibbonBeamStrip.c:184-186 copies the node
    /// colour into the entry bytes +0x0C/+0x0D/+0x0E at build time; every list pass after the
    /// activation pass drains them by the node's gradient steps scaled by the frame delta
    /// (gStepBeamNode.c:118-120 into gStepBeamEntryTimers.c:69-92), and gDrawBeamNode.c:300-360
    /// draws the drained bytes - so the ribbon visibly fades instead of keeping its creation
    /// colour for a fixed tail. Once no channel still reports activity the step raises 0x1000
    /// (gStepBeamNode.c:139-142) and the next pass unlinks the node (gTickBeamNodeList.c:58-63),
    /// which retires the beam: the fixed <see cref="Beam.LifeFrames"/> tail no longer applies to
    /// a 0x0B shot.
    /// </summary>
    [ConftFact]
    public void ShippedRibbonFadesByTheGradientStepEachListPassAndRetiresWhenDrained()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        Assert.Equal(0x0B, beam.Definition.Action);

        // The shipped column 0x32 record: colour 0x60 per channel, divisor 0x198, so the gradient
        // step is (0x60 << 12) / 0x198 = 963 (gCreateRibbonBeam.c:142-152) and one pass at the
        // 5-tick frame delta drains (963 * 5) >> 8 = 18 per channel (gStepBeamNode.c:118-120).
        var s1 = weapons.RibbonParameters(beam.Definition)!;
        Assert.Equal(963, s1.GradientStep(s1.R));
        const int drain = (963 * RetailClock.TicksPerFrame) >> 8;
        Assert.Equal(18, drain);

        // The activation pass (gTickBeamNodeList.c:66-73) does not step the new node, so the drawn
        // base colour runs 96, 78, 60, 42, 24, 6, 0 over seven passes - past Beam.LifeFrames, which
        // no longer cuts a 0x0B beam off.
        RibbonBeam? stored = null;
        foreach (int colour in new[] { 96, 78, 60, 42, 24, 6, 0 })
        {
            weapons.AdvanceBeams();
            var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
            Assert.Equal(((byte)colour, (byte)colour, (byte)colour), ribbon.EntryColour);
            Assert.Equal((byte)colour, ribbon.DrawParams.R);
            if (stored is null) stored = ribbon;
            else Assert.Same(stored, ribbon);
        }
        Assert.True(beam.Age > Beam.LifeFrames, "the drained life must outlive the fixed tail");

        // The pass that drained the last channel raised 0x1000; the next pass unlinks the node
        // before the draw (gTickBeamNodeList.c:58-63) and the beam retires with it.
        weapons.AdvanceBeams();
        Assert.Empty(weapons.BeamPrimitives);
        Assert.Empty(weapons.Beams);
    }

    /// <summary>
    /// The interior-vertex drift of a stored 0x0B ribbon node, driven through the production firing
    /// and advance entries. When node +0x14 (arg10) is non-zero, gBuildRibbonBeamStrip.c:377-384
    /// fills the entry's s16 side buffer with <c>((wobble &gt;&gt; 4) * arg10) &gt;&gt; 12</c> per interior
    /// vertex, and every list pass after the activation pass integrates the interior vertices
    /// j = 1..count-1 from it by <c>(vel * dt) &gt;&gt; 3</c> (gStepBeamNode.c:130-136). The two end
    /// vertices are never stepped, so the strip keeps its creation endpoints while its interior
    /// drifts - the per-frame geometry rebuild of the todo-84 model.
    /// </summary>
    [ConftFact]
    public void ShippedRibbonInteriorVerticesDriftByTheirSideBufferWhileTheEndsStayPut()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        Assert.Equal(0x0B, beam.Definition.Action);
        var created = beam.Rings!.ToArray();

        // The activation pass emits the creation strip unchanged (gTickBeamNodeList.c:66-73).
        weapons.AdvanceBeams();
        var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(created, ribbon.Rings);
        Assert.NotEqual(0, ribbon.Params.Arg10);        // the side buffer exists only for arg10 != 0
        Assert.NotNull(ribbon.Velocities);
        var velocities = ribbon.Velocities!;
        Assert.Equal(created.Length, velocities.Length);

        // The first step pass drains and drifts (gStepBeamNode.c:128-137): each interior vertex
        // moves by exactly (vel * 5) >> 3 per component, the ends not at all.
        weapons.AdvanceBeams();
        var after = ribbon.Rings.ToArray();
        Assert.Equal(created[0], after[0]);
        Assert.Equal(created[^1], after[^1]);
        bool anyVelocity = false, anyDrift = false;
        for (int j = 1; j < after.Length - 1; j++)
        {
            int dx = (velocities[j].X * RetailClock.TicksPerFrame) >> 3;
            int dy = (velocities[j].Y * RetailClock.TicksPerFrame) >> 3;
            int dz = (velocities[j].Z * RetailClock.TicksPerFrame) >> 3;
            Assert.Equal((created[j].X + dx, created[j].Y + dy, created[j].Z + dz), after[j]);
            anyVelocity |= velocities[j].X != 0 || velocities[j].Y != 0 || velocities[j].Z != 0;
            anyDrift |= dx != 0 || dy != 0 || dz != 0;
        }
        Assert.True(anyVelocity, "the shipped strip's side buffer must carry a non-zero velocity");
        Assert.True(anyDrift, "the drift must actually move an interior vertex this pass");
    }

    /// <summary>
    /// gBeamPartUpdate.c:409-416: a 0x0C beam emits one tracer - first half (flag clear) scale 0x200,
    /// flags 0x30000 + (rand &amp; 0x1F000), green core D_8009F384; second half scale 0x300, flags
    /// 0x60000 | (rand &amp; 0x1F000), red core D_8009F380. The muzzle effect is s3->unk1B (:268).
    /// Core words read from SLUS_007.39: D_8009F380 at file 0x8FB80 = 0x0808FF00,
    /// D_8009F384 at 0x8FB84 = 0x0CFF0C00; gDrawTracerBand.c:93 uses field40 &gt;&gt; 8 as the packet
    /// colour (0x00BBGGRR), so red = 0xFF0808 and green = 0x0CFF0C in 0xRRGGBB.
    /// </summary>
    [ConftFact]
    public void Type0x0CEmitsOneTracerWithTheRetailFlagsAndCoreColours()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x01, 0x01, 0x01 });
        var halfA = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(0x0C, halfA.Action);
        Assert.Equal(0x1E, halfA.SecondaryColumn);
        weapons.Random = () => 0x1FABC;
        weapons.Slots.Timers[0] = 0;

        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        weapons.AdvanceBeams();
        var tracer = Assert.IsType<TracerBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(0x200, tracer.Scale);
        Assert.Equal(0x30, tracer.Width);
        Assert.Equal(0x30000 + 0x1F000, tracer.FlagsWord);   // 0x1FABC & 0x1F000 = 0x1F000
        Assert.Equal(BeamGeometry.TracerGreenCoreColourWord, tracer.CoreColourWord);
        Assert.Equal(0x0CFF0C00u, tracer.CoreColourWord);
        Assert.Equal(0x0CFF0Cu, tracer.CoreRgb);
        // The 0x0C muzzle effect id is s3->unk1B = 0x1E with unk49 = 0x60 (:431-437).
        var muzzle = Assert.Single(weapons.EffectSpawns);
        Assert.Equal(0x1E, muzzle.Column);
        Assert.Equal(BeamGeometry.MuzzleEffectParam, muzzle.LifetimeTicks);
        Assert.False(muzzle.NearPlayer);

        // Second half (positive reserve counter): red core, scale 0x300, flags 0x60000 | ...
        weapons.Beams.Clear();
        weapons.EffectSpawns.Clear();
        weapons.Slots.Reserve[0] = 7;
        weapons.Slots.Timers[0] = 0;
        var halfB = weapons.RecordOf(0)!.HalfB!;
        Assert.Equal(1, halfB.Half);
        Assert.Equal(0x0C, halfB.Action);
        Assert.Equal(0x23, halfB.SecondaryColumn);
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        weapons.AdvanceBeams();
        var tracerB = Assert.IsType<TracerBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(0x300, tracerB.Scale);
        Assert.Equal(0x60000 | 0x1F000, tracerB.FlagsWord);
        Assert.Equal(BeamGeometry.TracerRedCoreColourWord, tracerB.CoreColourWord);
        Assert.Equal(0x0808FF00u, tracerB.CoreColourWord);
        Assert.Equal(0xFF0808u, tracerB.CoreRgb);
        Assert.Equal(0x23, Assert.Single(weapons.EffectSpawns).Column);
    }

    /// <summary>
    /// gBeamPartUpdate.c:409-416: the 0x0C arm draws func_80019668 once for the flags word and calls
    /// gSpawnTracerBeam once per gBeamPartUpdate call. gWeaponSlotUpdate.c:178 only reaches
    /// gBeamPartUpdate while the +0x78 reload timer is not positive, so a live 0x0C slot is updated
    /// once per firing cycle, not once per frame; gSpawnTracerBeam.c:46-51 hands the created node to
    /// the effect pool D_800A3538 and the node lives in its own effect list. The shot therefore
    /// spends exactly one random value and one tracer primitive, and every frame of the beam's life
    /// re-emits that same primitive with no additional draw.
    /// </summary>
    [ConftFact]
    public void A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x01, 0x01, 0x01 });
        var half = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(0x0C, half.Action);
        weapons.Slots.Timers[0] = 0;

        int draws = 0;
        uint drawn = 0;
        var primary = scene.PrimaryRandom;
        weapons.Random = () =>
        {
            draws++;
            drawn = unchecked((uint)primary.Next());
            return drawn;
        };

        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        // One func_80019668 draw in the shot's own gBeamPartUpdate call (gBeamPartUpdate.c:414).
        Assert.Equal(1, draws);

        // The stored tracer carries the flags of that one draw, and the later frames add neither
        // a draw nor a new primitive: every frame re-emits the same single tracer.
        int atShot = draws;
        TracerBeam? expected = null;
        for (int frame = 0; frame < Beam.LifeFrames; frame++)
        {
            weapons.AdvanceBeams();
            Assert.Equal(atShot, draws);
            var tracer = Assert.IsType<TracerBeam>(Assert.Single(weapons.BeamPrimitives));
            Assert.Equal(0x200, tracer.Scale);
            Assert.Equal(0x30000 + (int)(drawn & 0x1F000), tracer.FlagsWord);
            Assert.Equal(BeamGeometry.TracerGreenCoreColourWord, tracer.CoreColourWord);
            if (expected is null) expected = tracer;
            else Assert.Equal(expected, tracer);
        }
        Assert.Empty(weapons.Beams);
        Assert.Equal(1, draws);
    }

    /// <summary>
    /// gBeamPartUpdate.c:418-421 + gAttachNearPlayerEffect (func_8005BDE4): a 0x0E beam emits no
    /// geometry, clears id and fp (no muzzle/impact spawn), and spawns the source->unk0F
    /// (def + 0x1B = 0x28) column at the player's spawn row 1, attached to the arm instance, with
    /// the node lifetime 0x32 and gated on the arm being within 0x1FFFF of a player ground anchor.
    /// </summary>
    [ConftFact]
    public void Type0x0EAttachesOnlyTheNearPlayerEffectToTheArm()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x02, 0x02, 0x02 });
        var half = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(0x0E, half.Action);
        Assert.Equal(0x28, half.SecondaryColumn);

        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        weapons.AdvanceBeams();

        Assert.Empty(weapons.BeamPrimitives);
        var near = Assert.Single(weapons.EffectSpawns);
        Assert.True(near.NearPlayer);
        Assert.Equal(0x28, near.Column);
        Assert.Equal(1, near.Row);
        Assert.Equal(BeamGeometry.NearPlayerLifetime, near.LifetimeTicks);
        Assert.Equal(0x32, near.LifetimeTicks);
        Assert.Equal(BeamGeometry.NearPlayerGate, 0x1FFFF);
        Assert.Equal(beam.ArmSide, near.ArmSide);
        Assert.Equal((beam.X, beam.Y, beam.Z), (near.X, near.Y, near.Z));
    }

    /// <summary>
    /// gBeamPartUpdate.c:403-405 calls gSpawnChainBeamArcs (func_8006A524) only inside the second
    /// half's <c>if (flag)</c>, and only when the map trace missed ((s5 &amp; 0xFF) ? 0 : c). Each arc
    /// is a ribbon with (s16)s1->unk36 &gt;&gt; 1 = 7 segments from the hit entity to an accepted
    /// candidate (at most two, per-axis delta &lt;= 0x7FFF, different kind, flag bit 0 clear, random
    /// start index). A first-half 0x0B beam with the same hit emits the ribbon but no arcs. The arcs
    /// belong to the shot's own call - gWeaponSlotUpdate.c:178 reaches func_8006B23C once per firing
    /// cycle - so the beam carries the same set for every frame of its life.
    /// </summary>
    [ConftFact]
    public void TheSecondHalf0x0BHitSpawnsChainArcsButTheFirstHalfDoesNot()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Random = () => 0u;
        var world = new EntityWorld();
        var hit = new BlastProbe(3, 0x100, 0, y: 0x100);
        var candidate = new BlastProbe(4, 0x100, 0x2000, y: 0x100);
        world.Spawn(hit);
        world.Spawn(candidate);
        world.CullActive(0x800, 0);
        weapons.BeamHitWorld = world;
        // The arc branch needs the clear trace of :346-350 ((s5 & 0xFF) ? 0 : c). With no height
        // field the port's ClipToGround never fires, the state of a beam fired over open ground.
        weapons.BeamGroundMap = null;
        // The lock supplies c (func_8006B23C:236) and the +0x5C centre of the aim point: the arc
        // source of :404 and the candidate's +0x7FFF per-axis limit both come from it.
        weapons.LockedEntity = () => hit;
        weapons.LockedTarget = () => hit.Coord;
        var record = weapons.Registry[0x03];

        foreach (var (half, expectArcs) in new[] { (record.HalfB!, true), (record.HalfA, false) })
        {
            Assert.Equal(0x0B, half.Action);
            weapons.Beams.Clear();
            weapons.BeamPrimitives.Clear();
            weapons.EffectSpawns.Clear();
            // A positive +0x8A reserve counter selects the second half (gWeaponSlotUpdate.c:157),
            // the +0x84 shot budget the first one.
            weapons.Slots.Reserve[0] = half.Half == 1 ? 7 : 0;
            weapons.Slots.Ammo[0] = 3;
            weapons.Slots.Timers[0] = 0;
            Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));

            var beam = Assert.Single(weapons.Beams);
            Assert.Equal(half.Half, beam.Definition.Half);
            weapons.AdvanceBeams();

            Assert.True(beam.HitEntityThisFrame);
            Assert.Same(hit, beam.LastHitEntity);
            // gCreateRibbonBeam.c:190-191 prepends each node to D_8009F38C head and
            // gDrawBeamNodeList.c:47-57 draws head-first: the main ribbon is pushed first
            // (gBeamPartUpdate.c:394-401) and each chain arc after it (gSpawnChainBeamArcs.c:187-212),
            // so with one arc the draw order is [ChainArcBeam, RibbonBeam].
            var arcs = weapons.BeamPrimitives.OfType<ChainArcBeam>().ToList();
            if (!expectArcs)
            {
                var firstHalfRibbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
                Assert.Equal(0xF, firstHalfRibbon.Params.Segments);
                Assert.Empty(arcs);
                continue;
            }
            Assert.Equal(2, weapons.BeamPrimitives.Count);
            var arc = Assert.IsType<ChainArcBeam>(weapons.BeamPrimitives[0]);
            var ribbon = Assert.IsType<RibbonBeam>(weapons.BeamPrimitives[1]);
            Assert.Equal(0xF, ribbon.Params.Segments);
            Assert.Same(arc, Assert.Single(arcs));
            Assert.Equal(0xF >> 1, arc.Params.Segments);       // (s16)params->unk36 >> 1
            Assert.Equal(0x60, arc.Params.R);
            Assert.Equal(0x198, arc.Params.Divisor);
            Assert.Equal((0x100, 0x100, 0), arc.Start);
            Assert.Equal((0x100, 0x100, 0x2000), arc.End);
        }
    }

    /// <summary>
    /// gSpawnChainBeamArcs.c:200-205: every accepted arc candidate takes message 0x0E in the same
    /// gBeamPartUpdate call that created its arc - after that arc's gCreateRibbonBeam (:190-198) and
    /// before the next candidate's - with <c>call.unk00 = ctx-&gt;unk14</c> (:201, the beam's source
    /// word), <c>call.unk04 = *arg3</c> (:203, the u16 at s3 + 0x0C, the same damage word the direct
    /// callback of :383-385 sends), <c>call.unk06 = 8</c> (:202) and the beam object in the attacker
    /// slot (:204). The gate is the second half's <c>if (flag)</c> (:403), so a first-half beam sends
    /// nothing, and the lock itself (the arc source <c>current</c>, skipped by :166-168) is not a
    /// candidate.
    /// </summary>
    [ConftFact]
    public void EveryArcCandidateTakesTheChainBeamHitMessageAtTheShot()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Random = () => 0u;
        var world = new EntityWorld();
        var hit = new BlastProbe(3, 0x100, 0, y: 0x100);
        var candidate = new BlastProbe(4, 0x100, 0x2000, y: 0x100);
        world.Spawn(hit);
        world.Spawn(candidate);
        world.CullActive(0x800, 0);
        weapons.BeamHitWorld = world;
        weapons.BeamGroundMap = null;
        weapons.LockedEntity = () => hit;
        weapons.LockedTarget = () => hit.Coord;
        weapons.BeamSourceWord = 0x1234;
        var record = weapons.Registry[0x03];

        foreach (var half in new[] { record.HalfA, record.HalfB! })
        {
            Assert.Equal(0x0B, half.Action);
            weapons.Beams.Clear();
            weapons.BeamPrimitives.Clear();
            hit.DirectHits.Clear();
            candidate.DirectHits.Clear();
            weapons.Slots.Reserve[0] = half.Half == 1 ? 7 : 0;
            weapons.Slots.Ammo[0] = 3;
            weapons.Slots.Timers[0] = 0;
            Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));

            if (half.Half == 0)
            {
                Assert.Empty(candidate.DirectHits);
                continue;
            }

            var direct = Assert.Single(candidate.DirectHits);
            Assert.Equal(0x1234u, direct.SourceWord);
            Assert.Equal(unchecked((short)half.ObjWord00), direct.Damage);
            Assert.Equal(8, direct.Kind);
            Assert.Same(weapons.BeamAttacker, direct.Attacker);
            // The beam reaches the candidate at the shot that builds its arc, not on a later frame.
            Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<ChainArcBeam>>(
                Assert.Single(weapons.Beams).ChainArcs));
            Assert.Empty(hit.DirectHits);
        }
    }

    /// <summary>
    /// The shared stream of a locked second-half 0x0B beam is spent at the shot and never again:
    /// gSpawnChainBeamArcs (func_8006A524) belongs to the shot's own gBeamPartUpdate call
    /// (gBeamPartUpdate.c:403-404), which gWeaponSlotUpdate.c:178 reaches once per firing cycle, so
    /// the index draw of func_8006A524:152 and the strip of each arc are part of that frame of the
    /// level stream and the rest of the beam's life adds none. The port rebuilds the geometry every
    /// frame (todo 84), so the per-frame draw count is the measure that catches an arc build left in
    /// that rebuild: it must stay 0 while the same arcs keep being emitted.
    /// </summary>
    [ConftFact]
    public void ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        var world = new EntityWorld();
        var hit = new BlastProbe(3, 0x100, 0, y: 0x100);
        var candidate = new BlastProbe(4, 0x100, 0x2000, y: 0x100);
        world.Spawn(hit);
        world.Spawn(candidate);
        world.CullActive(0x800, 0);
        weapons.BeamHitWorld = world;
        // Clear trace of :346-350, the only path that reaches gSpawnChainBeamArcs (:404).
        weapons.BeamGroundMap = null;
        weapons.LockedEntity = () => hit;
        weapons.LockedTarget = () => hit.Coord;

        int draws = 0;
        var primary = scene.PrimaryRandom;
        weapons.Random = () => { draws++; return unchecked((uint)primary.Next()); };

        weapons.Slots.Reserve[0] = 7;      // second half, gWeaponSlotUpdate.c:157
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        Assert.Equal(1, beam.Definition.Half);

        // The shot spent the whole set: the two scatter angles of func_8006B23C:294-317, the
        // 3 * (segments - 1) strip values of the ribbon (:389-402), then the arc index draw of
        // func_8006A524 and the 3 * (7 - 1) values of its one arc.
        var s1 = weapons.RibbonParameters(beam.Definition)!;
        int stripDraws = 3 * (s1.Segments - 1);
        int arcDraws = 3 * (s1.Segments / 2 - 1);
        Assert.Equal(2 + stripDraws + 1 + arcDraws, draws);
        var arcs = Assert.IsAssignableFrom<IReadOnlyList<ChainArcBeam>>(beam.ChainArcs);
        var arc = Assert.Single(arcs);
        Assert.Equal(0x100, arc.Start.X);

        // No frame of the beam's life draws another shared value, and every frame still emits the
        // stored arc ahead of the stored ribbon (gCreateRibbonBeam.c:190-191,
        // gDrawBeamNodeList.c:47-57). The life is no longer the fixed Beam.LifeFrames tail: the
        // list pass drains the entry colour by (963 * 5) >> 8 = 18 per pass from 0x60
        // (gStepBeamEntryTimers.c:69-92 with the gradient step of gCreateRibbonBeam.c:142-152), so
        // the activation pass and six steps emit 96, 78, 60, 42, 24, 6, 0; the pass that reads 0
        // raises 0x1000 (gStepBeamNode.c:139-142) and the next pass unlinks both nodes
        // (gTickBeamNodeList.c:58-63), which retires the beam.
        int atShot = draws;
        for (int frame = 0; frame < 7; frame++)
        {
            weapons.AdvanceBeams();
            Assert.Equal(atShot, draws);
            Assert.False(beam.ClippedToGround);
            Assert.Equal(2, weapons.BeamPrimitives.Count);
            Assert.Same(arc, Assert.IsType<ChainArcBeam>(weapons.BeamPrimitives[0]));
            Assert.Equal(beam.Rings, Assert.IsType<RibbonBeam>(weapons.BeamPrimitives[1]).Rings);
        }
        weapons.AdvanceBeams();
        Assert.Empty(weapons.BeamPrimitives);
        Assert.Empty(weapons.Beams);
    }

    /// <summary>
    /// Retail 0x0B beam-list order, stored-node persistence, and endpoint immutability on target
    /// motion:
    /// <list type="bullet">
    /// <item>gBeamPartUpdate.c:394-404 creates the main ribbon first and then gSpawnChainBeamArcs
    /// (gSpawnChainBeamArcs.c:187-212) creates up to two arcs in candidate-walk order; each
    /// gCreateRibbonBeam.c:190-191 prepends to D_8009F38C head and gDrawBeamNodeList.c:47-57 walks
    /// head-to-tail, so a two-arc shot draws [arc1, arc0, mainRibbon] and a newer concurrent shot
    /// prepends ahead of an older live shot.</item>
    /// <item>Both the main ribbon and every chain arc pass flagsArg = 1 (flags = 0x2001: bits 0x02
    /// and 0x08 clear, gCreateRibbonBeam.c:125-133), so gStepBeamNode.c:84-115,120-136 never
    /// refreshes stored strip endpoints on ordinary target motion and gDrawBeamNode.c:158-231
    /// projects the creation-time world vertices directly.</item>
    /// </list>
    /// </summary>
    [ConftFact]
    public void ChainArcsPrependHeadFirstAheadOfRibbonAndKeepCreationEndpointsOnTargetMotion()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Random = () => 0u;
        var world = new EntityWorld();
        var hit = new BlastProbe(3, 0x100, 0, y: 0x100);
        var candA = new BlastProbe(4, 0x100, 0x1000, y: 0x100);
        var candB = new BlastProbe(5, 0x100, 0x2000, y: 0x100);
        var candC = new BlastProbe(6, 0x100, 0x3000, y: 0x100);
        world.Spawn(hit);
        world.Spawn(candA);
        world.Spawn(candB);
        world.Spawn(candC);
        world.CullActive(0x800, 0);
        weapons.BeamHitWorld = world;
        weapons.BeamGroundMap = null;
        weapons.LockedEntity = () => hit;
        weapons.LockedTarget = () => hit.Coord;

        weapons.Slots.Reserve[0] = 7;
        weapons.Slots.Ammo[0] = 3;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        var beam0 = Assert.Single(weapons.Beams);
        var createdArcs = Assert.IsAssignableFrom<IReadOnlyList<ChainArcBeam>>(beam0.ChainArcs);
        Assert.Equal(2, createdArcs.Count);
        Assert.Equal((0x100, 0x100, 0x1000), createdArcs[0].End);
        Assert.Equal((0x100, 0x100, 0x2000), createdArcs[1].End);

        // Frame 0: head-first D_8009F38C draw order is [arc1, arc0, mainRibbon].
        weapons.AdvanceBeams();
        Assert.Equal(3, weapons.BeamPrimitives.Count);
        Assert.Same(createdArcs[1], weapons.BeamPrimitives[0]);
        Assert.Same(createdArcs[0], weapons.BeamPrimitives[1]);
        var ribbon0 = Assert.IsType<RibbonBeam>(weapons.BeamPrimitives[2]);
        Assert.Equal(beam0.Rings, ribbon0.Rings);

        // Move the locked target and both arc candidates mid-beam (same RuntimeId -> ordinary
        // motion, gStepBeamNode.c:84-115 untouched): the stored nodes persist unchanged with their
        // creation-time endpoints.
        hit.Coord = new CollisionCoord(0x1500, 0x200, 0x500, 0x800, 0x200, 0x200);
        candA.Coord = new CollisionCoord(0x1500, 0x200, 0x2500, 0x800, 0x200, 0x200);
        candB.Coord = new CollisionCoord(0x1500, 0x200, 0x3500, 0x800, 0x200, 0x200);
        weapons.AdvanceBeams();
        Assert.Equal(3, weapons.BeamPrimitives.Count);
        Assert.Same(createdArcs[1], weapons.BeamPrimitives[0]);
        Assert.Same(createdArcs[0], weapons.BeamPrimitives[1]);
        Assert.Same(ribbon0, weapons.BeamPrimitives[2]);
        Assert.Equal((0x100, 0x100, 0), createdArcs[0].Start);
        Assert.Equal((0x100, 0x100, 0x1000), createdArcs[0].End);
        Assert.Equal((0x100, 0x100, 0), createdArcs[1].Start);
        Assert.Equal((0x100, 0x100, 0x2000), createdArcs[1].End);

        // Firing a second 0x0B shot while beam0 is still alive prepends the newer shot's nodes
        // ahead of beam0's nodes on D_8009F38C (gCreateRibbonBeam.c:190-191).
        weapons.Slots.Reserve[0] = 0;       // first half: main ribbon only, no arcs
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
        Assert.Equal(2, weapons.Beams.Count);
        var beam1 = weapons.Beams[1];
        weapons.AdvanceBeams();
        Assert.Equal(4, weapons.BeamPrimitives.Count);
        var ribbon1 = Assert.IsType<RibbonBeam>(weapons.BeamPrimitives[0]);
        Assert.Equal(beam1.Rings, ribbon1.Rings);
        Assert.Same(createdArcs[1], weapons.BeamPrimitives[1]);
        Assert.Same(createdArcs[0], weapons.BeamPrimitives[2]);
        Assert.Same(ribbon0, weapons.BeamPrimitives[3]);
    }

    /// <summary>
    /// The scene feeds the primitives into the painter's-order draw queue as flat quads
    /// (LevelScene.QueueBeamGeometry): a 0x0B ribbon queues one quad per segment (0xF here) and a
    /// 0x0C tracer one quad, while 0x0A queues none (asserted in PlayerSecondaryEffectTests).
    /// </summary>
    [ConftFact]
    public void TheSceneQueuesRibbonAndTracerQuadsIntoTheDrawQueue()
    {
        var (scene, weapons, parts) = Level();
        foreach (var (id, expectQuads) in new[] { ((byte)0x03, 0xF), ((byte)0x01, 1) })
        {
            weapons.Beams.Clear();
            weapons.BeamPrimitives.Clear();
            weapons.Equip(new byte[] { id, id, id });
            weapons.Slots.Timers[0] = 0;
            Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
            weapons.AdvanceBeams();
            Assert.NotEmpty(weapons.BeamPrimitives);

            int best = 0;
            for (int yaw = 0; yaw < 360; yaw += 15)
            {
                scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
                best = Math.Max(best, scene.BeamQuadPrimitives);
            }
            Assert.True(best > 0, $"no beam quads were queued for weapon id 0x{id:X2}");
            Assert.True(best <= expectQuads, $"more quads ({best}) than segments ({expectQuads})");
            if (id == 0x03) Assert.Equal(expectQuads, best);
        }
    }

    /// <summary>
    /// gBuildRibbonBeamStrip.c:354-356 draws three primary values per interior strip point inside the
    /// shot's own gBeamPartUpdate call (gBeamPartUpdate.c:389-402), which gWeaponSlotUpdate.c:178 runs
    /// once per firing cycle while the +0x78 reload timer is positive (gUpdatePlayerTargetLock.c:56-72
    /// ticks it down). One fire therefore takes exactly 3 * (segments - 1) values of the level's one
    /// stream and the later frames of the beam take none; with a private generator the fire count is
    /// 0 (RED).
    /// </summary>
    [ConftFact]
    public void FiringA0x0BBeamDrawsThreeStripValuesPerInteriorPointFromTheLevelStream()
    {
        // Two identical scenes reach the same stream position: the second one supplies the expected
        // values of the cursor the first one fires at.
        var (scene, weapons, parts) = Level();
        var (twinScene, _, _) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Slots.Ammo[0] = 3;
        var body = scene.Walker!;
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;

        int draws = 0;
        var primary = scene.PrimaryRandom;
        weapons.Random = () => { draws++; return unchecked((uint)primary.Next()); };

        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
        var beam = Assert.Single(weapons.Beams);
        var words = weapons.RibbonParameters(beam.Definition) ?? RibbonParams.Default;
        Assert.Equal(0xF, words.Segments);
        Assert.Equal(3 * (words.Segments - 1), draws);

        // The rings are the ones the level's own func_80019668 cursor produced, not the ones of a
        // generator seeded per beam; the strip is then kept for the beam's life.
        var twinStream = twinScene.PrimaryRandom;
        var expected = BeamGeometry.TessellateStrip(words.Segments, words.Arg9, words.Arg10,
            (beam.X, beam.Y, beam.Z), beam.End, () => unchecked((uint)twinStream.Next()));
        Assert.Equal(expected, beam.Rings);

        weapons.AdvanceBeams();
        var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
        Assert.Equal(3 * (words.Segments - 1), draws);
        Assert.Equal(beam.Rings, ribbon.Rings);
    }

    /// <summary>
    /// Two shots of one 0x0B definition never share a ring set: the strip of the second advance
    /// starts where the first one stopped, while the two node positions (muzzle and far end) stay
    /// the same.
    /// </summary>
    [ConftFact]
    public void TwoShotsOfTheSame0x0BDefinitionDrawDifferentRingSets()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Slots.Ammo[0] = 3;
        var body = scene.Walker!;
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;

        var rings = new List<IReadOnlyList<(int X, int Y, int Z)>>();
        for (int shot = 0; shot < 2; shot++)
        {
            weapons.Slots.Timers[0] = 0;
            weapons.Beams.Clear();
            weapons.BeamPrimitives.Clear();
            Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
            weapons.AdvanceBeams();
            rings.Add(Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives)).Rings);
        }

        Assert.Equal(rings[0][0], rings[1][0]);
        Assert.Equal(rings[0][^1], rings[1][^1]);
        Assert.NotEqual(rings[0], rings[1]);
    }

    /// <summary>
    /// gCreateRibbonBeam.c:142-153: the gradient step of one channel is (channel &lt;&lt; 12) /
    /// divisor in 12.12 fixed point, or 0 when the divisor is below 0x10; the strip colour of
    /// segment i is the base plus i steps, shifted back down. Vectors computed by hand from the
    /// shipped records: default set divisor 0x2AA, R = 0x7F -> step 520192 / 682 = 762,
    /// segment 32 -> (520192 + 762*32) &gt;&gt; 12 = 132; shipped 0x0B s1 divisor 0x198, R = 0x60 ->
    /// step 393216 / 408 = 963, segment 15 -> (393216 + 963*15) &gt;&gt; 12 = 99.
    /// </summary>
    [Fact]
    public void TheRibbonGradientMatchesTheCreateRibbonBeamStep()
    {
        Assert.Equal(762, RibbonParams.Default.GradientStep(0x7F));
        Assert.Equal(0x7F, RibbonParams.Default.ChannelAt(0x7F, 0));
        Assert.Equal(132, RibbonParams.Default.ChannelAt(0x7F, 32));

        var shipped = new byte[0x4C];
        BinaryPrimitives.WriteInt16LittleEndian(shipped.AsSpan(0x36), 0xF);
        BinaryPrimitives.WriteInt16LittleEndian(shipped.AsSpan(0x38), 1);
        shipped[0x3B] = 0x60;
        shipped[0x3C] = 0x60;
        shipped[0x3D] = 0x60;
        BinaryPrimitives.WriteInt16LittleEndian(shipped.AsSpan(0x3E), 0x198);
        BinaryPrimitives.WriteInt16LittleEndian(shipped.AsSpan(0x48), 0x27);
        BinaryPrimitives.WriteUInt16LittleEndian(shipped.AsSpan(0x4A), 0x2);
        var record = new SpawnTableRecord(0x58, 0x32, 0x00, 1, shipped);
        var p = RibbonParams.FromSpawnRecord(record);
        Assert.NotNull(p);
        Assert.Equal(963, p!.GradientStep(0x60));
        Assert.Equal(0x60, p.ChannelAt(0x60, 0));
        Assert.Equal(99, p.ChannelAt(0x60, 15));
        Assert.Equal(0x27, p.EndWidth);                          // unk4A & 8 == 0 -> keep unk48

        // unk4A bit 3 set: the far node width is 0 (gBeamPartUpdate.c:393).
        BinaryPrimitives.WriteUInt16LittleEndian(shipped.AsSpan(0x4A), 0x8);
        Assert.Equal(0, RibbonParams.FromSpawnRecord(record)!.EndWidth);

        // Divisor below 0x10: the gradient steps are 0 (gCreateRibbonBeam.c:142-144).
        BinaryPrimitives.WriteInt16LittleEndian(shipped.AsSpan(0x3E), 0x0F);
        var flat = RibbonParams.FromSpawnRecord(record)!;
        Assert.Equal(0, flat.GradientStep(0x60));
        Assert.Equal(0x60, flat.ChannelAt(0x60, 15));

        // A record of another kind is not an s1 (gBeamPartUpdate.c:254-255 requires unk04 == 0x58).
        Assert.Null(RibbonParams.FromSpawnRecord(record with { Kind = 0x57 }));
    }

    /// <summary>
    /// gDrawTracerBand.c:93: the tracer packet colour is the node +0x40 word shifted right by 8 and
    /// read as PS1 0x00BBGGRR. The two retail core words (SLUS_007.39 file 0x8FB80/0x8FB84) convert
    /// to red 0xFF0808 and green 0x0CFF0C in 0xRRGGBB.
    /// </summary>
    [Fact]
    public void TheTracerCoreWordsConvertThroughTheShiftByEight()
    {
        Assert.Equal(0xFF0808u, BeamGeometry.CoreRgb(BeamGeometry.TracerRedCoreColourWord));
        Assert.Equal(0x0CFF0Cu, BeamGeometry.CoreRgb(BeamGeometry.TracerGreenCoreColourWord));
    }

    /// <summary>
    /// Census of the strip count of the shipped ribbon records. gCreateRibbonBeam.c:186-188 builds
    /// one strip per entry of the node (<c>node-&gt;count</c>, the <c>params-&gt;unk38</c> word at
    /// record +0x38) and gBuildRibbonBeamStrip runs once for each, while the port's
    /// <see cref="BeamGeometry.Ribbon"/> and <see cref="BeamGeometry.Arcs"/> build exactly one strip
    /// per beam/arc. The row-1 kind-0x58 bank holds more than one such record, so the census is
    /// taken on the records a shipped weapon definition actually resolves: every 0x0B half whose
    /// <c>def + 0x1B</c> names a column is looked up in the same row 1 the beam update reads
    /// (gBeamPartUpdate.c:252-257), and each resolved record must ask for the single strip the port
    /// builds. The unreachable records with a higher count are counted first so the negative of the
    /// reachable set cannot pass vacuously.
    /// </summary>
    [RetailFact]
    public void ShippedRibbonBeamsResolveToSingleStripRecords()
    {
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc tree is absent");
        string[] files = Directory.EnumerateFiles(disc, "*", SearchOption.AllDirectories)
            .Where(path => string.Equals(Path.GetExtension(path), ".MIS", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(disc, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(15, files.Length);

        int row1Records = 0, ribbonRecords = 0, multiStripRecords = 0, reachable = 0;
        var reachableMulti = new List<string>();
        foreach (string path in files)
        {
            byte[] data = File.ReadAllBytes(Path.Combine(disc, path));
            var factory = SpawnTableFactory.FromMission(data);
            foreach (var record in EnemySpawnTable.ScanBankRecords(data, 1))
            {
                row1Records++;
                if (record.Kind != 0x58 || record.Payload.Length < 0x4C) continue;
                ribbonRecords++;
                if (BinaryPrimitives.ReadInt16LittleEndian(record.Payload.AsSpan(0x38)) > 1)
                    multiStripRecords++;
            }

            var mis = new MisFile(Path.Combine(disc, path));
            foreach (var definition in WeaponCatalog.LoadRegistry(mis).Values)
            {
                foreach (var half in new[] { definition.HalfA, definition.HalfB })
                {
                    if (half is null || half.Action != 0x0B || half.SecondaryColumn == 0) continue;
                    var s1 = factory.Resolve(1, (byte)half.SecondaryColumn);
                    if (s1 is null || s1.Kind != 0x58 || s1.Payload.Length < 0x4C) continue;
                    reachable++;
                    if (BinaryPrimitives.ReadInt16LittleEndian(s1.Payload.AsSpan(0x38)) > 1)
                        reachableMulti.Add($"{path} column 0x{half.SecondaryColumn:X2}");
                }
            }
        }

        // Reassembled retail records (gParseStreamedModuleChunks.c:106-124) over all 15 missions:
        // 1566 row-1 records, 168 ribbons, 140 multi-strip, 28 reachable single-strip halves.
        Assert.Equal(1566, row1Records);
        Assert.Equal(168, ribbonRecords);
        Assert.Equal(140, multiStripRecords);
        Assert.Equal(28, reachable);
        Assert.Empty(reachableMulti);
    }
}
