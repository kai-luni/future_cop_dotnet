using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PanelBackdropPresentationTests
{
    // gSetupFrontEndMenus.c:164,169,173; gInitMissionSelectState.c (func_8007B004) rewrites the setup
    // descriptor's +3 in its enter callback - 9 for 1P split, 3 for 2P split - and gActivateMenuPanel.c:71-85
    // runs that callback before copying +3 into D_8009F875, so the live picture is the rewritten byte;
    // gUpdateAndDrawFrontEndMenu.c:371; gComposeScreenSlices.c:71-76,120-157.
    [RetailFact]
    public void DrawPanelReceivesThePictureSelectedByTheLiveSetupFlow()
    {
        string mis = Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files", "CW", "FE.MIS");
        foreach (var (downCount, players, descriptor) in new[] { (2, 1, 9), (3, 2, 3) })
        {
            var flow = new MenuFlow(mis, SceneKind.Level, TextWriter.Null, TextWriter.Null);
            for (int i = 0; i < downCount; i++) flow.HandleKey(116);
            flow.HandleKey(36);
            Assert.Equal(MenuScreen.Setup, flow.Screen);
            Assert.Equal(players, flow.FrontEnd.Session.Players);
            var panel = flow.Panel((_, fallback) => fallback);
            Assert.NotNull(panel);

            var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
            int draws = 0;
            PanelBackdropPresentation.Draw(flow, panel!, null, d => FrontEndBackdrop.TryLoad(mis, d), (drawnPanel, unavailable, failed, picture) =>
            {
                draws++;
                Assert.Same(panel, drawnPanel);
                Assert.Null(unavailable);
                Assert.Null(failed);
                Assert.NotNull(picture);
                Assert.Equal(descriptor, picture!.DescriptorIndex);
                FrontEndBackdrop.RenderMenuFrame(rgb, picture);
            });
            Assert.Equal(1, draws);
            var expected = new byte[rgb.Length];
            var retail = FrontEndBackdrop.TryLoad(mis, descriptor);
            Assert.NotNull(retail);
            FrontEndBackdrop.RenderMenuFrame(expected, retail);
            Assert.Equal(expected, rgb);
            Assert.NotEqual((byte)(FrontEndBackdrop.FlatFill >> 16), rgb[0]);
        }
    }

    [Fact]
    public void MissingArchiveStillPresentsTheFlatFallback()
    {
        string missing = Path.Combine(Path.GetTempPath(), "fc-missing-" + Guid.NewGuid().ToString("N") + ".MIS");
        var flow = new MenuFlow(missing, SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(116); flow.HandleKey(116); flow.HandleKey(36);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        var panel = flow.Panel((_, fallback) => fallback);
        Assert.NotNull(panel);
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        int draws = 0;
        PanelBackdropPresentation.Draw(flow, panel!, missing, d => FrontEndBackdrop.TryLoad(missing, d), (drawnPanel, unavailable, failed, picture) =>
        {
            draws++;
            Assert.Same(panel, drawnPanel);
            Assert.Equal(missing, unavailable);
            Assert.Null(failed);
            Assert.Null(picture);
            FrontEndBackdrop.RenderMenuFrame(rgb, picture);
        });
        Assert.Equal(1, draws);
        for (int i = 0; i < rgb.Length; i += 3)
            Assert.Equal(((byte)((FrontEndBackdrop.FlatFill >> 16) & 255), (byte)((FrontEndBackdrop.FlatFill >> 8) & 255), (byte)(FrontEndBackdrop.FlatFill & 255)),
                (rgb[i], rgb[i + 1], rgb[i + 2]));
    }
}
