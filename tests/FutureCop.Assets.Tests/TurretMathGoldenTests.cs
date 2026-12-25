using System.Buffers.Binary;
using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 65 parity test: compares <see cref="EnemyAttackScheduler"/> (func_800600E8 /
/// func_80060238) and <see cref="LinkedTurretPlacement.Tick"/> (func_8002CC30) against
/// <c>golden/turret-math.vectors</c>, which is emitted directly by running the unmodified PS1 C
/// units under qemu-mipsel (<c>tests/host/turret-math/run.sh</c>) for shipped CONFT records
/// 18, 21 and 26.
/// </summary>
public sealed class TurretMathGoldenTests
{
    private sealed record VectorRow(
        string Name,
        int RecordId,
        int PropFlags,
        int Heading,
        int Speed,
        int Tx,
        int Ty,
        int Tz,
        short Fx,
        short Fy,
        short Fz,
        int InitYaw,
        int InitPitch,
        int Tick,
        int Dt,
        bool FindValid,
        bool InRange,
        int CandId,
        int Cx,
        int Cy,
        int Cz,
        bool TargetValid,
        int TargetId,
        short Retry16,
        int Yaw,
        int Pitch,
        int PosX,
        int PosY,
        int PosZ,
        int[] W);

    private static List<VectorRow> LoadVectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "turret-math.vectors");
        var rows = new List<VectorRow>();
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 39 || parts[21] != "->")
                throw new FormatException($"Invalid turret-math vector: {line}");
            int P(int i) => int.Parse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            rows.Add(new VectorRow(
                parts[0], P(1), P(2), P(3), P(4), P(5), P(6), P(7),
                (short)P(8), (short)P(9), (short)P(10), P(11), P(12), P(13), P(14),
                P(15) != 0, P(16) != 0, P(17), P(18), P(19), P(20),
                P(22) != 0, P(23), (short)P(24), P(25), P(26), P(27), P(28), P(29),
                new[] { P(30), P(31), P(32), P(33), P(34), P(35), P(36), P(37), P(38) }));
        }
        return rows;
    }

    private static EntityRecord CloneWithPlacement(
        EntityRecord shipped, int tx, int ty, int tz, int initYaw, int propFlags, Model baseModel,
        out Func<int, int, int, int> surfaceHeight)
    {
        int vIdx = (byte)baseModel.Header[9];
        var v = baseModel.Vertices[1][vIdx];
        byte[] src = (byte[])shipped.Source.Clone();
        // Zero base heading (+0x46) so basePose is identity and TurretPose.(Tx,Ty,Tz) = basePose + v.
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x46), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x38), (ushort)(initYaw & 0xFFF));
        if ((propFlags & 0x40) != 0) src[0x40] |= 0x20;
        int baseTx = tx - (v.X << 4);
        int baseTz = tz - (v.Z << 4);
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x04), baseTx);
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x0C), baseTz);
        int lift = (short)BinaryPrimitives.ReadUInt16LittleEndian(src.AsSpan(0x3A)) << 4;
        int gteTy = (-((-ty) >> 4)) << 4;
        int wantedSurface = gteTy - (v.Y << 4) - lift;
        surfaceHeight = (_, _, _) => wantedSurface;
        return shipped with { X = baseTx, Z = baseTz, Source = src };
    }

    [Fact]
    public void FixtureHoldsExpectedVectorCount() => Assert.Equal(64, LoadVectors().Count);

    [ConftFact]
    public void LinkedTurretAndAcquisition_MatchOriginalPs1GoldenVectors()
    {
        string missionPath = LevelSceneRetirementTests.FindMission()!;
        byte[] mission = File.ReadAllBytes(missionPath);
        var mis = new MisFile(missionPath);
        var models = mis.Models.ToDictionary(m => m.Id);
        var records = MissionEntities.Load(mis).Where(e => e.Type == 8).ToDictionary(e => e.Id);
        var attackTable = AttackDefinitionLoader.LoadFromMission(mission);

        var rows = LoadVectors();
        Assert.Equal(64, rows.Count);

        LinkedTurretPlacement? linked = null;
        int activeRecordId = -1;
        int activePropFlags = -1;
        int activeTx = 0, activeTy = 0, activeTz = 0;

        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            bool newSequence = linked is null || r.Tick == 1
                || r.RecordId != activeRecordId || r.PropFlags != activePropFlags
                || r.Tx != activeTx || r.Ty != activeTy || r.Tz != activeTz;

            if (newSequence)
            {
                var shipped = records[r.RecordId];
                var baseModel = models[shipped.Model(1)];
                var rec = CloneWithPlacement(shipped, r.Tx, r.Ty, r.Tz, r.InitYaw, r.PropFlags, baseModel,
                    out var surfaceHeight);
                linked = LinkedTurretPlacement.Create(rec, id => models.GetValueOrDefault(id),
                    surfaceHeight, attackTable)!;
                Assert.NotNull(linked);
                Assert.Equal(r.PropFlags, linked.PropFlags);
                Assert.Equal(r.Speed, linked.Speed);
                Assert.Equal(((r.Tx >> 4) << 4, (-((-r.Ty) >> 4)) << 4, (r.Tz >> 4) << 4), (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz));
                Assert.Equal(r.InitYaw, linked.Yaw);
                Assert.Equal(r.InitPitch, linked.Pitch);
                activeRecordId = r.RecordId;
                activePropFlags = r.PropFlags;
                activeTx = r.Tx;
                activeTy = r.Ty;
                activeTz = r.Tz;
            }
            else
            {
                Assert.Equal(r.InitYaw, linked!.Yaw);
                Assert.Equal(r.InitPitch, linked.Pitch);
            }

            if (r.Name == "conft21_acquire" && r.Tick == 3)
                linked.Slot.Retry16 = 0;
            if (r.Name == "conft21_stale_drop" && r.Tick == 7)
            {
                linked.Slot.FrameAcc24 = (ushort)attackTable.Entries.First(e => e.Key == 3).W08;
                linked.Slot.Burst26 = 1;
            }

            var owner = new EnemyEntity
            {
                Id = 100 + r.RecordId,
                PositionX = r.Tx,
                PositionY = r.Ty,
                PositionZ = r.Tz,
                Vec5CX = linked.ReferenceVertex.X,
                Vec5CY = linked.ReferenceVertex.Y,
                Vec5CZ = linked.ReferenceVertex.Z,
                LineOfSightProbe = (_, _) => true,
            };

            var world = new EnemyWorld(0, 100)
            {
                DefaultLineOfSightProbe = (_, _) => true,
                TransformPartVertex = (_, e) => (e.Vec5CX, e.Vec5CY, e.Vec5CZ),
                OnPlaySound = (_, _, _, _) => { },
                OnSpawnDirectShot = _ => 1,
            };
            int candOffset = r.InRange ? 1000 : 300000;
            EnemyEntity cand = linked.Slot.Target18 is { } existing && existing.Id == r.CandId
                ? existing
                : new EnemyEntity { Id = r.CandId, Type18 = (byte)linked.Slot.Value08 };
            cand.PositionX = r.Tx + candOffset;
            cand.PositionY = r.Ty;
            cand.PositionZ = r.Tz;
            cand.Vec5CX = r.Cx;
            cand.Vec5CY = r.Cy;
            cand.Vec5CZ = r.Cz;
            if (r.FindValid) world.Entities.Add(cand);

            EnemyAttackScheduler.Step(linked.Slot, r.Dt, owner, null, 1, world);
            linked.Tick(r.Dt, owner, world, null);

            string ctx = $"row {i} ({r.Name} tick={r.Tick})";
            Assert.True((linked.Target is not null) == r.TargetValid, $"{ctx}: TargetValid");
            Assert.True(r.TargetId == linked.TargetId, $"{ctx}: TargetId exp={r.TargetId} act={linked.TargetId}");
            Assert.True(r.Retry16 == linked.Slot.Retry16, $"{ctx}: Retry16 exp={r.Retry16} act={linked.Slot.Retry16}");
            Assert.True(r.Yaw == linked.Yaw, $"{ctx}: Yaw exp={r.Yaw} act={linked.Yaw} pos={linked.ReferenceVertex}");
            Assert.True(r.Pitch == linked.Pitch, $"{ctx}: Pitch exp={r.Pitch} act={linked.Pitch}");
            Assert.True((r.PosX, r.PosY, r.PosZ) == linked.ReferenceVertex, $"{ctx}: Pos exp=({r.PosX},{r.PosY},{r.PosZ}) act={linked.ReferenceVertex}");
            Assert.Equal(r.W, linked.TurretPose.W);
        }
    }
}
