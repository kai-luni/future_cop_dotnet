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
        // spawns def + 0x1B = column 0x64 at bank 1. CONFT's column 0x64 (kind 0x59) carries
        // soundId11 0x10, its child 0x68 (+0x15) 0x10 again and the grandchild 0x69 nothing. 0x64 and
        // 0x68 are player-relative types (0x64..0x76, gSpawnObjectFromTable.c:430), so both play
        // non-positionally (gPlayNonpositionalSoundEffect) for the player within 0x1FFFF.
        var scene = StartMission(out var mixer);
        var weapons = scene.Weapons!;
        var factory = Assert.IsType<SpawnTableFactory>(weapons.SpawnFactory);
        var head = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x64));
        Assert.Equal((0x59, 0x68, 0x10), (head.Kind, head.ChildColumn, SpawnCreationSound.SoundIdOf(head.Payload)));
        var child = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x68));
        Assert.Equal((0x69, 0x10), (child.ChildColumn, SpawnCreationSound.SoundIdOf(child.Payload)));
        Assert.Equal(0, SpawnCreationSound.SoundIdOf(factory.Resolve(1, 0x69)!.Payload));
        Assert.True(SpawnCreationSound.IsPlayerRelativeType(0x64) && SpawnCreationSound.IsPlayerRelativeType(0x68));

        weapons.Equip(new byte[] { 0x12, 1, 0 });
        Assert.Equal(0x11, weapons.RecordOf(0)!.HalfA.Action);
        Assert.NotEqual(0x10, weapons.RecordOf(0)!.HalfA.SoundId);
        int before = mixer.RecentPlays.Count;
        Fire(scene);

        Assert.Equal(0x64, Assert.Single(weapons.EffectSpawns).Column);
        // gAttachPartEffect.c:233-241 set bit 0 (and cleared bit 2) of the column's cell flags.
        Assert.Equal(1, factory.GetCellFlags(1, 0x64) & 5);
        var chain = mixer.RecentPlays.Skip(before).Where(p => p.Id == 0x10).ToArray();
        Assert.Equal(2, chain.Length);
        Assert.All(chain, play =>
        {
            Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind);
            Assert.True(play.Started, "the creation sound did not reach a mixer voice");
        });

        // The attached node is refreshed, not spawned again (gAttachPartEffect.c:188-189, :265-269).
        for (int i = 0; i < 4; i++) Fire(scene);
        Assert.Equal(2, mixer.RecentPlays.Skip(before).Count(p => p.Id == 0x10));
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
    public void DeferredShotSecondaryIsStreamedAtTheShotAndPlaysItsChildSound()
    {
        // Weapon 0x13's first half fires a direct shot (action 2 -> 1 without a lock) whose secondary
        // def + 0x1B = column 0x6E is spawned with the shot as owner (gWeaponFireDispatch.c:288-289).
        // gMarkSpawnRecordChains marks 0x6E (kind 0x57 with +0x20 == 0), so gSpawnTypeAtOwner parks
        // it (gSpawnTypeAtOwner.c:84-90) and the frame's gStreamDeferredSpawns instantiates it at the
        // shot; its own sound is 0, its child 0x6F carries 0x26. 0x6F is a player-relative type, so
        // the child plays non-positionally for the player, measured from the shot's +0x50 (the
        // parent's holder target), which lies at the muzzle beside the player.
        var scene = StartMission(out var mixer);
        var weapons = scene.Weapons!;
        var factory = weapons.SpawnFactory!;
        Assert.Equal(4, factory.GetCellFlags(1, 0x6E) & 5);
        var head = Assert.IsType<SpawnTableRecord>(factory.Resolve(1, 0x6E));
        Assert.Equal((0x57, 0x6F, 0), (head.Kind, head.ChildColumn, SpawnCreationSound.SoundIdOf(head.Payload)));
        Assert.Equal(0x26, SpawnCreationSound.SoundIdOf(factory.Resolve(1, 0x6F)!.Payload));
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
        var play = Assert.Single(mixer.RecentPlays.Skip(before), p => p.Id == 0x26);
        Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind);
        Assert.True(play.Started, "the creation sound did not reach a mixer voice");
    }
}
