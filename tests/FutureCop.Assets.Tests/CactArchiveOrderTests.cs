using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 244: <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>, <c>8004D6D4.c:145-164</c>) spawns each
/// <c>Cact</c> record inside the single archive-order chunk-list walk of <c>func_80024EC8</c>
/// (<c>asm/us/main.s:25324-25661</c>); <c>gSpawnQueuedEntity</c> (<c>8004D444.c:57-59</c>) assigns
/// <c>entity-&gt;id = ++gEntityIdCounter</c> (D_8009F7A0) and appends to D_8009FA40 as each record
/// spawns, so runtime ids and list order equal archive order, and <c>gRunSessionFrame.c:228</c>
/// broadcasts message 6 over that list (the shared mission generator func_80019668 is drawn in
/// list order). The port used to spawn all linked props (kinds 6/8/30/33/36) in a first pass and
/// all animated type-11 actors in a second pass, reordering ids/list/message-6 wherever the
/// archive interleaves them. Census re-derived from the shipped archives at base 79cb223:
/// linked-prop records following an animated type-11 record — CW/M2C 38, CW/M3B 1, CW/OV 89;
/// every other shipped mission has none. Baseline ids/placements below were captured at 79cb223.
/// </summary>
public sealed class CactArchiveOrderTests
{
    private const string M2C = "CW/M2C.MIS";
    private const string M3B = "CW/M3B.MIS";
    private const string OV = "CW/OV.MIS";
    private const string LAX1 = "CW/LAX1.MIS";
    private const string M1A1 = "CW/M1A1.MIS";

    private static readonly int[] LinkedKinds = { 6, 8, 30, 33, 36 };

    private static (LevelScene Scene, IReadOnlyList<EntityRecord> Records, List<LiveEntity> Cact) LoadProduction(string mission)
    {
        string path = RetailMissions.Find(mission)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Parse(File.ReadAllBytes(path));
        var cact = scene.Entities!.Units.Where(u => u is CactLinkedPropBase or CactType11Entity).ToList();
        return (scene, records, cact);
    }

    private static char KindOf(LiveEntity e) =>
        e is CactLinkedPropChildEntity ? 'c' : e is CactLinkedPropEntity ? 'p' : 't';
    private static int XOf(LiveEntity e) => e is CactLinkedPropBase p ? p.X : ((CactType11Entity)e).X;
    private static int YOf(LiveEntity e) => e is CactLinkedPropBase p ? p.Y : ((CactType11Entity)e).Y;
    private static int ZOf(LiveEntity e) => e is CactLinkedPropBase p ? p.Z : ((CactType11Entity)e).Z;

    /// <summary>
    /// The archive-order sequence of (record id, dispatch type) for the records that spawned,
    /// read from the same mission file; a kind-33 record expands to its parent plus the second
    /// (type-6) child (<c>gInitObjectFromDef.c:303-325</c>), which shares the parent's record id.
    /// </summary>
    private static (int Rec, int Type)[] ArchiveSequence(IReadOnlyList<EntityRecord> records, HashSet<int> spawnedIds)
    {
        var seq = new List<(int, int)>();
        foreach (var r in records)
        {
            if (r.Container != EntityContainer.Cact) continue;
            if (!LinkedKinds.Contains(r.Type) && r.Type != CactType11Entity.EntityType) continue;
            if (!spawnedIds.Contains(r.Id)) continue;
            seq.Add((r.Id, r.Type));
            if (r.Type == 33) seq.Add((r.Id, CactLinkedPropEntity.EntityType));
        }
        return seq.ToArray();
    }

    private static (int Rec, int Type)[] SpawnSequence(List<LiveEntity> cact) =>
        cact.Select(e => (e.RecordId, e is CactLinkedPropChildEntity ? CactLinkedPropEntity.EntityType : e.DispatchType)).ToArray();

    /// <summary>
    /// Asserts the production scene load spawns the Cact records in archive order, with the runtime
    /// ids and D_8009FA40 positions gSpawnQueuedEntity assigns (<c>8004D444.c:54-60</c>).
    /// </summary>
    private static void AssertArchiveOrder(IReadOnlyList<EntityRecord> records, LevelScene scene,
        List<LiveEntity> cact, int expectedProps, int expectedType11, int expectedChildren, int firstCactId)
    {
        Assert.Equal(expectedProps, cact.OfType<CactLinkedPropEntity>().Count());
        Assert.Equal(expectedType11, cact.OfType<CactType11Entity>().Count());
        Assert.Equal(expectedChildren, cact.OfType<CactLinkedPropChildEntity>().Count());
        var spawnedIds = new HashSet<int>(cact.Select(e => e.RecordId));
        // Between records the walk is archive order; within a family the list holds the children
        // before the parent, so the archive sequence is the sequence of the members ordered by id.
        Assert.Equal(ArchiveSequence(records, spawnedIds),
            SpawnSequence(cact.OrderBy(e => e.RuntimeId).ToList()));
        AssertFamilyIds(records, scene, cact, firstCactId);
    }

    /// <summary>
    /// The id and append rules of one record's entity family, derived from the C instead of from
    /// the port: <c>gSpawnQueuedEntity</c> assigns <c>entity-&gt;id = ++gEntityIdCounter</c> first
    /// (<c>8004D444.c:57</c>), then runs the handler(2) init (<c>:58</c>), which for kinds 8, 0x21
    /// and 0x24 spawns the type-11 base at <c>obj +0x104</c> (<c>gInitObjectFromDef.c:297</c>, taking
    /// the next id) and for kind 0x21 the second type-6 child at <c>obj +0x100</c> (<c>:312</c>, the
    /// id after that), and appends the parent only afterwards (<c>:59</c> gAppendEntityToList,
    /// <c>func_8004D3D4</c>). D_8009FA40 therefore holds base, child, parent while the ids run
    /// parent N, base N+1, child N+2, and the blocks of consecutive records follow archive order.
    /// </summary>
    private static void AssertFamilyIds(IReadOnlyList<EntityRecord> records, LevelScene scene,
        List<LiveEntity> cact, int firstCactId)
    {
        var units = scene.Entities!.Units;
        var spawned = new HashSet<int>(cact.Select(e => e.RecordId));
        int next = firstCactId;
        var seen = new List<LiveEntity>();
        foreach (var record in records)
        {
            if (record.Container != EntityContainer.Cact) continue;
            // Type-32 takes one id at the same archive position (gLoadActorChunk.c:163,
            // gSpawnQueuedEntity.c:57); account only for records the load script admitted.
            if (record.Type == ResupplyActorEntity.EntityType)
            {
                var pad = units.OfType<ResupplyActorEntity>().SingleOrDefault(e =>
                    e.Record.Container == EntityContainer.Cact && e.RecordId == record.Id);
                if (pad is not null) Assert.Equal(next++, pad.RuntimeId);
                continue;
            }
            // Class-5 records take an ID in the archive walk; type 20 takes one more for its
            // kind-0x15 child (gSetupMountedTurretCarrier.c:76) and type 28 one more per present
            // LSRa slot in slot order (gInitType28Entity.c:60-75, entries 3..6). A record its
            // inline load script suppresses takes none.
            if (CactClassFiveEntity.EntityTypes.Contains(record.Type))
            {
                if (units.OfType<CactClassFiveEntity>().FirstOrDefault(e => e.RecordId == record.Id) is not { } classFive)
                    continue;
                Assert.Equal(next++, classFive.RuntimeId);                     // :57
                // Each child takes the next id in slot order and is linked in before the parent
                // (gSpawnQueuedEntity.c:57-59), so the list holds the children directly ahead of it.
                var mountedChildren = classFive.Children.OfType<MountedCarrierChildEntity>().ToList();
                int carrierIndex = units.ToList().IndexOf(classFive);
                for (int j = 0; j < mountedChildren.Count; j++)
                {
                    Assert.Equal(next++, mountedChildren[j].RuntimeId);
                    Assert.Same(mountedChildren[j], units[carrierIndex - mountedChildren.Count + j]);
                }
                continue;
            }
            if (!LinkedKinds.Contains(record.Type) && record.Type != CactType11Entity.EntityType) continue;
            if (!spawned.Contains(record.Id)) continue;

            LiveEntity entity = record.Type == CactType11Entity.EntityType
                ? cact.OfType<CactType11Entity>().Single(e => e.RecordId == record.Id)
                : cact.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == record.Id);
            Assert.Equal(next++, entity.RuntimeId);                           // :57
            seen.Add(entity);
            if (entity is not CactLinkedPropEntity prop) continue;

            int parentIndex = units.ToList().IndexOf(prop);
            LinkedPropBaseEntity? baseEntity = null;
            if (record.Type is 8 or 33 or 36)
            {
                baseEntity = Assert.IsType<LinkedPropBaseEntity>(prop.BaseEntity);
                Assert.Equal(next++, baseEntity.RuntimeId);                   // gInitObjectFromDef.c:297
            }
            else
            {
                Assert.Null(prop.BaseEntity);                                 // gInitObjectFromDef.c:337-339
            }
            var child = prop.Child;
            if (record.Type == 33)
            {
                child = Assert.IsType<CactLinkedPropChildEntity>(child);
                Assert.Equal(next++, child.RuntimeId);                        // gInitObjectFromDef.c:312
                seen.Add(child);
            }
            else
            {
                Assert.Null(child);
            }
            // :59 appends the parent after both children, so they sit directly before it.
            if (child is not null) Assert.Same(child, units[parentIndex - 1]);
            if (baseEntity is not null)
                Assert.Same(baseEntity, units[parentIndex - (child is null ? 1 : 2)]);
        }
        Assert.Equal(cact.Count, seen.Count);
    }

    [MissionFact(M2C)]
    public void M2C_SpawnOrderAndIds_FollowArchiveOrder_Type11Record115NotLast()
    {
        var (scene, records, cact) = LoadProduction(M2C);
        AssertArchiveOrder(records, scene, cact, expectedProps: 43, expectedType11: 1, expectedChildren: 0, firstCactId: 2);
        // Archive position 5 (right after prop 218). The two-pass load appended it last with id 45;
        // the single walk gives it id 26: the base (id 3) of the kind-8 prop at position 0, then the
        // 18 class-5 records (types 5/26/28) the walk now spawns ahead of it, then the four family
        // entities between them (todo 253).
        var actor = cact.OfType<CactType11Entity>().Single();
        Assert.Equal(115, actor.RecordId);
        // The five preceding type-20 families add two ids each to the prior 26, and the type-28
        // record 27 (archive position 503, ahead of 115 at 535) spawns three kind-0x15 children
        // (LSRa entries 3/4/5 = Cobj 32/33/34, entry 6 null), adding three more ids (todo 253).
        Assert.Equal(39, actor.RuntimeId);
        Assert.Same(actor, cact[5]);
    }

    [MissionFact(M3B)]
    public void M3B_SpawnOrderAndIds_FollowArchiveOrder_PropRecord27Last()
    {
        var (scene, records, cact) = LoadProduction(M3B);
        AssertArchiveOrder(records, scene, cact, expectedProps: 23, expectedType11: 9, expectedChildren: 0, firstCactId: 2);
        // Archive position 31 (after the nine type-11 actors). The two-pass load spawned it before
        // them with id 24; id 33 was the single-walk baseline and the 77 class-5 records (types
        // 5/26/28) the walk now spawns ahead of it take the ids between (todo 253).
        var prop = cact.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 27);
        // Eleven preceding type-20 families add 22 to 110; eleven preceding pads add eleven more.
        Assert.Equal(143, prop.RuntimeId);
        Assert.Same(prop, cact[31]);
    }

    [MissionFact(OV)]
    public void OV_SpawnOrderAndIds_FollowArchiveOrder_InterleavedRecords()
    {
        var (scene, records, cact) = LoadProduction(OV);
        AssertArchiveOrder(records, scene, cact, expectedProps: 95, expectedType11: 73, expectedChildren: 0, firstCactId: 2);
        // First animated type-11 record 155 sits at archive position 6 (id 8); the two-pass load
        // gave it id 97. The first prop after the type-11 block, 235, is at position 14 (id 16);
        // the two-pass load gave it id 8. One class-5 record precedes both in the archive, so both
        // ids move by one (todo 253).
        var actor155 = cact.OfType<CactType11Entity>().Single(e => e.RecordId == 155);
        // Two preceding type-20 families add four to 9; one preceding pad adds one.
        Assert.Equal(14, actor155.RuntimeId);
        Assert.Same(actor155, cact[6]);
        var prop235 = cact.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 235);
        Assert.Equal(22, prop235.RuntimeId); // The same two carrier families and preceding pad.
        Assert.Same(prop235, cact[14]);
    }

    [MissionFact(LAX1)]
    public void LAX1_NoType11BeforeLinkedProp_KeepsBaselineIdsOrderAndPlacements()
    {
        var (scene, records, cact) = LoadProduction(LAX1);
        // Order-preserving control: 94 linked props then 4 animated type-11 actors, no inversion.
        // The single walk must keep every baseline record, order and placement exactly; the runtime
        // ids follow the family rule of AssertFamilyIds rather than a consecutive prop range.
        Assert.Equal(Lax1Baseline,
            cact.Select(e => (e.RecordId, KindOf(e), XOf(e), YOf(e), ZOf(e))).ToArray());
        var spawnedIds = new HashSet<int>(cact.Select(e => e.RecordId));
        Assert.Equal(ArchiveSequence(records, spawnedIds), SpawnSequence(cact.OrderBy(e => e.RuntimeId).ToList()));
        AssertArchiveOrder(records, scene, cact, expectedProps: 94, expectedType11: 4, expectedChildren: 0, firstCactId: 2);
    }

    [MissionFact(M1A1)]
    public void M1A1_Kind33ChildrenStayWithParent_KeepsBaselineIdsOrderAndPlacements()
    {
        var (scene, records, cact) = LoadProduction(M1A1);
        // Order-preserving control with eight kind-33 second children: the records, their order and
        // their placements are the 79cb223 baseline; the ids follow the family rule.
        Assert.Equal(M1A1Baseline,
            cact.Select(e => (e.RecordId, KindOf(e), XOf(e), YOf(e), ZOf(e))).ToArray());
        var spawnedIds = new HashSet<int>(cact.Select(e => e.RecordId));
        Assert.Equal(ArchiveSequence(records, spawnedIds), SpawnSequence(cact.OrderBy(e => e.RuntimeId).ToList()));
        AssertArchiveOrder(records, scene, cact, expectedProps: 52, expectedType11: 0, expectedChildren: 8, firstCactId: 8);
        // gSpawnQueuedEntity appends the parent after the children (8004D444.c:59), so a kind-33
        // child now precedes its parent in D_8009FA40 with the next id after the base's.
        foreach (var child in cact.OfType<CactLinkedPropChildEntity>())
        {
            var parent = Assert.IsType<CactLinkedPropEntity>(child.Parent);
            var units = scene.Entities!.Units;
            Assert.Same(child, units[units.ToList().IndexOf(parent) - 1]);
            Assert.Equal(parent.BaseEntity!.RuntimeId + 1, child.RuntimeId);
            Assert.Equal(parent.RuntimeId + 2, child.RuntimeId);
        }
    }

    [RetailFact]
    public void CensusMissions_PopulationsAndPlacements_Unchanged()
    {
        // Same records, same count, same placements as the 79cb223 two-pass baseline; only the
        // interleaved order/ids change. Compared as a multiset (order is covered by the tests above).
        foreach (var (mission, baseline) in new[]
        {
            (M2C, M2CBaseline), (M3B, M3BBaseline), (OV, OvBaseline),
        })
        {
            var (_, _, cact) = LoadProduction(mission);
            var actual = cact.Select(e => (e.RecordId, KindOf(e), XOf(e), YOf(e), ZOf(e))).OrderBy(t => t).ToArray();
            Assert.Equal(baseline.OrderBy(t => t).ToArray(), actual);
        }
    }

    // Baseline (record id, kind p/c/t, X, Y, Z) captured at 79cb223, in list order. Runtime ids are
    // not pinned here: they follow the family rule of AssertFamilyIds (8004D444.c:57-59), which
    // derives them from the shipped record kinds instead of repeating them.
    private static readonly (int Rec, char Kind, int X, int Y, int Z)[] Lax1Baseline =
    {
        (33,'p',1473536,3264,1300470), (41,'p',1071600,4832,785376), (99,'p',1030944,4832,919104),
        (133,'p',882160,4832,1025008), (308,'p',861440,0,888576), (311,'p',937472,0,929798),
        (312,'p',924416,0,833788), (314,'p',1030656,0,800772), (315,'p',814080,0,931580),
        (316,'p',799232,0,867068), (317,'p',843776,0,993802), (318,'p',1006592,0,1002754),
        (319,'p',1033472,0,932616), (320,'p',955904,0,977410), (321,'p',989440,0,870402),
        (322,'p',945408,0,937722), (323,'p',1033728,0,882944), (324,'p',863744,0,1030150),
        (326,'p',843264,0,903680), (327,'p',881664,0,1003264), (52,'p',961536,0,844542),
        (181,'p',858880,0,877828), (214,'p',1032704,0,875268), (218,'p',1024256,0,774908),
        (333,'p',923648,0,1007108), (334,'p',852480,0,933376), (335,'p',808448,0,901376),
        (336,'p',901120,0,933884), (337,'p',885248,0,980994), (39,'p',958208,0,1014520),
        (338,'p',1070592,0,1033734), (339,'p',1032448,0,1071620), (347,'p',1024000,0,1000708),
        (179,'p',1386496,0,828926), (223,'p',1386496,0,862978), (234,'p',1362432,0,911868),
        (345,'p',1345280,0,879100), (368,'p',1480448,0,918534), (366,'p',1622272,12288,948474),
        (367,'p',1404416,8192,1182978), (203,'p',1420288,8832,1199100), (204,'p',1643008,640,936956),
        (228,'p',1175552,8832,1014520), (306,'p',1175296,9088,1118458), (213,'p',1174528,12928,1068282),
        (246,'p',1175296,9088,1094908), (209,'p',1390592,640,910850), (210,'p',1494528,640,864006),
        (62,'p',1391104,640,842754), (221,'p',995328,18684,970496), (225,'p',815360,12928,986112),
        (226,'p',962048,17024,1028102), (245,'p',995584,18539,839168), (343,'p',1036288,640,1100288),
        (348,'p',847360,12928,939006), (136,'p',1093376,640,1061638), (191,'p',1024768,12928,1076740),
        (120,'p',1126656,18539,839168), (194,'p',1068544,16384,871942), (199,'p',936960,16384,1000244),
        (188,'p',1485568,3264,1265658), (375,'p',832256,16384,1026970), (376,'p',898048,19200,938492),
        (377,'p',946176,19968,888826), (378,'p',1012480,21248,937986), (380,'p',897536,17949,1070338),
        (381,'p',888576,12288,855296), (382,'p',1028864,19200,806912), (383,'p',987136,12928,1131008),
        (34,'p',987392,12928,1207552), (74,'p',1075456,12928,1026560), (53,'p',1331456,12928,1007360),
        (127,'p',1110016,12736,1172224), (132,'p',1109504,12928,1047296), (79,'p',986880,12928,1177088),
        (46,'p',771328,0,867072), (54,'p',814076,0,902916), (60,'p',861696,0,932354),
        (68,'p',1030656,0,772608), (83,'p',951808,0,833028), (86,'p',937728,0,903168),
        (89,'p',967936,0,892416), (25,'p',1062912,0,883456), (93,'p',1063424,0,902916),
        (94,'p',974080,0,937728), (96,'p',909312,0,1004288), (98,'p',862976,0,976896),
        (104,'p',844032,0,1030144), (106,'p',940032,0,994816), (108,'p',977408,0,1031680),
        (32,'p',1371904,12928,1007872), (35,'p',1507584,12928,1125632), (37,'p',1445376,12928,1143040),
        (26,'p',1245440,35136,1245408), (238,'t',1022208,0,1193476), (255,'t',1011968,0,1209466),
        (258,'t',1022592,0,1225222), (259,'t',1033088,0,1209086),
    };

    private static readonly (int Rec, char Kind, int X, int Y, int Z)[] M1A1Baseline =
    {
        (32,'p',1218032,-2304,1077248), (33,'p',1218032,-2304,1110016), (34,'p',1218032,-2304,1142784),
        (11,'p',1364480,-1792,1061872), (13,'p',1397248,-1792,1061872), (14,'p',1331712,-1856,1061872),
        (15,'p',1142288,-5376,995328), (16,'p',1142288,-5376,962560), (17,'p',1142288,-5376,929792),
        (29,'p',1142288,-5376,1028096), (30,'p',1142288,-2304,1077248), (31,'p',1142288,-2304,1110016),
        (40,'p',1297936,-5376,946176), (262,'p',1218032,-5376,995328), (272,'p',1218032,-5376,962560),
        (273,'p',1218032,-5376,928768), (154,'p',827584,-6288,877072), (157,'p',917952,-6288,877072),
        (158,'p',917696,-6288,926224), (159,'p',975296,-6288,958992), (41,'p',1264368,-10608,914800),
        (115,'p',1256128,-10608,914480), (128,'c',984832,39424,703136), (128,'p',988272,39424,703136),
        (129,'c',901632,39424,703648), (129,'p',905072,39424,703648), (156,'p',804672,5760,800400),
        (160,'p',820432,5520,814272), (161,'p',1014192,5520,813232), (162,'p',1013760,5776,780944),
        (163,'p',772160,15504,1005376), (164,'p',771840,19600,967536), (165,'p',748432,5776,1010944),
        (48,'p',1217648,-10608,857328), (49,'p',1229728,-10608,857200), (110,'p',1241488,-10608,858000),
        (149,'p',840192,-10608,749200), (207,'c',843008,39424,1305952), (207,'p',839568,39424,1305952),
        (210,'c',908288,39344,1305696), (210,'p',904848,39344,1305696), (238,'c',1022976,39424,1289312),
        (238,'p',1019536,39424,1289312), (111,'p',1290752,18176,725510), (229,'p',1274112,18176,725248),
        (300,'p',1077504,14848,725504), (310,'p',724992,4096,749574), (315,'p',724992,4096,757754),
        (317,'p',725248,4096,766208), (323,'p',725248,4096,807168), (325,'p',724992,4096,815870),
        (327,'p',724992,4096,824324), (400,'c',957440,39168,1289568), (400,'p',954000,39168,1289568),
        (281,'p',1077504,14848,716806), (309,'p',1077504,14848,708090), (378,'c',1083232,21248,1049088),
        (378,'p',1083232,21248,1052528), (472,'c',1082464,21248,999168), (472,'p',1082464,21248,1002608),
    };

    // Baseline (record id, kind p/c/t, X, Y, Z) captured at 79cb223 (multiset; order covered above).
    private static readonly (int Rec, char Kind, int X, int Y, int Z)[] M2CBaseline =
    {
        (90,'p',659920,4384,540672), (110,'p',889344,4608,1094150), (345,'p',831872,4608,1151742),
        (213,'p',794752,-4272,544644), (218,'p',757760,-4928,663686), (398,'p',660228,-21056,663552),
        (435,'p',759808,17488,958464), (448,'p',720640,25680,1126014), (475,'p',589568,-962,1142646),
        (510,'p',606640,1056,1114224), (515,'p',617904,20768,1114624), (460,'p',1027712,288,576464),
        (75,'p',1045632,288,823248), (89,'p',1052032,288,790224), (26,'p',789680,4384,880000),
        (38,'p',946640,16672,618880), (40,'p',577920,-12288,749444), (593,'p',1124992,-3456,950272),
        (137,'p',1157120,-3456,950272), (235,'p',1097088,-3456,950272), (223,'p',868096,-7552,549634),
        (594,'p',868096,-7552,689282), (222,'p',737024,-23680,687616), (44,'p',647168,-22688,774020),
        (46,'p',654976,-9584,663552), (45,'p',728832,-6560,643588), (101,'p',728832,-6560,594052),
        (102,'p',765440,-6560,532480), (154,'p',770176,-6560,663558), (595,'p',638976,9824,859782),
        (446,'p',655104,8512,917254), (348,'p',704896,13104,917256), (447,'p',825856,6496,925710),
        (488,'p',796544,6496,925710), (487,'p',843520,6496,958740), (489,'p',746496,6496,1015818),
        (529,'p',638976,6496,1007756), (530,'p',638976,6496,958476), (640,'p',820480,6496,1031942),
        (641,'p',789248,6496,1023882), (217,'p',1048576,-5392,973024), (319,'p',860032,4912,1138694),
        (320,'p',876288,4912,1122278), (115,'t',885116,5571,1147260),
    };

    private static readonly (int Rec, char Kind, int X, int Y, int Z)[] M3BBaseline =
    {
        (55,'p',843776,-4864,1089536), (97,'p',1126656,-26592,947336), (118,'p',1101440,-26576,947074),
        (115,'p',1136000,-25080,859014), (116,'p',1110912,-27136,858758), (129,'p',1097600,-26088,775942),
        (163,'p',1122688,-27088,776198), (175,'p',973312,-26944,810758), (120,'p',998272,-26256,811014),
        (176,'p',995584,-26592,933126), (177,'p',970624,-26608,932870), (121,'p',998784,-26192,1076614),
        (178,'p',973824,-26874,1076364), (124,'p',975488,0,1146500), (180,'p',978432,0,1146498),
        (181,'p',981440,0,1146498), (182,'p',984448,0,1146498), (183,'p',987456,0,1146498),
        (184,'p',990528,0,1146498), (218,'p',1100800,1728,1095422), (142,'p',865280,15616,1138688),
        (313,'p',721152,-18416,746494), (27,'p',704768,-28418,1627652), (39,'t',909824,-8192,826880),
        (41,'t',925184,-8192,851968), (42,'t',893952,-8192,903164), (43,'t',925184,-8192,878588),
        (44,'t',909056,-7208,928002), (45,'t',893440,-6246,979448), (329,'t',892928,-8192,797696),
        (330,'t',908288,-8192,716288), (331,'t',893440,-8192,689150),
    };

    private static readonly (int Rec, char Kind, int X, int Y, int Z)[] OvBaseline =
    {
        (40,'p',1023108,-20480,1814408), (44,'p',1071614,-20480,1813892), (37,'p',1022464,-20480,1682814),
        (41,'p',1071872,-20480,1553154), (38,'p',1071486,-20480,1682046), (39,'p',1023108,-20480,1553026),
        (235,'p',1614978,-4096,1147902), (236,'p',1614976,-4096,1162504), (241,'p',1619842,-4096,1025022),
        (242,'p',1619842,-4096,1039742), (260,'p',1011712,-12288,794368), (370,'p',1495424,0,1614846),
        (372,'p',1495552,0,1662346), (387,'p',1098752,-16384,1241842), (388,'p',1164288,-18944,1241842),
        (389,'p',1131520,-16896,1241842), (395,'p',1473666,-8192,1408512), (396,'p',1473794,-8192,1393794),
        (402,'p',1582208,-16384,1801610), (404,'p',1604864,-16384,1801742), (421,'p',727168,-16384,1139710),
        (423,'p',727296,-16384,1097204), (425,'p',727168,-16384,1052928), (428,'p',726912,-16384,1013252),
        (418,'p',726784,-16384,1237504), (438,'p',711808,-16384,1334654), (439,'p',712192,-16384,1298032),
        (445,'p',671616,-16384,1334910), (186,'p',814464,-4096,699650), (187,'p',814464,-4096,717946),
        (474,'p',832768,-4096,717948), (475,'p',832772,-4096,699650), (486,'p',835072,2448,708732),
        (163,'p',726784,-16384,1187198), (164,'p',727040,-16384,1260676), (491,'p',711936,-16384,1261188),
        (493,'p',631552,-16384,1334522), (495,'p',595328,-16384,1334778), (102,'p',1256960,0,1626878),
        (103,'p',1245184,-16384,1644798), (175,'p',1277696,-8192,1650428), (124,'p',1398784,16384,1563648),
        (176,'p',1413120,-8192,1379586), (243,'p',1554176,-16384,1065982), (55,'p',1601024,-16384,990210),
        (60,'p',1390336,-8192,1225208), (368,'p',755584,-8192,1175810), (360,'p',781824,3328,1290494),
        (358,'p',829184,16384,1556480), (506,'p',558464,-16384,1334522), (312,'p',806656,-4096,708614),
        (196,'p',1486848,4576,995334), (205,'p',1527808,480,1011718), (507,'p',1527808,480,1101830),
        (508,'p',1617920,480,995334), (509,'p',1626624,480,1142790), (510,'p',1470464,-3616,1175558),
        (515,'p',1617920,4576,1265670), (529,'p',683904,8192,1766392), (530,'p',683904,8192,1749758),
        (533,'p',665344,-7296,1758212), (63,'p',1077248,-13120,1452272), (64,'p',1020032,-13120,1452272),
        (150,'p',1206640,-7056,1366144), (123,'p',1206640,-7056,1780736), (151,'p',1544576,4992,1725712),
        (602,'p',1427824,1136,1773824), (109,'p',1181936,-7056,1507472), (604,'p',1181936,-7056,1638272),
        (605,'p',1414672,1136,1383808), (609,'p',893184,-20480,1631492), (66,'p',624880,11456,737280),
        (333,'p',624880,11456,680064), (314,'p',625536,7360,1034608), (625,'p',603904,7360,1034608),
        (649,'p',1271040,-8192,1415040), (653,'p',733056,0,1614978), (655,'p',733184,0,1662216),
        (79,'p',1193488,-7056,1375872), (88,'p',1427696,1136,1497088), (657,'p',1427696,1136,1507456),
        (596,'p',937088,-9024,1439360), (597,'p',962048,-9024,1439360), (598,'p',986240,-9024,1439360),
        (211,'p',827776,-4096,699650), (212,'p',827776,-4096,717946), (758,'p',1025024,-15904,757256),
        (760,'p',1003776,-15904,551170), (761,'p',1003776,-15904,722954), (762,'p',1026560,-15904,674050),
        (763,'p',1027328,-15904,594948), (54,'p',1065984,0,1447808), (140,'p',1068800,0,1447808),
        (275,'p',1071744,0,1447808), (47,'p',805248,8192,1650946), (155,'t',740480,-20480,1758586),
        (156,'t',727424,-20480,1738234), (157,'t',726784,-20480,1758842), (158,'t',740608,-20480,1738362),
        (159,'t',733696,-20480,1749114), (216,'t',1486848,-20480,1048954), (218,'t',1486592,-20480,1125754),
        (220,'t',1486720,-20480,1087738), (251,'t',1468032,-20480,1028730), (252,'t',1449600,-20480,1028730),
        (255,'t',1429376,-20480,1047930), (256,'t',1429120,-20480,1125114), (258,'t',1429248,-20480,1086586),
        (281,'t',1013760,-20480,739194), (282,'t',1009408,-20480,704762), (283,'t',1025280,-20480,782972),
        (287,'t',1016192,-20480,690170), (294,'t',1019648,-20480,579962), (295,'t',1012864,-20480,566394),
        (308,'t',1008512,-20480,535290), (317,'t',1036544,-20480,656762), (319,'t',1038336,-20480,614906),
        (320,'t',1044992,-20480,635642), (496,'t',741632,-20480,1129850), (497,'t',741632,-20480,1108986),
        (498,'t',741376,-20480,1153018), (499,'t',741888,-20480,1088634), (511,'t',641536,-20480,1363578),
        (512,'t',635648,-20480,1375226), (513,'t',642048,-20480,1385722), (514,'t',636416,-20480,1397370),
        (84,'t',554880,-20480,613754), (544,'t',561408,-20480,631034), (545,'t',536064,-20480,639354),
        (546,'t',535552,-20480,615290), (547,'t',546048,-20480,630778), (548,'t',533760,-20480,666490),
        (549,'t',535168,-20480,657274), (550,'t',534912,-20480,676090), (551,'t',543616,-20480,605306),
        (552,'t',553600,-20480,641786), (553,'t',591360,-20480,789882), (554,'t',592768,-20480,780666),
        (555,'t',592512,-20480,799482), (556,'t',633856,-20480,792570), (557,'t',635264,-20480,783354),
        (558,'t',635008,-20480,802170), (560,'t',1467520,-20480,1152506), (563,'t',1446400,-20480,1241722),
        (565,'t',1455488,-20480,1249530), (567,'t',1472000,-20480,1241594), (569,'t',1483904,-20480,1250298),
        (571,'t',1413632,-20480,1241210), (573,'t',1422080,-20480,1249786), (575,'t',920704,-20480,1299962),
        (576,'t',920192,-20480,1312250), (577,'t',920448,-20480,1324154), (578,'t',929664,-20480,1293690),
        (579,'t',929664,-20480,1305850), (580,'t',929664,-20480,1317626), (581,'t',929408,-20480,1329274),
        (585,'t',940160,-20480,1410042), (588,'t',951296,-20480,1401210), (589,'t',962560,-20480,1410682),
        (590,'t',972416,-20480,1401082), (593,'t',982528,-20480,1410938), (582,'t',991872,-20480,1401338),
        (583,'t',1001856,-20480,1410938), (57,'t',909440,-20480,1477370), (72,'t',909184,-20480,1489018),
        (87,'t',740608,-20480,1066362), (125,'t',740608,-20480,1045498), (148,'t',740864,-20480,1025146),
    };
}
