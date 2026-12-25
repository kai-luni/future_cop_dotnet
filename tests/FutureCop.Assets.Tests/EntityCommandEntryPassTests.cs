using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 229: the entry pass of gDispatchQueuedEntityCommands (func_8004CECC) applies the whole
/// opcode switch of <c>8004CECC.c:76-240</c> for every live entity of the frame's active table
/// D_800A8F90: the header words, the flag toggles, the message-14 damage, the radar mark byte, the
/// model UV offset and the spawn command, with the child propagation of kinds 1/20/28 and the
/// skip-without-consume default. The shipped Precinct Assault map recolours its corner-compound
/// emplacements through two of those arms (CONFT Cact 151 slot 2, pool 0xF2..0x11E).
/// </summary>
public sealed class EntityCommandEntryPassTests
{
    private const string Conft = "PA/CONFT.MIS";
    private const string M2C = "CW/M2C.MIS";

    /// <summary>Group-11 / group-12 emplacements of CONFT.MIS (tACT type 11, model 28, +0x1D = 11/12).</summary>
    private static readonly int[] ConftGroup11 = { 245, 253, 254, 255 };
    private static readonly int[] ConftGroup12 = { 246, 250, 251, 252 };

    private sealed class ProbeEntity : LiveEntity
    {
        private readonly int _type;
        private int _x, _z;

        public ProbeEntity(int recordId, int type = 14, short health = 100)
        {
            RecordIdValue = recordId;
            _type = type;
            Health = MaxHealth = health;
        }

        public int RecordIdValue { get; }
        public List<(int Message, object? Data)> Messages { get; } = new();

        public override int RecordId => RecordIdValue;
        public override int DispatchType => _type;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public void MoveTo(int x, int z)
        {
            _x = x;
            _z = z;
            Coord = new CollisionCoord(x, 0, z, 0x800, 0x400, 0x400);
        }

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            Messages.Add((message, data));
            return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>An empty pool; the unit tests drive the command path, not a mission script.</summary>
    private static PurchasePadSystem NewSystem(EntityWorld world) =>
        new(new RpnsPool(new byte[] { 0 }), world: world);

    /// <summary>Spawns <paramref name="entities"/> and culls them into the frame's table D_800A8F90.</summary>
    private static (EntityWorld World, PurchasePadSystem Pads) NewActiveWorld(params LiveEntity[] entities)
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        foreach (var entity in entities) world.Spawn(entity);
        world.CullActive(0, 0);
        return (world, pads);
    }

    private static LevelScene ConftScene()
    {
        var scene = new LevelScene(RetailMissions.Find(Conft)!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    private static CactType11Entity[] Emplacements(LevelScene scene, int group) =>
        scene.Entities!.Units.OfType<CactType11Entity>()
            .Where(actor => actor.Group == group)
            .OrderBy(actor => actor.RecordId)
            .ToArray();

    // ---- the arms of the switch -----------------------------------------------------------

    /// <summary>
    /// 0x3A stores the zero-extended argument into the s16 at obj+0x1A (<c>8004CECC.c:90-92</c>, asm
    /// 0x8004CFC0 <c>sh $s1, 0x1A($s0)</c>).
    /// </summary>
    [Fact]
    public void The0x3AArmWritesWord1A()
    {
        var entity = new ProbeEntity(8001) { Word1A = 7 };
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x3A, 200));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(200, entity.Word1A);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
    }

    /// <summary>
    /// 0x39 clears the 0x400000 sound bit and then stores the argument at obj+0x21
    /// (<c>8004CECC.c:83-89</c>). The positional channel stop of that arm (func_800457B8) has no
    /// counterpart in the port, which allocates no channels (see <see cref="LiveEntity.Retire"/>).
    /// </summary>
    [Fact]
    public void The0x39ArmClearsTheSoundBitAndWritesWord21()
    {
        var entity = new ProbeEntity(8002);
        entity.Flags |= 0x400000;
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x39, 9));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(0u, entity.Flags & 0x400000);
        Assert.Equal(9, entity.Word21);
    }

    /// <summary>
    /// 0x3C clears 0x1000080 and sends message 14 with kind 1 and a null attacker
    /// (<c>8004CECC.c:93-105</c>): an argument below 2 becomes "current health + 1", a lethal hit a
    /// non-negative entity takes, and the mask yields 0 for an entity already at or below 0.
    /// </summary>
    [Fact]
    public void The0x3CArmClearsTheDamageFlagsAndSendsMessage14()
    {
        var entity = new ProbeEntity(8003, health: 25);
        entity.Flags |= 0x1000080;
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x3C, 0));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(0u, entity.Flags & 0x1000080);
        var hit = Assert.IsType<DirectHit>(Assert.Single(entity.Messages).Data);
        Assert.Equal((0u, (short)26, (byte)1), (hit.SourceWord, hit.Damage, hit.Kind));
        Assert.Null(hit.Attacker);
        Assert.Equal(-1, entity.Health);                      // 8002AA1C.c:103
    }

    /// <summary>
    /// 0x3C with an argument of 2 or more sends that argument as the damage, and an entity already at
    /// or below 0 receives no message at all (<c>8004CECC.c:96-104</c>).
    /// </summary>
    [Fact]
    public void The0x3CArmTakesTheArgumentAboveOneAndSkipsADeadEntity()
    {
        var alive = new ProbeEntity(8004, health: 25);
        var dead = new ProbeEntity(8005, health: -1);
        var (world, pads) = NewActiveWorld(alive, dead);

        Assert.True(pads.SendEntityCommand(alive, 0x3C, 5));
        Assert.True(pads.SendEntityCommand(dead, 0x3C, 0));

        Assert.Equal(2, pads.RunEntityCommands(world));
        Assert.Equal(5, Assert.IsType<DirectHit>(Assert.Single(alive.Messages).Data).Damage);
        Assert.Equal(20, alive.Health);
        Assert.Empty(dead.Messages);
        Assert.Equal(-1, dead.Health);
    }

    /// <summary>
    /// 0x3F and 0x40 set and clear their bit from the argument (<c>8004CECC.c:114-121</c>), and 0x3B
    /// inverts the sense: an argument clears bit 4, a zero argument sets it (<c>:180-183</c>).
    /// </summary>
    [Fact]
    public void The0x3B0x3FAnd0x40ArmsToggleTheirBits()
    {
        var entity = new ProbeEntity(8006);
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x3F, 1));
        Assert.True(pads.SendEntityCommand(entity, 0x40, 1));
        Assert.True(pads.SendEntityCommand(entity, 0x3B, 0));
        Assert.Equal(3, pads.RunEntityCommands(world));
        Assert.Equal(0x1000080u | 0x20000u | 4u, entity.Flags & (0x1000080u | 0x20000u | 4u));

        Assert.True(pads.SendEntityCommand(entity, 0x3F, 0));
        Assert.True(pads.SendEntityCommand(entity, 0x40, 0));
        Assert.True(pads.SendEntityCommand(entity, 0x3B, 1));
        Assert.Equal(3, pads.RunEntityCommands(world));
        Assert.Equal(0u, entity.Flags & (0x1000080u | 0x20000u | 4u));
    }

    /// <summary>
    /// 0x38 sets health to <c>arg * 100</c> and mirrors it onto the child of a kind-20 entity and onto
    /// the four +0x158 child slots of a kind-28 entity (<c>8004CECC.c:122-141</c>).
    /// </summary>
    [Fact]
    public void The0x38ArmScalesTheHealthAndMirrorsItOntoTheChildren()
    {
        var carrier = new ProbeEntity(8007, type: 20);
        var carrierChild = new ProbeEntity(8008);
        carrier.Children[0] = carrierChild;

        var group = new ProbeEntity(8009, type: 28);
        var groupChildren = new[] { new ProbeEntity(8010), new ProbeEntity(8011) };
        group.Children[0] = groupChildren[0];
        group.Children[3] = groupChildren[1];

        var (world, pads) = NewActiveWorld(carrier, group);

        Assert.True(pads.SendEntityCommand(carrier, 0x38, 3));
        Assert.True(pads.SendEntityCommand(group, 0x38, 2));

        Assert.Equal(2, pads.RunEntityCommands(world));
        Assert.Equal(300, carrier.Health);
        Assert.Equal(300, carrierChild.Health);
        Assert.Equal(200, group.Health);
        Assert.Equal(200, groupChildren[0].Health);
        Assert.Equal(200, groupChildren[1].Health);          // slot 3 of the four
        Assert.Null(group.Children[1]);
    }

    /// <summary>0x41 stores the zero-extended argument as the s16 health (<c>8004CECC.c:142-144</c>).</summary>
    [Fact]
    public void The0x41ArmWritesTheHealth()
    {
        var entity = new ProbeEntity(8012, health: 100);
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x41, 77));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(77, entity.Health);
    }

    /// <summary>0x42 and 0x43 write obj+0x17 and obj+0x18 (<c>8004CECC.c:145-150</c>).</summary>
    [Fact]
    public void The0x42And0x43ArmsWriteTheGroupAndTeamBytes()
    {
        var entity = new ProbeEntity(8013);
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x42, 11));
        Assert.True(pads.SendEntityCommand(entity, 0x43, 2));

        Assert.Equal(2, pads.RunEntityCommands(world));
        Assert.Equal(11, entity.Group17);
        Assert.Equal(2, entity.Team18);
    }

    /// <summary>
    /// 0x44 zeroes obj+0x92 and stores the argument at obj+0x93; a kind-1/20/28 entity mirrors both
    /// onto its child, whose +0x92 takes <c>arg &gt;&gt; 8</c> - always 0 for the zero-extended byte
    /// (<c>8004CECC.c:151-174</c>, asm 0x8004D184 <c>sra $a3, $s1, 8</c>).
    /// </summary>
    [Fact]
    public void The0x44ArmWritesTheUvOffsetAndMirrorsItOntoTheChild()
    {
        var player = new ProbeEntity(8014, type: 1) { Uv92 = 0xFF, Uv93 = 3 };
        var child = new ProbeEntity(8015) { Uv92 = 0xFF };
        player.ChildDC = child;
        var (world, pads) = NewActiveWorld(player);

        Assert.True(pads.SendEntityCommand(player, 0x44, 25));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(0, player.Uv92);
        Assert.Equal(25, player.Uv93);
        Assert.Equal(0, child.Uv92);
        Assert.Equal(25, child.Uv93);
    }

    /// <summary>
    /// 0x45 clears bit 0x20 for a non-zero argument and sets it for a zero one, propagated to the
    /// children like 0x44 (<c>8004CECC.c:184-205</c>, asm 0x8004D260 <c>beqz $s1</c> -&gt;
    /// <c>ori 0x20</c>).
    /// </summary>
    [Fact]
    public void The0x45ArmHidesAndShowsTheEntityAndItsChild()
    {
        var carrier = new ProbeEntity(8016, type: 20);
        var child = new ProbeEntity(8017);
        carrier.Children[0] = child;
        var (world, pads) = NewActiveWorld(carrier);

        Assert.True(pads.SendEntityCommand(carrier, 0x45, 1));
        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(0u, carrier.Flags & 0x20);
        Assert.Equal(0u, child.Flags & 0x20);

        Assert.True(pads.SendEntityCommand(carrier, 0x45, 0));
        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.NotEqual(0u, carrier.Flags & 0x20);
        Assert.NotEqual(0u, child.Flags & 0x20);
    }

    /// <summary>
    /// 0x64 and 0x65 report the pair to gDispatchSpawnCommand (func_8003FD10, <c>8004CECC.c:176-179</c>)
    /// and consume the entry like every handled arm. The spawn cell table D_800A7040 is not ported, so
    /// the pair reaches the world's <see cref="EntityWorld.OnSpawnCommand"/> hook and nothing else.
    /// </summary>
    [Fact]
    public void The0x64And0x65ArmsReportTheSpawnCommandAndConsumeThePair()
    {
        var entity = new ProbeEntity(8018);
        var (world, pads) = NewActiveWorld(entity);
        var seen = new List<(int Op, LiveEntity Entity, int Kind)>();
        world.OnSpawnCommand = (op, target, kind) => seen.Add((op, target, kind));

        Assert.True(pads.SendEntityCommand(entity, 0x64, 4));
        Assert.True(pads.SendEntityCommand(entity, 0x65, 5));

        Assert.Equal(2, pads.RunEntityCommands(world));
        Assert.Equal(new[] { (0x64, (LiveEntity)entity, 4), (0x65, (LiveEntity)entity, 5) }, seen);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
    }

    /// <summary>
    /// The default arm advances the cursor without consuming the entry (<c>8004CECC.c:207-211</c>), so
    /// an unknown kind keeps its pair and the walk still reaches the handled pair behind it.
    /// </summary>
    [Fact]
    public void AnUnknownKindStaysQueuedWithoutStoppingTheWalk()
    {
        var entity = new ProbeEntity(8019);
        var (world, pads) = NewActiveWorld(entity);

        Assert.True(pads.SendEntityCommand(entity, 0x50, 1));
        Assert.True(pads.SendEntityCommand(entity, 0x3E, 2));

        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x50, (byte)1), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(2, entity.Word23);

        // The unknown pair never applies and never blocks a later send into the free slots.
        Assert.Equal(0, pads.RunEntityCommands(world));
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(2, entity.Word23);
    }

    /// <summary>
    /// gSendEntityCommand stores the pair in the addressed entity's obj+0x0C slots whatever its class
    /// (<c>8004DA84.c:57-63</c>); the entry pass of func_8004CECC is the consumer for an entity whose
    /// own tick has no arm for the kind. Before todo 229 the tag walk stored only for
    /// IEntityCommandTarget entities.
    /// </summary>
    [Fact]
    public void ATagSendReachesAnEntityWithoutItsOwnQueueConsumer()
    {
        var entity = new ProbeEntity(8020);
        var (world, pads) = NewActiveWorld(entity);

        pads.VmState.OnCommandByTag!(8020, 0x3E, 6);

        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(6, entity.Word23);
    }

    // ---- the shipped Precinct Assault sends ------------------------------------------------

    /// <summary>
    /// CONFT Cact 151 is the type-14 pad whose slot-2 script (+0x2C, pool 0xF2) recolours the corner
    /// compound: <c>push 11; push 0x44; push 25; op 57</c> (pool 0x116) and
    /// <c>push 11; push 0x3E; push 1; op 57</c> (pool 0x11A). gSendCommandByGroup (func_8004DD68)
    /// stores both pairs in the four +0x0C slots of the group-11 emplacements
    /// (<c>8004DD68.c:42-46</c>), and the next entry pass applies them: obj+0x92 = 0, obj+0x93 = 25
    /// and obj+0x23 = 1 (<c>8004CECC.c:111-113, 151-153</c>). The group-12 emplacements of the same
    /// map keep their bytes.
    /// </summary>
    [ConftFact]
    public void ConftCact151SlotTwoScriptRecoloursTheGroup11EmplacementsOnTheNextEntryPass()
    {
        var scene = ConftScene();
        var pads = scene.PurchasePads!;
        var world = scene.Entities!;
        var pad = pads.FindPad(151)!;

        Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
        Assert.Equal(242, pad.Script2Offset);            // the record's +0x2C word, pool 0xF2
        Assert.False(pad.IsEnabled);                     // tACT +0x28 = 0x36: enable bit 0x10 set

        var group11 = Emplacements(scene, 11);
        var group12 = Emplacements(scene, 12);
        Assert.Equal(ConftGroup11, group11.Select(actor => actor.RecordId).ToArray());
        Assert.Equal(ConftGroup12, group12.Select(actor => actor.RecordId).ToArray());
        Assert.All(group11.Concat(group12), actor =>
        {
            Assert.Equal(0, actor.Uv92);
            Assert.Equal(0, actor.Uv93);
            Assert.Equal(0, actor.Word23);
        });

        // The 0x7A arm runs the slot-2 script in the shared VM (gProcessTriggerEntityCommands.c:70-79).
        pads.ApplyPadCommand7A(pad, 1);
        Assert.True(pad.IsEnabled);
        Assert.All(group11, actor => Assert.Equal(2, pads.QueuedCommandCount(actor)));
        Assert.All(group12, actor => Assert.Equal(0, pads.QueuedCommandCount(actor)));

        // The pass walks the frame's active table D_800A8F90 (8004CECC.c:67-72).
        world.CullActive(group11[0].X, group11[0].Z);
        // Eight pairs on the four emplacements, plus the four tagged 0x3D retires the same script sends.
        Assert.Equal(12, pads.RunEntityCommands(world));

        Assert.All(group11, actor =>
        {
            Assert.Equal(0, actor.Uv92);
            Assert.Equal(25, actor.Uv93);
            Assert.Equal(1, actor.Word23);
            Assert.Equal(0, pads.QueuedCommandCount(actor));
        });
        Assert.All(group12, actor =>
        {
            Assert.Equal(0, actor.Uv92);
            Assert.Equal(0, actor.Uv93);
            Assert.Equal(0, actor.Word23);
            Assert.Equal(0, pads.QueuedCommandCount(actor));
        });
    }

    /// <summary>
    /// The production HUD radar walk func_8004EDC8 reads the live obj+0x23 byte
    /// (gDrawTargetMarkers.c:73, asm main.s:73933; BuildRadarFrame below): the four group-11
    /// emplacements appear as kind-1 blips once the entry pass wrote their mark, the group-12 ones stay
    /// absent because nobody wrote theirs.
    /// </summary>
    [ConftFact]
    public void TheRadarBlipOfTheEmplacementsFollowsTheLiveMarkByte()
    {
        var scene = ConftScene();
        var pads = scene.PurchasePads!;
        var world = scene.Entities!;
        var group11 = Emplacements(scene, 11);
        var group12 = Emplacements(scene, 12);

        world.CullActive(group11[0].X, group11[0].Z);
        var before = scene.BuildRadarFrame(0, showMap: true);
        Assert.All(group11.Concat(group12), actor =>
            Assert.DoesNotContain(before.Entities, blip => blip.X == actor.X && blip.Z == actor.Z));

        pads.ApplyPadCommand7A(pads.FindPad(151)!, 1);
        Assert.True(pads.RunEntityCommands(world) >= 8);

        var after = scene.BuildRadarFrame(0, showMap: true);
        Assert.All(group11, actor =>
            Assert.Contains(after.Entities, blip =>
                blip.Type == 1 && blip.X == actor.X && blip.Z == actor.Z));
        Assert.All(group12, actor =>
            Assert.DoesNotContain(after.Entities, blip => blip.X == actor.X && blip.Z == actor.Z));
    }

    /// <summary>
    /// A Crime War case: M2C.MIS carries the tag send <c>push 213; push 0x3C; push 0; op 56</c>
    /// (gSendCommandByTag, 80069D68.c:382-384) against Cact 213. Executed through the production VM
    /// it fills that entity's slots and the next frame's entry pass applies the damage arm
    /// (<c>8004CECC.c:93-105</c>): the 0x1000080 bits drop and the 26-point message 14 kills the
    /// 25-health entity, which the frame then retires and sweeps.
    /// </summary>
    [MissionFact(M2C)]
    public void TheShippedM2CDamageCommandChangesItsTargetThroughAdvanceSoloFrame()
    {
        string mission = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var world = scene.Entities!;

        // The bytes are the shipped ones: push 213 (op 2, 0xD5 - 0x80), push 0x3C, push 0, op 0x38.
        byte[] shipped = { 0x02, 0x55, 0xBC, 0x80, 0x38 };
        Assert.True(Contains(File.ReadAllBytes(mission), shipped));

        var target = world.Units.OfType<CactLinkedPropEntity>().Single(entity => entity.RecordId == 213);
        Assert.NotEqual(0, target.RuntimeId);
        Assert.Equal(25, target.Health);
        Assert.NotEqual(0u, target.Flags & 0x80);        // the 0x80 half of the 0x1000080 pair
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (target.GroundPosition.X, 0, target.GroundPosition.Z);

        RpnsScriptVm.Execute(shipped, pads.VmState, 0, -1);
        Assert.Equal(1, pads.QueuedCommandCount(target));
        Assert.Equal(25, target.Health);                 // the script only filled the slots
        Assert.NotEqual(0u, target.Flags & 0x80);

        // gDispatchQueuedEntityCommands of that frame (800271A4.c:179).
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        Assert.Equal(-1, target.Health);
        Assert.Equal(0u, target.Flags & 0x80);
        Assert.Equal(0, target.RuntimeId);
        Assert.DoesNotContain(world.Units, entity => ReferenceEquals(entity, target));
        Assert.Equal(0, pads.QueuedCommandCount(target));
    }

    private static bool Contains(byte[] data, byte[] pattern)
    {
        for (int index = 0; index + pattern.Length <= data.Length; index++)
        {
            int offset = 0;
            while (offset < pattern.Length && data[index + offset] == pattern[offset]) offset++;
            if (offset == pattern.Length) return true;
        }
        return false;
    }
}
