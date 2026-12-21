using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253: the type-12 placed prop is drawn by the per-view entity gather of the region pass, not
/// by the type-0x60 scene-node cell-window pass it used to ride as a stand-in; and the base damage
/// arms of the same props are a no-op on shipped data (<c>8002AA1C.c:87-89</c>).
/// <para>
/// C: <c>gBuildSingleViewObjectGrid.c:128-190</c> (and the view-0 half of
/// <c>gBuildDualViewObjectListsAndGrid.c:129-193</c>) walks D_800A8F90 and admits an entity only when
/// the point of its disc (<c>obj+0x5C/+0x64</c> centre, <c>obj+0x68</c> radius) nearest the view
/// anchor (<c>D_800A3190[0]</c>) lands in a covered cell of the 5x5 block <b>and</b> that point's own
/// sub-cell bit is set in the cell word. <c>gRunRegionObjectPass</c> then sends message 3
/// (<c>80062EB8.c:66-74</c>) and the base handler submits the model unless <c>obj+0x24</c> carries
/// <c>0x20</c> (<c>8002AD58.c:83-87</c> -&gt; <c>func_8002ACB4</c>).
/// </para>
/// <para>
/// The stand-in admitted any prop whose raw <c>x &gt;&gt; 17</c> cell had a non-zero mask, so on shipped
/// M2C data it also drew props whose own sub-cell the view cone does not cover - the second case
/// below. Every assertion reads <see cref="LevelScene.PlacedPropPasses"/>, the production gather's
/// own numbers, and the independent replica of the C rule in <see cref="ExpectedAdmission"/>.
/// </para>
/// </summary>
public sealed class PlacedPropEntityDrawTests
{
    private const string M2C = "CW/M2C.MIS";

    /// <summary>
    /// A solo frame budget that settles the chase camera's ground anchor
    /// (<c>gUpdateCameraAnchor</c> <c>func_80066C9C</c>), the input the gather clamps against.
    /// </summary>
    private static void Settle(LevelScene scene, int x, int z)
    {
        int ground = LevelGround.Height(scene.Map, x, 0x100000, z, out _);
        scene.AttachWalker(new MechBody { X = x, Y = ground, Z = z, Form = 0 });
        for (int i = 0; i < 8; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
    }

    /// <summary>
    /// The C rule of <c>gBuildSingleViewObjectGrid.c:131-190</c> recomputed from the view anchor the
    /// production anchor table published and the window the production pass sampled.
    /// </summary>
    private static (bool InWindow, bool SubcellHit, ushort CellMask) ExpectedAdmission(
        LevelScene scene, PlacedProp prop)
    {
        var pair = scene.ViewGroundAnchorTable[0];
        var rotation = Gte.Load(scene.LastView!.Value with { Tx = 0, Ty = 0, Tz = 0 });
        var eye = scene.Eye;
        var window = CellWindow.Sample(scene.Map, eye.X, eye.Y, eye.Z, pair.CellZ, pair.CellX, 1, rotation);
        var (centre, radius) = prop.ViewDisc;
        int dx = centre.X - pair.X, dz = centre.Z - pair.Z;
        int px = dx > radius ? centre.X - radius : dx < -radius ? centre.X + radius : pair.X;
        int pz = dz > radius ? centre.Z - radius : dz < -radius ? centre.Z + radius : pair.Z;
        int row = (px >> 17) - pair.CellX, column = (pz >> 17) - pair.CellZ;
        if ((uint)row >= 5 || (uint)column >= 5) return (false, false, 0);
        ushort mask = (ushort)window[row * 5 + column].Mask;
        ushort bit = (ushort)(0x8000 >> ((((pz >> 15) & 3) << 2) + ((px >> 15) & 3)));
        return (true, (mask & bit) != 0, mask);
    }

    [RetailFact]
    public void ShippedM2CPlacedProp_DrawsOnlyWhenTheViewConeCoversItsOwnSubcell()
    {
        // Shipped data opens the path: M2C carries 13 type-12 records (CW total 22: OV 3, M1A1 2,
        // M3B 2, LAX1 1, M3A 1), so this is live gameplay, not parity-only wiring.
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        // Record-driven camera: controlled caller camera for the admission-mask pins; once the walker is
        // attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var prop = Assert.Single(scene.ObjectRegistry.PlacedProps, p => p.Id == 280);
        Assert.Equal(42, prop.ModelId);
        // A placed prop is an entity of D_800A8F90, never a scene node of the type-0x60 pass.
        Assert.DoesNotContain(prop, scene.ObjectRegistry.SceneRenderProps);

        // Walker cell (6, 4): the window holds the prop's cell with mask 0xFFF1, which carries its own
        // sub-cell bit, so the region pass submits its model.
        Settle(scene, 786432, 524288);
        scene.DrawMech = false;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var pass = Assert.Single(scene.PlacedPropPasses, p => p.Id == 280);
        Assert.Equal(0xFFF1, pass.CellMask);
        Assert.True(pass.InWindow);
        Assert.True(pass.SubcellHit);
        Assert.True(pass.Drawn);
        Assert.Equal(ExpectedAdmission(scene, prop), (pass.InWindow, pass.SubcellHit, pass.CellMask));
        Assert.Equal(13, scene.PlacedPropPasses.Count);
        Assert.Equal(scene.PlacedPropPasses.Count(p => p.SubcellHit), scene.VisiblePlacedProps);
        Assert.Equal(scene.PlacedPropPasses.Count(p => p.Drawn), scene.DrawnPlacedProps);
        Assert.All(scene.PlacedPropPasses, p => Assert.Equal(
            ExpectedAdmission(scene, scene.ObjectRegistry.PlacedProps.Single(x => x.Id == p.Id)),
            (p.InWindow, p.SubcellHit, p.CellMask)));
        Assert.True(scene.PlacedPropPrimitives >= 1, "the admitted prop queued no geometry");
        var withProp = (byte[])scene.Rgb.Clone();

        // 8002AD58.c:83-87: bit 0x20 of obj+0x24 answers message 3 without a model submit, so the
        // admitted prop leaves the frame and the pixels its quad covered above come back. No test
        // writes any other flag.
        prop.ObjectFlags |= 0x20;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.PlacedPropPasses, p => p.Id == 280);
        Assert.Equal(scene.PlacedPropPasses.Count(p => p.SubcellHit), scene.VisiblePlacedProps);
        Assert.False(withProp.AsSpan().SequenceEqual(scene.Rgb), "the retail prop did not change any pixels");
        prop.ObjectFlags &= ~0x20u;

        // gHandlePlacedPropMsg.c:91-94: message 5 removes the ground entry and the live slot, and the
        // prop is not tested again.
        Assert.Equal(0, prop.OnMessage(5, 0, 0));
        Assert.Equal(12, scene.ObjectRegistry.PlacedProps.Count);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.PlacedPropPasses, p => p.Id == 280);
        Assert.Equal(12, scene.PlacedPropPasses.Count);
    }

    /// <summary>
    /// The base damage arms (<c>gApplyEntityBaseDamage</c>, <c>8002AA1C.c:79-134</c>, reached from
    /// <c>gEntityBaseHandler</c> messages 11/14 at <c>8002AD58.c:98-100</c>) are unreachable in effect
    /// for every shipped type-12 record: the guard <c>if (object-&gt;flags &amp; 0x80) return 0;</c>
    /// (<c>:87-89</c>) fires before any write, and <c>gInitEntityBase</c> copies tACT +0x14 to obj+0x24
    /// verbatim (<c>8002A5F4.c:131-138</c>). The port's <see cref="PlacedProp.OnMessage"/> answers 0
    /// for those messages, which is what the C returns for these records. This is data coverage of the
    /// census, not executed damage behaviour: a record without the bit would need the arms ported.
    /// </summary>
    [RetailFact]
    public void ShippedType12Records_CarryTheIgnoreHitsBit()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var perMission = new SortedDictionary<string, int>();
        var withoutBit = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        {
            foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
            {
                foreach (var record in MissionEntities.Load(new MisFile(path)).Where(r => r.Type == 12))
                {
                    string name = Path.GetFileName(path);
                    perMission[name] = perMission.GetValueOrDefault(name) + 1;
                    if ((record.Flags & 0x80u) == 0) withoutBit.Add($"{name} id {record.Id}");
                }
            }
        }
        Assert.Empty(withoutBit);
        Assert.Equal(22, perMission.Values.Sum());
        Assert.Equal(new[] { "LAX1.MIS", "M1A1.MIS", "M2C.MIS", "M3A.MIS", "M3B.MIS", "OV.MIS" },
            perMission.Keys);
        Assert.Equal(new[] { 1, 2, 13, 1, 2, 3 }, perMission.Values);

        // The loaded props carry the bit at obj+0x24, and their message 11/14 answer matches the
        // C's early return: no state changes.
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        var prop = Assert.Single(scene.ObjectRegistry.PlacedProps, p => p.Id == 284);
        Assert.NotEqual(0u, prop.ObjectFlags & 0x80u);
        var flags = prop.ObjectFlags;
        Assert.Equal(0, prop.OnMessage(11, 0, 0));
        Assert.Equal(0, prop.OnMessage(14, 0, 0));
        Assert.Equal(flags, prop.ObjectFlags);
    }

    [RetailFact]
    public void ShippedM2CPlacedProp_IsCulledWhenTheCoveredCellDoesNotCoverItsOwnSubcell()
    {
        // The divergence the stand-in had, on one shipped prop and one walker cell: the prop's cell is
        // covered (0xF300 - other sub-cells of the cell are inside the view cone) but the prop's own
        // sub-cell bit is clear, so retail's gather never lists it (:174-190) while the old
        // scene-node admission, which only required a non-zero cell mask, drew it.
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        // Record-driven camera: controlled caller camera for the admission-mask pins; once the walker is
        // attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var prop = Assert.Single(scene.ObjectRegistry.PlacedProps, p => p.Id == 280);

        Settle(scene, 786432, 720896);
        scene.DrawMech = false;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var pass = Assert.Single(scene.PlacedPropPasses, p => p.Id == 280);
        Assert.True(pass.InWindow);
        Assert.Equal(0xF300, pass.CellMask);
        Assert.NotEqual(0, pass.CellMask);
        Assert.False(pass.SubcellHit);
        Assert.False(pass.Drawn);
        Assert.Equal(ExpectedAdmission(scene, prop), (pass.InWindow, pass.SubcellHit, pass.CellMask));
        Assert.Equal(scene.PlacedPropPasses.Count(p => p.SubcellHit), scene.VisiblePlacedProps);
        Assert.Equal(scene.PlacedPropPasses.Count(p => p.Drawn), scene.DrawnPlacedProps);
        Assert.DoesNotContain(prop, scene.ObjectRegistry.SceneRenderProps);
    }
}
