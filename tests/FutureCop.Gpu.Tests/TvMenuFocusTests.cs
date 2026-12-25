using System.Buffers.Binary;
using FcMainMenu;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Gpu.Tests;

/// <summary>Reports retail-dependent GPU tests as skipped when the disc is absent.</summary>
public sealed class RetailGpuFactAttribute : FactAttribute
{
    /// <summary>Retail-required runs fail on missing assets; asset-free runs report a skip.</summary>
    public RetailGpuFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" && RetailGpuAssets.FindDisc() is null)
            Skip = "Retail disc copy (build/disc/files/CW/FE.MIS) is absent.";
    }
}

public sealed class TvMenuFocusTests
{
    [RetailGpuFact]
    public void RegainedHeldConfirmAndDirectionWaitForReleaseBeforeNewPress()
    {
        string disc = Assert.IsType<string>(RetailGpuAssets.FindDisc());
        long now = 0;
        var device = new Pad();
        using var adapter = new EvdevGamepadAdapter(device, () => now, frequency: 1000, eventSize: 16);
        var flow = TvLevelControl.CreateFlow(Path.Combine(disc, "CW", "FE.MIS"), Path.Combine(disc, "PA"),
            TextWriter.Null, TextWriter.Null);
        var tv = new TvLevelControl(flow, () => now, frequency: 1000, gamepad: adapter);
        tv.Key(TvKeyState.Down, "Down", 0); tv.Key(TvKeyState.Up, "Down", 0);
        tv.Key(TvKeyState.Down, "Down", 0); tv.Key(TvKeyState.Up, "Down", 0);
        tv.Tick();
        Assert.True(adapter.IsGrabbed);
        tv.FocusChanged(false);
        tv.Tick(); // clears menu-held state while the grab is released
        device.Held = true;
        device.X = 0;
        tv.FocusChanged(true);
        Assert.Equal(PadButtons.Cross | PadButtons.Left, adapter.Current.Buttons);
        var screen = flow.Screen;
        int selected = flow.Menu.SelectedIndex;
        now += 16;
        tv.Tick();
        Assert.Equal(screen, flow.Screen);
        Assert.Equal(selected, flow.Menu.SelectedIndex);
        Assert.Equal(TvKeyAction.None, tv.TakeMenuAction());

        device.Held = false;
        device.X = 128;
        device.Enqueue(EvdevCodes.EvKey, EvdevCodes.BtnThumb2, 0);
        device.Enqueue(EvdevCodes.EvAbs, EvdevCodes.AbsX, 128);
        device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
        now += 16;
        tv.Tick();
        Assert.Equal(PadButtons.None, adapter.Current.Buttons);
        Assert.Equal(TvKeyAction.None, tv.TakeMenuAction());
        device.Held = true;
        device.Enqueue(EvdevCodes.EvKey, EvdevCodes.BtnThumb2, 1);
        device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
        now += 16;
        tv.Tick();
        Assert.Equal(TvKeyAction.Present, tv.TakeMenuAction());
        Assert.Equal(MenuScreen.Setup, flow.Screen);

        // Enter a real level with Return held, leaving the scene-start key suppressed until release.
        for (int i = 0; i < 3; i++)
        {
            tv.Key(TvKeyState.Down, "Return", 0);
            tv.Key(TvKeyState.Up, "Return", 0);
        }
        tv.Key(TvKeyState.Down, "Return", 0);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<FutureCop.View.LevelScene>(flow.Level);
        level.PurchasePads!.VmState.SessionPointerBank[2] = 1;
        flow.Advance(0.017);
        Assert.Equal(MenuScreen.Results, flow.Screen);

        tv.FocusChanged(false);
        tv.Tick();
        tv.FocusChanged(true); // Cross is already held in the resynchronized device snapshot.
        now += 16;
        tv.Tick();
        Assert.Equal(MenuScreen.Results, flow.Screen);
        device.Held = false;
        device.Enqueue(EvdevCodes.EvKey, EvdevCodes.BtnThumb2, 0);
        device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
        now += 16;
        tv.Tick(); // must deliver the release to clear MenuFlow's scene-start suppression
        device.Held = true;
        device.Enqueue(EvdevCodes.EvKey, EvdevCodes.BtnThumb2, 1);
        device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
        now += 16;
        tv.Tick();
        Assert.Equal(MenuScreen.Scene, flow.Screen);
    }

    [RetailGpuFact]
    public void HeldCrossAfterRemoteBackDoesNotRestartUntilReleasedAndPressed()
    {
        using var game = new NativeGame();
        game.SetCross(true);
        Assert.Equal(MenuScreen.Scene, game.Flow.Screen);
        game.Click("XF86Back");
        // Leaving the mission re-runs gSetupFrontEndMenus.c:276 -> gResumeFrontEndForReturnMode,
        // whose modes 1/2 end in gRouteFrontEndModeMenu (gResumeFrontEndForReturnMode.c:82,109):
        // the mode hub replaces the active panel, not the loadout.
        Assert.Equal(MenuScreen.Hub, game.Flow.Screen);
        game.Tick();
        Assert.Equal(MenuScreen.Hub, game.Flow.Screen);
        game.SetCross(false);
        Assert.Equal(MenuScreen.Hub, game.Flow.Screen);
        game.SetCross(true);
        // The fresh press acts on the routed hub: row 0 arms the mission list
        // (gHandleProfileListItem list:3 takes the depth 0 -> 1); it does not relaunch the scene.
        Assert.Equal(MenuScreen.Hub, game.Flow.Screen);
        Assert.Equal(1, game.Flow.FrontEnd.MenuDepth[0]);
    }

    [RetailGpuFact]
    public void CrossReleasedDuringSceneActsOnFirstFreshResultsPress()
    {
        using var game = new NativeGame();
        game.SetCross(true);
        Assert.Equal(MenuScreen.Scene, game.Flow.Screen);
        game.SetCross(false);
        var level = Assert.IsType<FutureCop.View.LevelScene>(game.Flow.Level);
        level.PurchasePads!.VmState.SessionPointerBank[2] = 1;
        game.Tick();
        Assert.Equal(MenuScreen.Results, game.Flow.Screen);
        game.Tick();
        game.SetCross(true);
        Assert.Equal(MenuScreen.Scene, game.Flow.Screen);
    }

    [RetailGpuFact]
    public void DirectionHeldOnReturnWaitsForReleaseWithoutRepeating()
    {
        using var game = new NativeGame();
        game.SetCross(true);
        game.SetCross(false);
        game.SetDirection(0);
        game.Click("XF86Back");
        // Leaving the mission routes to the mode hub (gSetupFrontEndMenus.c:276,
        // gResumeFrontEndForReturnMode.c:82,109 -> gRouteFrontEndModeMenu), not the loadout;
        // walk hub -> list -> loadout to reach the selection this test watches.
        Assert.Equal(MenuScreen.Hub, game.Flow.Screen);
        game.Click("Return");   // arm the mission list on hub row 0
        game.Click("Return");   // confirm the zone, push the loadout
        Assert.Equal(MenuScreen.Loadout, game.Flow.Screen);
        game.Click("Down");
        int selected = game.Flow.FrontEnd.LoadoutSelection[0, 0];
        game.Tick(1000);
        Assert.Equal(selected, game.Flow.FrontEnd.LoadoutSelection[0, 0]);
        game.SetDirection(128);
        game.SetDirection(0);
        Assert.NotEqual(selected, game.Flow.FrontEnd.LoadoutSelection[0, 0]);
    }

    [RetailGpuFact]
    public void RemoteReturnReleaseDoesNotLeaveJumpHeldWithNativeCrossInScene()
    {
        using var game = new NativeGame();
        game.SetCross(true); // start the scene
        game.SetCross(false);
        game.SetCross(true); // a fresh gameplay Cross, not the suppressed start press
        var level = Assert.IsType<FutureCop.View.LevelScene>(game.Flow.Level);
        game.Tick();
        Assert.Equal(PadButtons.Cross, level.HeldButtons);
        game.Key(TvKeyState.Down, "Return");
        game.Key(TvKeyState.Up, "Return"); // both events occur between ticks
        game.Tick();
        Assert.Equal(PadButtons.Cross, level.HeldButtons);
    }

    [RetailGpuFact]
    public void ReleasedWhileUnfocusedResultsConfirmIsReconciledOnRegain()
    {
        using var game = new NativeGame();
        game.SetCross(true); // the native confirm starts the scene and is suppressed until release
        var level = Assert.IsType<FutureCop.View.LevelScene>(game.Flow.Level);
        game.Tick(); // establish the scene before advancing its result
        level.PurchasePads!.VmState.SessionPointerBank[2] = 1;
        game.Tick();
        Assert.Equal(MenuScreen.Results, game.Flow.Screen);
        game.Tick(); // last menu snapshot still has Cross held
        var suppressed = Assert.IsType<HashSet<uint>>(typeof(MenuFlow).GetField("_suppressedUntilRelease",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(game.Flow));
        uint confirm = MenuFlow.KeyFromTizen("Return", 0);
        Assert.Contains(confirm, suppressed);

        game.FocusChanged(false);
        game.ReleaseCrossWhileUnfocused();
        game.FocusChanged(true); // no tick between focus loss and regain
        Assert.DoesNotContain(confirm, suppressed); // release reached MenuFlow
        game.SetCross(true);
        Assert.Equal(MenuScreen.Scene, game.Flow.Screen);
    }

    private sealed class NativeGame : IDisposable
    {
        private long now;
        private readonly Pad device = new();
        private readonly EvdevGamepadAdapter adapter;
        private readonly TvLevelControl tv;
        internal MenuFlow Flow => tv.Flow;

        internal NativeGame()
        {
            string disc = Assert.IsType<string>(RetailGpuAssets.FindDisc());
            adapter = new EvdevGamepadAdapter(device, () => now, frequency: 1000, eventSize: 16);
            var flow = TvLevelControl.CreateFlow(Path.Combine(disc, "CW", "FE.MIS"), Path.Combine(disc, "PA"),
                TextWriter.Null, TextWriter.Null);
            tv = new TvLevelControl(flow, () => now, frequency: 1000, gamepad: adapter);
            Click("Down"); Click("Down");
            for (int i = 0; i < 4; i++) Click("Return");
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            Tick();
            Assert.True(adapter.IsGrabbed);
        }

        public void Dispose() => adapter.Dispose();
        internal void Click(string name) { tv.Key(TvKeyState.Down, name, 0); tv.Key(TvKeyState.Up, name, 0); }
        internal void Key(TvKeyState state, string name) => tv.Key(state, name, 0);
        internal void FocusChanged(bool gained) => tv.FocusChanged(gained);
        internal void ReleaseCrossWhileUnfocused() => device.Held = false;
        internal void Tick(int milliseconds = 16) { now += milliseconds; tv.Tick(); }
        internal void SetDirection(int x)
        {
            device.X = x;
            device.Enqueue(EvdevCodes.EvAbs, EvdevCodes.AbsX, x);
            device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
            Tick();
        }
        internal void SetCross(bool held)
        {
            device.Held = held;
            device.Enqueue(EvdevCodes.EvKey, EvdevCodes.BtnThumb2, held ? 1 : 0);
            device.Enqueue(EvdevCodes.EvSyn, EvdevCodes.SynReport, 0);
            Tick();
        }
    }

    // Real adapter lifecycle and decoding, with only the kernel device boundary replaced.
    private sealed class Pad : IEvdevSystem
    {
        private readonly Queue<byte[]> events = new();
        internal bool Held;
        internal int X = 128;
        internal void Enqueue(ushort type, int code, int value)
        {
            var bytes = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), type);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), (ushort)code);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), value);
            events.Enqueue(bytes);
        }
        public IReadOnlyList<string> EnumerateEventDevices() => new[] { "/dev/input/event23" };
        public int OpenNonBlocking(string path, out int errno) { errno = 0; return 1; }
        public void Close(int fd) { }
        public int Read(int fd, Span<byte> destination, out int errno)
        {
            if (events.Count == 0) { errno = EvdevCodes.ErrAgain; return -1; }
            var data = events.Dequeue(); data.CopyTo(destination); errno = 0; return data.Length;
        }
        public bool TryGetId(int fd, out EvdevInputId id, out int errno)
        { id = new(3, 0x79, 0x11, 0x110); errno = 0; return true; }
        public bool TryGetName(int fd, out string name, out int errno)
        { name = "SWITCH CO.,LTD. USB Gamepad"; errno = 0; return true; }
        private static void Bit(Span<byte> destination, int code) => destination[code >> 3] |= (byte)(1 << (code & 7));
        public bool TryGetBitmask(int fd, int eventType, Span<byte> destination, out int errno)
        {
            destination.Clear();
            if (eventType == 0) { Bit(destination, EvdevCodes.EvKey); Bit(destination, EvdevCodes.EvAbs); }
            else if (eventType == EvdevCodes.EvKey) for (int i = 0; i < 12; i++) Bit(destination, EvdevCodes.BtnTrigger + i);
            else if (eventType == EvdevCodes.EvAbs) { Bit(destination, EvdevCodes.AbsX); Bit(destination, EvdevCodes.AbsY); }
            errno = 0; return true;
        }
        public bool TryGetKeyStates(int fd, Span<byte> destination, out int errno)
        { destination.Clear(); if (Held) destination[EvdevCodes.BtnThumb2 >> 3] |= (byte)(1 << (EvdevCodes.BtnThumb2 & 7)); errno = 0; return true; }
        public bool TryGetAbsInfo(int fd, int axis, out EvdevAbsInfo info, out int errno)
        { info = new(axis == EvdevCodes.AbsX ? X : 128, 0, 255, 0, 15, 0); errno = 0; return true; }
        public bool TrySetGrab(int fd, bool grab, out int errno) { errno = 0; return true; }
    }
}
