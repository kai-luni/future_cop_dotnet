using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 225: the non-positional cues that carry a player entity as their owner reach the origin mix
/// of gComputeSpatialSoundAttenuation (func_800458E8) with that entity, so a split frame pans them
/// by the owner's <c>+0xC1</c> byte: mode 0 hard left, mode 1 hard right, anything else centre
/// (<c>gComputeSpatialSoundAttenuation.c:69-87</c>).
/// </summary>
/// <remarks>
/// <para>
/// 1. The creation sound of a player-relative spawn type. gSpawnObjectFromTable.c:451/:453/:468
/// pass <c>gPlayerEntities</c> / <c>gPlayerEntity2</c> itself as the second argument of
/// gPlayNonpositionalSoundEffect, and gPlayNonpositionalSoundEffect.c:37-47 forwards it unchanged to
/// gPlaySpatialSoundBankSlot's entity argument, which func_800458E8 reads as <c>extra</c>
/// (gPlaySpatialSoundBankSlot.c:79-85). In the port the slot that Emit selected is that entity
/// (<see cref="LevelScene.PlayerUnit"/> / <see cref="LevelScene.SecondPlayerUnit"/>).
/// </para>
/// <para>
/// 2. The refused-transform cue 0x2A of gUpdatePlayerFormAndMotion.c:182, which forwards the
/// transforming player object (<c>obj</c>, the entity func_80055988 drives) as the owner.
/// </para>
/// <para>
/// 3. The gauge edge cue of gPlayGaugeEdgeSound.c:46, which forwards the record's <c>+0x13</c> byte
/// with <c>gPlayerEntities[object-&gt;side]</c> as the owner (the default template's byte is 0x0E);
/// this is the reachable 0x0E owner site, the weapon-slot one of gWeaponSlotUpdate.c:186 needs the
/// unported second-player weapon path (docs/todo/258).
/// </para>
/// <para>
/// Retail's two-listener origin mix only reads the owner in D_8009F734 == 2 frames with D_8009F730
/// set, which is what <see cref="LevelScene.AdvanceSplitFrame"/> publishes
/// (gRunGameFrameLoop.c:161-184); every ownerless cue keeps the centre pan.
/// </para>
/// </remarks>
public sealed class OwnerCueSplitPanTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static LevelScene StartSplitScene(out SoundMixer mixer)
    {
        string mission = Conft;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.Equal(2, mixer.SoundSpatialMode);   // gRunGameFrameLoop.c:161-184, D_8009F734 == 2
        Assert.True(mixer.StereoSoundMode);        // D_8009F730 from gInitSoundState (func_80044F8C)
        return scene;
    }

    private static void StepSplit(LevelScene scene, uint flags, uint secondFlags) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, flags, AnalogPad.Digital,
            secondFlags, AnalogPad.Digital);

    private static SoundMixer.SoundPlay SingleCue(SoundMixer mixer, int before, int id) =>
        Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == id);

    // ------------------------------------------------ gUpdatePlayerFormAndMotion.c:182 (0x2A)

    /// <summary>
    /// func_80055988:177-182 refuses the L1+R1 chord while state +0x146 is set and plays 0x2A with
    /// the transforming object as owner. Player 1 is entity 0 of D_8009FA58, so its +0xC1 mode byte
    /// is 0 and the origin mix pans the cue hard left.
    /// </summary>
    [ConftFact]
    public void PlayerOneRefusedTransformCuePansHardLeftOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var unit = Assert.IsType<PlayerUnit>(scene.PlayerUnit);
        Assert.Equal((byte)0, unit.SlotC1);          // info +0xC1 of D_8009FA58[0]
        var body = Assert.IsType<MechBody>(scene.Walker);
        body.Hazard = 1;                              // state +0x146
        int before = mixer.RecentPlays.Count;

        StepSplit(scene, MechPlayer.FormChord, secondFlags: 0);

        var play = SingleCue(mixer, before, MechPlayer.RefusedSound);
        Assert.True(play.Started, "the refused-transform cue did not reach a mixer voice");
        Assert.Equal(0, play.Pan);                    // mode 0, func_800458E8.c:96-98
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(mixer.MusicVolume, play.Volume); // full D_8009F330 word, no attenuation
        Assert.Equal((byte)0, body.Request);          // :182 plays the cue instead of a request
        Assert.Equal(0, body.Lock);
    }

    /// <summary>
    /// The same cue of the second player: func_80055988 runs for entity 1 of D_8009FA58, whose +0xC1
    /// byte is 1, so the origin mix pans it hard right.
    /// </summary>
    [ConftFact]
    public void PlayerTwoRefusedTransformCuePansHardRightOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var unit = Assert.IsType<PlayerUnit>(scene.SecondPlayerUnit);
        Assert.Equal((byte)1, unit.SlotC1);          // info +0xC1 of D_8009FA58[1]
        var body = Assert.IsType<MechBody>(scene.SecondPlayer);
        body.Hazard = 1;
        int before = mixer.RecentPlays.Count;

        // func_800588D4 of the second entity runs after the first one's (gRunEntityWorldTick:183);
        // P1 keeps a clean pad in this frame.
        StepSplit(scene, flags: 0, secondFlags: MechPlayer.FormChord);

        var play = SingleCue(mixer, before, MechPlayer.RefusedSound);
        Assert.True(play.Started, "the refused-transform cue did not reach a mixer voice");
        Assert.Equal(127, play.Pan);                  // mode 1, func_800458E8.c:99-101
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(mixer.MusicVolume, play.Volume);
        Assert.Equal((byte)0, body.Request);
    }

    // ------------------------------------------------ gSpawnObjectFromTable.c:449-471

    /// <summary>
    /// Player 1 fires weapon 0x12, whose gAttachPartEffect action spawns bank-1 column 0x64
    /// (<c>gWeaponFireDispatch.c:271-274</c>). Under retail loading that cell is the kind-0x57 record
    /// with soundId11 0 whose child 0x65 (kind 0x5C) carries soundId11 0x19 (the reassembly: the raw scan had
    /// bled the standalone-Cact kind-0x59 chain into row 1; <c>gParseCsfxChunks.c:60-62,115</c> scopes
    /// the Csfx row and standalone Cact installs at row 0, <c>gLoadActorChunk.c:121-144</c>). 0x65 is a
    /// player-relative type, so retail reaches gPlayNonpositionalSoundEffect with the nearer player
    /// entity as the owner (<c>gSpawnObjectFromTable.c:451</c>) and the split mix pans the cue by that
    /// entity's +0xC1 byte 0.
    /// </summary>
    [ConftFact]
    public void PlayerOneSpawnCreationCuePansHardLeftOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var weapons = Assert.IsType<LevelWeapons>(scene.Weapons);
        var factory = Assert.IsType<SpawnTableFactory>(weapons.SpawnFactory);
        var head = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x64));
        Assert.Equal((0x57, 0x65, 0), (head.Kind, head.ChildColumn, SpawnCreationSound.SoundIdOf(head.Payload)));
        Assert.Equal(0x19, SpawnCreationSound.SoundIdOf(factory.Resolve(1, 0x65)!.Payload));
        Assert.True(SpawnCreationSound.IsPlayerRelativeType(0x64)
            && SpawnCreationSound.IsPlayerRelativeType(0x65));
        weapons.Equip(new byte[] { 0x12, 1, 0 });
        int before = mixer.RecentPlays.Count;

        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, WeaponInput.PrimaryMask, AnalogPad.Digital,
            0, AnalogPad.Digital);

        Assert.Equal(0x64, Assert.Single(weapons.EffectSpawns).Column);
        var chain = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x19).ToArray();
        Assert.Equal(1, chain.Length);                // the child 0x65; the head's soundId11 is 0
        Assert.All(chain, play => Assert.True(play.Started, "the creation sound did not reach a mixer voice"));
        // It carries gPlayerEntities (D_8009FA58[0], +0xC1 == 0): hard left of the split mix.
        Assert.All(chain, play => Assert.Equal(0, play.Pan));
        Assert.All(chain, play => Assert.Equal((0, 0), (play.SourceX, play.SourceZ)));
    }

    /// <summary>
    /// The second-player arm of gSpawnObjectFromTable.c:449-455 is dead code: the
    /// <c>gPlayerEntity2</c> call at :453 (asm 0x8003F09C-0x8003F0AC) is reached only through
    /// <c>slt dist, dist2</c> true (0x8003F078), <c>slt 0x1FFFF, dist</c> true (0x8003F088) and
    /// <c>slt 0x1FFFF, dist2</c> false (0x8003F090), i.e. <c>dist2 &lt;= 0x1FFFF &lt; dist &lt; dist2</c>.
    /// So when the second player is the nearer one - the situation of a spawn the second player
    /// fires next to itself - retail plays no creation cue at all, not a cue panned by
    /// gPlayerEntity2's +0xC1 byte. The port's split frame only fires the first player's weapons, so
    /// this drives the real player-1 fire path (weapon 0x12, action 0x11, column 0x64 anchored at
    /// the muzzle, gAttachPartEffect.c:205-206) with the second player standing nearer to that
    /// anchor; :424-478 reads only the anchor and the two player positions, never the shooter.
    /// </summary>
    [ConftFact]
    public void SpawnCreationCueIsSilentWhenTheSecondPlayerIsNearerInTheSplitFrame()
    {
        // Probe scene: where the first fire puts the muzzle (the holder anchor of column 0x64).
        var probe = StartSplitScene(out _);
        var probeWeapons = Assert.IsType<LevelWeapons>(probe.Weapons);
        probeWeapons.Equip(new byte[] { 0x12, 1, 0 });
        probe.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, WeaponInput.PrimaryMask, AnalogPad.Digital,
            0, AnalogPad.Digital);
        var probeMuzzle = probeWeapons.LastMuzzle;

        var scene = StartSplitScene(out var mixer);
        var weapons = Assert.IsType<LevelWeapons>(scene.Weapons);
        weapons.Equip(new byte[] { 0x12, 1, 0 });
        var walker = Assert.IsType<MechBody>(scene.Walker);
        var second = Assert.IsType<MechBody>(scene.SecondPlayer);
        // Player 2 stands under the muzzle at player 1's height.
        second.X = probeMuzzle.X;
        second.Y = walker.Y;
        second.Z = probeMuzzle.Z;
        int before = mixer.RecentPlays.Count;

        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, WeaponInput.PrimaryMask, AnalogPad.Digital,
            0, AnalogPad.Digital);

        // The production spawn happened, at the anchor the distances below are measured from.
        Assert.Equal(0x64, Assert.Single(weapons.EffectSpawns).Column);
        var anchor = weapons.LastMuzzle;
        Assert.Equal(probeMuzzle, anchor);
        int dist = EnemyMath.ApproxVectorLength(new[]
            { anchor.X - scene.MechWorld.X, anchor.Y - scene.MechWorld.Y, anchor.Z - scene.MechWorld.Z });
        int dist2 = EnemyMath.ApproxVectorLength(new[]
            { anchor.X - second.X, anchor.Y - second.Y, anchor.Z - second.Z });
        Assert.True(dist2 < dist, $"player 2 is not nearer: dist={dist:X} dist2={dist2:X}");
        Assert.True(dist2 <= SpawnCreationSound.PlayerRange, $"player 2 is out of range: dist2={dist2:X}");

        // :449-455: dist < dist2 fails, so neither player is asked - no cue for column 0x64 or its
        // child 0x65 (a nearest-player reading would play 0x19 panned hard right here).
        Assert.DoesNotContain(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x19);
    }

    // ------------------------------------------------ gPlayGaugeEdgeSound.c:46 (0x0E of a damage edge)

    /// <summary>
    /// func_8005A154 (:46) forwards the gauge record's cue byte with
    /// <c>gPlayerEntities[object-&gt;side]</c> as the owner, so a damage edge of the second player
    /// reaches the origin mix with entity 1 of D_8009FA58 and pans hard right. Both players cross
    /// the limit of their gauge in the same split frame; the entity-step order of
    /// gRunEntityWorldTick (:183) runs player 1's func_800588D4 before the second one's, so the P1
    /// cue of the frame comes first.
    /// </summary>
    [ConftFact]
    public void SecondPlayerGaugeEdgeCuePansHardRightOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var p1 = Assert.IsType<PlayerUnit>(scene.PlayerUnit);
        var p2 = Assert.IsType<PlayerUnit>(scene.SecondPlayerUnit);
        Assert.Equal((byte)0, p1.SlotC1);             // info +0xC1 of D_8009FA58[0]
        Assert.Equal((byte)1, p2.SlotC1);             // info +0xC1 of D_8009FA58[1]
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        // The record's +0x13 cue byte of the default template is 0x0E (gPlayGaugeEdgeSound.c:46).
        Assert.Equal(GaugeEdgeState.DefaultSound, GaugeEdgeState.FromDefaultTemplate().Sound);
        int limit1 = p1.MaxHealth / 3;
        int limit2 = p2.MaxHealth / 3;
        p1.ApplyHit(p1.Health - limit1 + 1, 0);       // state 2 -> 1 of func_8005A190
        p2.Invulnerability326 = 0;
        p2.ApplyHit(p2.Health - limit2 + 1, 0);
        int before = mixer.RecentPlays.Count;

        StepSplit(scene, flags: 0, secondFlags: 0);

        Assert.Equal(1, scene.PlayerGaugeState);
        Assert.Equal(1, scene.SecondPlayerGaugeState);
        var plays = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == GaugeEdgeState.DefaultSound).ToArray();
        Assert.Equal(2, plays.Length);                // one damage edge per player entity
        Assert.All(plays, play => Assert.True(play.Started, "the gauge cue did not reach a mixer voice"));
        Assert.Equal(0, plays[0].Pan);                // player 1, +0xC1 == 0: hard left
        Assert.Equal(127, plays[1].Pan);              // player 2, +0xC1 == 1: hard right
        Assert.All(plays, play => Assert.Equal((0, 0), (play.SourceX, play.SourceZ)));
        Assert.All(plays, play => Assert.Equal(mixer.MusicVolume, play.Volume));
        var gaugeCues = cues.Where(c => c.Id == GaugeEdgeState.DefaultSound).ToArray();
        Assert.Equal(2, gaugeCues.Length);
        Assert.Same(p1, gaugeCues[0].Owner);
        Assert.Same(p2, gaugeCues[1].Owner);
    }

    // ------------------------------------------------ ownerless and positional cues

    /// <summary>
    /// The cues that carry no owner keep the centre mix (func_800458E8.c:96-101 falls back to 64),
    /// and a positional creation sound still reaches func_80047284's listener pan: only the
    /// owner-carrying non-positional paths changed.
    /// </summary>
    [ConftFact]
    public void OwnerlessNonPositionalCueStaysCentredAndAPositionalCueKeepsItsListenerPan()
    {
        var scene = StartSplitScene(out var mixer);
        var weapons = Assert.IsType<LevelWeapons>(scene.Weapons);
        // gPlayNonpositionalSoundEffect(id) without an entity argument: the anonymous path of
        // LevelScene.PlayPlayerOneShot, i.e. PlayEffect rather than PlayEffectForOwner.
        int before = mixer.RecentPlays.Count;
        mixer.PlayEffect(PlayerUnit.DeathSound);
        var anonymous = SingleCue(mixer, before, PlayerUnit.DeathSound);
        Assert.Equal(SpatialSound.CenterPan, anonymous.Pan);

        // The scene's own ownerless non-positional cue: gPlayPendingSessionSoundEffect
        // (func_80049260.c:34) calls func_80046C84(id, 0), so even in this split frame the origin
        // mix sees no entity and centres it (gComputeSpatialSoundAttenuation.c:70 needs extra != 0).
        before = mixer.RecentPlays.Count;
        scene.PlaySessionSfx(63);
        var session = SingleCue(mixer, before, 63);
        Assert.True(session.Started, "the session cue did not reach a mixer voice");
        Assert.Equal(SpatialSound.CenterPan, session.Pan);

        // Weapon 0x23 fires action 0x0F at bank-1 column 0xAA (kind 0x5C, soundId11 0x40), which is
        // not a player-relative type: the positional branch of gSpawnObjectFromTable.c:473-477.
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var walker = Assert.IsType<MechBody>(scene.Walker);
        var second = Assert.IsType<MechBody>(scene.SecondPlayer);
        // The two live listener records of the split frame (D_800A1920[0]/[1]).
        scene.SoundListener = () => (walker.X + 0x800, walker.Z, 0);
        scene.SecondSoundListener = () => (second.X, second.Z, 0);
        before = mixer.RecentPlays.Count;
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, WeaponInput.PrimaryMask, AnalogPad.Digital,
            0, AnalogPad.Digital);

        var positional = Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == 0x40);
        Assert.Equal((walker.X, walker.Z), (positional.SourceX, positional.SourceZ));
        // func_80047284 -> gPlaySpatialSoundBankSlot -> func_800458E8 case 2 + func_800460D4: the
        // source is mixed against both listeners, not panned by an owner byte.
        var mix = SpatialSound.ComputeAttenuation(walker.X, walker.Z, walker.X + 0x800, walker.Z,
            second.X, second.Z, mixer.MusicVolume);
        Assert.Equal(SpatialSound.ComputePan(mix, 0, 0, 2).Pan, positional.Pan);
    }

    // ------------------------------------------------ func_800471C4 loop starts (todo 258b)

    /// <summary>
    /// The shared hover-loop part of todo 258b: gTickHoverPhysics.c:234 starts the drive loop through
    /// gSetEntityLoopingSound(anim, o), which passes the emitting entity to func_80046E88 (asm
    /// 8004724C-80047258) - the same object argument the func_80047088 :87 start passes - so the
    /// (0, 0) origin mix pans the loop by the owner's +0xC1 byte
    /// (gComputeSpatialSoundAttenuation.c:69-87). Player 2 morphs to the hover form in a split frame
    /// while player 1 stays a silent walker; P2's drive loop keys on the retained D_800A1810[1]
    /// handle and mixes hard right (right-channel energy, exactly zero left).
    /// </summary>
    [ConftFact]
    public void SecondPlayerHoverLoopPansHardRightOfTheSplitMix()
    {
        var scene = StartSplitScene(out var mixer);
        var second = Assert.IsType<MechBody>(scene.SecondPlayer);
        // P2's own form chord (func_800588D4 runs per entity); P1 keeps a clean pad.
        StepSplit(scene, flags: 0, secondFlags: MechPlayer.FormChord);
        for (int i = 0; i < 60 && second.Lock != 0; i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.Equal(0, second.Lock);
        Assert.Equal(1, second.Form);
        // The hover tick selects the idle drive track and starts it on P2's own stream slot.
        var world = scene.WalkerWorld!;
        for (int i = 0; i < 10 && !world.StreamPlaying[1]; i++)
            StepSplit(scene, flags: 0, secondFlags: 0);
        Assert.True(world.StreamPlaying[1]);
        Assert.Equal(0x28, world.LoopingTracks[1]); // the idle drive track of gTickHoverPhysics

        var pcm = new short[8192];
        mixer.MixInto(pcm);
        long left = 0, right = 0;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            left += Math.Abs((int)pcm[i]);
            right += Math.Abs((int)pcm[i + 1]);
        }
        Assert.True(right > 0, "no audible right channel from P2's hover loop");
        Assert.Equal(0, left); // hard-right pan: the left gain is exactly zero
    }
}
