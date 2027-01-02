#nullable enable
using System;
using System.Diagnostics;
using FutureCop.Assets;
using FutureCop.Gpu;
using FutureCop.Gpu.SceneBridge;
using FutureCop.View;

namespace FcMainMenu;

/// <summary>Connects one MenuFlow mission to one GLView's callbacks.</summary>
internal sealed class GpuLevelSession
{
    // MenuFlow input and ticks run on the UI thread under sceneLock. After a tick changed the frame
    // the UI thread emits it outside sceneLock (under emitLock) into a free frame slot, and the
    // context thread uploads and submits its own slot, so neither waits for the other's frame work.
    // Lock order: sceneLock, then emitLock, then slotLock.
    private readonly object sceneLock = new();
    private readonly object emitLock = new();
    private readonly object slotLock = new();
    private readonly TvLevelControl control;
    private LevelScene? scene;
    private volatile Exception? graphicsFault;
    private FrameState? submitted;
    private int width = LevelScene.Width, height = LevelScene.Height;
    private long refresh;

    /// <summary>One emitted frame: the command stream, the HUD layer and the VRAM it samples.</summary>
    private sealed class FrameSlot
    {
        internal readonly SceneCommandEmitter Emitter = new();
        internal readonly Vram Textures = new();
        // The HUD stays the software one (InGameHud), painted into a premultiplied overlay layer
        // (InGameHud.LayerBytes) that the renderer lays over the scene.
        internal readonly byte[] Hud = new byte[GlEs2Renderer.OverlayBytes];
        internal VisualState Visual;
        internal long? VramRevision;
        /// <summary>Equal serials mean equal HUD layers, so an unchanged layer is not uploaded again.</summary>
        internal long HudSerial;
        internal long? EmitTicks, SnapshotTicks;
    }

    // readySlot/currentSlot are guarded by slotLock. Emission writes a slot that is neither the one
    // the context thread draws (currentSlot) nor the finished one it has not taken yet (readySlot);
    // only the context thread moves currentSlot (to readySlot). The rest is guarded by emitLock.
    private readonly FrameSlot[] slots = { new(), new(), new() };
    private int readySlot = -1, currentSlot = -1;
    private VisualState? emitted;
    private readonly byte[] lastHud = new byte[GlEs2Renderer.OverlayBytes];
    private long hudSerial;

    // These are used only by the serialized GL context callbacks.
    private GlEs2Renderer? renderer;
    private long? uploadedVramRevision;
    private long uploadedHudSerial = -1;
    private int viewportWidth, viewportHeight;
    /// <summary>Offscreen resolution as a multiple of 320x240 (see GlEs2Renderer.SetPresentScale).</summary>
    private const int PresentScale = 1;

    private readonly record struct VisualState(
        LevelCamera Camera, LevelCamera? SecondCamera, (int X, int Y, int Z) Position, int Angle, int Frame, bool DrawMech, long VramRevision,
        int FrameTime);
    private readonly record struct FrameState(VisualState Visual, int Width, int Height, long Refresh);

    internal GpuLevelMetrics Metrics { get; } = new(Stopwatch.GetTimestamp());

    internal GpuLevelSession(TvLevelControl control)
    {
        this.control = control;
        scene = control.Flow.Level ?? throw new InvalidOperationException("No mission to render.");
        scene.Sink = slots[0].Emitter;
    }

    internal TvKeyAction Key(TvKeyState state, string name, int code, string? deviceName = null)
    {
        lock (sceneLock)
        {
            if (scene is null) return TvKeyAction.None;
            var action = control.Key(state, name, code, deviceName);
            if (control.Flow.Screen != MenuScreen.Scene || !ReferenceEquals(scene, control.Flow.Level))
                DetachScene();
            return action;
        }
    }

    // Focus is forwarded even after the scene was detached (Back, graphics fault) but before the view
    // is closed: the native gamepad and MenuFlow must still be neutralized or reconciled.
    internal void FocusLost()
    {
        lock (sceneLock) control.FocusChanged(false);
    }

    internal void FocusGained()
    {
        lock (sceneLock) control.FocusChanged(true);
    }

    internal bool Tick()
    {
        long waitStart = Stopwatch.GetTimestamp();
        long wait, steps;
        long? simulation;
        bool needsFrame;
        VisualState? changed = null;
        lock (sceneLock)
        {
            long acquired = Stopwatch.GetTimestamp();
            if (scene is null) return false;
            wait = acquired - waitStart;
            long before = scene.WalkerSteps;
            long start = Stopwatch.GetTimestamp();
            control.Tick();
            long elapsed = Stopwatch.GetTimestamp() - start;
            simulation = control.LastAdvanceSeconds > 0 ? elapsed : null;
            steps = scene.WalkerSteps - before;
            var state = GetFrameState(scene);
            if (graphicsFault is null) changed = state.Visual;
            needsFrame = state != submitted;
        }
        // Only this thread ticks the scene, so it can be read here without sceneLock. A frame the
        // context thread has not taken yet is replaced: it always draws the newest.
        if (changed is { } visual)
        {
            try
            {
                lock (emitLock)
                {
                    if (scene is { } level && visual != emitted) EmitFrame(level, visual);
                }
            }
            catch (Exception ex)
            {
                // Record after releasing emitLock: RecordGraphicsFault takes sceneLock.
                RecordGraphicsFault(ex);
                Metrics.RecordTick(wait, simulation, steps);
                return false;
            }
        }
        Metrics.RecordTick(wait, simulation, steps);
        return needsFrame;
    }

    internal void Stop()
    {
        lock (sceneLock) DetachScene();
    }

    // Called with sceneLock held; emitLock keeps a running emission from re-attaching its sink.
    private void DetachScene()
    {
        lock (emitLock)
        {
            if (scene is not null) scene.Sink = null;
            scene = null;
        }
        graphicsFault = null;
    }

    private void RecordGraphicsFault(Exception fault)
    {
        lock (sceneLock)
        {
            if (scene is not null) graphicsFault ??= fault;
        }
    }

    // Called by the UI timer. The GL callback only stores the exception.
    internal Exception? ReturnToLoadoutAfterGraphicsFault()
    {
        if (graphicsFault is null) return null;
        Exception fault;
        lock (sceneLock)
        {
            if (graphicsFault is not { } pending) return null;
            fault = pending;
            DetachScene();
        }
        control.Flow.LeaveScene();
        return fault;
    }

    internal void RequestFrame()
    {
        lock (sceneLock) refresh++;
    }

    internal void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        lock (sceneLock)
        {
            this.width = width;
            this.height = height;
        }
    }

    private FrameState GetFrameState(LevelScene level)
    {
        var (position, angle, frame) = level.WalkerRenderPose;
        // The retail frame clock (gFrameTime) is part of the visual state: enemies, effects and
        // animated textures change with every advanced tick even while the player's camera and
        // pose stay put, so a still player must not freeze the picture.
        return new FrameState(
            new VisualState(control.Flow.Camera, level.SecondPlayer is null ? null : control.Flow.SecondCamera,
                position, angle, frame, level.DrawMech, level.Vram.Revision, control.Flow.Globals.FrameTime),
            width, height, refresh);
    }

    internal bool Initialize(Func<IGpuApi> getApi)
    {
        // Init can announce a new context without a matching terminate on the old one.
        // GL names from that context belong to it, even if the new context reuses their values.
        renderer = null;
        uploadedVramRevision = null;
        viewportWidth = viewportHeight = 0;
        lock (sceneLock)
        {
            submitted = null;
            if (scene is null || graphicsFault is not null) return false;
        }

        GlEs2Renderer candidate;
        try
        {
            // The renderer defaults to opaque black, matching the software scene's clear. The scene
            // is drawn at the PS1's own 320x240 and scaled onto the window: the original picture,
            // and the TV's GPU fills about 77k pixels per layer instead of a full-HD window.
            candidate = new GlEs2Renderer(getApi());
            candidate.SetPresentScale(PresentScale);
            // A new context starts without the HUD layer; hand it the last painted one.
            uploadedHudSerial = -1;
        }
        catch (Exception ex)
        {
            RecordGraphicsFault(ex);
            return false;
        }

        lock (sceneLock)
        {
            if (scene is not null)
            {
                renderer = candidate;
                return true;
            }
        }
        // Stop won the race with GL setup. Delete in this callback while its context is current.
        candidate.Dispose();
        return false;
    }

    internal bool Draw()
    {
        if (renderer is not { } activeRenderer) return false;
        try { return DrawFrame(activeRenderer); }
        catch (Exception ex)
        {
            RecordGraphicsFault(ex);
            return false;
        }
    }

    private bool DrawFrame(GlEs2Renderer activeRenderer)
    {
        long? emitTicks = null, snapshotTicks = null;
        long sceneWait, publishWait;
        long waitStart = Stopwatch.GetTimestamp();
        FrameState frame;
        FrameSlot slot;
        lock (sceneLock)
        {
            sceneWait = Stopwatch.GetTimestamp() - waitStart;
            if (scene is null || graphicsFault is not null) return false;
            // A context that draws before any tick emitted a frame emits the first one itself.
            lock (emitLock)
            {
                bool none;
                lock (slotLock) none = readySlot < 0 && currentSlot < 0;
                if (none) EmitFrame(scene, GetFrameState(scene).Visual);
            }
            lock (slotLock)
            {
                if (readySlot >= 0)
                {
                    currentSlot = readySlot;
                    readySlot = -1;
                    emitTicks = slots[currentSlot].EmitTicks;
                    snapshotTicks = slots[currentSlot].SnapshotTicks;
                }
                slot = slots[currentSlot];
            }
            frame = new FrameState(slot.Visual, width, height, refresh);
        }

        long uploadStart = Stopwatch.GetTimestamp();
        if (uploadedVramRevision != slot.VramRevision)
        {
            activeRenderer.ClearTextures();
            uploadedVramRevision = slot.VramRevision;
        }
        int uploads = slot.Emitter.UploadNewTextures(activeRenderer, slot.Textures);
        long submitStart = Stopwatch.GetTimestamp();
        if (frame.Width != viewportWidth || frame.Height != viewportHeight)
        {
            activeRenderer.SetViewport(frame.Width, frame.Height);
            viewportWidth = frame.Width;
            viewportHeight = frame.Height;
        }
        if (slot.HudSerial != uploadedHudSerial)
        {
            activeRenderer.SetOverlay(slot.Hud);
            uploadedHudSerial = slot.HudSerial;
        }
        activeRenderer.Render(slot.Emitter.Stream);
        long submitTicks = Stopwatch.GetTimestamp() - submitStart;

        waitStart = Stopwatch.GetTimestamp();
        lock (sceneLock)
        {
            publishWait = Stopwatch.GetTimestamp() - waitStart;
            if (scene is null) return false;
            submitted = frame;
        }
        Metrics.RecordSubmission(activeRenderer.LastTriangleCount, activeRenderer.LastDrawCalls, uploads,
            sceneWait, publishWait, snapshotTicks, emitTicks, submitTicks, submitStart - uploadStart);
        return true;
    }

    /// <summary>
    /// Emits the scene's frame into the slot the context thread is not drawing and marks it ready:
    /// the command stream of LevelScene.Render, the mission HUD (MenuFlow.PaintLevelHud, the
    /// software frame's own HUD pass) as overlay layer, and a VRAM copy when the scene's VRAM
    /// changed since that slot's last one. Called with emitLock held, by the thread that ticks the
    /// scene or with sceneLock held.
    /// </summary>
    private void EmitFrame(LevelScene level, VisualState visual)
    {
        int index;
        lock (slotLock)
        {
            index = 0;
            while (index == currentSlot || index == readySlot) index++;
        }
        var slot = slots[index];
        slot.SnapshotTicks = null;
        if (slot.VramRevision != visual.VramRevision)
        {
            long snapshotStart = Stopwatch.GetTimestamp();
            level.Vram.CopyTo(slot.Textures);
            slot.Emitter.ResetTextures();
            slot.VramRevision = visual.VramRevision;
            slot.SnapshotTicks = Stopwatch.GetTimestamp() - snapshotStart;
        }
        long start = Stopwatch.GetTimestamp();
        slot.Emitter.BeginFrame();
        level.Sink = slot.Emitter;
        MenuFlow.RenderLevelViews(level, visual.Camera, visual.SecondCamera);
        long scene = Stopwatch.GetTimestamp();
        Array.Clear(slot.Hud);
        control.Flow.PaintLevelHud(slot.Hud);
        long hud = Stopwatch.GetTimestamp();
        if (!slot.Hud.AsSpan().SequenceEqual(lastHud))
        {
            slot.Hud.CopyTo(lastHud, 0);
            hudSerial++;
        }
        slot.HudSerial = hudSerial;
        long end = Stopwatch.GetTimestamp();
        slot.EmitTicks = end - start;
        Metrics.RecordEmitPhases(scene - start, hud - scene, end - hud);
        slot.Visual = visual;
        lock (slotLock) readySlot = index;
        emitted = visual;
    }

    internal void Terminate()
    {
        var previous = renderer;
        renderer = null;
        uploadedVramRevision = null;
        lock (sceneLock) submitted = null;
        previous?.Dispose();
    }
}
