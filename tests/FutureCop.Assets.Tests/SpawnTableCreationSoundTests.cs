using System.Collections.Generic;
using System.Reflection;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132 producer 1: the spawn-table creation sound of gSpawnObjectFromTable.c:424-475. The
/// sound id is the spawned record's soundId11 byte (+0x11, :34), emitted when non-zero (:424);
/// types 0x3D..0x44 and 0x64..0x76 take the non-positional entry gPlayNonpositionalSoundEffect
/// (:451-468, header comment :198), all other types gPlayPositionalSoundEffect(id, x, z, -1) at
/// the spawn point (:473-475). The port's producer is LevelWeapons.SpawnEffect - the gSpawnTypeAtOwner
/// fire tail (gSpawnTypeAtOwner.c:93 calls gSpawnObjectFromTable with the column as the type) -
/// wired by the scene to PlayWorldSound / PlayPlayerOneShot.
///
/// The boundary rows drive the real producer body: a synthetic kind-0x5B record (no emitter
/// parameters, so SpawnEffect stops at the effect-spawn list) is injected into the private
/// _spawnRow1 bank and SpawnEffect is invoked reflectively, the pattern the sibling effect tests
/// use for private scene members.
/// </summary>
public sealed class SpawnTableCreationSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    [Fact]
    public void TheSceneWiresTheCreationSoundHooks()
    {
        var scene = new LevelScene(Conft);
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.NotNull(weapons.OnPlaySound);
        Assert.NotNull(weapons.OnPlayNonpositionalSound);
    }

    [Theory]
    [InlineData(0x3C, false)] // positional: one below the 0x3D..0x44 range
    [InlineData(0x3D, true)]  // non-positional: range start
    [InlineData(0x44, true)]  // non-positional: range end
    [InlineData(0x45, false)] // positional: one past the range
    [InlineData(0x63, false)] // positional: one below the 0x64..0x76 range
    [InlineData(0x64, true)]  // non-positional: range start
    [InlineData(0x76, true)]  // non-positional: range end
    [InlineData(0x77, false)] // positional: one past the range
    public void TheCreationSoundSplitsAtBothTypeRangeBoundaries(byte column, bool nonpositional)
    {
        var (positional, nonpositionalPlays) = RunSpawnEffect(column, out var record);
        Assert.Equal(0x2F, record.SoundId11); // the id comes from the record's +0x11 byte

        if (nonpositional)
        {
            Assert.Empty(positional);
            Assert.Equal(new[] { 0x2F }, nonpositionalPlays);
        }
        else
        {
            Assert.Empty(nonpositionalPlays);
            var play = Assert.Single(positional);
            // (soundId, spawnX, spawnZ, -1) of gPlayPositionalSoundEffect (:473-475).
            Assert.Equal((0x2F, 0x111, 0x333, -1), play);
        }
    }

    [Fact]
    public void ZeroSoundId11PlaysNothing()
    {
        var (positional, nonpositionalPlays) = RunSpawnEffect(0x3D, out var record, soundId: 0);
        Assert.Equal(0, record.SoundId11);
        Assert.Empty(positional);
        Assert.Empty(nonpositionalPlays);
    }

    /// <summary>
    /// Injects a synthetic row-1 record and runs the real LevelWeapons.SpawnEffect body, returning
    /// the captured hook calls. kind 0x5B keeps EmitterEffectParams.FromRecord null, so the method
    /// ends at the effect-spawn list without touching emitter machinery.
    /// </summary>
    private static (List<(int Id, int X, int Z, int Arg)> Positional, List<int> Nonpositional)
        RunSpawnEffect(byte column, out SpawnTableRecord record, byte soundId = 0x2F)
    {
        var scene = new LevelScene(Conft);
        scene.EnableFiring();
        var weapons = scene.Weapons!;

        var payload = new byte[0x12];
        payload[0x11] = soundId;
        record = new SpawnTableRecord(0x5B, column, 0, 1, payload);
        var rows = (Dictionary<byte, SpawnTableRecord>)typeof(LevelWeapons)
            .GetField("_spawnRow1", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(weapons)!;
        rows[column] = record;

        var positional = new List<(int Id, int X, int Z, int Arg)>();
        var nonpositional = new List<int>();
        weapons.OnPlaySound = (id, x, z, arg) => positional.Add((id, x, z, arg));
        weapons.OnPlayNonpositionalSound = id => nonpositional.Add(id);

        typeof(LevelWeapons).GetMethod("SpawnEffect", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(weapons, new object?[] { column, 0x111, 0x222, 0x333, 0, 0, null, 0, false });
        return (positional, nonpositional);
    }
}
