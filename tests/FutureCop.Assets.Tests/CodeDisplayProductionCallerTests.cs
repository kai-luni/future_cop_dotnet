using FcMainMenu;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 342 production-reach census at the delivery base: the delivered decoder
/// <c>CodeDisplayDecoder</c> (gDecodeCodeDisplay, func_8007F128) has no production caller, because
/// neither retail caller screen nor the packed-byte producer is ported. Retail's verified callers
/// are gUpdatePasswordScreen (func_8007F1F8, state 5 draw: func_8007F128(0xA0, 0xAD, 0xF, 2, 4, 8),
/// gUpdatePasswordScreen.c:193) and gDrawProfileDetailScreen (func_80080038, st944 gate:
/// func_8007F128(0xA0, 0x25, 0xF, 2, 4, 8), gDrawProfileDetailScreen.c:378). The only writer of the
/// ten packed bytes at D_800A3938 is gPackInputRecord (func_8007E8D8) through
/// gPackCurrentProgressPassword (func_8007F02C), called by gInitModeDependentState (func_8007E7A8)
/// and gInitProfileNameEntryMenu (func_8007F93C); gApplyPasswordUnlocks (func_8007EA78) encodes into
/// a local buffer for the unlock check, not into D_800A3938. None of these screens, producers or
/// the func_800788F0 multiline text draw exists in src or tools. These tests pin the missing seam
/// on the real menu path (the hub's Password/Save rows are label-only stubs) and census the decoder
/// callers in source, so a future production connection must update the census deliberately. They
/// manufacture no packed state and assert no unlock/checksum behaviour.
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

    // The hub's Password row (D_8009BE28 row 4, text id 0x0bd1) is a label: accepting it prints the
    // not-implemented stub (MenuFlow.cs:585) and stays on the hub. There is no code-entry screen
    // (func_8007F1F8), no gPasswordBuffer (D_800A3948) letter state and no packed-byte producer
    // behind it, so the decoder has no production input to read.
    [RetailFact]
    public void PasswordRowAcceptStaysOnTheHubWithoutACodeEntryScreen()
    {
        using var output = new StringWriter();
        var flow = StartHub(output);
        for (int i = 0; i < 4; i++) flow.HandleKey(Right);
        Assert.Equal(4, flow.HubRow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(4, flow.HubRow);
        Assert.Contains("Not implemented: Password", output.ToString());
    }

    // The Save row (row 3, text id 0x0bcc) is the same stub: no profile detail screen
    // (func_80080038) with its gSaveProfileImage st944 gate exists behind it either.
    [RetailFact]
    public void SaveRowAcceptStaysOnTheHubWithoutAProfileDetailScreen()
    {
        using var output = new StringWriter();
        var flow = StartHub(output);
        for (int i = 0; i < 3; i++) flow.HandleKey(Right);
        Assert.Equal(3, flow.HubRow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(3, flow.HubRow);
        Assert.Contains("Not implemented: Save", output.ToString());
    }

    // Source census of the decoder's production reach: across every .cs file of src and tools the
    // only mention of CodeDisplayDecoder is its own definition file. No adapter, screen or producer
    // calls DrawCodeDisplay/DecodeCodeDisplay, so the delivered transform stays test-reached only
    // until a real caller/producer path is ported. The walk mirrors the host-source check of
    // InteractiveFramePacingTests.DesktopHostWaitsForInteractiveFrameTicksInItsFrameLoop.
    [Fact]
    public void NoProductionCodeCallsTheCodeDisplayDecoder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? root = null;
        for (; dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src"))
                && Directory.Exists(Path.Combine(dir.FullName, "tools")))
            { root = dir.FullName; break; }
        }
        Assert.NotNull(root);
        var mentions = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root!, "src"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root!, "tools"), "*.cs", SearchOption.AllDirectories)))
        {
            string text = File.ReadAllText(file);
            if (text.Contains("CodeDisplayDecoder", StringComparison.Ordinal)
                || text.Contains("DrawCodeDisplay(", StringComparison.Ordinal)
                || text.Contains("DecodeCodeDisplay(", StringComparison.Ordinal))
                mentions.Add(Path.GetRelativePath(root!, file).Replace('\\', '/'));
        }
        Assert.Equal(new[] { "src/FutureCop.Game/CodeDisplayDecoder.cs" }, mentions);
    }
}
