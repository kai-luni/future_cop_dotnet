using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 344: the base message-12 field query (<c>gEntityBaseHandler.c:101-102</c> -&gt;
/// <c>gQueryBaseEntityField</c>, <c>func_8002AB8C</c>, <c>gQueryBaseEntityField.c:61-94</c>).
/// Selector 0 sign-extends the s16 health at +0x1C, selectors 7/8 read the unsigned group/team
/// bytes at +0x17/+0x18, unsupported selectors return 0; selectors 1-5 answer their C field
/// reads since the todo 344 residual (covered by BaseEntityFieldSelectorTests).
/// The C leaf fixture is <c>tests/host/leaf_fewmore_b_harness.c:54-76</c> (@leaf 8002AB8C) of the
/// decompilation repository; docs/todo/344-base-entity-health-group-and-team-queries.md.
/// </summary>
public sealed class BaseEntityFieldQueryTests
{
    private const string Conft = "PA/CONFT.MIS";

    /// <summary>Message 12 of the base handler (<c>gEntityBaseHandler.c:101-102</c>).</summary>
    private const int FieldQueryMessage = 12;

    /// <summary>
    /// A concrete receiver whose handler delegates every message to the shared base handler, the
    /// default arm of <c>gHandleType11EntityMessages</c> (<c>gHandleType11EntityMessages.c:97-98</c>).
    /// </summary>
    private sealed class BaseDelegatingEntity : LiveEntity
    {
        public override int RecordId => 245;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }

    /// <summary>
    /// Transfers the four host cases of <c>leaf_fewmore_b_harness.c:69,74-76</c>: with
    /// unk1C = -312, unk17 = 250 and unk18 = 131 the queries answer -312, 250, 131 and selector 9
    /// answers 0. The reads change no field (<c>gQueryBaseEntityField.c:48-49</c>), unsupported
    /// selectors share the zero arm (:90-93), selectors 1-5 answer their C field reads (the todo
    /// 344 residual, pinned in BaseEntityFieldSelectorTests) and unknown messages still fall
    /// through to -1 (<c>gEntityBaseHandler.c:108-109</c>).
    /// </summary>
    [Fact]
    public void MessageTwelveReadsHealthGroupTeam_AndZeroForUnsupportedSelectors_WithoutFieldChanges()
    {
        var world = new EntityWorld();
        var entity = new BaseDelegatingEntity
        {
            Health = -312,
            MaxHealth = -312,
            Group17 = 250,
            Team18 = 131,
            Word1A = 7,
            Flags19 = 0x21,
        };
        world.Spawn(entity);

        Assert.Equal(-312, entity.HandleMessage(FieldQueryMessage, world, 0)); // :62-63, s16 sign-extended
        Assert.Equal(250, entity.HandleMessage(FieldQueryMessage, world, 7));  // :86-87, u8 +0x17
        Assert.Equal(131, entity.HandleMessage(FieldQueryMessage, world, 8));  // :88-89, u8 +0x18
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 9));    // :90-93, unsupported
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 6));    // :90-93, case 6
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 10));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, -1));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, null)); // no selector word

        // Selectors 1-5 answer their C field reads since the todo 344 residual: the +0x50/+0x54/
        // +0x58/+0x84 words of this receiver (all 0 here) and, for selector 5, the refusal of the
        // unbound D_8009FA58 player table (BaseEntityFieldSelectorTests pins the reads).
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 1));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 2));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 3));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 4));
        Assert.Throws<InvalidOperationException>(
            () => entity.HandleMessage(FieldQueryMessage, world, 5));

        // No side effects: the queries change no field.
        Assert.Equal(-312, entity.Health);
        Assert.Equal(-312, entity.MaxHealth);
        Assert.Equal(250, entity.Group17);
        Assert.Equal(131, entity.Team18);
        Assert.Equal(7, entity.Word1A);
        Assert.Equal(0x21, entity.Flags19);

        // Unknown messages still answer -1.
        Assert.Equal(-1, entity.HandleMessage(2, world, null));
        Assert.Equal(-1, entity.HandleMessage(15, world, null));
        Assert.Equal(-1, entity.HandleMessage(99, world, null));
    }

    /// <summary>
    /// CONFT.MIS RPNS pool offset of the action script of <c>Cfun</c> timer 100 (0x5BB); its 40
    /// bytes up to the next entry point (0x5E3) are the widest slot no other pad, timer or entity
    /// record enters (the slot of <c>RpnsOp47MessageQueryTests</c>).
    /// </summary>
    private const int PatchedScriptOffset = 1467;

    /// <summary>
    /// Queries selectors 0/7/8 of the tag in arg1 (0 = the script-owning entity), stores the three
    /// answers in vars 60/61/62 and branches on health == 73 &amp;&amp; group == 250 into var 63.
    /// 36 bytes fit the 40-byte slot. Push order follows op 47: tag first, selector second
    /// (<c>80069D68.c:372-378</c>); op 20 jumps from its operand byte, op 8 likewise.
    /// </summary>
    private static byte[] FieldQueryScript() => new byte[]
    {
        0x05, 0x80, 0x2F, 0xBC, 0x20,             // var60 = query(arg1, 0)  health
        0x05, 0x87, 0x2F, 0xBD, 0x20,             // var61 = query(arg1, 7)  group
        0x05, 0x88, 0x2F, 0xBE, 0x20,             // var62 = query(arg1, 8)  team
        0xBC, 0x13, 0xC9, 0x21,                   // var60 == 73
        0xBD, 0x13, 0x02, 0x7A, 0x21,             // var61 == 250
        0x2C,                                     // both
        0x14, 0x06,                               // if false jump to the zero arm (operand + 6)
        0x81, 0xBF, 0x20,                         // var63 = 1
        0x08, 0x04,                               // skip the zero arm (operand + 4)
        0x80, 0xBF, 0x20,                         // var63 = 0
        0x00,
    };

    /// <summary>
    /// A later unit carrying the same u16 tag as record 245 but answering every message-12 query
    /// with 999: the tag walk must stop at the first match (the actor), never reach this decoy.
    /// </summary>
    private sealed class TagDecoy : LiveEntity
    {
        public override int RecordId => 0x10000 | 245;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            message == FieldQueryMessage ? 999 : BaseHandler(message, this, world, data);
    }

    /// <summary>
    /// Production-path regression on the shipped CONFT.MIS type-11 actor 245: the initial
    /// message-12 reads match the tACT record bytes (health u16 +0x18 = 1, group u8 +0x1D = 11,
    /// team u8 +0x1C = 0, verified against the disc), the 0x41/0x42/0x43 command arms update the
    /// live bytes through <see cref="PurchasePadSystem.SendEntityCommand"/> /
    /// <see cref="PurchasePadSystem.RunEntityCommands"/>, and the scene's entity-script runner
    /// answers self and tag queries with the updated values and branches on them. Restoring the
    /// message-12 fall-through answers -1 everywhere and fails here.
    /// </summary>
    [ConftFact]
    public void ConftActor245_QueriesReadRecordBytes_CommandsUpdateThem_AndEntityScriptsBranchOnTheNewValues()
    {
        string mission = RetailMissions.Find(Conft)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var records = MissionEntities.Parse(bytes);
        var shipped = records.Single(r => r.Container == EntityContainer.Cact && r.Type == 11 && r.Id == 245);
        // Disc bytes of tACT 245 (build/disc/files/PA/CONFT.MIS, 5,013,504 bytes).
        Assert.Equal(1, shipped.U16(0x18));
        Assert.Equal(11, shipped.U8(0x1D));
        Assert.Equal(0, shipped.U8(0x1C));

        var pool = RpnsPool.Extract(bytes)!;
        byte[] script = FieldQueryScript();
        Assert.True(script.Length <= 40);
        int poolStart = bytes.AsSpan().IndexOf(pool.Slice(0)[..64]);
        Assert.True(poolStart > 0, "the RPNS pool of CONFT.MIS was not found in the file");
        script.CopyTo(bytes.AsSpan(poolStart + PatchedScriptOffset));

        string patched = Path.Combine(Path.GetTempPath(), $"conft-fieldquery-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(patched, bytes);
            var scene = new LevelScene(patched) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableObjectives();
            var pads = scene.PurchasePads!;
            var world = scene.Entities!;
            Assert.Equal(script, pads.Pool.Slice(PatchedScriptOffset)[..script.Length].ToArray());

            // Nothing may enter the patched window on another path.
            int[] inside = pads.Pads.SelectMany(p => new[] { p.Script0Offset, p.Script2Offset })
                .Concat(pads.Timers.SelectMany(t => new[] { t.TriggerOffset, t.ActionOffset }))
                .Concat(MissionEntities.Parse(bytes).SelectMany(r => r.Scripts))
                .Where(offset => offset > PatchedScriptOffset && offset < PatchedScriptOffset + script.Length)
                .ToArray();
            Assert.Empty(inside);

            var actor = world.Units.OfType<CactType11Entity>().Single(e => e.RecordId == 245);

            // Initial reads against the record: gInitEntityBase seeds +0x1C/+0x17/+0x18 from
            // tACT +0x18/+0x1D/+0x1C (8002A5F4.c:118,120,130).
            Assert.Equal(1, actor.Health);
            Assert.Equal(11, actor.Group17);
            Assert.Equal(0, actor.Team18);
            Assert.Equal(11, actor.Group);
            Assert.Equal(0, actor.Team);
            Assert.Equal(1, actor.HandleMessage(FieldQueryMessage, world, 0));
            Assert.Equal(11, actor.HandleMessage(FieldQueryMessage, world, 7));
            Assert.Equal(0, actor.HandleMessage(FieldQueryMessage, world, 8));
            Assert.Equal(0, actor.HandleMessage(FieldQueryMessage, world, 9));

            // The entity script reads the same initial values through the production runner and
            // its branch stays false (health 1 != 73).
            var vars = pads.VmState.ScriptVars;
            world.OnScript!(actor, PatchedScriptOffset, 0, -1);
            Assert.Equal(1, vars[60]);
            Assert.Equal(11, vars[61]);
            Assert.Equal(0, vars[62]);
            Assert.Equal(0, vars[63]);

            // Active membership: far from the walker the actor is culled, close it is kept
            // (gCullActiveEntitiesSolo, 8004DF28.c:113-143).
            var walker = scene.Walker!;
            (walker.X, walker.Y, walker.Z) = (0, 0, 0);
            world.CullActive(walker.X, walker.Z);
            Assert.DoesNotContain(actor, world.Active);
            (walker.X, walker.Y, walker.Z) = (actor.X, actor.Y, actor.Z);
            world.CullActive(walker.X, walker.Z);
            Assert.Contains(actor, world.Active);

            // Feed 0x41/0x42/0x43 with byte values 73/250/131 through the production command path
            // (gDispatchQueuedEntityCommands.c:142-150) and verify consumption.
            Assert.True(pads.SendEntityCommand(actor, 0x41, 73));
            Assert.True(pads.SendEntityCommand(actor, 0x42, 250));
            Assert.True(pads.SendEntityCommand(actor, 0x43, 131));
            Assert.Equal(3, pads.RunEntityCommands(world));
            Assert.Equal(0, actor.CommandQueue!.Count);
            Assert.Equal(73, actor.Health);
            Assert.Equal(250, actor.Group17);
            Assert.Equal(131, actor.Team18);
            Assert.Equal(250, actor.Group);
            Assert.Equal(131, actor.Team);
            Assert.Equal(1, actor.MaxHealth); // 0x41 writes health only, not the +0x1E cap

            // The first match of tag 245 is the actor; a later decoy carrying the same u16 tag
            // must never answer.
            Assert.Same(actor, world.Units.First(u => (u.RecordId & 0xFFFF) == 245));
            var decoy = new TagDecoy();
            world.Spawn(decoy);

            // Self query (tag 0): the script-owning entity answers with the updated values and the
            // branch consumes them.
            world.OnScript!(actor, PatchedScriptOffset, 0, -1);
            Assert.Equal(73, vars[60]);
            Assert.Equal(250, vars[61]);
            Assert.Equal(131, vars[62]);
            Assert.Equal(1, vars[63]);

            // Tag query (245): the first match answers, not the decoy.
            vars[60] = vars[61] = vars[62] = vars[63] = -5;
            world.OnScript!(actor, PatchedScriptOffset, 245, -1);
            Assert.Equal(73, vars[60]);
            Assert.Equal(250, vars[61]);
            Assert.Equal(131, vars[62]);
            Assert.Equal(1, vars[63]);

            // Direct reads after the commands agree with the script answers.
            Assert.Equal(73, actor.HandleMessage(FieldQueryMessage, world, 0));
            Assert.Equal(250, actor.HandleMessage(FieldQueryMessage, world, 7));
            Assert.Equal(131, actor.HandleMessage(FieldQueryMessage, world, 8));
            Assert.Equal(0, actor.HandleMessage(FieldQueryMessage, world, 9));
        }
        finally
        {
            File.Delete(patched);
        }
    }
}
