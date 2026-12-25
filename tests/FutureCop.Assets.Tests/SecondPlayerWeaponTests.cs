using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 258: the second player's own weapon state block. gRunEntityWorldTick steps every entry of
/// D_8009FA58 in list order and each entity's func_800588D4 runs its own gWeaponSlotInput
/// (gUpdatePlayerEntity.c:290), which reads the slot ids, reload timers, counters and cycles of that
/// entity's <c>+0xAC</c> control block (gWeaponSlotInput.c:60-64, gWeaponSlotUpdate.c:145) and hands
/// the firing entity to the fire dispatch and to the beam update of its own slots
/// (gWeaponSlotUpdate.c:190-195). Player 2 is D_8009FA58[1] with <c>+0xC1 == 1</c>, so its fire cue
/// (gWeaponFireDispatch.c:163) and its empty/low-ammo cues 0x0D/0x0E (gWeaponSlotUpdate.c:181/:186)
/// carry P2's entity as the owner and the split origin mix pans them hard right at 0x7F
/// (gComputeSpatialSoundAttenuation.c:69-87).
/// <para>
/// The cue tests drive the live MenuFlow host path into a real 2 Player Competitive session
/// (gSelectPrecinctAssault2P, gGameSession +0x0C == 2): the split frame runs both player updates and
/// <see cref="MenuFlow.WeaponSoundTriggered"/> plays through <see cref="LevelScene.PlayWeaponSound"/>
/// - the HandleWeaponSound boundary of the desktop and Tizen hosts - into the level mixer, whose play
/// log records the resolved pan. The contact test drives the same CONFT mission through the split
/// frame driver, so P2's shot is delivered by the region pass of
/// <see cref="LevelScene.DeliverShotContact"/> like player 1's.
/// </para>
/// </summary>
public sealed class SecondPlayerWeaponTests
{
    private const uint Down = 116, Enter = 36, PlayerTwoReady = 43;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>
    /// The shipped two-player entry of the front end: main menu -> Precinct Assault 2P -> both players
    /// ready -> split hub -> zone list -> CONFT two-player loadout (Loadout2P) -> scene.
    /// gSelectPrecinctAssault2P sets gGameSession +0x0C == 2 and +0x10 == 1, which is what makes
    /// MenuFlow enable the level's second player entity and the session hand it a real loadout.
    /// </summary>
    private static MenuFlow StartCompetitiveConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);              // gSelectPrecinctAssault2P
        flow.HandleKey(Enter);              // P1 ready
        flow.HandleKey(PlayerTwoReady);     // P2 ready -> split hub
        flow.HandleKey(Enter);              // zone list
        flow.HandleKey(Enter);              // loadout (CONFT, Loadout2P)
        flow.HandleKey(Enter);              // P1 confirms its three slots
        flow.HandleKey(PlayerTwoReady);     // P2 confirms -> scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>
    /// The split-session wiring of the desktop host (tools/FcMainMenu/Program.cs): the level mixer is
    /// the scene's SfxMixer and WeaponSoundTriggered plays through the shared HandleWeaponSound
    /// boundary. The frame before the test's frame brings both bodies up and the mixer into the
    /// two-listener mode (gRunGameFrameLoop.c:161-184, D_8009F734 == 2).
    /// </summary>
    private static MenuFlow StartFiringCompetitiveLevel(out SoundMixer mixer, List<WeaponSoundEvent> events)
    {
        var flow = StartCompetitiveConftLevel();
        var levelMixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
        mixer = levelMixer;
        flow.Level.SfxMixer = levelMixer;
        flow.WeaponSoundTriggered += ev =>
        {
            events.Add(ev);
            LevelScene.PlayWeaponSound(levelMixer, ev);
        };
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(2, mixer.SoundSpatialMode);
        Assert.True(mixer.StereoSoundMode);
        Assert.Equal((byte)0, flow.Level.PlayerUnit!.SlotC1);        // info +0xC1 of D_8009FA58[0]
        Assert.Equal((byte)1, flow.Level.SecondPlayerUnit!.SlotC1);  // info +0xC1 of D_8009FA58[1]
        return flow;
    }

    private static SoundMixer.SoundPlay SingleCue(SoundMixer mixer, int before, int id) =>
        Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == id);

    private static void AssertOriginMix(SoundMixer mixer, SoundMixer.SoundPlay play, int pan)
    {
        Assert.True(play.Started, "the cue did not reach a mixer voice");
        Assert.Equal(pan, play.Pan);
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(mixer.MusicVolume, play.Volume); // full D_8009F330 word, no attenuation
    }

    /// <summary>
    /// gWeaponSlotInput.c:76-78 fires slot 1 while Cross is held, and gWeaponFireDispatch.c:163 plays
    /// that slot's def+0x1C cue with <c>owner</c> - here the second player's entity - so the split
    /// origin mix pans it by P2's +0xC1 byte 1 (0x7F). The shot is an entry of P2's own block, and
    /// player 1's block stays empty because its own word held no button.
    /// </summary>
    [RetailFact]
    public void SecondPlayerFireCueCarriesItsOwnOwnerAndPansHardRight()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var second = level.SecondWeapons!;
        var secondFireCue = second.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        Assert.NotEqual(0, secondFireCue);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Cross);

        AssertOriginMix(mixer, SingleCue(mixer, before, secondFireCue), SpatialSound.MaxPan);
        var ev = Assert.Single(events, e => e.Kind == WeaponSoundKind.OneShot && e.SoundId == secondFireCue);
        Assert.Same(level.SecondPlayerUnit, ev.Owner);
        // Two separate per-entity blocks: the shot landed in P2's list only.
        Assert.Single(second.Shots);
        Assert.NotSame(level.Weapons!.Slots, second.Slots);
        Assert.Empty(level.Weapons.Shots);
    }

    /// <summary>
    /// Both players fire their own slot 1 in one split frame. gRunEntityWorldTick runs P1's
    /// func_800588D4 before P2's, so the frame logs both fire cues in that order - P1's at pan 0 and
    /// P2's at pan 0x7F - and each shot sits in its own block.
    /// </summary>
    [RetailFact]
    public void BothPlayersFireInOneSplitFrameAndEachCuePansByItsOwnOwner()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var firstCue = level.Weapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        var secondCue = level.SecondWeapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        Assert.NotEqual(0, firstCue);
        Assert.NotEqual(0, secondCue);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.Cross, AnalogPad.Digital, PadButtons.Cross);

        var plays = mixer.RecentPlays.Skip(before)
            .Where(p => p.Kind == SoundMixer.SoundPlayKind.Effect && (p.Id == firstCue || p.Id == secondCue))
            .ToArray();
        Assert.Equal(2, plays.Length);
        AssertOriginMix(mixer, plays[0], 0);
        AssertOriginMix(mixer, plays[1], SpatialSound.MaxPan);
        var cues = events.Where(e => e.Kind == WeaponSoundKind.OneShot
            && (e.SoundId == firstCue || e.SoundId == secondCue)).ToArray();
        Assert.Equal(2, cues.Length);
        Assert.Same(level.PlayerUnit, cues[0].Owner);            // P1 first, list order of D_8009FA58
        Assert.Same(level.SecondPlayerUnit, cues[1].Owner);
        Assert.Single(level.Weapons.Shots);
        Assert.Single(level.SecondWeapons.Shots);
    }

    /// <summary>
    /// gWeaponSlotUpdate.c:180-182: an empty counter plays 0x0D with the firing entity as the owner and
    /// returns before the dispatch, so the frame of P2's spent slot 1 carries the empty-ammo cue of P2
    /// at pan 0x7F and no shot at all.
    /// </summary>
    [RetailFact]
    public void SecondPlayerEmptyAmmoCuePansHardRightOfTheSplitMix()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var second = level.SecondWeapons!;
        second.Slots.Timers[WeaponSlots.SecondarySlot] = 0;
        second.Slots.Ammo[WeaponSlots.SecondarySlot] = 0;
        second.Slots.Reserve[WeaponSlots.SecondarySlot] = 0;
        var secondFireCue = second.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Cross);

        AssertOriginMix(mixer, SingleCue(mixer, before, LevelWeapons.EmptyAmmoSoundId), SpatialSound.MaxPan);
        var ev = Assert.Single(events, e => e.SoundId == LevelWeapons.EmptyAmmoSoundId);
        Assert.Same(level.SecondPlayerUnit, ev.Owner);
        Assert.Empty(second.Shots);
        Assert.DoesNotContain(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == secondFireCue);   // :182 returns first
    }

    /// <summary>
    /// The low-ammo warning of gWeaponSlotUpdate.c:185-187 plays 0x0E with the firing entity and then
    /// falls through to the dispatch, so P2's frame carries both cues of that slot with P2's owner at
    /// pan 0x7F.
    /// </summary>
    [RetailFact]
    public void SecondPlayerLowAmmoCueAndFireCueBothCarryTheSecondPlayer()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var second = flow.Level!.SecondWeapons!;
        second.Slots.Timers[WeaponSlots.SecondarySlot] = 0;
        second.Slots.Ammo[WeaponSlots.SecondarySlot] = 5;
        second.Slots.Reserve[WeaponSlots.SecondarySlot] = 0;
        var secondFireCue = second.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Cross);

        AssertOriginMix(mixer, SingleCue(mixer, before, LevelWeapons.LowAmmoSoundId), SpatialSound.MaxPan);
        AssertOriginMix(mixer, SingleCue(mixer, before, secondFireCue), SpatialSound.MaxPan);
        var low = Assert.Single(events, e => e.SoundId == LevelWeapons.LowAmmoSoundId);
        Assert.Same(flow.Level.SecondPlayerUnit, low.Owner);
        Assert.Single(second.Shots);
    }

    /// <summary>
    /// The shot itself, on the shipped CONFT mission through the split frame driver: P2's own word
    /// fires its own slot 1 into its own block, and the next frame's region pass (func_80026D5C, the
    /// <see cref="LevelScene.DeliverShotContact"/> walk of 800620D8.c:99-100) delivers the pair of
    /// P2's projectile - the same path player 1's shots take. The projectile is sampled onto the
    /// outpost's own model box so the contact does not depend on the flight landing there by chance,
    /// exactly like the player-1 contact test of <see cref="LevelSceneGapTests"/>.
    /// </summary>
    /// <remarks>
    /// Outpost entity id 61 carries one linked child part (type 0x11) at the same model, and both are
    /// candidates of the pair walk: the child forwards its message 11 to the outpost
    /// (gHandleType11EntityMessages.c:86-87, 8002DEA8.c:84-90), so one contact of a 25-damage word
    /// lands 50 on the outpost's health - the linked-prop behaviour, not a double hit.
    /// </remarks>
    [ConftFact]
    public void SecondPlayerShotReachesTheRegionPassContact()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableObjectives();
        scene.EnableSecondPlayer();
        var second = scene.SecondWeapons!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 61);
        int health = outpost.Health;

        // P2's own translated word (func_800576A8) of this frame: Cross fires its slot 1
        // (gWeaponSlotInput.c:76-78). Player 1 holds nothing, so its block never fires.
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital,
            WeaponInput.SecondaryMask, AnalogPad.Digital);

        var shot = Assert.Single(second.Shots);
        Assert.Empty(scene.Weapons!.Shots);
        int perHit = shot.Definition.ObjWord00;

        var outpostCoord = outpost.Coord!.Value;
        var box = scene.ModelById(outpost.ModelId)!.FrameBounds[0];
        shot.Position[0] = outpost.X + (box[0] << 4);
        shot.Position[1] = outpost.Y + (box[1] << 4);
        shot.Position[2] = outpost.Z + ((box[2] + box[5] / 2) << 4);
        var shotCoord = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model,
            basis: ShotMotion.FlightBasis(shot.Direction));
        Assert.True(EntityPairCollision.ReachesPartTest(outpostCoord, shotCoord),
            $"Expected the projectile box to reach the outpost: {outpostCoord} vs {shotCoord}.");

        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Empty(second.Shots);                       // the contact took the shot out of the frame
        Assert.Equal(health - 2 * perHit, outpost.Health);
        Assert.Empty(scene.Weapons.Shots);
    }

    /// <summary>
    /// The aim of a shot follows the firing entity's own control block. gUpdatePlayerEntity.c:276-278
    /// runs gAcquirePlayerLockOnTarget for every entry of D_8009FA58 while its <c>+0x6C</c> is clear,
    /// and gWeaponFireDispatch.c:143-151 reads that entity's target as posB - so a lock player 1 does
    /// not have is still player 2's aim. P2 stands 0x8000 behind player 1 and faces it, while player 1
    /// faces away, out of its own acquire cone: P2's block locks the opposing player-1 entity
    /// (gFindNearestOpposingEntity.c:65-90 walks D_800A8F90 with no type filter; P1 is team 1, P2 team
    /// 2) and resolves P1's +0x5C centre, and player 1's block stays empty.
    /// </summary>
    /// <remarks>
    /// Reconciled for todo 127: this row used to park P2 on the Sky Captain's lane. The Captain's
    /// record is team 2 like P2's (CONFT type-0x25 records 287/295-297 and actor 16 all carry team 2),
    /// and gAcquirePlayerLockOnTarget.c:60 searches with the acting entity as source, whose own +0x18
    /// gFindNearestOpposingEntity.c:67-69 compares - so P2 never locks the Captain
    /// (<see cref="SecondPlayerDoesNotLockItsOwnTeamsSkyCaptain"/>). The old pass came from the
    /// search using player 1's team for P2.
    /// </remarks>
    [ConftFact]
    public void SecondPlayerAimsThroughItsOwnLockBlock()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        var p1 = scene.Walker!;
        var p2 = scene.SecondPlayer!;
        int x = p1.X - (int)(((long)p1.AxisX * 0x8000) >> 16);
        int z = p1.Z - (int)(((long)p1.AxisZ * 0x8000) >> 16);
        p2.X = x;
        p2.Y = MechGround.Probe(scene.Map, new Vec3(x, p1.Y, z)).Height;
        p2.Z = z;
        (p2.Angle, p2.AxisX, p2.AxisY, p2.AxisZ) = (p1.Angle, p1.AxisX, p1.AxisY, p1.AxisZ);

        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Null(scene.Weapons!.LockedTarget!.Invoke());          // player 1 faces away from P2
        Assert.Same(scene.PlayerUnit, scene.SecondWeapons!.LockedEntity!.Invoke());
        var aim = Assert.NotNull(scene.SecondWeapons.LockedTarget!.Invoke());
        // Player 1's own +0x5C centre, the instance coordinate of its body (EntityAimPoint).
        Assert.InRange(Math.Abs(aim.X - p1.X), 0, 0x2000);
        Assert.InRange(Math.Abs(aim.Z - p1.Z), 0, 0x2000);
        Assert.NotEqual(0, aim.Radius);
    }

    /// <summary>
    /// gAcquirePlayerLockOnTarget.c:60 hands the acting player entity to gFindNearestOpposingEntity as
    /// the source, and :67-69 skips every candidate whose +0x18 equals the source's. P2's record
    /// (CONFT actor 16) is team 2 like the Sky Captain's, so P2 parked on the Captain's lane, inside
    /// the 0x18000 box and the 0xF9EE cone, takes no lock; player 1 (team 1) parked on the same spot
    /// takes the Captain. The port brings the Captain in through the solo request walk, so the scene
    /// warms it up in solo frames before P2 is attached; the team test of the search is what this row
    /// pins, not a claim that a shipped 2P session spawns the Captain.
    /// </summary>
    [ConftFact]
    public void SecondPlayerDoesNotLockItsOwnTeamsSkyCaptain()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        // The Captain's arrival of the shipped mission (LockedBeamBranchTests warmup).
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        for (int frame = 0; frame < 166; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        scene.EnableSecondPlayer();
        var records = MissionEntities.Load(new MisFile(scene.MissionPath));
        Assert.Equal(1, records.Single(r => r.Type == 1 && r.Id == scene.Actor.Id).Team);
        Assert.Equal(2, records.Single(r => r.Type == 1 && r.Id == scene.SecondActor!.Id).Team);
        Assert.Equal(2, scene.SkyCaptain.Team);
        Assert.Equal(1, scene.PlayerUnit!.Team);
        Assert.Equal(2, scene.SecondPlayerUnit!.Team);
        var (gx, gz) = captain.GroundPosition;
        int x = gx - 0x6000;
        int y = MechGround.Probe(scene.Map, new Vec3(x, captain.PairCoord!.Value.Y, gz)).Height;
        void Park(MechBody body)
        {
            (body.X, body.Y, body.Z) = (x, y, gz);
            body.Angle = 0x400;
            body.AxisX = 0x10000;
            body.AxisY = body.AxisZ = 0;
        }

        var p2 = scene.SecondPlayer!;
        Park(p2);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Null(scene.SecondWeapons!.LockedEntity!.Invoke());
        Assert.Null(scene.SecondWeapons.LockedTarget!.Invoke());

        // Player 1 on the same spot (P2 moved out of its way and range) locks the Captain: the
        // range and cone admit it, only the team byte kept P2 off.
        (p2.X, p2.Z) = (x - 0x30000, gz - 0x30000);
        Park(scene.Walker!);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Same(captain, scene.Weapons!.LockedEntity!.Invoke());
        Assert.Null(scene.SecondWeapons.LockedEntity!.Invoke());
    }

    /// <summary>
    /// The second block is wired like player 1's: the level map clips its beams, the entity world
    /// receives their hits and the dome table of the mission is shared by both control blocks
    /// (gInitEffectPools.c:47 keys D_800A22F0 by the owner block). Without that wiring a P2 fire would
    /// emit its cue and leave the beam unclipped and undelivered.
    /// </summary>
    [ConftFact]
    public void SecondPlayerWeaponBlockIsWiredToTheSameLevelServices()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        var second = scene.SecondWeapons!;
        Assert.NotSame(scene.Weapons!.Slots, second.Slots);
        Assert.Equal(1, second.Slots.Port);              // control +0xC1 of D_8009FA58[1]
        Assert.Same(scene.DomePool, second.DomePool);
        Assert.Same(scene.Map, second.BeamGroundMap);
        Assert.Same(scene.Entities, second.BeamHitWorld);
        // Todo 127: the block carries the second player's OWN source word and team byte - both
        // spawners take them from the firing entity itself (gSpawnDirectShot.c:73,76,
        // gSpawnStaticProjectile.c:114,119: args.flags = ent->unk14 | 0x8000, args.unk1C =
        // ent->unk18). The old row pinned player 1's words here, which is the bug this todo closes.
        Assert.Equal(unchecked((uint)scene.SecondActor!.Id) | 0x8000, second.BeamSourceWord);
        Assert.Equal(scene.SecondPlayerUnit!.Team, second.OwnerTeam);
        Assert.Equal(scene.PlayerUnit!.Team, scene.Weapons!.OwnerTeam);
        // The resupply state of that player refills the very counters its slots fire from.
        Assert.NotNull(scene.Pickups!.Players[1]);
        Assert.Same(second.Slots, scene.Pickups.Players[1]!.Slots);
    }

    /// <summary>
    /// Todo 127 residual, now closed: the kind-15 proximity test of gStepProjectileMotion.c:168-207
    /// reads the owner's own +0x18 team byte (s1 = owner->unk18 at :175, the same-team skip at
    /// :182), and the projectile's owner is the firing entity (gSpawnStaticProjectile.c:137
    /// args.unk44 = ent -> gInitKind15Projectile.c:131 dest->unkC8 = p->unk44). P2's block must
    /// therefore carry P2's own team, so P2's static lob (registry id 0x22, action 5,
    /// gWeaponFireDispatch.c:256-258) skips a candidate of P2's own team and takes the contact
    /// writes of :196-203 on an opposing-team one. The shot flies through the production split
    /// frame (AdvanceSplitFrame with P2's own pad word firing P2's own block); only the two
    /// candidates are fixtures, exactly as in Kind15ProximityTests. With player 1's team left in
    /// P2's block the two rows invert: the own-team candidate takes the contact and the opposing
    /// one is skipped.
    /// </summary>
    [ConftFact]
    public void SecondPlayerKind15ProximitySkipsItsOwnTeamAndHitsTheOpposingOne()
    {
        var probe = NewProximitySplitScene(out var probeSecond);
        var free = FireSecondPlayerLob(probe, probeSecond);
        var spawn = free[0];
        int p2Team = probe.SecondPlayerUnit!.Team;
        int p1Team = probe.PlayerUnit!.Team;
        Assert.NotEqual(p1Team, p2Team);

        // P2's own team byte: :182 skips the candidate, so the flight is the untouched probe
        // flight. The retirement blast of that flight can still scorch the column, so the
        // flight - not the candidate's health - is the discriminator, as in Kind15ProximityTests.
        var own = NewProximitySplitScene(out var ownSecond);
        own.Entities!.Spawn(ProximityObjective(9401, CandidateBelow(spawn), p2Team));
        Assert.Equal(free, FireSecondPlayerLob(own, ownSecond));

        // The opposing team byte takes the contact of :196-203 on the first motion frame, with
        // the shot still at the launch point: the velocity write of :197 (velocity.y = -0x8000)
        // steps the shot down against the free fall, and the retirement blast reaches the
        // candidate.
        var hostile = NewProximitySplitScene(out var hostileSecond);
        var other = ProximityObjective(9402, CandidateBelow(spawn), p1Team);
        hostile.Entities!.Spawn(other);
        var contact = FireSecondPlayerLob(hostile, hostileSecond);
        Assert.Equal(spawn, contact[0]);
        Assert.NotEqual(free[1], contact[1]);
        Assert.True(other.Health < 500, "the retirement blast did not reach the opposing candidate");
    }

    /// <summary>
    /// The split scene of the kind-15 rows: P2 stands in the open lane east of outpost 113 facing
    /// +x (the lane Kind15ProximityTests uses for player 1), so the static lob falls down one
    /// clean column. The lock hook is cleared because these rows pin the proximity team test,
    /// not the lock aim.
    /// </summary>
    private static LevelScene NewProximitySplitScene(out LevelWeapons second)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableObjectives();
        scene.EnableSecondPlayer();
        second = scene.SecondWeapons!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var p2 = scene.SecondPlayer!;
        p2.X = outpost.X;
        p2.Z = outpost.Z - 0xE000;
        p2.Y = outpost.Y;
        p2.Angle = 0x400;
        p2.AxisX = 0x10000;
        p2.AxisY = 0;
        p2.AxisZ = 0;
        second.LockedTarget = () => null;
        return scene;
    }

    /// <summary>
    /// Fires P2's slot 0 (registry id 0x22 equipped) through the split frame's own pad word and
    /// flies the shot to retirement, returning the position it holds at the start of every frame
    /// plus the position it retires at.
    /// </summary>
    private static List<(int X, int Y, int Z)> FireSecondPlayerLob(LevelScene scene, LevelWeapons second)
    {
        second.Equip(new byte[] { 0x22, 1, 0 });
        Shot? shot = null;
        for (int i = 0; i < 6 && shot is null; i++)
        {
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital,
                WeaponInput.PrimaryMask, AnalogPad.Digital);
            shot = second.Shots.FirstOrDefault();
        }
        Assert.NotNull(shot);
        var positions = new List<(int X, int Y, int Z)>();
        while (second.Shots.Contains(shot) && positions.Count < 400)
        {
            positions.Add((shot.X, shot.Y, shot.Z));
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        }
        positions.Add((shot.X, shot.Y, shot.Z));
        return positions;
    }

    /// <summary>
    /// Where the fixtures put their candidate: 0x4E20 below the launch point, inside the combined
    /// radius of :190-195 (the delta counts 381 against the 1024 of the shipped 0x400 + 0x400
    /// pair) while the vertical slab of the region-pass pair test rejects the same offset, so
    /// only the proximity stage can take the shot (Kind15ProximityTests.CandidateOf).
    /// </summary>
    private static (int X, int Y, int Z) CandidateBelow((int X, int Y, int Z) spawn) =>
        (spawn.X, spawn.Y - 0x4E20, spawn.Z);

    /// <summary>
    /// A type-0x24 outpost as the candidate, as in Kind15ProximityTests: it carries the team byte
    /// +0x18 the mover reads (:182) and a radius-only coordinate, so the region-pass pair test
    /// cannot take the shot first (gTestEntityPairCollision.c:92/94 reject a zero width and
    /// height). Its +0x24 bit 0 is cleared because the mover's :183 skips bit-0 entities.
    /// </summary>
    private static CaptureObjective ProximityObjective(int id, (int X, int Y, int Z) at, int team)
    {
        var objective = new CaptureObjective(id, at.X, at.Y, at.Z, 0x7E, 0x7D, 0, 0, 0, 0, 0,
            team: team, flags: 1, health: 500)
        {
            Coord = new CollisionCoord(at.X, at.Y, at.Z, 0x400, 0, 0),
        };
        objective.Flags &= ~1u;
        return objective;
    }
}
