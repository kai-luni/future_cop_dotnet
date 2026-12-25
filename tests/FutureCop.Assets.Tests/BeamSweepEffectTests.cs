using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 315: production-path tests for the kind-0x57 action-0x11 beam-sweep effect
/// (<c>gAttachPartEffect</c>, <c>gHandleBeamSweepEffect</c> / <c>D_8005CA04</c>,
/// <c>gSweepBeamSegments</c> / <c>func_8005C344</c>, <c>gSpawnBeamContactImpact</c> /
/// <c>func_8005C184</c>, <c>gInsertSweepHitTarget</c> / <c>func_8005C2C8</c>, and
/// <c>gSweepSpritePool</c> / <c>func_8005C0C0</c>) driven from the shipped PA/CONFT.MIS id-0x12
/// weapon through <see cref="LevelScene.AdvanceSoloFrame"/>.
/// </summary>
public sealed class BeamSweepEffectTests
{
    private sealed class Kind12ProxyEntity : LiveEntity
    {
        public Kind12ProxyEntity(int recordId) => RecordId = recordId;
        public override int RecordId { get; }
        public override int DispatchType => 0x12;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    private static (LevelScene Scene, LevelWeapons Weapons) StartConftWithShippedBeamSweep()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2, beforeStart: frontEnd =>
            frontEnd.LoadoutSelection[1, 0] = 2);
        var scene = flow.Level!;
        var weapons = scene.Weapons!;
        Assert.Equal(0x12, flow.FrontEnd.Session.Loadout[1]);
        Assert.Equal(0x11, weapons.RecordOf(1)!.HalfA.Action);
        return (scene, weapons);
    }

    private static WeaponEffectSpawn FireShippedAction11(LevelScene scene, LevelWeapons weapons,
        byte expectedColumn = 0x64)
    {
        int before = weapons.Slots.CounterOf(1, out _);
        for (int i = 0; i < 3 && weapons.Slots.CounterOf(1, out _) == before; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, WeaponInput.SecondaryMask, AnalogPad.Digital);
        Assert.Equal(before - 1, weapons.Slots.CounterOf(1, out _));
        return Assert.Single(weapons.EffectSpawns.Where(e => e.Column == expectedColumn));
    }

    /// <summary>
    /// gWeaponFireDispatch.c:271-274 -> gAttachPartEffect.c:233-269 -> gInitEmitterParticle.c:344-363
    /// -> gHandleBeamSweepEffect.c:98-103: firing shipped id 0x12 through AdvanceSoloFrame installs
    /// the kind-0x57 emitter at column 0x64, clears cell bit 2 / sets bit 0, runs msg 3 before seeding
    /// ((flags &amp; 9) == 1 and unk10 |= 1), populates the D_800A22B0 node (unk1E = 0x66, unk1C = 50,
    /// unk2B = 4, unk18 = 0x96, unk29 = 0), and draws the untextured flag-4 POLY_G4 ribbon.
    /// </summary>
    [ConftFact]
    public void ShippedAction11AttachesKind57EmitterAndAppliesMessage3FlagsOnSoloFirePath()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var attachment = FireShippedAction11(scene, weapons);

        Assert.Equal(0x64, attachment.Column);
        Assert.Equal(SpawnTableEntry.KindEmitter, attachment.Kind);
        Assert.Equal(1, attachment.Row);
        Assert.Equal(BeamSweepNode.InitialLifetime, attachment.LifetimeTicks);

        var emitter = Assert.IsType<WeaponRibbonEmitter>(attachment.RibbonEmitter);
        var node = Assert.IsType<BeamSweepNode>(attachment.SweepNode);

        // gAttachPartEffect.c:233-241: cell bit 2 cleared, bit 0 set on (row 1, col 0x64).
        ushort cellFlags = weapons.SpawnFactory!.GetCellFlags(1, 0x64);
        Assert.Equal(1, cellFlags & 5);

        // gHandleBeamSweepEffect.c:99-102 (msg 3): clears bit 3 (ground clip), sets bit 0 (retire on empty) and unk10 |= 1.
        Assert.Equal(1, emitter.Flags & 9);
        Assert.Equal(1, emitter.RuntimeFlags10 & 1);
        Assert.NotEqual(0, emitter.Flags & 4); // record 0x64 carries flag 4 (untextured POLY_G4 beam ribbon)

        // gAttachPartEffect.c:243-269: D_800A22B0 node fields.
        Assert.True(node.CallbackInstalled);
        Assert.Equal(0x66, node.ImpactColumn);
        Assert.Equal((ushort)50, node.Damage);
        Assert.Equal((byte)0x04, node.HitKind);
        Assert.Equal(0x96, node.Lifetime);
        Assert.Equal((byte)0, node.Flags);
        Assert.Equal((byte)0, node.ImpactCooldown);
        Assert.Same(scene.PlayerUnit, node.Owner);
        Assert.Equal((attachment.X, attachment.Y, attachment.Z), node.Pos);
        Assert.Single(emitter.Particles);

        // Advancing spawns ribbon segments and Render() queues the untextured POLY_G4 ribbon quads (gDrawRibbonList.c:395-471).
        for (int i = 0; i < 8; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(emitter.Particles.Count >= 2);
        scene.Render(new LevelCamera(0, 20.0, 0x1200));
        Assert.True(scene.WeaponEffectLines > 0);
    }

    /// <summary>
    /// gRunEntityWorldTick.c:103-105 -> gHandleBeamSweepEffect.c:104-126: 30 frames of delta 5
    /// decrement unk18 from 150 to 0 without stopping emission; frame 31 underflows to -5, sets
    /// node->flags |= 2 and sends msg 8 (flags |= 0x2001) without immediately freeing the emitter;
    /// once all particles drain, teardown sends msg 2 (node->flags |= 1) and the next
    /// gSweepSpritePool releases the node from D_800A22B0.
    /// </summary>
    [ConftFact]
    public void ShippedBeamLifetimeUnderflowStopsEmissionThenMsg2MarksNodeForPoolRelease()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var attachment = FireShippedAction11(scene, weapons);
        var emitter = attachment.RibbonEmitter!;
        var node = attachment.SweepNode!;

        // 30 frames * 5 ticks = 150 -> unk18 == 0 (>= 0, emission stays active).
        for (int i = 0; i < 30; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(0, node.Lifetime);
        Assert.Equal(0, node.Flags & BeamSweepNode.FlagRetiring);
        Assert.Equal(0, emitter.Flags & 0x2000);
        Assert.Contains(weapons.EffectSpawns, e => ReferenceEquals(e.RibbonEmitter, emitter));

        // Frame 31: 0 - 5 = -5 < 0 -> msg 1 sets node->flags |= 2 and sends msg 8 (flags |= 0x2001),
        // keeping the emitter alive while existing particles drain.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(-5, node.Lifetime);
        Assert.Equal(BeamSweepNode.FlagRetiring, node.Flags & BeamSweepNode.FlagRetiring);
        Assert.Equal(0x2001, emitter.Flags & 0x2001);
        Assert.Contains(weapons.EffectSpawns, e => ReferenceEquals(e.RibbonEmitter, emitter));

        // Drain until gRunPolygonPass empties the pool, lifecycle teardown fires msg 2 (flags |= 1),
        // and gSweepSpritePool releases the node from D_800A22B0.
        bool sawMsg2FlagBeforePoolRelease = false;
        for (int i = 0; i < 60 && weapons.BeamSweepNodes.Contains(node); i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if ((node.Flags & BeamSweepNode.FlagRelease) != 0)
            {
                sawMsg2FlagBeforePoolRelease = true;
                Assert.DoesNotContain(weapons.EffectSpawns, e => ReferenceEquals(e.RibbonEmitter, emitter));
            }
        }
        Assert.True(sawMsg2FlagBeforePoolRelease);
        Assert.DoesNotContain(node, weapons.BeamSweepNodes);
        Assert.DoesNotContain(weapons.EffectSpawns, e => ReferenceEquals(e.RibbonEmitter, emitter));
    }

    /// <summary>
    /// gFindActivePartEffectByOwner.c:45-48 and gAttachPartEffect.c:188-189,:265-269:
    /// re-firing while !(node->flags &amp; 2) refreshes the existing node's unk18 = 0x96 without
    /// spawning a second emitter; once unk18 underflows (frame 31 sets flags |= 2) — as on the
    /// shipped 300-tick (60-frame) reload cadence — the next shot allocates a new node and emitter.
    /// </summary>
    [ConftFact]
    public void ActiveBeamRefreshesExistingNodeWhileUnflaggedAndSpawnsNewNodeAfterUnderflow()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var first = FireShippedAction11(scene, weapons);
        var firstEmitter = first.RibbonEmitter!;
        var firstNode = first.SweepNode!;

        // Advance 10 frames (50 ticks): lifetime drops to 100, flags bit 1 still clear.
        for (int i = 0; i < 10; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(100, firstNode.Lifetime);
        Assert.Equal(0, firstNode.Flags & BeamSweepNode.FlagRetiring);

        // Clear reload timer to trigger a second fire while the node is still active (unflagged).
        weapons.Slots.Timers[1] = 0;
        int ammoBeforeRefresh = weapons.Slots.CounterOf(1, out _);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.SecondaryMask, AnalogPad.Digital);
        Assert.Equal(ammoBeforeRefresh - 1, weapons.Slots.CounterOf(1, out _));

        // Same node & emitter refreshed to 0x96 (no second emitter spawned).
        var refreshed = Assert.Single(weapons.EffectSpawns.Where(e => e.Column == 0x64));
        Assert.Same(firstEmitter, refreshed.RibbonEmitter);
        Assert.Same(firstNode, refreshed.SweepNode);
        Assert.Equal(BeamSweepNode.InitialLifetime, firstNode.Lifetime);

        // Hold secondary fire across the shipped 300-tick (60-frame) reload window:
        // by frame 31 firstNode gets flags |= 2 (and later frees), so the next shot at frame 60
        // MUST allocate a fresh node and emitter.
        int ammoAfterRefresh = weapons.Slots.CounterOf(1, out _);
        int frames = 0;
        while (frames < 100 && weapons.Slots.CounterOf(1, out _) == ammoAfterRefresh)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.SecondaryMask, AnalogPad.Digital);
            frames++;
        }
        Assert.Equal(ammoAfterRefresh - 1, weapons.Slots.CounterOf(1, out _));
        Assert.True(frames >= 55 && frames <= 65, $"expected ~60-frame reload, got {frames}");
        var next = Assert.Single(weapons.EffectSpawns.Where(e => e.Column == 0x64));
        Assert.NotSame(firstEmitter, next.RibbonEmitter);
        Assert.NotSame(firstNode, next.SweepNode);
        Assert.Equal(BeamSweepNode.InitialLifetime, next.SweepNode!.Lifetime);
    }

    /// <summary>
    /// gSweepBeamSegments.c:284-388 and gInsertSweepHitTarget.c:34-49: sweeping through a live
    /// candidate along the segment delivers message 0x0E once (damage = 50, kind = 4, player source
    /// word), deduplicates across all subsequent frames in the 10-entry set, and spawns impact column
    /// 0x66 (kind 0x5C) tagged with Player 1 team flag 0x08.
    /// </summary>
    [ConftFact]
    public void SweepBeamSegmentsDeliversMessage0x0EDamageDeduplicatesAndSpawnsTeamTaggedImpact()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var walker = scene.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisY = 0;
        walker.AxisZ = 0x10000;

        // Fire first to get exact muzzle world coordinates on the shipped map.
        var attachment = FireShippedAction11(scene, weapons);
        var emitter = attachment.RibbonEmitter!;
        var node = attachment.SweepNode!;

        // Place a live candidate directly ahead of the muzzle along +Z (within clear LOS) and one
        // far off-axis bystander that must not be hit.
        var target = new BlastProbe(901, attachment.X, attachment.Z + 8000, y: attachment.Y,
            flags: LiveEntity.AlwaysActiveFlag);
        var bystander = new BlastProbe(902, attachment.X + 0x10000, attachment.Z + 8000, y: attachment.Y,
            flags: LiveEntity.AlwaysActiveFlag);
        scene.Entities!.Spawn(target);
        scene.Entities.Spawn(bystander);

        bool sawImpactSpawn = false;
        byte observedTeamFlags = 0;
        for (int i = 0; i < 20; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var impact = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x66);
            if (impact is not null)
            {
                sawImpactSpawn = true;
                observedTeamFlags = impact.TeamFlags;
                Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, impact.Kind);
                Assert.Equal(1, impact.Row);
            }
        }

        // Exact single DirectHit delivered despite sweeping over the target for many frames.
        var hit = Assert.Single(target.DirectHits);
        Assert.Equal((short)50, hit.Damage);
        Assert.Equal((byte)0x04, hit.Kind);
        Assert.Equal(unchecked((uint)scene.PlayerUnit!.RecordId) | 0x8000u, hit.SourceWord);
        Assert.Same(scene.PlayerUnit, hit.Attacker);
        Assert.Empty(bystander.DirectHits);

        Assert.Single(node.HitTargets);
        Assert.Same(target, node.HitTargets[0]);
        Assert.True(sawImpactSpawn);
        Assert.Equal((byte)0x08, observedTeamFlags);

        // gInsertSweepHitTarget.c:38: 10-entry capacity cap (target already occupies slot 0 -> 9 more fit, 11th rejected).
        for (int k = 0; k < 9; k++)
            Assert.Equal((byte)0, node.InsertSweepHitTarget(new BlastProbe(910 + k, 0, 0)));
        Assert.Equal(BeamSweepNode.MaxHitTargets, node.HitTargets.Count);
        Assert.Equal((byte)1, node.InsertSweepHitTarget(new BlastProbe(999, 0, 0)));
    }

    /// <summary>
    /// gSweepBeamSegments.c:231-283 and gSpawnBeamContactImpact.c:80-128: a map ray hit clips the
    /// segment chain and calls gSpawnBeamContactImpact, which fires on the 1st contact (0 -> -1,
    /// reloading 5) and suppresses the next 5 calls (5..1 -> 4..0) before firing again on the 7th
    /// call; also verifies half 1 (column 0x69 emitter, column 0x6B kind-0x5C impact with
    /// +0x2E = 50 / +0x30 = 2048) binds D_8009F374 so radial contact damage carries the player source.
    /// </summary>
    [ConftFact]
    public void SweepBeamSegmentsWallHitClipsChainAndRateLimitsContactImpactOneInSix()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var walker = scene.Walker!;

        // Aim at a shallow downward angle (~1:6 slope) into the shipped CONFT.MIS ground plane so
        // multiple segments spawn (> Limit = 406 << 4 = 6496 units) before gTraceMapRay(..., floors: true)
        // hits the floor, exercising the multi-segment raycast walk (gSweepBeamSegments.c:231-271).
        var groundTarget = new BlastProbe(950, walker.X, walker.Z + 18000, y: walker.Y - 3000,
            flags: LiveEntity.AlwaysActiveFlag);
        scene.Entities!.Spawn(groundTarget);
        weapons.LockedEntity = () => groundTarget;
        weapons.LockedTarget = () => groundTarget.Coord;

        // Equip half 1 (reserve ammo > 0 -> col 0x69 emitter, col 0x6B impact with +0x2E = 50, +0x30 = 2048).
        weapons.Slots.Reserve[1] = 10;
        var attachment = FireShippedAction11(scene, weapons, expectedColumn: 0x69);
        var emitter = attachment.RibbonEmitter!;
        var node = attachment.SweepNode!;
        Assert.Equal(0x6B, node.ImpactColumn);
        Assert.Equal((ushort)100, node.Damage);

        // Advance frames and record every gSpawnBeamContactImpact cooldown transition
        // (0 -> 5 = spawn, 5 -> 4 -> 3 -> 2 -> 1 -> 0 = five suppressed calls, then 0 -> 5 = second spawn).
        // Once the first 0x6B impact lands on the floor, spawn radialTarget right at that contact point
        // so the second rate-limited 0x6B spawn tests gSpawnObjectFromTable.c:411-413 with D_8009F374.
        var cooldownTransitions = new List<byte>();
        var impactSpawnTicks = new List<int>();
        byte observedTeamFlag = 0;
        bool sawClippedSegment = false;
        BlastProbe? radialTarget = null;
        int contactCalls = 0;
        for (int frame = 1; frame <= 28; frame++)
        {
            byte prevCooldown = node.ImpactCooldown;
            int impactsBefore = weapons.EffectSpawns.Count(e => e.Column == 0x6B);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            byte nextCooldown = node.ImpactCooldown;
            if (nextCooldown != prevCooldown)
            {
                contactCalls++;
                cooldownTransitions.Add(nextCooldown);
                if (prevCooldown == 0 && nextCooldown == BeamSweepNode.ImpactCooldownReload)
                {
                    impactSpawnTicks.Add(contactCalls);
                    var impact = weapons.EffectSpawns.LastOrDefault(e => e.Column == 0x6B);
                    Assert.NotNull(impact);
                    observedTeamFlag = impact!.TeamFlags;
                    if (radialTarget is null)
                    {
                        radialTarget = new BlastProbe(951, impact.X, impact.Z, y: impact.Y,
                            flags: LiveEntity.AlwaysActiveFlag);
                        scene.Entities.Spawn(radialTarget);
                    }
                }
                else
                {
                    Assert.Equal((byte)(prevCooldown - 1), nextCooldown);
                    Assert.True(weapons.EffectSpawns.Count(e => e.Column == 0x6B) <= impactsBefore);
                }
            }
            if (emitter.Particles.Any(p => p.HitGround))
                sawClippedSegment = true;
        }

        // First impact fires on contact call #1 (0 -> 0xFF -> reload 5), followed by 5 suppressed
        // calls (4, 3, 2, 1, 0), then second impact on contact call #7 (exact 1-in-6 rate limit).
        Assert.True(impactSpawnTicks.Count >= 2,
            $"expected >=2 rate-limited spawns, transitions=[{string.Join(",", cooldownTransitions)}]");
        Assert.Equal(1, impactSpawnTicks[0]);
        Assert.Equal(7, impactSpawnTicks[1]);
        Assert.Equal(new byte[] { 5, 4, 3, 2, 1, 0, 5 }, cooldownTransitions.Take(7).ToArray());
        Assert.Equal((byte)0x08, observedTeamFlag);
        Assert.True(sawClippedSegment);

        // Column 0x6B (+0x2E = 50, +0x30 = 2048) ran gApplyRadialContactDamage with D_8009F374 = PlayerUnit.
        Assert.NotNull(radialTarget);
        Assert.NotEmpty(radialTarget!.AreaHits);
        Assert.All(radialTarget.AreaHits, area =>
        {
            Assert.Equal(unchecked((uint)scene.PlayerUnit!.RecordId) | 0x8000u, area.SourceWord);
            Assert.Same(scene.PlayerUnit, area.Source);
        });
    }

    /// <summary>
    /// gSweepSpritePool.c:68-70 -> gHandleBeamSweepEffect.c:116-120: when the owner retires,
    /// gSweepSpritePool nulls node->second (t->unk08), and msg 1 sets t->flags |= 2 and
    /// obj->unkF |= 1 so the emitter tears down on the next lifecycle pass. Also pins kind-1 (P1/P2)
    /// and kind-0x12 team-flag tagging (gSpawnBeamContactImpact.c:104-125, gGetEntitySpawnBank.c:41-69).
    /// </summary>
    [ConftFact]
    public void MissingOwnerRetiresBeamSweepEffectOnMessage1AndTeamTaggingMatchesRetailKinds()
    {
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var attachment = FireShippedAction11(scene, weapons);
        var emitter = attachment.RibbonEmitter!;
        var node = attachment.SweepNode!;

        // Retire the player entity (message 4 -> gRetirePlayerUnit) so gSweepSpritePool nulls node.Owner.
        Assert.Equal(1, scene.PlayerUnit!.Retire());
        Assert.True(scene.PlayerUnit.Dead);

        // Frame 1 after death: gSweepSpritePool nulls Owner, msg 1 sets FlagRetiring (2) and RetireRequested.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Null(node.Owner);
        Assert.Equal(BeamSweepNode.FlagRetiring, node.Flags & BeamSweepNode.FlagRetiring);
        Assert.True(emitter.RetireRequested);

        // Frame 2 after death: lifecycle teardown invokes msg 2 (FlagRelease = 1) and removes emitter.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(BeamSweepNode.FlagRelease, node.Flags & BeamSweepNode.FlagRelease);
        Assert.DoesNotContain(weapons.EffectSpawns, e => ReferenceEquals(e.RibbonEmitter, emitter));

        // Frame 3 after death: gSweepSpritePool releases the node from D_800A22B0.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(node, weapons.BeamSweepNodes);

        // Kind 1 and kind 0x12 spawn-bank and team-flag tagging (gSpawnBeamContactImpact.c:104-125).
        var p1 = new PlayerUnit(1, 0, 0, 0, 100) { SlotC1 = 0 };
        var p2 = new PlayerUnit(2, 0, 0, 0, 100) { SlotC1 = 1 };
        var proxy12 = new Kind12ProxyEntity(3);
        var enemy = new BlastProbe(4, 0, 0);

        Assert.Equal(1, LevelWeapons.GetEntitySpawnBank(p1));
        Assert.Equal(1, LevelWeapons.GetEntitySpawnBank(proxy12));
        Assert.Equal(0, LevelWeapons.GetEntitySpawnBank(enemy));
        Assert.Equal(0, LevelWeapons.GetEntitySpawnBank(null));

        Assert.Equal((byte)0x08, LevelWeapons.ComputeImpactTeamFlag(p1));
        Assert.Equal((byte)0x10, LevelWeapons.ComputeImpactTeamFlag(p2));
        Assert.Equal((byte)0x08, LevelWeapons.ComputeImpactTeamFlag(proxy12, p1));
        Assert.Equal((byte)0x10, LevelWeapons.ComputeImpactTeamFlag(proxy12, p2));
        Assert.Equal((byte)0x00, LevelWeapons.ComputeImpactTeamFlag(proxy12, null));
        Assert.Equal((byte)0x00, LevelWeapons.ComputeImpactTeamFlag(enemy));
    }

    /// <summary>
    /// gDrawGroundMarker.c:115-129 (flat branch): the node's +0x10 team bits select the blast's
    /// source record - bit 0x08 answers D_8009FA58[0] (player 1), bit 0x10 D_8009FA58[1] (player 2,
    /// the D_8009FA5C slot) - where the port hard-coded the source to 0/null. Firing the shipped
    /// id-0x12 half 1 (emitter column 0x69, impact column 0x6B whose +0x2E = 50 opens the marker
    /// gate) as P1 in a solo session and as P2 in a competitive session tags each impact node
    /// 0x08 / 0x10 (gSpawnBeamContactImpact.c:102-125 via ComputeImpactTeamFlag), and the marker
    /// calls and the message-9 blasts of the two sessions carry the respective player's source word
    /// and entity - P1's 0x800C vs P2's 0x8010.
    /// </summary>
    [ConftFact]
    public void BeamImpactMarkerColourSourceFollowsTheTaggedTeamBit()
    {
        // ---- P1, solo session (AdvanceSoloFrame) ----
        var (scene, weapons) = StartConftWithShippedBeamSweep();
        var walker = scene.Walker!;
        weapons.Slots.Reserve[1] = 10; // half 1: emitter 0x69, impact 0x6B (+0x2E = 50, +0x30 = 2048)
        var attachment = FireShippedAction11(scene, weapons, expectedColumn: 0x69);
        Assert.Equal(0x6B, attachment.SweepNode!.ImpactColumn);
        var groundTarget = new BlastProbe(950, walker.X, walker.Z + 18000, y: walker.Y - 3000,
            flags: LiveEntity.AlwaysActiveFlag);
        scene.Entities!.Spawn(groundTarget);
        weapons.LockedEntity = () => groundTarget;
        weapons.LockedTarget = () => groundTarget.Coord;

        uint p1Word = unchecked((uint)scene.PlayerUnit!.RecordId) | 0x8000u;
        var p1MarkerCalls = new List<LevelScene.GroundMarkerCall>();
        var p1TeamFlags = new List<byte>();
        BlastProbe? p1Probe = null;
        for (int frame = 1; frame <= 28; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            p1MarkerCalls.AddRange(scene.LastGroundMarkerCalls.Where(c => c.Column == 0x6B));
            var impact = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x6B);
            if (impact is null) continue;
            p1TeamFlags.Add(impact.TeamFlags);
            if (p1Probe is null)
            {
                // 8000 units off the impact point: outside the 2048 spawn-blast radius (record
                // +0x30) of every observed impact, inside the marker radius, so the probe's
                // message-9 hits come from the marker calls.
                p1Probe = new BlastProbe(951, impact.X + 8000, impact.Z, y: impact.Y,
                    flags: LiveEntity.AlwaysActiveFlag);
                scene.Entities.Spawn(p1Probe);
            }
        }
        Assert.NotEmpty(p1TeamFlags);
        Assert.All(p1TeamFlags, f => Assert.Equal((byte)0x08, f));
        Assert.NotEmpty(p1MarkerCalls);
        Assert.All(p1MarkerCalls, c =>
        {
            Assert.Equal(1, c.Row);
            Assert.Equal(50, c.Strength); // the +0x2E gate of gTickEffectNodes.c:144
            Assert.Equal(p1Word, c.SourceWord);
        });
        Assert.NotNull(p1Probe);
        Assert.NotEmpty(p1Probe!.AreaHits);
        Assert.All(p1Probe.AreaHits, h =>
        {
            Assert.Equal(p1Word, h.SourceWord);
            Assert.Same(scene.PlayerUnit, h.Source);
        });

        // ---- P2, competitive session (AdvanceSplitFrame, P2's own pad word) ----
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3, beforeStart: frontEnd =>
        {
            frontEnd.LoadoutSelection[1, 0] = 2;
            frontEnd.LoadoutSelection[1, 1] = 2;
        });
        var scene2 = flow.Level!;
        var p2Weapons = scene2.SecondWeapons!;
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0x12, flow.FrontEnd.Session.Loadout[4]); // P2 slot 1
        Assert.Equal(0x11, p2Weapons.RecordOf(1)!.HalfA.Action);
        Assert.Equal(1, scene2.SecondPlayerUnit!.SlotC1);     // info +0xC1 of D_8009FA58[1]
        var p2Body = scene2.SecondPlayer!;
        p2Weapons.Slots.Reserve[1] = 10;
        var groundTarget2 = new BlastProbe(960, p2Body.X, p2Body.Z + 18000, y: p2Body.Y - 3000,
            flags: LiveEntity.AlwaysActiveFlag);
        scene2.Entities!.Spawn(groundTarget2);
        p2Weapons.LockedEntity = () => groundTarget2;
        p2Weapons.LockedTarget = () => groundTarget2.Coord;

        int before = p2Weapons.Slots.CounterOf(1, out _);
        for (int i = 0; i < 3 && p2Weapons.Slots.CounterOf(1, out _) == before; i++)
            scene2.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital,
                WeaponInput.SecondaryMask, AnalogPad.Digital);
        Assert.Equal(before - 1, p2Weapons.Slots.CounterOf(1, out _));
        var p2Attachment = Assert.Single(p2Weapons.EffectSpawns.Where(e => e.Column == 0x69));
        Assert.Equal(0x6B, p2Attachment.SweepNode!.ImpactColumn);
        Assert.Same(scene2.SecondPlayerUnit, p2Attachment.SweepNode!.Owner);

        uint p2Word = unchecked((uint)scene2.SecondPlayerUnit!.RecordId) | 0x8000u;
        var p2MarkerCalls = new List<LevelScene.GroundMarkerCall>();
        var p2TeamFlags = new List<byte>();
        BlastProbe? p2Probe = null;
        for (int frame = 1; frame <= 28; frame++)
        {
            scene2.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0,
                AnalogPad.Digital);
            p2MarkerCalls.AddRange(scene2.LastGroundMarkerCalls.Where(c => c.Column == 0x6B));
            var impact = p2Weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x6B);
            if (impact is null) continue;
            p2TeamFlags.Add(impact.TeamFlags);
            if (p2Probe is null)
            {
                p2Probe = new BlastProbe(961, impact.X + 8000, impact.Z, y: impact.Y,
                    flags: LiveEntity.AlwaysActiveFlag);
                scene2.Entities.Spawn(p2Probe);
            }
        }
        Assert.NotEmpty(p2TeamFlags);
        Assert.All(p2TeamFlags, f => Assert.Equal((byte)0x10, f));
        Assert.NotEmpty(p2MarkerCalls);
        Assert.All(p2MarkerCalls, c =>
        {
            Assert.Equal(1, c.Row);
            Assert.Equal(50, c.Strength);
            Assert.Equal(p2Word, c.SourceWord);
        });
        Assert.NotNull(p2Probe);
        Assert.NotEmpty(p2Probe!.AreaHits);
        Assert.All(p2Probe.AreaHits, h =>
        {
            Assert.Equal(p2Word, h.SourceWord);
            Assert.Same(scene2.SecondPlayerUnit, h.Source);
        });

        // The C selects different records for the two team bits: P1's word vs P2's word differ.
        Assert.NotEqual(p1Word, p2Word);
    }

    /// <summary>
    /// gDrawGroundMarker.c:115-129 (flat branch link-colour fallback):
    /// action 0x0F (weapon id 0x23, column 0xAA, kind 0x5C, clear +0x10 team bits) spawns through
    /// gWriteCellEventValue.c:58 passing owner -&gt; gCreateModelNode.c:174-180 stores owner at anchor
    /// +0x04 with +0x38 = 0 -&gt; gSpawnObjectFromTable.c:352 stores anchor at marker +0x1C.
    /// (1) While +0x38 == 0, gDrawGroundMarker.c:121-125 selects e-&gt;unk1C-&gt;unk04 (P1 0x800C in solo,
    ///     P2 0x8010 in 2P split).
    /// (2) Once the owner retires (gRetirePlayerUnit.c:102 sets bit 0x800000 in +0x08),
    ///     gSyncAttachedNodes.c:118-171 sets anchor +0x38 = 1 permanently, and gDrawGroundMarker.c:126-127
    ///     takes the else branch emitting colour word 0 (even after respawn); a source-less spawn
    ///     (gCreateModelNode.c:185-212, +0x38 = 1 at creation) likewise emits 0.
    /// (3) When +0x10 team bits (0x08 / 0x10) are set, gDrawGroundMarker.c:115-120 keeps the team
    ///     colour word and strictly precedes a live +0x38 == 0 link pointing at the other player.
    /// </summary>
    [ConftFact]
    public void GroundMarkerLinkColourFallbackFollowsAnchorStateAndYieldsToTeamBits()
    {
        // ---- (1a) P1 production action-0x0F path: clear team bits + anchor +0x38 == 0 -> P1 word ----
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        uint p1Word = unchecked((uint)scene.PlayerUnit!.RecordId) | 0x8000u;
        Assert.Equal(0x800Cu, p1Word);

        short p1AnchorScale = walker.FrameBounds![walker.InstanceFrame][6];
        var record = weapons.SpawnFactory!.Resolve(1, 0xAA)!;
        short rawWidth = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(record.Payload.AsSpan(0x4C));
        short builtWidth = SpawnTableFactory.BuildNodeWidth(rawWidth, p1AnchorScale);
        var p1BandProbe = new BlastProbe(970, walker.X + (builtWidth << 4) + 0x100, walker.Z, y: walker.Y,
            flags: LiveEntity.AlwaysActiveFlag);
        scene.Entities!.Spawn(p1BandProbe);

        LevelScene.GroundMarkerCall? frame2Call = null;
        for (int frame = 0; frame < 6 && frame2Call is null; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1,
                frame == 0 ? WeaponInput.PrimaryMask : 0u, AnalogPad.Digital);
            var match = scene.LastGroundMarkerCalls.Where(c => c.Column == 0xAA).ToArray();
            if (match.Length > 0)
                frame2Call = Assert.Single(match);
        }
        Assert.NotNull(frame2Call);
        Assert.Equal(1, frame2Call!.Value.Row);
        Assert.Equal(0x12C, frame2Call.Value.Strength);
        Assert.Equal(p1Word, frame2Call.Value.SourceWord);

        var p1Hit = Assert.Single(p1BandProbe.AreaHits);
        Assert.Equal(p1Word, p1Hit.SourceWord);
        Assert.Same(scene.PlayerUnit, p1Hit.Source);

        // ---- (2a) Same live P1 action-0x0F marker after owner retires -> gSyncAttachedNodes sets +0x38 = 1 -> word 0 ----
        // Place probe at frame2Call.Radius: strictly outside frame 2's band and inside frame 6's band
        // (frame 6 DeadZone = frame2Call.Radius - (bonus << 4) < frame2Call.Radius < frame 6 Radius).
        var p1DetachedProbe = new BlastProbe(971, walker.X + frame2Call.Value.Radius, walker.Z, y: walker.Y,
            flags: LiveEntity.AlwaysActiveFlag);
        scene.Entities.Spawn(p1DetachedProbe);

        Assert.Equal(1, scene.PlayerUnit.Retire());
        Assert.True(scene.PlayerUnit.Dead);

        LevelScene.GroundMarkerCall? detachedCall = null;
        for (int frame = 0; frame < 6 && detachedCall is null; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var match = scene.LastGroundMarkerCalls.Where(c => c.Column == 0xAA).ToArray();
            if (match.Length > 0)
                detachedCall = Assert.Single(match);
        }
        Assert.NotNull(detachedCall);
        Assert.Equal(0u, detachedCall!.Value.SourceWord);

        var detachedHit = Assert.Single(p1DetachedProbe.AreaHits);
        Assert.Equal(0u, detachedHit.SourceWord);
        Assert.Null(detachedHit.Source);

        // Once gSyncAttachedNodes.c:170 sets anchor +0x38 = 1, it stays 1 even after the player
        // finishes the respawn countdown and comes back alive (gRespawnPlayerEntity.c:127).
        scene.PlayerUnit.RespawnTimer318 = 1;
        LevelScene.GroundMarkerCall? postRespawnCall = null;
        for (int frame = 0; frame < 6 && postRespawnCall is null; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (frame == 0) Assert.False(scene.PlayerUnit.Dead);
            var match = scene.LastGroundMarkerCalls.Where(c => c.Column == 0xAA).ToArray();
            if (match.Length > 0)
                postRespawnCall = Assert.Single(match);
        }
        Assert.NotNull(postRespawnCall);
        Assert.Equal(0u, postRespawnCall!.Value.SourceWord);

        // ---- (1b) P2 production action-0x0F path: clear team bits + anchor +0x38 == 0 -> P2 word (distinct from P1) ----
        var flow2 = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene2 = flow2.Level!;
        var p2Weapons = scene2.SecondWeapons!;
        var p2Body = scene2.SecondPlayer!;
        p2Weapons.Equip(new byte[] { 0x23, 1, 0 });
        uint p2Word = unchecked((uint)scene2.SecondPlayerUnit!.RecordId) | 0x8000u;
        Assert.Equal(0x8010u, p2Word);
        Assert.NotEqual(p1Word, p2Word);

        short p2AnchorScale = p2Body.FrameBounds![p2Body.InstanceFrame][6];
        short p2BuiltWidth = SpawnTableFactory.BuildNodeWidth(rawWidth, p2AnchorScale);
        var p2BandProbe = new BlastProbe(972, p2Body.X + (p2BuiltWidth << 4) + 0x100, p2Body.Z, y: p2Body.Y,
            flags: LiveEntity.AlwaysActiveFlag);
        scene2.Entities!.Spawn(p2BandProbe);

        LevelScene.GroundMarkerCall? p2Call = null;
        for (int frame = 0; frame < 6 && p2Call is null; frame++)
        {
            scene2.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital,
                frame == 0 ? WeaponInput.PrimaryMask : 0u, AnalogPad.Digital);
            var match = scene2.LastGroundMarkerCalls.Where(c => c.Column == 0xAA).ToArray();
            if (match.Length > 0)
                p2Call = Assert.Single(match);
        }
        Assert.NotNull(p2Call);
        Assert.Equal(p2Word, p2Call!.Value.SourceWord);

        var p2Hit = Assert.Single(p2BandProbe.AreaHits);
        Assert.Equal(p2Word, p2Hit.SourceWord);
        Assert.Same(scene2.SecondPlayerUnit, p2Hit.Source);

        // ---- (2b) Source-less anchor (gCreateModelNode.c:185-212, +0x38 = 1 at spawn) + clear team bits -> word 0 ----
        var flow3 = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene3 = flow3.Level!;
        var body3 = scene3.Walker!;
        scene3.AddCellEventNode(0xAA, body3.X, body3.Y, body3.Z, builtWidth, teamFlags: 0, linkOwner: null);
        // ---- (3) Team bits set (0x08 / 0x10) keep team colour even when a live +0x38 == 0 link points at the other player ----
        scene3.AddCellEventNode(0xAA, body3.X, body3.Y, body3.Z, builtWidth, teamFlags: 0x08,
            linkOwner: scene3.SecondPlayerUnit);
        scene3.AddCellEventNode(0xAA, body3.X, body3.Y, body3.Z, builtWidth, teamFlags: 0x10,
            linkOwner: scene3.PlayerUnit);

        LevelScene.GroundMarkerCall[]? precedenceCalls = null;
        for (int frame = 0; frame < 6 && precedenceCalls is null; frame++)
        {
            scene3.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            var match = scene3.LastGroundMarkerCalls.Where(c => c.Column == 0xAA).ToArray();
            if (match.Length > 0)
                precedenceCalls = match;
        }
        Assert.NotNull(precedenceCalls);
        Assert.Equal(3, precedenceCalls!.Length);
        Assert.Equal(new[] { 0u, p1Word, p2Word }, precedenceCalls.Select(c => c.SourceWord).ToArray());
    }
}
