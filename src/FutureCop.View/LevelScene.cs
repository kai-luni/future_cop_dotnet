using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// Camera of the level view: orbit around the mech pivot layered with the retail chase-camera
/// preset state (<c>D_8009AEC4[0..6]</c> / <c>D_8009AD08</c>, <c>src/game/800569EC.c:232-246,305-513</c>).
/// </summary>
/// <param name="Yaw">Orbit yaw in degrees, used only before this view has a chase record.</param>
/// <param name="Elevation">Base elevation in degrees above the horizon, used only before this view has a chase record.</param>
/// <param name="Distance">Base eye distance from the pivot in model units (world units / 16), used only before this view has a chase record.</param>
/// <param name="PresetState">Retail chase-camera preset state <c>0..6</c> (<c>info-&gt;state</c>).</param>
public sealed record LevelCamera(double Yaw = 30.0, double Elevation = 35.0, int Distance = 0x1C00, int PresetState = 0)
{
    /// <summary>
    /// Applies the retail preset offset for <see cref="PresetState"/> on top of this orbit camera.
    /// Preset 0 returns this camera unchanged.
    /// </summary>
    public LevelCamera ResolvePreset()
    {
        int state = ((PresetState % ChaseCameraState.PresetCount) + ChaseCameraState.PresetCount) % ChaseCameraState.PresetCount;
        if (state == 0) return this;
        var preset = ChaseCameraState.GetPreset(state);
        double yaw = ((Yaw + preset.YawOffsetDegrees) % 360.0 + 360.0) % 360.0;
        double elevation = Math.Clamp(Elevation + preset.ElevationOffsetDegrees, 5.0, 85.0);
        int distance = Math.Max(0x400, Distance + preset.DistanceOffsetModelUnits);
        return new LevelCamera(yaw, elevation, distance, state);
    }
}

/// <summary>
/// One retirement effect of the player unit: the kind-7 request func_80058C3C queues from
/// gRetirePlayerUnit.c:97, with the world position it was spawned at (the child's +0x5C aim point)
/// and its age in ticks.
/// </summary>
public sealed record PlayerDeathEffect(int Kind, int X, int Y, int Z, int Age);

/// <summary>
/// First runnable start of a Precinct Assault map: the retail terrain of the mission (GRDB grid +
/// Ctil sections, drawn through the ported layer-1 path: cell window func_80064460, grid projection
/// func_800646BC, cell walk func_80065134 and packet emit func_800648E8) with the player walker
/// (PlayerForm) at the clip-rect centre in the static viewer, or at the mission spawn for WALK.
/// The software rasterizer only turns the emitted packets into pixels; it is a viewer, not a GPU port.
/// </summary>
public sealed partial class LevelScene
{
    public const int Width = 320;
    public const int Height = 240;
    /// <summary>GTE H. func_80063FF8 encodes the 1-player view cone |x| &lt;= 0.3125 z, |y| &lt;= 0.234 z,
    /// i.e. 160/H and 120/H with H = 0x200 on the 320 x 240 screen.</summary>
    public const int Focal = 0x200;
    /// <summary>
    /// Solo GTE OFX/OFY (gRunScreenModule.c:80, <c>gSetGeomOffsetAndH(0xA0, 0x78, 0x200)</c> for one
    /// player). The view passes and <c>LevelSceneParticles.ProjectPointTile</c> read the OFX of
    /// <see cref="ViewPass"/>; this constant stays as the solo default.
    /// </summary>
    private const int Ofx = 160 << 16, Ofy = 120 << 16;

    /// <summary>Split-screen GTE OFX: <c>gSetGeomOffsetAndH(0x50, ...)</c> when gPlayerCount != 1 (gRunScreenModule.c:80).</summary>
    internal const int SplitOfx = 0x50 << 16;

    /// <summary>Width of one split-screen sub-screen: the draw area of gSubmitRenderFrame.c:251-289.</summary>
    internal const int SubScreenWidth = 0xA0;

    private readonly MisFile _file;
    private readonly TextureBank _textures;
    /// <summary>
    /// The 3DTA texture animations of the loaded mission, stepped once per frame like the retail
    /// list <c>D_8009F564</c> (func_800136C8, called with gFrameDelta from 8002703C.c:113).
    /// </summary>
    private readonly TextureAnimationSet _textureAnimations;
    private readonly ModelWaveAnimationSet _modelWaves;
    // The wave phase clock, retail gFrameTime (D_8009FAA4): gStepGameplayFrameTime samples the raw
    // gGameClock in its wait loop (gStepGameplayFrameTime.c:66-72) and gStepAnimations hands that
    // absolute time to func_800135C0 (gStepAnimations.c:79), so the wave bytes follow the raw
    // clock, not the smoothed, 0x3C-capped gFrameDelta (gStepGameplayFrameTime.c:73-95). The host
    // frame ticks are the raw elapsed ticks with the fractional remainder carried, and MenuFlow
    // passes that raw diff as rawClockDelta even when a hitch above 60 ticks caps the simulation
    // delta, so accumulating it reproduces gFrameTime exactly. The scene itself applies no cap and
    // no smoothing; the focus override rebinds only the simulation delta (LevelSceneCameraOverride).
    private int _modelWaveFrameTime;
    private IReadOnlyList<PlayerPart> _parts;
    private readonly Dictionary<int, Dictionary<int, TextureRecord>> _texByModel = new();
    private readonly Dictionary<int, Model> _modelsById = new();
    private readonly Dictionary<int, short[]> _widthsByModelId = new();
    // D_8009FA58: the player entities the trigger tests read, keyed by actor record id (12 / 16).
    private readonly Dictionary<int, PlayerTarget> _playerTargets = new();
    private readonly List<ICsacNodeId?> _playerSlots = new(2);
    private MechBody? _secondPlayer;
    private int _secondPlayerId;
    private PlayerUnit? _secondPlayerUnit;
    // Per-frame scratch storage. The old draw queue allocated closures and used a LINQ sort; the
    // terrain vertex buffer and packet lists were also recreated. Reuse them between frames.
    private readonly List<DrawItem> _drawQueue = new();
    // Test observation (pkg-1229 census): the distinct model ids the current render pass queued
    // through QueueModel, cleared at the start of each pass like the draw queue itself.
    private readonly HashSet<int> _passModelIds = new();
    private readonly byte[] _vertexBuffer = new byte[TerrainRender.VertexBufferBytes];
    private readonly List<uint[]> _packets = new();
    private ScreenVertex[] _projectedScratch = Array.Empty<ScreenVertex>();
    private readonly List<TexturedFace> _facesScratch = new();

    /// <summary>One queued primitive of the painter's-order pass: a terrain packet, a model face or a beam quad.</summary>
    private struct DrawItem
    {
        public int Key;
        public int Order;
        public uint[]? Packet;
        public TexturedFace Face;
        public Model? Model;
        /// <summary>When true, <see cref="Face"/> is a flat untextured beam quad drawn in <see cref="BeamColour"/>.</summary>
        public bool BeamQuad;
        public uint BeamColour;
        /// <summary>When true, draws a kind-0x5E point tile (<c>gDrawObjectPointTiles</c>).</summary>
        public bool PointTile;
        public int TileX;
        public int TileY;
        public int TileSize;
        public bool TileSemi;
        /// <summary>
        /// Bits 5..6 of the tile's 0xE1 draw-mode word, or -1 when it has none (flags8D &amp; 0x08
        /// alone) and the GPU's previous mode is used, resolved in <c>DrawPointTile</c>.
        /// </summary>
        public int TileAbr;
        /// <summary>Index of the tile in <c>LastPointTiles</c>, where the resolved mode is written back.</summary>
        public int TileIndex;
    }
    private readonly uint[] _texpages = TerrainRender.DefaultTexpages();
    private readonly int _mechCx, _mechCy, _mechCz;

    public LevelMap Map { get; }
    public string MissionPath { get; }
    /// <summary>World position in world units, y up.</summary>
    public (int X, int Y, int Z) MechWorld { get; private set; }
    private MechBody? _walker;
    private FutureCop.Game.Mech.MechWorld? _walkerWorld;
    private bool _animateWalker;
    private PlayerUnit? _playerUnit;
    private LevelEnemyFire? _enemyFire;

    /// <summary>
    /// The player entity of the solo session (8005908C), created with the walker in
    /// <see cref="AttachWalker"/>. Its health word feeds the HUD armour gauge and its retire/respawn
    /// state gates the walker update, so the scene can lose the level instead of running on.
    /// </summary>
    public PlayerUnit? PlayerUnit => _playerUnit;

    /// <summary>
    /// The mission's second type-1 player record (id 16 in CONFT.MIS): the entity gInitPlayerUnit
    /// (800579D4.c:176-191) places in the first free slot D_8009FA58[1] of a two-player session.
    /// Null when the mission ships one player actor only.
    /// </summary>
    public PlayerActor? SecondActor { get; }

    /// <summary>The second player's body once <see cref="EnableSecondPlayer"/> ran.</summary>
    public MechBody? SecondPlayer => _secondPlayer;

    /// <summary>The second player's entity (checkpoint, hit flash, respawn countdown), or null until
    /// <see cref="EnableSecondPlayer"/>.</summary>
    public PlayerUnit? SecondPlayerUnit => _secondPlayerUnit;

    /// <summary>
    /// The hostile fire path. <see cref="EnableObjectives"/> builds it for the running level, so the
    /// playable entry (MenuFlow calls EnableFiring, which calls EnableObjectives) arms enemy fire
    /// without an explicit <see cref="EnableEnemyFire"/>.
    /// </summary>
    public LevelEnemyFire? EnemyFire
    {
        get
        {
            if (_enemyFire is null && _enemyFireEnabled)
                _enemyFire = new LevelEnemyFire(_file.Bytes, Map, ArmyAttackWorld?.Table,
                    () => ArmyAttackWorld, () => _skyCaptain?.AttackEnv)
                {
                    // The fallback world's func_80047284 requests land on the same positional hook;
                    // with an army world present its own OnPlaySound (LevelSceneArmy) is the one used.
                    OnPlaySound = PlayWorldSound,
                    OnSpawnCreated = PlaySpawnCreationSound,
                    SpawnFactory = SpawnFactory,
                    ViewGroundAnchors = ViewGroundAnchors,
                    ResolveModel = ModelById,
                };
            return _enemyFire;
        }
    }

    private bool _enemyFireEnabled;

    private SpawnTableFactory? _spawnFactory;
    private (uint SourceWord, LiveEntity? Owner) _spawnMotionContext;

    /// <summary>
    /// The mission's one D_800A7040 table with its D_800A6578 flag grid, shared by the enemy fire
    /// drain and the player's weapons so the runtime flag writes of the attach paths are seen by both.
    /// </summary>
    private SpawnTableFactory SpawnFactory
    {
        get
        {
            if (_spawnFactory is null)
            {
                _spawnFactory = SpawnTableFactory.FromMission(_file.Bytes);
                _spawnFactory.ParticlePoolState.FrameCounter = _sceneFrameCounter;
                _spawnFactory.Random = () => unchecked((uint)_primaryRandom.Next());
                _spawnFactory.OnPeriodicEmitterSpawned = RegisterPeriodicEmitter;
                _spawnFactory.OnGlowActorSpawned = RegisterGlowActor;
                _spawnFactory.OnChildDomeSpawned = RegisterChildDome;
                _spawnFactory.OnMeshFractureSpawned = RegisterMeshFracture;
                _spawnFactory.OnDistanceFlash = SetPlayerFadeTimersByDistance;
                // gSpawnObjectFromTable.c:411-413: the record's +0x2E strength and +0x30 radius start
                // a func_800410BC blast at the spawn point with D_8009F374 (_spawnMotionContext) as the
                // source record (0/null outside gSpawnBeamContactImpact / gSweepBeamSegments).
                _spawnFactory.OnRadialContact = (position, strength, radius) =>
                {
                    if (Entities is { } world)
                        RadialContactDamage.Apply(world, new[] { position.X, position.Y, position.Z },
                            strength, radius, _spawnMotionContext.SourceWord, _spawnMotionContext.Owner);
                };
            }
            return _spawnFactory;
        }
    }

    /// <summary>Enables the enemy-to-player fire path; the scene then steps the units' attack slots.</summary>
    public void EnableEnemyFire()
    {
        _enemyFireEnabled = true;
        _ = EnemyFire;
    }

    /// <summary>
    /// The level sound mixer (the D_800A7938 voice pool) that world-sound producers play through,
    /// wired by the live host (FcMainMenu assigns <c>LevelAudio.Mixer</c> on scene entry). When
    /// null, positional and session sound requests are dropped silently. Assigning it also wires the
    /// portrait stream's audio side (<see cref="WirePortraitAudio"/>): the <c>VAGB</c> SPU upload, the
    /// VAGM start and the tracked portrait voice run through this mixer.
    /// </summary>
    public SoundMixer? SfxMixer
    {
        get => _sfxMixer;
        set
        {
            _sfxMixer = value;
            if (value is not null) AudioWords?.ApplyTo(value);
            WirePortraitAudio();
        }
    }

    /// <summary>
    /// The global sound option words at this module's load. MenuFlow sets them from the front end;
    /// assigning <see cref="SfxMixer"/> writes them into that mixer. Null leaves the mixer's own boot words.
    /// </summary>
    public AudioSettingWords? AudioWords { get; set; }

    private SoundMixer? _sfxMixer;

    /// <summary>
    /// The listener of positional world SFX (D_800A1920[0]): world X/Z plus the 4096-step yaw the
    /// pan is rotated by. Defaults to player 1's entity position and the yaw of player 1's own view
    /// record (<c>gRunGameFrameLoop.c:160-163</c>: the slot's <c>gCamera+0x20</c> through
    /// <c>gSelectViewRecord</c>), falling back to the last rendered angle before that camera exists.
    /// While <see cref="CameraOverrideFocus"/> is set the position is that entity's instead
    /// (<c>gRunGameFrameLoop.c:152-158</c>).
    /// </summary>
    public Func<(int X, int Z, int Angle)>? SoundListener { get; set; }
    private int _lastCameraAngle;

    /// <summary>
    /// Optional second listener override for split sessions (<c>D_800A1920[1]</c>); defaults to
    /// <see cref="SecondPlayer"/> X/Z and <see cref="SecondChaseCamera"/> yaw.
    /// </summary>
    public Func<(int X, int Z, int Angle)>? SecondSoundListener { get; set; }

    /// <summary>
    /// The focus entity <c>D_8009F9A0</c> (<c>gFocusPositions[0]</c>): the scripted camera-override
    /// object one of <c>gHandleCameraOverrideMsg</c>'s messages 2/6 handed to the global. While it is
    /// set, every live slot's view record takes that entity's <c>+0x50/+0x58</c> instead of its
    /// player entity's (<c>gRunGameFrameLoop.c:152-158</c> against <c>:160-163</c>) and the eye keeps
    /// only its boom around that position (<c>gComputeCameraEye.c:117-124</c>). The port reads the
    /// global on those paths and supplies the type-80 heading, state and position to the chase
    /// camera (<c>gUpdateChaseCamera.c:275-282</c>). LevelSceneCameraOverride.cs lists every retail
    /// reader with its port counterpart.
    /// </summary>
    public LiveEntity? CameraOverrideFocus { get; private set; }

    /// <summary>
    /// The focus transitions of <c>gHandleCameraOverrideMsg</c> (func_80039C58): message 2 hands
    /// <paramref name="self"/> to the global unless its anim flags carry <c>0x40</c>
    /// (<c>gHandleCameraOverrideMsg.c:104</c>), message 6 re-runs the same take or releases the global
    /// when the object owns it and the <c>0x40</c> bit is set (<c>:120-127</c>), message 5 clears it
    /// when it still points at <paramref name="self"/> (<c>:130</c>). The flag word
    /// (<c>obj+0xDC</c>, the object's rail flags) is <see cref="SpawnedCsacUnit.CameraRailFlags"/>.
    /// </summary>
    /// <remarks>
    /// The handler is the type-80 object class (<c>EntityTypeDispatch.ResolveHandler</c>). The retail
    /// binary does contain its take/drop writer, but func_80039C58 reaches <c>D_8009F9A0</c> only
    /// gp-relatively (<c>0x78C($gp)</c> with <c>$gp = 0x8009F214</c> set at 0x8009659C; take
    /// <c>sw $s0</c> at 0x80039D7C, drops <c>sw $zero</c> at 0x80039E38/0x80039E54), so a symbol-name
    /// grep of asm/us/main.s sees just the init clear <c>sw $zero</c> at 0x80024B1C and undercounts
    /// the stores. The shipped Cact/Csac/tACT record census found no type 80; the registered Csac
    /// spawn dispatch now reaches this handler for a type-80 record, independent of that census.
    /// </remarks>
    public void SetCameraOverrideFocus(int message, LiveEntity self, uint animFlags = 0)
    {
        ArgumentNullException.ThrowIfNull(self);
        bool release = (animFlags & 0x40) != 0;
        switch (message)
        {
            case 2:
                if (!release) CameraOverrideFocus = self;
                break;
            case 6:
                if (ReferenceEquals(CameraOverrideFocus, self))
                {
                    if (release) CameraOverrideFocus = null;
                }
                else if (!release)
                {
                    CameraOverrideFocus = self;
                }
                AdvanceFocusWalk(self);
                break;
            case 5:
                if (ReferenceEquals(CameraOverrideFocus, self)) CameraOverrideFocus = null;
                break;
        }
    }

    // gUpdateChaseCamera.c:275-282 reads the active type-80 object's complete transform.
    private (int X, int Y, int Z, short Heading, sbyte State)? ActiveChaseFocus =>
        CameraOverrideFocus is SpawnedCsacUnit { Handler: EntityHandlerKind.CameraOverride } focus
            ? (focus.X, focus.Y, focus.Z, focus.CameraHeading, focus.CameraState)
            : null;

    // gSetPositionAngleEntry (func_80045884, gSetPositionAngleEntry.c:39): (angle + 0x1000) % 0x1000.
    private static int NormalizeListenerAngle(int angle) => ((angle % 0x1000) + 0x1000) % 0x1000;

    // gRunGameFrameLoop.c:152-163 hands gSetPositionAngleEntry either the focus entity's or the
    // player entity's +0x50/+0x58 and the yaw of that slot's own view record, so neither the
    // rendered camera eye nor the orbit camera angle of a drawn frame is a listener source.
    private (int X, int Z, int Angle) DefaultSoundListener()
    {
        int angle = ChaseCamera.HasCamera ? NormalizeListenerAngle(ChaseCamera.CameraYaw) : _lastCameraAngle;
        return FocusOrPlayerPosition(MechWorld.X, MechWorld.Z, angle);
    }

    private (int X, int Z, int Angle) DefaultSecondSoundListener(MechBody second)
    {
        int angle = SecondChaseCamera.HasCamera ? NormalizeListenerAngle(SecondChaseCamera.CameraYaw) : 0;
        return FocusOrPlayerPosition(second.X, second.Z, angle);
    }

    // gRunGameFrameLoop.c:152-158: while gFocusPositions[0] is set the position pointer of every live
    // slot is that entity's +0x50, not the player entity's; :160-163 is the player arm.
    private (int X, int Z, int Angle) FocusOrPlayerPosition(int x, int z, int angle) =>
        CameraOverrideFocus is { } focus
            ? (focus.GroundPosition.X, focus.GroundPosition.Z, angle)
            : (x, z, angle);

    /// <summary>
    /// The listener record <see cref="PlayWorldSound"/> mixes player 1's view with (D_800A1920[0]):
    /// <see cref="SoundListener"/> when it is set, otherwise the ported default.
    /// </summary>
    public (int X, int Z, int Angle) ActiveSoundListener =>
        SoundListener?.Invoke() ?? DefaultSoundListener();

    /// <summary>
    /// The second listener record of a split frame (D_800A1920[1]): <see cref="SecondSoundListener"/>
    /// when it is set, otherwise <see cref="SecondPlayer"/>'s position and <see cref="SecondChaseCamera"/>'s
    /// yaw.
    /// </summary>
    public (int X, int Z, int Angle) ActiveSecondSoundListener(MechBody second) =>
        SecondSoundListener?.Invoke() ?? DefaultSecondSoundListener(second);

    /// <summary>
    /// func_80047284 notification for the world-position producers (enemy/turret fire
    /// 8005F6E8.c:452, the elevator stop sound 80041880.c:255, ...): plays the effect through
    /// <see cref="SfxMixer"/> with the active view as listener. The channel word (arg, -1 in
    /// retail) has no port counterpart; the voice class is always the one-shot class 1. In a split
    /// session both live listener records (D_800A1920[0]/[1], gRunGameFrameLoop.c:143-168) supply
    /// their world X/Z and view yaw to func_800458E8 case 2 and func_800460D4.
    /// </summary>
    private void PlayWorldSound(int id, int x, int z, int arg)
    {
        if (SfxMixer is not { } mixer) return;
        var (lx, lz, langle) = ActiveSoundListener;
        if (_secondPlayer is { } second && (_walkerWorld?.Players ?? 1) >= 2)
        {
            var (lx2, lz2, langle2) = ActiveSecondSoundListener(second);
            mixer.PlayPositionalEffect(unchecked((byte)id), x, z, lx, lz, langle, lx2, lz2, langle2);
        }
        else
        {
            mixer.PlayPositionalEffect(unchecked((byte)id), x, z, lx, lz, langle);
        }
    }

    /// <summary>
    /// gSpawnObjectFromTable.c:424-478 for a spawn the enemy-fire drain constructed: the
    /// player-relative types play non-positionally (func_80046C84) for the player the distance gate
    /// selected, all others positionally (func_80047284) through <see cref="PlayWorldSound"/>. The
    /// players are gPlayerEntities / gPlayerEntity2 at their +0x50 position; gPlayerCount is the
    /// walker world's. The selected player is also the effect's owner - retail hands over that very
    /// entity (<c>:451</c>, <c>:453</c>, <c>:468</c>), whose +0xC1 byte the split mix pans by
    /// (gComputeSpatialSoundAttenuation.c:69-87) - so the callback's slot resolves to
    /// <see cref="PlayerUnit"/> or <see cref="SecondPlayerUnit"/>.
    /// </summary>
    private void PlaySpawnCreationSound(int type, byte soundId, int x, int y, int z)
    {
        var second = _secondPlayer is { } p2 ? (p2.X, p2.Y, p2.Z) : ((int, int, int)?)null;
        int players = second is null ? 1 : Math.Max(1, _walkerWorld?.Players ?? 1);
        SpawnCreationSound.Emit(type, soundId, (x, y, z), players, MechWorld, second,
            (id, ownerSlot) => PlayPlayerOneShot(id, PlayerEntityOf(ownerSlot)), PlayWorldSound);
    }

    /// <summary>
    /// The positional channel calls of the type-25 movers and their end sound, bound to the level
    /// mixer with the active view as listener: the cull's loop start
    /// (<c>gCullActiveEntitiesSolo.c:150-160</c>, gAllocPositionalSoundChannel /
    /// gSetSoundChannelPosition), the stop of gStepMoverObject.c:219-221 and of the cull
    /// (gStopSoundChannelByIndex), and the end sound of gStepMoverObject.c:222 (func_80047284).
    /// Without a mixer no channel is allocated, so no 0x400000 latch is set either.
    /// </summary>
    private void BindMoverSounds()
    {
        ObjectRegistry.AllocPositionalSoundChannel = (sound, id, x, z) =>
        {
            if (SfxMixer is not { } mixer) return -1;
            var (lx, lz, langle) = ActiveSoundListener;
            return mixer.AllocPositionalChannel(unchecked((byte)sound), id, x, z, lx, lz, langle);
        };
        ObjectRegistry.SetSoundChannelPosition = (_, x, z, channel) =>
        {
            if (SfxMixer is not { } mixer) return;
            var (lx, lz, langle) = ActiveSoundListener;
            mixer.SetPositionalChannelPosition(channel, x, z, lx, lz, langle);
        };
        ObjectRegistry.StopSoundChannel = (_, channel) => SfxMixer?.StopPositionalChannel(channel);
        ObjectRegistry.PlayPositionalSound = PlayWorldSound;
    }

    /// <summary>
    /// 80041880.c:255: every placed type-10 lift plays its stop sound through the level mixer.
    /// </summary>
    private void BindElevatorSounds()
    {
        foreach (var lift in ObjectRegistry.Elevators)
            lift.PlaySound ??= PlayWorldSound;
    }

    /// <summary>
    /// gPlayPendingSessionSoundEffect (func_80049260.c:28-34), the frame-close consume of session
    /// word 60 (D_8009FACC, bound to the session at gBindGameSessionPointers.c:48): a nonzero id
    /// below 0x82 plays once through the non-positional entry (func_80046C84(id, 0)), and every
    /// nonzero id is cleared so the request is consumed exactly once.
    /// </summary>
    internal void PlaySessionSfx(int id)
    {
        if (id == 0) return;
        if (id < 0x82) SfxMixer?.PlayEffect(unchecked((byte)id));
        if (_purchasePads is not null)
            _purchasePads.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 0;
    }

    /// <summary>
    /// gUpdateSoundVoiceAssignments (func_800462D0, gRunGameFrameLoop.c:172): advances weapon-loop
    /// refresh timers, decays D_8009F744 priorities and updates/caps tracked positional channels
    /// once per frame after simulation and sound emission. In a split session both live listener
    /// records (D_800A1920[0]/[1], gRunGameFrameLoop.c:143-168) supply their world X/Z and view yaw
    /// to func_800458E8 case 2 and func_800460D4.
    /// </summary>
    /// <summary>
    /// Wires the portrait stream's audio side to <see cref="SfxMixer"/>: the <c>VAGB</c> SPU upload
    /// and the VAGM start run through <see cref="PortraitPlayback.Mixer"/>, the companion voice of
    /// <c>gStepSynchronizedPortrait.c:57-58</c> through <see cref="PortraitPlayback.StartVoice"/>
    /// (gAcquireTrackedSoundVoice + gStartTrackedSoundVoice, with this scene's
    /// <c>_scriptEventTick</c> as <c>gFrameTickCounter</c> for the start deadline), the ring's
    /// guarded stop releases the mixer's tracked voice, and the mixer's own stops (the deadline
    /// expiry of <c>gUpdateTrackedSoundVoice</c>, <c>func_80023D78</c>) mark the portrait voice
    /// stopped on the ring - the <c>gMarkPortraitVoiceStopped</c> tail of
    /// <c>gStopTrackedSoundVoice.c:68</c>. With no mixer the scene has no sound system, which retail
    /// expresses as <c>gSpuBufferPtr == 0</c>: the voice start takes its no-SPU stop
    /// (<c>gStartTrackedSoundVoice.c:52</c>) and marks the ring directly.
    /// </summary>
    private void WirePortraitAudio()
    {
        if (_portrait is not { } portrait || _portraitRing is not { } ring) return;
        portrait.Mixer = SfxMixer;
        portrait.StartVoice = (streamId, byteCount) =>
        {
            if (SfxMixer is { } mixer)
            {
                mixer.AcquireTrackedSoundVoice(streamId, byteCount);
                mixer.StartTrackedSoundVoice(_scriptEventTick);
            }
            else
            {
                // No mixer: gStartTrackedSoundVoice's !gSpuBufferPtr stop (func_80023F08:52) runs
                // gStopTrackedSoundVoice, whose tail is gMarkPortraitVoiceStopped.
                ring.MarkPortraitVoiceStopped();
            }
        };
        ring.ReleaseTrackedVoice = () => SfxMixer?.ReleaseTrackedVoiceHandle();
        if (SfxMixer is { } bound)
            bound.TrackedVoiceStopped = () => ring.MarkPortraitVoiceStopped();
    }

    private void UpdateSoundVoiceAssignments(int dt)
    {
        if (SfxMixer is not { } mixer) return;
        if (!mixer.StreamAudioFlag)
            mixer.SetAudioPlaybackEnabled(true); // gPrepareAndSubmitFrame.c:58 / gRunSoloSessionFrame: func_80047690(1)
        var (lx, lz, langle) = SoundListener?.Invoke() ?? DefaultSoundListener();
        if (_secondPlayer is { } second && (_walkerWorld?.Players ?? 1) >= 2)
        {
            var (lx2, lz2, langle2) = SecondSoundListener?.Invoke() ?? DefaultSecondSoundListener(second);
            mixer.UpdateVoiceAssignments(dt, lx, lz, langle,
                secondListenerX: lx2, secondListenerZ: lz2, secondListenerAngle: langle2);
        }
        else
        {
            mixer.UpdateVoiceAssignments(dt, lx, lz, langle);
        }
        // func_800462D0 also runs gUpdateTrackedSoundVoice (func_80023D78): the tracked portrait
        // voice's deadline check, whose stop tail marks the voice stopped on the ring.
        mixer.UpdateTrackedSoundVoice(_scriptEventTick);
    }

    /// <summary>
    /// Test-only switch for todo-316 digest attribution: when true, <see cref="EnableMechMovement"/>
    /// and <see cref="EnableSecondPlayer"/> pass the post-lift <c>body.Y</c> (<c>gInitPlayerUnit.c:216</c>)
    /// to <see cref="ChaseCameraState.PlaceAtSpawn"/> instead of the retail pre-lift ground height
    /// (<c>gResetActorAndPlaceView.c:250</c>).
    /// </summary>
    internal bool UseLiftedSpawnEyeForTests { get; set; }

    /// <summary>Use the mission's player record and body model for the interactive WALK viewer.</summary>
    public void EnableMechMovement()
    {
        // _parts[1] is the companion instance (LSRa slot 2) whose track func_80051AF8:138 starts.
        var body = MechSpawn.CreateWalker(Actor, _parts[0].Model, Map, _parts[1].Model);
        // gResetActorAndPlaceView.c:249-250 runs gGetGroundHeight(&arg1->position, 0, 0, 0) on the
        // spawn record's pre-lift position (all shipped player spawn records carry y = 0) and places
        // the spawn eye + FollowHeight (+0xD4) there before gInitPlayerUnit.c:216 applies
        // gQuerySurfaceHeight + 0x200 to obj->pos.y.
        int spawnEyeY = UseLiftedSpawnEyeForTests
            ? body.Y
            : LevelGround.Height(Map, body.X, 0, body.Z, out _);
        AttachWalker(body, spawnEyeY);
        _animateWalker = true;
        UpdateWalkerPose();
        var (x, y, z) = MechWorld;
        LevelGround.Height(Map, x, y, z, out int attribute);
        GroundAttribute = attribute;
    }

    private LevelWeapons? _weapons;
    /// <summary>
    /// The level's one primary stream func_80019668 (gAdvancePrimaryPrng.c: one state table, one
    /// cursor). Every consumer draws from this instance in frame order (todo 246): the weapons
    /// (<see cref="LevelWeapons.Random"/>), the spawn factory, the map tile animations, the walker
    /// world (<see cref="FutureCop.Game.Mech.MechWorld.Random"/>), the Sky Captain, the Csac
    /// spawner with its script VM state, purchase pads and army world. Seeded with the retail
    /// default 0x457 (gInitializeMissionModule.c:192-193 seeds once per mission; the gGlobalTick
    /// seed of :180,193 is not modelled), so a mission stays reproducible.
    /// </summary>
    private readonly RetailRandom _primaryRandom = new();

    /// <summary>Test observation of the level's primary stream and of the walker world drawing from it.</summary>
    internal RetailRandom PrimaryRandom => _primaryRandom;

    /// <inheritdoc cref="PrimaryRandom"/>
    internal FutureCop.Game.Mech.MechWorld? WalkerWorld => _walkerWorld;
    private WeaponPickups? _pickupField;
    private PickupItems? _pickups;
    private readonly DomeEffectPool _domePool = new();
    private WeaponSlots? _secondSlots;
    private IReadOnlyList<byte> _secondLoadout = WeaponSlots.DefaultSlotIds;
    // gGameSession->unk5C != 0 (session.Split != 0): blocks shared co-op resupply gauges and halves
    // player-damage camera shake (gApplyPlayerHealthDamage.c:126-128).
    private bool _sharedResupplyGaugesBlocked;
    // gGameSession->unk5C (session.Split): 1 in Precinct Assault (gSelectPrecinctAssault1P.c:57,
    // gSelectPrecinctAssault2P.c:52), 0 in Crime War (gSelectCrimeWar2P.c:54). Defaults to 1 so
    // direct EnableObjectives() / EnableFiring() callers without a session keep the PA score block.
    private int _sessionMode = 1;
    // gGameSession +0x08: the same option scales pickup ammo and gates Csac scripts.
    private int _sessionDifficulty = WeaponSlots.DefaultDifficulty;
    // gGameSession +0x4C (PrecinctAssaultSession.LevelRow): the round word the load walk's Captain
    // ladder scripts test and gInitStrategicDrone reads. 0 after boot (gGameMain.c:207).
    private int _sessionRound;
    private readonly Dictionary<WeaponPickup, LiveEntity> _pickupEntities = new();
    private bool _pickupsBoundToCsac;

    /// <summary>
    /// func_800306A0:169's <c>func_8002FC90</c> writer for the mission's type-32 pads
    /// (<see cref="ResupplyActorEntity"/>): the live payload evaluator and the frame context its
    /// co-op gates read. Null until the pickup path exists.
    /// </summary>
    public ResupplyWrite? ResupplyWriter =>
        _pickupField is { } field && _pickups is { } items ? new ResupplyWrite(field, items.Context) : null;

    /// <summary>
    /// D_800A22F0 of this mission (gInitEffectPools.c:47): the single four-entry dome block table
    /// shared by both player control blocks.
    /// </summary>
    public DomeEffectPool DomePool => _domePool;

    /// <summary>
    /// The weapon pickups lying on this mission's map, or null until firing is enabled. The field is
    /// built from the type 0x10 records of the archive (func_8002FA20), so the items sit where the
    /// retail level puts them.
    /// </summary>
    public PickupItems? Pickups => _pickups;

    /// <summary>
    /// The fire path of the running level, or null when it was not enabled. Created lazily from the
    /// mission's definitions so a static preview does not pay for the scan.
    /// </summary>
    public LevelWeapons? Weapons
    {
        get
        {
            if (_weapons is null && _fireEnabled) _weapons = CreateWeapons(_playerWeaponInput);
            return _weapons;
        }
    }

    private LevelWeapons? _secondWeapons;

    /// <summary>
    /// The second player's own weapon state block, the P2 counterpart of <see cref="Weapons"/>. Retail
    /// keeps one weapon state block per player entity of D_8009FA58 and drives it from that entity's
    /// own control block: <c>gWeaponSlotInput</c> (80055E10.c:55-80) reads the slot ids, reload
    /// timers, counters and cycles at <c>object-&gt;+0xAC</c>
    /// (gWeaponSlotInput.c:60-64, gWeaponSlotUpdate.c:145) and runs the fire dispatch and the beam
    /// update against that same owner (gWeaponSlotUpdate.c:190-195), so a second
    /// <see cref="LevelWeapons"/> - its own <see cref="LevelWeapons.Slots"/>,
    /// <see cref="LevelWeapons.Shots"/>, <see cref="LevelWeapons.Beams"/>,
    /// <see cref="LevelWeapons.EffectSpawns"/>, muzzle and recoil - is one entity's block.
    /// </summary>
    public LevelWeapons? SecondWeapons
    {
        get
        {
            if (_secondWeapons is null && _fireEnabled && _secondPlayer is not null)
            {
                // One slot block per player entity: the resupply state of this player refills the
                // same +0x78..+0x93 arrays its gWeaponSlotInput fires from.
                _secondSlots ??= new WeaponSlots { Port = _secondPlayer.Port, DomePool = _domePool };
                _secondWeapons = CreateWeapons(_secondPlayerWeaponInput, _secondSlots);
            }
            return _secondWeapons;
        }
    }

    /// <summary>
    /// One player entity's weapon state block (gWeaponSlotUpdate.c:145-202). Both blocks share the
    /// mission tables, the primary stream, the spawn factory and the dome table D_800A22F0 of
    /// gInitEffectPools.c:47 - retail keys the dome blocks by the owner block itself - and each
    /// resolves its own firing body to the player entity the cues carry
    /// (gWeaponSlotUpdate.c:181/:186, gWeaponFireDispatch.c:163).
    /// </summary>
    private LevelWeapons CreateWeapons(WeaponInput input, WeaponSlots? slots = null) =>
        new(_file, input, domePool: _domePool, slots: slots)
        {
            Random = () => unchecked((uint)_primaryRandom.Next()),
            SpawnFactory = SpawnFactory,
            ViewGroundAnchors = ViewGroundAnchors,
            OnSpawnCreated = PlaySpawnCreationSound,
            // gSpawnObjectFromTable.c:322-324: a kind-0x5C spawn is a node of the effect list
            // D_800A1070[2], which this scene ticks with gTickEffectNodes.
            OnCellEventNode = AddCellEventNode,
            // gWeaponSlotUpdate.c:181/:186 and gWeaponFireDispatch.c:163 forward the firing
            // player entity as the cue's owner; the body resolves to D_8009FA58[slot].
            OwnerOfBody = PlayerEntityOf,
            // gSpawnBeamContactImpact.c:99,:126 and gSweepBeamSegments.c:323,:356 bind D_8009F374.
            SetSpawnMotionContext = (sourceWord, owner) => _spawnMotionContext = (sourceWord, owner),
        };

    private bool _fireEnabled;

    /// <summary>Enables firing for the interactive viewer; the scene then advances live projectiles.</summary>
    /// <param name="session">The confirmed loadouts and difficulty options, or retail boot defaults.</param>
    public void EnableFiring(PrecinctAssaultSession? session = null)
    {
        _fireEnabled = true;
        var weapons = Weapons!;
        // gApplyPlayerResupply.c:188-199 refills the live weapon control block. Its health path
        // reads and writes the entity's +0x1C and caps it at that entity's +0x1E (:145-163).
        if (_pickups is null)
        {
            int difficulty = session?.PlayerOption ?? WeaponSlots.DefaultDifficulty;
            int secondaryDifficulty = session?.PlayerOption2 ?? WeaponSlots.DefaultDifficulty;
            _sessionDifficulty = difficulty;
            if (_purchasePads is { } existingPads) existingPads.VmState.GameSession[2] = difficulty;
            // gGameSession +0x4C: the Precinct Assault round word of the session block, which survives
            // the module reload of the round loop (gGameMain.c:274-276 reads it after the module).
            if (session is not null) _sessionRound = session.LevelRow;
            _pickupField = WeaponPickups.FromMission(_file.Bytes, weapons.Registry, Map,
                difficulty, secondaryDifficulty);
            _pickupField.OnRetired = RetirePickupEntity;
            if (session is not null)
            {
                // gResetActorAndPlaceView.c:224-234 copies the three session ids for each port.
                weapons.Equip(session.Loadout.Take(WeaponSlots.Count).Select(id => (byte)id).ToArray(), difficulty);
                _secondLoadout = session.Loadout.Skip(WeaponSlots.Count).Select(id => (byte)id).ToArray();
                _sharedResupplyGaugesBlocked = session.Split != 0;
                // gGameSession->unk5C: 0 in Crime War (gSelectCrimeWar2P.c:54) shows the 2P partner
                // radar line (gDrawRadarMarkers.c:114) and hides the PA score block (gDrawInGameHud.c:213).
                _sessionMode = session.Split;
            }
            _pickups = new PickupItems(_pickupField,
                PlayerResupplyState.ForWalker(weapons.Slots, () => PlayerUnit?.Health ?? 0,
                    // gApplyPlayerResupply.c:163-169 writes +0x1C and then calls
                    // gSetEntityGaugeValue(obj->unkAC, 0, value): the health word first, then the same
                    // gauge handler the damage path uses (PlayerUnit.Tick), so the HUD gauge and its
                    // quartile edge sounds see the heal.
                    v =>
                    {
                        if (PlayerUnit is not { } unit) return;
                        unit.Health = (short)v;
                        OnPlayerGauge(unit, unit.Health);
                    },
                    () => PlayerUnit?.MaxHealth ?? 0,
                    // func_8002FC90:179: obj->unkAC->unk324 = 0x34BC. The word lives in the same
                    // info block as the gauge: route it into the unit the message-6 tick steps
                    // (PlayerUnit.Tick, gUpdatePlayerEntity.c:294-296) and the split hide gate
                    // reads (gRunSessionFrame.c:239-243), not into an unread state field.
                    () => PlayerUnit?.DamageTimer324 ?? 0,
                    v => { if (PlayerUnit is { } unit) unit.DamageTimer324 = (short)v; },
                    // func_8002FC90:182: obj->unkAC->unk326 = 0x1770, the adjacent word of the same
                    // info block. Route it into the countdown PlayerUnit.Tick steps
                    // (gUpdatePlayerEntity.c:297-299) and ApplyHit drops hits against
                    // (gApplyPlayerHealthDamage.c:97-99), not into an unread state field.
                    () => PlayerUnit?.Invulnerability326 ?? 0,
                    v => { if (PlayerUnit is { } unit) unit.Invulnerability326 = (short)v; }));
            AttachSecondPlayerResupply();
        }
        EnableObjectives();
        ConfigureWeapons(weapons, _playerAim, () => AcquirePlayerLock(automatic: false),
            Actor.Id, _playerTeam);
        AttachSecondPlayerWeapons();
        BindInitialPickupsToCsacSpawner();
    }

    /// <summary>
    /// The scene side of one player entity's weapon state block. The lock hooks are that entity's own
    /// control block: gAcquirePlayerLockOnTarget writes the target pointer at
    /// <c>control + 0x6C</c> (gAcquirePlayerLockOnTarget.c:62), which gWeaponFireDispatch reads as the
    /// aim point of the shot (gWeaponFireDispatch.c:143-151) and gWeaponSlotUpdate tests for the
    /// lead solution (gWeaponSlotUpdate.c:197-202) - so the aim of a shot follows the firing player's
    /// own block, never the other player's. The same holds for the source word and the cached owner
    /// team byte below: both spawners take them from the firing entity itself
    /// (gSpawnDirectShot.c:73,76, gSpawnStaticProjectile.c:114,119).
    /// </summary>
    /// <param name="weapons">The block to wire.</param>
    /// <param name="aim">That player's lock/aim state (<see cref="PlayerAim"/>).</param>
    /// <param name="cycleTarget">The lock cycle of a fire press edge (gWeaponSlotInput.c:68-70).</param>
    /// <param name="actorId">The firing player's own actor record id (obj+0x14).</param>
    /// <param name="team">The firing player's own team byte (obj+0x18).</param>
    private MapLightGrid? _mapLightGrid;
    private readonly List<uint[]> _mapCellNodePackets = new();

    /// <summary>
    /// The packets gDrawMapCellNode emitted in the last render pass (gDrawCellWindowObjects.c:84-91),
    /// in emission order: one 0x34-byte POLY_GT4/POLY_FT4 slot per drawn map-light node (todo 323).
    /// </summary>
    public IReadOnlyList<uint[]> MapCellNodePackets => _mapCellNodePackets;

    /// <summary>
    /// Diagnostic switch: when true the render pass skips the map-cell layer. Production never sets
    /// it; the draw test renders one control frame with it to isolate the layer's pixels.
    /// </summary>
    internal bool MapCellNodesDisabledForTests { get; set; }

    /// <summary>
    /// gFrameBlockCount of the packet buffer (gAllocateRenderBuffers.c:73). Production keeps the mission
    /// value; tests shrink it to reach the exhaustion rule, which needs 2199 packets in one view.
    /// </summary>
    internal int PrimPoolSlotsForTests { get; set; } = PrimPoolCursor.MissionSlots;

    /// <summary>
    /// Diagnostic switch: when true, <c>gUpdateObjectLights.c:84-95</c> skips colour stepping while
    /// keeping light spawning, placement, and map-cell packet emission intact. Production never sets
    /// it; golden attribution tests use it to reproduce the pre-colour-stepping digests byte for byte.
    /// </summary>
    internal bool ObjectLightColourSteppingDisabledForTests { get; set; }

    /// <summary>
    /// D_8009F77C, built from the level's Cpyr atlas by gLoadTextureChunksToVram and
    /// gBuildSpriteDescTable, which also put the atlas CLUT rows and pixels into <see cref="Vram"/>.
    /// Null for an archive without a Cpyr record.
    /// </summary>
    public SpriteDescriptorTable? SpriteDescriptors => _spriteDescriptors;
    private readonly SpriteDescriptorTable? _spriteDescriptors;

    /// <summary>
    /// Todo 323: the scene's D_8009F780 grid, sized from the GRDB map header like func_80063DC8's
    /// gAllocLightGrid call (header word +0x04 - 1 columns, word +0x08 - 1 rows,
    /// asm/us/main.s 0x80063FB8-0x80063FC8; CONFT: 13 x 15).
    /// </summary>
    private MapLightGrid CreateMapLightGrid()
    {
        var grid = new MapLightGrid();
        grid.Allocate(Map.Header.Width - 1, Map.Header.Height - 1);
        return grid;
    }

    private void ConfigureWeapons(LevelWeapons weapons, PlayerAim aim, Action cycleTarget,
        int actorId, int team)
    {
        // gBeamPartUpdate (func_8006B23C) traces the segment against the level map every frame
        // (:346) and delivers its callback into the entity table (:196-201). Both wirings are the
        // level's: without them a live beam would only be drawn and never clipped or delivered.
        weapons.CycleTarget = cycleTarget;
        weapons.LockedTarget = () => aim.Target is { } target ? EntityAimPoint(target) : null;
        weapons.LockedEntity = () => aim.Target is { } locked && LockIdentity(locked) > 0 ? locked : null;
        weapons.EntityAimPoint = EntityAimPoint;
        // The part-vertex aim of a locked 0x0B beam (gBeamPartUpdate.c:273-275): func_80017668 on
        // the lock's own instance (c + 0x28), the same transform the enemy fire paths use for
        // their muzzles. A lock without a model transform answers null and the beam keeps its
        // stand-in.
        weapons.LockedPartVertex = LockedPartVertexOf;
        weapons.BeamGroundMap = Map;
        weapons.BeamHitWorld = _entities;
        // Todo 323: one D_8009F780 map-light grid per level, allocated from the GRDB header the
        // way func_80063DC8 calls gAllocLightGrid (the header words +0x04/+0x08 each minus one,
        // asm/us/main.s 0x80063FB8-0x80063FC8) and shared by both players' weapon blocks, like
        // retail's single global grid.
        weapons.MapLightGrid = _mapLightGrid ??= CreateMapLightGrid();
        // cb.unk00 = self->unk14: the scene passes the firing player's own actor id ORed with
        // 0x8000 - both spawners write args.flags = ent->unk14 | 0x8000 with ent the firing
        // entity (gSpawnDirectShot.c:73, gSpawnStaticProjectile.c:114) - the same source word the
        // projectile contacts carry (ApplyBaseDamage strips it with 0x7FFF).
        weapons.BeamSourceWord = unchecked((uint)actorId) | 0x8000;
        // gBeamPartUpdate (0x8006B23C:358,363) passes the firing player, not the weapon block.
        var owner = ReferenceEquals(weapons, _secondWeapons) ? _secondPlayerUnit : _playerUnit;
        weapons.BeamAttacker = owner;
        // The cached owner's team byte the kind-15 proximity test skips
        // (gStepProjectileMotion.c:170-176,182): the firing entity's own +0x18, which both
        // spawners copy into the shot (gSpawnDirectShot.c:76, gSpawnStaticProjectile.c:119,
        // args.unk1C = ent->unk18) and the projectile keeps as its owner
        // (gSpawnStaticProjectile.c:137 -> gInitKind15Projectile.c:131, dest->unkC8 = p->unk44).
        // Each player's block therefore carries that player's own team, not player 1's.
        weapons.OwnerTeam = team;
        // The Captain lives outside the port's entity list, but retail finds it in the collision grid
        // and delivers projectile pairs through message 11 (gTestEntityPairCollision.c:96-99).
        if (_skyCaptain?.Target is { } captain && !weapons.ExtraHitTargets.Contains(captain))
            weapons.ExtraHitTargets.Add(captain);
    }

    /// <summary>func_80017668 on the lock's instance for the part-vertex aim of a locked 0x0B beam.</summary>
    private (int X, int Y, int Z)? LockedPartVertexOf(LiveEntity entity, int part)
    {
        if (entity is SpawnedCsacUnit unit)
            return UnitPartVertex(unit, part, id => _modelsById.TryGetValue(id, out var m) ? m : null);
        if (entity is not SkyCaptainTarget || _skyCaptain?.Drone?.Body is not { } body
            || _skyCaptain.ModelSource?.Invoke(_skyCaptain.ModelId) is not { } model)
            return null;
        var basis = new int[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                basis[r * 3 + c] = body.BasisRows[r][c];
        int x = body.Pos[0], y = body.Pos[1], z = body.Pos[2];
        return PointVertex(model, Math.Max(0, (int)body.F12C), part, new Gte.Mat(basis, x, y, z), (x, y, z));
    }

    /// <summary>
    /// Gives the attached second player its own weapon state block and wires it like player 1's. The
    /// call is idempotent and runs from <see cref="EnableFiring"/> and <see cref="EnableSecondPlayer"/>,
    /// whichever order the host uses.
    /// </summary>
    private void AttachSecondPlayerWeapons()
    {
        if (!_fireEnabled || _secondPlayer is null) return;
        if (SecondWeapons is not { } second) return;
        ConfigureWeapons(second, _secondPlayerAim, () => AcquireSecondPlayerLock(automatic: false),
            _secondPlayerId, _secondPlayerUnit?.Team ?? ResolvePlayerTeam(_secondPlayerId));
    }

    private ObjectiveField? _objectives;
    private int _playerTeam;
    private Action<CaptureObjective, int>? _onPostCaptureScript;
    private readonly List<Type35MarkerEntity> _markerEntities = new();
    // gPlayerEntities[i]->info->unk300 (D_8009FA58, 8005A9C4.c:18): the type-35 marker entity each
    // player slot's info block points at, set by gSetPlayerInfoTarget on the marker's message 6.
    private readonly PlayerInfoTargetTable _playerInfoTargets = new();

    /// <summary>
    /// The capturable outposts (entity type 0x24) of this mission and the match score they feed, or
    /// null until the live level is enabled.
    /// </summary>
    public ObjectiveField? Objectives => _objectives;

    /// <summary>
    /// The type-35 radar marker entities spawned from the mission's Cact records (every Precinct
    /// Assault map carries exactly one), or empty until the live level is enabled.
    /// </summary>
    public IReadOnlyList<Type35MarkerEntity> MarkerEntities => _markerEntities;

    /// <summary>
    /// The radar marker node of player slot <paramref name="playerSlot"/>: the attached type-35
    /// entity (<c>info-&gt;unk300</c>, <c>8005A9C4.c:18</c>) as a <see cref="RadarMarkerNode"/> for
    /// <see cref="HudPlayerBlock.RadarMarkers"/>, or null when no marker attached to that slot
    /// (before the first message 6, or after its message 5).
    /// </summary>
    public RadarMarkerNode? RadarMarkerNodeFor(int playerSlot)
    {
        if (_playerInfoTargets[playerSlot] is not { } marker) return null;
        var slots = new RadarMarkerSlot[RadarMarkers.MaxMarkerSlots];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new RadarMarkerSlot(marker.FlagBytes[i], marker.PosA(i), marker.PosB(i));
        return new RadarMarkerNode(marker.ActiveMask, slots);
    }

    /// <summary>
    /// Hook for the post-capture script call at 8002D1A0.c:238-239
    /// (<c>gInterpretEntityScript(self-&gt;unk9C, 0, other-&gt;unk14 &amp; 0x7FFF)</c>).
    /// Runs after the scene's RPNS handler and can be set before or after <see cref="EnableObjectives"/>.
    /// </summary>
    public Action<CaptureObjective, int>? OnPostCaptureScript
    {
        get => _onPostCaptureScript;
        set => _onPostCaptureScript = value;
    }

    /// <summary>
    /// The candidate table of the map-zone scan (D_800A8F90 for <c>func_80031DE8</c>): the scene's
    /// own extras plus, per frame, every spawned unit that carries the scan fields
    /// (<see cref="ICsacNodeId"/>). Live entities without them (props, projectiles) are not
    /// candidates, exactly like the entities retail never links into that list.
    /// </summary>
    public IList<ICsacNodeId> MapZoneScanMembers =>
        _purchasePads?.ExtraCandidates ?? PurchasePadSystem.ReadOnlyCandidates;

    /// <summary>
    /// The spawn half of the Sky Captain (func_800357C0 message 2): the drone body and its four
    /// primary-stream draws (<see cref="SkyCaptainSystem.CompleteSpawn"/>), its D_8009FA40 chain
    /// position (todo 256), then the radial-walk registration of its target block. Runs once.
    /// </summary>
    private void CompleteSkyCaptainSpawn(int[] session)
    {
        if (_skyCaptain is not { Record: not null, Drone: null } sky) return;
        // gInitStrategicDrone.c:134-139 reads the live round word +0x4C (session word 19), clamps it
        // to 0..9 and stores the clamp back; every later scaling of the spawn (:143-225) uses it.
        sky.Difficulty = CaptainStrategyLevelOverride ?? session[RoundWord];
        sky.CompleteSpawn();
        session[RoundWord] = sky.Difficulty;
        // gInitStrategicDrone.c:243 publishes the spawned drone as gSinglePlayerEntity.
        if (sky.Record is { } spawned) _objectives?.Score.PublishSinglePlayerEntity(sky.Team, spawned.Id);
        if (_csacSpawner is not null) _csacSpawner.SinglePlayerTeam = sky.Team;
        // gAllocAndLinkEntity appends the drone to D_8009FA40 here: every registry entry placed before
        // this point precedes it in the message-6 walk, every unit spawned later follows it.
        _skyCaptainChainOrdinal = ObjectRegistry.LiveObjects.NextOrdinal;
        // func_800410BC walks D_800A8F98, where retail's cull keeps the type-0x25 drone as a
        // normal member; the port's target block lives outside EntityWorld.Units, so it joins
        // the radial walk through the world's extras. Registered once here - the rearm of
        // 800357C0.c:148-161 keeps the same target block and adds nothing.
        if (_entities is { } world && sky.Target is { } captain && !world.ExtraRadialRecipients.Contains(captain))
            world.ExtraRadialRecipients.Add(captain);
    }

    /// <summary>
    /// Places the mission's outposts: every type-0x24 record of a Csac request (32 in CONFT.MIS). The
    /// player's team is the team byte of its own record (source + 0x1C, func_8002A5F4:118).
    /// </summary>
    public void EnableObjectives()
    {
        if (_objectives is not null) return;
        // Enemy fire is part of the running level (message 6 steps the attack scheduler of every
        // unit), not of a static preview. The path itself is built at the end of this method, once
        // the army world it steps the units against exists.
        _enemyFireEnabled = true;
        var records = MissionEntities.Load(_file);
        _playerTeam = records.FirstOrDefault(r => r.Type == 1 && r.Id == Actor.Id)?.Team ?? 0;
        var outpostRecords = records.Where(r => r.Type == CaptureObjective.EntityType).ToList();
        var objectives = outpostRecords
            .Select(r => CaptureObjective.FromRecord(r, LevelGround.Height(Map, r.X, 0x100000, r.Z, out _)))
            .ToList();
        // Sky Captain (type 0x25): spawn before MatchScore so gSinglePlayerEntity's team and id
        // come from one source of truth (including DebugFallbackSpawn).
        _skyCaptain = new SkyCaptainSystem { Random = _primaryRandom };
        _skyCaptain.AttackEnv.Table = AttackDefinitionLoader.LoadFromMission(_file.Bytes);
        _skyCaptain.BindMap(Map);
        // The Captain's own func_8005F6E8 fire path, wired like the army world's
        // (EnableArmyAttackWorld): when one of its slots fires (80060238.c:285-286 ->
        // 8005F6E8.c), the muzzle transform (:191), the shot spawns (:264, :339, :414-416),
        // the target message (:335) and the fire sound (:452) must land somewhere real instead
        // of throwing on the unmodelled runtime call. The requests stay recorded on AttackEnv
        // (SkyCaptainShots and the LobShots / TracerBeams / TypeAtOwnerSpawns lists).
        _skyCaptain.AttackEnv.Random = () => unchecked((uint)_skyCaptain.Random.Next());
        _skyCaptain.AttackEnv.TransformPartVertex = (slot, actor) =>
        {
            // func_80017668 on the Captain's model instance (obj +0x28): the slot's +0x23 part
            // index into the record model's part table, placed with the body basis (+0x2C).
            var body = _skyCaptain.Drone?.Body;
            int x = actor.PositionX, y = actor.PositionY, z = actor.PositionZ;
            if (body is not null && _skyCaptain.ModelSource?.Invoke(_skyCaptain.ModelId) is { } model)
            {
                var basis = new int[9];
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 3; c++)
                        basis[r * 3 + c] = body.BasisRows[r][c];
                return PointVertex(model, Math.Max(0, (int)body.F12C), slot.Part23,
                    new Gte.Mat(basis, x, y, z), (x, y, z));
            }
            return (x, y, z);
        };
        _skyCaptain.AttackEnv.OnSpawnDirectShot = _ => 0;
        _skyCaptain.AttackEnv.OnSpawnLobShotArgs = _ => 0;
        _skyCaptain.AttackEnv.OnSpawnTracerBeam = (_, _, _, _) => 1;
        _skyCaptain.AttackEnv.OnTargetMessage = _ => { };
        _skyCaptain.AttackEnv.OnPlaySound = PlayWorldSound;
        // func_8003B898 for the drone body (800324E0.c:261): the impact slot-type spawn runs
        // through the same registry the retire footprints use (8002A810.c:128-133).
        _skyCaptain.OnSpawnEntitySlotTypes = (index, o, a2, mask, mode) =>
            ObjectRegistry.SpawnEntitySlotTypes(unchecked((byte)index), new MapOccupancySubject
            {
                Id = _skyCaptain.Record?.Id ?? 0,
                EntityType = SkyCaptainSystem.SkyCaptainType,
                TableIndex = unchecked((byte)index),
                Flags = o.Flags24,
            }, a2, mask, mode);
        // The model table backs the body's collision coordinate (func_80013AF0 reads the frame bounds
        // of the instance at spawn), so it has to be wired before CompleteSpawn creates the target.
        _skyCaptain.ModelSource = id => _modelsById.TryGetValue(id, out var m) ? m : null;
        // Record, team and strategy candidates only: the four func_80019668 draws of the spawn
        // (gInitHoverEnemy.c:263, gInitStrategicDrone.c:198,207,217) run at the record's archive
        // position in the request walk below (CompleteSkyCaptainSpawn).
        _skyCaptain.PrepareFromRecords(records, MechWorld,
            pos => LevelGround.Height(Map, pos[0], pos[1], pos[2], out _), Actor.Id, objectives);
        int droneTeam = _skyCaptain.Record is not null ? _skyCaptain.Team : -1;
        int droneId = _skyCaptain.Record?.Id ?? -1;
        var score = new MatchScore(_playerTeam, singlePlayerTeam: droneTeam, singlePlayerEntityId: droneId);
        _skyCaptain.BindScore(score);
        _objectives = new ObjectiveField(objectives, score)
        {
            OnPostCaptureScript = RunPostCaptureScript,
        };

        // Retail load order: gInitMissionSpawnState (8003F79C.c) -> load Csfx/Cact descriptors into
        // D_800A0C70 / D_800A7040 -> spawn entities (gInitEntityBase -> gQueueOrApplyMapOccupancy,
        // deferred while ScreenState == 5) -> gFinishLevelLoad (8003FAD4.c: marks chains, replays
        // LIFO deferral queue, releases pool) -> switch to ScreenState == 4 (running screen loop).
        ObjectRegistry.InitMissionSpawnState();
        ObjectRegistry.ScreenState = MapObjectRegistry.ScreenStateLoading;
        ObjectRegistry.GroundHeight = pos => LevelGround.Height(Map, pos.X, pos.Y, pos.Z, out _);
        ObjectRegistry.PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(Map, x, z, rank) ?? 0;
        // gSpawnSceneNode.c:301-323 draws a negative type-0x60 angle from the level's primary stream.
        ObjectRegistry.Random = () => unchecked((uint)_primaryRandom.Next());
        ObjectRegistry.ResolveModel = id => _modelsById.TryGetValue(id, out var m) ? m : null;
        ObjectRegistry.ReadElevatorRider = ReadPlayerElevatorRider;
        BindMoverSounds();
        ObjectRegistry.LoadFromMission(_file.Bytes);
        ObjectRegistry.LiveObjects.Allocate();

        // The outposts and their child parts join the entity list that carries damage to message 5.
        // A Csac record is spawned by gSpawnTargetableEntityId, which adds 0x10000000 (8004D4F8.c:59).
        _entities = new EntityWorld
        {
            // 8002AA1C.c:128-130 and 8004D958.c:53-55 run the entity's damage and retire scripts.
            OnScript = (entity, script, arg1, arg2) => RunEntityScript(script, arg1, arg2, entity),
            // gQueryBaseEntityField selector 5 (func_8002AB8C) reads both D_8009FA58 entries; the
            // scene answers from its real player slots and their live model-derived pair coords.
            PlayerEntitySlot = QueryPlayerEntitySlot,
            RadialPlayerSlots = _playerEntitySlots,
            HasSlotDescriptor = slot => ObjectRegistry.GetSlotDescriptor(slot) is not null,
            OnRetireFootprint = (entity, record, mask) =>
            {
                if (entity is ProjectileContact contact && _projectileImpactMeta.Remove(contact, out var meta))
                {
                    // gProjectileInit.c:181 / gInitKind15Projectile.c:142 set 0x40000 on every projectile,
                    // so gSpawnEntitySlotTypes.c:75-76 spawns contact.SlotIndex directly in bank 1
                    // (gGetEntitySpawnBank.c:55-58) instead of indexing D_800A0C70.
                    if (contact.SlotIndex != 0)
                        meta.Weapons.SpawnProjectileImpact(contact.SlotIndex, contact.Position,
                            meta.Basis, meta.AnchorScale, meta.Model);
                    return;
                }
                ObjectRegistry.SpawnEntitySlotTypes(entity, record, mask, mode: 2);
            },
            OnRefreshSlotSpawns = (entity, mask) => ObjectRegistry.RefreshEntitySlotSpawns(entity, mask),
            OnActivateSlotTypes = (entity, mask) => ObjectRegistry.SpawnEntitySlotTypes(entity, record: null, mask, mode: 0),
        };
        for (int i = 0; i < objectives.Count; i++)
        {
            SpawnObjective(objectives[i], outpostRecords[i].Container == EntityContainer.Csac);
        }

        // The drone body answers its messages through the same script runner and model table as the
        // rest of the level: func_800357C0 -> gHandleTumblingFlyer -> gEntityBaseHandler, whose damage
        // and retire scripts run in gInterpretEntityScript (8002AA1C.c:128-130, 800324E0.c:257).
        if (_skyCaptain is not null)
        {
            _skyCaptain.SourceWorld = _entities;
            // The delegate carries no entity, so the drone's own scripts run without a script owner
            // (op 47's zero-tag query then answers 0, ops 14/15 tag the request with no entity).
            _skyCaptain.RunScript = (script, arg1, arg2) => RunEntityScript(script, arg1, arg2);
        }

        // Place supported Cact mission actors: type-10 elevators (CONFT: 4 [15, 24, 37, 39],
        // JOKE: 2 [262, 249], SLIM: 2 [262, 249], HK: 0, OVMP: 0).
        //
        // Type 20 is spawned by the archive-order class-5 loader below, not as a shell here.
        ObjectRegistry.PlaceMissionObjects(records.Where(r => r.Type != MountedTurretCarrier.EntityType).ToList());
        BindElevatorSounds();

        // Type-35 radar marker entities (Cact records; every PA map carries exactly one). Retail
        // spawns them through gLoadActorChunk like every actor, so they join D_8009FA40 (the entity
        // world, not the D_8009F800 map-object registry) and take message 6 from the frame
        // broadcast; message 2 arms the player-info target attach that the first message 6 runs.
        foreach (var record in records)
        {
            if (record.Type != Type35MarkerEntity.EntityType || record.Container != EntityContainer.Cact) continue;
            var marker = Type35MarkerEntity.FromRecord(record);
            marker.PlayerTargets = _playerInfoTargets;
            _entities.Spawn(marker);
            marker.HandleMessage(2, _entities, null);
            _markerEntities.Add(marker);
        }

        // Cact type 0x60: static scene nodes, dispatched before entity creation
        // (gLoadActorChunk.c:109-110 -> func_80084110 -> gSpawnSceneNode). CONFT.MIS carries 89,
        // among them the five Cobj-62 props of the P1 base pad cells (8,12)..(9,13).
        ObjectRegistry.PlaceDeferredSceneAssets(records);
        LoadTerrainSigns(records);

        _csacSpawner = new CsacUnitSpawner(ObjectRegistry, random: _primaryRandom, world: _entities)
        {
            SessionActive = 1, // D_8009FA94 +0x5C == 1 in Precinct Assault (8006125C.c:50)
            SinglePlayerTeam = droneTeam,
            Player0Team = _playerTeam,
            // The mission-wide coarse grid built by func_800695A8 (BindMap above).
            HeightGrid = _skyCaptain!.HeightGrid,
            // The clip table of the spawned model (model +0x30) backs the entity's animation track.
            AnimationClips = id => _modelsById.TryGetValue(id, out var m) ? m.AnimationClips : null,
            ResolveModel = ModelById,
            CameraFocusMessage = SetCameraOverrideFocus,
            FindRailTarget = FindRailTarget,
            // gInitType11Entity.c:163-169 calls gGetGroundHeight(&pos, &out, 0, 0): a3 = 0 skips
            // the dynamic-object search, so the probe is the bare terrain query of func_80066F78
            // (MechGround.Probe without an object queue). It refines the type-11 spawn height and
            // supplies the surface normal of the slope basis when tACT +0x25 bit 0 is set
            // (todo 184b); no shipped record sets the bit (DeferredScenePropTests census).
            ProbeGround = p => MechGround.Probe(Map, p),
        };
        // The ordered slots are a pre-scan of the mission archive, not the retail request
        // queue: an inline load script can see networks that retail has not loaded yet.
        _csacSpawner.LoadPathNetworks(_file.Bytes,
            (x, z, mode) => LevelGround.PlacementHeight(Map, x, z, mode) ?? 0);
        // Seed gs[3] = 1 (1P mode, inferred from gInitModeDependentState.c:55 / gInitializeMissionModule.c:210)
        // before LoadFromMission runs any inline load scripts (e.g., CONFT.MIS Cact 287..297 gate on gs[3] == 1).
        var vmState = new RpnsVmState();
        // Bind before the mission walk executes inline load scripts.
        vmState.OnSetPathNodeBlocked = _csacSpawner.SetPathNodeBlocked;
        vmState.InitRetailRandomState(_csacSpawner.Random); // 80069B58.c:47-54
        // gInitializeMissionModule (func_80024A24, gInitializeMissionModule.c:192-193) calls
        // gInitReciprocalTable -> gSeedPrng(0x457) (then gSeedPrng(gGlobalTick) / demo seed, not modeled here).
        _secondaryPrng.Seed(SecondaryPrng.DefaultSeed);
        vmState.GameSession[2] = _sessionDifficulty; // gGameMain.c:205 / the selected player option
        vmState.GameSession[RpnsVmState.SessionPlayerCount] = 1;
        // +0x4C, the round word: the first inline load script of every Captain ladder record tests it
        // (sky-captain census), so it must hold the session's round before the walk runs them.
        vmState.GameSession[RoundWord] = _sessionRound;
        var captainRequests = records
            .Where(r => r.Type == SkyCaptainSystem.SkyCaptainType && r.Container == EntityContainer.Cact)
            .ToDictionary(r => r.HeaderOffset);
        // Script event ring gates (D_800A0BC0 producers, gAppendScriptEvent.c:52-53): the live
        // screen state word D_8009FA00 (5 while loading, 4 in the running loop) and the voice
        // volume word D_8009F338 this module loaded with (see ScriptVoiceVolume). Retail keeps one
        // global across the front-end -> module transition and gGetVoiceVolume (func_800452C8)
        // reads it live at every producer call, so the probe reads the carried word, not the boot
        // constant.
        vmState.EventRing = new ScriptEventRing(
            () => unchecked((uint)ObjectRegistry.ScreenState),
            () => ScriptVoiceVolume);
        // D_800A0C30's animation half and func_80029748 live with the request ring: the CANM chunks
        // are the mission's own (retail queues them as the requested module's chunks arrive, see
        // PortraitPlayback.StartStream).
        _portrait = new PortraitPlayback(vmState.EventRing, _file.Bytes);
        _portraitRing = vmState.EventRing;
        WirePortraitAudio();
        var spawnerRecords = records.Where(r => r.Container == EntityContainer.Csac).ToDictionary(r => r.HeaderOffset);
        _purchasePads = PurchasePadSystem.LoadFromMission(_file.Bytes, _csacSpawner, vmState: vmState,
            random: _csacSpawner.Random, world: _entities,
            groundHeight: (x, z, rank) => LevelGround.PlacementHeight(Map, x, z, rank) ?? 0,
            registerSpawner: offset =>
            {
                if (spawnerRecords.TryGetValue(offset, out var record))
                    _csacSpawner.Register(record, MissionEntities.ReadSpawnerParameters(_file.Bytes, record));
            },
            loadActor: offset =>
            {
                // gLoadActorChunk -> message 2 of func_800357C0 (gInitStrategicDrone, func_800331CC)
                // for the Captain's own Cact request, after its inline load scripts passed
                // (gCreateModuleAssetFromHeader.c:74-83): its spawn draws and its D_8009FA40 chain
                // position (todos 246, 256). The ladder record whose round band matches the live
                // round word is the one that reaches this hook: in 1P CONFT.MIS round 0..2 that is
                // Cact 287 at 0x18AA98, after every pad, Cfun and Csac draw of the walk.
                if (captainRequests.TryGetValue(offset, out var built) && _skyCaptain.Drone is null)
                {
                    _skyCaptain.SelectWalkRecord(built);
                    CompleteSkyCaptainSpawn(vmState.GameSession);
                }
            });
        if (_purchasePads is null)
            _csacSpawner.RegisterFromRecords(records, r => MissionEntities.ReadSpawnerParameters(_file.Bytes, r));
        // Deviation (pre-existing selection rule, not retail): a Captain record whose request the walk
        // did not reach - no RPNS pool, a Csac-only record or the debug fallback - still spawns, after
        // every load draw of the walk, and takes the chain place after every load-placed entry, still
        // before every unit spawned at run time.
        CompleteSkyCaptainSpawn(vmState.GameSession);
        // Todo 02: the army attack world the type 5/9/28 handlers fire into (see LevelSceneArmy.cs).
        EnableArmyAttackWorld();
        // gUpdateMountedTurret.c:348-364 passes either the carrier or the child as the firing
        // actor. gFireEntityWeapon.c:191 resolves the muzzle on that actor, not the slot owner.
        if (_armyWorld is { TransformPartVertex: { } priorTransform } armyWorld)
        {
            armyWorld.TransformPartVertex = (slot, actor) =>
            {
                foreach (var entity in _entities?.Units ?? Enumerable.Empty<LiveEntity>())
                {
                    if (entity is not MountedCarrierChildEntity child || child.RuntimeId == 0 ||
                        !ReferenceEquals(child.Attack?.Slot, slot)) continue;
                    if (actor.Id == child.RuntimeId && child.Part.Model is { } childModel)
                    {
                        var part = child.Part;
                        return PointVertex(childModel, Math.Max(0, part.Frame), slot.Part23,
                            new Gte.Mat(part.Basis, part.Position.X, part.Position.Y, part.Position.Z),
                            (part.Position.X, part.Position.Y, part.Position.Z));
                    }
                    // The carrier as the firing actor (the flag-8 parentOnly arm of
                    // gUpdateMountedTurret.c:350-352). The parent is a class-5 Cact carrier or a
                    // spawned Csac unit; both expose the same obj words the muzzle transform reads.
                    if (child.CactParent is { } cactParent && actor.Id == cactParent.RuntimeId
                        && cactParent.Model is { } model)
                    {
                        return PointVertex(model, Math.Max(0, (int)(cactParent.Animation?.Frame ?? 0)), slot.Part23,
                            new Gte.Mat(cactParent.Basis, cactParent.X, cactParent.Y, cactParent.Z),
                            (cactParent.X, cactParent.Y, cactParent.Z));
                    }
                    if (child.CsacParent is { } csacParent && actor.Id == csacParent.RuntimeId
                        && csacParent.Model is { } csacModel)
                    {
                        return PointVertex(csacModel, Math.Max(0, (int)(csacParent.Animation?.Frame ?? 0)), slot.Part23,
                            new Gte.Mat(UnitBasisOf(csacParent), csacParent.X, csacParent.Y, csacParent.Z),
                            (csacParent.X, csacParent.Y, csacParent.Z));
                    }
                    break;
                }
                return priorTransform(slot, actor);
            };
        }
        if (_purchasePads is not null)
        {
            if (_skyCaptain.Record is { Id: > 0 }) InitializeMatchResults(_purchasePads.VmState);
            // D_8009FA94 is one block: the Sky Captain's +0x74/+0x78 counts are session words 29/30 and
            // its strategy level +0x4C is the round word 19, which the bank already holds.
            _skyCaptain.Economy.S4C = _purchasePads.VmState.GameSession[RoundWord];
            _skyCaptain.Economy.BindSessionBank(_purchasePads.VmState.GameSession);
            // Route RPNS op 56 (func_8004DC64) commands 0x52 (seek/snap) and 0x53 (freeze/unfreeze)
            // to placed type-10 elevators (80041728.c:88-136).
            var prevTag = _purchasePads.VmState.OnCommandByTag;
            _purchasePads.VmState.OnCommandByTag = (tag, op, arg) =>
            {
                if (op is 0x52 or 0x53)
                {
                    foreach (var lift in ObjectRegistry.Elevators)
                    {
                        if (lift.Record.Id == tag)
                            lift.TryQueueCommand((byte)op, (byte)arg);
                    }
                }
                // gSendCommandByTag (8004DC64.c:46-62): every kind except the 0x7C/0x7E/0x69 bypasses
                // reaches the type-25 mover carrying that record id (gSendEntityCommand); its step
                // consumes 0x50 (gProcessMoverCommands.c:47-50) and leaves the others queued.
                if (op is not (0x7C or 0x7E or 0x69))
                {
                    foreach (var mover in ObjectRegistry.Movers)
                        if (mover.Record.Id == tag)
                            mover.TryQueueCommand((byte)op, (byte)arg);
                }
                // gSendCommandByTag (8004DC64.c:46-62) delivers every kind except the 0x7C/0x7E/0x69
                // bypasses to the entity carrying that record id. The type-35 marker keeps its
                // command slots in itself (+0x0C, gStepType35Commands), so its tag is routed here;
                // the kinds the pad system already routes (0x7A/0x3D) stay with prevTag.
                if (op is not (0x7C or 0x7E or 0x69 or 0x7A or 0x3D))
                {
                    foreach (var marker in _markerEntities)
                        if (marker.RecordId == tag)
                            marker.SendCommand((byte)op, (byte)arg);
                }
                // The player entity carrying that record id is D_8009FA58[0] or [1]; each keeps its
                // own four command slots (+0x0C).
                if (op == 0x61 && (_playerUnit is { } player && player.RecordId == tag ? player
                    : _secondPlayerUnit is { } second && second.RecordId == tag ? second : null) is { } addressed)
                    _purchasePads.SendEntityCommand(addressed, op, arg);
                prevTag?.Invoke(tag, op, arg);
            };
            // RPNS op 58 (80069D68.c:386-388 -> gSendCommandByTeam, func_8004DDF4): match the entity
            // list D_8009FA40 by team (+0x18) and id != 0, and store the pair in each match's slots.
            var prevTeam = _purchasePads.VmState.OnCommandByTeam;
            _purchasePads.VmState.OnCommandByTeam = (team, kind, value) =>
            {
                if (_entities is { } world)
                {
                    EntityCommandDispatch.SendCommandByTeam(world.Units, team, kind, value,
                        (entity, k, v) => entity is Type35MarkerEntity marker
                            ? marker.SendCommand((byte)k, (byte)v)
                            : _purchasePads.SendEntityCommand(entity, k, v));
                    if (team >= 0)
                    {
                        foreach (var entity in world.Units.ToArray())
                        {
                            if (entity is CactLinkedPropEntity prop && entity.RuntimeId != 0 && prop.Team == team)
                                _purchasePads.SendEntityCommand(prop, kind, value);
                        }
                    }
                }
                prevTeam?.Invoke(team, kind, value);
            };
            // RPNS op 62 (80069D68.c:401-403 -> gSendSceneNodeCommandById, func_800841C4): map zones and
            // the type-6 props command the Cact type-0x60 nodes by id. OV zone 532 shows its ten hidden
            // nodes with ten op-62 commands, and twelve OV type-6 objects hide one node each.
            _purchasePads.VmState.OnSceneNodeCommandById = SendSceneNodeCommandById;
            // RPNS op 47 (80069D68.c:372-378): a zero tag asks the script-owning entity itself
            // (ent->update(0xC, ent, a, 0)), any other tag the first D_8009FA40 entry whose +0x14
            // matches (gSendMessageByTag, func_8004DE80). The entity answers message 12 through its own
            // handler (func_8002AD58 case 12 -> gQueryBaseEntityField, func_8002AB8C), and the VM
            // pushes that signed answer so a script can branch on it.
            _purchasePads.VmState.OnSelfMessageQuery = (owner, arg) =>
                owner is null || _entities is null ? 0 : owner.HandleMessage(12, _entities, arg);
            _purchasePads.VmState.OnQueryMessageByTag = QueryMessageByTag;
        }
        _entities.OnSpawnedUnitRetired = _csacSpawner.RecordSpawnedUnitRetirement;
        // Csac keeps the two inline scripts at header +0x38, split by the length at +0x30
        // (gRegisterUnitSpawner.c:138-139); unlike Cact they run at spawn, not at load.
        _csacSpawner.RunRegisteredScript = (slot, index) =>
        {
            int h = slot.Record.HeaderOffset;
            int length = BinaryPrimitives.ReadInt32LittleEndian(_file.Bytes.AsSpan(h + 4));
            int firstLength = BinaryPrimitives.ReadInt32LittleEndian(_file.Bytes.AsSpan(h + 0x30));
            int start = h + 0x38 + (index == 0 ? 0 : firstLength);
            int end = h + length;
            if (start < h + 0x38 || start >= end || end > _file.Bytes.Length) return false;
            return RpnsScriptVm.Execute(_file.Bytes.AsSpan(start, end - start), vmState) != 0;
        };
        _csacSpawner.SpawnResupply = slot => ResupplyActorLoader.SpawnRecord(
            slot.Record, _entities, ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(Map, x, z, rank) ?? 0,
            _csacSpawner.Random.Next, () => ResupplyWriter, ResupplyCellFor, targetable: true);

        // The scene already placed these outposts. Account for their first spawn (8006125C.c:48-49)
        // so the interval only starts ticking once a retail max-concurrent slot is free.
        foreach (var slot in _csacSpawner.Slots.Where(s => s.Record.Type == CaptureObjective.EntityType))
        {
            slot.TotalSpawned++;
            if (slot.RemainingCount > 0) slot.RemainingCount--;
        }
        BindInitialPickupsToCsacSpawner();
        _csacSpawner.OnPostSpawnScript = (slot, unit) =>
        {
            if (slot.Record.Type == WeaponPickups.PlacementPayloadType)
            {
                SpawnCsacPickup(slot, unit);
                return;
            }
            if (slot.Record.Type != CaptureObjective.EntityType)
            {
                // As for the outposts, use model bounds for the 800620D8.c:58-94 pair test. The stored
                // record stays at the world origin with the first-frame bounds; the pair test and the
                // banded radial walk read the transformed centre (<see cref="LiveEntity.PairCoord"/>).
                unit.Coord = CoordOf(unit.ModelId, unit.X, unit.Y, unit.Z);
                return;
            }
            var record = slot.Record;
            var objective = CaptureObjective.FromRecord(record, LevelGround.Height(Map, record.X, 0x100000, record.Z, out _));
            _objectives.Add(objective);
            SpawnObjective(objective, targetable: true);
            // Outposts are driven by EntityWorld, not the generic registry wrapper.
            ObjectRegistry.LiveObjects.Unregister(unit);
        };
        // Cact actors (gLoadActorChunk, func_8004D6D4, 8004D6D4.c:145-164): the chunk-list walk of
        // func_80024EC8 (asm/us/main.s:25324-25661) visits every archive record once, in archive
        // order, and dispatches it by type through gGetEntityHandlerForType (func_8002AE54): kinds
        // 6/8/30/33/36 to gHandleLinkedPropEntity, type 11 to gType11EntityHandler. One walk here
        // spawns, ids (D_8009F7A0) and appends (D_8009FA40) each record as the archive reaches it,
        // so runtime ids, list order and the message-6 draw order of the shared mission generator
        // follow the archive (todo 244). Both handlers place into EntityWorld before
        // FinishLevelLoad replays deferred map occupancy; linked props reuse LinkedPropPlacement
        // and arm against _armyWorld. Clip-less static signs stay in LoadTerrainSigns above.
        Func<int, int, int, int> placementHeight = (x, z, rank) => LevelGround.PlacementHeight(Map, x, z, rank) ?? 0;
        Func<EntityRecord, bool> passesLoadScript =
            r => CactLinkedPropLoader.PassesInlineLoadScript(_file.Bytes, r, _purchasePads?.VmState);
        foreach (var record in records)
        {
            if (record.Container != EntityContainer.Cact) continue;
            if (record.Type == ResupplyActorEntity.EntityType)
            {
                if (passesLoadScript(record))
                    ResupplyActorLoader.SpawnRecord(record, _entities, ModelById, placementHeight,
                        _csacSpawner.Random.Next, () => ResupplyWriter, ResupplyCellFor);
            }
            else if (EntityTypeDispatch.ResolveHandler(record.Type) == EntityHandlerKind.CameraOverride)
            {
                if (passesLoadScript(record)) _csacSpawner.SpawnPlacedCameraOverride(record);
            }
            else if (CactLinkedPropEntity.EntityTypes.Contains(record.Type))
            {
                CactLinkedPropLoader.SpawnRecord(
                    record,
                    _entities,
                    ObjectRegistry,
                    ModelById,
                    placementHeight,
                    _armyWorld?.Table,
                    _armyWorld,
                    id => _modelsById.TryGetValue(id, out var m) ? m.AnimationClips : null,
                    _csacSpawner.Random.Next,
                    passesLoadScript,
                    // gInitType11Entity.c:164 calls gGetGroundHeight(&pos, &out, 0, 0): a3 = 0 skips the
                    // dynamic-object search, so the probe is the bare terrain query of func_80066F78
                    // (MechGround.Probe without an object queue). It refines the type-11 base height and
                    // supplies the surface normal of the slope basis when tACT +0x44 bit 0 is set (todo 231).
                    probeGround: p => MechGround.Probe(Map, p));
            }
            else if (record.Type == CactType11Entity.EntityType)
            {
                CactType11Loader.SpawnRecord(
                    record,
                    _entities,
                    ObjectRegistry,
                    ModelById,
                    placementHeight,
                    _csacSpawner.Random.Next,
                    passesLoadScript);
            }
            else if (CactClassFiveEntity.EntityTypes.Contains(record.Type))
            {
                // Class-5 actors (types 5, 20, 26, 28): the same default spawn of gLoadActorChunk
                // (8004D6D4.c:163) reaches the message-2 arm of gHandleType5Entity (800382B4.c
                // L80038318) -> gInitRailMoverEntity (800378BC), which types 26 (gSetupType26Entity.c:68)
                // and 28 (gInitType28Entity.c:53) share. The rail segment needs the Cnet table the
                // record's aRSL list names, so the resolver reads the mission's loaded networks.
                CactClassFiveLoader.SpawnRecord(
                    record,
                    _entities,
                    ObjectRegistry,
                    ModelById,
                    r => CactClassFiveLoader.ResolvePathNetwork(r, _csacSpawner.PathNetworks),
                    _armyWorld?.Table,
                    _armyWorld,
                    id => _modelsById.TryGetValue(id, out var classFiveModel) ? classFiveModel.AnimationClips : null,
                    _csacSpawner.Random.Next,
                    passesLoadScript,
                    probeGround: p => MechGround.Probe(Map, p),
                    // gGetGroundHeight(&pos, 0, 0, 0) of the 0x300 branch of gOrientEntityBasis.c:76-79
                    // and the fall-motion limit of gUpdateFallMotion (8003802C.c:96).
                    groundHeight: (x, z) => LevelGround.Height(Map, x, 0x100000, z, out _),
                    querySurfaceHeight: placementHeight);
            }
        }
        ObjectRegistry.FinishLevelLoad();
        ObjectRegistry.ScreenState = MapObjectRegistry.ScreenStateImmediatePlay;
        ObjectRegistry.CullActiveElevators(MechWorld.X, MechWorld.Z);
        // Build the fire path here, after the army world exists: the playable entry (MenuFlow calls
        // EnableFiring, which calls this method) must not need an explicit EnableEnemyFire, and
        // RunEntityWorldTick gates the tick on the field being non-null.
        _ = EnemyFire;
        // The player entities spawn with the level (gInitPlayerUnit is the type-1 message 2), so a
        // unit attached before the entity world existed takes its team and id now.
        RegisterPlayerEntity(_playerUnit, Actor.Id);
        RegisterPlayerEntity(_secondPlayerUnit, _secondPlayerId);
    }

    /// <summary>
    /// The entity header words a player entity carries for the lock search: obj+0x18, the record
    /// team gInitEntityBase copies (<c>gInitEntityBase.c:118</c>), and obj+0x08 from the shared
    /// counter (<c>gSpawnQueuedEntity.c:57</c>), which gFindNearestOpposingEntity tests
    /// (<c>gFindNearestOpposingEntity.c:67-72</c>). Both exist only once <see cref="EnableObjectives"/>
    /// built the entity world (the player's record team is read there), so the call waits for it.
    /// The port keeps the player out of <see cref="EntityWorld.Units"/>; the id is the counter's next
    /// value at registration, after the level's load-time spawns and before any frame spawn.
    /// </summary>
    private void RegisterPlayerEntity(PlayerUnit? unit, int actorId)
    {
        if (unit is null || _entities is not { } world || actorId == 0) return;
        unit.Team = ResolvePlayerTeam(actorId);
        // obj+0x17: the same base create copies the record's +0x1D (gInitEntityBase.c:120).
        unit.Group17 = unchecked((byte)(MissionEntities.Load(_file)
            .FirstOrDefault(r => r.Type == 1 && r.Id == actorId)?.U8(0x1D) ?? 0));
        unit.QueryCoordSource = () => PlayerPairCoord(unit.RecordId, unit.WorldX, unit.WorldY, unit.WorldZ);
        if (unit.RuntimeId == 0) world.AssignRuntimeId(unit);
        unit.SpawnCompanion(world).InstanceCoord = () => CompanionPairCoord(unit); // gInitPlayerUnit.c:205
    }

    /// <summary>
    /// gSendMessageByTag (func_8004DE80) over the scene's whole D_8009FA40. The port keeps the player
    /// entities, their companions and the drone outside <see cref="EntityWorld.Units"/>; because
    /// gSpawnCompanionEntity.c:95 copies the player's tag and gSpawnQueuedEntity.c:54-59 appends the
    /// companion before its player, each live (unswept) companion answers ahead of its player.
    /// gSendMessageByTag.c:44-49 does not filter on id &lt;= 0 until gSweepRetiredEntities.c:50 unlinks
    /// a RuntimeId == 0 entry at frame end. Registry objects are not message-12 receivers.
    /// </summary>
    private int QueryMessageByTag(int tag, int arg)
    {
        if (_entities is not { } world) return 0;
        foreach (var unit in world.Units)
            if ((unit.RecordId & 0xFFFF) == tag) return world.SendMessageByTag(tag, arg);
        foreach (var player in _playerEntitySlots)
        {
            if (player is null) continue;
            if (player.ChildDC is PlayerCompanionEntity { SweptFromList: false } companion
                && (companion.RecordId & 0xFFFF) == tag)
                return companion.HandleMessage(12, world, arg);
            if ((player.RecordId & 0xFFFF) == tag)
                return player.HandleMessage(12, world, arg);
        }
        return _skyCaptain?.Target is { } drone && (drone.RecordId & 0xFFFF) == tag
            ? drone.HandleMessage(12, world, arg) : 0;
    }

    private void BindInitialPickupsToCsacSpawner()
    {
        if (_pickupsBoundToCsac || _pickupField is null || _csacSpawner is null || _entities is null) return;
        _pickupsBoundToCsac = true;
        // All Precinct Assault type-0x10 pickups are Csac spawners (maxConcurrent = 1, remainingCount = -1).
        // Account for the initial placement (8006125C.c:48-49) and attach a targetable LiveEntity
        // (8004D4F8.c:59) so the retail tSAC countdown (800616A0.c:70-76) only ticks after pickup
        // retirement and no duplicate Csac model spawns while the item is still uncollected.
        foreach (var slot in _csacSpawner.Slots)
        {
            if (slot.Record.Type != WeaponPickups.PlacementPayloadType) continue;
            var item = _pickupField.Items.FirstOrDefault(p => p.SectionId == slot.Record.Id && !_pickupEntities.ContainsKey(p));
            if (item is null) continue;
            slot.TotalSpawned++;
            if (slot.RemainingCount > 0) slot.RemainingCount--;
            var entity = new PickupEntity(slot.Record, item,
                new PickupInstance(slot.Record, item, ModelById(item.ModelId)));
            _entities.Spawn(entity, targetable: true);
            _pickupEntities[item] = entity;
        }
    }

    /// <summary>
    /// Message 10 of every live type-32 pad (<see cref="ResupplyActorEntity"/>): each D_8009FA58
    /// entry is offered as the contact of the frame's pair sweep, and the pad's own handler gates
    /// the pair through gTestEntityFieldMatch and runs gCheckResupplyPadProximity
    /// (gHandleResupplyEntity.c:80-86). Positions and radii are the ones
    /// <see cref="UpdatePlayerTarget"/> publishes for the same entries.
    /// </summary>
    private void OfferResupplyContacts()
    {
        if (_pickups is not { } pickups || _entities is not { } world) return;
        List<ICsacNodeId?>? slots = null;
        for (int slot = 0; slot < pickups.Players.Count; slot++)
        {
            if (pickups.Players[slot] is not { } player) continue;
            int id = slot == 0 ? Actor.Id : _secondPlayerId;
            if (!_playerTargets.TryGetValue(id, out var target)) continue;
            if (slots is null)
            {
                slots = new List<ICsacNodeId?>(_playerTargets.Count);
                foreach (var entry in _playerTargets.Values) slots.Add(entry);
            }
            var contact = new ResupplyContact(target, player, slots);
            foreach (var entity in world.Units)
                if (entity is ResupplyActorEntity pad && entity.RuntimeId != 0)
                    pad.HandleMessage(10, world, contact);
        }
    }

    private void SpawnCsacPickup(CsacSpawnerSlot slot, SpawnedCsacUnit unit)
    {
        // Type-0x10 pickups are driven by WeaponPickups (8002FA20.c / 8002FF6C.c), not the generic
        // registry wrapper. Keep unit in EntityWorld without a hit coord so contact retirement runs
        // gRetireEntity (8004D958.c) -> gSweepRetiredEntities (8004D598.c) ->
        // gRecordSpawnedUnitRetirement (80061020.c) to free the Csac slot for the next respawn.
        ObjectRegistry.LiveObjects.Unregister(unit);
        if (_pickupField is null) return;
        var pickup = WeaponPickups.FromRecord(slot.Record, Map);
        if (pickup is null) return;
        unit.Y = pickup.Y;
        var instance = new PickupInstance(slot.Record, pickup, ModelById(pickup.ModelId));
        unit.QueryCoordSource = instance.Coord;
        unit.FrameTickSink = instance.Tick;
        _pickupEntities[pickup] = unit;
        _pickupField.Add(pickup);
    }

    private void RetirePickupEntity(WeaponPickup item)
    {
        if (_entities is null || !_pickupEntities.Remove(item, out var entity)) return;
        // gApplyRotatingPropProximityEffect (8002FF6C.c:78) calls gRetireEntity (8004D958.c:48-60).
        LiveEntity.Retire(entity, _entities);
    }

    /// <summary>
    /// obj+0x5C/+0x68 of a type-0x10 pickup. gInitRotatingProp snaps only +0x54, so +0x5C keeps the
    /// source position of the base create until message 6 of a spinning pickup steps the yaw +0xC6 by
    /// <c>dt * +0xD4</c> and stores the frame centre under it (gHandleRotatingPropMsg.c, case 6). The
    /// drawn pickup does not turn yet; only the message-12 query reads this.
    /// </summary>
    private sealed class PickupInstance
    {
        private readonly EntityRecord _record;
        private readonly WeaponPickup _pickup;
        private readonly Model? _model;
        private readonly int _step;                     // +0xD4
        private readonly int[] _basis = new int[9];
        private int _yaw;                               // +0xC6
        private bool _placed;

        internal PickupInstance(EntityRecord record, WeaponPickup pickup, Model? model)
        {
            _record = record;
            _pickup = pickup;
            _model = model;
            _step = pickup.Angle >= 0 ? 0 : ((pickup.Rate << 4) / 218) >> 4;
        }

        internal void Tick(int dt)
        {
            if (_step == 0) return;
            _yaw = unchecked(_yaw + dt * _step) & 0xFFF;
            MechWalker.RotationMatrix(_yaw, 0, 0, _basis);
            _placed = true;
        }

        internal CollisionCoord Coord()
        {
            if (_model is null)
                // gInitRotatingProp.c: without a model +0x68 is the largest raw extent << 4.
                return new CollisionCoord(_record.X, _record.Y, _record.Z,
                    Math.Max(Math.Max(_pickup.HalfX, _pickup.HalfY), _pickup.HalfZ), 0, 0);
            return _placed
                ? CollisionCoord.FromModel(_pickup.X, _pickup.Y, _pickup.Z, _model, 0, _basis)
                : CollisionCoord.FromFrameBounds(_record.X, _record.Y, _record.Z, _model.FrameBounds);
        }
    }

    private sealed class PickupEntity : LiveEntity
    {
        private readonly int _recordId;
        private readonly (int X, int Z) _ground;
        private readonly int _y;
        private readonly PickupInstance _instance;

        public PickupEntity(EntityRecord record, WeaponPickup item, PickupInstance instance)
        {
            _recordId = record.Id;
            _ground = (item.X, item.Z);
            _y = item.Y;
            _instance = instance;
            SeedTeamAndGroup(record);
            DamageScript = record.Scripts.ElementAtOrDefault(0);
            RetireScript = record.Scripts.ElementAtOrDefault(1);
            FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
            Health = MaxHealth = unchecked((short)record.Health);
        }

        public override int RecordId => _recordId;
        public override int DispatchType => WeaponPickups.PlacementPayloadType;
        public override (int X, int Z) GroundPosition => _ground;
        public override int Word54 => _y;
        public override CollisionCoord QueryCoord => _instance.Coord();
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == LiveObjectRegistry.MessageFrameTick && data is int dt) _instance.Tick(dt);
            return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// Player +0xA4/+0xAE of slot <paramref name="side"/> (<c>D_8009FA58[side]</c>'s control block):
    /// the label index and the timer the HUD gate reads (<c>gDrawInGameHud.c:204-208</c>). Both
    /// words of the <c>+0xAC</c> control block live in the slot's chase-camera record:
    /// <c>+0xA4</c> is its preset byte (<c>gUpdateChaseCamera.c:249</c>) and <c>+0xAE</c> its
    /// cooldown word: spawn stores <c>900</c> (<c>gResetActorAndPlaceView.c:243,247</c>), Select
    /// cycling restores <c>900</c> (<c>gUpdateChaseCamera.c:232-238</c>), command <c>0x61</c>
    /// sets <c>900</c> and the camera step counts it down (<c>gDispatchQueuedPlayerCommands.c:94</c>,
    /// <c>gUpdateChaseCamera.c:339-351</c>).
    /// </summary>
    public (int Index, int Ticks) HudLabel(int side)
    {
        var (unit, camera) = side switch
        {
            0 => (_playerUnit, ChaseCamera),
            1 => (_secondPlayerUnit, SecondChaseCamera),
            _ => (null, null),
        };
        return unit is not null && camera is not null ? (camera.State, camera.Cooldown) : default;
    }

    /// <summary>
    /// The chase-camera words command 0x61 arms in the same control block: +0xA6 current view
    /// slot, +0xA7 next slot, +0xAA blocked-view timer (gDispatchQueuedPlayerCommands.c:91-93).
    /// <c>gUpdateChaseCamera</c> reads and writes them as current/next/timer of the
    /// <c>Info569EC</c> view of the same <c>+0xAC</c> block
    /// (<c>gUpdateChaseCamera.c:365,374-375,385,387,407-408,412,420,433</c>), so the camera state
    /// of the player's own slot owns them.
    /// </summary>
    public (int Current, int Next, int Timer) HudCameraWords(int side)
    {
        var camera = side switch
        {
            0 => ChaseCamera,
            1 => SecondChaseCamera,
            _ => null,
        };
        return camera is null ? default : (camera.CurrentSlot, camera.NextSlot, camera.BlockedTimer);
    }

    // gDispatchQueuedPlayerCommands (800585B8) runs inside each player entity's func_800588D4
    // (gUpdatePlayerEntity.c:213), followed by the +0xAE countdown of gUpdateChaseCamera (800569EC)
    // with the frame's elapsed retail ticks. Both players of D_8009FA58 carry their own words.
    private void UpdateHudLabel()
    {
        if (_purchasePads is not { } pads) return;
        UpdateHudLabel(_playerUnit, pads, _playerAim, ChaseCamera);
        // Each entity carries its own control block, so a queued 0x5F clears that player's own target
        // pointer (+0x6C) - P2's aim state, not P1's.
        UpdateHudLabel(_secondPlayerUnit, pads, _secondPlayerAim, SecondChaseCamera);
    }

    private static void UpdateHudLabel(PlayerUnit? player, PurchasePadSystem pads,
        PlayerAim? aim, ChaseCameraState camera)
    {
        if (player is null) return;
        if (pads.QueuedCommandCount(player) != 0)
        {
            var queue = pads.CommandQueueOf(player);
            // gDispatchQueuedPlayerCommands (800585B8, gDispatchQueuedPlayerCommands.c:76-106):
            // the switch acts on the handled opcodes and dequeues the slot through
            // func_8002A5B4 without advancing i, so a following handled entry runs in the same
            // pass; every other op stays queued (i++). This port wires 0x5F and 0x61; 0x60/0x62
            // keep their retail fields pending until those are ported.
            for (int i = 0; i < queue.Count;)
            {
                var (kind, value) = queue[i];
                switch (kind)
                {
                    case 0x5F:
                        // :83-85 clears the control block's current target pointer (+0x6C) only -
                        // the ported handle is PlayerAim.Target (gAcquirePlayerLockOnTarget.c:62);
                        // the exclusion pointer (+0x70) and the aim slew stay like retail's unk70.
                        aim?.ClearTarget();
                        queue.RemoveAt(i);
                        break;
                    case 0x61:
                        // :90-94 writes +0xA4 (info->state, gUpdateChaseCamera.c:249), the
                        // chase-camera words (+0xA6 current slot = 1, +0xA7 next slot = 1, +0xAA
                        // blocked-view timer = 0) and the +0xAE timer = 900, which is the camera
                        // cooldown word the HUD label gates on (gDrawInGameHud.c:204-208). The
                        // camera step that runs later in this same frame (gUpdatePlayerEntity.c:213
                        // dispatch before :292 camera) reads all of them and counts +0xAE down
                        // (gUpdateChaseCamera.c:339-351).
                        camera.State = value;
                        camera.ArmCommandWords();
                        camera.Cooldown = 900;
                        queue.RemoveAt(i);
                        break;
                    default:
                        i++;
                        break;
                }
            }
        }
        // The +0xAE countdown itself belongs to the camera (gUpdateChaseCamera.c:339-351, see
        // ChaseCameraState.StepTransform), which runs later in this frame after the command pass.
    }

    public RadarReference? HudPartner(int side)
    {
        var body = side == 0 ? _secondPlayer : _walker;
        return body is null ? null : new RadarReference(body.X, body.Z, unchecked((short)body.Angle));
    }

    /// <summary>The current lock's world aim point (player control +0x6C), supplied by lock-on.</summary>
    public (int X, int Y, int Z)? HudLockedTarget =>
        ReadPlayerLockPoint() is { } point ? (point.X, point.Y, point.Z) : null;

    private PlayerAim _playerAim = new();

    /// <summary>
    /// The second player's lock and aim, the P2 counterpart of <see cref="_playerAim"/>: every entry of
    /// D_8009FA58 owns the target pointer and the slew words of its own control block
    /// (gUpdatePlayerEntity.c:276-278 runs gAcquirePlayerLockOnTarget per entity, :287 gSlewEntityAim,
    /// :288 gUpdatePlayerTargetLock), so P2's shot aims at P2's lock, not P1's.
    /// </summary>
    private PlayerAim _secondPlayerAim = new();

    private int LockIdentity(LiveEntity entity) => entity is SkyCaptainTarget
        // The Captain is simulated outside EntityWorld.Units. Its collision binding is
        // removed for the grounded corpse and restored by the existing rearm path.
        ? (entity.Coord.HasValue ? entity.RecordId : 0)
        : entity.RuntimeId;

    private void AcquirePlayerLock(bool automatic)
    {
        if (_walker is not { } body) return;
        AcquireLock(body, _playerUnit, _playerUnit?.Team ?? _playerTeam, _playerAim, automatic);
    }

    private void AcquireSecondPlayerLock(bool automatic)
    {
        if (_secondPlayer is not { } body) return;
        AcquireLock(body, _secondPlayerUnit, _secondPlayerUnit?.Team ?? ResolvePlayerTeam(_secondPlayerId),
            _secondPlayerAim, automatic);
    }

    /// <summary>
    /// gAcquirePlayerLockOnTarget (func_8006C34C) for one player entity and its control block. The
    /// search is gFindNearestOpposingEntity(object, ...) (<c>gAcquirePlayerLockOnTarget.c:60</c>), so
    /// the seeker is the acting player: its own +0x18 team is the one each candidate is compared
    /// with (<c>gFindNearestOpposingEntity.c:67-69</c>) and its own entity is skipped (<c>:76-78</c>).
    /// </summary>
    private void AcquireLock(MechBody body, PlayerUnit? source, int team, PlayerAim aim, bool automatic)
    {
        if (_entities is not { } world) return;
        aim.Acquire(body, team, LockCandidates(), automatic);

        IEnumerable<(LiveEntity Entity, int Team, int Id)> LockCandidates()
        {
            foreach (var entity in world.Active)
            {
                int? team = entity switch
                {
                    SpawnedCsacUnit unit => unit.Team,
                    CaptureObjective objective => objective.Team,
                    ObjectiveChildPart child => child.Team,
                    _ => null,
                };
                if (team.HasValue) yield return (entity, team.Value, entity.RuntimeId);
            }
            // gFindNearestOpposingEntity.c:65-90 walks D_800A8F90 with no type filter, and the
            // player entities of D_8009FA58 are members of it (flag 8, gInitPlayerUnit.c:207), so
            // the other player is a candidate like any opposing entity; the team, id, exclusion,
            // self and 0x20005 tests decide (:67-81). Its type-0x12 companion never qualifies: its
            // +0x24 carries 0x20000 (gInitCompanionEntity.c:99), which :79 rejects.
            foreach (var player in _playerEntitySlots)
                if (player is not null && !ReferenceEquals(player, source))
                    yield return (player, player.Team, player.RuntimeId);
            if (_skyCaptain?.Target is { } captain)
                yield return (captain, _skyCaptain.Team, LockIdentity(captain));
        }
    }

    private CollisionCoord? ReadPlayerLockPoint() =>
        _playerAim.Target is { } target ? EntityAimPoint(target) : null;

    /// <summary>
    /// The +0x5C centre of one live entity, for a reader that holds the block itself (a shot's
    /// spawn target unkC4) rather than the player control's current +0x6C handle. A retired
    /// entity has no identity left and no aim point.
    /// </summary>
    private CollisionCoord? EntityAimPoint(LiveEntity target)
    {
        if (LockIdentity(target) <= 0) return null;
        // A player entity's +0x5C is refreshed every frame from its own instance
        // (gUpdatePlayerEntity.c:281-286), the coordinate the pair pass binds for it.
        if (target is PlayerUnit player)
            return _playerTargets.TryGetValue(player.RecordId, out var playerTarget)
                ? PlayerPairCoord(playerTarget) : null;
        var (x, z) = target.GroundPosition;
        int y = target switch
        {
            SpawnedCsacUnit unit => unit.Y,
            CaptureObjective objective => objective.Y,
            ObjectiveChildPart { Parent: { } parent } => parent.Y,
            _ => target.Coord?.Y ?? 0,
        };
        var coord = BindShotTargetPose(target, target.Coord ?? new CollisionCoord(x, y, z, 0, 0, 0));
        if (coord.PartPose is { } pose && (uint)pose.Frame < (uint)pose.Model.FrameBounds.Count &&
            pose.Model.FrameBounds[pose.Frame] is { Length: >= 3 } bounds)
        {
            // gSlewEntityAim.c:128-131 reads target +0x5C, not the ground position at +0x50.
            (x, y, z) = Gte.TransformWorld(Gte.Load(pose.Matrix), bounds[0], bounds[1], bounds[2]);
        }
        return coord with { X = x, Y = y, Z = z };
    }

    public RadarHudFrame BuildRadarFrame(int side, bool showMap)
    {
        var body = side == 0 ? _walker : _secondPlayer;
        var (sin, cos) = MechMath.SinCos(body?.Angle ?? 0);
        uint playerFlags = _playerUnit?.Flags ?? 0;
        var players = new List<RadarEntityBlip>(2);
        if (_walker is { } first) players.Add(new RadarEntityBlip(first.X, first.Z, 0, playerFlags));
        if (_secondPlayer is { } second) players.Add(new RadarEntityBlip(second.X, second.Z, 0));

        // gInitEntityBase copies obj+0x23 from tACT source +0x1E (8002A5F4.c:132) and the 0x3E arm of
        // the entry pass overwrites it (8004CECC.c:111-113); Capture changes it to MarkA/MarkB
        // (gTryCaptureObjective). Read that live byte rather than the original record again.
        var entities = new List<RadarEntityBlip>(_entities?.Active.Count ?? 0);
        if (_entities is { } world)
        {
            var active = world.Active;
            for (int i = 0; i < active.Count; i++)
            {
                var entity = active[i];
                if (entity.RuntimeId <= 0) continue;
                int type = entity switch
                {
                    // The Csac loader seeds its own bytes straight from the slot's tACT record and does
                    // not write the live +0x23 (CsacUnitSpawner, outside this change).
                    SpawnedCsacUnit unit => unit.SourceSlot.Record.U8(0x1E),
                    CaptureObjective objective => objective.Mark,
                    _ => entity.Word23,
                };
                if (type == 0) continue;
                var (x, z) = entity.GroundPosition;
                entities.Add(new RadarEntityBlip(x, z, (byte)type, entity.Flags));
            }
        }

        RadarEntityBlip? soloOpponent = null;
        if (_skyCaptain?.Target is { } captain)
        {
            var (x, z) = captain.GroundPosition;
            soloOpponent = new RadarEntityBlip(x, z, 0, captain.Flags);
        }
        return new RadarHudFrame(sin, cos)
        {
            ShowMap = showMap,
            PlayerFlags = playerFlags,
            MapBounds = Map.Header.WorldClipRect,
            Players = players,
            SoloOpponent = soloOpponent,
            Entities = entities,
            TargetLock = ProjectHudLock(playerFlags),
        };
    }

    private RadarTargetLock? ProjectHudLock(uint flags)
    {
        if ((flags & LiveEntity.RetiredFlag) != 0 || HudLockedTarget is not { } target ||
            LastView is not { } view) return null;

        var (x, y, z) = MechWorld;
        var (tx, ty, tz) = target;
        var ray = MechCollision.Ray(Map, new Vec3(x, y, z), new Vec3(tx, ty, tz),
            floors: true, callerS1: unchecked((int)0x80000000));
        var clip = ray.Hit ?? new Vec3(tx, ty, tz);
        if (ProjectWorldVertex(x, y, z, view) is not { } anchor ||
            ProjectWorldVertex(clip.X, clip.Y, clip.Z, view) is not { } clipped ||
            ProjectWorldVertex(tx, ty, tz, view) is not { } aimed) return null;
        return new RadarTargetLock((short)Sx((uint)anchor.Xy), (short)Sy((uint)anchor.Xy), anchor.Z,
            (short)Sx((uint)clipped.Xy), (short)Sy((uint)clipped.Xy),
            (short)Sx((uint)aimed.Xy), (short)Sy((uint)aimed.Xy));
    }

    private ElevatorRider? ReadPlayerElevatorRider(int slot)
    {
        if (slot != 0 || _walker is not { } walker) return null;
        return new ElevatorRider(walker.Platform, walker.Form);
    }

    private void SpawnObjective(CaptureObjective objective, bool targetable)
    {
        objective.Coord = _modelsById.TryGetValue(objective.ModelId, out var objectiveModel)
            ? CollisionCoord.FromModel(objective.X, objective.Y, objective.Z, objectiveModel)
            : CoordOf(objective.ModelId, objective.X, objective.Y, objective.Z);
        if (objective.ChildPart is { } child)
            child.Coord = _modelsById.TryGetValue(child.ModelId, out var childModel)
                ? CollisionCoord.FromModel(objective.X, objective.Y, objective.Z, childModel)
                : CoordOf(child.ModelId, objective.X, objective.Y, objective.Z);
        _entities!.SpawnObjective(objective, targetable);
        // gInitEntityBase ends with gQueueOrApplyMapOccupancy (8002A5F4.c:167); during load this
        // stacks onto D_8009F708 for replay in FinishLevelLoad, and at runtime applies immediately.
        if (objective.ChildPart is { } spawnedChild)
            ObjectRegistry.QueueOrApplyEntityOccupancy(spawnedChild);
        ObjectRegistry.QueueOrApplyEntityOccupancy(objective);
    }

    private void RunPostCaptureScript(CaptureObjective objective, int claimantId)
    {
        RunEntityScript(objective.Script, arg1: 0, arg2: claimantId);
        _onPostCaptureScript?.Invoke(objective, claimantId);
    }

    /// <summary>
    /// Test observation: invoked at every func_80069D68 entry (<see cref="RunEntityScript"/>, before
    /// the VM's own first-byte guard of 80069D68.c:163-165), with the entity context, the script
    /// offset, arg1 and arg2 exactly as the caller passed them. This is the managed counterpart of
    /// the round-8 harness call records (tests/host/leaf_entity_r8_harness.c), which count and
    /// argument-check every gInterpretEntityScript call.
    /// </summary>
    internal Action<LiveEntity?, int, int, int>? ScriptEntryTrace { get; set; }

    /// <param name="entity">
    /// The script-owning entity <c>ent</c> (80069D68.c:159): <see cref="EntityWorld.OnScript"/>
    /// supplies the entity whose +0x94/+0x98 script runs, so op 47's zero-tag message-12 query asks
    /// that entity. Null where the caller has no entity (the Sky Captain's runner delegate).
    /// </param>
    private void RunEntityScript(int offset, int arg1, int arg2, LiveEntity? entity = null)
    {
        if (_purchasePads is not { } pads || _objectives is not { } objectives) return;
        ScriptEntryTrace?.Invoke(entity, offset, arg1, arg2);
        var script = pads.Pool.Slice(offset);
        if (script.IsEmpty || script[0] == 0) return; // 80069D68.c:163-165

        if (_skyCaptain is { } sky) pads.SyncFromEconomy(sky.Economy);
        pads.SyncFromMatchScore(objectives.Score);
        RpnsScriptVm.Execute(script, pads.VmState, arg1, arg2, entity);
        pads.SyncToMatchScore(objectives.Score);
        if (_skyCaptain is { } skyAfter) pads.SyncToEconomy(skyAfter.Economy);
        // The script's op-30 write to session word 60 is consumed at frame close, exactly where
        // retail's gUpdateFrameCloseHud.c:45 hook runs func_80049260 (see AdvanceSoloFrame).
    }

    /// <summary>
    /// gRunEntityScript (func_8004DEE0, gRunEntityScript.c:37-42): the per-frame entity-script
    /// wrapper. Unlike the damage and retire producers, which leave the empty-script check to the
    /// VM (80069D68.c:163-165), this wrapper guards both the null script and the zero first byte
    /// itself (gRunEntityScript.c:39) - the only producer-side first-byte check in the retail
    /// code - then enters the VM through <see cref="RunEntityScript"/> with arg1 the dead flag of
    /// the +0x1C health (&lt; 0 means dead) and arg2 -1 (gRunEntityScript.c:40), the call shape
    /// the damage path uses (8002AA1C.c:128-130). Retail calls it only from the two active-list
    /// culls, on the nearest entity within 0x21FFF that carries flag 0x100000 and is not type
    /// 0x24, at most once per 0x12C ticks of D_8009FAA4 against the D_8009F7A4 deadline
    /// (gCullActiveEntitiesSolo.c:104-108,145-147,202; gCullActiveEntitiesSplit.c:95-97,144-146,190).
    /// That proximity selection and its deadline clock are not modelled, so no ported producer
    /// calls this wrapper yet.
    /// </summary>
    internal void RunFrameEntityScript(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (_purchasePads is not { } pads || _objectives is null) return;
        if (entity.FrameScript == 0) return;                       // gRunEntityScript.c:39 script != 0
        var script = pads.Pool.Slice(entity.FrameScript);
        if (script.IsEmpty || script[0] == 0) return;              // gRunEntityScript.c:39 script[0] != 0
        RunEntityScript(entity.FrameScript, entity.Health < 0 ? 1 : 0, -1, entity); // gRunEntityScript.c:40
    }

    private SkyCaptainSystem? _skyCaptain;
    /// <summary>
    /// The Captain's place in the D_8009FA40 chain as a <see cref="LiveObjectRegistry.NextOrdinal"/>
    /// taken at its load spawn (todo 256); until then it ticks after every registry entry.
    /// </summary>
    private long _skyCaptainChainOrdinal = long.MaxValue;

    /// <summary>Test observation: invoked right before each message-6 tick of the Sky Captain.</summary>
    internal Action<SkyCaptainSystem>? SkyCaptainTickTrace { get; set; }
    private CsacUnitSpawner? _csacSpawner;
    private PurchasePadSystem? _purchasePads;
    private int _purchaseFrameTime;
    private EntityWorld? _entities;

    /// <summary>
    /// The entity list (D_8009FA40) for outposts, their child parts, trigger attachments, spawned units
    /// and projectile contacts, or null until the live level is enabled. <see cref="AdvanceSoloFrame"/>
    /// culls and sweeps it once per frame.
    /// </summary>
    public EntityWorld? Entities => _entities;

    /// <summary>The collision coordinate of a model instance at a world position (func_80013AF0).</summary>
    private CollisionCoord CoordOf(int modelId, int x, int y, int z) =>
        CollisionCoord.FromFrameBounds(x, y, z,
            _modelsById.TryGetValue(modelId, out var model) ? model.FrameBounds : Array.Empty<short[]>());

    /// <summary>Shared map-object occupancy and live-object registry (D_800A0C70 / D_800A7040 / D_8009F800).</summary>
    public MapObjectRegistry ObjectRegistry { get; } = new();

    /// <summary>Retail-keyed Csac spawner registered from the mission's Csac records, or null until enabled.</summary>
    public CsacUnitSpawner? CsacSpawner => _csacSpawner;

    /// <summary>
    /// Counts one rendered frame for the trigger time (<see cref="PurchaseFrameTime"/>): the scene
    /// ticks it with the frame counter of the screen capture (80029F48.c:85), which only a draw runs.
    /// </summary>
    public void AdvanceDrawFrame() => _purchaseFrameTime = unchecked(_purchaseFrameTime + 1);

    /// <summary>The frame counter the trigger paths read (<c>D_8009FAA4</c>).</summary>
    public int PurchaseFrameTime => _purchaseFrameTime;

    /// <summary>The purchase-pad system the mission loaded, with the shared RPNS VM state.</summary>
    public PurchasePadSystem? PurchasePads => _purchasePads;

    /// <summary>Live linked map zones (<c>D_8009F6F8</c>), or an empty list before objectives are enabled.</summary>
    public IReadOnlyList<PurchasePad> ActiveMapZones =>
        _purchasePads?.ActiveMapZones ?? Array.Empty<PurchasePad>();

    /// <summary>Player model collision radius (<c>obj+0x68</c>, <c>func_80013AF0</c>).</summary>
    public int PlayerCollisionRadius =>
        _parts.Count > 0 ? CoordOf(_parts[0].Model.Id, MechWorld.X, MechWorld.Y, MechWorld.Z).Radius : 0;

    /// <summary>
    /// Opt-in flag to advance purchase pads, drain <see cref="CsacSpawner"/> and broadcast
    /// message 6 over <see cref="ObjectRegistry"/> during <see cref="AdvanceSoloFrame"/>; the drain runs
    /// before the map-zone scan of that frame.
    /// </summary>
    public bool EnableCsacSpawner { get; set; }

    /// <summary>The 1P Precinct Assault Sky Captain, or null until the live level is enabled.</summary>
    public SkyCaptainSystem? SkyCaptain => _skyCaptain;

    /// <summary>
    /// Direct shot requests of the Sky Captain, drained by LevelEnemyFire each frame;
    /// <see cref="ArmyShots"/> exposes the army world's corresponding queue.
    /// </summary>
    public IReadOnlyList<DirectSpawnArgs> SkyCaptainShots =>
        _skyCaptain is null ? Array.Empty<DirectSpawnArgs>() : _skyCaptain.AttackEnv.DirectShots;

    /// <summary>The counters of the last simulated solo frame.</summary>
    public SoloFrameResult LastSoloFrame { get; private set; }

    /// <summary>
    /// One solo simulation frame (<c>gRunSoloSessionFrame</c>, <c>800271A4.c:177-217</c>) in the
    /// retail phase order: the cull (<c>:178</c>), the queued entity commands (<c>:179</c>), message 6
    /// (<c>:180</c>), the map-zone triggers (<c>:181</c>), the deferred updates (<c>:182</c>), the
    /// entity world tick (<c>:183</c>, whose player update runs <paramref name="steps"/> locomotion
    /// substeps), the region-pass projectile pairs (<c>:200</c>), the registered spawners (<c>:210</c>)
    /// and the retirement sweep (<c>:212</c>).
    /// </summary>
    /// <remarks>
    /// This is the only owner of that order. Input decoding stays in the host, drawing in the
    /// renderer, and a call covers exactly one frame: the per-frame passes run once, no matter how
    /// many locomotion substeps the frame carries. <paramref name="dt"/> is the frame's own clock
    /// delta (<c>gFrameDelta</c>), not the tick count of the substeps.
    /// </remarks>
    /// <param name="dt">The frame delta in retail clock ticks (<c>gFrameDelta</c>, <c>8002703C.c:15,71</c>).</param>
    /// <param name="steps">Locomotion substeps of this frame (one per eight ticks, <c>func_800588D4</c>).</param>
    /// <param name="flags">The translated pad word the player update consumes.</param>
    /// <param name="pad">The analog pad state of the frame.</param>
    /// <param name="rawClockDelta">
    /// The raw elapsed tick difference of the frame (<c>gGameClock - gFrameTickBase</c> before the
    /// 0x3C cap, <c>8002703C.c:67-72</c>), which steps the <c>gFrameTime</c> channel: the model
    /// waves, map-light grid, proximity and pad clocks. Null keeps <paramref name="dt"/> as that
    /// difference, the case where the host's frame delta is already the raw diff (no hitch).
    /// </param>
    /// <returns>The pass counters of the frame.</returns>
    public SoloFrameResult AdvanceSoloFrame(int dt, int steps, uint flags, AnalogPad pad, int? rawClockDelta = null) =>
        AdvanceFrame(dt, steps, flags, pad, secondFlags: null, secondPad: default, rawClockDelta);

    /// <summary>
    /// One two-player split-screen frame (<c>gRunSessionFrame</c>, <c>gRunSessionFrame.c:184-234</c>),
    /// the frame <c>gRunGameFrameLoop</c> selects when <c>D_8009FA0C != 1</c>
    /// (<c>gRunGameFrameLoop.c:130-135</c>). The simulation phases are the solo order with the
    /// split differences: the cull measures against both players
    /// (<c>gCullActiveEntitiesSplit</c>, <c>:226</c>), the map-zone walk (<c>:230</c>) tests both
    /// D_8009FA58 entries, and the entity world tick (<c>:231</c>) steps the second player's
    /// <c>func_800588D4</c> after the first one's from <paramref name="secondFlags"/> and
    /// <paramref name="secondPad"/> (port 1). <paramref name="secondFlags"/> is P2's translated word
    /// (<c>func_800576A8</c> of its own pad, <c>:184-187</c> decodes both), which P2's control
    /// block then reads for the pad gate. The per-player view steps of <c>:233-260</c> (view
    /// anchors, region pass, HUD) are not part of this entry: this method only simulates the
    /// frame; drawing runs afterwards in <see cref="RenderSplit"/> (<c>LevelScene.cs:4421-4436</c>),
    /// which renders both sub-screens from the same frame - player 1's view into the left half,
    /// player 2's into the right - via the host's <c>MenuFlow.RenderLevelViews</c>, with each
    /// sub-screen's own HUD painted by <c>MenuFlow.PaintLevelHud</c>
    /// (<c>MenuFlow.cs:1465-1472,1479-1501</c>).
    /// </summary>
    /// <param name="rawClockDelta">
    /// The raw elapsed tick difference of the frame before the host's 0x3C cap
    /// (<c>8002703C.c:67-72</c>), stepping the <c>gFrameTime</c> channel; null keeps
    /// <paramref name="dt"/> as that difference. See <see cref="AdvanceSoloFrame"/>.
    /// </param>
    public SoloFrameResult AdvanceSplitFrame(int dt, int steps, uint flags, AnalogPad pad,
        uint secondFlags, AnalogPad secondPad, int? rawClockDelta = null)
    {
        if (_secondPlayer is null || _secondPlayerUnit is null || _walkerWorld?.Players != 2)
            throw new InvalidOperationException("EnableSecondPlayer first");
        SecondHeldPadWord = secondFlags;
        return AdvanceFrame(dt, steps, flags, pad, secondFlags, secondPad, rawClockDelta);
    }

    private SoloFrameResult AdvanceFrame(int dt, int steps, uint flags, AnalogPad pad,
        uint? secondFlags, AnalogPad secondPad, int? rawClockDelta = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dt);
        ArgumentOutOfRangeException.ThrowIfNegative(steps);
        if (rawClockDelta.HasValue) ArgumentOutOfRangeException.ThrowIfNegative(rawClockDelta.Value);
        if (MatchResult.HasValue) return default;
        if (steps > 0 && (_walker is null || _walkerWorld is null))
            throw new InvalidOperationException("Attach a walker first");

        // gPrepareAndSubmitFrame.c:161-164: the views of a focus entity the load left behind.
        if (_frameIndex == 0) PlaceFocusViews();
        // gStepGameplayFrameTime.c:89-95 may override gFrameDelta while leaving gFrameTime alone.
        // Unported demo playback (:98-107) rewrites both gFrameTime and gGameClock. The raw channel
        // is the host's raw elapsed diff when it carries one (a hitch above the 0x3C cap), else the
        // frame delta itself; the focus override below rebinds only the simulation.
        int clockDelta = rawClockDelta ?? dt;
        (dt, steps) = ApplyFocusFrameDelta(dt, steps);

        // gRunGameFrameLoop.c:128 (@par Confirmed flow :51): D_8009FA50 increments once at round
        // start, before func_8002703C (tile/texture animations) and the session frame.
        IncrementSceneFrameCounter();

        // gStepGameplayFrameTime.c:67-110: the frame clock D_8009FAA4 steps here, once for the frame.
        _mapLightGrid?.StepFrameTime(clockDelta);
        _proximityFrameTime = unchecked(_proximityFrameTime + clockDelta);
        // gStepGameplayFrameTime.c:112, before the session frame (todo 246).
        StepMapTileAnimations(dt);
        // 8002703C.c:110-114: gStepAnimations(gFrameDelta) runs in the frame-time step, before the
        // passes below, so the frame that is drawn after this call already shows the stepped frame.
        // Its wave list reads the raw gFrameTime, not the delta argument (gStepAnimations.c:79-80).
        _modelWaveFrameTime = unchecked(_modelWaveFrameTime + clockDelta);
        _modelWaves.Advance(_modelWaveFrameTime);
        if (!TextureAnimationsDisabled) _textureAnimations.Advance(dt);

        // :178 gCullActiveEntitiesSolo rebuilds D_800A8F90 for this frame: the command pass, the
        // map-zone scan (80031DE8.c:90) and the deferred updates all read that table. The split
        // frame runs gCullActiveEntitiesSplit instead (:226).
        _walkerFrameOpen = false;
        _frameIndex++;
        if (secondFlags.HasValue) CullActiveSplit();
        else CullActiveSolo();
        // gRunGameFrameLoop.c:161-172 fills one D_800A1920 record per live player entity and
        // publishes the count with gSetSoundSpatialMode (:184). The port resolves its listeners at
        // the play call instead (positional world sfx), so the count comes from the same live players here: two
        // for a split session, one otherwise. func_800458E8 only measures the second record in the
        // two-listener case.
        SfxMixer?.SetSoundSpatialMode(_secondPlayer is not null && (_walkerWorld?.Players ?? 1) >= 2 ? 2 : 1);
        // :179 gDispatchQueuedEntityCommands: the pairs scripts queued before this frame.
        int dispatched = DispatchQueuedCommands(dt);
        // D_8009FA58 holds the player positions of the previous frame's player update (:183 runs after
        // :180), which is what the army handlers see in func_8004E80C during this message 6.
        if (_walker is { } walker)
        {
            UpdatePlayerTargets();
            // Publish the player target before the army handlers step their shared slots.
            _enemyFire?.Sync(_csacSpawner?.SpawnedUnits ?? Array.Empty<SpawnedCsacUnit>(),
                walker.X, walker.Y, walker.Z, _playerTeam);
        }
        // :180 gBroadcastEntityMessage(6, gFrameDelta, 0), including the type-37 Sky Captain tick.
        BeginFocusWalk();
        int message6 = BroadcastMessage6(dt);
        // :181 gUpdateMapZoneTriggers (80031DE8.c) with the pad clock of the frame.
        RunMapZoneTriggers(dt, clockDelta);
        _weapons?.AdvanceKind15(dt);
        _weapons?.UpdateDomeAmmo(dt);
        // One dome block per owner (gInitEffectPools.c:47 keys D_800A22F0 by the weapon state block),
        // so the second player's field mechanism steps on the same frame clock.
        _secondWeapons?.AdvanceKind15(dt);
        _secondWeapons?.UpdateDomeAmmo(dt);
        // :182 gProcessDeferredEntityUpdates: message 4 for entities whose health went below 0.
        RunDeferredUpdates();
        // :183 gRunEntityWorldTick: the player frame tail runs even when locomotion has no substeps.
        if (_walker is not null)
            _ = RunEntityWorldTick(steps, flags, pad, soloFrameDelta: dt, secondFlags, secondPad);
        // :192 func_80026D5C region pass (gRunSessionFrame.c:235 on the split frame): the sweep
        // refills the players' actor buckets, and the projectile pairs leave their shot list here.
        RunPairSweep();
        DeliverShotContactsPhase();
        // 800271A4:195 / 80027510:255,292: one transition tick per view, before the late spawners.
        TickPlayerTransitionFades(dt, secondFlags.HasValue ? 2 : 1);
        // :209 func_80026D1C -> gDispatchEntityMsg0D (func_8004EC74), before the spawners of :210.
        DispatchClosestMessages();
        // :210 gUpdateRegisteredSpawners: a due unit spawns before the sweep sees the list.
        int spawned = RunRegisteredSpawners(dt);
        // :211 func_80026D9C -> gTickScriptTimers (func_80049564), gRunSessionFrame.c:319 on the
        // split frame: the Cfun timers act after this frame's spawners (todo 257).
        RunScriptTimers(dt);
        // :212 gSweepRetiredEntities: message 5 and the unlink, once per frame.
        int swept = SweepRetiredEntities();
        // gParseStreamedModuleChunks (func_8002902C): the requested module's blocks land while the
        // 0x40 load bit of gServiceStreamRequestQueue.c:115 is set, so the portrait chunks of that
        // stream arrive before the frame-close hook steps the animation. It stays ahead of the
        // countdown advance so a stream that advance's stream service starts this frame receives its
        // first chunk pass on the next frame, exactly as when the service still ran at the frame close.
        _portrait?.ServiceChunks();
        AdvanceMatchResults(dt, clockDelta);
        // Frame close (gUpdateFrameCloseHud.c:45 with ScreenState 4): the pending session sound
        // (word 60 / D_8009FACC) plays once and is cleared - this is where the post-capture
        // script's accept beep lands, since the pad call sites already consumed their own fires.
        if (_purchasePads is { } pads)
            PlaySessionSfx(pads.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
        // gUpdateFrameCloseHud (func_800486FC:47-51), the hook gRefreshSoloFrameHud (:33) runs for one
        // player and gRunSessionFrame.c:308 runs for the split frame - both pass enable = 1. The
        // portrait step writes the frame switch, func_800487CC(0) turns it into the layout mode
        // (mode 2 on the rising edge) and the mode-2 gate decides whether the solo panel is emitted.
        if (_portrait is { } portrait)
        {
            // Preserve the preceding close's panel and its drained texels before this close can
            // enqueue another frame. Paint drains at frame end, after this hook in the port.
            _displayPortraitSwitch = FrameSwitch;
            _displayPortraitPanel = _panelShown;
            if (secondFlags.HasValue)
            {
                // gRunSessionFrame.c:274 emit 0, :275 end 0, :307 emit 1, :308 close-step, :313 end 1.
                // Each gEndSubScreenFrame (gEndSubScreenFrame.c:47-53) calls func_8001B4A8(0), whose
                // MDEC arm drains the upload ring only when gSubScreenActive == 0 or gPlayerCount == 1
                // (gSubmitRenderFrame.c:331-357), then toggles gSubScreenActive. In a two-player frame
                // exactly one of the two ends drains, and which one depends on the parity entering the
                // frame: parity 0 drains at :275 before the step, parity 1 at :313 after it. The
                // sub-screen's own draw follows its end's drain inside func_8001B4A8 (:346-362), so
                // sub-screen 0 sees the pre-step drain and sub-screen 1 the post-step one.
                if (_subScreenActive == 0) portrait.Submit(Vram);      // :275, gSubmitRenderFrame.c:331
                if (_displayPortraitSwitch) CapturePortraitVram(ref _displayPortraitVram0, ref _displayPortraitCells0);
                _subScreenActive = (_subScreenActive + 1) & 1;          // gEndSubScreenFrame.c:50-52
                _frameSwitch = portrait.Step(_purchaseFrameTime);       // :308 gUpdateFrameCloseHud
                _hudLayout.Update(0, _frameSwitch, ObjectRegistry.ScreenState);
                _panelShown = _hudLayout.Mode == 2 && _secondPlayer is null;
                if (_subScreenActive == 0) portrait.Submit(Vram);      // :313, gSubmitRenderFrame.c:331
                if (_displayPortraitSwitch) CapturePortraitVram(ref _displayPortraitVram1, ref _displayPortraitCells1);
                _subScreenActive = (_subScreenActive + 1) & 1;          // gEndSubScreenFrame.c:50-52
            }
            else
            {
                // Solo: gRunSoloSessionFrame.c:206 gEndSubScreenFrame also advances the parity (the
                // drain itself is unconditional for gPlayerCount == 1; the port keeps its frame-end
                // paint drain for the solo path).
                _subScreenActive = (_subScreenActive + 1) & 1;
                if (_displayPortraitSwitch) CapturePortraitVram(ref _displayPortraitVram, ref _displayPortraitCells);
                _frameSwitch = portrait.Step(_purchaseFrameTime);
                _hudLayout.Update(0, _frameSwitch, ObjectRegistry.ScreenState);
                _panelShown = _hudLayout.Mode == 2 && _secondPlayer is null;
            }
        }
        // gRunGameFrameLoop.c:140: gUpdateSoundSlotTimers(gFrameDelta) ticks the 32-slot scene voice table.
        UpdateSceneSoundSlotTimers(dt);
        // gRunGameFrameLoop.c:172: gUpdateSoundVoiceAssignments() runs after the simulation/slot pass.
        UpdateSoundVoiceAssignments(dt);
        return LastSoloFrame = new SoloFrameResult(dt, steps, dispatched, message6, spawned, swept);
    }

    /// <summary>
    /// Voice volume word D_8009F338 (gVoiceVolumeBase) this module loaded with: 0x40 from sound
    /// init (gInitSoundState.c:50) unless the front-end options screen rewrote it before the load
    /// (gHandleMusicPreviewMenu.c:92-116; MenuFlow passes its accepted VolumeWord(3) at creation,
    /// while the front-end mixer is still attached, and a mixer-free host passes the word of its
    /// own option storage). Retail keeps one global across the front-end -> module transition and
    /// gGetVoiceVolume.c:26-29 reads it live at every gAppendScriptEvent/gQueueScriptEvent call,
    /// so the ring probe reads this word rather than a constant: a muted word keeps a script voice
    /// event out of the request queue instead of only silencing its samples.
    /// </summary>
    public int ScriptVoiceVolume { get; }

    /// <summary>
    /// Sink for the stream start of one serviced script event ring entry (RPNS ops 12/13, the value
    /// the script pushed), standing in for <c>func_80029520</c> in <c>gServiceStreamRequestQueue</c>.
    /// Set by the live host; the retail audio transition around it is not ported.
    /// </summary>
    public Action<short>? OnScriptEvent { get; set; }

    /// <summary>
    /// Services the script event ring of the scene's VM state the way
    /// <c>gServiceStreamRequestQueue</c> (<c>func_80029C34</c>) does. Retail's only main-executable
    /// call site of <c>func_80029C34</c> is inside <c>func_80027D9C</c> after its suspension and
    /// screen-state-4 gates (asm/us/main.s 0x80027DC4), so the port calls this from the
    /// <c>func_80027D9C</c> port (<see cref="AdvanceMatchResults"/>) behind the same gates instead of
    /// at the frame close. A stream started by a previous
    /// entry ends when its load deadline passes (<c>gUpdatePortraitStream</c>, <c>func_8002A26C</c>,
    /// <c>gUpdatePortraitStream.c:44-50</c>, see the remarks). The service then
    /// returns while <c>Flags &amp; 0x70</c> is set (<c>:81-83</c>), takes at most one entry per frame
    /// (<c>index = (index + 1) &amp; 7</c>, <c>count -= 1</c>, <c>:122-123</c>) and latches
    /// <c>Flags = 0x40</c> with a deadline of <c>0xBB8</c> ticks for the stream it starts
    /// (<c>:115-117</c>). A later event therefore meets a busy ring and is queued at head - 1 by
    /// <c>gQueueScriptEvent</c> (<c>:72-78</c>) instead of being applied directly (<c>:63</c>): while
    /// the <c>0x40</c> bit is set it only latches (<c>:66-67</c>); on any other non-empty ring it runs
    /// the guarded portrait stop (<c>func_80029DD8</c>), whose guard this start clears again (<c>:121</c>).
    /// A request for the stream that is already current takes the same-stream shortcut of
    /// <c>:94-97</c> (todo 211); the audio start itself is not ported.
    /// </summary>
    /// <remarks>
    /// <c>0xBB8</c> is retail's load-timeout fallback, not how a stream normally ends: it stands in
    /// for the unported audio start. On a normal load <c>gParseStreamedModuleChunks.c:164-165</c>
    /// clears the deadline and the <c>0x40</c> bit once the last chunk has arrived, and the
    /// <c>0x10</c>/<c>0x20</c> bits (<c>gStepSynchronizedPortrait.c:56-70</c>,
    /// <c>gMarkPortraitVoiceStopped.c:35-37</c>) hold the gate only until the voice ends. The
    /// clock compared against the deadline is <see cref="_scriptEventTick"/>, accumulated from the
    /// <paramref name="dt"/> of each <see cref="AdvanceSoloFrame"/> call.
    /// <para>
    /// At the deadline the port follows <c>gUpdatePortraitStream.c:44-50</c>: the deadline clears
    /// (<c>:45</c>), the guarded stop <c>gStopPortraitStreamAndVoice</c> (<c>func_80029DD8</c>,
    /// <c>:46</c>) runs - which clears <c>gLatchFlag</c> and rewrites the flags as
    /// <c>(flags &amp; 0xDF) | 0x08</c> unless <c>gRegisterGuard</c> is set - and, with bit
    /// <c>0x40</c> of <c>gBitFieldState</c> still set, the bit field is zeroed (<c>:48</c>) and
    /// <c>gOutStreamId</c> takes <c>-1</c> (<c>:49</c>). The VAGM restart of <c>:51-56</c> is not
    /// ported (no audio stream, no <c>gCallGateFlag</c>/<c>gGameSuspended</c> model).
    /// </para>
    /// <para>
    /// A chunkless stream (PA/CONFT.MIS carries no <c>CANM</c>) reaches that deadline with nothing
    /// having completed its load, so the expiry is its normal end, exactly as in retail: the same
    /// frame close clears the <c>0x70</c> gate and services the next entry. What the port cannot
    /// reproduce is the reload of a repeated id: its chunk cursor is the mission's next <c>CANM</c>
    /// pair in file order (<see cref="PortraitPlayback.ServiceChunks"/>), because it has no module
    /// streamer attributing a chunk to a stream id.
    /// </para>
    /// </remarks>
    private void ServiceScriptEvents(int dt)
    {
        if (_purchasePads is not { } pads) return;
        var ring = pads.VmState.EventRing;
        // Retail's gFrameTickCounter (D_8009FA2C) is a free-running VSync counter: gFrameCallback
        // (func_8001EFF8) adds 5 to it on every VSync (gFrameCallback.c:60). gFrameDelta, the step
        // the gameplay code receives, is a separate quantity: gStepGameplayFrameTime
        // (func_8002703C) waits for gGameClock (D_8009FA60) to advance by at least five ticks
        // (gStepGameplayFrameTime.c:67-72) and smooths that difference, and gGameClock itself only
        // grows in screen states 4 and 13 (gFrameCallback.c:57-59). So the two counters agree during
        // uninterrupted gameplay but are not the same clock. The host passes its frame delta as dt,
        // so this counter is accumulated from it rather than from the frame count.
        _scriptEventTick = unchecked(_scriptEventTick + dt);
        int frameTick = _scriptEventTick;
        // gUpdatePortraitStream.c:44-50: the load deadline ends a stream that never completed. The
        // deadline clears (:45), the guarded portrait stop gStopPortraitStreamAndVoice (func_80029DD8)
        // runs (:46, which clears the deadline and the latch again and rewrites the flags) and, with
        // bit 0x40 of gBitFieldState still set, the whole bit field is zeroed (:48) and gOutStreamId
        // takes -1 (:49). The VAGM restart of :51-56 has no counterpart: the port has no audio stream.
        if (ring.StreamDeadline != 0 && ring.StreamDeadline < frameTick)
        {
            ring.StreamDeadline = 0;
            ring.StopPortraitStreamAndVoice();
            if ((ring.Flags & 0x40) != 0)
            {
                ring.Flags = 0;
                _portrait?.ClearOutStreamId();
            }
        }
        if ((ring.Flags & 0x70) != 0) return;
        if (ring.TakeNext() is not { } value) return;
        // gServiceStreamRequestQueue.c:94-97: a request for the stream that is already current only
        // clears bit 0x08 (gBitFieldState &= 0xF7) and falls through to the queue tail, so the
        // requested id (gOutStreamId), the chunks already loaded for it and its deadline stay and
        // the start block of :114-118 below is skipped.
        if (_portrait is { } current && value == current.OutStreamId)
        {
            ring.Flags = (byte)(ring.Flags & 0xF7);
        }
        else
        {
            ring.Flags = 0x40;
            ring.Latch = 0;
            ring.StreamDeadline = unchecked(frameTick + 0xBB8);
            // gServiceStreamRequestQueue.c:114: the stream id latch (gOutStreamId) and, with the queue
            // flush of :118, the chunks of the requested module, whose CANM arm queues the portrait
            // frames (PortraitPlayback.StartStream).
            _portrait?.StartStream(value);
            OnScriptEvent?.Invoke(value);
        }
        // Tail of func_80029C34 (:121): starting the request re-arms the guarded portrait stop, so the
        // next non-loading preemption in gQueueScriptEvent can release the voice again.
        ring.RegisterGuard = 0;
    }

    /// <summary>
    /// Message 6 of the Sky Captain (800271A4.c:180) for <paramref name="dt"/> clock ticks, with the
    /// legacy Csac and pad stages of a scene driven without the walker update. The full retail frame
    /// order lives in <see cref="AdvanceSoloFrame"/>; this entry point stays for previews and tests
    /// that step the spawner and the pad clock on their own.
    /// </summary>
    /// <remarks>
    /// Called right after <see cref="AdvanceWalker"/> it continues that frame, so it does not repeat
    /// the queued-command pass the walker's retirement stage already ran; called on its own it opens
    /// its own frame. <see cref="CommandPassCount"/> makes that ownership observable.
    /// </remarks>
    public void AdvanceSkyCaptain(int dt)
    {
        if (!_walkerFrameOpen) _frameIndex++;
        _walkerFrameOpen = false;
        if (EnableCsacSpawner && _csacSpawner is not null)
        {
            // D_8009FA58 as the last player update left it (see AdvanceSoloFrame).
            if (_walker is { }) UpdatePlayerTargets();
            // The Captain takes its chain place inside the registry walk (todo 256).
            BroadcastRegistryMessage6(dt);
            // func_800616A0 (gUpdateRegisteredSpawners) runs in the entity update, before the node
            // list walk of func_80031DE8 (:90): a unit due this frame stands in D_800A8F90 for this
            // frame's scan, which is why the drain precedes it.
            _csacSpawner.Drain(dt);
            // gCullActiveEntitiesSolo (800271A4.c:178) rebuilds D_800A8F90 before the zone scan (:90)
            // and the command pass (func_8004CECC) read it. AdvanceWalker normally ran it already for
            // this frame; this path can also run without the walker step, so it culls on its own.
            _entities?.CullActive(_walker?.X ?? MechWorld.X, _walker?.Z ?? MechWorld.Z);
            AdvancePurchasePads(dt, dispatchCommands: true);
            // gRunSoloSessionFrame (800271A4.c:210-212) sweeps retired entities after spawners and
            // timers, decrementing Csac TotalSpawned via gRecordSpawnedUnitRetirement (8004D598.c:51-52).
            _entities?.SweepRetired();
        }
        else
        {
            TickSkyCaptain(dt);
        }
    }

    /// <summary>gCullActiveEntitiesSolo (:178) for the entity list D_8009FA40 and the placed elevators.</summary>
    private void CullActiveSolo()
    {
        var (x, z) = CullCentre();                                                     // :92-99
        var selected = _entities?.CullActive(x, z, selectFrameScript: ProximityScriptDue());
        ObjectRegistry.CullActiveElevators(x, z);
        if (selected is not null) RunFrameEntityScript(selected);
    }

    /// <summary>
    /// gCullActiveEntitiesSplit (<c>func_8004E248</c>, <c>gRunSessionFrame.c:226</c>) for the entity
    /// list and the placed elevators: the distance to the first player, or the smaller one to the
    /// second player when that exceeds 0x21FFF. The focus entity <c>D_8009F9A0</c> replaces both
    /// positions (<c>gCullActiveEntitiesSplit.c:86-91</c>).
    /// </summary>
    private void CullActiveSplit()
    {
        var (x, z) = CullCentre();
        (int X, int Z)? second = CameraOverrideFocus is not null ? (x, z)
            : _secondPlayer is { } body ? (body.X, body.Z) : null;
        var selected = _entities?.CullActive(x, z, second, ProximityScriptDue());
        ObjectRegistry.CullActiveElevators(x, z, second);
        if (selected is not null) RunFrameEntityScript(selected);
    }

    // D_8009FAA4 is the raw frame clock (gStepGameplayFrameTime.c:67-71), not the
    // potentially focus-overridden gFrameDelta. D_8009F7A4 starts at zero
    // (gInitMarkerColorsAndPools.c:70) and is shared by the two culls.
    private int _proximityFrameTime;
    private int _proximityScriptDeadline;

    private bool ProximityScriptDue()
    {
        if (_proximityScriptDeadline > _proximityFrameTime) return false;
        _proximityScriptDeadline = unchecked(_proximityFrameTime + 0x12C);
        return true;
    }

    /// <summary>
    /// gDispatchQueuedEntityCommands (:179, func_8004CECC): the (kind, value) pairs a script queued
    /// before this frame act only after the issuing script returned, so the pass never nests in the
    /// script or in the pad trigger that ran it. gStepPendingMessages (8004DB74) retries full slot
    /// tables first.
    /// </summary>
    /// <remarks>
    /// Retail runs this pass once per frame (800271A4.c:179). The port has three drivers that can
    /// reach it - <see cref="AdvanceSoloFrame"/>, <see cref="AdvanceWalker"/>'s retirement stage and
    /// <see cref="AdvanceSkyCaptain"/> - and the legacy pair calls the last two in one frame, so a
    /// frame marker makes the pass idempotent within <see cref="_frameIndex"/>: the second and third
    /// caller of the same frame return 0 without touching the queue. Pairs queued during a pass stay
    /// pending until the next frame's pass, which is where the retail order puts them as well.
    /// </remarks>
    private int DispatchQueuedCommands(int dt)
    {
        if (_entities is not { } world) return 0;
        if (_lastCommandPassFrame == _frameIndex) return 0;
        _lastCommandPassFrame = _frameIndex;
        CommandPassCount++;
        return PurchasePads?.RunEntityCommands(world, dt) ?? 0;
    }

    private long _frameIndex;
    private uint _sceneFrameCounter;

    /// <summary>
    /// Advances <c>D_8009FA50</c> (<c>gSceneFrameCounter</c>) at the start of a game-loop round
    /// (<c>gRunGameFrameLoop.c:128</c>), before any pass in the frame reads it.
    /// </summary>
    private void IncrementSceneFrameCounter()
    {
        _sceneFrameCounter = unchecked(_sceneFrameCounter + 1);
        if (_spawnFactory is { } factory)
            factory.ParticlePoolState.FrameCounter = unchecked(factory.ParticlePoolState.FrameCounter + 1);
    }
    private long _lastCommandPassFrame = -1;
    /// <summary>
    /// Stand-in for the retail frame tick counter <c>gFrameTickCounter</c> (<c>D_8009FA2C</c>) as the
    /// script event ring sees it: advanced by the <c>dt</c> of every <see cref="AdvanceSoloFrame"/>,
    /// the way <c>gFrameCallback</c> adds 5 per VSync (<c>gFrameCallback.c:60</c>).
    /// </summary>
    private int _scriptEventTick;
    private bool _walkerFrameOpen;
    private PortraitPlayback? _portrait;
    private ScriptEventRing? _portraitRing;
    private readonly HudLayoutMode _hudLayout = new();
    private int _frameSwitch;
    private bool _panelShown;

    /// <summary>
    /// Number of queued-command passes the scene has executed. Retail runs at most one per frame;
    /// the golden-order tests read this to hold the legacy <see cref="AdvanceWalker"/> +
    /// <see cref="AdvanceSkyCaptain"/> pair to that rule.
    /// </summary>
    public int CommandPassCount { get; private set; }

    /// <summary>
    /// gBroadcastEntityMessage(6, dt, 0) (:180) over both halves of the port's entity storage: the
    /// active table D_800A8F90 (<see cref="EntityWorld.BroadcastMessage"/>, func_8004CD6C) and the
    /// live-object registry D_8009F800 that carries the map objects and Csac wrappers
    /// (<see cref="MapObjectRegistry.BroadcastMessage6"/>). The type-37 Sky Captain tick is the
    /// message-6 arm of func_800357C0 and runs inside the registry walk at its chain position
    /// (<see cref="BroadcastRegistryMessage6"/>).
    /// </summary>
    private int BroadcastMessage6(int dt)
    {
        // Lifts created after load (a Csac-spawned type-10 record) join the same positional hook.
        BindElevatorSounds();
        // Deviation (pre-existing storage split): the EntityWorld half is walked before the whole
        // registry, not interleaved with it in D_8009FA40 chain order.
        int delivered = _entities?.BroadcastMessage(LiveObjectRegistry.MessageFrameTick, dt) ?? 0;
        // func_8004CD6C.c:41-54 skips entries with id <= 0; an unallocated registry reports zero.
        delivered += BroadcastRegistryMessage6(dt);
        return delivered;
    }

    /// <summary>
    /// Message 6 over the live-object registry with the type-37 Sky Captain tick (func_800357C0
    /// message 6) at its D_8009FA40 chain position (todo 256): after the entries placed before its
    /// spawn, before every unit spawned later (gAppendEntityToList.c, gBroadcastEntityMessage.c:47-53,
    /// gRunSoloSessionFrame.c:180).
    /// </summary>
    private int BroadcastRegistryMessage6(int dt)
    {
        if (_skyCaptain is null) return ObjectRegistry.BroadcastMessage6(dt);
        return ObjectRegistry.LiveObjects.BroadcastMessage(LiveObjectRegistry.MessageFrameTick, dt, 0,
            _skyCaptainChainOrdinal, () => TickSkyCaptain(dt));
    }

    /// <summary>
    /// One message-6 tick of the Sky Captain, then the army world's view of it. Retail units read the
    /// drone entity itself (+0x50, +0x5C written by gUpdateHoverEnemy.c:381-384), so a unit that ticks
    /// after the Captain in the chain sees this frame's state; the port's army world searches a copy
    /// (<see cref="SyncArmySkyCaptainCandidate"/>), which is refreshed here for those units.
    /// </summary>
    private void TickSkyCaptain(int dt)
    {
        if (_skyCaptain is not { } sky) return;
        SkyCaptainTickTrace?.Invoke(sky);
        sky.Advance(dt, this);
        if (_armyWorld is { } army) SyncArmySkyCaptainCandidate(army);
    }

    /// <summary>
    /// gStepMapTileAnimations (func_80063568, gStepGameplayFrameTime.c:112): steps the D_8009FA04 ScTA
    /// map tile animation list and the D_800A2730 counters feeding the next draw's mode-1 ramp. It runs
    /// in the frame-time step after gStepPendingMessages (:111) and before gStepAnimations (:113) and the
    /// session frame, so its func_80019668 draws precede every draw of message 6 (todo 246).
    /// </summary>
    private void StepMapTileAnimations(int dt)
    {
        MapTileAnimationTrace?.Invoke();
        TilePattern.StepMapTileAnimations(Map.TileAnimations, _tilePatternSource, dt, () => unchecked((uint)_primaryRandom.Next()));
    }

    /// <summary>Test observation: invoked at the start of every map tile animation step.</summary>
    internal Action? MapTileAnimationTrace { get; set; }

    /// <summary>
    /// gUpdateMapZoneTriggers (:181) with the pad clock, the pad command-slot walk and the score sync
    /// of the frame. The Cfun timers run later, in <see cref="RunScriptTimers"/> (:211).
    /// </summary>
    private void RunMapZoneTriggers(int dt, int clockDelta) =>
        AdvancePurchasePads(dt, dispatchCommands: false, tickScriptTimers: false, clockDelta);

    /// <summary>
    /// func_80026D9C (gRunSoloSessionFrame.c:211, gRunSessionFrame.c:319): the scratchpad wrapper of
    /// gTickScriptTimers (func_80049564), after gUpdateRegisteredSpawners (:210) and before
    /// gSweepRetiredEntities (:212). The timer scripts read and write the session words, so the
    /// economy and score syncs of the pad phase bracket the walk here as well.
    /// </summary>
    private void RunScriptTimers(int dt)
    {
        if (_purchasePads is not { } pads || _objectives is not { } objectives) return;
        if (_skyCaptain is { } sky) pads.SyncFromEconomy(sky.Economy);
        pads.SyncFromMatchScore(objectives.Score);
        pads.TickScriptTimers(dt);
        pads.SyncToMatchScore(objectives.Score);
        if (_skyCaptain is { } skyAfter) pads.SyncToEconomy(skyAfter.Economy);
    }

    /// <summary>
    /// Frame phases <see cref="FramePhaseTrace"/> reports; the timer walk itself reports through
    /// <see cref="PurchasePadSystem.TimerWalkTrace"/>.
    /// </summary>
    internal enum FramePhase { RegisteredSpawners, ScriptTimers, SweepRetired }

    /// <summary>Test observation of the frame-close phases (gRunSoloSessionFrame.c:210-212).</summary>
    internal Action<FramePhase>? FramePhaseTrace { get; set; }

    /// <summary>
    /// gProcessDeferredEntityUpdates (:182, 8004CE04.c:49-66). D_800A8F90 holds the players and their
    /// companions (flag 8, gInitPlayerUnit.c:207-208) ahead of runtime-spawned projectiles, and the
    /// registry objects outside <see cref="EntityWorld.Active"/>. Walking every player slot before
    /// <see cref="EntityWorld.ProcessDeferredUpdates"/> ensures gRetirePlayerUnit.c:118's
    /// <c>gFindUnitById(SourceUnitWord &amp; 0x3FFFFFFF)</c> still resolves the lethal
    /// <see cref="ProjectileContact"/> before that projectile's own message 4 clears its runtime id.
    /// </summary>
    private void RunDeferredUpdates()
    {
        if (_entities is not { } world) return;
        foreach (var player in _playerEntitySlots)
        {
            if (player is null) continue;
            if (player.ChildDC is PlayerCompanionEntity { RuntimeId: > 0, Health: < 0 } companion)
                companion.HandleMessage(4, world, null);
            if (player.RuntimeId > 0 && player.Health < 0)
                player.HandleMessage(4, world, null);
        }
        world.ProcessDeferredUpdates();
        // Retail interleaves projectile slots with other entities (gProcessDeferredEntityUpdates.c:54-60);
        // these separate block drains preserve player-before-projectile only (TODO 377).
        _weapons?.RetireDeferredKind15();
        _secondWeapons?.RetireDeferredKind15();
        foreach (var proxy in _collisionProxies.Values)
        {
            if (proxy.IsRetired || proxy.Health >= 0 && (proxy.Flags & LiveEntity.QuartileFlag) == 0) continue;
            if (proxy.Source is not IRegisteredMapObject item || CollisionListProxy.Describe(item) is not { } live
                || (live.Flags & 0x20000000) == 0) continue;
            proxy.Refresh(item.Id, live.Flags, live.Coord);
            world.ProcessDeferredUpdate(proxy);
            proxy.StoreFlags();
        }
    }

    /// <summary>func_80026D5C (:192): update the player collision candidates.</summary>
    private void RunPairSweep() => UpdatePlayerCollisionCandidates();

    /// <summary>func_80026D1C (:209): message 13 to the entities the pair sweep gave a closest partner.</summary>
    private void DispatchClosestMessages()
    {
        if (_entities is { } world) _walkerWorld?.Candidates.DispatchClosestMessages(world);
    }

    /// <summary>gUpdateRegisteredSpawners (:210, 800616A0.c): the Csac slot timers of the frame.</summary>
    private int RunRegisteredSpawners(int dt)
    {
        FramePhaseTrace?.Invoke(FramePhase.RegisteredSpawners);
        return EnableCsacSpawner && _csacSpawner is not null ? _csacSpawner.Drain(dt) : 0;
    }

    /// <summary>gSweepRetiredEntities (:212, 8004D598.c:39-71): message 5, the unlink and the free.</summary>
    private int SweepRetiredEntities()
    {
        FramePhaseTrace?.Invoke(FramePhase.SweepRetired);
        int freed = 0;
        foreach (var (source, proxy) in _collisionProxies)
        {
            if (!proxy.IsRetired) continue;
            ((IRegisteredMapObject)source).OnMessage(5, 0, 0);
            _collisionProxies.Remove(source);
            freed++;
        }
        if (_entities is { } world)
        {
            foreach (var player in _playerEntitySlots)
            {
                if (player?.ChildDC is PlayerCompanionEntity { RuntimeId: 0, SweptFromList: false } companion)
                {
                    companion.HandleMessage(5, world, null);
                    companion.SweptFromList = true;
                    freed++;
                }
            }
        }
        return freed + (_entities?.SweepRetired() ?? 0);
    }

    /// <summary>The region-pass projectile pairs of the frame (<see cref="DeliverShotContacts"/>).</summary>
    private void DeliverShotContactsPhase()
    {
        if (_entities is { } world) DeliverShotContacts(world);
    }

    private void AdvancePurchasePads(int dt, bool dispatchCommands, bool tickScriptTimers = true,
        int? clockDelta = null)
    {
        if (_purchasePads is not { } pads || _objectives is not { } objectives) return;
        _purchaseFrameTime = unchecked(_purchaseFrameTime + (clockDelta ?? dt)); // gFrameTime, not gFrameDelta
        // Refresh D_8009FA58 player targets before syncing D_800A8F90 (retail spawns players into
        // D_8009FA40 with flag 8 in 800579D4.c:207, so gCullActiveEntitiesSolo/Split always place
        // them in D_800A8F90 for 80031DE8.c:119-144).
        if (_walker is { }) UpdatePlayerTargets();
        // D_800A8F90 for this frame, in the frame order retail walks it (the node list, 80031DE8.c:90).
        // A table a caller assigned itself stays as it is; the walk below then rescans from it.
        if (!pads.OwnsTable) pads.SyncTargetCandidates(_entities?.Active, _playerTargets.Values);
        if (_skyCaptain is { } sky) pads.SyncFromEconomy(sky.Economy);
        pads.SyncFromMatchScore(objectives.Score);
        // The pad command-slot walk keeps the pad phase. The legacy AdvanceSkyCaptain path still runs
        // the Cfun timers here, after its spawner drain; the frame drivers run them at :211.
        if (tickScriptTimers) pads.TickTimers(dt);
        else pads.StepPadCommandSlots();
        if (_walker is { })
        {
            UpdateMapZoneTriggers(pads, dt);
            // Type-14 trigger attachments: func_8003151C message 10 tests a pad against the player
            // entity the message carries (8003151C.c:105-122), so the scene walks the D_8009FA58
            // entries it has (80031DE8.c:19) instead of measuring from the P1 body alone.
            var players = _playerTargets.Values;
            _playerSlots.Clear();
            foreach (var player in players) _playerSlots.Add(player);
            foreach (var pad in pads.Pads)
            {
                // The pad gate itself (unkA0 bit 0x10) sits before the test in 8003151C.c:106.
                if (pad.Kind != PurchasePadKind.TriggerAttachment) continue;
                if (pad.IsRetired || !pad.IsEnabled) continue;
                foreach (var player in players)
                {
                    // The entity's own obj+0x50/54/58 and its model radius at +0x68 (80031C74.c:84-100)
                    // are the collision coordinate the entity carries; do not measure from the P1 body.
                    // The operative type-14 position gate is the collision-grid pair sweep
                    // (gProcessCellCollisionPairs.c:49-52 -> gTestEntityPairCollision.c:45-100), not a
                    // per-axis box: the approximate radial horizontal distance against the <<4 width
                    // sum and |dy| against the <<4 height sum of the raw pad word (obj+0x6C/+0x6E) and
                    // the walker's frame-record words, behind the radius-sum broad phase, all strict
                    // (800620D8.c:58-59,91-94), and then the narrow phase gTestPartPairHit must also
                    // return non-zero (800620D8.c:95) before the sweep delivers message 11 (:98-100),
                    // which TryTriggerPad delivers below through the pad's slot-0 script at obj+0x94
                    // (pad-pair boundary work).
                    if (!Type14PadPairGate(pad, player))
                        continue;
                    // The pad script's op-30 result (63 accept / 73 deny) plays once here, mirroring
                    // the frame-close consume of gUpdateFrameCloseHud.c:45 -> func_80049260.
                    PlaySessionSfx(pads.TryTriggerPad(pad, player, frameTime: _purchaseFrameTime,
                        playerSlots: _playerSlots).SfxId);
                    // Type 14 uses its byte at +0x28 for attachment behavior (80030DE0.c:115).
                }
            }
        }
        // func_8004CECC: the (kind, value) pairs a script queued this frame act only after the issuing
        // script returned, so gRetireEntity (8004CECC.c:108-114) never nests in the script or in the
        // pad trigger that ran it. gStepPendingMessages (8004DB74) retries full slot tables first.
        // The solo frame dispatches the queue in its own phase before message 6 (800271A4.c:179); the
        // legacy AdvanceSkyCaptain path dispatches through the same once-per-frame marker.
        if (dispatchCommands) DispatchQueuedCommands(dt);
        pads.SyncToMatchScore(objectives.Score);
        if (_skyCaptain is { } skyAfter) pads.SyncToEconomy(skyAfter.Economy);
    }

    /// <summary>
    /// The type-14 position gate of the pad scan (<see cref="AdvancePurchasePads"/>), exposed for
    /// tests so a boundary assertion reads the same predicate the frame runs; it evaluates the
    /// body's current position, so a test moves the walker and calls it directly. The pair test of
    /// gTestEntityPairCollision (800620D8.c:45-95): the broad phase up to the width/height sums
    /// (<see cref="EntityPairCollision.ReachesPartTest"/>, :45-94) and, when it reaches :95, the
    /// narrow phase gTestPartPairHit (func_80061CAC) non-zero. The pad carries no Cobj model, so
    /// the mode word is the walker's model+0xC bit 27 alone (asm func_80061CAC at 0x80061CE0-0x80061D28):
    /// case 1/2 transforms the pad centre (coord+0x34, obj+0x5C) through the walker's inverse view
    /// matrix (gBuildViewMatrix of coord+0x04, func_8001A970) and tests the walker's 3DBB part boxes
    /// (shape at model+0x34, record of the coord+0x48 frame, obj+0x70) against it with the pad's
    /// coord+0x40 radius (obj+0x68) through func_800618CC — per axis
    /// |v - (centre &lt;&lt; 4)| &lt; (extent &lt;&lt; 4) + radius, strict, element 0 skipped when the
    /// count is 2 or more (asm func_800618CC at 0x800618D4-0x800618E4). Which of case 1/2 the retail
    /// cell order picks does not change the verdict: the pad contributes no parts either way.
    /// </summary>
    internal bool Type14PadPairGate(PurchasePad pad, PlayerTarget player)
    {
        var playerCoord = PlayerPairCoord(player);
        return EntityPairCollision.ReachesPartTest(pad.PairCoord, playerCoord)
            && EntityPairCollision.PartHitMask(pad.PairCoord, playerCoord) != 0;
    }

    /// <summary>
    /// The player entity's collision-grid pair coordinate: its obj+0x28 model instance, not the body
    /// origin. Retail refreshes obj+0x5C every frame as the obj+0x2C basis transform of the frame
    /// record of obj+0x70 (gUpdatePlayerEntity.c:281-286, func_800588D4 at 0x80058B7C), gSetModelFrame
    /// rewrites obj+0x68/+0x6C/+0x6E from the same record on every frame change (gSetModelFrame.c:74-76),
    /// and gTestPartPairHit reads the record through the same basis for the part test — the same
    /// instance coord the enemy-fire path binds (<see cref="CollisionCoord.FromModel"/>). A target
    /// without a live body keeps the published frame-0 words; with no part pose on either side the
    /// narrow phase is mode 0, which returns 0x10001 without testing (func_80061CAC case 0).
    /// </summary>
    private CollisionCoord PlayerPairCoord(PlayerTarget player) =>
        PlayerPairCoord(player.RecordId, player.X, player.Y, player.Z);

    /// <summary>
    /// The pair coord of the player entity carrying <paramref name="recordId"/> at
    /// (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>): the same live
    /// model-derived coord <see cref="PlayerPairCoord(PlayerTarget)"/> builds, addressed by id so
    /// the D_8009FA58 adapter can ask for a slot's entity without a <see cref="PlayerTarget"/>.
    /// </summary>
    private CollisionCoord PlayerPairCoord(int recordId, int x, int y, int z)
    {
        MechBody? body = recordId == Actor.Id ? _walker
            : recordId == _secondPlayerId ? _secondPlayer : null;
        if (body is null)
            return CoordOf(_parts[0].Model.Id, x, y, z);
        return CollisionCoord.FromModel(body.X, body.Y, body.Z, _parts[0].Model,
            body.InstanceFrame, body.Basis);
    }

    /// <summary>
    /// The D_8009FA58 slot adapter of gQueryBaseEntityField selector 5
    /// (<c>EntityWorld.PlayerEntitySlot</c>): slot 0 is the first player unit and slot 1 the
    /// second, exactly as <c>_playerEntitySlots</c> holds them (<c>gInitPlayerUnit</c>
    /// 800579D4.c:176-191 registers one entry per spawned player unit; a solo session leaves the
    /// second entry empty, which retail dereferences through the null pointer - the base handler
    /// refuses that read rather than inventing a value). The coord is the live model-derived pair
    /// coord of the slot's unit, the same words the pair tests read (+0x5C vector, +0x68 radius).
    /// </summary>
    private PlayerQuerySlot? QueryPlayerEntitySlot(int slot)
    {
        if ((uint)slot >= (uint)_playerEntitySlots.Length) return null;
        var unit = _playerEntitySlots[slot];
        if (unit is null) return null;
        var coord = PlayerPairCoord(unit.RecordId, unit.WorldX, unit.WorldY, unit.WorldZ);
        return new PlayerQuerySlot(coord.X, coord.Y, coord.Z, coord.Radius);
    }

    /// <summary>
    /// The D_8009FA58 entries a trigger test of this frame reads (80031DE8.c:19, 8003151C.c:105-122):
    /// the P1 body at slot 0 and — only when the caller attached a second player body — slot 1.
    /// </summary>
    public IReadOnlyList<PlayerTarget> PlayerTargets => _playerTargets.Values.ToList();

    /// <summary>
    /// Registers a second player entity in D_8009FA58[1] for both the map-zone candidate table
    /// (800579D4.c:189,207; 8004E248.c:140) and the type-14 trigger walk (8003151C.c:105-122).
    /// Replacing an existing second player removes its previous registration so no duplicate entries
    /// accumulate.
    /// </summary>
    /// <param name="body">The second player's body; only slot 1 accepts it.</param>
    /// <param name="actorId">Its actor record id (obj+0x14): 16 in CONFT.MIS.</param>
    public void AttachSecondPlayer(MechBody body, int actorId) =>
        AttachSecondPlayer(body, actorId, body.Y);

    private void AttachSecondPlayer(MechBody body, int actorId, int spawnEyeY)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfZero(actorId);
        if (actorId == Actor.Id)
            throw new ArgumentException($"Second player actor id {actorId} collides with player 1.", nameof(actorId));
        if (_secondPlayerId != 0 && _secondPlayerId != actorId && _playerTargets.Remove(_secondPlayerId, out var removed))
            removed.Detach();
        body.Port = 1; // gInitPlayerUnit.c:188-190 stores the registration index in control +0xC1.
        _secondPlayer = body;
        _secondPlayerId = actorId;
        // A fresh entity starts with a clear target pointer and the zeroed slew words of its own
        // control block (gInitPlayerUnit), so its aim state starts over with the body.
        _secondPlayerAim = new PlayerAim();
        // Retail clears the form-progress word (+0xBC) before the spawn eye call
        // (gResetActorAndPlaceView.c:241,278-281), so the spawn eye always uses height bias 0;
        // the hover value 0x10000 is written only later by gResetCompoundEntityAnimation.c:127-129
        // at the end of gInitPlayerUnit. spawnEyeY is the pre-lift gGetGroundHeight value of
        // gResetActorAndPlaceView.c:250 on the production spawn path.
        SecondChaseCamera.PlaceAtSpawn(body.X, spawnEyeY, body.Z, body.Angle, 0);
        AttachSecondPlayerResupply();
        UpdatePlayerTarget(actorId, body, _secondPlayerWeaponInput);
        if (_walkerWorld?.Players >= 2) UpdateCameraGroundAnchors();
        if (_purchasePads is { } pads) pads.TargetCandidatesStale = true;
    }

    private void AttachSecondPlayerResupply()
    {
        if (_secondPlayer is null || _pickups is null || _pickupField is null) return;
        // The entity's own weapon state block (gWeaponSlotInput.c:60-64, gWeaponSlotUpdate.c:145): the
        // +0x78..+0x93 slot arrays gApplyPlayerResupply.c:188-199 refills are the ones its
        // gWeaponSlotInput fires from, so SecondWeapons holds this block instead of a second copy of
        // the same counters. A rebind hands the entity a fresh block, like gInitPlayerUnit does.
        if (_secondSlots is not null) _domePool.Release(_secondSlots);
        var slots = new WeaponSlots { Port = _secondPlayer.Port, DomePool = _domePool };
        slots.Reset(_secondLoadout, _pickupField.Registry, _pickupField.Difficulty, _pickupField.SecondaryDifficulty);
        _secondSlots = slots;
        if (_secondWeapons is not null) _secondWeapons = CreateWeapons(_secondPlayerWeaponInput, slots);
        _pickups.AttachSecondPlayer(PlayerResupplyState.ForWalker(slots,
            () => SecondPlayerUnit?.Health ?? 0,
            v =>
            {
                if (SecondPlayerUnit is not { } unit) return;
                unit.Health = (short)v;
                OnPlayerGauge(unit, unit.Health);
            },
            () => SecondPlayerUnit?.MaxHealth ?? 0,
            // func_8002FC90:179 for the second gPlayerEntities slot: the same info-block binding
            // as player 1, into the unit the split gate reads for player 2 (gRunSessionFrame.c:239).
            () => SecondPlayerUnit?.DamageTimer324 ?? 0,
            v => { if (SecondPlayerUnit is { } unit) unit.DamageTimer324 = (short)v; },
            // func_8002FC90:182 for the second gPlayerEntities slot: the same info-block binding as
            // player 1, into the countdown that gates the second unit's hits
            // (gApplyPlayerHealthDamage.c:97-99).
            () => SecondPlayerUnit?.Invulnerability326 ?? 0,
            v => { if (SecondPlayerUnit is { } unit) unit.Invulnerability326 = (short)v; }),
            _sharedResupplyGaugesBlocked);
    }

    /// <summary>
    /// gUpdateResupplyEntity.c:175-179's <c>+0xDC</c> spawn cell for one paid pad contact: the
    /// player's companion instance (<c>obj-&gt;unkDC + 0x28</c>), the mission's D_800A7040 table and
    /// this frame's gGetViewGroundAnchor points. Null when that player carries no companion instance,
    /// i.e. the C's <c>obj-&gt;unkDC == 0</c> that skips the cell.
    /// </summary>
    /// <remarks>
    /// The instance is the assembled companion part (LSRa slot 2, <see cref="PlayerAssembly"/>'s
    /// <c>parts[1]</c>): func_80057E40:186-190 builds its basis from yaw + yawOffset, pitch and roll,
    /// and :191 writes its position from point 0 of the player's main instance, which is the part's
    /// own translation once shifted by the player's position. The effect point the parent block
    /// resolves (<c>gBuildNodePlacement.c:283-290</c>: func_8003D0F0 then func_8003D9F8) is
    /// attachment point 0 - the definition's <c>+0x1E</c> id byte, 0 in every shipped
    /// <c>D_800A7040[1][0xC8]</c> record - rotated by that basis and translated by that position.
    /// </remarks>
    /// <param name="player">The paid contact's func_8002FC90 block, one of <see cref="PickupItems.Players"/>.</param>
    public ResupplyCell? ResupplyCellFor(PlayerResupplyState player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (SpawnFactory is not { } table) return null;
        var players = _pickups?.Players;
        if (players is null) return null;

        MechBody? body;
        IReadOnlyList<PlayerPart> parts;
        if (players.Count > 0 && ReferenceEquals(players[0], player))
        {
            body = _walker;
            parts = _parts;
        }
        else if (players.Count > 1 && ReferenceEquals(players[1], player) && _secondPlayer is { } second)
        {
            body = second;
            parts = SecondPlayerParts(second);
        }
        else return null;
        if (body is null || parts.Count < 2) return null;

        var companion = parts[1];
        int slot = ReferenceEquals(body, _walker) ? 0 : 1;
        var instance = _respawnCompanion[slot] is { } pose
            ? pose
            : companion.Matrix with
            {
                Tx = body.X + companion.Matrix.Tx,
                Ty = body.Y + companion.Matrix.Ty,
                Tz = body.Z + companion.Matrix.Tz,
            };
        var point = PlayerAssembly.Point(companion.Model, companion.Frame, 0, instance);
        return new ResupplyCell(new ResupplyCompanion(point, instance.W), table, ViewGroundAnchors());
    }

    /// <summary>
    /// Refreshes the D_8009FA58 entities of this frame: the P1 body and, once attached, the second
    /// player. <c>unkAC-&gt;unk40</c> is the player control block's L1 action phase, not the mech
    /// form: 0 is the frame L1 is newly pressed and every other value blocks the pad (80031C74.c:102,
    /// 8002F8B8.c:122, 80055E10.c:9-20). <see cref="CaptureCandidate.IsSpecialActionBlocked"/> decodes
    /// it. Each entry reads its <em>own</em> control block: P1 from <see cref="_playerWeaponInput"/>,
    /// P2 from <see cref="_secondPlayerWeaponInput"/> (80031C74.c:102 reads the contacted player's
    /// <c>other-&gt;ptrAC-&gt;unk40</c>, 8002F8B8.c:110-125 sweeps each D_8009FA58 entry's own word).
    /// </summary>
    private void UpdatePlayerTargets()
    {
        if (_walker is { } walker) UpdatePlayerTarget(Actor.Id, walker, _playerWeaponInput);
        if (_secondPlayer is { } second && _secondPlayerId != 0)
            UpdatePlayerTarget(_secondPlayerId, second, _secondPlayerWeaponInput);
    }

    private void UpdatePlayerTarget(int id, MechBody body, WeaponInput input)
    {
        if (!_playerTargets.TryGetValue(id, out var target))
            _playerTargets[id] = target = new PlayerTarget(id, body.X, body.Y, body.Z);
        var position = CoordOf(_parts[0].Model.Id, body.X, body.Y, body.Z);
        target.X = position.X;
        target.Y = position.Y;
        target.Z = position.Z;
        target.Radius = position.Radius;
        // Retail reads the contacted player's own control-block word here, not the mech form and not
        // the other player's word: a type-1 entity is rejected by 80031C74.c:102
        // (`other->ptrAC->unk40 != 0`) and by the type-14 player list (8002F8B8.c:110-125, the
        // per-entry `(*p)->unkAC->unk40` sweep) while that word is off the L1 press edge. +0xAC is the
        // control block (80055E10.c:22-25) and +0x40 inside it is `control->special.phase`
        // (80055E10.c:9-20), which gWeaponSlotInput decodes from L1 (0x02000000, seeded at
        // 800573A4.c:261-262) every frame. <paramref name="input"/> is this player's own decoder, so
        // P2's gate never follows P1's pad (and vice versa).
        target.Busy = CaptureCandidate.IsSpecialActionBlocked(input.SpecialPhase);
        SyncArmyPlayerTarget(id, target);
        SyncSkyCaptainPlayerTarget(id, target);
    }

    /// <summary>
    /// func_80031DE8 (80031DE8.c:87-208), the per-frame walk of the map-zone node list D_8009F6F8:
    /// every node with <c>node-&gt;id != -1</c> (every CONFT map zone, 80031DE8.c:111-162) drops a
    /// cached target whose id changed, rescans D_800A8F90 when its timer ran out, and tests its
    /// cached target against the trigger box every frame while that target exists. Unassigned nodes
    /// (<c>node-&gt;id == -1</c>) test the D_8009FA58 player targets directly (:164-199). A non-zero
    /// box test releases the node unless it carries flag 2 (:172-184), modelled as
    /// <see cref="PurchasePad.Released"/>.
    /// </summary>

    private void UpdateMapZoneTriggers(PurchasePadSystem pads, int dt)
    {
        // 800319D4.c:114–119 prepends nodes; 80031DE8.c:102–104 starts at the head.
        for (int index = pads.ActiveMapZones.Count - 1; index >= 0; index--)
        {
            var node = pads.ActiveMapZones[index];
            if (node.MapZoneReleasePending)                                // :105-107, :176-184
            {
                if (pads.ReleaseMapZoneAt(index)) return;
                continue;
            }
            if (!node.IsEnabled) continue;                                 // :108-110

            if (node.TargetId == -1)                                       // :111, :164-199 (unassigned node tests D_8009FA58[0..1])
            {
                foreach (var player in _playerTargets.Values)
                {
                    if (!MapZoneBoxAccepts(node, player)) continue;
                    PlaySessionSfx(pads.FireMapZone(node, player).SfxId);
                    if ((node.Flags & 2) == 0)
                    {
                        if (pads.ReleaseMapZoneAt(index)) return;
                        break;
                    }
                }
                continue;
            }

            // :112-118: drop invalid targets, including a detached scene player. The node resets to
            // 600 and goes straight to the next entry: this frame neither decrements nor rescans it.
            if (node.MapZoneTarget is { } cached &&
                (node.MapZoneTargetId != cached.RecordId
                    || cached is PlayerTarget { IsDetached: true }
                    || cached is LiveEntity { RuntimeId: 0 }))
            {
                node.MapZoneTarget = null;                                 // :114
                node.MapZoneTimer = 0x258;                                 // :115 (u16 node->t+0x16)
                continue;
            }

            // :119: the timer is compared against delta only; it is never decremented here.
            if (node.MapZoneTimer < dt)
            {
                var target = pads.SelectMapZoneTarget(node); // :120-144
                if (!ReferenceEquals(node.MapZoneTarget, target))          // :145-150
                {
                    node.MapZoneTarget = target;
                    if (target is not null) node.MapZoneTargetId = target.RecordId;
                }
                // :151-157 (asm/us/main.s:40447-40456): rearm from the existing u16 timer with
                // +600 + (rand & 0x3F); on a miss store and goto next (no second +600 and no -= delta);
                // on a hit add another +600 before falling through to -= delta (:159).
                node.MapZoneTimer = unchecked((ushort)(node.MapZoneTimer + 0x258 + (pads.Random.Next() & 0x3F)));
                if (target is null) continue;
                node.MapZoneTimer = unchecked((ushort)(node.MapZoneTimer + 0x258));
            }
            // :159-160: u16 node->timer -= delta runs on non-rescan frames and on rescan hits,
            // wrapping in 16 bits.
            node.MapZoneTimer = unchecked((ushort)(node.MapZoneTimer - dt));
            if (node.MapZoneTarget is not { } nodeTarget) continue;

            // :168-174: the cached target is tested against the box every frame while it exists.
            if (!MapZoneBoxAccepts(node, nodeTarget)) continue;
            // :106-115: the script of the node runs with arg2 = target id & 0x7FFF, then the node
            // returns 1 and is unlinked and freed unless it carries flag 2 (:115).
            PlaySessionSfx(pads.FireMapZone(node, nodeTarget).SfxId);
            if ((node.Flags & 2) == 0 && pads.ReleaseMapZoneAt(index)) return;
        }
    }

    /// <summary>
    /// The box test of func_80031C74 (80031C74.c:84-103) without the script side: on every axis
    /// <c>|node - target| - target radius - node extent &lt; 0</c>, with both <see cref="PurchasePad"/>
    /// (<c>WorldX/Y/Z</c>) and <see cref="ICsacNodeId"/> (<c>X/Y/Z</c>) in full world units (retail
    /// stores <c>node-&gt;x/y/z &gt;&gt; 8</c> in <c>s16</c> and shifts back by <c>&lt;&lt; 8</c>).
    /// </summary>
    public static bool MapZoneBoxAccepts(PurchasePad node, ICsacNodeId target)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(target);
        long dx = Math.Abs((long)node.WorldX - target.X) - target.Radius - node.ExtentX;
        long dz = Math.Abs((long)node.WorldZ - target.Z) - target.Radius - node.ExtentZ;
        long dy = Math.Abs((long)node.WorldY - target.Y) - target.Radius - node.ExtentY;
        if (dx >= 0 || dz >= 0 || dy >= 0) return false;
        // 80031C74.c:102: <c>other->unk16 == 1 &amp;&amp; (node->flags &amp; 4) &amp;&amp; other->ptrAC->unk40 != 0</c>
        // rejects any type-1 entity whose control block is busy after the box, before the script of :106.
        // The entity carries its own control-block word (<see cref="ICsacNodeId.Busy"/>), not the class.
        return !(node.RequiresWalkerMode && target.DispatchType == 1 && target.Busy);
    }

    /// <summary>The cached target of a map zone (<c>node-&gt;target</c>, 80031DE8.c:131), or null.</summary>
    public ICsacNodeId? MapZoneTargetOf(PurchasePad node) => node.MapZoneTarget;

    /// <summary>True once the map-zone node was freed (<c>gFreeBlock</c>, 80031DE8.c:182).</summary>
    public bool IsMapZoneReleased(PurchasePad node) => node.Released;

    /// <summary>
    /// A read-only snapshot of D_800A8F90 as the map-zone scan reads it (80031DE8.c:119-144): the
    /// frame's active entities (<see cref="EntityWorld.Active"/>, published to
    /// <see cref="PurchasePadSystem.TargetCandidates"/>) followed by the candidates an owner added.
    /// The returned list is isolated from subsequent frame rebuilds and
    /// <see cref="AddMapZoneCandidate"/> calls (or returns the caller-owned table after
    /// <see cref="SetMapZoneCandidates"/>).
    /// </summary>
    public IReadOnlyList<ICsacNodeId?> MapZoneCandidates() =>
        _purchasePads?.TargetCandidates ?? Array.Empty<ICsacNodeId?>();

    /// <summary>
    /// Adds a candidate to the scan of D_800A8F90 (80031DE8.c:127-144) on top of the active entities,
    /// where it stays for the rest of the scene, unlike the per-frame active list.
    /// </summary>
    public void AddMapZoneCandidate(ICsacNodeId? candidate)
    {
        if (_purchasePads is not { } pads) throw new InvalidOperationException("Enable the level first");
        pads.AddTargetCandidate(candidate);
        // A unit placed inside a zone's box fires on the frame it exists (80031DE8.c:119-144 reads the
        // table of that frame); the walk may already have passed this node, so rescan it here.
        if (_walker is null) return;
        foreach (var node in pads.ActiveMapZones)
            pads.RescanMapZoneTarget(node, 1);
    }

    /// <summary>
    /// Supplies D_800A8F90 as the scene's own table: the scan of 80031DE8.c:127-144 then walks exactly
    /// this list every frame. The owning scene stops publishing <see cref="EntityWorld.Active"/>.
    /// </summary>
    public void SetMapZoneCandidates(IReadOnlyList<ICsacNodeId?> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (_purchasePads is not { } pads) throw new InvalidOperationException("Enable the level first");
        pads.TargetCandidates = candidates;
        pads.OwnsTable = true;
        pads.TargetCandidatesStale = false;
        // The table of the current scan changed: the node keeps its cached target where the new scan
        // finds the same entity and drops it where it does not, so no stale candidate outlives it.
        if (_walker is null) return;
        foreach (var node in pads.ActiveMapZones)
            pads.RescanMapZoneTarget(node, 1);
    }

    /// <summary>
    /// The target the candidate scan of 80031DE8.c:119-144 picks for <paramref name="node"/> out of
    /// <paramref name="candidates"/> (default: <see cref="MapZoneCandidates"/>), or null.
    /// </summary>
    public ICsacNodeId? MapZoneTarget(PurchasePad node, IReadOnlyList<ICsacNodeId?>? candidates = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        return candidates is not null
            ? PurchasePadSystem.SelectMapZoneTarget(node, candidates)
            : _purchasePads?.SelectMapZoneTarget(node);
    }

    /// <summary>Faces and marker lines the last <see cref="Render"/> drew for the Sky Captain.</summary>
    public int SkyCaptainPrimitives { get; private set; }

    /// <summary>
    /// The same face count as <see cref="SpawnedUnitPrimitives"/>, not a separate draw pass.
    /// </summary>
    public int SpawnedCsacUnitPrimitives => SpawnedUnitPrimitives;

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for placed type-10 <see cref="Elevator"/> platforms
    /// in <see cref="ObjectRegistry"/>.
    /// </summary>
    public int ElevatorPrimitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for units spawned by <see cref="BuildOrderSpawner"/>
    /// (retired opt-in port extension beyond retail).
    /// </summary>
    public int BuiltUnitPrimitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the Csac units in <see cref="Entities"/> (bought
    /// tanks and helis and other spawner units).
    /// </summary>
    public int SpawnedUnitPrimitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the Cact linked props of
    /// <see cref="Entities"/> (kinds 6/8/30/33/36, <see cref="CactLinkedPropLoader"/>): the
    /// parent model plus the type-11 base of the kinds that spawn one. Kept apart from
    /// <see cref="SpawnedUnitPrimitives"/>, which counts the Csac units only.
    /// </summary>
    public int CactLinkedPropPrimitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for animated Cact type-11 actors in
    /// <see cref="Entities"/> (<see cref="CactType11Loader"/>).
    /// </summary>
    public int CactType11Primitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the class-5 Cact actors in
    /// <see cref="Entities"/> (types 5/20/26/28, <see cref="CactClassFiveLoader"/>): the obj+0x28 model at
    /// the obj+0x2C basis with the frame of the tracked track, submitted by message 3
    /// (<c>gEntityBaseHandler.c:83-87</c>) unless obj+0x24 carries <c>0x20</c>.
    /// </summary>
    public int CactClassFivePrimitives { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the type-32 resupply pads in
    /// <see cref="Entities"/> (<see cref="ResupplyActorEntity"/>, message 3 of
    /// <c>gHandleResupplyEntity.c:87-96</c>): the obj+0x28 model at the obj+0x2C basis in every
    /// state, plus the second instance at obj+0xD4 in states 2 and 5 only, both part group 0 like
    /// the base handler's part mask.
    /// </summary>
    public int ResupplyPadPrimitives { get; private set; }

    /// <summary>
    /// The part mask of the two message-3 submissions: value 1 of
    /// <c>gSubmitModelWithUvOffset(object, 1)</c> (<c>asm/us/main.s:32267-32272</c>) reaches
    /// <c>gDrawModelInstanceParts</c> as arg2, where bit 0 of the mask is the only group drawn
    /// (<c>gDrawModelInstanceParts.c:124-137</c>).
    /// </summary>
    private const int ResupplyPadPartMask = 1;

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the enemy direct shots in flight
    /// (<see cref="LevelEnemyFire.ShotViews"/>): the bolt model of each attack definition's +0x20
    /// aRSL entry, drawn with the player shots' flight-basis matrix (func_8005E47C, 8005F6E8.c:414).
    /// </summary>
    public int EnemyShotPrimitives { get; private set; }

    /// <summary>
    /// Primitives the last <see cref="Render"/> drew for the live enemy muzzle effects
    /// (<see cref="LevelEnemyFire.MuzzleEffects"/>, the gSpawnTypeAtOwner spawns of 8005F6E8.c:431-441):
    /// flat rings or flagged dome patches for kind-0x5C records, and marker lines for other kinds.
    /// </summary>
    public int EnemyMuzzleEffectLines { get; private set; }

    /// <summary>
    /// On-top lines the last <see cref="Render"/> drew for the type-7 (tapered-line) primitives of
    /// the enemy bolt models - the port's <c>WalkTextured</c> only queues face primitives, so the
    /// line bolts (CONFT Cobj 12/14/54) are drawn as segments like the beams.
    /// </summary>
    public int EnemyShotLines { get; private set; }

    /// <summary>
    /// Flat quads the last <see cref="Render"/> queued into the painter's-order draw queue for the
    /// live beams' ribbon/tracer/arc geometry (<see cref="LevelWeapons.BeamPrimitives"/>, the
    /// gBeamPartUpdate.c:389-422 dispatch). Replaces the old post-sort 1px beam lines.
    /// </summary>
    public int BeamQuadPrimitives { get; private set; }

    /// <summary>
    /// Todo 313: beam-segment quads the last <see cref="Render"/> queued for the player draw path's
    /// gEmitObjectBeamSegment call (func_800596C4, reached from gDrawGlowDiscEffect.c:316) - the
    /// gDrawBeamQuad segment of a type-0x0A shot, present only on frames whose own gBeamPartUpdate
    /// call stored the firing side at the control +0x2FC word.
    /// </summary>
    public int PlayerBeamSegmentQuads { get; private set; }

    /// <summary>
    /// Primitives the last <see cref="Render"/> drew for the live player secondary/muzzle/
    /// impact effect spawns (<see cref="LevelWeapons.EffectSpawns"/>, the gSpawnTypeAtOwner calls of
    /// gWeaponFireDispatch.c:287-297 and gBeamPartUpdate.c:424-437): emitter quads for kind-0x57
    /// records (gDrawRibbonList geometry) plus the fallback marker lines of the rest.
    /// </summary>
    public int WeaponEffectLines { get; private set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the live weapon pickups; the models are the ones
    /// <see cref="DrawnPickupPlacements"/> lists.
    /// </summary>
    public int PickupPrimitives { get; private set; }

    /// <summary>Explicitly show viewer-only purchase-pad outlines; off in normal play.</summary>
    public bool ShowPadMarkers { get; set; }

    /// <summary>Outline lines the last <see cref="Render"/> drew for the purchase pads (viewer markers).</summary>
    public int PadMarkerLines { get; private set; }

    /// <summary>
    /// Diagnostic switch of the Cact type-0x60 pass: when true <see cref="Render"/> leaves the
    /// static scene nodes out of the frame. Production never sets it.
    /// </summary>
    internal bool ScenePropsDisabled { get; set; }

    /// <summary>
    /// Faces the last <see cref="Render"/> drew for the static scene nodes of the Cact type-0x60
    /// branch in <see cref="ObjectRegistry.SceneProps"/>.
    /// </summary>
    public int ScenePropPrimitives { get; private set; }

    /// <summary>
    /// Scene props that fell inside the frame's 5x5 cell window with a non-zero cell mask, whether
    /// or not their model could be drawn. The retail drawer culls on exactly that
    /// (<c>gDrawCellWindowModels.c:141-146</c>); the hide bit and the subcell band test are not part
    /// of this count.
    /// </summary>
    public int VisibleSceneProps { get; private set; }

    /// <summary>
    /// Scene props whose model the last <see cref="Render"/> queued into the frame: the drawn-nodes
    /// counterpart of <see cref="VisibleSceneProps"/>, which stops at the cell mask. The difference is the
    /// nodes the hide bit, the subcell band test (<see cref="VisibleSceneProps"/>'s doc) or a missing model
    /// took out.
    /// </summary>
    public int DrawnSceneProps { get; private set; }

    /// <summary>
    /// The Cact type-0x60 nodes the last <see cref="Render"/> considered after the hide test, with what
    /// the pass measured and whether the node reached the draw queue. Diagnostics for the node tests;
    /// the production paths do not read it.
    /// </summary>
    public IReadOnlyList<SceneNodePass> SceneNodePasses => _sceneNodePasses;

    private readonly List<SceneNodePass> _sceneNodePasses = new();

    /// <summary>
    /// Faces the last <see cref="Render"/> queued for the type-12 placed props of
    /// <see cref="MapObjectRegistry.PlacedProps"/> through the region-pass entity draw
    /// (<c>gRunRegionObjectPass</c> message 3, <c>80062EB8.c:66-74</c> -> <c>8002AD58.c:83-87</c>).
    /// </summary>
    public int PlacedPropPrimitives { get; private set; }

    /// <summary>
    /// Placed props the last <see cref="Render"/> admitted through the per-view entity gather
    /// (<c>gBuildSingleViewObjectGrid.c:136-190</c>): the point of the prop's disc nearest the view
    /// anchor lands in a covered cell of the 5x5 block and its own sub-cell bit is set.
    /// </summary>
    public int VisiblePlacedProps { get; private set; }

    /// <summary>
    /// Placed props whose model the last <see cref="Render"/> actually queued: the admitted props
    /// minus those without a bound model or with an empty frame-0 vertex chunk.
    /// </summary>
    public int DrawnPlacedProps { get; private set; }

    /// <summary>
    /// Every placed prop the last <see cref="Render"/> tested, with the gather's own numbers, so a
    /// test can tell an out-of-window prop from one whose sub-cell the view cone does not cover.
    /// Diagnostics; the production paths do not read it.
    /// </summary>
    public IReadOnlyList<PlacedPropPass> PlacedPropPasses => _placedPropPasses;

    private readonly List<PlacedPropPass> _placedPropPasses = new();

    /// <summary>Mutable node words of the Cact type-0x60 nodes, keyed by their registry prop.</summary>
    private readonly Dictionary<SceneProp, SceneNodeState> _sceneNodeStates = new();

    /// <summary>
    /// Secondary PRNG stream (<c>func_800196C4</c>, <c>gAdvanceSecondaryPrng.c</c>), seeded with
    /// <c>0x457</c> (<c>gInitReciprocalTable</c> <c>func_80019828</c> -&gt; <c>gSeedPrng</c> <c>func_800197A8</c>)
    /// for the scene-node ping-pong reload (<c>gDrawCellWindowModels.c:163,166</c>).
    /// </summary>
    private readonly SecondaryPrng _secondaryPrng = new();

    internal SecondaryPrng SecondaryRandom => _secondaryPrng;

    /// <summary>
    /// Node state of <paramref name="prop"/>, created on first use from the record's flag byte
    /// (<c>gSpawnSceneNode.c:246-270</c>). The state outlives a frame: script commands and the
    /// animation timer are node words, not per-frame values.
    /// </summary>
    private SceneNodeState NodeState(SceneProp prop)
    {
        if (_sceneNodeStates.TryGetValue(prop, out var node)) return node;
        node = new SceneNodeState(prop);
        _sceneNodeStates[prop] = node;
        return node;
    }

    /// <summary>
    /// Node state of the first live matching id in descending bucket order, or null if none exists.
    /// <c>gSendSceneNodeCommandById</c> (<c>func_800841C4</c>) scans buckets backwards and each list
    /// forwards; <c>gSpawnSceneNode.c:429-439</c> appends static nodes within their bucket.
    /// </summary>
    internal SceneNodeState? SceneNodeStateOf(int id)
    {
        // gInitMapFromGrdb.c:168-175 allocates the bucket grid one cell smaller per axis.
        int width = Map.Header.Width - 1;
        int height = Map.Header.Height - 1;
        if (width <= 0 || height <= 0) return null;
        int count = width * height;
        int bestBucket = -1;
        SceneNodeState? best = null;
        foreach (var prop in ObjectRegistry.SceneProps)
        {
            if (prop.Id != id) continue;
            int bucket = prop.Column + width * prop.Row;
            if ((uint)bucket >= (uint)count || bucket <= bestBucket) continue;
            var node = NodeState(prop);
            if (node.Retired) continue;
            bestBucket = bucket;
            best = node;
        }
        return best;
    }

    /// <summary>
    /// RPNS op 62 (<c>gSendSceneNodeCommandById</c>, <c>func_800841C4</c>): resolve the scene node by
    /// the id at <c>node +0x54</c> and apply one of the three commands the original implements.
    /// </summary>
    /// <param name="id">Node id to match (<c>gSendSceneNodeCommandById.c:79-81</c>).</param>
    /// <param name="mode">Command byte; anything but <c>0x19</c>, <c>0x1A</c> or <c>0x1B</c> does nothing (:71).</param>
    /// <param name="index">Command value; the zero/non-zero split of :86-127.</param>
    /// <remarks>
    /// The command bodies are the original's own:
    /// <list type="bullet">
    /// <item><description><c>0x19</c> (:86-108): a zero index unlinks and frees the node, a negative one
    /// sets the sound deadline +0x50 to -1 and a positive one to <c>gFrameTime + index * 300</c>; both
    /// then clear the low flag bits, bit 0x80 (the sweep form) included.</description></item>
    /// <item><description><c>0x1A</c> (:110-116): a zero index sets flag 0x08 and freezes the animation,
    /// otherwise the delay +0x4D becomes <c>0x12C / index</c> and bit 0x08 is cleared.</description></item>
    /// <item><description><c>0x1B</c> (:118-126): a zero index sets the hide bit 0x10, any other value
    /// clears it.</description></item>
    /// </list>
    /// An unknown id and an unknown command byte return without touching anything, like the original.
    /// </remarks>
    private void SendSceneNodeCommandById(int id, int mode, int index)
    {
        if (SceneNodeStateOf(id) is not { } node) return;
        switch (mode)
        {
            case 0x19:
                if (index == 0)
                    node.Retired = true; // :93-100: unlink from the bucket and free the block
                else
                {
                    node.SoundTime = index < 0 ? -1 : unchecked(_purchaseFrameTime + index * 300); // :101-106
                    node.Flags &= 0x7F; // :107
                }
                break;
            case 0x1A:
                if (index == 0)
                    node.Flags |= 0x08; // :111-113
                else
                {
                    node.Timer = unchecked((byte)(0x12C / index)); // :115
                    node.Flags &= 0xF7;
                }
                break;
            case 0x1B:
                if (index == 0) node.Flags |= 0x10; // :119-121
                else node.Flags &= 0xEF; // :123-125
                break;
        }
    }

    /// <summary>
    /// The HUD session with the live score words (D_8009FA94 + 0x64). +0x5C is 1 in a Precinct Assault
    /// match: the match end branches on it (80027D9C.c:78, 80060A0C.c:114). The unit counters
    /// +0x6C..+0x78 (gGameSession[27..30]) and the cumulative helipad-claim totals +0x84/+0x88
    /// (gGameSession[33..34]) come from the RPNS VM's session bank when the mission has purchase pads.
    /// No C function writes +0x84/+0x88 directly (gInitRuntime zeroes 0..0x38 at 80076EB0.c:82-85);
    /// the retail writer is gInterpretEntityScript op 21 (gGameSession[a]++, 80069D68.c:243-245),
    /// invoked by the slot-2 RPNS scripts of the outpost helipads (type-14 cmd 0x7A, 80031004.c:65-78;
    /// P1 pads 151/167/189/211 -> [33], P2/Sky-Captain pads 153/171/193/215 -> [34] across all five
    /// PA maps). The same two words are read by gDrawInGameHud (80047F30.c:41,218-223,257-262, gating
    /// the >= 30 score flash on total1 + total2 &lt; 4), gUpdatePlayerEntity (800588D4.c:22,251),
    /// gUpdateDroneStrategy (800336DC.c:71-72,750,818,822 as f84/f88), and gGetPlayerResultsStat
    /// (80059E9C.c:48-50, stat id 12).
    /// </summary>
    public HudSession ScoreSession(HudSession session)
    {
        if (_objectives is not { } field) return session;
        session = session with { Mode = _sessionMode, Score0 = field.Score.Score[0], Score1 = field.Score.Score[1] };
        if (_purchasePads?.VmState.GameSession is not { Length: > 34 } words) return session;
        return session with
        {
            Count1 = words[RpnsVmState.SessionTanksP1],
            Count2 = words[RpnsVmState.SessionHelisP1],
            Count3 = words[RpnsVmState.SessionTanksP2],
            Count4 = words[RpnsVmState.SessionHelisP2],
            Total1 = words[33],
            Total2 = words[34],
        };
    }

    /// <summary>
    /// The second game block <c>D_8009F9EC</c> (extern at gDrawInGameHud.c:47) as the live one-player
    /// Sky Captain publishes it. The retail block is the strategic drone object itself - gInitStrategicDrone
    /// publishes it (<c>gSinglePlayerEntity = obj</c>, gInitStrategicDrone.c:243) - so its +0x1C/+0x1E are the
    /// body's health and max health (gInitStrategicDrone.c:186-197, gUpdateStrategicDrone.c:134).
    /// +0x134 is the 0xB4 AI record; gInitHudGauge starts the gauge record at AI +0xA0 with
    /// (health, maxHealth) (gInitStrategicDrone.c:244-245, gInitHudGauge.c:39-56), which puts the value
    /// at +0xA4 and the Q16 scale <c>0x600000 / maxHealth</c> at +0xA8. gUpdateStrategicDrone.c:134
    /// refreshes +0xA4 from the body every tick, so the two words the HUD multiplies at
    /// gDrawInGameHud.c:299-301 always describe the live health fraction.
    /// </summary>
    /// <returns>The block, or null when the mission has no live Sky Captain.</returns>
    public HudGameBlock? SecondGameBlock
    {
        get
        {
            if (_skyCaptain?.Drone is not { } drone) return null;
            int health = drone.Body.F1C;                  // game +0x1C
            int maxHealth = drone.Body.F1E;               // game +0x1E
            return new HudGameBlock
            {
                Health = health,
                MaxHealth = maxHealth,
                Extra = new HudExtraBlock
                {
                    A4 = health,                                              // ai +0xA4
                    A8 = maxHealth > 0 ? 0x600000 / maxHealth : 0,            // ai +0xA8
                },
            };
        }
    }

    /// <summary>
    /// The host's HUD globals with <see cref="SecondGameBlock"/> attached: the port's feed for the
    /// one-player second gauge, stage line and trailing slot icon of gDrawInGameHud.c:118-120,
    /// :151-152 and gDrawThreeSlotStatusBar.c. The block is set from the live scene on every call and
    /// is null when the mission has no live Sky Captain (retail keeps D_8009F9EC null then).
    /// </summary>
    public HudGlobals HudGlobals(HudGlobals globals)
    {
        ArgumentNullException.ThrowIfNull(globals);
        return globals with
        {
            SecondGame = SecondGameBlock,
            PlayerCount = _secondPlayer is null ? globals.PlayerCount : Math.Max(2, globals.PlayerCount),
            TargetLockTexpageWord = _hudTargetLockTexpageWord,
            Font = _hudFont,
            Hidden = InGameHudHidden,
        };
    }

    /// <summary>
    /// The portrait playback of the running mission (<c>func_80029748</c> with the animation half of
    /// <c>D_800A0C30</c> and the upload ring <c>D_800A0660</c>), or null before
    /// <see cref="EnableObjectives"/> built the script event ring it reads its flags from.
    /// </summary>
    public PortraitPlayback? Portrait => _portrait;

    /// <summary>gHudMode2 (<c>D_8009FAB8</c>) with its overlay timer (<c>D_8009F760</c>).</summary>
    public HudLayoutMode HudLayout => _hudLayout;

    /// <summary>
    /// gFrameSwitch (<c>D_8009FAC8</c>): nonzero while a portrait frame plays. The frame-close hook
    /// writes it once per frame (<c>gUpdateFrameCloseHud.c:47</c>).
    /// </summary>
    public bool FrameSwitch => _frameSwitch != 0;

    /// <summary>
    /// gStreamPreemptFlag (<c>D_8009F9B0</c>): raised by func_80041DC4 for a kind-<c>0x22</c> entity
    /// that takes over the stream (<c>gSetType34StreamState.c:41</c>) and lowered again by that
    /// entity's own handler (<c>gStepPortraitScreen.c:47</c>, func_8004228C). The port has no type-34
    /// handler, so nothing raises or lowers it here; the panel paint honours it so the gate exists.
    /// </summary>
    public int StreamPreemptFlag { get; set; }

    private bool _displayPortraitSwitch;
    private bool _displayPortraitPanel;
    private Vram? _displayPortraitVram;
    private byte[]? _displayPortraitCells;
    private Vram? _displayPortraitVram0;
    private byte[]? _displayPortraitCells0;
    private Vram? _displayPortraitVram1;
    private byte[]? _displayPortraitCells1;
    private int _subScreenActive;

    private void CapturePortraitVram(ref Vram? target, ref byte[]? cellsBuffer)
    {
        target ??= new Vram();
        cellsBuffer ??= new byte[64 * 48 * 2];
        var cells = Vram.Cells;
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 64; x++)
            {
                ushort cell = cells[(CanmPortraitBank.VramY + y) * Vram.Width + CanmPortraitBank.VramX + x];
                int offset = (y * 64 + x) * 2;
                cellsBuffer[offset] = (byte)cell;
                cellsBuffer[offset + 1] = (byte)(cell >> 8);
            }
        target.LoadRect(CanmPortraitBank.VramX, CanmPortraitBank.VramY, 64, 48, cellsBuffer);
    }

    /// <summary>
    /// Paints the portrait panel of one sub-screen face (<c>gEmitHudPanelSprite</c>,
    /// <see cref="InGameHud.PaintPanelSprite"/>) into <paramref name="rgb"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The drain of the upload ring comes first, then the panel. Retail drains it at the end of the
    /// session frame - <c>gRunSoloSessionFrame.c:206</c> <c>gEndSubScreenFrame</c> calls
    /// <c>func_8001B4A8(0)</c>, whose MDEC arm (<c>gSubmitRenderFrame.c:331-357</c>) runs for
    /// <c>gPlayerCount == 1</c> - and only then reaches the frame-close hook that steps the portrait
    /// and emits the panel (<c>gRunGameFrameLoop.c:179</c> <c>func_80027D70</c> ->
    /// <c>gUpdateFrameCloseHud.c:47</c> and <c>:50</c>, drawn by the ordering-table submit of
    /// <c>:362</c> on the next frame). The port retains the previous close's switch, solo gate and
    /// drained portrait texels together before stepping again. Its frame-end paint still drains the
    /// upload ring into live VRAM, but draws the retained pair rather than the new close's result.
    /// </para>
    /// <para>
    /// One player goes through the frame-close gate of <c>gUpdateFrameCloseHud.c:49-51</c> (mode 2,
    /// enable, one player); the split frame emits both sub-screens unconditionally
    /// (<c>gRunSessionFrame.c:274,307</c>) and only
    /// <see cref="InGameHud.PaintPanelSprite"/>'s own gates decide. Retail's split frame drains the
    /// upload ring in exactly one of its two <c>gEndSubScreenFrame</c> calls
    /// (<c>gRunSessionFrame.c:275</c> before the <c>:308</c> step or <c>:313</c> after it), depending on
    /// <c>gSubScreenActive</c> (<c>gEndSubScreenFrame.c:47-53</c>, <c>gSubmitRenderFrame.c:331-357</c>):
    /// parity 0 drains at sub-screen 0's end, parity 1 at sub-screen 1's end. The port advances that
    /// parity once per solo frame and at both ends of a split frame, drains where the C drains and
    /// keeps the two sub-screens' text at the point their own end precedes the draw, so a split frame
    /// entered with parity 1 shows sub-screen 0 one decoded frame behind sub-screen 1.
    /// </para>
    /// </remarks>
    /// <param name="rgb">Frame buffer, 320x240, 3 bytes per pixel.</param>
    /// <param name="subScreen">
    /// Sub-screen face; the solo layout ignores it and draws at <c>0xF4</c>. In a split frame the
    /// face is drawn through that sub-screen's draw offset and area (<see cref="HudViewport.For"/>),
    /// so sub-screen 1's local <c>x = 0</c> lands at <c>0xA0</c>.
    /// </param>
    /// <returns>True when the solo gate let the panel through.</returns>
    public bool PaintPortraitPanel(byte[] rgb, int subScreen)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        if (_secondPlayer is not null)
        {
            var vram = subScreen == 1 ? (_displayPortraitVram1 ?? Vram) : (_displayPortraitVram0 ?? Vram);
            InGameHud.PaintPanelSprite(rgb, vram, subScreen, playerCount: 2,
                _displayPortraitSwitch, StreamPreemptFlag != 0, HudViewport.For(subScreen));
            return true;
        }
        _portrait?.Submit(Vram);
        if (!_displayPortraitPanel) return false;
        InGameHud.PaintPanelSprite(rgb, _displayPortraitVram ?? Vram, subScreen: 0, playerCount: 1,
            _displayPortraitSwitch, StreamPreemptFlag != 0);
        return true;
    }

    /// <summary>
    /// Opt in to a caller-initialized one-player walker. Initialization and clip records must be
    /// supplied from a verified game state; this viewer does not invent a retail spawn state.
    /// Platforms, dynamic objects, 2P, script/sound side effects and rendered pose are not integrated.
    /// </summary>
    public void AttachWalker(MechBody body) => AttachWalker(body, body.Y);

    private void AttachWalker(MechBody body, int spawnEyeY)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Port != 0) throw new NotSupportedException("Only player port 0 is integrated");
        _animateWalker = false;
        if (_walkerWorld is not null) SfxMixer?.SetEntityLoop(body.Port, 0xFF);
        _walker = body;
        _playerAim = new PlayerAim();
        // Retail clears the form-progress word (+0xBC) before the spawn eye call
        // (gResetActorAndPlaceView.c:241,278-281), so the spawn eye always uses height bias 0;
        // the hover value 0x10000 is written only later by gResetCompoundEntityAnimation.c:127-129
        // at the end of gInitPlayerUnit. spawnEyeY is the pre-lift gGetGroundHeight value of
        // gResetActorAndPlaceView.c:250 on the production spawn path.
        ChaseCamera.PlaceAtSpawn(body.X, spawnEyeY, body.Z, body.Angle, 0);
        _walkerWorld = new FutureCop.Game.Mech.MechWorld(Map)
        {
            // func_80044B34's animation draws (MechAnimation) take the level's primary stream.
            Random = _primaryRandom,
            // Dynamic ground-object probe (func_8006320C) over placed type-10 elevators.
            GroundObjects = ObjectRegistry.ProbeGroundObjects,
            // func_80046C84 non-positional one-shots raised by the walker update, e.g. the refused
            // transform cue 0x2A of func_80055988:182 (MechPlayer.RefusedSound). The cue carries the
            // emitting body, which is the player entity retail forwards as the effect's owner
            // (gUpdatePlayerFormAndMotion.c:182), so the split mix pans it by that player's +0xC1
            // byte (gComputeSpatialSoundAttenuation.c:69-87).
            Sound = (emitter, id) => PlayPlayerOneShot(id, PlayerEntityOf(emitter)),
            // func_80047088's one-shot cues (:73, :78, :90) with the caller-side voice[2] -= 0x64
            // priority trim of gApplyAnimationSoundEvent.c:74-76 and :91-93 on the returned voice.
            AnimationSound = (emitter, id, trim) =>
            {
                var owner = PlayerEntityOf(emitter);
                byte effectId = unchecked((byte)id);
                OnPlayerOneShot?.Invoke(effectId, owner);
                SfxMixer?.PlayAnimationEffectForOwner(effectId,
                    owner is null ? null : unchecked((sbyte)owner.SlotC1), trim);
            },
            // func_800471C4 and the func_80047088 :87 start both pass the emitting entity to
            // func_80046E88, whose (0, 0) origin mix pans the loop by the owner's +0xC1 byte
            // (gComputeSpatialSoundAttenuation.c:69-87). The stream slot is the entity's own
            // object->info->stream byte, i.e. its D_8009FA58 port, so the slot resolves the owner.
            LoopingSound = (stream, track) =>
            {
                var owner = PlayerEntityOf(stream);
                SfxMixer?.SetEntityLoop(stream, (byte)track,
                    ownerMode: owner is null ? null : unchecked((sbyte)owner.SlotC1));
            },
            // func_8005220C: the rival branch of a two-player session (D_8009FA58[1 - slot], both
            // entities at their own coord record) and the damage word entry gApplyPlayerHitDamage.
            // The bodies and units exist only after EnableSecondPlayer, so the hooks resolve late.
            Rival = self => ReferenceEquals(self, _walker) ? _secondPlayer : _walker,
            EntityWords = EntityWordsOf,
            // func_8005220C:128-133: the live entity behind a D_800A8DC0 entry.
            ContactTarget = ContactTargetOf,
            PlayerHit = (target, amount, source) =>
                PlayerEntityOf(target)?.ApplyHit(amount, unchecked((uint)source)),
        };
        MechWorld = (body.X, body.Y, body.Z);
        // func_8005908C: one player unit per session; its checkpoint (+0xC4) is the full position
        // func_80058714:138 copies back after the death countdown, and :169-171 refills the three
        // weapon slots to their scaled maximum before the animation reset.
        _playerUnit = new PlayerUnit(Actor.Id, body.X, body.Y, body.Z, body.Health, new PlayerUnitHooks
        {
            // gRetirePlayerUnit.c:97-100: the kind-7 retirement effect at the death position and the
            // debris columns 3 and 9 of the player spawn bank, recorded through the shared
            // gSpawnTypeAtOwner path; the body stays hidden until the respawn.
            Retired = OnPlayerRetired,
            FirstTeamRetirement = OnFirstTeamRetirement,
            SpawnTypeAtOwner = RecordPlayerSpawnTypeAtOwner,
            // gApplyPlayerHealthDamage:126-130 -> gAddCameraShake (func_80057358): halve when unk5C != 0
            // and feed the damaged entity's own chase camera charge.
            Shake = ApplyPlayerShake,
            // func_8005A190: the gauge fill machine's edges play gPlayGaugeEdgeSound (func_8005A154).
            Gauge = OnPlayerGauge,
            // gRetirePlayerUnit:100 sound 0x41; retail gates it on gGameSession->active == 1
            // (D_8009FA94+0x5C, RpnsVmState.SessionGameMode) and passes the retiring entity o as owner.
            Sound = (unit, id) => { if (IsSessionActive()) PlayPlayerOneShot(id, unit); },
            SessionActive = IsSessionActive,
            SinglePlayerOpponent = () => _skyCaptain?.Target,
            FrameTime = () => PurchaseFrameTime,
            KillCredit = OnPlayerKillCredit,
            Respawned = unit =>
            {
                // gRespawnPlayerEntity:169-171 refills the three weapon slots before the animation reset.
                if (_pickupField is not null && _fireEnabled)
                    for (int slot = 0; slot < 3; slot++) _pickupField.RefillAmmo(Weapons!.Slots, slot, -1);
                // gRespawnPlayerEntity:176 gResetCompoundEntityAnimation: restore spawn form and reset tracks.
                ResetWalkerForRespawn(body, Actor, unit);
            },
            // func_80058378:99-109 mirrors the damage to the other D_8009FA58 entry while
            // gPlayerCount >= 2 and gGameSession->unk5C == 0; both words are the session's own.
            PlayerEntities = _playerEntitySlots,
            Sharing = () => new CoOpSharing(_walkerWorld?.Players ?? 1, _sharedResupplyGaugesBlocked),
        })
        {
            MotionBody = body,
            Word1A = Actor.Spawn?.ContactDamage ?? 0, // gInitEntityBase.c:131
            Checkpoint = (body.X, body.Y, body.Z),
        };
        _playerUnit.InitializeRecordFlags(Actor.Spawn?.Flags ?? 0);
        RegisterPlayerEntity(_playerUnit, Actor.Id);
        _playerEntitySlots[0] = _playerUnit;
        // Firing can be enabled before movement and this method can replace the player body.
        // gBeamPartUpdate (0x8006B23C:358,363) uses the current firing player as source.
        if (_weapons is not null) _weapons.BeamAttacker = _playerUnit;
        _playerGauges[0].CopyFrom(GaugeEdgeState.DefaultTemplateBytes);
        _playerGauges[0].InitHudGauge(_playerUnit.Health, _playerUnit.MaxHealth);
        UpdatePlayerTarget(Actor.Id, body, _playerWeaponInput);
        UpdateCameraGroundAnchors();
        if (_purchasePads is { } pads) pads.TargetCandidatesStale = true;
        ObjectRegistry.CullActiveElevators(body.X, body.Z);
    }

    /// <summary>
    /// Spawns the second player of a two-player session (<c>D_8009FA0C == 2</c>, the frame
    /// <see cref="AdvanceSplitFrame"/> drives): the mission's actor assigned to retail slot 1 by
    /// gInitPlayerUnit (800579D4.c:176-191) becomes <c>D_8009FA58[1]</c>, with its own body on
    /// port 1 (the info +0xC1 side, 800579D4.c:191) and its
    /// own player unit. The world then counts two players. P2's loadout can receive pickups, but its
    /// weapon firing, chase camera and view are not ported. Rival-player contact is the ported
    /// <see cref="FutureCop.Game.Mech.MechContact"/>, which both integrators call at the
    /// func_80052708 site of every substep.
    /// </summary>
    public void EnableSecondPlayer()
    {
        if (_walker is null || _walkerWorld is null)
            throw new InvalidOperationException("Attach a walker first");
        if (_secondPlayerUnit is not null) return;
        var actor = SecondActor
            ?? throw new InvalidDataException($"mission {MissionPath} has no second player actor");
        var body = MechSpawn.CreateWalker(actor, PlayerForm.ModelOf(actor, _file.Models, 0), Map,
            PlayerForm.ModelOf(actor, _file.Models, 2));
        _secondPlayerUnit = new PlayerUnit(actor.Id, body.X, body.Y, body.Z, body.Health, new PlayerUnitHooks
        {
            Retired = OnPlayerRetired,
            FirstTeamRetirement = OnFirstTeamRetirement,
            SpawnTypeAtOwner = RecordPlayerSpawnTypeAtOwner,
            // gApplyPlayerHealthDamage:126-130 -> gAddCameraShake (func_80057358) on P2's own camera.
            Shake = ApplyPlayerShake,
            // func_8005A190: the gauge fill machine's edges play gPlayGaugeEdgeSound (func_8005A154).
            Gauge = OnPlayerGauge,
            // gRetirePlayerUnit:100 sound 0x41, gated on gGameSession->active == 1 like P1's and
            // carrying P2's own entity as the effect owner.
            Sound = (unit, id) => { if (IsSessionActive()) PlayPlayerOneShot(id, unit); },
            SessionActive = IsSessionActive,
            SinglePlayerOpponent = () => _skyCaptain?.Target,
            FrameTime = () => PurchaseFrameTime,
            KillCredit = OnPlayerKillCredit,
            // gRespawnPlayerEntity:176 gResetCompoundEntityAnimation on P2's own body.
            Respawned = unit => ResetWalkerForRespawn(body, actor, unit),
            // func_80058378:99-109: the same D_8009FA58 slots and session words as P1's unit, so a
            // hit on P2 mirrors to P1 by the same index rule.
            PlayerEntities = _playerEntitySlots,
            Sharing = () => new CoOpSharing(_walkerWorld?.Players ?? 1, _sharedResupplyGaugesBlocked),
        })
        {
            SlotC1 = 1,
            MotionBody = body,
            Word1A = actor.Spawn?.ContactDamage ?? 0, // gInitEntityBase.c:131
            Checkpoint = (body.X, body.Y, body.Z),
        };
        _secondPlayerUnit.InitializeRecordFlags(actor.Spawn?.Flags ?? 0);
        RegisterPlayerEntity(_secondPlayerUnit, actor.Id);
        _playerEntitySlots[1] = _secondPlayerUnit;
        _playerGauges[1].CopyFrom(GaugeEdgeState.DefaultTemplateBytes);
        _playerGauges[1].InitHudGauge(_secondPlayerUnit.Health, _secondPlayerUnit.MaxHealth);
        // gResetActorAndPlaceView.c:249-250 runs gGetGroundHeight(&arg1->position, 0, 0, 0) on the
        // spawn record's pre-lift position (y = 0) before gInitPlayerUnit.c:216 adds +0x200.
        int spawnEyeY = UseLiftedSpawnEyeForTests
            ? body.Y
            : LevelGround.Height(Map, body.X, 0, body.Z, out _);
        AttachSecondPlayer(body, actor.Id, spawnEyeY);
        _walkerWorld.Players = 2;
        UpdateCameraGroundAnchors();
        // func_800588D4 runs gWeaponSlotInput for every entity of D_8009FA58, so the second player
        // needs its own weapon state block as soon as the entity exists (see SecondWeapons).
        AttachSecondPlayerWeapons();
    }

    /// <summary>
    /// <c>gApplyPlayerHealthDamage</c> (<c>gApplyPlayerHealthDamage.c:126-130</c>): halves the
    /// post-clamp shake amount when <c>gGameSession-&gt;unk5C != 0</c> and routes
    /// <c>gAddCameraShake(object, max)</c> to the damaged player's own chase camera record
    /// (<c>info-&gt;camera</c>, <c>gUpdateChaseCamera.c:292-294,516-541</c>).
    /// </summary>
    private void ApplyPlayerShake(PlayerUnit unit, int amount)
    {
        if (_sharedResupplyGaugesBlocked) amount /= 2;
        (ReferenceEquals(unit, _secondPlayerUnit) ? SecondChaseCamera : ChaseCamera).AddShake(amount);
    }

    private void RecordPlayerSpawnTypeAtOwner(PlayerUnit unit, int column)
    {
        EnemyWorld? spawns = _armyWorld ?? _enemyFire?.World;
        spawns?.TypeAtOwnerSpawns.Add(new TypeAtOwnerSpawn(column, SpawnColumnKind(1, column),
            0, new[] { unit.WorldX, unit.WorldY, unit.WorldZ }, 0) { Row = 1, OwnedByEntity = true });
    }

    /// <summary>gSpawnTypeAtOwner column 3 of gRetirePlayerUnit.c:98, on the player entity itself.</summary>
    public const int RetireDebrisColumnOwner = 3;

    /// <summary>gSpawnTypeAtOwner column 9 of gRetirePlayerUnit.c:99, on the player's child part.</summary>
    public const int RetireDebrisColumnChild = 9;

    /// <summary>The first-team-retirement horn of func_80025CFC.c:45 (gSignalFirstTeamRetirement).</summary>
    public const int RetirementHorn = 0x18;

    /// <summary>args.kind = 7 of the retirement projectile func_80058C3C queues (gRetirePlayerUnit.c:97).</summary>
    public const int RetirementEffectKind = 7;

    /// <summary>
    /// Horizontal distance budget of the kind-7 retirement entity, in world position units:
    /// <c>gApproximateDistanceXzHalfMin(&amp;self-&gt;unk50, &amp;self-&gt;unkC8) &gt; 0x58000</c> retires it
    /// (gHandleProjectileMsg.c:158-160 -&gt; gRetireEntity func_8004D958).
    /// </summary>
    public const int DeathEffectMaxDistance = 0x58000;

    /// <summary>gSpawnPlayerRetirementProjectile.c:140 launches with the angle band (rand &amp; 0xF) | 0xE0.</summary>
    public const int RetirementEffectFastestAngle = 0xEF;

    /// <summary>
    /// Fastest horizontal step of the retirement entity per retail tick: gSolveLobVector stores
    /// |v| = angle * 300 (gSolveLobVector.c:110) as the +0xA0 motion vector of the spawn, and
    /// gStepBurstProjectileMotion.c:143 advances the position by
    /// <c>gVectorAddScaled(&amp;unk50, &amp;unkA0, arg1 * 218, tmp)</c> - the middle 32 bits of
    /// <c>v * (delta * 218)</c> (func_8001ACA4). Truncated to whole position units per tick.
    /// </summary>
    public const int DeathEffectFastestStepPerTick = (RetirementEffectFastestAngle * 300 * 218) >> 16;

    /// <summary>
    /// Ticks the kind-7 retirement effect stays live, derived from the retail retire rule. The
    /// handler is <c>gHandleProjectileMsg</c> (func_80036E6C, src/game/gameplay-ai/gHandleProjectileMsg.c:52,
    /// asm/us/main.s:45934) and it has <b>no</b> frame counter and no record lifetime word: message 3
    /// advances the position and then retires the entity only when it is more than
    /// <see cref="DeathEffectMaxDistance"/> away from <c>unkC8</c> (gHandleProjectileMsg.c:158-160),
    /// the position snapshot taken at spawn (gInitLinkedProjectile.c:138-139) - the death point.
    /// Because only the horizontal distance counts, the shortest possible life is an axis-aligned
    /// flight at the fastest speed of the launch band, i.e.
    /// <c>0x58000 / DeathEffectFastestStepPerTick</c> = 1515 ticks. Any elevation shrinks the
    /// horizontal component and only lengthens the window, so this is the earliest frame retail can
    /// retire the effect. The port's cross marker does not simulate the trajectory (retail aims the
    /// launch vector at the camera, gSpawnPlayerRetirementProjectile.c:141), so it is aged against
    /// this lower bound instead of an invented frame count. Consequences the tests pin: the effect
    /// outlives both respawn countdowns (1200 and 150 ticks, gRetirePlayerUnit.c:105-112) and
    /// disappears at solo frame 190 (8 ticks per frame).
    /// </summary>
    public const int DeathEffectLifetime =
        (DeathEffectMaxDistance + DeathEffectFastestStepPerTick - 1) / DeathEffectFastestStepPerTick;

    private readonly List<PlayerDeathEffect> _deathEffects = new();

    /// <summary>gTeamFlag (D_8009F65C) of func_80025CFC: one entry per player slot (info+0xC1).</summary>
    private readonly byte[] _teamRetired = new byte[2];

    /// <summary>
    /// The live retirement effects of the player unit (the func_80058C3C kind-7 spawns of
    /// gRetirePlayerUnit.c:97), in spawn order with their age in ticks.
    /// </summary>
    public IReadOnlyList<PlayerDeathEffect> DeathEffects => _deathEffects.ToArray();

    /// <summary>Lines the last <see cref="Render"/> drew for the retirement effects.</summary>
    public int DeathEffectLines { get; private set; }

    /// <summary>
    /// The view half of gRetirePlayerUnit (func_80058D78.c:97-100): the kind-7 retirement effect at
    /// the child's +0x5C aim point (position + <see cref="LevelEnemyFire.AimHeight"/>) and the debris
    /// of columns 3 and 9 of the player spawn bank (row 1), recorded through the shared
    /// <see cref="EnemyWorld.TypeAtOwnerSpawns"/> path so the fire view drains and draws them like the
    /// enemy muzzle effects. The death sound 0x41 is audio (todo 92). The 0x800000 flag of :110-111
    /// hides the corpse in retail's submit pass; the port hides the body in <see cref="Render"/> through
    /// the unit's <see cref="PlayerUnit.Dead"/> state instead.
    /// </summary>
    private void OnPlayerRetired(PlayerUnit unit)
    {
        int x = unit.WorldX, y = unit.WorldY, z = unit.WorldZ;
        _deathEffects.Add(new PlayerDeathEffect(RetirementEffectKind, x, y + LevelEnemyFire.AimHeight, z, 0));
        EnemyWorld? spawns = _armyWorld ?? _enemyFire?.World;
        if (spawns is null) return;
        spawns.TypeAtOwnerSpawns.Add(new TypeAtOwnerSpawn(RetireDebrisColumnOwner,
            SpawnColumnKind(1, RetireDebrisColumnOwner), 0, new[] { x, y, z }, 0) { Row = 1, OwnedByEntity = true });
        spawns.TypeAtOwnerSpawns.Add(new TypeAtOwnerSpawn(RetireDebrisColumnChild,
            SpawnColumnKind(1, RetireDebrisColumnChild), 0, new[] { x, y, z }, 0)
        {
            Row = 1, OwnedByEntity = true,
            Anchor = CompanionInstance(unit) is { } companion ? new SpawnAnchorNode(companion) : null,
        });
    }

    /// <summary>
    /// The instance at <c>+0x28</c> of the player's child part (<c>o-&gt;child</c>, the owner of
    /// gRetirePlayerUnit.c:99) in the pose the frame drew it in: the companion model with its world
    /// basis and position (gUpdateTwoPartRig.c:80-97) and the frame of its own track.
    /// </summary>
    private SpawnModelInstance? CompanionInstance(PlayerUnit unit)
    {
        int slot = ReferenceEquals(unit, _secondPlayerUnit) ? 1 : 0;
        if ((slot == 1 ? _secondPlayer : _walker) is not { } body) return null;
        var parts = slot == 1 ? SecondPlayerParts(body) : _parts;
        if (parts.Count < 2) return null;
        var part = parts[1];
        Gte.Mat matrix;
        if (_respawnCompanion[slot] is { } pose)
            matrix = pose;
        else
        {
            var aim = slot == 1 ? _secondPlayerAim : _playerAim;
            bool worldAligned = slot == 1 ? aim.Pitch != 0 || aim.YawOffset != 0 : _poseHeading.HasValue;
            var local = part.Matrix;
            if (!worldAligned && _animateWalker && body.Angle != 0)
            {
                var (sin, cos) = MechMath.SinCos(body.Angle);
                local = ScriptRender.Compose(local,
                    new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, 0, 0, 0));
            }
            matrix = local with { Tx = body.X + local.Tx, Ty = body.Y + local.Ty, Tz = body.Z + local.Tz };
        }
        return new SpawnModelInstance(part.Model, matrix.W, matrix.Tx, matrix.Ty, matrix.Tz, part.Frame);
    }

    /// <summary>
    /// gGameSession-&gt;active == 1 (D_8009FA94 + 0x5C == 1, <see cref="RpnsVmState.SessionGameMode"/>).
    /// Matches <see cref="WritePlayerStatBlock"/> and <see cref="AdvanceGameplayScreenCountdown"/>:
    /// true in Precinct Assault sessions whose VM session word is 1, false in Crime War (word 0) and
    /// non-session scenes without a VM bank.
    /// </summary>
    private bool IsSessionActive() =>
        _purchasePads is { } pads && pads.VmState.GameSession[RpnsVmState.SessionGameMode] == 1;

    /// <summary>
    /// gRetirePlayerUnit.c:120-122 (solo) and :124-129 (2P): in solo, increments
    /// <c>D_8009F9EC-&gt;unk134 + 0x3C</c> (<see cref="_resultsDefaults"/>[10], read by
    /// gGetPlayerResultsStat.c:66 for the no-player results column). The sibling store
    /// <c>unk134 + 0x18 = 0</c> has no reader in the port and stays unconsumed. In 2P,
    /// <see cref="PlayerUnit"/> already incremented <c>credited.MotionBody.Stats[10]</c> (<c>info + 0x14</c>).
    /// </summary>
    private void OnPlayerKillCredit(PlayerUnit victim, LiveEntity killer, LiveEntity credited)
    {
        if (ReferenceEquals(credited, _skyCaptain?.Target))
            _resultsDefaults[10] = unchecked((ushort)(_resultsDefaults[10] + 1));
    }

    /// <summary>
    /// gSignalFirstTeamRetirement (func_80025CFC.c:40-46), called from the non-session retire path of
    /// gRetirePlayerUnit.c:134-135 (gGameSession->active != 1 and gScreenState != 5). The team is the
    /// signed slot byte at info+0xC1; the first retirement of a team raises gTeamFlag[slot] and plays
    /// positional horn 0x18 if info+0xDE is clear, with argument pair (0, 0) and channel -1.
    /// gRetirePlayerUnit.c:94 clears that byte before this helper is invoked by its retire caller.
    /// </summary>
    private void OnFirstTeamRetirement(PlayerUnit unit)
    {
        if (IsSessionActive()) return;                                                    // :104: the session path has no horn
        if (ObjectRegistry.ScreenState == MapObjectRegistry.ScreenStateLoading) return;   // :134
        int slot = (sbyte)unit.SlotC1;
        if ((uint)slot >= (uint)_teamRetired.Length) return;                              // a negative slot is not modelled
        if (_teamRetired[slot] != 0) return;                                              // func_80025CFC.c:42
        _teamRetired[slot] = 1;                                                           // :43
        // :44: info+0xDE is the retiring player's own state block (arg0+0xAC), i.e. its walker
        // body's Grab byte, which gApplyPlayerSurfaceEffect.c:178 sets on surface attribute 1.
        MechBody? body = ReferenceEquals(unit, _secondPlayerUnit) ? _secondPlayer : _walker;
        if (body is { Grab: not 0 }) return;                                              // :44
        PlayWorldSound(RetirementHorn, 0, 0, -1);                                         // :45
    }

    /// <summary>D_800A7040[row][column]'s kind byte (gSpawnTypeAtOwner.c:88-90 returns 0 when absent).</summary>
    private byte SpawnColumnKind(int row, int column) =>
        EnemySpawnTable.Resolve(_file.Bytes, row, (byte)column)?.Kind ?? 0;

    /// <summary>
    /// The view half of gRespawnPlayerEntity + gResetCompoundEntityAnimation (func_80058714:146-176,
    /// func_80051AF8): restores the spawn heading sign and form (+0xAD/+0x2FD), restarts both
    /// tracks (clip 0/0 for walker, clip 0xD/1 with progress 0x10000 and lift 0x1000 for hover),
    /// clears motion/state words, and rebuilds bounds at the initial progress through func_800518A8.
    /// gRespawnPlayerEntity.c:138 copies the checkpoint (state + 0xC4) into the matrix translation
    /// (+0x50) before the reset of :177, so func_800518A8 stores the wall-test corners at the
    /// checkpoint rather than at the death position.
    /// </summary>
    // The companion's world translation at +0x50 is independent of the reset body pose until
    // gSlewEntityAim runs on the next live player tick (gUpdatePlayerEntity.c:227-236 returns).
    private readonly Gte.Mat?[] _respawnCompanion = new Gte.Mat?[2];

    // gRespawnPlayerEntity.c:144 moves the companion's +0x50 only, so its box centre +0x5C stays where
    // the player died until that same gSlewEntityAim.
    private readonly CollisionCoord?[] _respawnCompanionCentre = new CollisionCoord?[2];

    private void ResetWalkerForRespawn(MechBody walker, PlayerActor actor, PlayerUnit unit)
    {
        int slot = ReferenceEquals(walker, _walker) ? 0 : 1;
        _respawnCompanionCentre[slot] = CompanionPairCoord(unit);
        walker.X = unit.WorldX;
        walker.Y = unit.WorldY;
        walker.Z = unit.WorldZ;
        // gRespawnPlayerEntity.c:140-144 reads the displayed frame and last locomotion matrix
        // before :177 resets either animation track.
        MechContact.RefreshCentre(walker);
        _respawnCompanion[slot] = CompanionMatrix(walker, actor, slot == 0 ? _playerAim : _secondPlayerAim);
        MechSpawn.ResetCompoundState(walker, actor.Spawn?.Heading ?? 0);
    }

    /// <summary>
    /// Retail chase-camera preset state (<c>info-&gt;state</c>, <c>src/game/800569EC.c:228-246</c>)
    /// stepped on every <see cref="AdvanceSoloFrame"/> call from the translated pad word and live MapZones.
    /// </summary>
    public ChaseCameraState ChaseCamera { get; } = new();

    /// <summary>
    /// Test observer at the <c>gPlayNonpositionalSoundEffect(id, owner)</c> (<c>func_80046C84</c>)
    /// boundary so tests can verify the cue byte and owning player entity alongside the mixer's
    /// recorded origin pan in <see cref="SfxMixer"/>.
    /// </summary>
    internal Action<byte, PlayerUnit?>? OnPlayerOneShot { get; set; }

    /// <summary>func_80046C84 (gPlayNonpositionalSoundEffect): a non-positional one-shot through the level mixer.</summary>
    private void PlayPlayerOneShot(int id) => PlayPlayerOneShot(id, owner: null);

    /// <summary>
    /// func_80046C84 (gPlayNonpositionalSoundEffect(id, owner)): carries the cue byte and owning
    /// player entity to the effect boundary. An owner reaches gPlaySpatialSoundBankSlot's entity
    /// argument (gPlayNonpositionalSoundEffect.c:46) and takes the (0, 0) origin mix of func_800458E8
    /// (todo 220); an anonymous effect plays the same centre mix as before.
    /// </summary>
    private void PlayPlayerOneShot(int id, PlayerUnit? owner)
    {
        byte effectId = unchecked((byte)id);
        OnPlayerOneShot?.Invoke(effectId, owner);
        if (owner is null) SfxMixer?.PlayEffect(effectId);
        else SfxMixer?.PlayEffectForOwner(effectId, unchecked((sbyte)owner.SlotC1));
    }

    /// <summary>
    /// The mixer boundary of the weapon and form-change cues the hosts play from
    /// <c>WeaponSoundTriggered</c> (the HandleWeaponSound of the desktop and Tizen hosts):
    /// a loop refresh goes to gRefreshPlayerWeaponSound (80046CF0.c:110, class-0 loop, no owner
    /// channel), a one-shot to func_80046C84 (gPlayNonpositionalSoundEffect.c:39-47). The cue's
    /// owner entity reaches gPlaySpatialSoundBankSlot's entity argument and the (0, 0) origin mix
    /// of func_800458E8 pans it by its +0xC1 byte in a stereo two-listener frame
    /// (gComputeSpatialSoundAttenuation.c:69-87); an ownerless cue keeps the centre mix.
    /// </summary>
    public static void PlayWeaponSound(SoundMixer? mixer, WeaponSoundEvent ev)
    {
        if (mixer is null) return;
        if (ev.Kind == WeaponSoundKind.WeaponLoopRefresh)
        {
            mixer.RefreshWeaponLoop(ev.SoundId);
            return;
        }
        if (ev.Owner is { } owner) mixer.PlayEffectForOwner(ev.SoundId, unchecked((sbyte)owner.SlotC1));
        else mixer.PlayEffect(ev.SoundId);
    }

    /// <summary>
    /// <c>D_8009FA58[slot]</c>: the player entity of a pool slot, 0 for
    /// <see cref="PlayerUnit"/> (gPlayerEntities) and 1 for <see cref="SecondPlayerUnit"/>
    /// (gPlayerEntity2, D_8009FA5C). The non-positional cues that carry an owner hand this entity's
    /// +0xC1 byte to the origin mix (func_800458E8, gComputeSpatialSoundAttenuation.c:69-87).
    /// </summary>
    private PlayerUnit? PlayerEntityOf(int slot) => slot switch
    {
        0 => _playerUnit,
        1 => _secondPlayerUnit,
        _ => null,
    };

    /// <summary>
    /// The player entity a walker body belongs to: the body of func_80055988 is the entity retail
    /// forwards as the refused-transform cue's owner (gUpdatePlayerFormAndMotion.c:182), and a split
    /// session integrates one body per player over one shared <see cref="FutureCop.Game.Mech.MechWorld"/>.
    /// </summary>
    private PlayerUnit? PlayerEntityOf(MechBody body) =>
        ReferenceEquals(body, _secondPlayer) ? _secondPlayerUnit
        : ReferenceEquals(body, _walker) ? _playerUnit
        : null;

    /// <summary>
    /// The three entity header words the rival contact of func_8005220C reads: obj + 0x08 runtime
    /// id (the damage source func_80052098:98 hands on), obj + 0x1A contact damage (:96) and
    /// obj + 0x24 flags, whose bit 4 skips a rival (:138).
    /// </summary>
    private FutureCop.Game.Mech.MechEntityWords EntityWordsOf(MechBody body) =>
        PlayerEntityOf(body) is { } unit
            ? new FutureCop.Game.Mech.MechEntityWords(unit.RuntimeId, unit.Word1A, unchecked((int)unit.Flags))
            : default;

    // The three-state fill machine of func_8005A190 over the player's HUD gauge: gInitHudGauge
    // (func_8005A0C4) starts a full gauge in state 2 with limit = maxHealth / 3.
    internal static int InitialPlayerGaugeState(int health, int maxHealth)
    {
        var gauge = GaugeEdgeState.FromDefaultTemplate();
        gauge.InitHudGauge(health, maxHealth);
        return gauge.State;
    }

    private readonly GaugeEdgeState[] _playerGauges =
    {
        GaugeEdgeState.FromDefaultTemplate(),
        GaugeEdgeState.FromDefaultTemplate(),
    };
    private readonly PlayerUnit?[] _playerEntitySlots = new PlayerUnit?[2];

    /// <summary>Player 1 gauge state at player-info +0x64, maintained by gSetEntityGaugeValue.</summary>
    public int PlayerGaugeState => _playerGauges[0].State;

    /// <summary>Player 2 gauge state at player-info +0x64, maintained by gSetEntityGaugeValue.</summary>
    public int SecondPlayerGaugeState => _playerGauges[1].State;

    /// <summary>Per-slot gauge record (<c>D_8009FA58[slot]-&gt;unkAC + 0x54</c>) for tests.</summary>
    internal GaugeEdgeState GetPlayerGauge(int slot) => _playerGauges[slot];

    /// <summary>
    /// The <see cref="PlayerUnitHooks.Gauge"/> listener, i.e. <c>gSetEntityGaugeValue(info, 0, value)</c>
    /// (func_8005A190, <c>src/game/gpu-2d-hud/gSetEntityGaugeValue.c</c>) followed on a falling edge
    /// by <c>gPlayGaugeEdgeSound(info, gauge)</c> (func_8005A154, <c>src/game/platform/gPlayGaugeEdgeSound.c:46</c>),
    /// which forwards the unsigned byte at gauge <c>+0x13</c> and <c>gPlayerEntities[object-&gt;side]</c>.
    /// </summary>
    private void OnPlayerGauge(PlayerUnit unit, int value)
    {
        sbyte side = unchecked((sbyte)unit.SlotC1);
        if ((uint)side >= (uint)_playerGauges.Length) return;
        GaugeEdgeState.SetValue<PlayerUnit?>(side, _playerGauges[side], value, _playerEntitySlots,
            (sound, owner) => PlayPlayerOneShot(sound, owner));
    }

    /// <summary>The attached walker body, so callers can read its health for the HUD.</summary>
    public MechBody? Walker => _walker;

    /// <summary>
    /// Legacy locomotion driver: culls the frame's entity table, runs the player update with
    /// <paramref name="steps"/> substeps and then the retirement stages in the order this preview
    /// path always used. The retail frame order lives in <see cref="AdvanceSoloFrame"/>; a host that
    /// wants the frame should call that one instead.
    /// </summary>
    public int AdvanceWalker(int steps, uint flags, AnalogPad pad)
    {
        if (_walker is null || _walkerWorld is null) throw new InvalidOperationException("Attach a walker first");
        // One legacy frame: the walker's retirement stage owns the queued-command pass of this frame,
        // and a following AdvanceSkyCaptain continues the same frame (see CommandPassCount).
        _frameIndex++;
        IncrementSceneFrameCounter();
        _walkerFrameOpen = true;
        // D_800A8F90 membership for the map-zone scan of this frame (80031DE8.c:119-144).
        CullActiveSolo();
        int ticks = steps * RetailClock.LocomotionTicks;
        int frames = ticks / RetailClock.TicksPerFrame;
        _weapons?.AdvanceKind15(ticks);
        _weapons?.UpdateDomeAmmo(ticks);
        int result = RunEntityWorldTick(steps, flags, pad);
        if (frames > 0) AdvanceRetirement();
        // Tick placed type-10 elevators on the walker clock when EnableCsacSpawner is off; when
        // EnableCsacSpawner is on, the solo frame broadcasts message 6 over LiveObjects once.
        if (!EnableCsacSpawner && ticks > 0 && ObjectRegistry.Elevators.Count > 0)
        {
            foreach (var lift in ObjectRegistry.Elevators.ToArray())
                lift.OnMessage(LiveObjectRegistry.MessageFrameTick, ticks, 0);
        }
        return result;
    }

    /// <summary>
    /// The entity world tick of the frame (<c>gRunEntityWorldTick</c>, <c>800271A4.c:183</c>): the
    /// player unit update of <c>func_800588D4</c> with <paramref name="steps"/> locomotion substeps,
    /// then the shot, beam, pickup, capture, recoil, pose and chase-camera steps that hang off it.
    /// </summary>
    private int RunEntityWorldTick(int steps, uint flags, AnalogPad pad, int? soloFrameDelta = null,
        uint? secondFlags = null, AnalogPad secondPad = default)
    {
        if (_walker is null || _walkerWorld is null) throw new InvalidOperationException("Attach a walker first");
        _inEntityWorldTick = true;
        try
        {
        _walkerWorld.Pads[0] = pad;
        // gUpdatePlayerEntity.c:209: clear control +0x2FC at the top of every player update,
        // before the death/respawn early return (:228-237), so a laser fired on the death frame
        // cannot emit a stale segment (or draw from func_80019668) on the respawn frame.
        _weapons?.ResetBeamControlPart();
        UpdateHudLabel();
        // func_800588D4:259 runs the player unit update, not the bare walker: func_80055988 applies the
        // position shift, the L1+R1 form change, the control masks, and then dispatches to the walker
        // or the hover integrator by the form. The trigger below reads the pad word it masks in place.
        int ticks = steps * RetailClock.LocomotionTicks;
        int frames = ticks / RetailClock.TicksPerFrame;
        // func_800588D4's arg1 is the payload of the frame's message 6, i.e. gFrameDelta
        // (gRunSoloSessionFrame.c:180 and gRunSessionFrame.c:228 broadcast it, gHandlePlayerEntityMsg.c:95
        // hands it on), so the stat store of :250 counts the frame delta, not locomotion substeps. The legacy
        // AdvanceWalker driver has no frame delta of its own and keeps the frame count of its ticks.
        int legacyDelta = RetailClock.TicksPerFrame * frames;
        int frameDelta = soloFrameDelta ?? legacyDelta;
        _walkerWorld.FrameDelta = frameDelta;                                  // D_8009F9FC
        // AdvanceFrame steps the frame clock ahead of its passes; without it this tick is the frame.
        if (soloFrameDelta is null)
        {
            _mapLightGrid?.StepFrameTime(legacyDelta);
            BeginFocusWalk(); // the legacy driver has no message-6 walk ahead of the player
        }
        PublishPlayerFocus(0);
        // In retail there is one word: state + 0x30 carries the translated buttons, the walker
        // integrate reads it, and :260-266 masks it in place before :288 gWeaponSlotInput reads the
        // masked result. HeldPadWord is that word for the trigger; the flags argument is the same
        // word for callers that only drive locomotion, so the step uses the union and the trigger
        // gets what the masking left of it.
        uint padWord = flags | _padWord;
        var playerUnit = _playerUnit;
        bool wasDead = playerUnit?.Dead == true;
        if (playerUnit is not null && !wasDead)
        {
            // The entity's +0x1C health word is the authority (80058210.c:101-102 subtracts the
            // damage there); the walker's +0x1E stays the fall-damage scale MechWalker:886 reads.
            playerUnit.WorldX = _walker.X;
            playerUnit.WorldY = _walker.Y;
            playerUnit.WorldZ = _walker.Z;
        }
        // func_800588D4:223-225 steps info+0x31A down by this frame's delta before the mask test of
        // gUpdatePlayerFormAndMotion.c:254 reads it, so the frame that reaches 0 is already unmasked.
        // PlayerUnit.Tick below applies that step once per frame; the mask reads the word it leaves.
        _walker.HitControlBlock = playerUnit?.HitFlashAfter(ticks) ?? 0;
        int result = 0;
        if (!wasDead)
        {
            // func_800588D4:249-253 writes the stat block of the player before the pad translate and
            // the form step of :257-259, so this frame's arg1 lands in the form the unit still has.
            WritePlayerStatBlock(_walker, frameDelta);
            result = FutureCop.Game.Mech.MechPlayer.Update(_walker, _walkerWorld, ticks, steps,
                ref padWord, out bool formChanged);
            // Bit 0 of the out word is per call (func_800588D4:260-265 spawns on it that frame only).
            FormChanged = formChanged;
            WalkerSteps += steps;
        }
        else
        {
            FormChanged = false;
        }
        ProcessedPadWord = padWord;
        MechWorld = (_walker.X, _walker.Y, _walker.Z);
        if (playerUnit is not null)
        {
            if (!wasDead && !playerUnit.Dead)
            {
                playerUnit.WorldX = _walker.X;
                playerUnit.WorldY = _walker.Y;
                playerUnit.WorldZ = _walker.Z;
            }
            // func_800588D4:223-236 ticks the hit flash, the damage timer and the respawn countdown.
            playerUnit.Tick(ticks);
            if (wasDead && !playerUnit.Dead)
            {
                // func_80058714:138 copies the whole checkpoint Vec3 back into the model coordinate.
                _walker.X = playerUnit.WorldX;
                _walker.Y = playerUnit.WorldY;
                _walker.Z = playerUnit.WorldZ;
                MechWorld = (_walker.X, _walker.Y, _walker.Z);
            }
        }
        // gRunEntityWorldTick steps every player entity of D_8009FA40 in list order, so the second
        // player's func_800588D4 follows the first one's here (the split frame passes P2's word).
        // Its out word is a per-frame latch like P1's: a frame that does not run the second
        // player's func_800588D4 (the solo frame, or a dead P2) reports no transform.
        SecondFormChanged = false;
        bool secondWasDead = _secondPlayerUnit?.Dead == true;
        if (secondFlags is { } secondWord && _secondPlayer is { } second && _secondPlayerUnit is { } secondUnit)
            StepSecondPlayer(second, secondUnit, ticks, steps, secondWord, secondPad, frameDelta);
        bool canPollPlayer = !wasDead && playerUnit?.Dead != true;
        bool zeroSubstepSoloFrame = soloFrameDelta.HasValue && steps == 0;
        // gRunSoloSessionFrame.c:183 / gRunSessionFrame.c:231 -> gRunEntityWorldTick.c:103 ->
        // gRunSceneListPasses.c:43: run gTickBeamNodeList once per world tick with gFrameDelta,
        // independent of locomotion substeps.
        _weapons?.StepBeamListNodes(frameDelta);
        _secondWeapons?.StepBeamListNodes(frameDelta);
        int fireTicks = 0;
        if (!zeroSubstepSoloFrame)
        {
            // Shots still move and expire during the respawn countdown; the contact gate
            // rejects a dead player. Pausing the shot queue would dump it at the checkpoint.
            if (_enemyFire is not null && playerUnit is not null && _entities is not null)
            {
                // The player's pair coordinate is its model instance (obj+0x28): func_800588D4
                // (@0x80058B7C) refreshes obj+0x5C from the frame record of obj+0x70 (the frame
                // func_800175F8 applied, MechBody.InstanceFrame) through the obj+0x2C basis,
                // gSetModelFrame (gSetModelFrame.c:98-104, asm 0x80017608-0x8001765C) rewrites
                // obj+0x68/+0x6C/+0x6E from the same frame record on every frame change (radius
                // word 6 << 4, height word 4, width word 7, the triple func_80013AF0 binds from
                // frame 0), and gTestPartPairHit (80061CAC.c:126-137) reads that record through
                // the same basis for the part test. The shot queue's other members carry the same
                // pose through LiveEntity.PairCoord (CollisionCoordOf).
                var fireTarget = CollisionCoord.FromModel(_walker.X, _walker.Y, _walker.Z, _parts[0].Model,
                    _walker.InstanceFrame, _walker.Basis);
                var frameBounds = _parts[0].Model.FrameBounds;
                if ((uint)_walker.InstanceFrame < (uint)frameBounds.Count && frameBounds[_walker.InstanceFrame].Length >= 8)
                {
                    var record = frameBounds[_walker.InstanceFrame];
                    fireTarget = fireTarget with { Radius = record[6] << 4, Height = (short)(ushort)record[4], Width = (short)(ushort)record[7] };
                }
                _enemyFire.Sync(_csacSpawner?.SpawnedUnits ?? Array.Empty<SpawnedCsacUnit>(),
                    _walker.X, _walker.Y, _walker.Z, _playerTeam);
                IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers = null;
                if (secondFlags.HasValue && _secondPlayerUnit is { } secondTarget && _secondPlayer is { } fireSecondBody)
                    additionalPlayers = new[] { (secondTarget, PlayerPairCoord(secondTarget.RecordId,
                        fireSecondBody.X, fireSecondBody.Y, fireSecondBody.Z)) };
                _enemyFire.Tick(ticks, playerUnit, fireTarget, _entities, additionalPlayers);
                fireTicks = ticks;
            }
            _weapons?.AdvanceShots(frames);
            for (int f = 0; f < frames; f++) _weapons?.AdvanceBeams(stepEmitters: false, stepListPasses: false);
            // One gBeamPartUpdate / projectile step per weapon state block: the shots and beams of
            // both players live in the one entity list D_800A8F90 retail walks, so the second
            // player's block advances on the same frame clock as the first one's.
            _secondWeapons?.AdvanceShots(frames);
            for (int f = 0; f < frames; f++) _secondWeapons?.AdvanceBeams(stepEmitters: false, stepListPasses: false);
        }
        // gRunSoloSessionFrame.c:183 / gRunSessionFrame.c:231 -> gRunEntityWorldTick.c:103 ->
        // gRunSceneListPasses.c:47 -> gUpdateObjectLights.c:84-119: step object-light colours and
        // refresh grid placement once per world tick with gFrameDelta, independent of locomotion
        // substeps.
        _weapons?.UpdateMapLights(frameDelta, ObjectLightColourSteppingDisabledForTests);
        _secondWeapons?.UpdateMapLights(frameDelta, ObjectLightColourSteppingDisabledForTests);

        AdvanceEnemyMuzzleEffects(frameDelta, fireTicks);

        // The port scans the pickup field here in place of the frame's collision-grid contacts
        // (gRunSoloSessionFrame:192 -> gTestEntityPairCollision:99-100). The retail box test is
        // gApplyRotatingPropProximityEffect (8002FF6C), called by gHandleRotatingPropMsg on message 11.
        if (_pickups is { } pickups)
        {
            pickups.Update(_walker.X, _walker.Y, _walker.Z);
            if (secondFlags.HasValue && _secondPlayer is { } partner && _secondPlayerUnit is { Dead: false })
                pickups.UpdateSecondPlayer(partner.X, partner.Y, partner.Z);
        }
        // The type-32 pads take their message 10 from the same place: the frame's pair sweep offers
        // every live pad each D_8009FA58 entry (gHandleResupplyEntity.c:80-86).
        // The live entity update slews aim before the later contact pass. Drop the respawn-frame
        // override before resupply consumes the next live frame's companion placement.
        if (canPollPlayer) _respawnCompanion[0] = null;
        if (secondFlags.HasValue && !secondWasDead && _secondPlayerUnit?.Dead != true)
            _respawnCompanion[1] = null;
        OfferResupplyContacts();
        _weapons?.AdvanceRecoil(frameDelta);
        _secondWeapons?.AdvanceRecoil(frameDelta);

        // The retirement effects age on the same clock as the fire tail's muzzle effects
        // (LevelEnemyFire.Tick ages them with ticks).
        for (int i = _deathEffects.Count - 1; i >= 0; i--)
        {
            var effect = _deathEffects[i];
            if (effect.Age + ticks > DeathEffectLifetime) _deathEffects.RemoveAt(i);
            else _deathEffects[i] = effect with { Age = effect.Age + ticks };
        }

        // func_800588D4 frame order: gSlewEntityAim (:287) builds the pose before gWeaponSlotInput
        // (:290) uses it as the muzzle. This frame's shot first moves the arm on a later frame.
        var p1AimPoint = (_walker.X, _walker.Y, _walker.Z);
        if (canPollPlayer)
        {
            if (_playerAim.Target is null) AcquirePlayerLock(automatic: true);
            if (_playerAim.Target is { } target) _playerAim.CheckIdentity(LockIdentity(target));

            var main = _parts[0];
            int mainFrame = _animateWalker ? _walker.Track.Frame : main.Frame;
            var basis = ScriptRender.Rotation(_walker.Angle, 0, _walker.Lift);
            var anchor = PlayerAssembly.Point(main.Model, mainFrame, 0, basis);
            p1AimPoint = (_walker.X + anchor.X, _walker.Y + anchor.Y, _walker.Z + anchor.Z);
            _playerAim.Slew(_walker.Angle, p1AimPoint,
                HudLockedTarget);
        }
        if (!zeroSubstepSoloFrame || canPollPlayer) UpdateWalkerPose();
        // gRunEntityWorldTick.c:103-112 steps the active list before admitting the pending spawns.
        _weapons?.AdvanceRibbonEmitters(frameDelta, Map);
        _secondWeapons?.AdvanceRibbonEmitters(frameDelta, Map);
        AdvancePeriodicEmitters(frameDelta);
        AdvanceGlowActors(frameDelta);
        AdvanceMeshFractures(frameDelta);
        if (canPollPlayer)
        {
            _playerAim.Validate(_walker);
            _weapons?.Advance(_walker, _parts, padWord, frameDelta);
            AdvancePlayerCapture(_walker, padWord, pollSpecial: _weapons is null);
        }
        // gUpdatePlayerEntity (func_800588D4:276-290) runs the same five steps for every entry of
        // D_8009FA58, in list order: the automatic lock acquisition of :276-278 while the control
        // block's +0x6C is clear, the aim slew of :287, the target-lock validation of :288 and then
        // gWeaponSlotInput (:290) with that entity's own control block (80055E10.c:55-80 reads its
        // own +0x30 word, a locked control +0x310 returns before any phase advances - mirrored by the
        // Frozen gate inside LevelWeapons.Advance). The second player's word is the one its own
        // func_80055988 masked this frame, so its slots fire from its own pad, not P1's. The next
        // frame's pad scan (800271A4.c:181) then reads P2's own edge from P2's target word
        // (80031C74.c:102, 8002F8B8.c:110-125).
        var secondAimPoint = _secondPlayer is { } sp ? (X: sp.X, Y: sp.Y, Z: sp.Z) : default;
        if (secondFlags.HasValue && !secondWasDead && _secondPlayer is { } secondBody && _secondPlayerUnit?.Dead != true)
        {
            var secondParts = SecondPlayerParts(secondBody);
            secondAimPoint = (X: secondBody.X, Y: secondBody.Y, Z: secondBody.Z);
            if (secondParts.Count > 0)
            {
                var main = secondParts[0];
                var basis = ScriptRender.Rotation(secondBody.Angle, 0, secondBody.Lift);
                var anchor = PlayerAssembly.Point(main.Model, main.Frame, 0, basis);
                secondAimPoint = (secondBody.X + anchor.X, secondBody.Y + anchor.Y, secondBody.Z + anchor.Z);
            }
            if (_secondPlayerAim.Target is null) AcquireSecondPlayerLock(automatic: true);
            if (_secondPlayerAim.Target is { } secondTarget)
                _secondPlayerAim.CheckIdentity(LockIdentity(secondTarget));
            _secondPlayerAim.Slew(secondBody.Angle, secondAimPoint,
                _secondPlayerAim.Target is { } aimTarget ? EntityAimPoint(aimTarget) is { } aimPoint
                    ? (aimPoint.X, aimPoint.Y, aimPoint.Z) : null : null);
            _secondPlayerAim.Validate(secondBody);
            SecondWeapons?.Advance(secondBody, secondParts, SecondProcessedPadWord, frameDelta);
        }
        // A frame that does not step the second player's func_800588D4 - the solo and the legacy
        // drivers, whose entity world tick carries one entry - still decodes P2's own control word for
        // the pad gate, which is the only reader of its special phase (+0x40) there
        // (gTestMapZoneTrigger.c:102, gTestEntityFieldMatch.c:110-125).
        else if (_secondPlayer is { } secondInput && secondInput.Frozen == 0)
            _secondPlayerWeaponInput.PollSpecial(SecondHeldPadWord);
        // The region-pass pair sweep (:191) offers the spawned units after the player update.
        AdvanceUnitCapture();

        // gUpdatePlayerEntity (800588D4.c:292) calls gUpdateChaseCamera (800569EC.c:228-564)
        // after gWeaponSlotInput (:290): decode the Select edge (0x40000), cycle info->state 0..6,
        // gate states 5 and 6 on gTestCameraZoneOverlap (80031B40.c:74-89), and update camera
        // rotation (+0x70/+0x74/+0x78) and eye (+0x7C/+0x80/+0x84).
        if (canPollPlayer)
        {
            ChaseCamera.Step(padWord, ActiveMapZones, _walker.X, _walker.Z, PlayerCollisionRadius,
                frozen: _walker.Frozen != 0);
            ChaseCamera.StepTransform(_walker.X, _walker.Y, _walker.Z, p1AimPoint, _walker.Angle,
                frameDelta, Map, _walker.Progress, _walker.Lock, _sessionMode, ResupplyPresetLock(0), _playerFocus[0].Chase);
            // gUpdateChaseCamera decays the shake charge by the same elapsed the player update got
            // (800569EC.c:535-540); gApplyPlayerHealthDamage raised it earlier in this frame (:130).
            // That elapsed is the frame delta (gRunSoloSessionFrame.c:180/gRunSessionFrame.c:228
            // broadcast it, gHandlePlayerEntityMsg.c:94-95 hands it on, gUpdatePlayerEntity.c:292
            // forwards it), not the locomotion substeps the walker counts. When selected > 0
            // (gUpdateChaseCamera.c:296-299), goto done skips both jitter and decay.
            if (!ChaseCamera.UsedPresetCut)
                ChaseCamera.DecayShake(frameDelta);
        }
        if (secondFlags is { } secondPadWord && _secondPlayer is { } secondPlayer && (_walkerWorld?.Players ?? 1) >= 2
            && _secondPlayerUnit?.Dead != true)
        {
            uint p2Pad = secondPadWord | _secondPadWord;
            SecondChaseCamera.Step(p2Pad, ActiveMapZones, secondPlayer.X, secondPlayer.Z, PlayerCollisionRadius,
                frozen: secondPlayer.Frozen != 0);
            SecondChaseCamera.StepTransform(secondPlayer.X, secondPlayer.Y, secondPlayer.Z,
                secondAimPoint, secondPlayer.Angle, frameDelta, Map,
                secondPlayer.Progress, secondPlayer.Lock, _sessionMode, ResupplyPresetLock(1), _playerFocus[1].Chase);
            if (!SecondChaseCamera.UsedPresetCut)
                SecondChaseCamera.DecayShake(frameDelta);
        }
        // gUpdateViewAnchorsOnScratchpad (func_80026E5C -> func_80066C9C): update per-view ground
        // anchors after each view's camera transform is final and before deferred spawns read them.
        UpdateCameraGroundAnchors();
        // gRunEntityWorldTick.c:106-113: gStreamDeferredSpawns (8003FF7C) and D_8009F314 drain.
        StepDeferredSpawns();
        // gRunEntityWorldTick.c:109-112: the D_8009F314 drain admits this tick's pending light
        // nodes into the active bucket only now - after gUpdateObjectLights ran (:103 via
        // gRunSceneListPasses.c:47) - so a light is first integrated on the frame after its spawn.
        _weapons?.AdmitPendingLightNodes();
        _secondWeapons?.AdmitPendingLightNodes();
        return result;
        }
        finally
        {
            FlushPendingPeriodicEmitters();
            FlushPendingGlowActors();
            _inEntityWorldTick = false;
        }
    }

    /// <summary>
    /// Retail <c>info-&gt;lock</c> (<c>u16</c> at <c>obj-&gt;unkAC + 0xA0</c>, cleared in
    /// <c>gResetActorAndPlaceView.c:239</c>, raised to <c>1</c> in <c>gUpdateResupplyEntity.c:175</c>
    /// on the first state-5 tick of a type-32 resupply pad for a class-1 owner and cleared back to
    /// <c>0</c> in <c>:187</c> when the countdown reaches <c>&lt;= 0</c>). Because message 6
    /// (<see cref="BroadcastMessage6"/>) runs before <see cref="RunEntityWorldTick"/> and message 10
    /// (<see cref="OfferResupplyContacts"/>) latches <c>State = 5</c> with
    /// <c>Countdown = LatchedCountdown</c> (<c>0x190</c>), a pad holds <c>+0xA0 == 1</c> for player
    /// <paramref name="playerSlot"/> exactly while <c>State == 5</c> and
    /// <c>0 &lt; Countdown &lt; LatchedCountdown</c> for that player's <see cref="PlayerResupplyState"/>.
    /// </summary>
    private ushort ResupplyPresetLock(int playerSlot)
    {
        if (_entities is not { } world || _pickups is not { } pickups || (uint)playerSlot >= (uint)pickups.Players.Count)
            return 0;
        var player = pickups.Players[playerSlot];
        if (player is null) return 0;
        foreach (var entity in world.Units)
        {
            if (entity is ResupplyActorEntity pad && pad.RuntimeId != 0
                && pad.State == 5
                && pad.Countdown > 0 && pad.Countdown < ResupplyActorEntity.LatchedCountdown
                && pad.Target is { EntityType: 1 } target
                && ReferenceEquals(target, player))
            {
                return 1;
            }
        }
        return 0;
    }

    /// <summary>
    /// func_800588D4 (gUpdatePlayerEntity) for the second player entity: the position words, the
    /// hit-flash step, the masked control word into the walker or hover integrator
    /// (<see cref="FutureCop.Game.Mech.MechPlayer.Update"/> on the shared world, the body on port 1),
    /// then the unit's damage timer and respawn countdown with the checkpoint copy of
    /// func_80058714:138. Player 2's pickup scan follows both body updates; its weapon slots, aim and
    /// chase camera run from its own state in the frame tail of <see cref="RunEntityWorldTick"/>. The
    /// form-change out word of its func_80055988 call is latched in <see cref="SecondFormChanged"/>,
    /// so the 0x15 cue of :264 carries P2's own entity as owner, and the masked control word is kept
    /// in <see cref="SecondProcessedPadWord"/> for the gWeaponSlotInput call of :290.
    /// </summary>
    /// <param name="ticks">Locomotion ticks of the port's driver, for the timers and the body update below.</param>
    /// <param name="frameDelta">This frame's gFrameDelta, the arg1 of the stat store of :250.</param>
    private void StepSecondPlayer(MechBody body, PlayerUnit unit, int ticks, int steps, uint flags,
        AnalogPad pad, int frameDelta)
    {
        _walkerWorld!.Pads[1] = pad;
        PublishPlayerFocus(1);
        // gUpdatePlayerEntity.c:209: clear P2's control +0x2FC every frame, independent of the
        // dead/respawn poll gate.
        _secondWeapons?.ResetBeamControlPart();
        bool wasDead = unit.Dead;
        if (!wasDead)
        {
            unit.WorldX = body.X;
            unit.WorldY = body.Y;
            unit.WorldZ = body.Z;
        }
        body.HitControlBlock = unit.HitFlashAfter(ticks);
        if (!wasDead)
        {
            // func_800588D4:249-253 on P2's own state block (the second player's control +0xC1 is
            // 1, so its stamp tests the session word at +0x84 + 4). The store counts arg1, the frame
            // delta of this frame's message 6, not the locomotion ticks of the call above.
            WritePlayerStatBlock(body, frameDelta);
            uint padWord = flags | _secondPadWord;
            // :260-265 reads bit 0 of the out word: gUpdatePlayerEntity spawns the type-4 effect and
            // plays 0x15 with this entity (P2's own object, D_8009FA58[1]) as the cue's owner, so
            // P2's transform carries its own +0xC1 byte to the origin mix.
            _ = FutureCop.Game.Mech.MechPlayer.Update(body, _walkerWorld, ticks, steps, ref padWord,
                out bool formChanged);
            SecondFormChanged = formChanged;
            // func_800588D4:258 stores the masked word back at the control block's +0x30, and the
            // gWeaponSlotInput call of :290 reads that same word for the slots of this entity.
            SecondProcessedPadWord = padWord;
        }
        unit.Tick(ticks);
        if (wasDead && !unit.Dead)
        {
            body.X = unit.WorldX;
            body.Y = unit.WorldY;
            body.Z = unit.WorldZ;
        }
    }

    /// <summary>
    /// The stat-block writes of func_800588D4 (:249-253), inside its <c>gGameSession-&gt;unk5C == 1</c>
    /// gate: the frame tick joins the form word <c>(data-&gt;unkAD &lt;&lt; 2) + 0x28</c> (+0x28 walker,
    /// +0x2C hover) and, while +0x24 is still zero and the player's own claim word
    /// <c>+0x84 + 4 * c1</c> is above zero, the frame time D_8009FAA4 is stamped into +0x24. The
    /// destinations are the entity's state block (<see cref="MechBody.Stats"/>), the
    /// <c>struct Player</c> gGetPlayerResultsStat reads; +0x20 (results id 15) has no writer.
    /// </summary>
    private void WritePlayerStatBlock(MechBody data, int ticks)
    {
        if (_purchasePads?.VmState.GameSession is not { } session) return;
        if (session.Length <= RpnsVmState.SessionHelipadClaimsP1 + 1) return;
        if (session[RpnsVmState.SessionGameMode] != 1) return;
        var block = data.Stats;
        // :250 is a blind store to +0x28 + form*4; unkAD only holds 0 or 1 (gUpdatePlayerFormAndMotion
        // :196 stores 1 when a change to hover starts and :217 stores 0 when it unwinds), so the two
        // words below are its only destinations.
        if (data.Form == 0) block.A = unchecked(block.A + ticks);
        else if (data.Form == 1) block.B = unchecked(block.B + ticks);
        // :251-252 stamps once, on the first update that sees the player's claim word above zero.
        if (block.Word32(0x12) == 0 && session[RpnsVmState.SessionHelipadClaimsP1 + data.Port] > 0)
            block.SetWord32(0x12, PurchaseFrameTime);
    }

    /// <summary>
    /// The retirement stages of the legacy <see cref="AdvanceWalker"/> driver, in the order that path
    /// always used: the cull (:178, func_8004DF28), the deferred updates that send message 4 to every
    /// entity whose health went below 0 (:182, func_8004CE04), the pair collision of the region pass
    /// that delivers message 11 (:191, func_80026D5C -&gt; 80062FB4 -&gt; 80062614 -&gt; 800623FC -&gt;
    /// 800620D8), the queued command pass and the retirement sweep that sends message 5 (:212,
    /// func_8004D598). The solo frame runs the same phases in the retail order through
    /// <see cref="AdvanceSoloFrame"/>.
    /// </summary>
    private void AdvanceRetirement()
    {
        if (_entities is not { } world || _walker is null) return;
        CullActiveSolo();
        RunDeferredUpdates();
        RunPairSweep();
        DeliverShotContacts(world);
        DispatchClosestMessages();
        // A capture script of this step can queue a 0x3D pair through OnPostCaptureScript; the entry
        // pass applies it before the sweep, as func_8004CECC does. The pending-message timers are
        // stepped by the session frame in AdvancePurchasePads, so no elapsed time is passed here.
        DispatchQueuedCommands(0);
        SweepRetiredEntities();
    }

    /// <summary>
    /// The projectile pairs of the region-pass collision. 80062C3C.c / 80062874.c fill the grid from
    /// D_800A8F90, skipping entries whose id is not positive and entries with flag 4; 800623FC.c lets
    /// an 0x800000 entity veto the pair through its message 10 and 800620D8.c:99-100 sends message 11
    /// to both sides. A shot that touches an entity becomes a <see cref="ProjectileContact"/> spawned
    /// into the list and leaves <see cref="LevelWeapons.Shots"/>: retail retires it on the next frame
    /// through its own message 11 (80036624.c:155-156).
    /// </summary>
    /// <remarks>
    /// Port assumptions: the projectile's pair flags are not ported, so the combined word is taken to
    /// carry 0x200 (800620D8.c:75; without it no projectile ever hits); the projectile's own message 10
    /// (80036624.c:127-142) only vetoes its owner, its carrier and same-kind projectiles, none of which
    /// is an outpost or child part. Per-cell bucketing of 80062614.c is not modelled: the slab test
    /// does not establish the order of otherwise eligible pairs in distinct adjacent cells.
    /// </remarks>
    private void DeliverShotContacts(EntityWorld world)
    {
        // Both players' projectiles are entries of the one list D_800A8F90 retail walks, player 1's
        // blocks first because they were spawned earlier in the frame (gRunEntityWorldTick steps
        // D_8009FA58 in list order). Negative health is processed by the next deferred pass.
        DeliverShotContacts(world, _weapons, _walkerWorld?.Players >= 2 ? _secondPlayerUnit : null);
        DeliverShotContacts(world, _secondWeapons, _walkerWorld?.Players >= 2 ? _playerUnit : null);
    }

    private readonly List<Kind59GlowActor> _glowActors = new();
    private readonly List<Kind59GlowActor> _pendingGlowActors = new();
    private readonly Dictionary<ProjectileContact, (LevelWeapons Weapons, int[] Basis, short AnchorScale, Model? Model)> _projectileImpactMeta = new();

    /// <summary>Live kind-<c>0x59</c> glow actors registered in bucket 1 (<c>D_800A1070[1]</c>, <c>gPrependSpawnNodeByKind.c:43</c>).</summary>
    public IReadOnlyList<Kind59GlowActor> GlowActors => _glowActors;

    /// <summary>Semi-transparent Gouraud disc / ray-burst triangles queued by <c>gDrawGlowNodeList</c> during the last <see cref="Render"/>.</summary>
    public int GlowNodeTriangles { get; private set; }

    private void RegisterGlowActor(Kind59GlowActor actor)
    {
        if (_pendingGlowActors.Contains(actor) || _glowActors.Contains(actor)) return;
        actor.ViewGroundAnchorProvider = ViewGroundAnchors;
        // gUpdateSpawnNodeLifecycle.c:63-75 creates every kind through the one constructor switch; the
        // factory's listeners admit what it built: 0x59 here, 0x5C RegisterChildDome, 0x5A
        // RegisterMeshFracture, 0x5E RegisterPeriodicEmitter. Bank 1 holds no other timed child of a
        // kind-0x59 record. The shipped 0x59 -> 0x57 cells (columns 0x65/0x6C, 0x3D/0x44) and the other
        // 0x59 -> 0x5A cells are all in bank 0, whose only requests in the port are the attack
        // definitions' (gFireEntityWeapon.c:431-448): no shipped definition reaches their parents. The
        // entity-slot columns of gSpawnEntitySlotTypes.c:80-101 are resolved for occupancy only, so a
        // parent from there does not exist here. Kind59ChildRespawnTests holds the census.
        _pendingGlowActors.Add(actor);
    }

    private readonly List<DomeMuzzleEffect> _pendingDomeEffects = new();

    /// <summary>
    /// A kind-<c>0x5C</c> child joins bucket 2 at the position the factory gated it at
    /// (<c>gSpawnObjectFromTable.c:322-324,368-381,420-422</c>).
    /// </summary>
    private void RegisterChildDome(SpawnedTableObject item)
    {
        if (item.Record.Payload.Length < 0x54) return;
        _pendingDomeEffects.Add(new DomeMuzzleEffect(item.Record, DomeMeshOf(item.Record),
            item.Position.X, item.Position.Y, item.Position.Z, item.NodeWidth));
    }

    private void FlushPendingGlowActors()
    {
        // gSpawnObjectFromTable.c:419-421 prepends to gPendingSpawnList, then gRunEntityWorldTick.c:109-112
        // drains it via gPrependSpawnNodeByKind into gListHeads[1]; double-LIFO is a head-first batch prepend.
        // A node spawned before or during the tick is therefore first stepped in the next one.
        _domeMuzzleEffects.AddRange(_pendingDomeEffects);
        _pendingDomeEffects.Clear();
        _meshFractures.InsertRange(0, _pendingMeshFractures);
        _pendingMeshFractures.Clear();
        _glowActors.InsertRange(0, _pendingGlowActors);
        _pendingGlowActors.Clear();
    }

    private void AdvanceGlowActors(int dt)
    {
        if (_spawnFactory is null && _glowActors.Count == 0) return;
        var pool = SpawnFactory.ParticlePoolState;
        _weapons?.SyncGlowActors(dt, advanceStandalone: false);
        _secondWeapons?.SyncGlowActors(dt, advanceStandalone: false);
        if (_glowActors.Count == 0) return;

        // 1. gRunEntityWorldTick.c:80-99: gUpdateSpawnNodeLifecycle -> unlink + message 10 teardown.
        for (int i = _glowActors.Count - 1; i >= 0; i--)
        {
            var actor = _glowActors[i];
            if (actor.UpdateLifecycle(dt, pool))
            {
                actor.OnMessage(10, pool);
                _glowActors.RemoveAt(i);
            }
        }
        // 2. gRunSceneListPasses.c:48: gIntegrateActor59List (func_80070048) on surviving bucket-1 nodes.
        for (int i = 0; i < _glowActors.Count; i++)
            _glowActors[i].Integrate(dt);

        _weapons?.SyncGlowActors(0, advanceStandalone: false);
        _secondWeapons?.SyncGlowActors(0, advanceStandalone: false);
    }

    /// <summary>
    /// obj+0x5C/+0x68 of a player's shot for the message-12 query. A kind-0xF mover (actions 5 and 9)
    /// rebuilds the +0x2C matrix only while it spins (gStepProjectileMotion.c:215-217); until then it
    /// keeps the launch basis built once at spawn (gInitKind15Projectile.c:146-155, +z for action 5
    /// and normalized launch velocity for action 9). Kind-7 (actions 4/0x14) and kind-2 direct shots
    /// rebuild +0x2C from their live flight direction every frame.
    /// </summary>
    private static CollisionCoord ProjectileQueryCoord(LevelWeapons weapons, Shot shot, CollisionCoord flight)
    {
        var basis = weapons.RetainedOrSpinBasis(shot);
        return basis is null ? flight : CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model, basis: basis);
    }

    private void DeliverShotContacts(EntityWorld world, LevelWeapons? weapons, PlayerUnit? rival)
    {
        if (weapons is not { Shots.Count: > 0 }) return;
        // Players and their companions join the cell grid (gBuildSingleViewObjectGrid.c:150-160,
        // gBuildDualViewObjectListsAndGrid.c:257-290) via LIFO head-prepend from D_800A8F90. Since
        // gSpawnQueuedEntity.c:54-59 appends each companion before its player, the LIFO bucket visits
        // players in reverse slot order and each player BEFORE its companion. The shooter's own player
        // and companion are offered too and vetoed by the projectile's 14-bit owner-id check
        // (gHandleDirectShotProjectile.c:142) inside DeliverShotContact.
        var extraTargets = weapons.ExtraHitTargets.ToList();
        for (int slot = _playerEntitySlots.Length - 1; slot >= 0; slot--)
        {
            var player = _playerEntitySlots[slot];
            if (player is null) continue;
            extraTargets.Add(player);
            if (player.ChildDC is PlayerCompanionEntity companion)
                extraTargets.Add(companion);
        }
        foreach (var shot in weapons.Shots.ToArray())
        {
            var basis = weapons.RetainedOrSpinBasis(shot) ?? ShotMotion.FlightBasis(shot.Direction);
            // Kind-0xF's handler transforms the model with its retained/spinning +0x2C matrix
            // (gHandleProjectileMessage.c:70-73); the region pair reads that same coordinate
            // and matrix (gTestEntityPairCollision.c:91-95), not the changed direction word.
            var shotCoord = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model, basis: basis);
            bool second = ReferenceEquals(weapons, _secondWeapons);
            int shooterId = second ? _secondPlayerId : Actor.Id;
            var shooter = second ? _secondPlayerUnit : _playerUnit;
            // gSpawnStaticProjectile.c (args.unk18 = 0x3E8), gSpawnJitterProjectile.c (0x4E20); the lob
            // and direct spawners pass 0x28.
            short spawnHealth = shot.Definition.Action switch
            {
                5 => 0x3E8,
                9 => 0x4E20,
                _ => ProjectileContact.SpawnHealth,
            };
            // gWeaponFireDispatch.c:230-258 passes owner->unkDC (the type-0x12 companion)
            // to the direct, lob, static and jitter spawners; each sets 0x4000 in +0x14.
            var projectile = new ProjectileContact(shooterId, unchecked((short)shot.Definition.ObjWord00),
                (byte)shot.Definition.ObjWord0E, shot.X, shot.Z, shot.Y,
                weapons.IsKind15(shot) ? ProjectileBlast.None
                    : ProjectileBlast.FromDefinition(shot.Definition, shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z),
                flightAxis: shot.Direction, fromCompanion: true,
                blastSource: shot.DirectSource, blastSourceId: shot.DirectSourceId)
            {
                Kind = shooter?.Team18 ?? 0,        // gSpawnDirectShot.c:77, gSpawnLobShot.c: ent->unk18
                Group17 = shooter?.Group17 ?? 0,    // gSpawnDirectShot.c:76: ent->unk17
                Speed = weapons.Kind15Velocity(shot) is { } v
                    ? MechMath.VectorLength3D(v.X, v.Y, v.Z) / 300 : shot.SpeedScale,
                Health = spawnHealth,
                MaxHealth = spawnHealth,
                InstanceCoord = ProjectileQueryCoord(weapons, shot, shotCoord),
            };
            DeliverShotContact(world, projectile, shotCoord, extraTargets, BindShotTargetPose, EntityAimPoint, shot.LastOlderId);
            // A contact that was spawned into the list touched an entity: the shot left the weapon.
            if (projectile.RuntimeId == 0) continue;
            short anchorScale = shot.Model is { FrameBounds.Count: > 0 } model && model.FrameBounds[0].Length >= 7
                ? model.FrameBounds[0][6]
                : (short)0x100;
            _projectileImpactMeta[projectile] = (weapons, basis, anchorScale, shot.Model);
            if (weapons.IsKind15(shot)) weapons.RetireKind15(shot);
            else weapons.Shots.Remove(shot);
        }
    }

    /// <summary>
    /// One projectile's region-pass pair loop (800623FC.c / 800620D8.c:99-100): the message-11
    /// delivery against every active entity (newest-first LIFO, matching cell-grid head-prepend in
    /// gBuildSingleViewObjectGrid.c:150-160), gated by the projectile's 14-bit owner-id check
    /// (gHandleDirectShotProjectile.c:142), each target's message-10 veto, and the pair distance.
    /// A shot that reaches an entity is spawned once (unless it already carries a runtime id).
    /// Same-cell message 10/11 order uses the spawn-time list age, as in gProcessCellCollisionPairs.c
    /// and gTestEntityPairCollision.c:99-100; cross-cell ordering remains separate.
    /// </summary>
    public static void DeliverShotContact(EntityWorld world, ProjectileContact projectile, CollisionCoord shotCoord)
        => DeliverShotContact(world, projectile, shotCoord, Array.Empty<LiveEntity>());

    private static void DeliverShotContact(EntityWorld world, ProjectileContact projectile, CollisionCoord shotCoord,
        IReadOnlyList<LiveEntity> extraHitTargets,
        Func<LiveEntity, CollisionCoord, CollisionCoord>? bindTargetPose = null,
        Func<LiveEntity, CollisionCoord?>? playerCoord = null, int? lastOlderId = null)
    {
        // Active entries in reverse (LIFO) order, followed by extra targets (Sky Captain, players
        // and companions in LIFO player-before-companion order). The Sky Captain target carries no
        // runtime id in the port; world entries, players and companions require RuntimeId > 0
        // (gBuildSingleViewObjectGrid.c:99,136).
        var active = world.Active.ToArray();
        var candidates = new List<(LiveEntity Entity, bool RequireRuntimeId)>(active.Length + extraHitTargets.Count);
        for (int i = active.Length - 1; i >= 0; i--)
            candidates.Add((active[i], true));
        for (int i = 0; i < extraHitTargets.Count; i++)
        {
            var extra = extraHitTargets[i];
            candidates.Add((extra, extra is FutureCop.Game.PlayerUnit or PlayerCompanionEntity));
        }

        bool spawned = false;
        foreach (var (entity, requireRuntimeId) in candidates)
        {
            if (entity is ProjectileContact) continue;
            if ((requireRuntimeId && entity.RuntimeId <= 0) || (entity.Flags & 4) != 0) continue;
            var targetCoord = entity is FutureCop.Game.PlayerUnit ? playerCoord?.Invoke(entity) : entity.PairCoord;
            if (targetCoord is not { } coord) continue;
            // gProcessCellCollisionPairs.c:50-52: gate the newer entry first and short-circuit.
            // Players and companions precede all player shots; their ids may carry DeadIdBit.
            bool entityFirst = lastOlderId.HasValue
                && entity is not (FutureCop.Game.PlayerUnit or PlayerCompanionEntity)
                && entity.RuntimeId > lastOlderId.Value;
            bool ShotAccepts() => (projectile.RecordId & 0x3FFF) != (entity.RecordId & 0x3FFF);
            bool EntityAccepts() => (entity.Flags & LiveEntity.PairGateFlag) == 0
                || entity.HandleMessage(10, world, projectile) != 0;
            bool accepted = entityFirst ? EntityAccepts() && ShotAccepts() : ShotAccepts() && EntityAccepts();
            if (!accepted) continue;
            // The current damage handlers consume the other entity, not the mask's halfwords. The
            // type-11 base of a Csac type-8 unit is a live member of this list (CsacLinkedBaseEntity,
            // gInitObjectFromDef.c:280-301), so a shot reaches it through its own coordinate and its
            // message 11 forwards to the unit (8002DEA8.c:84-90): the pair needs no pose stand-in.
            bool hitsBody = EntityPairCollision.ReachesPartTest(coord, shotCoord)
                && EntityPairCollision.PartHitMask(bindTargetPose?.Invoke(entity, coord) ?? coord, shotCoord) != 0;
            if (!hitsBody) continue;
            if (!spawned && projectile.RuntimeId == 0)
            {
                world.Spawn(projectile);
                spawned = true;
            }
            // gTestEntityPairCollision.c:99-100 sends message 11 to the newer member first.
            if (entityFirst) entity.HandleMessage(11, world, projectile);
            projectile.HandleMessage(11, world, entity);
            if (!entityFirst) entity.HandleMessage(11, world, projectile);
        }
    }

    /// <summary>
    /// Set when func_80055988 completed a transform this step: :258-268 spawns the type-4 effect
    /// and plays sound 0x15, which the viewer treats as a latch for its own effects.
    /// </summary>
    public bool FormChanged { get; private set; }

    /// <summary>
    /// The same latch for the second player entity (D_8009FA58[1], <see cref="SecondPlayerUnit"/>):
    /// set when its own <see cref="FutureCop.Game.Mech.MechPlayer.Update"/> completed a transform this
    /// step, i.e. bit 0 of the out word of its func_80055988 call. gUpdatePlayerEntity.c:260-268 turns
    /// that bit into sound 0x15 with the transforming object as the cue's owner, so P2's cue carries
    /// P2's +0xC1 byte (1) into the split origin mix.
    /// </summary>
    public bool SecondFormChanged { get; private set; }

    /// <summary>
    /// Pad buttons held this frame, for the HUD and for callers that only need the raw set.
    /// </summary>
    public PadButtons HeldButtons { get; set; }

    /// <summary>Translated pad word after the player control masks.</summary>
    public uint ProcessedPadWord { get; private set; }

    /// <summary>
    /// The second player's translated word after the masks of its own func_80055988 call, i.e. the
    /// word func_800588D4:258 stores at P2's control block <c>+0x30</c> and gWeaponSlotInput (:290)
    /// then reads for P2's slots.
    /// </summary>
    public uint SecondProcessedPadWord { get; private set; }

    private uint _padWord;

    /// <summary>
    /// The translated pad word gWeaponSlotInput reads (func_800576A8, stored at state + 0x30). The
    /// caller sets this before <see cref="AdvanceSoloFrame"/>: it is the same word
    /// <see cref="MechInput.TranslatePadButtons"/> produced for the walker, not the raw button set.
    /// </summary>
    public uint HeldPadWord
    {
        get => _padWord;
        set => _padWord = value;
    }

    private uint _secondPadWord;

    /// <summary>
    /// The second player's translated pad word, the P2 counterpart of <see cref="HeldPadWord"/>:
    /// func_800576A8 (gTranslatePadButtons) reads D_8009F7C0[port] per player index and stores the
    /// result at that player's control block +0x30 (gUpdatePlayerEntity / func_800588D4:258), and
    /// gWeaponSlotInput (80055E10.c:65) decodes it into the control block's special phase (+0x40).
    /// The caller sets this before <see cref="AdvanceSoloFrame"/> when a second player is attached;
    /// it is the translated word, not the raw button set. The pad gate reads P2's own decoded phase,
    /// never P1's (gTestMapZoneTrigger.c:102, gTestEntityFieldMatch.c:110-125).
    /// </summary>
    public uint SecondHeldPadWord
    {
        get => _secondPadWord;
        set => _secondPadWord = value;
    }

    private void UpdateWalkerPose()
    {
        if (_walker is { } walker && (_animateWalker || _playerAim.Pitch != 0 ||
            _playerAim.YawOffset != 0 || _poseHeading.HasValue))
        {
            // The drawn frames are the ones the instances carry, never a function of state + 0xBC:
            // the body frame is +0xD4 set by func_800549F0:878/:916 on foot and by
            // func_80055988:241/:248 during the transform (scrub of clip 0xC, clip 0xD at the end),
            // the companion frame is +0xAC of its track (func_80055988:240/:247). func_800597C0:254-269
            // reads state + 0xBC only for the two polygon-group masks. The lift of :235-237 is already
            // in the position (obj + 0x54), so the assembly itself is not raised.
            int mainFrame = _animateWalker ? walker.Track.Frame : _parts[0].Frame;
            int companionFrame = !_animateWalker ? _parts[1].Frame
                : walker.CompanionTrack.Clips is null ? -1 : walker.CompanionTrack.Frame;
            int? heading = _playerAim.Pitch != 0 || _playerAim.YawOffset != 0 ? walker.Angle : null;
            int roll = heading.HasValue ? walker.Lift : 0;
            if (_parts[0].Frame != mainFrame || _poseCompanionFrame != companionFrame ||
                _poseProgress != walker.Progress || _poseHeading != heading || _poseRoll != roll ||
                _posePitch != _playerAim.Pitch || _poseYawOffset != _playerAim.YawOffset)
            {
                _poseHeading = heading;
                _poseRoll = roll;
                _posePitch = _playerAim.Pitch;
                _poseYawOffset = _playerAim.YawOffset;
                _poseProgress = walker.Progress;
                _poseCompanionFrame = companionFrame;
                var (mainMask, companionMask) = PlayerForm.Masks(walker.Progress);
                _parts = PlayerAssembly.Build(Actor, _file.Models, mainFrame, companionFrame, mainMask, companionMask,
                    heading: heading, pitch: _posePitch, yawOffset: _poseYawOffset, roll: roll);
                _poseMatrices = _parts.Select(p => p.Matrix).ToArray();
            }
        }
        if (_weapons is not null) _weapons.WorldAlignedPose = _poseHeading.HasValue;
        ApplyRecoil();
    }

    private int? _poseHeading;
    private int _poseRoll, _posePitch, _poseYawOffset;

    // -1 = no pose built from the walker yet, so the first UpdateWalkerPose always assembles.
    private int _poseProgress = -1;
    private int _poseCompanionFrame = int.MinValue;

    private Gte.Mat RespawnCompanionView(Gte.Mat part, (int X, int Y, int Z) origin, Gte.Mat view)
    {
        var local = part with { Tx = part.Tx - origin.X, Ty = part.Ty - origin.Y, Tz = part.Tz - origin.Z };
        return ScriptRender.Compose(local, view);
    }

    /// <summary>The matrices <see cref="PlayerAssembly"/> composed, before any recoil of this frame.</summary>
    private Gte.Mat[] _poseMatrices = Array.Empty<Gte.Mat>();

    /// <summary>
    /// func_80057E40:202-215: the two arm instances (<c>parts[2]</c> = state + 0x178,
    /// <c>parts[3]</c> = state + 0x1C4) are displaced along their own Z axis by the recoil timers of
    /// state + 0x174 / + 0x176. The displacement is applied to the cached joint matrices, never to the
    /// already displaced ones, because the C recomposes the instance from the joint chain
    /// (func_80057E40:201) before every application.
    /// </summary>
    private void ApplyRecoil()
    {
        if (_weapons is not { } weapons) return;
        var parts = _parts.ToArray();
        for (int side = 0; side < WeaponRecoil.Count; side++)
        {
            int index = 2 + side;
            if (index >= parts.Length || index >= _poseMatrices.Length) break;
            parts[index] = parts[index] with { Matrix = weapons.Recoil.Apply(_poseMatrices[index], side) };
        }
        _parts = parts;
    }

    /// <summary>
    /// Displacement the render actually applies to the two arms this frame, in world position units:
    /// the drawn arm matrix minus the unrecoiled one that the joint chain composed. This is the barrel
    /// travel of func_80057E40 - the only visible body reaction retail has to a shot.
    /// </summary>
    public ((int X, int Y, int Z) Right, (int X, int Y, int Z) Left) ArmRecoil
    {
        get
        {
            if (_weapons is null || _poseMatrices.Length < 4) return ((0, 0, 0), (0, 0, 0));
            Gte.Mat Delta(int index)
            {
                var drawn = _parts[index].Matrix;
                var rest = _poseMatrices[index];
                return drawn with { Tx = drawn.Tx - rest.Tx, Ty = drawn.Ty - rest.Ty, Tz = drawn.Tz - rest.Tz };
            }
            var right = Delta(2);
            var left = Delta(3);
            return ((right.Tx, right.Ty, right.Tz), (left.Tx, left.Ty, left.Tz));
        }
    }

    /// <summary>Cumulative retail locomotion substeps supplied to the walker.</summary>
    public long WalkerSteps { get; private set; }

    /// <summary>The five player instances as func_800597C0 submits them this frame (frames, masks, matrices).</summary>
    public IReadOnlyList<PlayerPart> Parts => _parts;

    /// <summary>Walker state that affects the projected geometry and camera.</summary>
    public ((int X, int Y, int Z) Position, int Angle, int Frame) WalkerRenderPose =>
        (MechWorld, _animateWalker ? _walker!.Angle : 0, _parts[0].Frame);

    /// <summary>Ground attribute at the scene's initial placement.</summary>
    public int GroundAttribute { get; private set; }
    public PlayerActor Actor { get; }

    public byte[] Rgb { get; } = new byte[Width * Height * 3];
    public int VisibleCells { get; private set; }
    public int TilePackets { get; private set; }
    public int MechFaces { get; private set; }
    public IReadOnlyList<int> DrawnSections { get; private set; } = Array.Empty<int>();
    public (int X, int Y, int Z) Eye { get; private set; }
    /// <summary>View matrix computed by the last <see cref="Render"/> call.</summary>
    public Gte.Mat? LastView { get; private set; }

    /// <summary>
    /// Ramp table <c>D_800A2630</c> for the <c>k == 6/7</c> colour variants, built by
    /// <see cref="TilePattern.BuildTilePattern"/> (<c>gBuildTilePattern</c> / <c>func_800654F8</c>)
    /// from the SLFX tile definition (<see cref="TileDefinitionTable"/>) of the tileset being drawn
    /// and <see cref="PurchaseFrameTime"/> (<c>D_8009FAA4</c>). Inside <see cref="Render"/> it is
    /// rebuilt wherever retail's region draw calls <c>gBuildTilePattern</c> (gDrawRegionTiles.c:66-71):
    /// the cached tileset id starts at -1 every frame, so the first drawn region rebuilds the ramp
    /// and every later region does so again only when its tileset differs. A mode-0 definition
    /// therefore moves with <see cref="PurchaseFrameTime"/>, a mode-1 one with the counter table
    /// <see cref="_tilePatternSource"/>. The constructor also primes the ramp from definition 0 so
    /// it is not the 0x80 placeholder before the first draw; retail has no such call. The map
    /// screen's own rebuild (gDrawMapView.c:118) is viewer code that is not ported.
    /// </summary>
    public byte[] Ramp { get; } = Enumerable.Repeat((byte)0x80, 256).ToArray();

    /// <summary>
    /// The mode-1 source table <c>D_800A2730</c>: 256 countdown counters (<c>[0..0xFF]</c>), their
    /// reload values (<c>[0x100..0x1FF]</c>), the step remainder byte (<c>[0x200]</c>) and the SLFX
    /// flag (<c>[0x201]</c> = <c>D_800A2931</c>, set by gParseMapSectionChunks.c:111-113 when a
    /// definition's top nibble is 1). Zeroed at load like <c>gInitMapTables</c> and ticked once per
    /// <see cref="AdvanceSoloFrame"/> by <see cref="TilePattern.StepMapTileAnimations"/> from the
    /// mission PRNG (<c>func_80019668</c>). A zeroed table blends to the flat <c>base &gt;&gt; shift</c>
    /// ramp, and the first tick reloads every counter at twice its reload value, which the blend
    /// mirrors back to 0; so the first frames of a mode-1 mission show the flat ramp in retail as
    /// well, and it only takes shape once the counters have counted past their reload values.
    /// </summary>
    private readonly byte[] _tilePatternSource = new byte[0x202];

    /// <summary>Model of the loaded mission by record id (CONFT.MIS model table).</summary>
    internal Model? ModelById(int id) => _modelsById.TryGetValue(id, out var model) ? model : null;

    public LevelScene(string misPath, int scriptVoiceVolume = 0x40)
    {
        ScriptVoiceVolume = scriptVoiceVolume;
        MissionPath = misPath;
        _file = new MisFile(misPath);
        foreach (var model in _file.Models)
        {
            if (_modelsById.TryAdd(model.Id, model))
                _widthsByModelId[model.Id] = model.Widths.TryGetValue(1, out var w) ? w.ToArray() : Array.Empty<short>();
        }
        Map = LevelMap.FromMisFile(misPath);
        // D_800A2931 as the SLFX parse left it: latched for the whole mission once any definition
        // has the top nibble 1 (gParseMapSectionChunks.c:111-113), until the next gInitMapTables.
        _tilePatternSource[0x201] = Map.TileDefinitions.SlfxFlag;
        if (Map.TileDefinitions.Count > 0)
            TilePattern.BuildTilePattern(Map.TileDefinitions.Value(0), Ramp, _tilePatternSource, _purchaseFrameTime);
        _textures = TextureBank.FromMisFile(misPath);
        // gFinishLevelLoad.c:91-103 uploads this STP gray texel for additive primitives.
        _textures.Vram.LoadRect(0x380, 0x100, 2, 2, new byte[] { 0x10, 0xC2, 0x10, 0xC2, 0x10, 0xC2, 0x10, 0xC2 });
        // The mission's Cfnt bank. func_8004783C empties the text renderer state, so the first bank the
        // level's asset pass registers is slot 0 (gRegisterFontBank.c:59-60,125-131) and gLoadFontAsset
        // (gLoadFontAsset.c:53-96) puts its bitmap and colour ramp in VRAM. Uploading after the texture
        // pass is the retail order too: the Cbmp slot 9 page (0x380, 0x100) shares the font's columns and
        // func_80063C5C re-runs func_80048DEC -> gLoadFontAsset(0) right after that upload, so the bank
        // ends up on top in rows 0x101..0x11B (gLoadCbmpTexture.c:137-139, gReloadDefaultFontBank.c:45-48).
        _hudFont = HudFont.FromMisFile(misPath);
        _hudFont?.Upload(_textures.Vram);
        // The Cpyr sprite atlas (func_80024EC8 -> gLoadTextureChunksToVram -> gBuildSpriteDescTable):
        // CLUT rows at (0x140.., 0x1E0..) and the 4-bit pixel block at (0x140, 0), regions no Cbmp
        // page or font bank touches, plus the D_8009F77C records gDrawMapCellNode reads.
        _spriteDescriptors = SpriteDescriptorTable.Load(_file.Bytes, _textures.Vram);
        _textureAnimations = new TextureAnimationSet(_file.Models);
        _modelWaves = new ModelWaveAnimationSet(_file.Models);
        // D_800A8EA4 = gTexpageBaseTable[9] = the packed word of Cbmp slot 9 (80063C5C.c:144).
        var hudPage = _textures.Resources.FirstOrDefault(r => r.Id == HudTexpageResourceId);
        // gDrawTargetMarker uses the preceding entry, D_800A8EA0 (Cbmp slot 8).
        var lockPage = _textures.Resources.FirstOrDefault(r => r.Id == HudTexpageResourceId - 1);
        _hudTargetLockTexpageWord = lockPage is null ? 0u : ((uint)lockPage.Clut << 16) | lockPage.Tpage;
        HudTexpageWord = hudPage is null ? 0u : ((uint)hudPage.Clut << 16) | hudPage.Tpage;
        Actor = _file.PlayerSlots.TryGetValue(0, out var firstActor) ? firstActor
            : throw new InvalidDataException("mission has no player actor in slot 0");
        SecondActor = _file.PlayerSlots.GetValueOrDefault(1);
        _parts = PlayerForm.Build(Actor, _file.Models, 0);
        _poseMatrices = _parts.Select(p => p.Matrix).ToArray();

        var clip = Map.Header.WorldClipRect;
        int x = (clip[2] + clip[3]) / 2, z = (clip[0] + clip[1]) / 2;
        // Probe from well above so the highest surface below the ceiling wins (func_80066F78 keeps
        // the greatest height below position[1] + 0x200).
        int ground = LevelGround.Height(Map, x, 0x100000, z, out int attribute);
        MechWorld = (x, ground, z);
        GroundAttribute = attribute;
        (_mechCx, _mechCy, _mechCz) = MechCentre();
        // Both chase cameras jitter by drawing func_80019668 inside their camera update
        // (gUpdateChaseCamera.c:525,531), so they draw from the level's one primary stream (todo 246,
        // seeded once per mission by gInitializeMissionModule.c:192-193).
        ChaseCamera.Random = _primaryRandom;
        SecondChaseCamera.Random = _primaryRandom;
    }

    private (int, int, int) MechCentre()
    {
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        double z0 = double.MaxValue, z1 = double.MinValue;
        foreach (var part in _parts)
        {
            // A model without the requested frame chunk has no points to measure.
            if (!part.Model.Vertices.TryGetValue(part.Model.IsScripted ? 1 : part.Frame + 1, out var verts)) continue;
            var points = part.Model.IsScripted
                ? ScriptRender.PoseVertices(part.Model, verts, part.Frame, part.Matrix)
                : verts.Select(v => (
                    (part.Matrix.W[0] * (double)v.X + part.Matrix.W[3] * (double)v.Y + part.Matrix.W[6] * (double)v.Z) / 65536 + part.Matrix.Tx / 16.0,
                    (part.Matrix.W[1] * (double)v.X + part.Matrix.W[4] * (double)v.Y + part.Matrix.W[7] * (double)v.Z) / 65536 + part.Matrix.Ty / 16.0,
                    (part.Matrix.W[2] * (double)v.X + part.Matrix.W[5] * (double)v.Y + part.Matrix.W[8] * (double)v.Z) / 65536 + part.Matrix.Tz / 16.0)).ToArray();
            foreach (var (px, py, pz) in points)
            {
                x0 = Math.Min(x0, px); x1 = Math.Max(x1, px);
                y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
                z0 = Math.Min(z0, pz); z1 = Math.Max(z1, pz);
            }
        }
        MechBounds = (y0, y1);
        return ((int)((x0 + x1) / 2), (int)((y0 + y1) / 2), (int)((z0 + z1) / 2));
    }

    /// <summary>Draw the walker (on by default); off lets a check isolate the mech pixels.</summary>
    public bool DrawMech { get; set; } = true;

    /// <summary>
    /// When set, <see cref="Render"/> emits the triangles to this sink instead of rasterizing them
    /// into <see cref="Rgb"/>. Geometry, culling, ordering and camera maths are unchanged.
    /// </summary>
    public IPrimitiveSink? Sink { get; set; }

    /// <summary>The mission's texture memory, i.e. the source the GPU texture cache decodes from.</summary>
    public Vram Vram => _textures.Vram;

    /// <summary>
    /// The mission's font bank (<c>D_8009F35C</c> with <c>D_8009F768</c> set): the first <c>Cfnt</c> of
    /// the archive, already uploaded into <see cref="Vram"/>. Null when the mission ships no font, which
    /// leaves <c>func_80049100</c> with nothing to draw - the state retail calls "no font loaded".
    /// </summary>
    public HudFont? HudFont => _hudFont;
    private readonly HudFont? _hudFont;

    /// <summary>
    /// <c>D_800A8EA4</c> (<c>gEnvMapTexpageWord</c>): the packed <c>(CLUT &lt;&lt; 16) | TPAGE</c> word of
    /// <c>gTexpageBaseTable[9]</c>. The two tables are the same array -
    /// <c>gTexpageBaseTable</c> is <c>D_800A8E80</c> (80063C5C.c:27) and <c>D_800A8EA4</c> is 0x24 bytes
    /// further, i.e. element 9 - written by <c>gLoadCbmpTexture</c> for <c>s0 = unk1C - 1</c>
    /// (80063C5C.c:78,96,144), i.e. the tenth uploaded Cbmp. The HUD's slot-icon emitter reads
    /// <c>[0]</c> of it (8006BF44.c:8,23). Zero when the mission ships no tenth Cbmp, which leaves the
    /// HUD on its solid-block fallback.
    /// </summary>
    public uint HudTexpageWord { get; }
    private readonly uint _hudTargetLockTexpageWord;

    /// <summary>
    /// Cbmp resource id whose packed word is <c>gTexpageBaseTable[9]</c> = <c>D_800A8EA4</c>.
    /// <c>gLoadCbmpTexture</c> indexes the table with <c>unk1C - 1</c>, so table slot 9 is the tenth
    /// uploaded texture (80063C5C.c:78,144).
    /// </summary>
    public const int HudTexpageResourceId = 10;

    /// <summary>Local y range of the assembled walker in model units (min, max).</summary>
    public (double Min, double Max) MechBounds { get; private set; }

    /// <summary>
    /// World placements of the pickups the last <see cref="Render"/> drew: exactly one entry per live
    /// <see cref="WeaponPickup"/>, in archive order. This is the list the draw pass consumes, so it is
    /// what a test can count without a rasterizer.
    /// </summary>
    public IReadOnlyList<PlacedPickup> DrawnPickupPlacements => _drawnPickupPlacements;

    private readonly List<PlacedPickup> _drawnPickupPlacements = new();

    /// <summary>Pickup list of the frame being rendered, or null for the scene's own.</summary>
    private PickupItems? _renderingPickupField;

    /// <summary>One pickup model at one world position: what the frame draws for a live pickup.</summary>
    /// <param name="Model">The mission model whose Cobj id the pickup named (null when it has none).</param>
    /// <param name="X">World x of the placement.</param>
    /// <param name="Y">World y of the placement.</param>
    /// <param name="Z">World z of the placement.</param>
    public readonly record struct PlacedPickup(Model? Model, int X, int Y, int Z);

    /// <summary>
    /// The model submissions of the last <see cref="Render"/> for the type-32 resupply pads
    /// (message 3 of <c>gHandleResupplyEntity.c:87-96</c>): the <c>obj+0x28</c> model of every live
    /// pad, then - in states 2 and 5 only - its second instance at <c>obj+0xD4</c>. The list is what
    /// the draw pass consumes, so a test can read the placement, frame and rotation of each
    /// submission without a rasterizer.
    /// </summary>
    public IReadOnlyList<PlacedResupplyModel> DrawnResupplyModels => _drawnResupplyModels;

    private readonly List<PlacedResupplyModel> _drawnResupplyModels = new();

    /// <summary>One model a type-32 pad submitted in the last frame.</summary>
    /// <param name="RecordId">Record id of the pad.</param>
    /// <param name="Model">The submitted model.</param>
    /// <param name="Frame">Frame the submission committed (<c>obj+0x70</c>, or <c>obj+0x12C</c> for the instance).</param>
    /// <param name="Matrix">
    /// The matrix the submission was queued with: the view-composed placement at <c>obj+0x50</c> with the
    /// <c>obj+0x2C</c> basis, or the <c>obj+0xFC</c> point with the <c>obj+0xD8</c> spin matrix.
    /// </param>
    /// <param name="Second">True for the second instance at <c>obj+0xD4</c>, false for <c>obj+0x28</c>.</param>
    public readonly record struct PlacedResupplyModel(int RecordId, Model Model, int Frame, Gte.Mat Matrix,
        bool Second);

    /// <summary>
    /// Test-only orbit control for the pre-239 digests and split geometry reference. Restores the
    /// caller's drawn-view sources - yaw, elevation and boom distance, the pre-239 orbit camera -
    /// never the listener, chase state or RNG. Before the record-driven camera the elevation and distance were
    /// always the caller's, so restoring the yaw alone reproduced those frames; it now restores
    /// all three (see <see cref="UseOrbitElevationAndBoomForTests"/>). There is no retail toggle;
    /// only FutureCop.Assets.Tests sets this internal property.
    /// </summary>
    internal bool UseOrbitYawForTests { get; set; }

    /// <summary>
    /// Test-only attribution switch for the record-driven camera: restores only the caller's resolved elevation
    /// and boom distance as the drawn-view source (the pre-record-driven drawn view, keeping the record
    /// yaw) so the re-pinned raster and split tests can reproduce each previous digest in the
    /// same replay. Production never sets it.
    /// </summary>
    internal bool UseOrbitElevationAndBoomForTests { get; set; }

    /// <summary>
    /// Test-only attribution switch for PR #90 round 1 Finding 1: restores the intermediate 310
    /// boom approximation (<see cref="ViewTransform.Turn"/> with the record pitch and radial boom
    /// <c>(gComputeBoomDistance(pitch) - (zoom &lt;&lt; 7)) / 16</c> around the mech centre) instead
    /// of the retail <c>gComputeCameraEye</c> eye (<see cref="ChaseCameraState.Eye"/>). Production
    /// never sets it.
    /// </summary>
    internal bool UseBoomApproximationForTests { get; set; }

    /// <summary>Compare a drawn frame with its unshaken translation, without changing simulation or RNG.</summary>
    internal bool SuppressDrawnShakeForTests { get; set; }

    /// <summary>
    /// Test-only attribution switch for todo 313: restores only the retired kind-0x5D
    /// <see cref="DrawWeaponEffectMarkers"/> debug crosses so the re-pinned raster tests can
    /// reproduce each pre-retirement frame-120 digest in the same replay. Production never sets it.
    /// </summary>
    internal bool KeepLightObjectMarkersForTests { get; set; }

    /// <summary>
    /// gDrawViewLayers.c:63-69 loads the selected record's +0x28 matrix. gSetCameraRotation.c:49-53
    /// builds it from the yaw stored at +0x20 (gRunGameFrameLoop.c:156/162). The normal chase path
    /// already eases and rate-limits heading + preset yaw, with heading = -1024 for flags &amp; 2
    /// (gUpdateChaseCamera.c:353,433-438,459-490,512). Do not add the orbit or another preset yaw.
    /// The right axis is (cos A, 0, -sin A) even at nonzero pitch (gBuildRotationMatrix.c:72-77;
    /// gBuildViewMatrix.c:56 transposes, gGteLoadRotation.c:34-51 reads columns). Turn's right
    /// axis is (cos θ, 0, sin θ), so θ = -A, consistent with gComputeCameraEye.c:169-181.
    /// </summary>
    private double DrawnViewYawDegrees(LevelCamera resolved, ChaseCameraState chase) =>
        chase.HasCamera && !UseOrbitYawForTests ? -(chase.CameraYaw & 0xFFF) * 360.0 / 4096.0 : resolved.Yaw;

    /// <summary>
    /// The drawn elevation of the pass: the record's own eased pitch once the record exists,
    /// the caller's resolved elevation only before it does. gUpdateChaseCamera.c:440-458 eases
    /// camera->pitch toward the selected D_8009AD08 entry every frame and :512 stores it through
    /// gSetCameraRotation (gSetCameraRotation.c:49-53), which builds the drawn rotation from
    /// (yaw, pitch). Turn's rows match gBuildRotationMatrix's rows (gBuildRotationMatrix.c:72-77)
    /// when the elevation is that pitch word in degrees: row 2 is axis70, (cosP*sinA, -sinP,
    /// cosP*cosA), the eye-to-pivot axis gComputeCameraEye.c:169-181 places the eye on, so the
    /// sign is the pitch word's own (positive pitch = camera above, like Turn's positive
    /// elevation). UseOrbitYawForTests and UseOrbitElevationAndBoomForTests restore the caller
    /// source (the pre-239 / pre-record-driven drawn view).
    /// </summary>
    private double DrawnViewElevationDegrees(LevelCamera resolved, ChaseCameraState chase) =>
        chase.HasCamera && !UseOrbitYawForTests && !UseOrbitElevationAndBoomForTests
            ? chase.CameraPitch * 360.0 / 4096.0
            : resolved.Elevation;

    /// <summary>
    /// The drawn boom distance of the pass in model units: gUpdateChaseCamera.c:491 derives
    /// distance = gComputeBoomDistance(pitch) from the eased pitch (gComputeBoomDistance.c:38-59,
    /// world units - gComputeCameraEye.c:126-168 spends it as the eye height term), and :513
    /// moves the eye along axis70 by zoom &lt;&lt; 7 (gVectorMulAdd.c:41-76). Axis70 is Turn's
    /// row 2, the eye-to-pivot axis, so the zoom term shortens the drawn boom by
    /// (zoom &lt;&lt; 7) / 16 model units (1 model unit = 16 world units; the same negative zoom
    /// shift D_8009AEC4 carries as DistanceOffsetModelUnits). Turn's distance parameter is model
    /// units, so the world-unit boom is divided by 16 with C# truncation - a port unit
    /// conversion with no C counterpart. The caller's resolved distance is only the pre-record
    /// fallback (and the orbit test switches' source).
    /// </summary>
    private int DrawnViewBoomDistance(LevelCamera resolved, ChaseCameraState chase) =>
        chase.HasCamera && !UseOrbitYawForTests && !UseOrbitElevationAndBoomForTests
            ? (ChaseCameraState.ComputeBoomDistance(chase.CameraPitch) - unchecked(chase.Zoom << 7)) / 16
            : resolved.Distance;

    /// <summary>
    /// Builds the drawn view matrix for one render pass.
    /// Once the pass has a chase-camera record (and no test attribution switch forces an older
    /// path), the view is built directly from that record's retail rotation
    /// (<c>gSetCameraRotation.c:49-53</c> -> <c>gBuildRotationMatrix</c> / <c>gBuildViewMatrix.c:56</c>)
    /// and retail eye (<see cref="ChaseCameraState.Eye"/>, computed by <c>gComputeCameraEye.c</c>
    /// plus zoom and both shake <c>gVectorMulAdd</c> displacements in <c>gUpdateChaseCamera.c:511-533</c>),
    /// translated into pass-origin-relative world units via <c>gSetCameraPosition.c:54-59</c>
    /// (<c>inverse = -matrix * (eye - origin)</c>, <c>gMulMatrixVector.c:45-68</c>).
    /// Before a record exists, or under the test-only attribution switches
    /// (<see cref="UseOrbitYawForTests"/>, <see cref="UseOrbitElevationAndBoomForTests"/>,
    /// <see cref="UseBoomApproximationForTests"/>), falls back to <see cref="ViewTransform.Turn"/>
    /// plus the projected shake displacement.
    /// </summary>
    private Gte.Mat DrawnView(LevelCamera resolved, ChaseCameraState chase, (int X, int Y, int Z) origin)
    {
        if (chase.HasCamera && !UseOrbitYawForTests
            && !UseOrbitElevationAndBoomForTests && !UseBoomApproximationForTests)
        {
            var rot = chase.Rotation;
            // gBuildViewMatrix.c:56 (gTransposeMatrix3x3): Gte.Mat.W is column-major, so W[i + 3*j] = rot[3*i + j].
            var w = new[]
            {
                rot[0], rot[3], rot[6],
                rot[1], rot[4], rot[7],
                rot[2], rot[5], rot[8],
            };
            var eye = SuppressDrawnShakeForTests ? chase.UnshakenEye : chase.Eye;
            int rx = unchecked(eye.X - origin.X);
            int ry = unchecked(eye.Y - origin.Y);
            int rz = unchecked(eye.Z - origin.Z);
            // gSetCameraPosition.c:54-59 + gMulMatrixVector.c:45-68 in pass-origin-relative world units.
            // Architecture choice: the port computes translation from (eye - origin) rather than retail's
            // absolute eye (which can differ by ±1 unit per component from fixed-point Fmul truncation).
            int tx = unchecked(-(MechMath.Fmul(w[0], rx) + MechMath.Fmul(w[3], ry) + MechMath.Fmul(w[6], rz)));
            int ty = unchecked(-(MechMath.Fmul(w[1], rx) + MechMath.Fmul(w[4], ry) + MechMath.Fmul(w[7], rz)));
            int tz = unchecked(-(MechMath.Fmul(w[2], rx) + MechMath.Fmul(w[5], ry) + MechMath.Fmul(w[8], rz)));
            return new Gte.Mat(w, tx, ty, tz);
        }

        var view = ViewTransform.Turn(DrawnViewYawDegrees(resolved, chase), DrawnViewElevationDegrees(resolved, chase),
            _mechCx, _mechCy, _mechCz, DrawnViewBoomDistance(resolved, chase));
        if (SuppressDrawnShakeForTests) return view;
        var axis64 = chase.ShakeAxis64Displacement;
        var axis58 = chase.ShakeAxis58Displacement;
        int dx = unchecked(axis64.X + axis58.X);
        int dy = unchecked(axis64.Y + axis58.Y);
        int dz = unchecked(axis64.Z + axis58.Z);
        int Project(int row) => unchecked((int)(((long)view.W[row] * dx +
            (long)view.W[row + 3] * dy + (long)view.W[row + 6] * dz) >> 16));
        return view with
        {
            Tx = unchecked(view.Tx - Project(0)),
            Ty = unchecked(view.Ty - Project(1)),
            Tz = unchecked(view.Tz - Project(2)),
        };
    }

    /// <summary>Renders one frame. Returns the number of drawn primitives.</summary>
    /// <param name="camera">Camera to render from.</param>
    /// <param name="pickupField">
    /// Pickup list for this frame, or null for the scene's own. The draw path is identical either
    /// way, so a test can feed a field the retail archive cannot produce (a record without an aRSL
    /// Cobj entry) and read <see cref="DrawnPickupPlacements"/> back without a rasterizer.
    /// </param>
    public int Render(LevelCamera camera, WeaponPickups? pickupField = null)
    {
        if (Sink is null) Array.Clear(Rgb);
        return RenderPass(camera, pickupField, SoloPass(), ChaseCamera);
    }

    /// <summary>
    /// One region pass of the frame (<c>gRunRegionPass(view, player)</c>): which player's view is
    /// drawn, the world origin every placement is taken relative to, the GTE setup the pass
    /// projects with and the screen rectangle it lands in.
    /// </summary>
    /// <param name="Player">View index: 0 for player 1, 1 for player 2.</param>
    /// <param name="Origin">World origin of the pass: the viewing player's position.</param>
    /// <param name="PlayerCount">gPlayerCount (<c>D_8009FA0C</c>): 1 selects the 0x140-wide projection.</param>
    /// <param name="Ofx">GTE OFX (16.16) of the pass.</param>
    /// <param name="OffsetX">Draw offset x of the sub-screen (gSubmitRenderFrame.c:251-289).</param>
    /// <param name="ClipX0">First screen column of the sub-screen draw area.</param>
    /// <param name="ClipX1">One past the last screen column of the sub-screen draw area.</param>
    internal readonly record struct ViewPass(int Player, (int X, int Y, int Z) Origin, int PlayerCount, int Ofx,
        int OffsetX, int ClipX0, int ClipX1);

    /// <summary>
    /// The pass being rendered, or null outside a render. Null reads as <see cref="SoloPass"/>, so the
    /// helpers that tests call between frames keep the solo projection relative to
    /// <see cref="MechWorld"/>.
    /// </summary>
    private ViewPass? _pass;

    private ViewPass Pass => _pass ?? SoloPass();

    /// <summary>The one-player pass: player 1 at <see cref="MechWorld"/>, OFX 0xA0, the full 0x140 columns.</summary>
    private ViewPass SoloPass() => new(0, MechWorld, 1, Ofx, 0, 0, Width);

    /// <summary>
    /// Per-pass record of the last <see cref="RenderSplit"/>: the inputs of the pass and what its
    /// terrain stage produced, and the scene nodes its node loop considered. Filled only by split
    /// rendering; the solo frame records nothing.
    /// </summary>
    internal sealed record SplitPassStats(ViewPass Pass, (int X, int Y, int Z) Eye, Gte.Mat View,
        (int CellZ, int CellX) CellOrigin, CellWindowEntry[] Window, IReadOnlyList<int> DrawnSections,
        IReadOnlyList<uint[]> TerrainPackets, int VisibleCells, int TilePackets, int MechFaces,
        int PeriodicParticleTiles, int QueuedPrimitives, IReadOnlyList<SceneNodePass> SceneNodes,
        int DrawnSceneProps, int OtherMechFaces, IReadOnlyList<PlayerPart> OtherMechParts);

    private readonly SplitPassStats?[] _splitPasses = new SplitPassStats?[2];
    private List<uint[]>? _passTerrainPackets;
    private readonly TerrainRender.PacketPool _packetPool = new();
    private (int CellZ, int CellX) _passCellOrigin;
    private CellWindowEntry[]? _passWindow;
    private IReadOnlyList<PlayerPart> _passOtherMechParts = Array.Empty<PlayerPart>();
    private int _passOtherMechFaces;

    /// <summary>The two passes of the last <see cref="RenderSplit"/> (player 1, then player 2).</summary>
    internal IReadOnlyList<SplitPassStats?> LastSplitPasses => _splitPasses;

    /// <summary>
    /// Renders the two-player frame of <c>gRunSessionFrame.c:236-313</c> into <see cref="Rgb"/>: the
    /// region pass of player 1's view into the left sub-screen, then player 2's into the right one.
    /// Both passes run with gPlayerCount 2, i.e. <c>gSetGeomOffsetAndH(0x50, 0x78, 0x200)</c>
    /// (gRunScreenModule.c:80) and the 0xA0-wide clip of the projection helpers; sub-screen 1 is
    /// drawn with the draw offset +0xA0 and the draw area [0xA0, 0x140) (gSubmitRenderFrame.c:251-289).
    /// Nothing is simulated: both views show the same frame.
    /// </summary>
    /// <remarks>
    /// Both mechs are entities of each region pass, so both sub-screens draw both of them; the mech a
    /// pass does not view is hidden while that player's info +0x324 is positive
    /// (gRunSessionFrame.c:239-243, 278-282 and gEntityBaseHandler.c:83-87).
    /// Afterwards player 1's view is current again (eye, view matrix, the drawn yaw, the frame
    /// counters and the scene-node diagnostics), as retail re-selects player 1's view record after the sub-screens
    /// (gRunSessionFrame.c:315). With a sink attached both passes go through the sink, each opened by
    /// its own draw-area command (<see cref="IPrimitiveSink.SetDrawArea"/>), so the GPU path clips a
    /// sub-screen exactly where the software path does.
    /// </remarks>
    /// <param name="first">Camera of player 1's view.</param>
    /// <param name="second">Camera of player 2's view.</param>
    public void RenderSplit(LevelCamera first, LevelCamera second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (_secondPlayer is not { } secondPlayer || (_walkerWorld?.Players ?? 1) != 2)
            throw new InvalidOperationException("split rendering needs the second player (EnableSecondPlayer)");

        Array.Clear(Rgb);
        _splitPasses[0] = _splitPasses[1] = null;
        var firstPass = new ViewPass(0, MechWorld, 2, SplitOfx, 0, 0, SubScreenWidth);
        var secondPass = new ViewPass(1, (secondPlayer.X, secondPlayer.Y, secondPlayer.Z), 2, SplitOfx,
            SubScreenWidth, SubScreenWidth, 2 * SubScreenWidth);
        RenderPass(first, null, firstPass, ChaseCamera);
        var p1 = CaptureViewState();
        RenderPass(second, null, secondPass, SecondChaseCamera);
        RestoreViewState(p1);
    }

    /// <summary>
    /// The five instances of player 2's mech for this frame: func_800597C0 submits them for the
    /// second player entity from that entity's own tracks (body frame +0xD4 of its walker track, the
    /// companion frame +0xAC of the track at its +0xDC instance) and the polygon-group masks of its
    /// form progress (+0xBC). The heading, pitch and yaw offset are the ones P2's own gSlewEntityAim
    /// call (:287) left in its control block, and the two arm instances carry P2's own recoil timers
    /// (func_80057E40:202-215) - so the muzzle gWeaponFireDispatch reads is P2's drawn barrel, exactly
    /// like player 1's. The pass applies the heading again, like player 1's.
    /// </summary>
    private IReadOnlyList<PlayerPart> SecondPlayerParts(MechBody body)
    {
        var actor = SecondActor
            ?? throw new InvalidOperationException("the mission has no second player actor");
        int mainFrame = body.Track.Frame;
        int companionFrame = body.CompanionTrack.Clips is null ? -1 : body.CompanionTrack.Frame;
        var (mainMask, companionMask) = PlayerForm.Masks(body.Progress);
        int? heading = _secondPlayerAim.Pitch != 0 || _secondPlayerAim.YawOffset != 0 ? body.Angle : null;
        var parts = PlayerAssembly.Build(actor, _file.Models, mainFrame, companionFrame, mainMask,
            companionMask, heading: heading, pitch: _secondPlayerAim.Pitch,
            yawOffset: _secondPlayerAim.YawOffset, roll: heading.HasValue ? body.Lift : 0);
        if (_secondWeapons is not { } weapons) return parts;
        // The arms of an assembly built with a heading are already world oriented, so the muzzle
        // transform of this player's block must not compose the heading again (LevelWeapons.ArmMatrix);
        // UpdateWalkerPose sets the same flag for player 1's assembly.
        weapons.WorldAlignedPose = heading.HasValue;
        var posed = parts.ToArray();
        for (int side = 0; side < WeaponRecoil.Count; side++)
        {
            int index = 2 + side;
            if (index >= posed.Length) break;
            posed[index] = posed[index] with { Matrix = weapons.Recoil.Apply(posed[index].Matrix, side) };
        }
        return posed;
    }

    /// <summary>The per-frame view outputs a later pass overwrites; see <see cref="RenderSplit"/>.</summary>
    private sealed record ViewState((int X, int Y, int Z) Eye, Gte.Mat? View, int CameraAngle,
        int VisibleCells, IReadOnlyList<int> DrawnSections, int TilePackets, int MechFaces,
        int ScenePropPrimitives, int VisibleSceneProps, int BeamQuadPrimitives, int EnemyShotPrimitives,
        int PickupPrimitives, int ElevatorPrimitives, int BuiltUnitPrimitives, int SpawnedUnitPrimitives,
        int CactLinkedPropPrimitives, int CactType11Primitives, int CactClassFivePrimitives,
        int ResupplyPadPrimitives, int PeriodicParticleTiles, int WeaponEffectLines, int DeathEffectLines,
        int EnemyShotLines, int EnemyMuzzleEffectLines, int SkyCaptainPrimitives, int PadMarkerLines,
        int DrawnSceneProps, SceneNodePass[] SceneNodePasses);

    private ViewState CaptureViewState() => new(Eye, LastView, _lastCameraAngle, VisibleCells, DrawnSections,
        TilePackets, MechFaces, ScenePropPrimitives, VisibleSceneProps, BeamQuadPrimitives, EnemyShotPrimitives,
        PickupPrimitives, ElevatorPrimitives, BuiltUnitPrimitives, SpawnedUnitPrimitives, CactLinkedPropPrimitives,
        CactType11Primitives, CactClassFivePrimitives, ResupplyPadPrimitives, PeriodicParticleTiles, WeaponEffectLines,
        DeathEffectLines, EnemyShotLines, EnemyMuzzleEffectLines,
        SkyCaptainPrimitives, PadMarkerLines, DrawnSceneProps, _sceneNodePasses.ToArray());

    private void RestoreViewState(ViewState v)
    {
        Eye = v.Eye;
        LastView = v.View;
        _lastCameraAngle = v.CameraAngle;
        VisibleCells = v.VisibleCells;
        DrawnSections = v.DrawnSections;
        TilePackets = v.TilePackets;
        MechFaces = v.MechFaces;
        ScenePropPrimitives = v.ScenePropPrimitives;
        VisibleSceneProps = v.VisibleSceneProps;
        BeamQuadPrimitives = v.BeamQuadPrimitives;
        EnemyShotPrimitives = v.EnemyShotPrimitives;
        PickupPrimitives = v.PickupPrimitives;
        ElevatorPrimitives = v.ElevatorPrimitives;
        BuiltUnitPrimitives = v.BuiltUnitPrimitives;
        SpawnedUnitPrimitives = v.SpawnedUnitPrimitives;
        CactLinkedPropPrimitives = v.CactLinkedPropPrimitives;
        CactType11Primitives = v.CactType11Primitives;
        CactClassFivePrimitives = v.CactClassFivePrimitives;
        ResupplyPadPrimitives = v.ResupplyPadPrimitives;
        PeriodicParticleTiles = v.PeriodicParticleTiles;
        WeaponEffectLines = v.WeaponEffectLines;
        DeathEffectLines = v.DeathEffectLines;
        EnemyShotLines = v.EnemyShotLines;
        EnemyMuzzleEffectLines = v.EnemyMuzzleEffectLines;
        SkyCaptainPrimitives = v.SkyCaptainPrimitives;
        PadMarkerLines = v.PadMarkerLines;
        DrawnSceneProps = v.DrawnSceneProps;
        _sceneNodePasses.Clear();
        _sceneNodePasses.AddRange(v.SceneNodePasses);
    }

    private int RenderPass(LevelCamera camera, WeaponPickups? pickupField, ViewPass pass, ChaseCameraState chase)
    {
        _pass = pass;
        bool split = pass.PlayerCount != 1;
        _passTerrainPackets = split ? new List<uint[]>() : null;
        // gSubmitRenderFrame.c:251-264 writes the draw area of the pass into its display list before
        // the pass's packets: x = ClipX0, y = 0, width = the 0xA0 sub-screen, height = 0xF0. The
        // software path clips with the same rectangle; a sink clips at draw time (the GL scissor).
        if (split) Sink?.SetDrawArea(pass.ClipX0, 0, pass.ClipX1, Height);
        try
        {
            int queued = RenderPassBody(camera, pickupField, pass, chase);
            DrawPlayerTransitionFade(pass);
            if (split)
                _splitPasses[pass.Player] = new SplitPassStats(pass, Eye, LastView!.Value, _passCellOrigin, _passWindow!,
                    DrawnSections, _passTerrainPackets!, VisibleCells, TilePackets, MechFaces,
                    PeriodicParticleTiles, queued, _sceneNodePasses.ToArray(), DrawnSceneProps,
                    _passOtherMechFaces, _passOtherMechParts);
            return queued;
        }
        finally
        {
            _pass = null;
            _passTerrainPackets = null;
            _passWindow = null;
            _passOtherMechParts = Array.Empty<PlayerPart>();
            _passOtherMechFaces = 0;
        }
    }

    private int RenderPassBody(LevelCamera camera, WeaponPickups? pickupField, ViewPass pass, ChaseCameraState chase)
    {
        _renderingPickupField = pickupField is null
            ? null
            : new PickupItems(pickupField, new PlayerResupplyState(new WeaponSlots()));
        var origin = pass.Origin;
        // The caller's resolved yaw, elevation and distance are only fallbacks until the pass has
        // a camera record; once it exists the drawn view is built from the record's rotation and
        // retail eye (ChaseCameraState.Eye, gComputeCameraEye.c + gUpdateChaseCamera.c:511-533).
        var resolved = camera.ResolvePreset();
        bool useRecordEye = chase.HasCamera && !UseOrbitYawForTests
            && !UseOrbitElevationAndBoomForTests && !UseBoomApproximationForTests;
        var view = DrawnView(resolved, chase, origin);
        LastView = view;
        // The listener yaw of this view in 4096-step units (gSetPositionAngleEntry.c:39 stores
        // (angle + 0x1000) % 0x1000): the view record's own yaw (gRunGameFrameLoop.c:160-163), the
        // one angle the drawn matrix above is built from; the orbit yaw only before the record exists.
        _lastCameraAngle = chase.HasCamera
            ? NormalizeListenerAngle(chase.CameraYaw)
            : unchecked((int)Math.Round(resolved.Yaw * 4096.0 / 360.0)) & 0xFFF;

        (int X, int Y, int Z) eye;
        if (useRecordEye)
        {
            var recordEye = SuppressDrawnShakeForTests ? chase.UnshakenEye : chase.Eye;
            eye = CameraOverrideFocus is { } focus && ActiveChaseFocus is null
                ? (unchecked(recordEye.X + focus.GroundPosition.X - origin.X),
                   recordEye.Y,
                   unchecked(recordEye.Z + focus.GroundPosition.Z - origin.Z))
                : recordEye;
        }
        else
        {
            // Eye in mech-local model units: camera = A p + T/16 vanishes at the eye -> e = -A^T T / 16.
            double[] t = { view.Tx / 16.0, view.Ty / 16.0, view.Tz / 16.0 };
            double A(int i, int j) => view.W[i + 3 * j] / 65536.0;
            double ex = 0, ey = 0, ez = 0;
            for (int i = 0; i < 3; i++) { ex -= A(i, 0) * t[i]; ey -= A(i, 1) * t[i]; ez -= A(i, 2) * t[i]; }
            // Mech-local model units -> world units (x16); the viewing player stands at the pass origin
            // with its local origin on the ground (world y up). The local frame is not rotated against
            // the world. While the focus entity is set the base of that sum is the entity's +0x50/+0x58
            // instead of the pass origin: gUpdateChaseCamera.c:275-281 takes the position of the focus
            // object and gComputeCameraEye.c:117-124 drops its offset vector while the boom (the local
            // sum here) stays, so the eye follows the entity the listener record names. The port's entity
            // surface publishes the +0x50/+0x58 pair only, so the base keeps the pass's y (+0x54).
            var eyeBase = CameraOverrideFocus is { } focus
                ? (X: focus.GroundPosition.X, Z: focus.GroundPosition.Z)
                : (X: origin.X, Z: origin.Z);
            eye = (eyeBase.X + (int)Math.Round(ex * 16), origin.Y + (int)Math.Round(ey * 16),
                eyeBase.Z + (int)Math.Round(ez * 16));
        }
        Eye = eye;
        var pivotWorld = (X: origin.X + _mechCx * 16, Z: origin.Z + _mechCz * 16);

        var rotation = Gte.Load(view with { Tx = 0, Ty = 0, Tz = 0 });
        var gte = new TerrainRender.GteSetup(rotation, Focal, pass.Ofx, Ofy, pass.PlayerCount);

        // gUpdateCameraAnchor: window origin = (projected ground anchor >> 17) - 2 on both axes.
        var (originZ, originX) = CellWindowOrigin(pass.Player, pivotWorld);
        var window = CellWindow.Sample(Map, eye.Item1, eye.Item2, eye.Item3, originZ, originX, pass.PlayerCount, rotation);
        _passCellOrigin = (originZ, originX);
        _passWindow = window;

        _drawQueue.Clear();
        _passModelIds.Clear();
        int drawOrder = 0;
        int lastTileSet = -1;
        // A solo pass reuses last frame's packet arrays: its draw queue is rebuilt below. Split
        // passes keep their packets in the pass statistics, so they get fresh arrays.
        bool solo = pass.PlayerCount == 1;
        if (solo) _packetPool.Reset();
        var ctx = new TerrainRender.EmitContext(_texpages, Ramp, 0) { Pool = solo ? _packetPool : null };
        var drawn = new List<int>();
        int packetsTotal = 0;
        VisibleCells = window.Count(e => e.Visible);
        for (int j = 0; j < 5; j++)
        {
            for (int i = 0; i < 5; i++)
            {
                var entry = window[j * 5 + i];
                if (entry.Mask == 0) continue;
                // A window cell whose section is missing in the map (corrupt or partial level data)
                // is drawn as empty instead of failing the whole frame.
                if (Map.Section(entry.SectionId) is not { } section) continue;
                if (section.TileSet != -1 && section.TileSet != lastTileSet)
                {
                    lastTileSet = section.TileSet;
                    TilePattern.BuildTilePattern(Map.TileDefinitions.Value(lastTileSet), Ramp, _tilePatternSource, _purchaseFrameTime);
                }
                drawn.Add(entry.SectionId);
                var buffer = _vertexBuffer;
                TerrainRender.ProjectGrid(section, buffer, entry.X, entry.Y, entry.Z, (uint)entry.Mask << 16, gte);
                // func_8006531C: camera position relative to the region in 1/16 tile units.
                int a = (eye.Item3 >> 9) - (originZ << 8) - 0x100 * i;
                int b = (eye.Item1 >> 9) - (originX << 8) - 0x100 * j;
                _packets.Clear();
                var packets = _packets;
                uint mask = (uint)entry.Mask;
                for (int ra = 0xC0; ra >= 0; ra -= 0x40)
                    for (int rb = 0xC; rb >= 0; rb -= 4)
                    {
                        if ((mask & 1) != 0) TerrainRender.EmitCell(section, buffer, a, b, (uint)(ra + rb), ctx, packets);
                        mask >>= 1;
                    }
                packetsTotal += packets.Count;
                _passTerrainPackets?.AddRange(packets);
                foreach (var packet in packets)
                {
                    // Packet depth: the 24-bit field of the tag word, sign-extended like the original.
                    _drawQueue.Add(new DrawItem
                    {
                        Key = (int)(packet[0] & 0xFFFFFF) << 8 >> 8,
                        Order = drawOrder++,
                        Packet = packet,
                    });
                }
            }
        }
        DrawnSections = drawn;
        TilePackets = packetsTotal;

        // Layer 2 of the environment pass (gDrawViewLayers.c:69-70, todo 323): gDrawCellWindowObjects
        // walks the D_8009F780 map-light grid over the same 5x5 window and mask words, with the same
        // camera translation and the rotation gGteLoadRotation reloads (zero translation), and
        // gDrawMapCellNode emits one packet per visible node into the same depth-tagged pool as the
        // terrain layer.
        _mapCellNodePackets.Clear();
        if (_mapLightGrid is { } lightGrid && !MapCellNodesDisabledForTests)
        {
            Span<int> windowMasks = stackalloc int[25];
            for (int k = 0; k < 25; k++)
                windowMasks[k] = window[k].Mask;
            var cellView = new MapCellView(eye.Item1, eye.Item2, eye.Item3, rotation, Focal, pass.Ofx, Ofy,
                pass.PlayerCount, lightGrid.FrameTime);
            // The terrain layer is the only earlier emitter of the view (gDrawViewLayers.c:68-70), and
            // every submit resets the pool, once per split view (gSubmitRenderFrame.c:384-394).
            var primPool = new PrimPoolCursor(PrimPoolSlotsForTests, packetsTotal);
            MapCellNodeDraw.DrawCellWindowObjects(lightGrid, originZ, originX, windowMasks, cellView,
                _spriteDescriptors, primPool, _mapCellNodePackets);
            foreach (var packet in _mapCellNodePackets)
            {
                _drawQueue.Add(new DrawItem
                {
                    Key = (int)(packet[0] & 0xFFFFFF) << 8 >> 8,
                    Order = drawOrder++,
                    Packet = packet,
                });
            }
        }

        // Static scene nodes of the deferred-scene branch (Cact type 0x60): the node lives in the
        // (x >> 17, z >> 17) bucket of the rotated 3DBB bound centre (gSpawnSceneNode.c:360-431) and
        // gDrawCellWindowModels.c:141-146 only draws buckets inside the current 5x5 cell window whose
        // mask is non-zero, then skips the node when its hide bit is set (:150) and draws it with the
        // yaw and frame the frame clock produces (:154-223), and requires the node's own sub-cell band
        // to share a sub-cell with the cell mask (:153).
        int scenePropPrims = 0;
        int visibleProps = 0;
        int drawnProps = 0;
        _sceneNodePasses.Clear();
        if (!ScenePropsDisabled && ObjectRegistry.SceneRenderProps.Count > 0)
        {
            var propBasis = new int[9];
            foreach (var prop in ObjectRegistry.SceneRenderProps)
            {
                // Type 25 draws through gEntityBaseHandler message 3 as well (gHandleMoverEntityMsg.c:51-52).
                if (prop is MoverObject mover && (mover.ObjectFlags & 0x20) != 0) continue;
                int row = prop.Row - originX, column = prop.Column - originZ;
                if ((uint)row >= 5 || (uint)column >= 5) continue;
                if (window[row * 5 + column].Mask == 0) continue;
                visibleProps++;
                // gDrawCellWindowModels.c:150: a node whose flag byte carries bit 0x10 is not drawn at
                // all (script command 0x1B sets and clears that bit, so it stays readable here). A node
                // command 0x19 retired is gone from the retail bucket entirely.
                SceneNodeState? node = prop is SceneProp sceneProp ? NodeState(sceneProp) : null;
                if (node is { Hidden: true } or { Retired: true }) continue;
                prop.Basis(propBasis);
                // gDrawCellWindowModels.c:184-223: the drawn yaw of the frame replaces the static basis
                // entries, so a spinning or sweeping node turns with the frame clock.
                int sin = propBasis[6], cos = propBasis[0];
                if (node is not null) (sin, cos) = node.StepRotation(_purchaseFrameTime, propBasis);
                // gDrawCellWindowModels.c:154-183: the frame index of the clock drives which vertex chunk
                // (4DVL chunk frame + 1) the model is drawn from.
                int frame = 0;
                bool queued = false;
                ushort band = 0;
                uint cellMask = (uint)window[row * 5 + column].Mask;
                if (_modelsById.TryGetValue(prop.ModelId, out var propModel))
                {
                    // gDrawCellWindowModels.c:153: the node is only drawn when its own band word shares a
                    // sub-cell with the cell mask, i.e. when its footprint is not in a culled corner. The
                    // animation below only runs inside that test, like the original's nesting.
                    bool inBand = true;
                    if (node is not null)
                    {
                        band = node.SubcellBand(propModel);
                        inBand = (cellMask & band) != 0;
                    }
                    if (inBand && node is not null)
                        frame = node.StepFrame(_purchaseFrameTime, propModel, _secondaryPrng.Next);
                    if (inBand && propModel.Vertices.TryGetValue(frame + 1, out var propVerts) && propVerts.Count > 0)
                    {
                        var local = new Gte.Mat(propBasis,
                            ((prop.X - origin.X) >> 4) << 4,
                            ((prop.Y - origin.Y) >> 4) << 4,
                            ((prop.Z - origin.Z) >> 4) << 4);
                        var matrix = ScriptRender.Compose(local, view);
                        scenePropPrims += QueueModel(propModel, propVerts, frame, matrix, 0xFF, ref drawOrder);
                        queued = true;
                        // gDrawCellWindowModels.c:236-237: assign or refresh positional voice when node +0x57 != 0.
                        if (prop is SceneProp voiced && voiced.Voice != 0)
                            AssignSceneSoundVoice(voiced, frame, propBasis);
                    }
                }
                if (queued) drawnProps++;
                if (prop is SceneProp considered)
                    _sceneNodePasses.Add(new SceneNodePass(considered.Id, considered.ModelId, queued, sin, cos, frame, band, cellMask));
            }
        }
        ScenePropPrimitives = scenePropPrims;
        VisibleSceneProps = visibleProps;
        DrawnSceneProps = drawnProps;

        // Type-12 placed props are entities, not scene nodes: gLoadActorChunk's default path spawns
        // them through gSpawnQueuedEntityAndGetId (gLoadActorChunk.c:105-146) and the per-view gather
        // decides whether the region pass sees them at all. gBuildSingleViewObjectGrid.c:136-190
        // (and the view-0 half of gBuildDualViewObjectListsAndGrid.c:129-193) clamps the point of the
        // prop's disc nearest the view anchor (D_800A3190, `px`/`pz` of :131-145) into the 5x5 block
        // (`(pz >> 17) - originZ`, `(px >> 17) - originX`) and admits it only when that point's own
        // sub-cell bit `15 - (((pz >> 15) & 3) * 4 + ((px >> 15) & 3))` is set in the cell word; view 1
        // of the dual-view gather appends as soon as the cell word is non-zero (item 5 of its doc).
        // gRunRegionObjectPass then sends message 3 to every listed entity (80062EB8.c:66-74) and the
        // base handler submits the model unless obj+0x24 carries 0x20 (8002AD58.c:83-87 ->
        // gSubmitModelWithUvOffset, func_8002ACB4). The scene-node pass above is the type-0x60 path of
        // gDrawCellWindowModels and no longer stands in for this class.
        int placedPropPrims = 0;
        int visiblePlacedProps = 0;
        int drawnPlacedProps = 0;
        _placedPropPasses.Clear();
        if (ObjectRegistry.PlacedProps.Count > 0)
        {
            var viewAnchors = ViewGroundAnchors();
            var anchor = viewAnchors.Count > pass.Player ? viewAnchors[pass.Player] : viewAnchors[0];
            bool subcellRule = pass.PlayerCount == 1 || pass.Player == 0;
            var placedBasis = new int[9];
            foreach (var placed in ObjectRegistry.PlacedProps)
            {
                // :128-129: the gather skips an entity whose id word is not positive.
                if (placed.Id <= 0) continue;
                // 8002AD58.c:83-87: the message-3 arm answers 0 without a model submit.
                if ((placed.ObjectFlags & 0x20) != 0) continue;
                var (centre, radius) = placed.ViewDisc;
                // :131-145: when the axis distance to the anchor exceeds the radius the point moves one
                // radius towards the anchor, otherwise the coordinate becomes the anchor itself.
                int dx = centre.X - anchor.X;
                int dz = centre.Z - anchor.Z;
                int px = dx > radius ? centre.X - radius : dx < -radius ? centre.X + radius : anchor.X;
                int pz = dz > radius ? centre.Z - radius : dz < -radius ? centre.Z + radius : anchor.Z;
                int row = (px >> 17) - originX;
                int column = (pz >> 17) - originZ;
                bool inWindow = (uint)row < 5 && (uint)column < 5;
                ushort cellMask = inWindow ? (ushort)window[row * 5 + column].Mask : (ushort)0;
                ushort subcell = (ushort)(0x8000 >> ((((pz >> 15) & 3) << 2) + ((px >> 15) & 3)));
                bool subcellHit = (cellMask & subcell) != 0;
                bool admitted = subcellRule ? subcellHit : cellMask != 0;
                if (!admitted)
                {
                    _placedPropPasses.Add(new PlacedPropPass(placed.Id, inWindow, subcellHit, cellMask, false));
                    continue;
                }
                visiblePlacedProps++;
                bool queued = false;
                if (_modelsById.TryGetValue(placed.ModelId, out var placedModel)
                    && placedModel.Vertices.TryGetValue(1, out var placedVerts) && placedVerts.Count > 0)
                {
                    placed.Basis(placedBasis);
                    var local = new Gte.Mat(placedBasis,
                        ((placed.X - origin.X) >> 4) << 4,
                        ((placed.Y - origin.Y) >> 4) << 4,
                        ((placed.Z - origin.Z) >> 4) << 4);
                    var matrix = ScriptRender.Compose(local, view);
                    placedPropPrims += QueueModel(placedModel, placedVerts, 0, matrix, 0xFF, ref drawOrder);
                    queued = true;
                }
                if (queued) drawnPlacedProps++;
                _placedPropPasses.Add(new PlacedPropPass(placed.Id, inWindow, subcellHit, cellMask, queued));
            }
        }
        PlacedPropPrimitives = placedPropPrims;
        VisiblePlacedProps = visiblePlacedProps;
        DrawnPlacedProps = drawnPlacedProps;

        // The walker: mech-local parts composed with the view, the same path as WireframeScene.
        int mechFaces = 0;
        var bodyView = view;
        // Player 1's mech in model units from the pass origin: zero in the solo pass and in player
        // 1's own split pass, P1 - P2 in player 2's pass, where retail draws player 1 as one more
        // entity of the view.
        int mx = (MechWorld.X - origin.X) >> 4, my = (MechWorld.Y - origin.Y) >> 4, mz = (MechWorld.Z - origin.Z) >> 4;
        bool mechOffset = (mx | my | mz) != 0;
        if (!_poseHeading.HasValue && _animateWalker && _walker is { Angle: not 0 } walker)
        {
            var (sin, cos) = MechMath.SinCos(walker.Angle);
            var heading = new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, mx << 4, my << 4, mz << 4);
            bodyView = ScriptRender.Compose(heading, view);
        }
        else if (mechOffset)
        {
            bodyView = ScriptRender.Compose(new Gte.Mat(IdentityRotation, mx << 4, my << 4, mz << 4), view);
        }
        // Both players are entities of the same region pass, so a split pass draws the other player's
        // mech too and only the mech it does not view can be hidden: player 1's pass sets +0x24 bit
        // 0x20 on player 2 while player 2's info +0x324 > 0 (gRunSessionFrame.c:239-243) and player
        // 2's pass sets it on player 1 the same way (:278-282); gEntityBaseHandler.c:83-87 skips the
        // draw of an entity carrying that bit. The solo frame is another function and sets it on
        // nobody.
        bool hidesSecond = pass.PlayerCount != 1 && pass.Player == 0 && _secondPlayerUnit is { DamageTimer324: > 0 };
        bool hidesFirst = pass.PlayerCount != 1 && pass.Player == 1 && _playerUnit is { DamageTimer324: > 0 };
        // gRetirePlayerUnit.c:110-111 sets 0x800000 on the dead player, which hides the corpse in the
        // retail submit pass: the body is not drawn while the player unit waits out its respawn
        // countdown, and comes back with the respawn. DrawMech stays the host's own visibility flag.
        int mechPartIndex = 0;
        bool drewFirst = DrawMech && _playerUnit is not { Dead: true } && !hidesFirst;
        foreach (var part in drewFirst ? _parts : Array.Empty<PlayerPart>())
        {
            int partIndex = mechPartIndex++;
            // A model without the requested frame chunk is left out of the frame.
            if (!part.Model.Vertices.TryGetValue(part.Model.IsScripted ? 1 : part.Frame + 1, out var partVerts)) continue;
            var composed = partIndex == 1 && _respawnCompanion[0] is { } pose
                ? RespawnCompanionView(pose, origin, view)
                : ScriptRender.Compose(part.Matrix, bodyView);
            mechFaces += QueueModel(part.Model, partVerts, part.Frame, composed, part.Mask, ref drawOrder);
        }
        MechFaces = mechFaces;
        // gDrawGlowDiscEffect.c:316: the player draw handler ends with gEmitObjectBeamSegment
        // (func_800596C4), which reads the control +0x2FC word the type-0x0A branch of
        // gBeamPartUpdate stored on the firing frame (gBeamPartUpdate.c:407-408) and emits the
        // gDrawBeamQuad segment from the firing arm instance. A mech this pass does not draw gets
        // no draw handler, so no segment either.
        PlayerBeamSegmentQuads = drewFirst ? QueuePlayerBeamSegment(_weapons, view, ref drawOrder) : 0;

        // Player 2's mech: the other entity of the same region pass, drawn at its own world position
        // and heading. Zero offset and heading in its own pass, P2 - P1 and its own heading in player
        // 1's pass, where retail draws it as one more entity of that view.
        int otherMechFaces = 0;
        _passOtherMechParts = Array.Empty<PlayerPart>();
        if (pass.PlayerCount != 1 && !hidesSecond && _secondPlayer is { } secondPlayer
            && _secondPlayerUnit is not { Dead: true })
        {
            var secondParts = SecondPlayerParts(secondPlayer);
            int sx = (secondPlayer.X - origin.X) >> 4, sy = (secondPlayer.Y - origin.Y) >> 4,
                sz = (secondPlayer.Z - origin.Z) >> 4;
            var secondView = view;
            if (_animateWalker && secondPlayer.Angle != 0)
            {
                var (sin, cos) = MechMath.SinCos(secondPlayer.Angle);
                var heading = new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos },
                    sx << 4, sy << 4, sz << 4);
                secondView = ScriptRender.Compose(heading, view);
            }
            else if ((sx | sy | sz) != 0)
            {
                secondView = ScriptRender.Compose(new Gte.Mat(IdentityRotation, sx << 4, sy << 4, sz << 4), view);
            }
            var drawnSecond = new List<PlayerPart>();
            int secondPartIndex = 0;
            foreach (var part in secondParts)
            {
                int partIndex = secondPartIndex++;
                if (!part.Model.Vertices.TryGetValue(part.Model.IsScripted ? 1 : part.Frame + 1, out var partVerts)) continue;
                var composed = partIndex == 1 && _respawnCompanion[1] is { } pose
                    ? RespawnCompanionView(pose, origin, view)
                    : ScriptRender.Compose(part.Matrix, secondView);
                otherMechFaces += QueueModel(part.Model, partVerts, part.Frame, composed, part.Mask, ref drawOrder);
                drawnSecond.Add(part with { Matrix = composed });
            }
            _passOtherMechParts = drawnSecond;
            // The second player's own draw handler reaches gEmitObjectBeamSegment the same way
            // (gDrawGlowDiscEffect.c:316) in every pass that draws its mech.
            PlayerBeamSegmentQuads += QueuePlayerBeamSegment(_secondWeapons, view, ref drawOrder);
        }
        _passOtherMechFaces = otherMechFaces;

        // Live projectiles, after the walker so they sort into the same painter's-order list and end
        // up behind or in front of the terrain and the mech by their own depth. Both players' shots
        // are entries of the one list D_800A8F90, so every view draws both.
        QueueShotModels(_weapons, view, ref drawOrder);
        QueueShotModels(_secondWeapons, view, ref drawOrder);

        // Live beam geometry (gBeamPartUpdate.c:389-422): ribbons, tracers and chain arcs queued as
        // flat quads into the same painter's-order list, so they sort with the scene instead of the
        // old post-sort 1px line pass.
        BeamQuadPrimitives = QueueBeamGeometry(_weapons, view, ref drawOrder)
            + QueueBeamGeometry(_secondWeapons, view, ref drawOrder);

        // Enemy direct and kind-7 lob shots in flight (func_8005E47C / func_8005E9E4): the bolt
        // models the attack definition's +0x20 aRSL entry resolves to, flown by LevelEnemyFire.Tick.
        EnemyShotPrimitives = QueueEnemyShots(view, ref drawOrder) + QueueEnemyLobShots(view, ref drawOrder);

        // Weapon pickups lying on the map (func_8002FA20). Same pipeline as the shots: local offset
        // from the mech origin, no rotation, sorted into the shared list by depth.
        // One model at one position per live pickup: a record whose ModelId names no mission model
        // (WeaponPickups.NoModel, i.e. no aRSL Cobj entry) adds no model, like the null instance
        // func_8002ACB4:60-62 skips, and is still listed so the count stays one entry per pickup.
        _drawnPickupPlacements.Clear();
        int pickupPrims = 0;
        if ((_renderingPickupField ?? _pickups) is { RemainingCount: > 0 } pickups)
        {
            foreach (var item in pickups.Items)
            {
                if (item.Collected) continue;
                _modelsById.TryGetValue(item.ModelId, out var model);
                List<Vertex>? frame = null;
                if (model is not null && (!model.Vertices.TryGetValue(1, out frame) || frame.Count == 0))
                    model = null;

                _drawnPickupPlacements.Add(new PlacedPickup(model, item.X, item.Y, item.Z));
                if (model is null || frame is null) continue;
                var pickupMatrix = PickupMatrix(item, view);
                ushort pickupUvOffset = _pickupEntities.TryGetValue(item, out var pickupEntity) ? pickupEntity.ModelUvOffset : (ushort)0;
                pickupPrims += QueueModel(model, frame, 0, pickupMatrix, 0xFF, ref drawOrder, pickupUvOffset);
            }
        }
        PickupPrimitives = pickupPrims;
        QueueTerrainSigns(view, ref drawOrder);

        // Outposts (type 0x24): the record's own model and the child gInitObjectFromDef spawns from the
        // second aRSL model (8002C584.c:286-295). The child draws at its own position with the tACT
        // +0x46 yaw (gInitType11Entity.c:170-180); the outpost itself sits on that child's part-0
        // vertex with the heading matrix of tACT +0x38 (gInitObjectFromDef.c:385-386, :364-369).
        // Parent (gHandleLinkedPropEntity -> gEntityBaseHandler) and child
        // (gHandleType11EntityMessages -> gEntityBaseHandler) both draw through
        // gSubmitModelWithUvOffset (func_8002ACB4).
        if (_objectives is { } objectives)
        {
            foreach (var objective in objectives.Objectives)
            {
                _modelsById.TryGetValue(objective.ChildModelId, out var childModel);
                if (childModel is not null
                    && (!childModel.Vertices.TryGetValue(1, out var childFrame) || childFrame.Count == 0))
                    childModel = null;
                var (childPose, parentPose) = objective.SpawnPoses(childModel);
                if (_modelsById.TryGetValue(objective.ModelId, out var model)
                    && model.Vertices.TryGetValue(1, out var verts) && verts.Count > 0)
                    QueueModel(model, verts, 0,
                        PlacedMatrix(parentPose.Tx, parentPose.Ty, parentPose.Tz, view, parentPose.W),
                        0xFF, ref drawOrder, objective.ModelUvOffset);
                if (childModel is not null && childModel.Vertices.TryGetValue(1, out var childVerts))
                    QueueModel(childModel, childVerts, 0,
                        PlacedMatrix(childPose.Tx, childPose.Ty, childPose.Tz, view, childPose.W),
                        0xFF, ref drawOrder, objective.ChildPart?.ModelUvOffset ?? objective.ModelUvOffset);
            }
        }

        // Sky Captain: its record model placed with the body basis (+0x2C rows) at +0x50. First light;
        // the row/column convention of the basis against the GTE matrix is not verified yet.
        int skyCaptain = 0;
        if (_skyCaptain is { Visible: true } sky && _modelsById.TryGetValue(sky.ModelId, out var skyModel))
        {
            var body = sky.Drone!.Body;
            // 800324E0.c:163-164 advances +0x120 and hands +0x12C to gSetModelFrame.
            int skyFrame = Math.Max(0, (int)(body.Animation?.Frame ?? 0));
            if (skyModel.Vertices.TryGetValue(skyFrame + 1, out var skyVerts) && skyVerts.Count > 0)
            {
                var r = body.BasisRows;
                var local = new Gte.Mat(new[] { r[0][0], r[0][1], r[0][2], r[1][0], r[1][1], r[1][2], r[2][0], r[2][1], r[2][2] },
                    ((body.Pos[0] - origin.X) >> 4) << 4, ((body.Pos[1] - origin.Y) >> 4) << 4,
                    ((body.Pos[2] - origin.Z) >> 4) << 4);
                var matrix = ScriptRender.Compose(local, view);
                skyCaptain += QueueModel(skyModel, skyVerts, skyFrame, matrix, 0xFF, ref drawOrder, sky.Target?.ModelUvOffset ?? 0);
            }
        }

        // Type-10 elevators placed in ObjectRegistry (func_80041488: yaw basis from source +0x36 at
        // current height +0x54).
        int elevatorPrims = 0;
        if (ObjectRegistry.Elevators.Count > 0)
        {
            var liftBasis = new int[9];
            foreach (var lift in ObjectRegistry.Elevators)
            {
                int modelId = lift.Record.Model();
                if (!_modelsById.TryGetValue(modelId, out var model)
                    || !model.Vertices.TryGetValue(1, out var verts) || verts.Count == 0) continue;
                MechWalker.RotationMatrix(lift.Angle, 0, 0, liftBasis);
                var local = new Gte.Mat(liftBasis,
                    ((lift.X - origin.X) >> 4) << 4,
                    ((lift.Y - origin.Y) >> 4) << 4,
                    ((lift.Z - origin.Z) >> 4) << 4);
                var matrix = ScriptRender.Compose(local, view);
                elevatorPrims += QueueModel(model, verts, 0, matrix, 0xFF, ref drawOrder, lift.ModelUvOffset);
            }
        }
        ElevatorPrimitives = elevatorPrims;

        // Built units (retired opt-in port extension beyond retail): tanks and aircraft spawned from
        // DroneStrategy build-order counters, drawn with their mission Cobj model along heading.
        int builtUnits = 0;
        if (_skyCaptain is { EnableBuildOrderSpawner: true, BuiltUnits.Count: > 0 } builtSky)
        {
            foreach (var unit in builtSky.BuiltUnits)
            {
                if (!_modelsById.TryGetValue(unit.ModelId, out var model)
                    || !model.Vertices.TryGetValue(1, out var verts) || verts.Count == 0) continue;
                var local = new Gte.Mat(new[]
                {
                    unit.DirZ, 0, -unit.DirX,
                    0, 0x10000, 0,
                    unit.DirX, 0, unit.DirZ,
                }, ((unit.X - origin.X) >> 4) << 4, ((unit.Y - origin.Y) >> 4) << 4,
                    ((unit.Z - origin.Z) >> 4) << 4);
                var matrix = ScriptRender.Compose(local, view);
                builtUnits += QueueModel(model, verts, 0, matrix, 0xFF, ref drawOrder);
            }
        }
        BuiltUnitPrimitives = builtUnits;

        // Draw Csac units from the live entity list, not the spawner's bookkeeping list.
        // 8006125C.c:74-76 adds them through gSpawnTargetableEntityId. Retirement clears the
        // runtime id (8004D958.c:59) before the sweep unlinks the unit (8004D598.c:55-64).
        // The world holds specialized outpost entities, not their spawner wrappers; the objective
        // pass above draws them. Rail units and flyers carry their heading in the mover (+0x140
        // direction / +0x78 flight vector), so the model is placed with that basis.
        int spawnedUnits = 0;
        if (_entities is { Units.Count: > 0 } entities)
        {
            foreach (var entity in entities.Units)
            {
                if (entity is not SpawnedCsacUnit unit || unit.RuntimeId == 0) continue;
                // Type-0x10 pickups are drawn through the _pickups pass above (ground-snapped by
                // func_8002FA20), never a second time as a generic Csac unit.
                if (unit.EntityType == WeaponPickups.PlacementPayloadType) continue;
                if (unit.LinkedBase is { } baseEntity && baseEntity.RuntimeId > 0 && (baseEntity.Flags & 0x20) == 0)
                {
                    // The type-11 base is the unit's own D_8009FA40 neighbour, spawned at obj +0x104
                    // (gInitObjectFromDef.c:280-301) and drawn through gHandleType11EntityMessages ->
                    // gEntityBaseHandler case 3 (gEntityBaseHandler.c:83-87) at its own
                    // gInitType11Entity placement with the frame gSetModelFrame commits on message 6
                    // (gInitType11Entity.c:171-186); the base of a static model stays on frame 0.
                    int baseFrame = Math.Max(0, (int)(baseEntity.Animation?.Frame ?? 0));
                    if (baseEntity.Model.Vertices.TryGetValue(baseEntity.Model.IsScripted ? 1 : baseFrame + 1,
                            out var baseVerts) && baseVerts.Count > 0)
                    {
                        var baseMatrix = PlacedMatrix(baseEntity.X, baseEntity.Y, baseEntity.Z, view, baseEntity.Basis);
                        // The base is spawned from the same tACT record (gInitObjectFromDef.c:285,
                        // def.state = st), so gInitEntityBase seeds its +0x92/+0x93 with the same
                        // +0x22/+0x23 bytes (8002A5F4.c:116-117) the unit carries.
                        spawnedUnits += QueueModel(baseEntity.Model, baseVerts, baseFrame, baseMatrix, 0xFF,
                            ref drawOrder, baseEntity.ModelUvOffset);
                    }
                }
                // gSetModelFrame(instance, o->unk12C) picks the tracked frame (800382B4.c:282-283);
                // frame n is vertex mega-block n + 1 of the 3DBB record.
                int frame = Math.Max(0, (int)(unit.Animation?.Frame ?? 0));
                if (_modelsById.TryGetValue(unit.ModelId, out var model)
                    && model.Vertices.TryGetValue(model.IsScripted ? 1 : frame + 1, out var verts) && verts.Count > 0)
                {
                    var matrix = UnitMatrix(unit, view);
                    spawnedUnits += QueueModel(model, verts, frame, matrix, 0xFF, ref drawOrder, unit.ModelUvOffset);
                }
                // The type-28 parent pass of gHandleType28Entity.c:76-88 (message 3): after the
                // parent, every present child is drawn in slot order through gEntityBaseHandler at
                // its own part transform - the kind-0x15 child's own message-3 arm returns 0
                // without drawing (gHandleMountedPartMsg.c:76-78). The parent's flags & 0x20 gate
                // (:77) skips the children with the parent, and gEntityBaseHandler.c:83-87 gates
                // each child's submission on the child's own flags & 0x20.
                if (unit.EntityType == BuildOrderSpawner.HeavyTankEntityType && (unit.Flags & 0x20) == 0)
                {
                    foreach (var childEntity in unit.Children)
                    {
                        if (childEntity is not MountedCarrierChildEntity child || child.RuntimeId == 0 ||
                            (child.Flags & 0x20) != 0 || child.Part.Model is not { } childModel) continue;
                        var part = child.Part;
                        int partFrame = Math.Max(0, part.Frame);
                        if (childModel.Vertices.TryGetValue(childModel.IsScripted ? 1 : partFrame + 1, out var partVerts) && partVerts.Count > 0)
                            spawnedUnits += QueueModel(childModel, partVerts, partFrame,
                                PlacedMatrix(part.Position.X, part.Position.Y, part.Position.Z, view, part.Basis),
                                0xFF, ref drawOrder, (ushort)(child.Uv92 | (child.Uv93 << 8)));
                    }
                }
            }
        }
        SpawnedUnitPrimitives = spawnedUnits;

        // Cact linked props (kinds 6/8/30/33/36, CactLinkedPropLoader) live in the same
        // D_8009FA40 list retail draws entity by entity: the prop's obj +0x28 model at its
        // +0x2C matrix with the tracked frame (gSetModelFrame, 800382B4.c:282-283), the type-11
        // base entity spawned at +0x104 for kinds 8/33/36 (gInitObjectFromDef.c:297, drawn through
        // gHandleType11EntityMessages -> gEntityBaseHandler case 3, gEntityBaseHandler.c:83-87), and
        // the second type-6 child entity spawned at +0x100 for kind 33 (:303-325). Counted apart
        // from SpawnedUnitPrimitives, which stays the Csac units' count.
        int cactProps = 0;
        foreach (var entity in _entities?.Units ?? Enumerable.Empty<LiveEntity>())
        {
            if (entity is LinkedPropBaseEntity baseEntity)
            {
                if (baseEntity.RuntimeId == 0 || (baseEntity.Flags & 0x20) != 0) continue;
                // Same record as the prop (gInitObjectFromDef.c:285, def.state = st), hence the same
                // +0x92/+0x93 seed (8002A5F4.c:116-117); drawn at its own gInitType11Entity
                // placement (gInitType11Entity.c:171-180) with the frame gSetModelFrame commits
                // (:186 -> obj +0x70), which the message-6 step of gHandleType11EntityMessages
                // advances from the base's own track (8002DEA8.c:91-96).
                int baseFrame = Math.Max(0, (int)(baseEntity.Animation?.Frame ?? 0));
                if (baseEntity.Model.Vertices.TryGetValue(baseFrame + 1, out var baseVerts)
                    && baseVerts.Count > 0)
                    cactProps += QueueModel(baseEntity.Model, baseVerts, baseFrame,
                        PlacedMatrix(baseEntity.X, baseEntity.Y, baseEntity.Z, view, baseEntity.Basis),
                        0xFF, ref drawOrder, baseEntity.ModelUvOffset);
                continue;
            }
            if (entity is not CactLinkedPropBase prop || prop.RuntimeId == 0) continue;
            if (prop.Model is { } model)
            {
                int frame = Math.Max(0, (int)(prop.Animation?.Frame ?? 0));
                if (model.Vertices.TryGetValue(model.IsScripted ? 1 : frame + 1, out var verts) && verts.Count > 0)
                    cactProps += QueueModel(model, verts, frame, PlacedMatrix(prop.X, prop.Y, prop.Z, view, prop.Placement.Pose.W), 0xFF, ref drawOrder, prop.ModelUvOffset);
            }
        }
        CactLinkedPropPrimitives = cactProps;

        // Animated Cact type-11 actors (gHandleType11EntityMessages -> gEntityBaseHandler case 3,
        // gEntityBaseHandler.c:83-87): drawn at their gInitType11Entity placement with the tracked
        // frame unless flag 0x20 is set.
        int cactType11 = 0;
        foreach (var entity in _entities?.Units ?? Enumerable.Empty<LiveEntity>())
        {
            if (entity is not CactType11Entity actor || actor.RuntimeId == 0 || (actor.Flags & 0x20) != 0) continue;
            int frame = Math.Max(0, (int)actor.Animation.Frame);
            if (actor.Model.Vertices.TryGetValue(actor.Model.IsScripted ? 1 : frame + 1, out var verts) && verts.Count > 0)
                cactType11 += QueueModel(actor.Model, verts, frame, PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis), 0xFF, ref drawOrder, actor.ModelUvOffset);
        }
        CactType11Primitives = cactType11;

        // Class-5 Cact actors (types 5/20/26/28, CactClassFiveLoader) are entities of D_800A8F90 like the
        // arms above: the region pass sends message 3 (80062EB8.c:66-74), gEntityBaseHandler answers it
        // with gSubmitModelWithUvOffset(object, 1) unless obj+0x24 carries 0x20 (8002AD58.c:83-87,
        // gSubmitModelWithUvOffset.c:58-69: the instance at obj+0x28, the +0x92/+0x93 range bytes and
        // the frame gSetModelFrame committed on the tick, 800382B4.c:282-283). The model sits at the
        // obj+0x2C matrix the message-2 arm oriented (gOrientEntityBasis, 80037EB4.c:74-104), i.e. the
        // entity's own basis at obj+0x50. The gather admission is not modelled here, exactly like the
        // Csac, linked-prop and type-11 arms beside it.
        int cactClassFive = 0;
        foreach (var entity in _entities?.Units ?? Enumerable.Empty<LiveEntity>())
        {
            if (entity is not CactClassFiveEntity actor || actor.RuntimeId == 0 || (actor.Flags & 0x20) != 0)
                continue;
            if (actor.Model is { } model)
            {
                int frame = Math.Max(0, (int)(actor.Animation?.Frame ?? 0));
                if (model.Vertices.TryGetValue(model.IsScripted ? 1 : frame + 1, out var verts) && verts.Count > 0)
                    cactClassFive += QueueModel(model, verts, frame, PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis),
                        0xFF, ref drawOrder, actor.ModelUvOffset);
            }
            // gHandleMountedTurretCarrierMessages.c:66-73 (type 20) and gHandleType28Entity.c:63-75
            // (type 28) draw every present child from the parent pass; the kind-0x15 child's own
            // message-3 arm returns 0 without drawing (gHandleMountedPartMsg.c:71-73).
            foreach (var childEntity in actor.Children)
            {
                if (childEntity is not MountedCarrierChildEntity child || child.RuntimeId == 0 ||
                    child.Part.Model is not { } childModel) continue;
                var part = child.Part;
                int partFrame = Math.Max(0, part.Frame);
                if (childModel.Vertices.TryGetValue(childModel.IsScripted ? 1 : partFrame + 1, out var partVerts) && partVerts.Count > 0)
                    cactClassFive += QueueModel(childModel, partVerts, partFrame,
                        PlacedMatrix(part.Position.X, part.Position.Y, part.Position.Z, view, part.Basis),
                        0xFF, ref drawOrder, (ushort)(child.Uv92 | (child.Uv93 << 8)));
            }
        }
        CactClassFivePrimitives = cactClassFive;

        // Type-32 resupply pads (handler func_80030960, ResupplyActorEntity): message 3 of
        // gHandleResupplyEntity.c:87-96. The fallback of :100 submits the pad's own obj+0x28 model
        // through gSubmitModelWithUvOffset(object, 1) (asm/us/main.s:32267-32272 -> gSubmitModelWithUvOffset.c:69),
        // i.e. at the obj+0x2C basis func_800302E8:167 built, with the frame the main track commits
        // and the +0x92/+0x93 range bytes. In states 2 and 5 only, the arm also submits the second
        // instance at obj+0xD4 (:88): the model func_800302E8:151-158 bound, at the spin matrix of
        // :205 (obj+0xD8) and the frame gSetModelFrame wrote from obj+0x12C (:198), placed on the
        // part-0 point of gInitTerrainEntity.c:178 (obj+0xFC = the instance's position word). The
        // value 1 the base handler passes is the part mask of gDrawModelInstanceParts.c:124-137, so
        // both submissions draw part group 0 only. Bit 0x20 of obj+0x24 answers the message without
        // either submission (:89, 8002AD58.c:83-87). The flag word of :91-95 - bit 0x2000000, the
        // darkened part mode of gDrawModelInstanceParts.c:73-81 - has no input in the port's face
        // walk (resupply-binding residual).
        int resupplyPads = 0;
        _drawnResupplyModels.Clear();
        foreach (var entity in _entities?.Units ?? Enumerable.Empty<LiveEntity>())
        {
            if (entity is not ResupplyActorEntity pad || pad.RuntimeId == 0 || (pad.Flags & 0x20) != 0)
                continue;
            int padFrame = Math.Max(0, (int)pad.Animation.Frame);
            if (pad.Model.Vertices.TryGetValue(pad.Model.IsScripted ? 1 : padFrame + 1, out var padVerts)
                && padVerts.Count > 0)
            {
                var padMatrix = PlacedMatrix(pad.X, pad.Y, pad.Z, view, pad.Basis);
                resupplyPads += QueueModel(pad.Model, padVerts, padFrame, padMatrix,
                    ResupplyPadPartMask, ref drawOrder, pad.ModelUvOffset);
                _drawnResupplyModels.Add(new PlacedResupplyModel(pad.RecordId, pad.Model, padFrame, padMatrix,
                    false));
            }
            if (!pad.DrawsSecondInstance || pad.SecondModel is not { } second
                || pad.SecondPosition is not { } point)
                continue;
            int secondFrame = Math.Max(0, (int)pad.SecondFrame);
            if (second.Vertices.TryGetValue(second.IsScripted ? 1 : secondFrame + 1, out var secondVerts)
                && secondVerts.Count > 0)
            {
                var instanceMatrix = PlacedMatrix(point.X, point.Y, point.Z, view, pad.Matrix);
                resupplyPads += QueueModel(second, secondVerts, secondFrame, instanceMatrix,
                    ResupplyPadPartMask, ref drawOrder);
                _drawnResupplyModels.Add(new PlacedResupplyModel(pad.RecordId, second, secondFrame,
                    instanceMatrix, true));
            }
        }
        ResupplyPadPrimitives = resupplyPads;

        // Painter's order, far first, stable for equal keys (submission order). Passes run in the
        // exact retail gRunViewScenePasses.c:90-94 order: bucket 4 (kind-0x5A debris fragments),
        // bucket 2 (attached models/domes), bucket 3 (point tiles), bucket 1 (kind-0x59 glow
        // discs/ray bursts), bucket 5 (ribbons).
        DebrisFragmentFaces = QueueDebrisFragments(view, ref drawOrder);
        int enemyMuzzlePrimitives = QueueEnemyMuzzleEffects(view, ref drawOrder);
        PeriodicParticleTiles = QueuePeriodicParticles(view, ref drawOrder);
        GlowNodeTriangles = QueueGlowNodes(view, ref drawOrder);
        int emitterQuads = QueueWeaponRibbonEmitters(view, ref drawOrder);
        SortDrawQueue();
        foreach (var item in _drawQueue)
        {
            if (item.Packet is { } packet) DrawPacket(packet);
            else if (item.PointTile) DrawPointTile(item);
            else if (item.BeamQuad) FlatFace(item.Face, item.BeamColour);
            else DrawModelFace(item.Face, item.Model!);
        }

        // Player secondary/muzzle/impact effect spawns (gSpawnTypeAtOwner, gWeaponFireDispatch.c:287-297
        // and gBeamPartUpdate.c:424-437) sit on top like the enemy muzzle effects; the beams' own
        // ribbon/tracer geometry was queued into the sorted pass above.
        WeaponEffectLines = emitterQuads + DrawWeaponEffectMarkers(view);
        // The retirement effects of a dead player (func_80058C3C, gRetirePlayerUnit.c:97) sit on top
        // like the weapon effect markers.
        DeathEffectLines = DrawPlayerDeathEffects(view);
        // Enemy bolt lines and the unported muzzle kinds retain their overlay markers.
        EnemyShotLines = DrawEnemyShotLines(view);
        EnemyMuzzleEffectLines = enemyMuzzlePrimitives + DrawEnemyMuzzleMarkers(view);
        // Sky Captain marker (basis axes at the body), on top like the beams so it is always visible.
        var markers = _skyCaptain?.MarkerSegments();
        for (int m = 0; markers is not null && m < markers.Count; m++)
        {
            var (a, b) = markers[m];
            var pa = ProjectWorld(a.X, a.Y, a.Z, view);
            var pb = ProjectWorld(b.X, b.Y, b.Z, view);
            if (pa is null || pb is null) continue;
            Line(pa.Value.X, pa.Value.Y, pb.Value.X, pb.Value.Y, new byte[] { 0xFF, 0x40, 0x40 });
            skyCaptain++;
        }
        SkyCaptainPrimitives = skyCaptain;
        PadMarkerLines = ShowPadMarkers ? PadMarkers(view) : 0;
        return _drawQueue.Count;
    }

    /// <summary>
    /// Draws the player-usable purchase and outpost-claim pads as ground outlines on top of the frame
    /// and returns the number of lines drawn. Viewer presentation, not retail: a pad is an invisible
    /// trigger volume in the C (80031C74.c, 8002F8B8.c) and the visible pad is map geometry, so the
    /// outline shows the pad's extent box; the type-14 trigger gate itself is the collision-grid
    /// pair test with its gTestPartPairHit narrow phase (<see cref="EntityPairCollision.ReachesPartTest"/>
    /// and <see cref="EntityPairCollision.PartHitMask"/>, the pad-pair boundary check), not this box.
    /// Type-95 map zones are a green rectangle; type-14 attachment pads a yellow rectangle with both
    /// diagonals, grey while flag 0x10 disables them (8003151C.c:106). Retired attachments and
    /// one-shot map zones that were freed (80031DE8.c:176-184) are no longer drawn.
    /// </summary>
    /// <remarks>
    /// Three viewer-usability rules derived from rendered inspection on CONFT.MIS:
    /// (1) Draw at the snapped trigger centre: raw tACT Y places raised outpost markers below the
    /// floor (18 of 54 pads in CONFT.MIS have a nonzero snapped height).
    /// (2) Non-walker type-95 zones (<c>Flags &amp; 4 == 0</c>, 26-28 per PA map) are huge base-perimeter
    /// intrusion boxes (98304 x 163840) and Csac scoring zones rather than player buy pads; skipping
    /// them keeps the 4 type-95 and 24 type-14 walker pads readable without lines slicing through walls.
    /// (3) The viewer omits pads outside a <c>0x38000</c> box per axis to keep un-depth-tested
    /// lines off distant rooftops. The cutoff borrows the initial range of the retail active-entity
    /// list (8004DF28.c:101,142), not its octagonal distance, overflow adjustment, or drawing rules.
    /// </remarks>
    /// <param name="view">View matrix of the frame.</param>
    private int PadMarkers(Gte.Mat view)
    {
        if (_purchasePads is not { Pads.Count: > 0 } pads) return 0;
        const int maxPadDist = 0x38000;
        int lines = 0;
        foreach (var pad in pads.Pads)
        {
            if (!pad.RequiresWalkerMode) continue;
            if (pad.IsRetired) continue;
            bool mapZone = pad.Kind == PurchasePadKind.MapZone;
            if (mapZone && (pad.Flags & 2) == 0 && pad.Released) continue;
            var origin = Pass.Origin;
            if (Math.Abs(pad.WorldX - origin.X) >= maxPadDist || Math.Abs(pad.WorldZ - origin.Z) >= maxPadDist)
                continue;
            byte[] colour = mapZone ? PadZoneColour : pad.IsEnabled ? PadAttachmentColour : PadDisabledColour;
            int y = pad.WorldY;
            int x0 = pad.WorldX - pad.ExtentX, x1 = pad.WorldX + pad.ExtentX;
            int z0 = pad.WorldZ - pad.ExtentZ, z1 = pad.WorldZ + pad.ExtentZ;
            var c00 = ProjectWorld(x0, y, z0, view);
            var c10 = ProjectWorld(x1, y, z0, view);
            var c11 = ProjectWorld(x1, y, z1, view);
            var c01 = ProjectWorld(x0, y, z1, view);
            lines += PadLine(c00, c10, colour) + PadLine(c10, c11, colour)
                + PadLine(c11, c01, colour) + PadLine(c01, c00, colour);
            if (!mapZone) lines += PadLine(c00, c11, colour) + PadLine(c10, c01, colour);
        }
        return lines;
    }

    private static readonly byte[] PadZoneColour = { 0x40, 0xFF, 0x40 };
    private static readonly byte[] PadAttachmentColour = { 0xFF, 0xD0, 0x20 };
    private static readonly byte[] PadDisabledColour = { 0x80, 0x80, 0x80 };

    private int PadLine((int X, int Y)? a, (int X, int Y)? b, byte[] colour)
    {
        if (a is null || b is null) return 0;
        Line(a.Value.X, a.Value.Y, b.Value.X, b.Value.Y, colour);
        return 1;
    }

    /// <summary>
    /// Painter's order, far first, ties in submission order. Equivalent to the former
    /// <c>OrderByDescending(key).ThenBy(index)</c>, but without the two LINQ passes and their lists;
    /// <see cref="DrawItem.Order"/> is unique, so the comparison is a total order.
    /// </summary>
    private static int DrawOrder(DrawItem a, DrawItem b)
    {
        int byKey = b.Key.CompareTo(a.Key);
        return byKey != 0 ? byKey : a.Order.CompareTo(b.Order);
    }

    private long[] _sortKeys = Array.Empty<long>();
    private int[] _sortIndices = Array.Empty<int>();
    private DrawItem[] _sortItems = Array.Empty<DrawItem>();

    /// <summary>
    /// Sorts <see cref="_drawQueue"/> into <see cref="DrawOrder"/>. The order is packed into one
    /// 64-bit key per item - the complement of <see cref="DrawItem.Key"/> above the unique
    /// <see cref="DrawItem.Order"/> - so the sort compares integers instead of moving the large
    /// items, which are then permuted once. Same total order, same result.
    /// </summary>
    private void SortDrawQueue()
    {
        int count = _drawQueue.Count;
        if (_sortKeys.Length < count)
        {
            int size = Math.Max(count, _sortKeys.Length * 2);
            _sortKeys = new long[size];
            _sortIndices = new int[size];
            _sortItems = new DrawItem[size];
        }
        Span<DrawItem> items = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_drawQueue);
        for (int i = 0; i < count; i++)
        {
            // ~Key ascends as Key descends; Order is non-negative and unique.
            _sortKeys[i] = ((long)~items[i].Key << 32) | (uint)items[i].Order;
            _sortIndices[i] = i;
        }
        Array.Sort(_sortKeys, _sortIndices, 0, count);
        for (int i = 0; i < count; i++) _sortItems[i] = items[_sortIndices[i]];
        _sortItems.AsSpan(0, count).CopyTo(items);
        // Drop the references the scratch copies hold (packets, models).
        Array.Clear(_sortItems, 0, count);
    }

    private static int Sx(uint xy) => (short)(xy & 0xFFFF);
    private static int Sy(uint xy) => (short)(xy >> 16);

    /// <summary>Decodes one func_800648E8 packet (codes 0x24/0x2C/0x34/0x3C, bit 1 = semi-transparent).</summary>
    private void DrawPacket(uint[] p)
    {
        byte code = (byte)(p[1] >> 24);
        if (code == 0xE1)
        {
            _gpuAbr = (int)((p[1] >> 5) & 3);
            return;
        }
        bool semi = (code & 2) != 0;
        ushort clut = (ushort)(p[3] >> 16);
        // Packed 0xRRGGBB from a packet colour word (low byte = red, as the GPU reads it).
        static uint Rgb3(uint w) => (w & 0xFF) << 16 | (w & 0xFF00) | (w >> 16) & 0xFF;
        switch (code & ~2)
        {
            case 0x30:
            {
                // POLY_G3 (0x30 opaque / 0x32 semi-transparent, gEmitGouraudDisc.c / gEmitRayBurst.c).
                GouraudTri(p[2], Rgb3(p[1]), p[4], Rgb3(p[3]), p[6], Rgb3(p[5]), semi);
                break;
            }
            case 0x38:
            {
                // POLY_G4 (0x38 opaque / 0x3A semi-transparent, gDrawRibbonList.c:414-471).
                uint c0 = Rgb3(p[1]), c1 = Rgb3(p[3]), c2 = Rgb3(p[5]), c3 = Rgb3(p[7]);
                GouraudTri(p[2], c0, p[4], c1, p[6], c2, semi);
                GouraudTri(p[4], c1, p[8], c3, p[6], c2, semi);
                break;
            }
            case 0x24:
            {
                ushort tpage = (ushort)(p[5] >> 16);
                var c = Rgb3(p[1]);
                Tri(p[2], p[3], c, p[4], p[5], c, p[6], p[7], c, tpage, clut, semi);
                break;
            }
            case 0x2C:
            {
                ushort tpage = (ushort)(p[5] >> 16);
                var c = Rgb3(p[1]);
                Tri(p[2], p[3], c, p[4], p[5], c, p[6], p[7], c, tpage, clut, semi);
                Tri(p[4], p[5], c, p[8], p[9], c, p[6], p[7], c, tpage, clut, semi);
                break;
            }
            case 0x34:
            {
                ushort tpage = (ushort)(p[6] >> 16);
                Tri(p[2], p[3], Rgb3(p[1]), p[5], p[6], Rgb3(p[4]), p[8], p[9], Rgb3(p[7]), tpage, clut, semi);
                break;
            }
            case 0x3C:
            {
                ushort tpage = (ushort)(p[6] >> 16);
                Tri(p[2], p[3], Rgb3(p[1]), p[5], p[6], Rgb3(p[4]), p[8], p[9], Rgb3(p[7]), tpage, clut, semi);
                Tri(p[5], p[6], Rgb3(p[4]), p[11], p[12], Rgb3(p[10]), p[8], p[9], Rgb3(p[7]), tpage, clut, semi);
                break;
            }
        }
    }

    /// <summary>
    /// Diagnostic switch of <see cref="Tri"/>: when true the modulated texel is written without the
    /// PS1 semi-transparency blend (the tpage ABR mode). Production never sets it; the golden
    /// attribution test uses it to reproduce the digests of the pre-blend baseline, which proves that
    /// the blend is the only cause of the re-recorded frame 0 / frame 120 hashes.
    /// </summary>
    internal bool SemiBlendDisabled { get; set; }

    /// <summary>
    /// Diagnostic switch for the 3DTA texture flipbooks: when true the frame stepper leaves them on
    /// the on-disc frame. Production never sets it; the golden attribution test uses it next to
    /// <see cref="SemiBlendDisabled"/> so its pre-blend digests stay comparable across commits that
    /// predate the flipbooks.
    /// </summary>
    internal bool TextureAnimationsDisabled { get; set; }

    /// <summary>Textured, colour-modulated triangle; xy = packed screen word, uv = low 16 bits (u | v &lt;&lt; 8).</summary>
    internal void Tri(uint xy0, uint uv0, uint c0, uint xy1, uint uv1, uint c1, uint xy2, uint uv2, uint c2,
        ushort tpage, ushort clut, bool semi)
    {
        // Every textured packet carries its texture-page word, and the GPU loads the semi-transparency
        // mode from bits 5..6 of that word as it draws the packet. A following 0x62 TILE without a
        // draw-mode word blends with this mode (LevelSceneParticles.DrawPointTile); the update comes
        // before the degenerate test because the retail packet reaches the GPU either way.
        _gpuAbr = (tpage >> 5) & 3;
        var pass = Pass;
        int x0 = Sx(xy0), y0 = Sy(xy0), x1 = Sx(xy1), y1 = Sy(xy1), x2 = Sx(xy2), y2 = Sy(xy2);
        // Sub-screen draw offset and draw area (gSubmitRenderFrame.c:251-289); 0 and [0, 0x140) solo.
        x0 += pass.OffsetX; x1 += pass.OffsetX; x2 += pass.OffsetX;
        int area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
        if (area == 0) return;
        int u0 = (int)(uv0 & 0xFF), v0 = (int)((uv0 >> 8) & 0xFF), u1 = (int)(uv1 & 0xFF), v1 = (int)((uv1 >> 8) & 0xFF);
        int u2 = (int)(uv2 & 0xFF), v2 = (int)((uv2 >> 8) & 0xFF);
        // GPU path: hand the triangle over instead of rasterizing it here. The order is the same,
        // because every consumer walks the same painter's-order list built in Render().
        if (Sink is not null)
        {
            Sink.TexturedTriangle(
                x0, y0, u0, v0, (byte)(c0 >> 16), (byte)(c0 >> 8), (byte)c0,
                x1, y1, u1, v1, (byte)(c1 >> 16), (byte)(c1 >> 8), (byte)c1,
                x2, y2, u2, v2, (byte)(c2 >> 16), (byte)(c2 >> 8), (byte)c2,
                tpage, clut, semi);
            return;
        }
        int minX = Math.Max(pass.ClipX0, Math.Min(x0, Math.Min(x1, x2))), maxX = Math.Min(pass.ClipX1 - 1, Math.Max(x0, Math.Max(x1, x2)));
        int minY = Math.Max(0, Math.Min(y0, Math.Min(y1, y2))), maxY = Math.Min(Height - 1, Math.Max(y0, Math.Max(y1, y2)));
        if (minX > maxX || minY > maxY) return;
        int abr = (tpage >> 5) & 3;
        double inv = 1.0 / area;
        int r0 = (int)(c0 >> 16) & 0xFF, g0 = (int)(c0 >> 8) & 0xFF, b0c = (int)c0 & 0xFF;
        int r1 = (int)(c1 >> 16) & 0xFF, g1 = (int)(c1 >> 8) & 0xFF, b1c = (int)c1 & 0xFF;
        int r2 = (int)(c2 >> 16) & 0xFF, g2 = (int)(c2 >> 8) & 0xFF, b2c = (int)c2 & 0xFF;
        var (pageX, pageY, depthBits) = Vram.DecodeTpage(tpage);
        var (clutX, clutY) = Vram.DecodeClut(clut);
        var vram = _textures.Vram;
        var cells = vram.Cells;
        int clutRow = clutY * Vram.Width + clutX;
        bool fastVram = depthBits switch
        {
            0 => pageX + 63 < Vram.Width && pageY + 255 < Vram.Height && clutX + 15 < Vram.Width && clutY < Vram.Height,
            1 => pageX + 127 < Vram.Width && pageY + 255 < Vram.Height && clutX + 255 < Vram.Width && clutY < Vram.Height,
            _ => pageX + 255 < Vram.Width && pageY + 255 < Vram.Height,
        };
        byte[] rgbBuf = Rgb;
        int dw0x = y1 - y2, dw0y = x2 - x1;
        int dw1x = y2 - y0, dw1y = x0 - x2;
        int dw2x = y0 - y1, dw2y = x1 - x0;
        int rowW0 = (x1 - minX) * (y2 - minY) - (y1 - minY) * (x2 - minX);
        int rowW1 = (x2 - minX) * (y0 - minY) - (y2 - minY) * (x0 - minX);
        int rowW2 = (x0 - minX) * (y1 - minY) - (y0 - minY) * (x1 - minX);
        bool positiveArea = area > 0;
        for (int y = minY; y <= maxY; y++)
        {
            int w0 = rowW0, w1 = rowW1, w2 = rowW2;
            int rowBase = (y * Width + minX) * 3;
            for (int x = minX; x <= maxX; x++, w0 += dw0x, w1 += dw1x, w2 += dw2x, rowBase += 3)
            {
                if (positiveArea ? ((w0 | w1 | w2) < 0) : (w0 > 0 || w1 > 0 || w2 > 0)) continue;
                double b0 = w0 * inv, b1 = w1 * inv, b2 = w2 * inv;
                int u = (int)Math.Round(b0 * u0 + b1 * u1 + b2 * u2), v = (int)Math.Round(b0 * v0 + b1 * v1 + b2 * v2);
                ushort raw;
                if (fastVram)
                {
                    int tx = u & 0xFF, ty = v & 0xFF;
                    int cellRow = (pageY + ty) * Vram.Width + pageX;
                    raw = depthBits switch
                    {
                        0 => cells[clutRow + ((cells[cellRow + (tx >> 2)] >> ((tx & 3) * 4)) & 0x0F)],
                        1 => cells[clutRow + ((cells[cellRow + (tx >> 1)] >> ((tx & 1) * 8)) & 0xFF)],
                        _ => cells[cellRow + tx],
                    };
                }
                else
                {
                    raw = vram.SampleRaw(tpage, clut, u, v);
                }
                if (raw == 0) continue; // PS1: texel 0x0000 is fully transparent
                int r5 = raw & 0x1F, g5 = (raw >> 5) & 0x1F, b5 = (raw >> 10) & 0x1F;
                int tr = (r5 << 3) | (r5 >> 2);
                int tg = (g5 << 3) | (g5 >> 2);
                int tb = (b5 << 3) | (b5 >> 2);
                int vr = Math.Min(255, (int)(tr * (b0 * r0 + b1 * r1 + b2 * r2) / 128.0));
                int vg = Math.Min(255, (int)(tg * (b0 * g0 + b1 * g1 + b2 * g2) / 128.0));
                int vb = Math.Min(255, (int)(tb * (b0 * b0c + b1 * b1c + b2 * b2c) / 128.0));
                if (!SemiBlendDisabled && semi && (raw & 0x8000) != 0)
                {
                    int br = rgbBuf[rowBase], bg = rgbBuf[rowBase + 1], bb = rgbBuf[rowBase + 2];
                    switch (abr)
                    {
                        case 0:
                            vr = (br + vr) >> 1; vg = (bg + vg) >> 1; vb = (bb + vb) >> 1; break;
                        case 1:
                            vr = Math.Min(255, br + vr); vg = Math.Min(255, bg + vg); vb = Math.Min(255, bb + vb); break;
                        case 2:
                            vr = Math.Max(0, br - vr); vg = Math.Max(0, bg - vg); vb = Math.Max(0, bb - vb); break;
                        default:
                            vr = Math.Min(255, br + (vr >> 2)); vg = Math.Min(255, bg + (vg >> 2)); vb = Math.Min(255, bb + (vb >> 2)); break;
                    }
                }
                rgbBuf[rowBase] = (byte)vr;
                rgbBuf[rowBase + 1] = (byte)vg;
                rgbBuf[rowBase + 2] = (byte)vb;
            }
            rowW0 += dw0y;
            rowW1 += dw1y;
            rowW2 += dw2y;
        }
    }

    /// <summary>Queues the live kind-7 lob models with their flight basis.</summary>
    private int QueueEnemyLobShots(Gte.Mat view, ref int drawOrder)
    {
        if (_enemyFire is not { LobShotCount: > 0 } fire) return 0;
        int prims = 0;
        var origin = Pass.Origin;
        foreach (var shot in fire.LobShotViews)
        {
            if (!_modelsById.TryGetValue(shot.ModelId, out var lobModel)
                || !lobModel.Vertices.TryGetValue(1, out var lobVerts) || lobVerts.Count == 0) continue;
            var dir = new[] { shot.DirX, shot.DirY, shot.DirZ };
            // gHandleProjectileMsg.c:146-156: near-z basis choice for kind-7 projectiles.
            var basis = Math.Abs(shot.DirX) + Math.Abs(shot.DirY) < 0x10
                ? ShotMotion.FlightBasisYZ(dir)
                : ShotMotion.FlightBasis(dir);
            int lx = (shot.X - origin.X) >> 4;
            int ly = (shot.Y - origin.Y) >> 4;
            int lz = (shot.Z - origin.Z) >> 4;
            var local = new Gte.Mat(basis, lx << 4, ly << 4, lz << 4);
            prims += QueueModel(lobModel, lobVerts, 0, ScriptRender.Compose(local, view), 0xFF, ref drawOrder);
        }
        return prims;
    }

    /// <summary>
    /// View matrix of a projectile: the instance basis of <see cref="ShotDrawBasis"/> (the flight
    /// basis of func_800193F8 built from the flight vector, or the spin matrix the mover rebuilt at
    /// +0x2C), placed where the shot is. Retail rebuilds the flight basis every tick
    /// (func_80035B7C:554-568), so the model nose (model +Z) points along the velocity.
    /// </summary>
    /// <remarks>
    /// The shot lives in world position units, but <paramref name="view"/> is the mech-local frame the
    /// level draws everything else in, so the position is converted here: subtract the walker's world
    /// position and divide by 16 (one model unit is 16 position units, func_80010750). Writing the raw
    /// world position with &lt;&lt; 4 put every projectile a few map widths away, which is why nothing
    /// showed up. The scale factor is 1 like the original - the wireframe viewer's 1.5 is its own
    /// convention (REPORT-feuern.md).
    /// </remarks>
    private Gte.Mat ShotMatrix(Shot shot, Gte.Mat view)
    {
        var basis = ShotDrawBasis(shot);
        var origin = Pass.Origin;
        int lx = (shot.X - origin.X) >> 4;
        int ly = (shot.Y - origin.Y) >> 4;
        int lz = (shot.Z - origin.Z) >> 4;
        var local = new Gte.Mat(new[]
        {
            basis[0], basis[1], basis[2],
            basis[3], basis[4], basis[5],
            basis[6], basis[7], basis[8],
        }, lx << 4, ly << 4, lz << 4);
        return ScriptRender.Compose(local, view);
    }

    /// <summary>
    /// The 3x3 basis the projectile draw composes: for kind-0xF shots (actions 5 and 9), the live
    /// <c>+0x2C</c> matrix (spin matrix once spinning per gStepProjectileMotion.c:215-217, else the
    /// launch matrix retained from gInitKind15Projectile.c:146-155); for kind-7 and kind-2 shots, the
    /// flight basis of the live direction.
    /// </summary>
    internal int[] ShotDrawBasis(Shot shot) =>
        (_weapons?.RetainedOrSpinBasis(shot) ?? _secondWeapons?.RetainedOrSpinBasis(shot))
            ?? ShotMotion.FlightBasis(shot.Direction);

    /// <summary>
    /// One weapon state block per player entity of D_8009FA58, player 1 first: the effect spawns of
    /// both blocks hang off the same renderer, like the entries of D_800A8F90 they were created from.
    /// </summary>
    private IEnumerable<LevelWeapons> WeaponBlocks()
    {
        if (_weapons is { } first) yield return first;
        if (_secondWeapons is { } second) yield return second;
    }

    /// <summary>The live projectiles of one player's weapon state block, queued into the draw list.</summary>
    private void QueueShotModels(LevelWeapons? weapons, Gte.Mat view, ref int drawOrder)
    {
        if (weapons is not { Shots.Count: > 0 }) return;
        foreach (var shot in weapons.Shots)
        {
            if (!shot.Model.Vertices.TryGetValue(1, out var shotVerts) || shotVerts.Count == 0) continue;
            var shotMatrix = ShotMatrix(shot, view);
            QueueModel(shot.Model, shotVerts, 0, shotMatrix, 0xFF, ref drawOrder);
        }
    }

    /// <summary>
    /// Model matrix of a pickup: the item's map position relative to the mech origin, in model units,
    /// with the identity orientation. func_8002FA20:92-113 stores position and extents only, so the
    /// retail item is not rotated.
    /// </summary>
    private Gte.Mat PickupMatrix(WeaponPickup item, Gte.Mat view) => PlacedMatrix(item.X, item.Y, item.Z, view);

    /// <summary>
    /// Test observation (pkg-1229 census): the distinct model ids the last render pass queued
    /// through <see cref="QueueModel"/>. Cleared at the start of every pass, so it describes the
    /// most recent <see cref="Render"/>/<see cref="RenderSplit"/> pass only.
    /// </summary>
    internal IReadOnlyCollection<int> LastPassModelIds => _passModelIds;

    /// <summary>
    /// Projects <paramref name="verts"/> and walks the model's part list in walk order
    /// (func_80016A64:124-137), queueing each accepted face and submitting masked type-8 parts
    /// through the Gouraud disc emitter (gPrepareModelPart case 8, func_80015B68,
    /// gPrepareModelPart.c:195-203 -> gEmitGouraudDisc func_8001484C). A type-8 part returns no
    /// face, so the result counts faces only. Faces and disc packets are queued as the walk
    /// reaches them, which preserves the retail part order between the two. Disc packets carry
    /// the model on the queue item so consumers can attribute them to the model pass rather
    /// than to gDrawGlowNodeList.
    /// </summary>
    /// <param name="instanceFlags">
    /// The instance flag word of gDrawModelInstanceParts.c:88: bit 3 clear selects a 0x100
    /// depth bias. The port applies it to type-8 discs but always passes zero to face preparation;
    /// no production caller supplies this parameter, so the default bit 3 set gives both zero bias.
    /// Retail gInitModelInstance.c:88-94 clears the flags and sets bit 3 only for option 0x8000;
    /// gPrepareModelPart.c:139-199 applies or forwards the bias for face types 3-7 and discs.
    /// Thus for the usual retail instance the port's face and disc sort keys are 0x100 too high;
    /// the face-bias deviation predates the type-8 disc submission.
    /// </param>
    internal int QueueModel(Model model, IReadOnlyList<Vertex> verts, int frame, Gte.Mat matrix, int mask, ref int drawOrder, ushort uvOffset = 0, int instanceFlags = 8)
    {
        _passModelIds.Add(model.Id);
        if (_projectedScratch.Length < verts.Count)
            _projectedScratch = new ScreenVertex[verts.Count];
        Span<ScreenVertex> projected = _projectedScratch.AsSpan(0, verts.Count);
        var pass = Pass;
        if (model.IsScripted)
            ScriptRender.Project(model, verts, frame, matrix, Focal, pass.Ofx, Ofy, pass.PlayerCount, projected);
        else
            ModelRender.Project(Gte.Load(matrix), verts, Focal, pass.Ofx, Ofy, pass.PlayerCount, projected);
        var widths = _widthsByModelId.TryGetValue(model.Id, out var w) ? w : Array.Empty<short>();
        int bias = (instanceFlags & 8) != 0 ? 0 : 0x100; // gDrawModelInstanceParts.c:88
        _facesScratch.Clear();
        var parts = model.Polygons;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            int flags = ModelRender.LoadedFlags(p);
            if ((mask & (1 << ((flags >> 12) & 7))) == 0) continue;
            if (((flags >> 8) & 0xF) == 8)
            {
                // gPrepareModelPart case 8 (gPrepareModelPart.c:195-203): the projected vertex at
                // byte 4, the packed words at +4/+8 as centre/rim colours, the u16 at +2 as the
                // segment count, the width table indexed by byte 8, the instance bias and angle
                // zero go to gEmitGouraudDisc; the part itself returns 0 (no face).
                int vi = p.V0;
                if ((uint)vi >= (uint)projected.Length || (projected[vi].Clip & 1) != 0) continue;
                short vx = unchecked((short)projected[vi].Xy);
                short vy = unchecked((short)(projected[vi].Xy >> 16));
                short depth = unchecked((short)projected[vi].Z);
                uint color0 = unchecked((uint)(p.V0 | (p.V1 << 8) | (p.V2 << 16) | (p.V3 << 24)));
                uint color1 = unchecked((uint)(p.N0 | (p.N1 << 8) | (p.N2 << 16) | (p.N3 << 24)));
                int scale = (uint)p.N0 < (uint)widths.Length ? widths[p.N0] : 0;
                var packets = GlowNodeGeometry.EmitGouraudDisc(vx, vy, depth, color0, color1,
                    p.TextureOffset, scale, bias, 0);
                int key = depth - bias;
                for (int k = 0; k < packets.Count; k++)
                    _drawQueue.Add(new DrawItem { Key = key, Order = drawOrder++, Packet = packets[k], Model = model });
                continue;
            }
            if (ModelRender.PartPrep(flags, p.V0, p.V1, p.V2, p.V3, projected, widths, 0, out var work))
            {
                var face = new TexturedFace((flags >> 8) & 0xF, (flags >> 12) & 7, work,
                    p.TextureOffset, (flags & 2) != 0, uvOffset);
                _facesScratch.Add(face);
                _drawQueue.Add(new DrawItem { Key = work.Z, Order = drawOrder++, Face = face, Model = model });
            }
        }
        return _facesScratch.Count;
    }

    private static readonly Vertex[] OriginVertex = { new(0, 0, 0) };

    private static readonly int[] IdentityRotation =
    {
        0x10000, 0, 0,
        0, 0x10000, 0,
        0, 0, 0x10000,
    };

    /// <summary>Scratch rotation for <see cref="UnitMatrix"/>; filled per unit, consumed by Compose.</summary>
    private readonly int[] _unitBasis = new int[9];

    /// <summary>
    /// Rotation basis of one Csac unit, as <see cref="UnitMatrix"/> hands it to the GTE. Exposed to
    /// tests so the rows can be compared against the retail basis per heading instead of only
    /// comparing rendered images.
    /// </summary>
    internal static int[] UnitBasisOf(SpawnedCsacUnit unit)
    {
        var basis = new int[9];
        FillUnitBasis(unit, basis);
        return basis;
    }

    /// <summary>
    /// Fills <paramref name="basis"/> with the rotation of <paramref name="unit"/>, the basis the draw
    /// and the collision centre share. The rule lives on the unit
    /// (<see cref="SpawnedCsacUnit.FillBasis"/>) because the mover update and the draw both need it.
    /// </summary>
    private static void FillUnitBasis(SpawnedCsacUnit unit, int[] basis) => unit.FillBasis(basis);

    private readonly int[] _identityViewW = new int[9];
    private short[]? _identityRotation;

    /// <summary>
    /// <c>Gte.Load(ScriptRender.Compose(new Gte.Mat(IdentityRotation, lx, ly, lz), view))</c> for a
    /// point placement, without composing the rotation again for every point: the composed rotation
    /// depends on the view alone, so it is built once per view and only the translation is composed
    /// per call (<see cref="ScriptRender.ComposeTranslation"/>). The result is word for word the same.
    /// </summary>
    internal Gte.Loaded PlacedPointMatrix(int lx, int ly, int lz, Gte.Mat view)
    {
        if (_identityRotation is null || !view.W.AsSpan().SequenceEqual(_identityViewW))
        {
            view.W.AsSpan().CopyTo(_identityViewW);
            _identityRotation = Gte.Load(ScriptRender.Compose(new Gte.Mat(IdentityRotation, 0, 0, 0), view)).R;
        }
        var (tx, ty, tz) = ScriptRender.ComposeTranslation(lx, ly, lz, view);
        return new Gte.Loaded(_identityRotation, tx >> 4, (-ty) >> 4, tz >> 4);
    }

    /// <summary>Placement of a model at a world position, relative to the mech origin.</summary>
    internal Gte.Mat PlacedMatrix(int x, int y, int z, Gte.Mat view, int[]? basis = null)
    {
        var origin = Pass.Origin;
        int lx = (x - origin.X) >> 4;
        int ly = (y - origin.Y) >> 4;
        int lz = (z - origin.Z) >> 4;
        // 0x10000 is 1.0 in engine matrix units (Gte.Load shifts the rotation right by 4).
        var local = new Gte.Mat(basis ?? IdentityRotation, lx << 4, ly << 4, lz << 4);
        return ScriptRender.Compose(local, view);
    }

    /// <summary>
    /// Model matrix of one Csac unit at its world position, rotated by the heading its locomotion
    /// mover keeps. Retail orients such an entity through gOrientEntityBasis (func_80037EB4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ground movers (rail path types 5 and 28) take the fixed-yaw branch of gOrientEntityBasis
    /// (func_80037EB4, src/game/renderer-scene/gOrientEntityBasis.c:75-90), which builds the basis
    /// straight from the path direction vector at +0x140: row0 = (dz, 0, -dx), row1 = (0, 1, 0),
    /// row2 = (dx, 0, dz). gStepPathMover re-runs it every step (8005027C.c:256), so a curve turns
    /// continuously instead of snapping.
    /// </para>
    /// <para>
    /// Flyers (type-9 hover mover) use the full three-axis body basis instead: gUpdateHoverEnemy
    /// builds rows 0..2 with gBuildBasisZFromPair(dir, up) at +0x2C (800324E0.c:382, 80019310.c:44-49)
    /// after tilting the up vector by the band error (+0x2000 at :380). Row 2 is the flight vector
    /// including its y component, which is the nose pitch. <see cref="HoverEnemy.BasisRows"/> already
    /// holds that basis, built by the same function in the tick, so it is handed over unchanged.
    /// </para>
    /// <para>
    /// Linked turrets use their authored yaw. Other units without a mover keep the identity
    /// orientation. The mover test is <see cref="SpawnedCsacUnit.IsMobile"/>, not the
    /// heading words: the spawner seeds DirX/DirZ with (0x10000, 0) even when its rail-mover
    /// initialization failed, so a heading test would turn such a unit by 90 degrees.
    /// </para>
    /// </remarks>
    private Gte.Mat UnitMatrix(SpawnedCsacUnit unit, Gte.Mat view)
    {
        FillUnitBasis(unit, _unitBasis); // scratch, consumed by PlacedMatrix
        return PlacedMatrix(unit.X, unit.Y, unit.Z, view, _unitBasis);
    }

    /// <summary>
    /// Queues the live beams' geometry (<see cref="LevelWeapons.BeamPrimitives"/>, the per-type
    /// dispatch of gBeamPartUpdate.c:389-422) into the painter's-order draw queue as flat quads, so
    /// the ribbon/tracer segments sort with the scene instead of the old post-sort 1px line pass.
    /// Returns the number of quads queued.
    /// </summary>
    private int QueueBeamGeometry(LevelWeapons? weapons, Gte.Mat view, ref int drawOrder)
    {
        if (weapons is not { BeamPrimitives.Count: > 0 }) return 0;
        int quads = 0;
        foreach (var prim in weapons.BeamPrimitives)
        {
            switch (prim)
            {
                case RibbonBeam ribbon:
                    // DrawParams carries the drained entry colour of the node
                    // (gStepBeamEntryTimers.c:69-92) as the base the gradient is computed from;
                    // at creation it equals the node colour, so the first frame is unchanged.
                    quads += QueueRibbon(ribbon.DrawParams, ribbon.Rings, view, ref drawOrder);
                    break;
                case ChainArcBeam arc:
                    quads += QueueRibbon(arc.DrawParams, arc.Rings, view, ref drawOrder);
                    break;
                case TracerBeam tracer:
                    quads += QueueTracer(tracer, view, ref drawOrder);
                    break;
            }
        }
        return quads;
    }

    /// <summary>
    /// Todo 313: the player draw path's gEmitObjectBeamSegment call (func_800596C4, reached from
    /// gDrawGlowDiscEffect.c:316 at the end of the player's draw handler). Reads the control +0x2FC
    /// word, transforms vertex 0 of the firing arm instance, offsets the end by the instance's
    /// +0x1C/+0x20/+0x24 words and queues the gDrawBeamQuad packet of the D_8009AF78 descriptor
    /// (flags 3). Both points go through the same projection the other beam geometry uses; the
    /// func_8001047C clip-byte rejection of gDrawBeamQuad.c maps to ProjectWorldVertex's null.
    /// Returns the quads queued (0 or 1).
    /// </summary>
    private int QueuePlayerBeamSegment(LevelWeapons? weapons, Gte.Mat view, ref int drawOrder)
    {
        if (weapons is null) return 0;
        var segment = weapons.EmitBeamSegment();
        if (segment is not { } s) return 0;
        var a = ProjectWorldVertex(s.From.X, s.From.Y, s.From.Z, view);
        var b = ProjectWorldVertex(s.To.X, s.To.Y, s.To.Z, view);
        if (a is null || b is null) return 0;
        var packet = BeamGeometry.BeamQuadPacket(a.Value, b.Value, s.ColorWord);
        if (packet is null) return 0;
        _drawQueue.Add(new DrawItem
        {
            Key = (int)(packet[0] & 0xFFFFFF) << 8 >> 8,
            Order = drawOrder++,
            Packet = packet,
        });
        return 1;
    }

    /// <summary>
    /// One ribbon strip of gCreateRibbonBeam (func_8007377C) as <paramref name="rings"/>.Count - 1
    /// screen quads: the func_80070E48 ring positions (BeamGeometry.TessellateStrip) are each
    /// projected on their own, each widened perpendicular to its screen direction by
    /// <c>(widthWord &lt;&lt; 9) / SZ3</c> and coloured by the node's gradient
    /// (<c>(channel &lt;&lt; 12) / divisor</c> per segment). Returns the quads queued.
    /// </summary>
    private int QueueRibbon(RibbonParams p, IReadOnlyList<(int X, int Y, int Z)> rings,
        Gte.Mat view, ref int drawOrder)
    {
        int n = rings.Count - 1;
        var pts = new ScreenVertex?[n + 1];
        for (int i = 0; i <= n; i++)
            pts[i] = ProjectWorldVertex(rings[i].X, rings[i].Y, rings[i].Z, view);
        int quads = 0;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            if (a is null || b is null) continue;
            int ax = Sx((uint)a.Value.Xy), ay = Sy((uint)a.Value.Xy);
            int bx = Sx((uint)b.Value.Xy), by = Sy((uint)b.Value.Xy);
            double dx = bx - ax, dy = by - ay;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) continue;
            double ux = -dy / len, uy = dx / len;
            int w0 = (int)(ux * HalfWidth(p.StartWidth + (p.EndWidth - p.StartWidth) * i / n, a.Value.Z));
            int w1 = (int)(ux * HalfWidth(p.StartWidth + (p.EndWidth - p.StartWidth) * (i + 1) / n, b.Value.Z));
            int v0 = (int)(uy * HalfWidth(p.StartWidth + (p.EndWidth - p.StartWidth) * i / n, a.Value.Z));
            int v1 = (int)(uy * HalfWidth(p.StartWidth + (p.EndWidth - p.StartWidth) * (i + 1) / n, b.Value.Z));
            uint colour = (uint)((p.ChannelAt(p.R, i) << 16) | (p.ChannelAt(p.G, i) << 8) | p.ChannelAt(p.B, i));
            AddBeamQuad(ax, ay, a.Value.Z, bx, by, b.Value.Z, w0, v0, w1, v1, colour, ref drawOrder);
            quads++;
        }
        return quads;
    }

    /// <summary>
    /// One tracer band of gSpawnTracerBeam/gDrawTracerBand (func_8006F0E8 / func_8006F310): a single
    /// quad between the projected ends with the core colour (D_8009F380/84) and the half width
    /// <c>((width &gt;&gt; 1) &lt;&lt; 9) / SZ3</c> floored at 3 per end. Returns the quads queued (0 or 1).
    /// </summary>
    private int QueueTracer(TracerBeam tracer, Gte.Mat view, ref int drawOrder)
    {
        var a = ProjectWorldVertex(tracer.Start.X, tracer.Start.Y, tracer.Start.Z, view);
        var b = ProjectWorldVertex(tracer.End.X, tracer.End.Y, tracer.End.Z, view);
        if (a is null || b is null) return 0;
        int ax = Sx((uint)a.Value.Xy), ay = Sy((uint)a.Value.Xy);
        int bx = Sx((uint)b.Value.Xy), by = Sy((uint)b.Value.Xy);
        double dx = bx - ax, dy = by - ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return 0;
        double ux = -dy / len, uy = dx / len;
        int w0 = TracerHalfWidth(tracer.Width, a.Value.Z), w1 = TracerHalfWidth(tracer.Width, b.Value.Z);
        AddBeamQuad(ax, ay, a.Value.Z, bx, by, b.Value.Z,
            (int)(ux * w0), (int)(uy * w0), (int)(ux * w1), (int)(uy * w1), tracer.CoreRgb, ref drawOrder);
        return 1;
    }

    /// <summary>Half width of a ribbon vertex in pixels: <c>(widthWord &lt;&lt; 9) / SZ3</c>, at least 1.</summary>
    private static int HalfWidth(int widthWord, int z) => z > 0 ? Math.Max(1, (widthWord << 9) / z) : 1;

    /// <summary>Half width of a tracer band end (gDrawTracerBand): <c>((width &gt;&gt; 1) &lt;&lt; 9) / depth</c>, floored at 3.</summary>
    private static int TracerHalfWidth(int width, int z) => z > 0 ? Math.Max(3, ((width >> 1) << 9) / z) : 3;

    /// <summary>Queues one flat beam quad: corners (x0±ox0, y0±oy0) and (x1±ox1, y1±oy1), keyed by mean depth.</summary>
    private void AddBeamQuad(int x0, int y0, int z0, int x1, int y1, int z1,
        int ox0, int oy0, int ox1, int oy1, uint colour, ref int drawOrder)
    {
        int key = (z0 + z1) / 2;
        _drawQueue.Add(new DrawItem
        {
            Key = key,
            Order = drawOrder++,
            BeamQuad = true,
            BeamColour = colour,
            // Work holds (v0, v1, v3, v2); FlatFace draws Fill(v0, v1, v2) + Fill(v1, v3, v2).
            Face = new TexturedFace(4, 0, new Work(
                PackXy(x0 + ox0, y0 + oy0), PackXy(x0 - ox0, y0 - oy0),
                PackXy(x1 + ox1, y1 + oy1), PackXy(x1 - ox1, y1 - oy1), key), 0),
        });
    }

    private static int PackXy(int x, int y) => ((y & 0xFFFF) << 16) | (x & 0xFFFF);

    /// <summary>
    /// Port of <c>gDrawGlowNodeList</c> (<c>func_80070158</c>, <c>gDrawGlowNodeList.c:92-145</c>):
    /// walks bucket 1 (<see cref="_glowActors"/>), culls by distance and <c>gTestFrustumFixedNear</c>,
    /// projects with RTPS, and queues <c>gEmitGouraudDisc</c> (<c>func_8001484C</c>) or
    /// <c>gEmitRayBurst</c> (<c>func_80014490</c>) packets into <see cref="_drawQueue"/>.
    /// </summary>
    private int QueueGlowNodes(Gte.Mat view, ref int drawOrder)
    {
        if (_glowActors.Count == 0) return 0;
        var pass = Pass;
        var origin = pass.Origin;
        var centre = SceneCentre(pass);                                                // gRunViewScenePasses.c:80-84
        int triangles = 0;
        for (int i = 0; i < _glowActors.Count; i++)
        {
            var node = _glowActors[i];
            if ((node.Flags0F & 8) != 0) continue; // gDrawGlowNodeList.c:105-107
            var (tx, ty, tz) = node.ResolveWorldPosition(); // :109-113
            short size = unchecked((short)node.Unk12);
            if (MechMath.VectorLength3D(unchecked(tx - centre.X), unchecked(ty - centre.Y),
                    unchecked(tz - centre.Z)) - (size << 4) > SpawnTableFactory.PlayerRange)
                continue; // :115-120

            int lx = (tx - origin.X) >> 4;
            int ly = (ty - origin.Y) >> 4;
            int lz = (tz - origin.Z) >> 4;
            var loaded = PlacedPointMatrix(lx << 4, ly << 4, lz << 4, view);
            short cx = (short)Math.Clamp(loaded.Trx, -0x8000, 0x7FFF);
            short cy = (short)(-Math.Clamp(loaded.Try, -0x8000, 0x7FFF));
            short cz = (short)Math.Clamp(loaded.Trz, -0x8000, 0x7FFF);
            if ((GlowNodeGeometry.TestFrustumFixedNear(cx, cy, cz, size << 4, pass.PlayerCount) & 0xFF) != 2)
                continue; // :129-131

            var (sxy, sz3, _, _, _) = Gte.Rtps(loaded, 0, 0, 0, Focal, pass.Ofx, Ofy, pass.PlayerCount); // :132
            short sx = unchecked((short)(sxy & 0xFFFF));
            short sy = unchecked((short)((uint)sxy >> 16));
            short depth = unchecked((short)sz3);
            var packets = GlowNodeGeometry.EmitForNode(node, sx, sy, depth); // :134-142
            if (packets.Count == 0) continue;
            int key = depth - GlowNodeGeometry.DepthOffset;
            for (int p = 0; p < packets.Count; p++)
                _drawQueue.Add(new DrawItem { Key = key, Order = drawOrder++, Packet = packets[p] });
            triangles += packets.Count - 1;
        }
        return triangles;
    }

    // gDrawRibbonList.c:213-258, 287-395: an optional header followed by the active
    // particle chain, with a projected normal per point and one POLY_GT4 per segment.
    private int QueueWeaponRibbonEmitters(Gte.Mat view, ref int drawOrder)
    {
        int quads = 0;
        foreach (var weapons in WeaponBlocks())
        foreach (var effect in weapons.EffectSpawns)
        {
            if (effect.RibbonEmitter is not { } emitter) continue;
            var p = emitter.Parameters;
            var (x, y, z) = emitter.Anchor;
            var points = new List<(ScreenVertex Screen, int Size, uint Colour, int TextureFrame)>();
            void AddPoint(int px, int py, int pz, int size, uint colour, int frame) =>
                points.Add((ProjectWorldVertex(px, py, pz, view) ?? new ScreenVertex(0, 0, 1),
                    (short)size, colour, frame));

            if ((emitter.Flags & 0x2000) == 0)
            {
                var (r, g, b) = p.Frames[0];
                AddPoint(x, y, z, p.Size, (uint)(r | (g << 8) | (b << 16)), 1);
            }
            foreach (var node in emitter.Particles)
            {
                if (node.HitGround) break;
                AddPoint(node.X, node.Y, node.Z, node.Size, node.PacketColour, node.TextureFrame);
            }
            if (points.Count < 2) continue;
            var normals = new (int X, int Y)[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var prev = points[Math.Max(i - 1, 0)].Screen;
                var next = points[Math.Min(i + 1, points.Count - 1)].Screen;
                if ((prev.Clip | points[i].Screen.Clip | next.Clip) == 0xC0)
                    normals[i] = EmitterRibbonNormal(prev, next, points[i].Size);
            }
            for (int i = 0; i + 1 < points.Count; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                if ((a.Screen.Clip | b.Screen.Clip) != 0xC0) continue;
                int ax = Sx((uint)a.Screen.Xy), ay = Sy((uint)a.Screen.Xy);
                int bx = Sx((uint)b.Screen.Xy), by = Sy((uint)b.Screen.Xy);
                var (dx0, dy0) = normals[i];
                var (dx1, dy1) = normals[i + 1];
                uint xy0 = (uint)PackXy(ax + dx0, ay + dy0), xy1 = (uint)PackXy(ax - dx0, ay - dy0);
                uint xy2 = (uint)PackXy(bx + dx1, by + dy1), xy3 = (uint)PackXy(bx - dx1, by - dy1);
                int depth = (a.Screen.Z + b.Screen.Z) >> 1;
                if ((emitter.Flags & 4) != 0)
                {
                    // gDrawRibbonList.c:395-471: untextured flag-4 emitters emit DR_TPAGE 0xE10006A0
                    // (ABR 1 additive) followed by two semi-transparent POLY_G4 (0x3A) half-ribbons
                    // fading from centreline colour to black outer edges.
                    uint midA = (uint)PackXy(ax, ay), midB = (uint)PackXy(bx, by);
                    _drawQueue.Add(new DrawItem
                    {
                        Key = depth - 0x100,
                        Order = drawOrder++,
                        Packet = new uint[] { 0x01000000u | (ushort)(depth - 0x100), 0xE10006A0u },
                    });
                    _drawQueue.Add(new DrawItem
                    {
                        Key = depth - 0x100,
                        Order = drawOrder++,
                        Packet = new uint[]
                        {
                            0x08000000u | (ushort)(depth - 0x100),
                            0x3A000000u, xy0,
                            0x3A000000u | a.Colour, midA,
                            0u, xy2,
                            b.Colour, midB,
                        },
                    });
                    _drawQueue.Add(new DrawItem
                    {
                        Key = depth - 0x100,
                        Order = drawOrder++,
                        Packet = new uint[]
                        {
                            0x08000000u | (ushort)(depth - 0x100),
                            0x3A000000u | a.Colour, midA,
                            0u, xy1,
                            b.Colour, midB,
                            0u, xy3,
                        },
                    });
                    quads += 2;
                    continue;
                }
                var tex = EmitterRibbonTexture.Resolve(p.TextureMode, b.TextureFrame);
                uint uv0 = (uint)(tex.U | (tex.V << 8));
                uint uv1 = uv0 + (uint)(tex.Width - 1);
                uint dv = (uint)((tex.Height - 1) << 8);
                _drawQueue.Add(new DrawItem
                {
                    Key = depth - 0x100,
                    Order = drawOrder++,
                    Packet = new uint[]
                    {
                        0x0C000000u | (ushort)(depth - 0x100),
                        0x3E000000u | a.Colour, xy0, uv0 | ((uint)tex.Clut << 16),
                        0x3E000000u | a.Colour, xy1, uv1 | ((uint)tex.Tpage << 16),
                        b.Colour, xy2, uv0 + dv,
                        b.Colour, xy3, uv1 + dv,
                    },
                });
                quads++;
            }
        }
        return quads;
    }

    private static (int X, int Y) EmitterRibbonNormal(ScreenVertex previous, ScreenVertex next, int size)
    {
        int dx = Sy((uint)next.Xy) - Sy((uint)previous.Xy);
        int dy = Sx((uint)previous.Xy) - Sx((uint)next.Xy);
        int a = Math.Max(Math.Abs(dx), Math.Abs(dy)), b = Math.Min(Math.Abs(dx), Math.Abs(dy));
        if ((a >> 1) < b)
        {
            int q = 74 * (a + b) + a + 32 * b;
            b = a - b;
            a = q >> 7;
        }
        int length = a + (b >> 2) - (b >> 6);
        if (length == 0) return default;
        int width = Math.Max(3, (size << 9) / previous.Z);
        int scale = (width << 10) / length;
        return ((short)((dx * scale) >> 10), (short)((dy * scale) >> 10));
    }

    /// <summary>
    /// Viewer markers for secondary effects whose retail renderer is not yet ported. Retail draws
    /// no crosses at all; every spawn kind in gSpawnObjectFromTable.c:315-341 is routed to its
    /// gListHeads[0..6] bucket (gPrependSpawnNodeByKind.c:41-49) and drawn by gRunViewScenePasses
    /// (func_8003F6E4, gRunViewScenePasses.c:90-94):
    /// - kind 0x57 (bucket 5, gDrawRibbonList): skipped when <see cref="WeaponEffectSpawn.RibbonEmitter"/> is built;
    /// - kind 0x5E (bucket 3, gDrawPointTileList): skipped when <see cref="WeaponEffectSpawn.PeriodicEmitter"/> is built;
    /// - kind 0x5C (bucket 2, gDrawAttachedModelList): skipped (drawn via <see cref="AddCellEventNode"/>);
    /// - kind 0x5D (bucket 0, gCreateLightObject / func_80040E60): skipped when <see cref="WeaponEffectSpawn.LightObject"/>
    ///   is built; gRunViewScenePasses never draws bucket 0 at all (retail's visual is the D_8009F784
    ///   dynamic map light updated by gUpdateObjectLights, gRunSceneListPasses.c:47; todo 323 ports
    ///   the grid and update into <see cref="LevelWeapons.MapLightGrid"/> and draws it in the
    ///   environment pass through gDrawCellWindowObjects/gDrawMapCellNode, see
    ///   <see cref="MapCellNodeDraw"/> and <see cref="MapCellNodePackets"/>);
    /// - kind 0x59 (bucket 1, gDrawGlowNodeList / func_80070158): skipped when <see cref="WeaponEffectSpawn.GlowActor"/>
    ///   is built (drawn by <see cref="QueueGlowNodes"/> in <c>gRunViewScenePasses.c:93</c> order);
    /// - kind 0x5A (bucket 4, gDrawDebrisFragments) keeps its stand-in cross until its draw path is
    ///   ported; untextured flag-4 kind-0x57 emitters draw their retail POLY_G4 ribbon through
    ///   <see cref="QueueWeaponRibbonEmitters"/> (gDrawRibbonList.c:318-334, 396-472) and are skipped
    ///   here like every emitter with a built <see cref="WeaponEffectSpawn.RibbonEmitter"/>.
    /// </summary>
    private int DrawWeaponEffectMarkers(Gte.Mat view)
    {
        int prims = 0;
        foreach (var weapons in WeaponBlocks())
        foreach (var effect in weapons.EffectSpawns)
        {
            if (effect.RibbonEmitter is not null || effect.PeriodicEmitter is not null || effect.NearPlayer) continue;
            if (effect.Kind == SpawnTableEntry.KindDomeMeshEffect) continue;
            if (effect.Kind == LightObjectEffect.SpawnKind && effect.LightObject is not null
                && !KeepLightObjectMarkersForTests) continue;
            if (effect.Kind == Kind59GlowActor.SpawnKind && effect.GlowActor is not null) continue;
            var centre = ProjectWorld(effect.X, effect.Y, effect.Z, view);
            if (centre is null) continue;
            int cx = centre.Value.X, cy = centre.Value.Y;
            byte[] colour = effect.ParamWord == BeamGeometry.ImpactEffectFlag ? ImpactEffectColour
                : WeaponMuzzleEffectColour;
            Line(cx - 5, cy, cx + 5, cy, colour);
            Line(cx, cy - 5, cx, cy + 5, colour);
            Line(cx - 3, cy - 3, cx + 3, cy + 3, colour);
            prims += 3;
        }
        return prims;
    }

    private static readonly byte[] WeaponMuzzleEffectColour = { 0xFF, 0xD0, 0x50 };
    private static readonly byte[] ImpactEffectColour = { 0xFF, 0x60, 0x60 };
    private static readonly byte[] DeathEffectColour = { 0xFF, 0x80, 0x20 };

    /// <summary>
    /// Draws the live retirement effects (<see cref="DeathEffects"/>, the func_80058C3C kind-7 spawns
    /// of gRetirePlayerUnit.c:97) as an explosion cross at each effect position, on top like the
    /// weapon effect markers: the retail kind-7 projectile object is not built by the port, so the
    /// marker is viewer presentation. Returns the lines drawn.
    /// </summary>
    private int DrawPlayerDeathEffects(Gte.Mat view)
    {
        int lines = 0;
        foreach (var effect in _deathEffects)
        {
            var centre = ProjectWorld(effect.X, effect.Y, effect.Z, view);
            if (centre is null) continue;
            int cx = centre.Value.X, cy = centre.Value.Y;
            Line(cx - 8, cy, cx + 8, cy, DeathEffectColour);
            Line(cx, cy - 8, cx, cy + 8, DeathEffectColour);
            Line(cx - 5, cy - 5, cx + 5, cy + 5, DeathEffectColour);
            Line(cx - 5, cy + 5, cx + 5, cy - 5, DeathEffectColour);
            lines += 4;
        }
        return lines;
    }

    /// <summary>Projects one world position to screen pixels, or null when it is behind the camera.</summary>
    private (int X, int Y)? ProjectWorld(int x, int y, int z, Gte.Mat view)
    {
        var p = ProjectWorldVertex(x, y, z, view);
        return p is null ? null : (Sx((uint)p.Value.Xy), Sy((uint)p.Value.Xy));
    }

    /// <summary>Projects one world position, keeping the depth word (SZ3) the beam widths need.</summary>
    private ScreenVertex? ProjectWorldVertex(int x, int y, int z, Gte.Mat view)
    {
        var pass = Pass;
        int lx = (x - pass.Origin.X) >> 4;
        int ly = (y - pass.Origin.Y) >> 4;
        int lz = (z - pass.Origin.Z) >> 4;
        Span<ScreenVertex> point = stackalloc ScreenVertex[1];
        ModelRender.Project(PlacedPointMatrix(lx << 4, ly << 4, lz << 4, view), OriginVertex, Focal, pass.Ofx, Ofy,
            pass.PlayerCount, point);
        if ((point[0].Clip & 1) != 0) return null;
        return point[0];
    }

    private void Line(int x0, int y0, int x1, int y1, byte[] colour)
    {
        var pass = Pass;
        x0 += pass.OffsetX;
        x1 += pass.OffsetX;
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            if (x0 >= pass.ClipX0 && x0 < pass.ClipX1 && y0 >= 0 && y0 < Height)
            {
                int o = (y0 * Width + x0) * 3;
                Rgb[o] = colour[0];
                Rgb[o + 1] = colour[1];
                Rgb[o + 2] = colour[2];
            }
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private Dictionary<int, TextureRecord> TextureLookup(Model model)
    {
        if (!_texByModel.TryGetValue(model.Id, out var map))
        {
            map = model.Textures.GroupBy(t => t.Offset).ToDictionary(g => g.Key, g => g.First());
            _texByModel[model.Id] = map;
        }
        return map;
    }

    /// <summary>
    /// Mech face, drawn like WireframeScene.DrawTexturedFace (3DTL record, unmodulated texels).
    /// A face whose loaded flags carry bit 1 keeps the semi-transparency bit of the retail packet
    /// (<c>tmp = (fl &amp; 2) &lt;&lt; 24</c>, 80015F38.c:73) and is blended by the ABR mode of its
    /// texture page (tpage bits 5..6): the Sky Captain's searchlight cone is eight such faces over the
    /// three texture records 0x02F0/0x0300/0x0310 on the additive page 0x00BE (CLUT 0x7F58), which
    /// painted the scene black while drawn opaque.
    /// </summary>
    internal void DrawModelFace(TexturedFace face, Model model)
    {
        bool hasRec = TextureLookup(model).TryGetValue(face.TextureOffset, out var rec);
        // func_800136C8:155-172 writes the active 3DTA frame straight into the 3DTL record, so the
        // face samples the swapped UV pair; the colour and texture-page words stay untouched.
        if (hasRec && _textureAnimations.TryGetUvPair(model.Id, rec.Offset, out var animatedA, out var animatedB))
            rec = rec with { Uv0 = animatedA, Uv1 = animatedB };
        uint uvA = hasRec ? rec.Uv0 : 0, uvB = hasRec ? rec.Uv1 : 0;
        ushort uvOffset = face.UvOffset;
        uint UV(int i)
        {
            uint raw = i switch
            {
                0 => uvA & 0xFFFF, 1 => uvA >> 16, 2 => uvB & 0xFFFF, _ => uvB >> 16,
            };
            // gEmitShadedPart.c:141-214 / gEmitFlatShadedPoly.c:133-179: 16-bit add of gModelUvOffset
            // to each textured vertex UV halfword, including carry from u into v.
            return ModelRender.ApplyUvOffset(raw, uvOffset);
        }
        bool flat = hasRec && rec.TypeLoaded is 0 or 1;
        if (!hasRec || flat)
        {
            // Packed 0xRRGGBB; magenta marks a face whose texture record is missing.
            uint c = hasRec ? rec.Rgb & 0xFFFFFF : 0xFF00FF;
            FlatFace(face, c);
            return;
        }
        const uint w = 0x808080;
        uint a = (uint)face.Work.Xy0, b = (uint)face.Work.Xy1, c2 = (uint)face.Work.Xy2, d = (uint)face.Work.Xy3;
        if (face.Type == 3)
            Tri(a, UV(0), w, b, UV(1), w, c2, UV(2), w, rec.Tpage, rec.Clut, face.Semi);
        else if (face.Type == 4)
        {
            // Work holds (v0, v1, v3, v2).
            Tri(a, UV(0), w, b, UV(1), w, c2, UV(3), w, rec.Tpage, rec.Clut, face.Semi);
            Tri(b, UV(1), w, d, UV(2), w, c2, UV(3), w, rec.Tpage, rec.Clut, face.Semi);
        }
        else
        {
            Tri(a, UV(0), w, b, UV(1), w, c2, UV(2), w, rec.Tpage, rec.Clut, face.Semi);
            Tri(b, UV(1), w, d, UV(3), w, c2, UV(2), w, rec.Tpage, rec.Clut, face.Semi);
        }
    }

    /// <summary>Untextured Gouraud triangle for POLY_G4 (0x38/0x3A, gDrawRibbonList.c:395-471).</summary>
    private void GouraudTri(uint p0, uint c0, uint p1, uint c1, uint p2, uint c2, bool semi)
    {
        var pass = Pass;
        int x0 = Sx(p0) + pass.OffsetX, y0 = Sy(p0);
        int x1 = Sx(p1) + pass.OffsetX, y1 = Sy(p1);
        int x2 = Sx(p2) + pass.OffsetX, y2 = Sy(p2);
        int area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
        if (area == 0) return;
        int r0 = (int)(c0 >> 16) & 0xFF, g0 = (int)(c0 >> 8) & 0xFF, b0c = (int)c0 & 0xFF;
        int r1 = (int)(c1 >> 16) & 0xFF, g1 = (int)(c1 >> 8) & 0xFF, b1c = (int)c1 & 0xFF;
        int r2 = (int)(c2 >> 16) & 0xFF, g2 = (int)(c2 >> 8) & 0xFF, b2c = (int)c2 & 0xFF;
        if (Sink is not null)
        {
            Sink.FlatTriangle(x0, y0, x1, y1, x2, y2,
                (byte)((r0 + r1 + r2) / 3), (byte)((g0 + g1 + g2) / 3), (byte)((b0c + b1c + b2c) / 3));
            return;
        }
        int minX = Math.Max(pass.ClipX0, Math.Min(x0, Math.Min(x1, x2))), maxX = Math.Min(pass.ClipX1 - 1, Math.Max(x0, Math.Max(x1, x2)));
        int minY = Math.Max(0, Math.Min(y0, Math.Min(y1, y2))), maxY = Math.Min(Height - 1, Math.Max(y0, Math.Max(y1, y2)));
        if (minX > maxX || minY > maxY) return;
        double inv = 1.0 / area;
        int abr = _gpuAbr;
        bool blend = semi && !SemiBlendDisabled;
        byte[] rgbBuf = Rgb;
        int dw0x = y1 - y2, dw0y = x2 - x1;
        int dw1x = y2 - y0, dw1y = x0 - x2;
        int dw2x = y0 - y1, dw2y = x1 - x0;
        int rowW0 = (x1 - minX) * (y2 - minY) - (y1 - minY) * (x2 - minX);
        int rowW1 = (x2 - minX) * (y0 - minY) - (y2 - minY) * (x0 - minX);
        int rowW2 = (x0 - minX) * (y1 - minY) - (y0 - minY) * (x1 - minX);
        bool positiveArea = area > 0;
        for (int y = minY; y <= maxY; y++)
        {
            int w0 = rowW0, w1 = rowW1, w2 = rowW2;
            int rowBase = (y * Width + minX) * 3;
            for (int x = minX; x <= maxX; x++, w0 += dw0x, w1 += dw1x, w2 += dw2x, rowBase += 3)
            {
                if (positiveArea ? ((w0 | w1 | w2) < 0) : (w0 > 0 || w1 > 0 || w2 > 0)) continue;
                double bw0 = w0 * inv, bw1 = w1 * inv, bw2 = w2 * inv;
                int cr = Math.Clamp((int)Math.Round(bw0 * r0 + bw1 * r1 + bw2 * r2), 0, 255);
                int cg = Math.Clamp((int)Math.Round(bw0 * g0 + bw1 * g1 + bw2 * g2), 0, 255);
                int cb = Math.Clamp((int)Math.Round(bw0 * b0c + bw1 * b1c + bw2 * b2c), 0, 255);
                if (blend)
                {
                    int br = rgbBuf[rowBase], bg = rgbBuf[rowBase + 1], bb = rgbBuf[rowBase + 2];
                    (cr, cg, cb) = abr switch
                    {
                        0 => ((br + cr) >> 1, (bg + cg) >> 1, (bb + cb) >> 1),
                        1 => (Math.Min(255, br + cr), Math.Min(255, bg + cg), Math.Min(255, bb + cb)),
                        2 => (Math.Max(0, br - cr), Math.Max(0, bg - cg), Math.Max(0, bb - cb)),
                        _ => (Math.Min(255, br + (cr >> 2)), Math.Min(255, bg + (cg >> 2)), Math.Min(255, bb + (cb >> 2))),
                    };
                }
                rgbBuf[rowBase] = (byte)cr; rgbBuf[rowBase + 1] = (byte)cg; rgbBuf[rowBase + 2] = (byte)cb;
            }
            rowW0 += dw0y;
            rowW1 += dw1y;
            rowW2 += dw2y;
        }
    }

    internal void FlatFace(TexturedFace face, uint colour)
    {
        var pass = Pass;
        void Fill(uint p0, uint p1, uint p2)
        {
            int x0 = Sx(p0) + pass.OffsetX, y0 = Sy(p0), x1 = Sx(p1) + pass.OffsetX, y1 = Sy(p1);
            int x2 = Sx(p2) + pass.OffsetX, y2 = Sy(p2);
            int area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
            if (area == 0) return;
            if (Sink is not null)
            {
                Sink.FlatTriangle(x0, y0, x1, y1, x2, y2,
                    (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);
                return;
            }
            int minX = Math.Max(pass.ClipX0, Math.Min(x0, Math.Min(x1, x2))), maxX = Math.Min(pass.ClipX1 - 1, Math.Max(x0, Math.Max(x1, x2)));
            int minY = Math.Max(0, Math.Min(y0, Math.Min(y1, y2))), maxY = Math.Min(Height - 1, Math.Max(y0, Math.Max(y1, y2)));
            if (minX > maxX || minY > maxY) return;
            byte cr = (byte)(colour >> 16), cg = (byte)(colour >> 8), cb = (byte)colour;
            byte[] rgbBuf = Rgb;
            int dw0x = y1 - y2, dw0y = x2 - x1;
            int dw1x = y2 - y0, dw1y = x0 - x2;
            int dw2x = y0 - y1, dw2y = x1 - x0;
            int rowW0 = (x1 - minX) * (y2 - minY) - (y1 - minY) * (x2 - minX);
            int rowW1 = (x2 - minX) * (y0 - minY) - (y2 - minY) * (x0 - minX);
            int rowW2 = (x0 - minX) * (y1 - minY) - (y0 - minY) * (x1 - minX);
            bool positiveArea = area > 0;
            for (int y = minY; y <= maxY; y++)
            {
                int w0 = rowW0, w1 = rowW1, w2 = rowW2;
                int rowBase = (y * Width + minX) * 3;
                for (int x = minX; x <= maxX; x++, w0 += dw0x, w1 += dw1x, w2 += dw2x, rowBase += 3)
                {
                    if (positiveArea ? ((w0 | w1 | w2) < 0) : (w0 > 0 || w1 > 0 || w2 > 0)) continue;
                    rgbBuf[rowBase] = cr; rgbBuf[rowBase + 1] = cg; rgbBuf[rowBase + 2] = cb;
                }
                rowW0 += dw0y;
                rowW1 += dw1y;
                rowW2 += dw2y;
            }
        }
        uint a = (uint)face.Work.Xy0, b = (uint)face.Work.Xy1, c = (uint)face.Work.Xy2, d = (uint)face.Work.Xy3;
        Fill(a, b, c);
        if (face.Type != 3) Fill(b, d, c);
    }
}
