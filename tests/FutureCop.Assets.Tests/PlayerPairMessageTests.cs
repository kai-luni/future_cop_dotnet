using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The pair test func_800620D8 and the player's message 11 (func_800584BC) against the retail machine
/// code, plus the handler addresses the player reads its hit kind from.
/// <see cref="PairMessageRetailVectors"/> holds the words.
/// </summary>
public sealed class PlayerPairMessageTests
{
    /// <summary>A list entry whose callback records (message 11 only), as the oracle's stand-in does.</summary>
    private sealed class Probe : LiveEntity
    {
        private readonly int _type;
        public Probe(int type = 5) => _type = type;
        public List<LiveEntity>? Log { get; init; }
        public override int RecordId => 0x222;
        public override int DispatchType => _type;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            Assert.Equal(11, message);
            Assert.NotSame(this, data);
            Log!.Add(this);
            return 0;
        }
    }

    [Fact]
    public void PairTestMatchesRetailCallbacksAndClosestWords()
    {
        int rows = 0, hits = 0, closest = 0;
        foreach (var row in PairMessageRetailVectors.Rows(PairMessageRetailVectors.Pair))
        {
            var w = row[0].Select(int.Parse).ToArray();
            var log = new List<LiveEntity>();
            var world = new EntityWorld();
            LiveEntity a = new Probe { Log = log }, b = new Probe { Log = log };
            (a.RuntimeId, b.RuntimeId) = (60, 77);
            var ca = new CollisionCoord(w[0], w[1], w[2], w[6], w[7], w[8]);
            var cb = new CollisionCoord(w[3], w[4], w[5], w[9], w[10], w[11]);
            (a.Flags, b.Flags) = ((uint)w[12], (uint)w[13]);
            (a.Distance90, b.Distance90) = ((short)w[14], (short)w[15]);

            CollisionGridPairs.TestEntityPairCollision(world, a, b, ca, cb, a.Flags | b.Flags);

            var entities = new[] { null, a, b };
            string order = log.Count == 0 ? "-" : string.Concat(log.Select(e => e == a ? "a" : "b"));
            string actual = $"{order} {Array.IndexOf(entities, a.Closest88)} {a.Distance90} " +
                $"{Array.IndexOf(entities, b.Closest88)} {b.Distance90}";
            Assert.True(string.Join(' ', row[1].Take(5)) == actual,
                $"row {rows}: {string.Join(' ', row[0])}: retail {string.Join(' ', row[1])}, port {actual}");
            if (log.Count == 2) hits++;
            if (a.Closest88 is not null || b.Closest88 is not null) closest++;
            rows++;
        }
        Assert.True(rows >= 80 && hits > 8 && closest > 8, $"{rows} rows, {hits} hits, {closest} closest updates");
    }

    [Fact]
    public void PlayerMessage11ReadsThePartnersWordsAndItsHandlerByte()
    {
        int rows = 0, applied = 0;
        foreach (var row in PairMessageRetailVectors.Rows(PairMessageRetailVectors.Player))
        {
            var w = row[0].Select(long.Parse).ToArray();
            var player = new PlayerUnit(12, 0, 0, 0, 1000) { Flags19 = (byte)w[3] };
            var partner = new HandlerStub((uint)w[0])
            {
                Word1A = (short)w[1], Flags = (uint)w[2], RuntimeId = (int)w[4],
            };
            var world = new EntityWorld();

            Assert.Equal(long.Parse(row[1][0]), player.HandleMessage(11, world, partner));

            string at = $"row {rows}: {string.Join(' ', row[0])}";
            long amount = long.Parse(row[1][2]);
            Assert.True(1000 - amount == player.Health, $"health {player.Health}; {at}");
            Assert.True(long.Parse(row[1][4]) == player.Flags19, $"flags19 {player.Flags19}; {at}");
            // The source word is stored once the health falls below 0 (gApplyPlayerHitDamage.c:84-86).
            player.Health = 0;
            player.HandleMessage(11, world, partner);
            Assert.True(long.Parse(row[1][3]) == player.SourceUnitWord, $"source {player.SourceUnitWord}; {at}");
            applied += int.Parse(row[1][1]);
            rows++;
        }
        Assert.True(rows >= 45 && applied > 10 && applied < rows, $"{rows} rows, {applied} applied");
    }

    private sealed class HandlerStub : LiveEntity
    {
        public HandlerStub(uint address) => HandlerAddress = address;
        public override uint HandlerAddress { get; }
        public override int RecordId => 0x222;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    /// <summary>
    /// The whole map against the disc: func_8002AE54's own switch for the mission types, and the handler
    /// operand of the three spawners that name one directly.
    /// </summary>
    [RetailFact]
    public void HandlerAddressesAreTheRetailSwitchTargets()
    {
        byte[] exe = File.ReadAllBytes(Environment.GetEnvironmentVariable("FUTURECOP_SLUS")
            ?? Path.Combine(LevelTerrainTests.FindDisc()!, "SLUS_007.39"));
        uint Word(uint address) => BitConverter.ToUInt32(exe, (int)(address - 0x80010000 + 0x800));
        // func_8002AE54 is "sltiu type; sll 2; lw jtbl; jr" with one "lui/addiu $v0" arm per handler.
        uint? Resolve(int type)
        {
            uint pc = 0x8002AE54;
            uint table = 0;
            for (uint at = pc; at < pc + 0x40; at += 4)
            {
                uint op = Word(at);
                if (op >> 26 == 0x0F) table = op << 16;                                      // lui
                else if (op >> 26 == 0x09 && table != 0) { table += (uint)(short)op; break; } // addiu
                else if (op >> 26 == 0x23 && table != 0) { table += (uint)(short)op; break; } // lw
            }
            uint arm = Word(table + 4 * (uint)(type - 1));
            uint high = 0;
            for (uint at = arm; at < arm + 0x10; at += 4)
            {
                uint op = Word(at);
                if (op >> 26 == 0x0F) high = op << 16;
                else if (op >> 26 == 0x09 && high != 0) return high + (uint)(short)op;
            }
            return null;
        }

        int checkedTypes = 0;
        foreach (int type in new[] { 1, 5, 6, 8, 9, 10, 11, 12, 13, 14, 16, 20, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 80 })
        {
            Assert.True(Resolve(type) == RetailEntityHandler.AddressOfType(type),
                $"type {type}: disc 0x{Resolve(type):X8}, port 0x{RetailEntityHandler.AddressOfType(type):X8}");
            checkedTypes++;
        }
        Assert.Equal(27, checkedTypes);
        Assert.Throws<ArgumentOutOfRangeException>(() => RetailEntityHandler.AddressOfType(3));
        // The byte the player reads: 5 from another player, 3 from a projectile.
        Assert.Equal(5, (byte)(new PlayerUnit(1, 0, 0, 0, 1).HandlerAddress >> 16));
        Assert.Equal(3, (byte)(new ProjectileContact(1, 1, 0, 0, 0).HandlerAddress >> 16));
    }
}
