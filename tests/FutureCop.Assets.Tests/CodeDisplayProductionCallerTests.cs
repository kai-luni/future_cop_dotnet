using FcMainMenu;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229 production-reach census. Retail's callers of gDecodeCodeDisplay (func_8007F128) are the
/// command-0 draw of gUpdatePasswordScreen (func_8007F1F8, gUpdatePasswordScreen.c:193), ported and
/// reached from the hub's Password row, and gDrawProfileDetailScreen (func_80080038, st944 gate,
/// gDrawProfileDetailScreen.c:378), ported as ProfileSaveSystem.Draw behind the Save row. The ten packed bytes at
/// D_800A3938 have one writer, gPackInputRecord through gPackCurrentProgressPassword.
/// gApplyPasswordUnlocks (func_8007EA78) is ported as PrecinctAssaultFrontEnd.ApplyPasswordUnlocks and
/// reached from the commit state of HandlePasswordScreenInput. The pixels and producer values are covered by CodeDisplayScreenProductionTests, the
/// entry and commit by PasswordEntryScreenTests.
/// </summary>
public sealed class CodeDisplayProductionCallerTests
{
    private const uint Down = 116, Right = 114, Enter = 36;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>Main menu -> Precinct Assault single player -> setup -> hub, row 0 selected.</summary>
    private static MenuFlow StartHub(StringWriter output)
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, output, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter); // Setup
        flow.HandleKey(Enter); // Hub
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(0, flow.HubRow);
        return flow;
    }

    // The hub's Password row (D_8009BE28 row 4, text id 0x0bd1) has no handler and D_800A35F8 as its
    // +0x08 next pointer: accepting it opens the code screen.
    [RetailFact]
    public void PasswordRowAcceptOpensTheCodeScreen()
    {
        using var output = new StringWriter();
        var flow = StartHub(output);
        for (int i = 0; i < 4; i++) flow.HandleKey(Right);
        Assert.Equal(4, flow.HubRow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Password, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.Password, flow.FrontEnd.ActiveMenu);
        Assert.NotEmpty(flow.Panel((_, fallback) => fallback)!.TextSprites);
        Assert.DoesNotContain("Not implemented", output.ToString());
    }

    // The Save row (D_8009BE28 row 3, text id 0x0bcc) has no handler and D_800A36B8 as its next pointer:
    // accepting it opens the profile panel. The code display behind its st944 gate is compared with the
    // machine code in ProfileSaveFlowTests, scenario "overwrite-declined".
    [RetailFact]
    public void SaveRowAcceptOpensTheProfilePanel()
    {
        using var output = new StringWriter();
        var flow = StartHub(output);
        for (int i = 0; i < 3; i++) flow.HandleKey(Right);
        Assert.Equal(3, flow.HubRow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Save, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.ProfileSave, flow.FrontEnd.ActiveMenu);
        Assert.DoesNotContain("Not implemented", output.ToString());
        flow.AdvanceFrontEnd(1 / 60.0);
        Assert.NotEmpty(flow.Panel((_, fallback) => fallback)!.TextSprites);
        flow.HandleKey(9); // Escape is refused while the card is checked
        Assert.Equal(MenuScreen.Save, flow.Screen);
    }

    internal static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "src"))
                && Directory.Exists(Path.Combine(dir.FullName, "tools")))
                return dir.FullName;
        throw new DirectoryNotFoundException("No repository root above the test directory.");
    }

    private static string[] ProductionFilesContaining(string text)
    {
        string root = RepoRoot();
        return new[] { "src", "tools" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(file => File.ReadAllText(file).Contains(text, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();
    }

    // Source census across every .cs file of src and tools: both retail decoder callers, one packer caller, one
    // screen caller and the two hosts that rasterise the sprites. The commit is ported in the front
    /// end only; no host dispatches it yet (tools/FcMainMenu/MenuFlow.cs is owned by another assignment).
    [Fact]
    public void ProductionCodeCallsTheCodeDisplayDecoderThroughThePasswordScreen()
    {
        const string decoder = "src/FutureCop.Game/CodeDisplayDecoder.cs";
        const string frontEnd = "src/FutureCop.Game/PrecinctAssaultFrontEnd.cs";
        Assert.Equal(new[] { decoder, frontEnd, "src/FutureCop.Game/ProfileSaveSystem.cs" },
            ProductionFilesContaining("DrawCodeDisplay("));
        Assert.Equal(new[] { decoder, frontEnd }, ProductionFilesContaining("PackInputRecord("));
        Assert.Equal(new[] { frontEnd, "tools/FcMainMenu/MenuFlow.cs" }, ProductionFilesContaining("DrawPasswordScreen("));
        Assert.Equal(new[] { "tools/FcMainMenu.Tizen/BitmapPanel.cs", "tools/FcMainMenu/X11PanelLayout.cs" },
            ProductionFilesContaining("TextGlyphRaster.Draw("));
        Assert.Equal(new[] { frontEnd }, ProductionFilesContaining("ApplyPasswordUnlocks("));
        Assert.Equal(new[] { frontEnd }, ProductionFilesContaining("HandlePasswordScreenInput("));
    }
}
