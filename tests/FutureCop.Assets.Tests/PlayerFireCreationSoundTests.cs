using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the creation sound (gSpawnObjectFromTable.c:424-478) of the objects the player's own
/// fire spawns through gSpawnTypeAtOwner at bank 1, with the creation gates and the child chain
/// that decide which objects exist. Each test starts the CONFT mission through the menu flow,
/// equips a shipped weapon, presses fire and reads what reached the scene's own
/// <see cref="LevelScene.SfxMixer"/>; no test step calls a sound producer or sets a sound id.
/// </summary>
public sealed class PlayerFireCreationSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static LevelScene StartMission(out SoundMixer mixer)
    {
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(Conft))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var scene = flow.Level!;
        mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        return scene;
    }

    private static void Fire(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, WeaponInput.PrimaryMask, AnalogPad.Digital);

    [ConftFact]
    public void AttachedPartEffectPlaysItsChainNonPositionallyForTheNearPlayer()
    {
        // Weapon 0x12 fires action 0x11, gAttachPartEffect (gWeaponFireDispatch.c:271-274), which
        // spawns def + 0x1B = column 0x64 at bank 1 (gAttachPartEffect.c:246-249 takes the row from
        // gGetEntitySpawnBank of the player owner, 1 for kind 0x12). Under retail loading CONFT's
        // bank-1 column 0x64 is the kind-0x57 emitter record with soundId11 0 - the raw scan had
        // bled the standalone-Cact kind-0x59 record into row 1, while gParseCsfxChunks.c:60-62,115
        // scopes the Csfx row and gLoadActorChunk.c:121-144 installs standalone Cact at row 0. Its
        // child 0x65 (+0x15, kind 0x5C) carries soundId11 0x19 and is a player-relative type
        // (0x64..0x76, gSpawnObjectFromTable.c:430), so the child plays non-positionally
        // (gPlayNonpositionalSoundEffect) for the player within 0x1FFFF; the head's zero soundId11
        // plays nothing (:424).
        var scene = StartMission(out var mixer);
        var weapons = scene.Weapons!;
        var factory = Assert.IsType<SpawnTableFactory>(weapons.SpawnFactory);
        var head = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x64));
        Assert.Equal((0x57, 0x65, 0), (head.Kind, head.ChildColumn, SpawnCreationSound.SoundIdOf(head.Payload)));
        var child = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x65));
        Assert.Equal((0, 0x19), (child.ChildColumn, SpawnCreationSound.SoundIdOf(child.Payload)));
        Assert.True(SpawnCreationSound.IsPlayerRelativeType(0x64) && SpawnCreationSound.IsPlayerRelativeType(0x65));

        weapons.Equip(new byte[] { 0x12, 1, 0 });
        Assert.Equal(0x11, weapons.RecordOf(0)!.HalfA.Action);
        Assert.NotEqual(0x19, weapons.RecordOf(0)!.HalfA.SoundId);
        int before = mixer.RecentPlays.Count;
        Fire(scene);

        Assert.Equal(0x64, Assert.Single(weapons.EffectSpawns).Column);
        // gAttachPartEffect.c:233-241 set bit 0 (and cleared bit 2) of the column's cell flags.
        Assert.Equal(1, factory.GetCellFlags(1, 0x64) & 5);
        var chain = mixer.RecentPlays.Skip(before).Where(p => p.Id == 0x19).ToArray();
        Assert.Equal(1, chain.Length);                // the child 0x65; the head's soundId11 is 0
        Assert.All(chain, play =>
        {
            Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind);
            Assert.True(play.Started, "the creation sound did not reach a mixer voice");
        });

        // The attached node is refreshed, not spawned again (gAttachPartEffect.c:188-189, :265-269).
        for (int i = 0; i < 4; i++) Fire(scene);
        Assert.Equal(1, mixer.RecentPlays.Skip(before).Count(p => p.Id == 0x19));
    }

    [ConftFact]
    public void CellEventPlaysItsCreationSoundAtThePlayer()
    {
        // Weapon 0x23 fires action 0x0F, gWriteCellEventValue (gWeaponFireDispatch.c:267-269): the
        // player is the owner, so the parent's holder target is the player's +0x50 position, and
        // column 0xAA (kind 0x5C, soundId11 0x40) is no player-relative type: positional there.
        var scene = StartMission(out var mixer);
        var weapons = scene.Weapons!;
        var record = Assert.IsType<SpawnTableRecord>(weapons.SpawnFactory!.Resolve(1, 0xAA));
        Assert.Equal(0x40, SpawnCreationSound.SoundIdOf(record.Payload));
        Assert.False(SpawnCreationSound.IsPlayerRelativeType(0xAA));
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var walker = scene.Walker!;
        scene.SoundListener = () => (walker.X + 0x800, walker.Z, 0);
        int before = mixer.RecentPlays.Count;
        Fire(scene);

        Assert.Equal(0xAA, Assert.Single(weapons.EffectSpawns).Column);
        var play = Assert.Single(mixer.RecentPlays.Skip(before), p => p.Id == 0x40);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal((walker.X, walker.Z), (play.SourceX, play.SourceZ));
        Assert.True(play.Started, "the creation sound did not reach a mixer voice");
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), play.Pan);
    }

    [ConftFact]
    public void DeferredShotSecondaryIsStreamedAtTheShotOverASilentChildChain()
    {
        // Weapon 0x13's first half fires a direct shot (action 2 -> 1 without a lock) whose secondary
        // def + 0x1B = column 0x6E is spawned with the shot as owner at bank 1 (gWeaponFireDispatch.c:288-289
        // passes row 1). gMarkSpawnRecordChains marks 0x6E (kind 0x57 with +0x20 == 0), so
        // gSpawnTypeAtOwner parks it (gSpawnTypeAtOwner.c:84-90) and the frame's gStreamDeferredSpawns
        // instantiates it at the shot. Under retail loading the whole chain is silent: 0x6E carries
        // soundId11 0, its child 0x6F (kind 0x5D) 0 and the grandchild 0x70 (kind 0x5C) 0. The
        // kind-0x59 record with soundId11 0x26 that the raw scan had bled into row 1 installs at
        // row 0 instead (standalone Cact, gLoadActorChunk.c:121-144 while gSpawnTableRow == 0 after
        // gParseCsfxChunks.c:60-62,115), so gSpawnObjectFromTable.c:424 plays no creation cue.
        var scene = StartMission(out var mixer);
        var weapons = scene.Weapons!;
        var factory = weapons.SpawnFactory!;
        Assert.Equal(4, factory.GetCellFlags(1, 0x6E) & 5);
        var head = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x6E));
        Assert.Equal((0x57, 0x6F, 0), (head.Kind, head.ChildColumn, SpawnCreationSound.SoundIdOf(head.Payload)));
        var child = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x6F));
        Assert.Equal((0x5D, 0x70, 0), (child.Kind, child.ChildColumn, SpawnCreationSound.SoundIdOf(child.Payload)));
        Assert.Equal(0, SpawnCreationSound.SoundIdOf(factory.Resolve(1, 0x70)!.Payload));
        weapons.Equip(new byte[] { 0x13, 1, 0 });
        Assert.Equal(2, weapons.RecordOf(0)!.HalfA.Action);
        Assert.Equal(0x6E, weapons.RecordOf(0)!.HalfA.SecondaryColumn);
        Assert.NotEqual(0x26, weapons.RecordOf(0)!.HalfA.SoundId);
        Assert.True(SpawnCreationSound.IsPlayerRelativeType(0x6F));
        int before = mixer.RecentPlays.Count;
        Fire(scene);

        var shot = Assert.Single(weapons.Shots);
        var effect = Assert.Single(weapons.EffectSpawns);
        Assert.Equal((0x6E, shot), (effect.Column, effect.AnchorShot));
        // Every soundId11 of the streamed chain is 0, so no creation cue reaches the mixer.
        Assert.Empty(mixer.RecentPlays.Skip(before));
    }
}
