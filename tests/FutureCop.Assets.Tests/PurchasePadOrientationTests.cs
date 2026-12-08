using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Orientation of the Cact type-0x60 scene nodes on the shipped CONFT mission, the pass the base
/// purchase pads belong to (<c>gLoadActorChunk.c:109-110</c> -> <c>gLoadDeferredSceneAsset</c> ->
/// <c>gSpawnSceneNode</c>, drawn by <c>gDrawCellWindowModels.c:243</c> through
/// <c>gSubmitModelInstance</c> -> <c>gProjectModelInstance</c>).
/// </summary>
/// <remarks>
/// <para>
/// The node matrix is built by <c>gBuildRotationMatrix</c> (func_800188D0) from
/// <c>px = source +0x14</c>, <c>py = source +0x18</c> and <c>pz = source +0x16</c>
/// (<c>gSpawnSceneNode.c:316-326</c>), then row-scaled by the three Q6 bytes and optionally forced
/// upright (<c>:328-357</c>). For a pure yaw the factory takes the <c>z == 0 &amp;&amp; y == 0</c> branch
/// (<c>gBuildRotationMatrix.c:64-73</c>): <c>m[0] = cx</c>, <c>m[2] = -sx</c>, <c>m[6] = sx</c>,
/// <c>m[8] = cx</c>, <c>m[4] = 0x10000</c> and the off-diagonal row terms 0. The rows are the images
/// of the local axes in the engine's row-vector convention, so row 2 is the node's forward axis
/// (<c>v' = v * M</c>, matching <c>gGteLoadRotation</c>: func_80010820 stores <c>R = F * M^T</c>,
/// func_8001006C then computes <c>MAC = R * V</c>).
/// </para>
/// <para>
/// The draw composes that matrix with the camera exactly like <c>gProjectModelInstance</c>
/// (func_80013F08): <c>gTransformToViewSpace</c> (func_800178DC) subtracts the eye and runs the four
/// 12-byte triples of the node block through <c>gGteLoadRotation</c> + <c>gGteTransformWords</c>
/// (<c>gSpawnSceneNode.c</c> keeps the matrix at +0x4 and the position at +0x28). The port performs
/// the same multiply in <see cref="ScriptRender.Compose"/>, so these tests pin the composed matrix
/// and not just the basis: a sign or a transpose anywhere in that chain moves the pad tile.
/// </para>
/// </remarks>
public sealed class PurchasePadOrientationTests
{
    private const int Type96 = 0x60;

    private static string Mission() => LevelSceneRetirementTests.FindMission()!;

    /// <summary>
    /// Engine matrix whose load is the exact inverse of a 0x400 yaw, plus a fixed translation:
    /// <c>W[j * 3 + i] = M[i][j]</c>. <c>gGteLoadRotation</c> turns it into
    /// <c>R = F * (M^T)^T = F * M</c> with <c>F = diag(1, -1, 1)</c>.
    /// </summary>
    private static readonly int[] InverseQuarterTurnView =
    {
        0, 0, 0x10000,
        0, 0x10000, 0,
        -0x10000, 0, 0,
    };

    private const int ViewTx = 0x1000, ViewTy = 0x2000, ViewTz = 0x3000;

    /// <summary>The mech origin every scene node is placed relative to (see <see cref="LevelScene"/>).</summary>
    private const int MechX = 562944, MechY = 0, MechZ = 871936;

    /// <summary>The 89 type-0x60 nodes of CONFT placed by the registry, in archive order.</summary>
    private static IReadOnlyList<SceneProp> ConftProps()
    {
        var file = new MisFile(Mission());
        var map = LevelMap.FromBytes(file.Bytes);
        var models = file.Models.ToDictionary(m => m.Id);
        var registry = new MapObjectRegistry
        {
            PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0,
            ResolveModel = id => models.TryGetValue(id, out var model) ? model : null,
        };
        registry.InitMissionSpawnState();
        Assert.Equal(89, registry.PlaceDeferredSceneAssets(MissionEntities.Load(file)));
        return registry.SceneProps;
    }

    /// <summary>
    /// The composed matrix of one node, built the way <see cref="LevelScene.Render"/> builds it:
    /// <see cref="ISceneRenderProp.Basis"/> into the local matrix, the world position relative to the
    /// mech origin (<c>gTransformToViewSpace</c>: func_800178DC subtracts the eye, the port's local
    /// frame uses the mech origin; func_8001006C then shifts each word right by 4 into the GTE's
    /// 1.3.12 registers) and <see cref="ScriptRender.Compose"/> with the camera.
    /// </summary>
    private static Gte.Mat Compose(SceneProp prop, int[] view)
    {
        var basis = new int[9];
        prop.Basis(basis);
        var local = new Gte.Mat(basis,
            ((prop.X - MechX) >> 4) << 4,
            ((prop.Y - MechY) >> 4) << 4,
            ((prop.Z - MechZ) >> 4) << 4);
        return ScriptRender.Compose(local, new Gte.Mat(view, ViewTx, ViewTy, ViewTz));
    }

    /// <summary>
    /// Tile 196 is the model-62 tile the census pairs with the P1 purchase pads 106 (heli) and 107
    /// (tank); its record carries <c>+0x14 = 0x400</c>, a quarter turn. The basis is the retail yaw
    /// matrix for that angle: row 0 = (cos, 0, -sin) = (0, 0, -0x10000), row 2 = (sin, 0, cos) =
    /// (0x10000, 0, 0), so the tile's local +z (its front) points at world +x and its local +x at
    /// world -z. Composed with the inverse-quarter-turn view it lands on the identity, which is what
    /// makes the composition itself testable: swapping the load's transpose, the multiply order or
    /// the sign of the sine moves the numbers.
    /// </summary>
    [RetailFact]
    public void PadTile196KeepsTheAuthoredQuarterTurnThroughTheComposition()
    {
        var prop = ConftProps().Single(p => p.Id == 196);

        // Archive facts the orientation rests on (record = tACT payload, request +0x14 is the yaw).
        Assert.Equal(62, prop.ModelId);
        Assert.Equal(0x400, prop.Record.U16(0x14));
        Assert.Equal(0, prop.Pitch);
        Assert.Equal(0, prop.Roll);
        Assert.Equal(0, prop.Spin);
        Assert.Equal(new[] { 0x40, 0x40, 0x40 },
            new[] { (int)prop.ScaleX, (int)prop.ScaleY, (int)prop.ScaleZ });
        Assert.Equal((562432, 884986), (prop.X, prop.Z));

        var basis = new int[9];
        prop.Basis(basis);
        Assert.Equal(new[]
        {
            0, 0, -0x10000,
            0, 0x10000, 0,
            0x10000, 0, 0,
        }, basis);

        // Forward (local +z) is row 2, local +x is row 0.
        Assert.Equal((0x10000, 0, 0), (basis[6], basis[7], basis[8]));
        Assert.Equal((0, 0, -0x10000), (basis[0], basis[1], basis[2]));

        var composed = Compose(prop, InverseQuarterTurnView);
        Assert.Equal(new[]
        {
            0x10000, 0, 0,
            0, 0x10000, 0,
            0, 0, 0x10000,
        }, composed.W);
        // func_8001006C: the node position >> 4 through the view, then the view translation added.
        Assert.Equal((-8944, 20480, 11776), (composed.Tx, composed.Ty, composed.Tz));

        // func_80010750 upload: rows are F * M^T in 1.3.12 and the y translation is negated.
        var loaded = Gte.Load(composed);
        Assert.Equal(new short[] { 0x1000, 0, 0, 0, -0x1000, 0, 0, 0, 0x1000 }, loaded.R);
        Assert.Equal((-559, -1280, 736), (loaded.Trx, loaded.Try, loaded.Trz));
    }

    /// <summary>
    /// Tiles 352 and 353 are the model-62 tiles the census pairs with the P2 pads 108/109; both carry
    /// <c>+0x14 = 0xC00</c>, three quarter turns. Row 0 becomes (0, 0, +0x10000) and row 2
    /// (-0x10000, 0, 0), so the front points at world -x - the mirror of tile 196, which is what a
    /// sign error or a transposed multiply cannot produce for both pads at once.
    /// </summary>
    [RetailFact]
    public void PadTiles352And353KeepTheAuthoredThreeQuarterTurnThroughTheComposition()
    {
        var props = ConftProps();
        foreach (var (id, x, z, tx, ty, tz) in new[]
        {
            (352, 1403648, 860672, 15360, 20480, -195584),
            (353, 1403648, 819712, 56320, 20480, -195584),
        })
        {
            var prop = props.Single(p => p.Id == id);
            Assert.Equal(62, prop.ModelId);
            Assert.Equal(0xC00, prop.Record.U16(0x14));
            Assert.Equal((x, z), (prop.X, prop.Z));

            var basis = new int[9];
            prop.Basis(basis);
            Assert.Equal(new[]
            {
                0, 0, 0x10000,
                0, 0x10000, 0,
                -0x10000, 0, 0,
            }, basis);
            // Front at world -x, local +x at world +z.
            Assert.Equal((-0x10000, 0, 0), (basis[6], basis[7], basis[8]));

            var composed = Compose(prop, InverseQuarterTurnView);
            Assert.Equal(new[]
            {
                -0x10000, 0, 0,
                0, 0x10000, 0,
                0, 0, -0x10000,
            }, composed.W);
            Assert.Equal((tx, ty, tz), (composed.Tx, composed.Ty, composed.Tz));
        }
    }

    /// <summary>
    /// The non-pad guard: record 83 is a type-0x60 node of model 55 (not a pad tile) with no yaw, no
    /// tilt and no spin, so <see cref="SceneProp.Basis"/> must stay the identity (<c>z == 0</c> and
    /// <c>y == 0</c> and <c>x == 0</c> arm of <c>gBuildRotationMatrix.c:64-73</c>) and the composed
    /// matrix must reproduce the camera unchanged. A global change to the composition or to the basis
    /// that silently rotates every scene node therefore goes red here while leaving the pad tests
    /// explicable - the two together say the quarter turn is the record's, not the renderer's.
    /// </summary>
    [RetailFact]
    public void NonPadProp83StaysUnrotatedThroughTheSameComposition()
    {
        var prop = ConftProps().Single(p => p.Id == 83);
        Assert.Equal(55, prop.ModelId);
        Assert.Equal(0, prop.Yaw);
        Assert.Equal(0, prop.Spin);
        Assert.Equal((1191936, 798976), (prop.X, prop.Z));

        var basis = new int[9];
        prop.Basis(basis);
        Assert.Equal(new[]
        {
            0x10000, 0, 0,
            0, 0x10000, 0,
            0, 0, 0x10000,
        }, basis);

        var composed = Compose(prop, InverseQuarterTurnView);
        Assert.Equal(InverseQuarterTurnView, composed.W);
        Assert.Equal((77056, 11520, -407296), (composed.Tx, composed.Ty, composed.Tz));
    }
}
