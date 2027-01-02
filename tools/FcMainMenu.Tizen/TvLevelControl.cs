#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FcMainMenu;

/// <summary>State of a NUI key event as the TV front end forwards it.</summary>
public enum TvKeyState { Down, Up }

/// <summary>What the NUI window has to do after a key event.</summary>
public enum TvKeyAction
{
    /// <summary>Nothing to redraw now (in the level the timer presents every frame).</summary>
    None,
    /// <summary>Redraw the menu, panel or freshly entered/left scene.</summary>
    Present,
    /// <summary>The flow reached <see cref="MenuScreen.Quit"/>; exit the application.</summary>
    Quit,
}

/// <summary>
/// Input and timer wiring of the TV front end, kept free of Tizen types so tests can drive it.
/// It gives the NUI window the same <see cref="MenuFlow"/> behaviour as the Linux X11 loop
/// (tools/FcMainMenu/Program.cs): level movement enabled, key presses go to
/// <see cref="MenuFlow.HandleKey"/>, key releases to <see cref="MenuFlow.HandleKeyRelease"/>, focus
/// loss clears held keys, and every timer tick advances the level by the measured clock time.
/// As on Linux, the tick on which a new level appears does not advance it, so time spent in the
/// menus is not replayed into the walker. Viewer convention, not a retail port.
/// </summary>
public sealed class TvLevelControl
{
    private const string GraphicsFaultMessage = "Mission closed. OpenGL ES graphics failed.";
    private const PadButtons DpadMask = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right;

    private readonly Func<long> _clock;
    private readonly long _frequency;
    private readonly Action<string>? _log;
    private EvdevGamepadAdapter? _gamepad;
    private long _lastTick;
    private object? _tickedScene;
    private bool _hasGraphicsFault;
    private PadButtons _suppressedNativeButtons;
    private bool _nativeActive;
    // Keys whose NUI Down was forwarded to MenuFlow and whose Up has not been seen, per source. MenuFlow
    // keeps one held set for all sources, so a release is forwarded only when the other source does not
    // still hold the same key.
    private readonly HashSet<uint> _remoteDown = new();
    private readonly HashSet<uint> _translatedDown = new();
    // Native menu navigation while the controller is grabbed (gamepad-service then sends no keys).
    private const PadButtons MenuConfirmMask = PadButtons.Cross | PadButtons.Triangle | PadButtons.Start;
    private const double MenuRepeatDelaySeconds = 0.4, MenuRepeatIntervalSeconds = 0.12;
    private PadButtons _menuHeld;
    private PadButtons _menuRepeatBlocked;
    private long _menuRepeatAt;
    private TvKeyAction _pendingMenuAction;
    // The gamepad poll the pacing boundary's mapped-pad adapter performed, captured so the timer
    // tick's own input poll is the boundary's poll (one evdev poll per tick, as before).
    private GamepadPollResult? _pacingPadPoll;

    /// <param name="clock">Monotonic timestamp source; default <see cref="Stopwatch.GetTimestamp"/>.</param>
    /// <param name="frequency">Timestamp units per second; default <see cref="Stopwatch.Frequency"/>.</param>
    /// <param name="gamepad">Optional native evdev gamepad adapter merged only during the level scene.</param>
    /// <param name="log">Optional diagnostic sink (used once if the native adapter fails unexpectedly).</param>
    public TvLevelControl(MenuFlow flow, Func<long>? clock = null, long frequency = 0, EvdevGamepadAdapter? gamepad = null,
        Action<string>? log = null)
    {
        Flow = flow;
        _clock = clock ?? Stopwatch.GetTimestamp;
        _frequency = frequency > 0 ? frequency : Stopwatch.Frequency;
        _gamepad = gamepad;
        _log = log;
        _lastTick = _clock();
        // The TV host loop is timer-driven, so the NUI timer repeats the input poll that retail's
        // gWaitForInteractiveFrameTicks do-while repeats internally (func_80027E68,
        // gWaitForInteractiveFrameTicks.c:42-47): each front-end timer tick runs one poll iteration
        // of the boundary through Flow.PollInteractiveFrameTick (Tick below). The game clock is
        // this control's injected clock projected onto the retail 300 ticks/s clock
        // (RetailClock.TicksPerSecond); the mapped-pad poll is the evdev gamepad poll. The scene
        // runs the game frame loop instead, which has its own timing, so only front-end ticks poll
        // the boundary.
        long pacingEpoch = _clock();
        Flow.UseInteractiveFramePacing(() => RetailPacingTicks(pacingEpoch),
            () => _pacingPadPoll = PollGamepad());
    }

    /// <summary>
    /// Retail clock ticks (300/s, RetailClock.TicksPerSecond) since <paramref name="epoch"/> on the
    /// injected clock, in signed 32-bit like gGameClock (D_8009FA60).
    /// </summary>
    private int RetailPacingTicks(long epoch)
    {
        long delta = _clock() - epoch;
        return (int)(delta / _frequency * RetailClock.TicksPerSecond
            + delta % _frequency * RetailClock.TicksPerSecond / _frequency);
    }

    /// <summary>False after an unexpected native adapter exception disabled native input for this run.</summary>
    public bool NativeGamepadEnabled => _gamepad != null;

    public MenuFlow Flow { get; }

    /// <summary>Latest Loadout status message (failed mission load or graphics fault); cleared when no longer relevant.</summary>
    public string? LoadoutStatus => Flow.Screen != MenuScreen.Loadout
        ? null
        : Flow.LastLoadError ?? (_hasGraphicsFault ? GraphicsFaultMessage : null);

    /// <summary>Seconds passed to <see cref="MenuFlow.Advance"/> by the last tick; 0 when it did not advance.</summary>
    public double LastAdvanceSeconds { get; private set; }

    /// <summary>The TV menu flow: Precinct Assault level scene with walker movement, as on Linux.</summary>
    public static MenuFlow CreateFlow(string frontEndPath, string missionDirectory, TextWriter output, TextWriter error,
        string? memoryCardPath = null) =>
        new MenuFlow(frontEndPath, SceneKind.Level, output, error, missionDirectory, enableLevelMovement: true,
            memoryCard: MemoryCardImage.Open(memoryCardPath, error));

    /// <summary>
    /// The TV application start: <see cref="CreateFlow"/>, then the boot profile transfer of
    /// gGameMain.c:222-235 (<see cref="MenuFlow.RunBootProfileTransfer"/>). Retail plays the two boot
    /// movies next (:237-240); this host has no movie player and goes on to the front end.
    /// </summary>
    public static MenuFlow StartFlow(string frontEndPath, string missionDirectory, TextWriter output, TextWriter error,
        string? memoryCardPath = null)
    {
        var flow = CreateFlow(frontEndPath, missionDirectory, output, error, memoryCardPath);
        flow.RunBootProfileTransfer();
        return flow;
    }

    /// <summary>Records an OpenGL ES initialization/draw fault for display on the Loadout panel.</summary>
    public void RecordGraphicsFault() => _hasGraphicsFault = true;

    /// <summary>
    /// Forwards a NUI key. Samsung's gamepad-service also translates controller input into NUI keys
    /// (DeviceName "gamepad-service"). Only in the level scene, and only after the native evdev adapter has
    /// delivered a genuine control event on its current fd, translated Downs of scene pad keys (arrows,
    /// confirm) are dropped because evdev supplies the same controls. Translated Back/Escape/Q Downs are
    /// dropped on every screen so no controller button backs out of menus, quits the application or leaves
    /// a mission; the TV remote stays the only source of those keys. Other keys always pass.
    /// Releases are always forwarded unless the other source still holds the key, so a Down forwarded
    /// before filtering started can never stay stuck.
    /// </summary>
    public TvKeyAction Key(TvKeyState state, string name, int code, string? deviceName = null)
    {
        uint key = MenuFlow.KeyFromTizen(name, code);
        bool translatedGamepad = string.Equals(deviceName, "gamepad-service", StringComparison.Ordinal);
        var own = translatedGamepad ? _translatedDown : _remoteDown;
        var other = translatedGamepad ? _remoteDown : _translatedDown;
        UpdateNativeActive();

        if (state == TvKeyState.Up)
        {
            own.Remove(key);
            if (!other.Contains(key) && !NativeMenuKeyHeld(key)) Flow.HandleKeyRelease(key);
            return TvKeyAction.None;
        }

        if (translatedGamepad && MenuFlow.IsLeaveKey(key))
            return TvKeyAction.None;
        if (translatedGamepad && _nativeActive && Flow.Screen == MenuScreen.Scene && MenuFlow.IsScenePadKey(key))
            return TvKeyAction.None;

        own.Add(key);
        var before = Flow.Screen;
        // Back can arrive between timer polls; sample the scene hold before returning to a menu.
        if (before == MenuScreen.Scene && MenuFlow.IsLeaveKey(key))
        {
            var poll = PollGamepad();
            UpdateNativeActive();
            TrackSceneMenuButtons(poll.Snapshot.Buttons);
        }
        Flow.HandleKey(key);
        if (before != MenuScreen.Scene && Flow.Screen == MenuScreen.Scene && _gamepad != null)
        {
            var poll = PollGamepad();
            UpdateNativeActive();
            _suppressedNativeButtons = poll.Snapshot.Buttons & ~DpadMask;
        }
        else if (Flow.Screen != MenuScreen.Scene)
        {
            _suppressedNativeButtons = PadButtons.None;
        }
        if (Flow.Screen != MenuScreen.Loadout || Flow.LastLoadError is not null)
            _hasGraphicsFault = false;
        if (Flow.Screen == MenuScreen.Quit) return TvKeyAction.Quit;
        return Flow.Screen != MenuScreen.Scene || before != MenuScreen.Scene ? TvKeyAction.Present : TvKeyAction.None;
    }

    /// <summary>
    /// Window focus change; on loss drop NUI holds and neutralize native gamepad. On gain the adapter
    /// reconciles hardware; native buttons (not directions) already held then are suppressed until released
    /// so regaining focus cannot produce a fresh press edge (for example a jump).
    /// </summary>
    public void FocusChanged(bool gained)
    {
        if (!gained)
        {
            Flow.ClearHeldKeys();
            // Releases may go to another window; stale entries would block the other source's release.
            _remoteDown.Clear();
            _translatedDown.Clear();
        }
        var gamepad = _gamepad;
        if (gamepad == null) return;
        try { gamepad.FocusChanged(gained); }
        catch (Exception ex) { DisableGamepad(ex); return; }
        if (gained && Flow.Screen == MenuScreen.Scene)
            _suppressedNativeButtons |= gamepad.Current.Buttons & ~DpadMask;
        else if (gained && gamepad.IsGrabbed)
        {
            PadButtons held = NormalizeMenuButtons(gamepad.Current.Buttons);
            ReleaseNativeMenuKeys(_menuHeld & ~held);
            _menuHeld = held;
            _menuRepeatBlocked = _menuHeld & DpadMask;
            _menuRepeatAt = _clock() + (long)(MenuRepeatDelaySeconds * _frequency);
        }
    }

    /// <summary>
    /// One timer tick: polls native evdev (for drain/discovery/scene input), advances the running
    /// scene by the clock time since the previous tick, and returns true when the scene should be presented.
    /// </summary>
    public bool Tick()
    {
        long now = _clock();
        long elapsed = now - _lastTick;
        _lastTick = now;
        LastAdvanceSeconds = 0;

        // One poll iteration of the retail interactive-frame wait on front-end ticks
        // (gWaitForInteractiveFrameTicks, func_80027E68): the NUI timer repeats the poll that
        // retail's do-while repeats internally, and the boundary publishes the frame time on every
        // poll plus the capped delta with the full-tick base update once five retail ticks passed.
        if (Flow.Screen != MenuScreen.Scene)
            Flow.PollInteractiveFrameTick();
        GamepadPollResult gamepadPoll = _pacingPadPoll ?? PollGamepad();
        _pacingPadPoll = null;
        UpdateNativeActive();

        if (Flow.Screen != MenuScreen.Scene)
        {
            _tickedScene = null;
            _suppressedNativeButtons = PadButtons.None;
            NavigateMenuNatively(gamepadPoll.Snapshot.Buttons, now);
            if (Flow.Screen == MenuScreen.Scene) return true;
            // One front-end frame of the interactive screen loop (func_80027EE4,
            // gRunInteractiveScreenLoop.c:57-59): the host steps the front-end mixer with the delta
            // MenuFlow raises here, so menu voices decay like retail's func_800462D0.
            if (elapsed > 0) Flow.AdvanceFrontEnd((double)elapsed / _frequency);
            return false;
        }

        TrackSceneMenuButtons(gamepadPoll.Snapshot.Buttons);
        _suppressedNativeButtons &= gamepadPoll.Snapshot.Buttons;
        PadButtons nativeButtons = gamepadPoll.Snapshot.Buttons & ~_suppressedNativeButtons;

        object? scene = (object?)Flow.Level ?? Flow.Preview;
        if (!ReferenceEquals(scene, _tickedScene)) { _tickedScene = scene; return true; }
        if (elapsed > 0)
        {
            LastAdvanceSeconds = (double)elapsed / _frequency;
            Flow.Advance(LastAdvanceSeconds, nativeButtons, gamepadPoll.Snapshot.AnalogPad);
        }
        return true;
    }

    /// <summary>
    /// Returns and clears what the window has to do after native menu navigation in the last ticks
    /// (<see cref="TvKeyAction.Present"/> when a menu changed, like a remote key press).
    /// </summary>
    public TvKeyAction TakeMenuAction()
    {
        var action = _pendingMenuAction;
        _pendingMenuAction = TvKeyAction.None;
        return action;
    }

    private static PadButtons NormalizeMenuButtons(PadButtons buttons) =>
        (buttons & DpadMask) | ((buttons & MenuConfirmMask) != 0 ? PadButtons.Cross : PadButtons.None);

    private bool NativeMenuKeyHeld(uint key)
    {
        // Scene buttons are merged as pad input, not as normalized menu keys. In particular,
        // native Cross must not own Return, which maps to Triangle during gameplay.
        if (Flow.Screen == MenuScreen.Scene) return false;
        foreach (var (button, name) in MenuKeys)
            if ((_menuHeld & button) != 0 && MenuFlow.KeyFromTizen(name, 0) == key) return true;
        return false;
    }

    private void ReleaseNativeMenuKeys(PadButtons released)
    {
        foreach (var (button, name) in MenuKeys)
        {
            uint key = MenuFlow.KeyFromTizen(name, 0);
            if ((released & button) != 0 && !_remoteDown.Contains(key) && !_translatedDown.Contains(key))
                Flow.HandleKeyRelease(key);
        }
    }

    private void TrackSceneMenuButtons(PadButtons buttons)
    {
        PadButtons held = _gamepad is { IsGrabbed: true } ? NormalizeMenuButtons(buttons) : PadButtons.None;
        ReleaseNativeMenuKeys(_menuHeld & ~held);
        _menuHeld = held;
        // A direction first observed in gameplay must be released before menu repeats can start.
        _menuRepeatBlocked = held & DpadMask;
    }

    /// <summary>
    /// While the controller is grabbed, Samsung's gamepad-service delivers no keys, so the menus read
    /// the controller directly: D-pad = arrows (repeating while held), Cross/Triangle/Start = OK.
    /// There is deliberately no controller Back; the TV remote steps back and quits.
    /// </summary>
    private void NavigateMenuNatively(PadButtons buttons, long now)
    {
        if (_gamepad is not { IsGrabbed: true })
        {
            ReleaseNativeMenuKeys(_menuHeld);
            _menuHeld = PadButtons.None;
            _menuRepeatBlocked = PadButtons.None;
            return;
        }
        // Every confirm button acts as OK (Return); held state is tracked on the normalized buttons.
        PadButtons held = NormalizeMenuButtons(buttons);
        PadButtons pressed = held & ~_menuHeld;
        PadButtons released = _menuHeld & ~held;
        _menuHeld = held;
        _menuRepeatBlocked &= held;
        ReleaseNativeMenuKeys(released);

        PadButtons repeating = held & DpadMask & ~_menuRepeatBlocked;
        if ((pressed & DpadMask) != 0)
            _menuRepeatAt = now + (long)(MenuRepeatDelaySeconds * _frequency);
        else if (repeating != 0 && now >= _menuRepeatAt)
        {
            pressed |= repeating;
            _menuRepeatAt = now + (long)(MenuRepeatIntervalSeconds * _frequency);
        }

        foreach (var (button, name) in MenuKeys)
        {
            if ((pressed & button) == 0 || Flow.Screen == MenuScreen.Scene) continue;
            Flow.HandleKey(MenuFlow.KeyFromTizen(name, 0));
            _pendingMenuAction = TvKeyAction.Present;
            if (Flow.Screen != MenuScreen.Loadout || Flow.LastLoadError is not null)
                _hasGraphicsFault = false;
        }
        if (Flow.Screen == MenuScreen.Scene)
        {
            // The confirm that started the mission is still held: it must not fire or jump.
            _suppressedNativeButtons = buttons & ~DpadMask;
            _menuRepeatBlocked = held & DpadMask;
        }
    }

    private static readonly (PadButtons Button, string Name)[] MenuKeys =
    {
        (PadButtons.Up, "Up"), (PadButtons.Down, "Down"), (PadButtons.Left, "Left"), (PadButtons.Right, "Right"),
        (PadButtons.Cross, "Return"),
    };

    private GamepadPollResult PollGamepad()
    {
        var gamepad = _gamepad;
        if (gamepad != null)
        {
            try { return gamepad.Poll(); }
            catch (Exception ex) { DisableGamepad(ex); }
        }
        return new GamepadPollResult(GamepadSnapshot.Disconnected, PadButtons.None);
    }

    /// <summary>
    /// Tracks whether translated NUI pad keys are being filtered. When filtering starts, translated pad-key
    /// Downs forwarded earlier are released (their Up would otherwise be the only way to clear them).
    /// </summary>
    private void UpdateNativeActive()
    {
        bool active = _gamepad is { } g && g.Current.Connected && g.HasDeliveredInput;
        if (active && !_nativeActive)
        {
            var held = new List<uint>();
            foreach (uint key in _translatedDown)
                if (MenuFlow.IsScenePadKey(key)) held.Add(key);
            foreach (uint key in held)
            {
                _translatedDown.Remove(key);
                if (!_remoteDown.Contains(key) && !NativeMenuKeyHeld(key)) Flow.HandleKeyRelease(key);
            }
        }
        _nativeActive = active;
    }

    private void DisableGamepad(Exception ex)
    {
        var gamepad = _gamepad;
        _gamepad = null;
        _nativeActive = false;
        _suppressedNativeButtons = PadButtons.None;
        _log?.Invoke("native gamepad disabled after unexpected error: " + ex);
        try { gamepad?.Dispose(); }
        catch (Exception disposeEx) { _log?.Invoke("native gamepad dispose failed: " + disposeEx.Message); }
    }
}
