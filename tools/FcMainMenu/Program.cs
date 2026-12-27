using System.Diagnostics;
using System.Runtime.InteropServices;
using FutureCop.Assets;
using FutureCop.View;
using FcMainMenu;

const int width = 640, height = 480;
// Scene, labels and audio share one validated archive resolution (MenuArchive.PrepareLaunch), so an
// explicit PA/CONFT.MIS or corrupt local file falls through to CW/FE.MIS consistently for all three.
var launch = MenuArchive.PrepareLaunch(args.FirstOrDefault(), Environment.GetEnvironmentVariable("FC_MENU_SCENE"),
    AppContext.BaseDirectory, Console.Out, Console.Error,
    memoryCardPath: MenuArchive.MemoryCardPath(Environment.GetEnvironmentVariable("FC_MEMORY_CARD")));
var labels = launch.Labels;
var flow = launch.Flow;
var menu = flow.Menu;
// Retail main-menu backdrop: descriptor 1 of FE.MIS (gSetupFrontEndMenus.c:159, gComposeScreenSlices
// func_800826AC blocks 3 and 4). Null keeps the flat-fill failure path in RenderMenuFrame.
var backdrop = FrontEndBackdrop.TryLoad(labels.UnavailablePath == null ? labels.ArchivePath : null);
// Retail panel backdrops (todo 275): every other menu panel composes the descriptor its retail menu
// descriptor carries at +3 (MenuFlow.BackdropDescriptorFor, gSetupFrontEndMenus.c unk03 values).
// Loaded lazily and cached per descriptor because TryLoad re-reads and decodes the archive; null
// keeps DrawPanel's flat fill (no archive, or a screen retail draws without a front-end backdrop).
var panelBackdrops = new Dictionary<int, FrontEndBackdrop?>();
FrontEndBackdrop? PanelBackdrop(int descriptor)
{
    if (!panelBackdrops.TryGetValue(descriptor, out var cached))
    {
        cached = FrontEndBackdrop.TryLoad(labels.UnavailablePath == null ? labels.ArchivePath : null, descriptor);
        panelBackdrops[descriptor] = cached;
    }
    return cached;
}
using var window = MenuWindow.Open(width, height);
if (window == null) { Console.Error.WriteLine("Cannot open X11 display."); return; }
// gGameMain.c:222-235: pump the boot profile transfer on the slot-1 card before the intro movies
// and front-end loop so saved global audio/stereo/preset options apply to MenuAudio once started.
flow.RunBootProfileTransfer();
// gGameMain.c:237-240: after the profile transfer the boot shows the EA logo and then
// Movies\Intro.wve (mode 4, y 0 and y 0x18) before the front-end loop starts (gGameMain.c:248).
// The boot reads the same validated FE.MIS as the backdrop above; its disc root is one directory
// above the archive's CW directory (BootMovieSequence.DiscFilesDirectory).
string? discFiles = labels.UnavailablePath == null ? BootMovieSequence.DiscFilesDirectory(labels.ArchivePath) : null;
// One movie audio transport for the whole session - the boot sequence and the front-end clips of
// gUpdateAndDrawFrontEndMenu.c:376-382: SoundMixer voices 22/23 (0x400000 / 0x800000, mode-4 pitch
// 0x800 = 22050 Hz) streamed to pw-play, pacing video frame deadlines off that audio clock. When
// pw-play cannot start there is no retail pacing source: TryStart has already reported the error on
// stderr, so the movies are skipped instead of being paced off the host stopwatch (todo 286, Kai
// decision 2026-12-20).
MovieAudio? movieAudio = null;
if (discFiles != null && Directory.Exists(discFiles))
{
    movieAudio = MovieAudio.TryStart();
    if (movieAudio != null)
    {
        // FrameTickMovieClock accounts each waited vblank in D_8009FA2C (gFrameCallback.c:60 adds 5
        // per frame callback; the demux deadline spin of gMovieStreamDemux.c:185-187 waits one
        // gVSyncWait(0) per pass), so gPlayMovieClip.c:59 corrects the idle deadline by the
        // playback's elapsed frame ticks instead of a host stopwatch.
        var movieClock = new FrameTickMovieClock(flow, movieAudio.Clock);
        Console.WriteLine("Boot movie: Escape, Enter, Space or X skips the running movie.");
        // A key press reports the watched Cross bit (gMovieStreamDemux.c:102-113), so the demux aborts
        // the running movie the way retail does; the next movie of the sequence starts fresh.
        BootMovieSequence.Run(discFiles, new WindowMovieSink(window), movieClock,
            BootMovieSequence.SkipPadPoll(window.TakeSkipKeyPress));
        // gUpdateAndDrawFrontEndMenu.c:376-382: the movie a deferred transition captured (cwrules.wve
        // of gSelectCrimeWar2P, brf*.wve of a Crime War row) is played by gPlayMovieClip
        // (func_80082DDC) with layout 1 before the transition switch, through the same transport and
        // the window's host IMovieVideoSurface page-conversion bridge (gPlayVideoFile.c:156-227,245-309),
        // so mode-0x26 narrow clips keep the retail page-conversion bit and menu surround.
        flow.FrontEndMovies = new FrontEndMoviePlayer(discFiles, new WindowMovieSink(window), movieClock)
        {
            PollPad = BootMovieSequence.SkipPadPoll(window.TakeSkipKeyPress),
            VideoSurface = window.MovieSurface,
        };
    }
}
MenuAudio? audio = launch.AudioArchivePath != null ? MenuAudio.TryStart(launch.AudioArchivePath) : null;
SoundMixer? frontEndMixer = audio?.Mixer;
// The one-player hub's options row drives the three volume words and the preview voice of this
// mixer (gHandleMusicPreviewMenu.c:95-152); gExitOptionsRestoreSound stops the preview on the way out.
flow.FrontEndMixer = frontEndMixer;
// gPlayMovieClip.c:45,57 brackets every front-end clip with func_80047690: the disable halts all
// voices (gSoundHaltAllVoices(0)) - MenuFlow stops the front-end mixer itself - and this handler
// stops the music stream; the enable restarts the stream (gStartVagmAudioStream(1)) without
// reviving the halted effect voices.
flow.AudioPlaybackEnabledChanged += enabled => audio?.SetPlaybackEnabled(enabled);
LevelAudio? levelAudio = null;
flow.SceneEntered += () => {
    audio?.Dispose(); audio = null;
    flow.FrontEndMixer = null;
    levelAudio?.Dispose(); levelAudio = null;
    if (flow.Level != null)
    {
        levelAudio = LevelAudio.TryStart(flow.Level.MissionPath);
        // Todo 86 and the positional world sfx: the scene's world-sound producers (enemy fire, elevator end sounds) and the
        // pad accept/deny cue play through the level mixer.
        flow.Level.SfxMixer = levelAudio?.Mixer;
    }
};
flow.MatchEnded += () => { levelAudio?.Dispose(); levelAudio = null; };
flow.SceneLeft += () => {
    levelAudio?.Dispose(); levelAudio = null;
    audio = launch.AudioArchivePath != null ? MenuAudio.TryStart(launch.AudioArchivePath) : null;
    frontEndMixer = audio?.Mixer ?? frontEndMixer;
    flow.FrontEndMixer = frontEndMixer;
};
flow.MenuSoundTriggered += id => audio?.PlayMenuSound(id);
// gRunInteractiveScreenLoop.c:57-59: every front-end frame runs func_800462D0 on the front-end
// mixer before the menu update, so held menu voices decay and become stealable over time.
flow.FrontEndTicksAdvanced += ticks => audio?.StepMenuVoices(ticks);
flow.SceneStartSoundTriggered += id => { if (frontEndMixer != null) levelAudio?.PlayMenuSound(id, frontEndMixer); };
flow.WeaponSoundTriggered += ev => levelAudio?.HandleWeaponSound(ev);
// The level mixer gets no LevelTicksAdvanced step: LevelScene (SfxMixer above) runs func_800462D0
// once per frame itself (gRunGameFrameLoop.c:172); a second step doubles timers and priority decay.
Console.WriteLine("Arrows: navigate / move and turn in the level; Space: jump; Tab: camera; Enter: accept; Escape: back; Q: quit.");
// FC_FRAME_LOG=<file> writes one CSV line per frame so pacing is measured, not guessed.
MenuFlow.Profile = Environment.GetEnvironmentVariable("FC_FRAME_LOG") is { Length: > 0 };
using var frameLog = MenuFlow.Profile
    ? new StreamWriter(Environment.GetEnvironmentVariable("FC_FRAME_LOG")!) { AutoFlush = false }
    : null;
frameLog?.WriteLine("frame,period_ms,draw_ms,render_ms,present_ms,level_ms,hud_ms,blit_ms,alloc_lvl_kb,alloc_hud_kb,alloc_blit_kb,packets,cells,alloc_mb,gc0,gc2,scene");
// The frame wait is retail's interactive-loop pacing function gWaitForInteractiveFrameTicks
// (func_80027E68, gWaitForInteractiveFrameTicks.c:37-55) instead of a fixed sleep budget: it polls
// the input until the game clock advanced five ticks since the base, publishes gFrameTime on every
// poll and caps only the stored delta at 0x12C. The host clock is the Stopwatch projected onto the
// retail 300 ticks/s clock (RetailClock.TicksPerSecond, one tick is a 1/300 s unit); the
// mapped-pad poll is the X11 event pump, which dispatches the keys the way gUpdateMappedPadWords
// refreshes gPadWords. The 1 ms yield between polls is a host adaptation (the PS1 polls
// back-to-back on hardware); the poll mechanics are the retail ones. Five ticks at 300 ticks/s is
// the same 60 Hz frame budget the fixed sleep used to hold.
long pacingEpoch = Stopwatch.GetTimestamp();
bool windowClosed = false;
flow.UseInteractiveFramePacing(
    () => (int)(long)(Stopwatch.GetElapsedTime(pacingEpoch).TotalSeconds * RetailClock.TicksPerSecond),
    () => { if (!window.Pump(flow)) windowClosed = true; Thread.Sleep(1); });
long frameIndex = 0;
long lastFrame = Stopwatch.GetTimestamp();
long previousFrameStart = lastFrame;
// The scene identity the entry-frame guard compares against, captured before the pacing wait: the
// wait's input poll dispatches keys like retail's gUpdateMappedPadWords, and a key that enters the
// scene during the wait must still leave that entry frame unadvanced.
var priorLevel = flow.Level;
var priorPreview = flow.Preview;
while (true) {
    long now = Stopwatch.GetTimestamp();
    double periodMs = Stopwatch.GetElapsedTime(previousFrameStart, now).TotalMilliseconds;
    previousFrameStart = now;
    if (!window.Pump(flow)) break;
    if (flow.Screen == MenuScreen.Scene &&
        ReferenceEquals(priorLevel, flow.Level) && ReferenceEquals(priorPreview, flow.Preview))
        flow.Advance(Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds);
    else
        // One front-end frame of the interactive screen loop (func_80027EE4): the sound voice update
        // of that frame reaches the front-end mixer through FrontEndTicksAdvanced.
        flow.AdvanceFrontEnd(Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds);
    var screen = flow.Screen;
    if (screen == MenuScreen.Quit) break;
    double drawMs = 0;
    if (screen == MenuScreen.Main) window.Draw(menu, labels.UnavailablePath, backdrop);
    else if (screen == MenuScreen.Scene) {
        long drawStart = Stopwatch.GetTimestamp();
        window.DrawScene(flow);
        drawMs = Stopwatch.GetElapsedTime(drawStart).TotalMilliseconds;
    }
    else if (flow.Panel(labels.Lookup) is { } panel)
    {
        PanelBackdropPresentation.Draw(flow, panel, labels.UnavailablePath, PanelBackdrop, window.DrawPanel);
    }
    if (frameLog != null) {
        frameLog.WriteLine($"{frameIndex},{periodMs:F2},{drawMs:F2},{MenuWindow.LastSceneRenderMs:F2},{MenuWindow.LastScenePresentMs:F2},{MenuFlow.MsLevel:F2},{MenuFlow.MsHud:F2},{MenuFlow.MsBlit:F2},{MenuFlow.BytesLevel / 1024.0:F1},{MenuFlow.BytesHud / 1024.0:F1},{MenuFlow.BytesBlit / 1024.0:F1},{MenuFlow.Packets},{MenuFlow.Cells},{GC.GetTotalAllocatedBytes(false) / 1048576.0:F3},{GC.CollectionCount(0)},{GC.CollectionCount(2)},{screen}");
        if ((++frameIndex % 60) == 0) frameLog.Flush();
    }
    lastFrame = now;
    priorLevel = flow.Level;
    priorPreview = flow.Preview;
    // gWaitForInteractiveFrameTicks: poll the input until five retail ticks passed since the base.
    flow.WaitForInteractiveFrameTicks();
    if (windowClosed) break;
}
frameLog?.Flush();
levelAudio?.Dispose();
movieAudio?.Dispose();
audio?.Dispose();

sealed class MovieAudio : IDisposable
{
    private const int ChunkFrames = 441; // 20 ms at 22050 Hz (mode-4 pitch 0x800)
    private readonly Process process;
    private readonly SoundMixer mixer;
    private readonly SoundMixerMovieClock clock;
    private readonly CancellationTokenSource cts = new();
    private readonly Task writer;

    private MovieAudio(Process process, SoundMixer mixer)
    {
        this.process = process;
        this.mixer = mixer;
        this.clock = mixer.CreateMovieAudioClock();
        this.writer = Task.Run(WriteLoop);
    }

    public IMovieAudioClock Clock => clock;

    public static MovieAudio? TryStart()
    {
        try
        {
            var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
            var start = new ProcessStartInfo("pw-play") { RedirectStandardInput = true, UseShellExecute = false };
            foreach (var arg in new[] { "--raw", "--rate", SoundMixer.DefaultOutputSampleRate.ToString(), "--channels", "2", "--format", "s16", "--latency", "40ms", "-" })
                start.ArgumentList.Add(arg);
            var proc = Process.Start(start) ?? throw new InvalidOperationException("Could not start pw-play.");
            if (!LinuxAudioPipe.TryLimit(proc.StandardInput.BaseStream))
                Console.Error.WriteLine("Audio pipe size could not be limited; movie audio may be delayed.");
            return new MovieAudio(proc, mixer);
        }
        catch (Exception ex) when (ex is IOException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
        {
            Console.Error.WriteLine($"Movie audio unavailable: {ex.Message}");
            return null;
        }
    }

    private void WriteLoop()
    {
        var pcm = new short[ChunkFrames * 2];
        var bytes = new byte[pcm.Length * 2];
        bool pipeAlive = true;
        try
        {
            while (!cts.IsCancellationRequested)
            {
                mixer.MixInto(pcm);
                if (pipeAlive && !process.HasExited)
                {
                    try
                    {
                        Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                        process.StandardInput.BaseStream.Write(bytes);
                        process.StandardInput.BaseStream.Flush();
                        continue;
                    }
                    catch (IOException) { pipeAlive = false; }
                    catch (ObjectDisposedException) { pipeAlive = false; }
                    catch (InvalidOperationException) { pipeAlive = false; }
                }
                Thread.Sleep(20);
            }
        }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        cts.Cancel();
        mixer.StopMovieAudio();
        mixer.StopAll();
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        try { writer.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        process.Dispose();
        cts.Dispose();
    }
}

sealed class MenuAudio : IDisposable
{
    private const int ChunkFrames = 285; // ~20 ms at 14260 Hz
    private readonly Process process;
    private readonly short[] musicSamples;
    private readonly SoundMixer? sfxMixer;
    private readonly CancellationTokenSource cts = new();
    private readonly Task writer;
    private volatile bool _playbackEnabled = true;

    private MenuAudio(Process process, short[] musicSamples, SoundMixer? sfxMixer)
    {
        this.process = process;
        this.musicSamples = musicSamples;
        this.sfxMixer = sfxMixer;
        this.writer = Task.Run(WriteLoop);
    }

    public static MenuAudio? TryStart(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            short[] samples = Array.Empty<short>();
            try { samples = MenuMusic.Decode(bytes); }
            catch (InvalidDataException ex) { Console.Error.WriteLine($"Menu music unavailable: {ex.Message}"); }
            SoundMixer? mixer = null;
            try
            {
                var bank = SoundBank.FromMisBytes(bytes);
                if (bank.HighTable.Count > 0)
                    mixer = new SoundMixer(bank, MenuMusic.SampleRate);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                Console.Error.WriteLine($"Menu SFX unavailable: {ex.Message}");
            }
            if (samples.Length == 0 && mixer == null) return null;
            var start = new ProcessStartInfo("pw-play") { RedirectStandardInput = true, UseShellExecute = false };
            foreach (var arg in new[] { "--raw", "--rate", MenuMusic.SampleRate.ToString(), "--channels", "2", "--format", "s16", "--latency", "40ms", "-" })
                start.ArgumentList.Add(arg);
            var proc = Process.Start(start) ?? throw new InvalidOperationException("Could not start pw-play.");
            if (!LinuxAudioPipe.TryLimit(proc.StandardInput.BaseStream))
                Console.Error.WriteLine("Audio pipe size could not be limited; effects may be delayed.");
            return new MenuAudio(proc, samples, mixer);
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
        {
            Console.Error.WriteLine($"Menu music unavailable: {ex.Message}");
            return null;
        }
    }

    public SoundMixer? Mixer => sfxMixer;
    public void PlayMenuSound(byte soundId) => sfxMixer?.PlayEffect(soundId);
    /// <summary>One front-end frame's gUpdateSoundVoiceAssignments (func_800462D0) on the menu mixer.</summary>
    public void StepMenuVoices(int ticks) => sfxMixer?.StepTicks(ticks);

    /// <summary>
    /// gSetAudioPlaybackEnabled (func_80047690) around a front-end movie clip (gPlayMovieClip.c:45,57):
    /// false halts the music stream with the voices (gSoundHaltAllVoices(0),
    /// gSetAudioPlaybackEnabled.c:37), true restarts it (gStartVagmAudioStream(1), :35). The stream
    /// resumes at its current position - the C evidence does not show a rewind - and the pipe keeps
    /// receiving silence while halted, like the SPU outputs silence with its voices keyed off.
    /// </summary>
    public void SetPlaybackEnabled(bool enabled) => _playbackEnabled = enabled;

    private void WriteLoop()
    {
        var pcm = new short[ChunkFrames * 2];
        var bytes = new byte[pcm.Length * 2];
        int musicPos = 0;
        try
        {
            while (!cts.IsCancellationRequested && !process.HasExited)
            {
                if (_playbackEnabled && musicSamples.Length >= 2)
                {
                    int remaining = pcm.Length;
                    int dst = 0;
                    while (remaining > 0)
                    {
                        int avail = Math.Min(remaining, musicSamples.Length - musicPos);
                        Array.Copy(musicSamples, musicPos, pcm, dst, avail);
                        dst += avail;
                        remaining -= avail;
                        musicPos += avail;
                        if (musicPos >= musicSamples.Length) musicPos = 0;
                    }
                }
                else
                {
                    Array.Clear(pcm, 0, pcm.Length);
                }
                sfxMixer?.MixAdditive(pcm);
                Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                process.StandardInput.BaseStream.Write(bytes);
                process.StandardInput.BaseStream.Flush();
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        cts.Cancel();
        sfxMixer?.StopAll();
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        try { writer.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        process.Dispose();
        cts.Dispose();
    }
}

sealed class LevelAudio : IDisposable
{
    private const int ChunkFrames = 441; // 20 ms at 22050 Hz
    private readonly Process process;
    private readonly SoundMixer mixer;
    private readonly CancellationTokenSource cts = new();
    private readonly Task writer;

    private LevelAudio(Process process, SoundMixer mixer)
    {
        this.process = process;
        this.mixer = mixer;
        this.writer = Task.Run(WriteLoop);
    }

    public static LevelAudio? TryStart(string missionPath)
    {
        try
        {
            var bank = SoundBank.FromMisFile(missionPath);
            var mixer = new SoundMixer(bank, SoundMixer.DefaultOutputSampleRate);
            var start = new ProcessStartInfo("pw-play") { RedirectStandardInput = true, UseShellExecute = false };
            foreach (var arg in new[] { "--raw", "--rate", SoundMixer.DefaultOutputSampleRate.ToString(), "--channels", "2", "--format", "s16", "--latency", "40ms", "-" })
                start.ArgumentList.Add(arg);
            var proc = Process.Start(start) ?? throw new InvalidOperationException("Could not start pw-play.");
            if (!LinuxAudioPipe.TryLimit(proc.StandardInput.BaseStream))
                Console.Error.WriteLine("Audio pipe size could not be limited; effects may be delayed.");
            return new LevelAudio(proc, mixer);
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
        {
            Console.Error.WriteLine($"Level SFX unavailable: {ex.Message}");
            return null;
        }
    }

    /// <summary>The level mixer the scene plays positional world SFX and pad cues through.</summary>
    public SoundMixer Mixer => mixer;

    public void PlayMenuSound(byte id, SoundMixer frontEnd) => mixer.PlayTransferredHigh(id, frontEnd);

    public void HandleWeaponSound(WeaponSoundEvent ev) => LevelScene.PlayWeaponSound(mixer, ev);

    private void WriteLoop()
    {
        var pcm = new short[ChunkFrames * 2];
        var bytes = new byte[pcm.Length * 2];
        try
        {
            while (!cts.IsCancellationRequested && !process.HasExited)
            {
                mixer.MixInto(pcm);
                Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                process.StandardInput.BaseStream.Write(bytes);
                process.StandardInput.BaseStream.Flush();
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        cts.Cancel();
        mixer.StopAll();
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        try { writer.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        process.Dispose();
        cts.Dispose();
    }
}

sealed class MenuWindow : IDisposable
{
    private const string Lib = "libX11.so.6";
    [DllImport(Lib)] private static extern IntPtr XOpenDisplay(string? name);
    [DllImport(Lib)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(Lib)] private static extern IntPtr XRootWindow(IntPtr display, int screen);
    [DllImport(Lib)] private static extern IntPtr XDefaultGC(IntPtr display, int screen);
    [DllImport(Lib)] private static extern IntPtr XDefaultVisual(IntPtr display, int screen);
    [DllImport(Lib)] private static extern IntPtr XCreateImage(IntPtr display, IntPtr visual, uint depth, int format, int offset, IntPtr data, uint width, uint height, int pad, int bytesPerLine);
    [DllImport(Lib)] private static extern int XPutImage(IntPtr display, IntPtr window, IntPtr gc, IntPtr image, int sx, int sy, int dx, int dy, uint width, uint height);
    [DllImport(Lib)] private static extern int XFree(IntPtr data);
    [DllImport(Lib)] private static extern IntPtr XCreateSimpleWindow(IntPtr display, IntPtr parent, int x, int y, uint width, uint height, uint borderWidth, ulong border, ulong background);
    [DllImport(Lib)] private static extern int XSelectInput(IntPtr display, IntPtr window, long mask);
    [DllImport(Lib)] private static extern int XStoreName(IntPtr display, IntPtr window, string name);
    [DllImport(Lib)] private static extern int XMapWindow(IntPtr display, IntPtr window);
    [DllImport(Lib)] private static extern int XPending(IntPtr display);
    [DllImport(Lib)] private static extern int XNextEvent(IntPtr display, byte[] ev);
    [DllImport(Lib)] private static extern int XPeekEvent(IntPtr display, byte[] ev);
    [DllImport(Lib)] private static extern int XkbSetDetectableAutoRepeat(IntPtr display, int detectable, out int supported);
    [DllImport(Lib)] private static extern int XSetForeground(IntPtr display, IntPtr gc, ulong color);
    [DllImport(Lib)] private static extern int XFillRectangle(IntPtr display, IntPtr window, IntPtr gc, int x, int y, uint width, uint height);
    [DllImport(Lib)] private static extern int XDrawString(IntPtr display, IntPtr window, IntPtr gc, int x, int y, string text, int length);
    [DllImport(Lib)] private static extern int XTextWidth(IntPtr font, string text, int length);
    [DllImport(Lib)] private static extern IntPtr XLoadQueryFont(IntPtr display, string name);
    [DllImport(Lib)] private static extern int XSetFont(IntPtr display, IntPtr gc, IntPtr fontId);
    [DllImport(Lib)] private static extern int XFreeFont(IntPtr display, IntPtr font);
    [DllImport(Lib)] private static extern int XFlush(IntPtr display);
    [DllImport(Lib)] private static extern int XDestroyWindow(IntPtr display, IntPtr window);
    [DllImport(Lib)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(Lib)] private static extern IntPtr XCreatePixmap(IntPtr display, IntPtr drawable, uint width, uint height, uint depth);
    [DllImport(Lib)] private static extern int XFreePixmap(IntPtr display, IntPtr pixmap);
    [DllImport(Lib)] private static extern IntPtr XCreateGC(IntPtr display, IntPtr drawable, ulong valuemask, IntPtr values);
    [DllImport(Lib)] private static extern int XFreeGC(IntPtr display, IntPtr gc);
    [DllImport(Lib)] private static extern int XGetGeometry(IntPtr display, IntPtr drawable, out IntPtr root, out int x, out int y,
        out uint w, out uint h, out uint border, out uint depth);
    // XRender gives the upscale for free: the whole frame is drawn at 640x480 into a pixmap and
    // composited onto the window with a scale transform, so resizing the window scales the picture
    // while the internal resolution stays low.
    private const string RenderLib = "libXrender.so.1";
    [DllImport(RenderLib)] private static extern IntPtr XRenderFindVisualFormat(IntPtr display, IntPtr visual);
    [DllImport(RenderLib)] private static extern IntPtr XRenderCreatePicture(IntPtr display, IntPtr drawable, IntPtr format, ulong valuemask, IntPtr attributes);
    [DllImport(RenderLib)] private static extern void XRenderSetPictureTransform(IntPtr display, IntPtr picture, int[] transform);
    [DllImport(RenderLib)] private static extern void XRenderSetPictureFilter(IntPtr display, IntPtr picture, string filter, IntPtr parameters, int count);
    [DllImport(RenderLib)] private static extern void XRenderComposite(IntPtr display, int op, IntPtr src, IntPtr mask, IntPtr dst,
        int srcX, int srcY, int maskX, int maskY, int dstX, int dstY, uint width, uint height);
    [DllImport(RenderLib)] private static extern void XRenderFreePicture(IntPtr display, IntPtr picture);

    /// <summary>The drawable every drawing call targets: the offscreen pixmap when scaling is possible.</summary>
    private IntPtr Target => pixmap != IntPtr.Zero ? pixmap : window;

    private readonly IntPtr display, window, gc, font;
    private readonly int width, height;
    private IntPtr pixmap, windowGc, windowPicture, pixmapPicture;
    private int outWidth, outHeight;
    private bool _needsRedraw;
    private bool _sizeDirty = true;
    private static readonly int KeyCodeOffset = IntPtr.Size == 8 ? 84 : 48;

    /// <summary>
    /// Drains the pending X events once during the blocking boot playback and reports whether a skip
    /// key was pressed: Escape (9), Return (36), KpEnter (104), Space (65) or X (53, the port's Cross
    /// key, MenuFlow.cs:1078). The menu loop (Pump) does not run until the movie ends, so these events
    /// would otherwise stay queued; a resize or expose seen here is remembered for the first menu
    /// frame.
    /// </summary>
    public bool TakeSkipKeyPress()
    {
        const uint KeyEscape = 9, KeyEnter = 36, KeyX = 53, KeySpace = 65, KeyKpEnter = 104;
        bool skip = false;
        while (XPending(display) > 0)
        {
            XNextEvent(display, ev);
            switch (BitConverter.ToInt32(ev))
            {
                case 2:
                    uint key = BitConverter.ToUInt32(ev, KeyCodeOffset);
                    if (key is KeyEscape or KeyEnter or KeyKpEnter or KeySpace or KeyX) skip = true;
                    break;
                case 12: _needsRedraw = true; break;
                case 22: _needsRedraw = true; _sizeDirty = true; break;
            }
        }
        return skip;
    }

    /// <summary>
    /// Drains the resize and expose events of the blocking boot playback, so the next presented movie
    /// frame is composited at the window's current size (the menu loop's Pump has not run yet). Only
    /// ConfigureNotify (22) and Expose (12) are consumed: any other event stays queued for
    /// <see cref="TakeSkipKeyPress"/> and Pump, which keeps the skip-key path untouched. The kind
    /// filter is <see cref="ResizePump"/>; the X11 calls stay here.
    /// </summary>
    private void PumpResize()
    {
        var pump = new ResizePump();
        while (XPending(display) > 0)
        {
            XPeekEvent(display, nextEvent);
            int kind = BitConverter.ToInt32(nextEvent);
            if (!pump.Next(kind))
                return;
            _needsRedraw = true;
            if (kind == ResizePump.ConfigureNotify)
                _sizeDirty = true;
            XNextEvent(display, nextEvent);
        }
    }

    /// <summary>
    /// True once after a resize or expose, so the caller knows it must repaint at the new size.
    /// Reading it clears the flag.
    /// </summary>
    public bool TakeRedrawRequest()
    {
        bool wanted = _needsRedraw;
        _needsRedraw = false;
        return wanted;
    }
    /// <summary>Split of the last <see cref="DrawScene"/> call: scene render and X11 present (ms).</summary>
    public static double LastSceneRenderMs, LastScenePresentMs;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly byte[] ev = new byte[192];
    private readonly byte[] nextEvent = new byte[192];
    private readonly bool detectableRepeat;
    private byte[]? scenePixels;
    private GCHandle scenePin;
    private IntPtr sceneImage;
    private byte[]? menuRgb;
    private byte[]? menuPixels;
    private GCHandle menuPin;
    private IntPtr menuImage;
    /// <summary>Renders the production menu-frame raster (main menu and panels) and uploads it to the target.</summary>
    private void DrawMenuBackground(FrontEndBackdrop? backdrop, MenuPanel? panel = null)
    {
        menuRgb ??= new byte[width * height * 3];
        menuPixels ??= new byte[width * height * 4];
        if (menuImage == IntPtr.Zero)
        {
            menuPin = GCHandle.Alloc(menuPixels, GCHandleType.Pinned);
            menuImage = XCreateImage(display, XDefaultVisual(display, XDefaultScreen(display)), 24, 2, 0,
                menuPin.AddrOfPinnedObject(), (uint)width, (uint)height, 32, 0);
            if (menuImage == IntPtr.Zero) { menuPin.Free(); throw new InvalidOperationException("Could not create X11 image."); }
        }
        X11PanelLayout.RenderFrame(menuRgb, backdrop, panel);
        // Feed the host page-conversion surface's displayed 320x256 RGB555 page from the rendered
        // menu raster so gPlayVideoFile.c:156-227 captures the live menu surround for mode-0x26 clips.
        movieSurface.CaptureFromRgb24(menuRgb, width, height, 2);
        FrameBlit.RgbToBgrx(menuRgb, width, height, menuPixels, 1);
        XPutImage(display, Target, DrawGc, menuImage, 0, 0, 0, 0, (uint)width, (uint)height);
    }
    private readonly MovieVideoPageSurface movieSurface;
    private byte[]? moviePixels;
    private GCHandle moviePin;
    private IntPtr movieImage;
    /// <summary>Host framebuffer bridge for gPlayVideoFile's 0x24 page-conversion path.</summary>
    public IMovieVideoSurface MovieSurface => movieSurface;
    /// <summary>True while a mode-0x26 clip is presenting through <see cref="MovieSurface"/>.</summary>
    public bool IsMoviePageConversionActive => movieSurface.IsConversionActive;
    private MenuWindow(IntPtr d, IntPtr w, IntPtr g, IntPtr f, int width, int height, bool detectableRepeat)
    {
        display = d; window = w; gc = g; font = f; this.width = width; this.height = height; this.detectableRepeat = detectableRepeat;
        movieSurface = new MovieVideoPageSurface(DrawMoviePageRgb888, DrawMoviePageRgb555);
    }
    public static MenuWindow? Open(int width, int height) {
        var d = XOpenDisplay(null); if (d == IntPtr.Zero) return null;
        int screen = XDefaultScreen(d);
        var w = XCreateSimpleWindow(d, XRootWindow(d, screen), 0, 0, (uint)width, (uint)height, 0, 0, 0);
        XStoreName(d, w, "Future Cop - Main Menu (prototype)");
        XSelectInput(d, w, (1 << 0) | (1 << 1) | (1 << 15) | (1 << 17) | (1 << 21));
        bool detectableRepeat = XkbSetDetectableAutoRepeat(d, 1, out int supported) != 0 && supported != 0;
        XMapWindow(d, w);
        var g = XDefaultGC(d, screen);
        var f = XLoadQueryFont(d, "9x15bold");
        if (f == IntPtr.Zero) f = XLoadQueryFont(d, "fixed");
        if (f != IntPtr.Zero) XSetFont(d, g, Marshal.ReadIntPtr(f, IntPtr.Size));
        var window = new MenuWindow(d, w, g, f, width, height, detectableRepeat);
        // Scaling is optional: without XRender the app falls back to the plain 640x480 window.
        window.SetupScaledTarget();
        return window;
    }
    public bool Pump(MenuFlow flow) {
        int keyOffset = KeyCodeOffset;
        int timeOffset = IntPtr.Size == 8 ? 56 : 28;
        while (XPending(display) > 0) {
            XNextEvent(display, ev);
            switch (BitConverter.ToInt32(ev)) {
                case 2: flow.HandleKey(BitConverter.ToUInt32(ev, keyOffset)); break;
                case 3:
                    // Without detectable repeat, X11 sends a synthetic release/press pair.
                    if (!detectableRepeat && XPending(display) > 0) {
                        XPeekEvent(display, nextEvent);
                        if (BitConverter.ToInt32(nextEvent) == 2 &&
                            BitConverter.ToUInt32(nextEvent, keyOffset) == BitConverter.ToUInt32(ev, keyOffset) &&
                            BitConverter.ToUInt32(nextEvent, timeOffset) == BitConverter.ToUInt32(ev, timeOffset)) break;
                    }
                    flow.HandleKeyRelease(BitConverter.ToUInt32(ev, keyOffset));
                    break;
                case 10: flow.ClearHeldKeys(); break; // FocusOut
                // ConfigureNotify (22) and Expose (12) mean the window was resized or uncovered:
                // the frame has to be recomposited at the new size.
                case 12: _needsRedraw = true; break;
                case 22: _needsRedraw = true; _sizeDirty = true; break;
                case 17: case 33: return false;
            }
        }
        return true;
    }
    /// <summary>
    /// Creates the offscreen pixmap the frame is drawn into. Everything renders at the retail
    /// 640x480 into this pixmap; <see cref="Present"/> scales it onto whatever size the window has,
    /// so growing the window enlarges the picture without raising the internal resolution.
    /// </summary>
    private void SetupScaledTarget()
    {
        var format = XRenderFindVisualFormat(display, XDefaultVisual(display, XDefaultScreen(display)));
        if (format == IntPtr.Zero) return;
        pixmap = XCreatePixmap(display, window, (uint)width, (uint)height, 24);
        if (pixmap == IntPtr.Zero) return;
        // The GC for the pixmap must match its depth; the default GC is tied to the window.
        windowGc = XCreateGC(display, pixmap, 0, IntPtr.Zero);
        if (windowGc == IntPtr.Zero) { XFreePixmap(display, pixmap); pixmap = IntPtr.Zero; return; }
        if (font != IntPtr.Zero) XSetFont(display, windowGc, Marshal.ReadIntPtr(font, IntPtr.Size));
        pixmapPicture = XRenderCreatePicture(display, pixmap, format, 0, IntPtr.Zero);
        windowPicture = XRenderCreatePicture(display, window, format, 0, IntPtr.Zero);
        if (pixmapPicture == IntPtr.Zero || windowPicture == IntPtr.Zero)
        {
            if (pixmapPicture != IntPtr.Zero) XRenderFreePicture(display, pixmapPicture);
            if (windowPicture != IntPtr.Zero) XRenderFreePicture(display, windowPicture);
            pixmapPicture = windowPicture = IntPtr.Zero;
            XFreeGC(display, windowGc);
            windowGc = IntPtr.Zero;
            XFreePixmap(display, pixmap);
            pixmap = IntPtr.Zero;
            return;
        }
        // Bilinear keeps the low resolution from turning into hard blocks when the window grows.
        // The filter belongs to the source picture, because the transform samples it.
        XRenderSetPictureFilter(display, pixmapPicture, "bilinear", IntPtr.Zero, 0);
        outWidth = outHeight = 0;
    }

    /// <summary>The GC the drawing helpers use: the pixmap's when scaling is active.</summary>
    private IntPtr DrawGc => windowGc != IntPtr.Zero ? windowGc : gc;

    /// <summary>
    /// Composites the 640x480 pixmap onto the window, scaled to the current window size. A 1:1
    /// window is a plain copy, so nothing changes for the default 640x480 case.
    /// </summary>
    private void Present()
    {
        if (pixmap == IntPtr.Zero || pixmapPicture == IntPtr.Zero || windowPicture == IntPtr.Zero)
        {
            XFlush(display);
            return;
        }
        if (FrameScale.NeedsRefresh(_sizeDirty, outWidth, outHeight))
        {
            if (XGetGeometry(display, window, out _, out _, out _, out uint w, out uint h, out _, out _) == 0)
            {
                XFlush(display);
                return;
            }
            _sizeDirty = false;
            int targetW = (int)w, targetH = (int)h;
            if (targetW <= 0) targetW = width;
            if (targetH <= 0) targetH = height;
            if (targetW != outWidth || targetH != outHeight)
            {
                outWidth = targetW;
                outHeight = targetH;
                // The transform maps destination pixels back to the 640x480 source (scale by
                // source/target, 16.16 fixed point); the filter choice rides along with it.
                FrameScale scale = FrameScale.Compute(width, height, targetW, targetH);
                XRenderSetPictureTransform(display, pixmapPicture, scale.Transform);
                XRenderSetPictureFilter(display, pixmapPicture, scale.Filter, IntPtr.Zero, 0);
            }
        }
        // Composite the whole window area; the source transform stretches the 640x480 frame over it.
        XRenderComposite(display, 3 /* PictOpSrc */, pixmapPicture, IntPtr.Zero, windowPicture,
            0, 0, 0, 0, 0, 0, (uint)outWidth, (uint)outHeight);
        XFlush(display);
    }

    /// <summary>True when the window now needs a redraw because its size changed.</summary>
    private bool PollResize()
    {
        if (XGetGeometry(display, window, out _, out _, out _, out uint w, out uint h, out _, out _) == 0) return false;
        if ((int)w == outWidth && (int)h == outHeight) return false;
        outWidth = (int)w;
        outHeight = (int)h;
        return true;
    }

    private void Text(string text, int y, ulong color) {
        TextAt(text, (width - MeasureText(text)) / 2, y, color);
    }
    private int MeasureText(string text) =>
        font == IntPtr.Zero ? text.Length * 6 : XTextWidth(font, text, text.Length);

    private void TextAt(string text, int x, int y, ulong color) {
        XSetForeground(display, DrawGc, color);
        XDrawString(display, Target, DrawGc, x, y * 2 + 14, text, text.Length);
    }
    private void DrawFileNotice(string? path, int y)
    {
        foreach (string line in X11PanelLayout.FileNotice(path, width, MeasureText))
        {
            Text(line, y, 0xff8080);
            y += 8;
        }
    }

    public void Draw(MainMenu menu, string? unavailableArchive, FrontEndBackdrop? backdrop = null) {
        // Retail front-end picture (gComposeScreenSlices func_800826AC, backdrop descriptor 1);
        // RenderMenuFrame keeps the flat-fill base for the no-archive case.
        DrawMenuBackground(backdrop);
        Text("CRIME WAR", 56, 0x73c5ff); Text("PRECINCT ASSAULT", 108, 0x73c5ff); Text("MEMORY CARD", 160, 0x73c5ff);
        int[] pulse = { 0x14, 0x18, 0x1c, 0x1f, 0x1c, 0x18, 0x14, 0x10 };
        int v = pulse[(int)(clock.ElapsedMilliseconds / 64 % pulse.Length)];
        ulong selected = (ulong)((v * 255 / 31) << 16 | (v * 255 / 31) << 8 | 255);
        for (int i = 0; i < menu.Entries.Count; i++) {
            var e = menu.Entries[i]; if (e.Enabled) Text(e.Text, e.Y, i == menu.SelectedIndex ? selected : 0xffffff);
        }
        Text("UP / DOWN: SCROLL      ENTER: ACCEPT", 218, 0xc0c0c0);
        DrawFileNotice(unavailableArchive, 4);
        Present();
    }
    public void DrawPanel(MenuPanel panel, string? unavailableArchive, string? failedMission, FrontEndBackdrop? backdrop = null) {
        // Retail panel backdrop (todo 275): the composed descriptor picture over the flat fill;
        // RenderMenuFrame keeps the 0x10182e flat fill when no backdrop is available.
        DrawMenuBackground(backdrop, panel);
        Text(panel.Heading, 50, 0x73c5ff);
        if (panel.Round is { } round) Text(round, 68, 0xffffff);
        foreach (var row in X11PanelLayout.Rows(panel.Entries, panel.Selected, width, MeasureText))
            TextAt(row.Text, row.X, row.Y, row.Color);
        Text(panel.Hint, 218, 0xc0c0c0);
        DrawFileNotice(unavailableArchive, 4);
        DrawFileNotice(failedMission, 155);
        Present();
    }
    public void DrawScene(MenuFlow flow) {
        if (sceneImage == IntPtr.Zero) {
            scenePixels = new byte[width * height * 4];
            scenePin = GCHandle.Alloc(scenePixels, GCHandleType.Pinned);
            sceneImage = XCreateImage(display, XDefaultVisual(display, XDefaultScreen(display)), 24, 2, 0,
                scenePin.AddrOfPinnedObject(), (uint)width, (uint)height, 32, 0);
            if (sceneImage == IntPtr.Zero) { scenePin.Free(); throw new InvalidOperationException("Could not create X11 image."); }
        }
        long renderStart = Stopwatch.GetTimestamp();
        flow.RenderScene(scenePixels!, 2);
        LastSceneRenderMs = Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds;
        long presentStart = Stopwatch.GetTimestamp();
        XPutImage(display, Target, DrawGc, sceneImage, 0, 0, 0, 0, (uint)width, (uint)height);
        Present();
        LastScenePresentMs = Stopwatch.GetElapsedTime(presentStart).TotalMilliseconds;
    }
    private void EnsureMovieImage() {
        if (movieImage != IntPtr.Zero) return;
        moviePixels = new byte[width * height * 4];
        moviePin = GCHandle.Alloc(moviePixels, GCHandleType.Pinned);
        movieImage = XCreateImage(display, XDefaultVisual(display, XDefaultScreen(display)), 24, 2, 0,
            moviePin.AddrOfPinnedObject(), (uint)width, (uint)height, 32, 0);
        if (movieImage == IntPtr.Zero) { moviePin.Free(); throw new InvalidOperationException("Could not create X11 image."); }
    }
    private void PresentMoviePixels() {
        XPutImage(display, Target, DrawGc, movieImage, 0, 0, 0, 0, (uint)width, (uint)height);
        // A resize seen during playback must reach this frame, not the first menu frame: the size
        // refresh below recomposites at the current window size with the menu's XRender scale.
        PumpResize();
        Present();
    }
    /// <summary>
    /// Presents the visible 320x240 slice of a 320x256 RGB888 movie page (gPlayVideoFile.c:203-226
    /// prepared surround or composited narrow clip frame) scaled 2x into the 640x480 window.
    /// </summary>
    private void DrawMoviePageRgb888(byte[] rgb888) {
        EnsureMovieImage();
        FrameBlit.RgbToBgrx(rgb888, MovieVideoModes.Width, FrontEndBackdrop.Height, moviePixels!, 2);
        PresentMoviePixels();
    }
    /// <summary>
    /// Presents the visible 320x240 slice of the restored 320x256 RGB555 display page
    /// (gPlayVideoFile.c:282-308) scaled 2x into the 640x480 window.
    /// </summary>
    private void DrawMoviePageRgb555(ushort[] rgb555) {
        // Expand RGB555 without clearing the cutout (displayMode 0) so the restored page displays verbatim.
        DrawMoviePageRgb888(MovieVideoModes.Prepare(rgb555, 0));
    }
    /// <summary>
    /// Presents one decoded movie frame (320x192) scaled 2x into the 640x480 window at the retail
    /// draw coordinate (gGameMain.c:237 y 0 for the logo, :240 y 0x18 for Intro.wve), the rest black.
    /// </summary>
    public void DrawMovieFrame(MdecFrame frame, int x, int y) {
        EnsureMovieImage();
        Array.Clear(moviePixels!);
        int dx0 = x * 2, dy0 = y * 2;
        for (int sy = 0; sy < frame.Height; sy++) {
            int py = dy0 + sy * 2;
            if (py < 0 || py + 1 >= height) continue;
            for (int sx = 0; sx < frame.Width; sx++) {
                int px = dx0 + sx * 2;
                if (px < 0 || px + 1 >= width) continue;
                int argb = frame.Argb[sy * frame.Width + sx];
                byte r = (byte)(argb >> 16), g = (byte)(argb >> 8), b = (byte)argb;
                int d0 = (py * width + px) * 4, d1 = d0 + width * 4;
                moviePixels![d0] = b; moviePixels[d0 + 1] = g; moviePixels[d0 + 2] = r;
                moviePixels[d0 + 4] = b; moviePixels[d0 + 5] = g; moviePixels[d0 + 6] = r;
                moviePixels[d1] = b; moviePixels[d1 + 1] = g; moviePixels[d1 + 2] = r;
                moviePixels[d1 + 4] = b; moviePixels[d1 + 5] = g; moviePixels[d1 + 6] = r;
            }
        }
        PresentMoviePixels();
    }
    public void Dispose() {
        if (movieImage != IntPtr.Zero) XFree(movieImage);
        if (moviePin.IsAllocated) moviePin.Free();
        if (pixmapPicture != IntPtr.Zero) XRenderFreePicture(display, pixmapPicture);
        if (windowPicture != IntPtr.Zero) XRenderFreePicture(display, windowPicture);
        if (windowGc != IntPtr.Zero) XFreeGC(display, windowGc);
        if (pixmap != IntPtr.Zero) XFreePixmap(display, pixmap);
        if (sceneImage != IntPtr.Zero) XFree(sceneImage);
        if (scenePin.IsAllocated) scenePin.Free();
        if (menuImage != IntPtr.Zero) XFree(menuImage);
        if (menuPin.IsAllocated) menuPin.Free();
        if (font != IntPtr.Zero) XFreeFont(display, font);
        XDestroyWindow(display, window); XCloseDisplay(display);
    }
}

/// <summary>Routes movie draws of <see cref="BootMovieSequence"/> and <see cref="FrontEndMoviePlayer"/> into the X11 window.</summary>
sealed class WindowMovieSink : IMovieFrameSink
{
    private readonly MenuWindow window;
    private MovieDrawRequest current;
    public WindowMovieSink(MenuWindow window) => this.window = window;
    public void Begin(MovieDrawRequest draw) => current = draw;
    public void Present(MdecFrame frame)
    {
        // When gPlayVideoFile's 0x24 page-conversion path is active (mode 0x26 narrow clips),
        // MenuWindow.MovieSurface already composited the frame onto the RGB888 page with the
        // converted menu surround and presented it. Wide mode-4 draws keep DrawMovieFrame verbatim.
        if (!window.IsMoviePageConversionActive)
            window.DrawMovieFrame(frame, current.X, current.Y);
    }
    public void End(MovieDrawRequest draw) { }
}
