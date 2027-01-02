using System;
using System.Collections.Generic;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Retail chase-camera preset parameters resolved from <c>D_8009AEC4[0..6]</c>
/// (<c>asm/us/main.s:161778-161792</c>) and <c>D_8009AD08</c> (<c>asm/us/main.s:161663-161758</c>)
/// as consumed by <c>gUpdateChaseCamera</c> (<c>src/game/800569EC.c:305-353,433-513</c>).
/// </summary>
/// <param name="State">Preset state index <c>0..6</c> (<c>info-&gt;state</c> at <c>+0xA4</c>).</param>
/// <param name="Flags">Retail <c>D_8009AEC4[state].flags</c> word (0x01 zoom 256, 0x02 fixed heading -1024, 0x04 sight-line probe, 0x08 zoom 300).</param>
/// <param name="ViewIndex">Primary <c>D_8009AD08</c> entry index (<c>indices[1]</c>: 0, 5, or 18).</param>
/// <param name="YawOffsetDegrees">Yaw offset in degrees relative to state 0 (<c>-90°</c> when flag <c>0x02</c> locks heading to <c>-1024</c>).</param>
/// <param name="ElevationOffsetDegrees">Pitch delta in degrees relative to state 0 (<c>D_8009AD08[0].pitch = 0x14A</c>).</param>
/// <param name="DistanceOffsetModelUnits">Zoom shift in model units (<c>-(zoom &lt;&lt; 7) / 16</c> along <c>camera-&gt;axis70</c>, <c>800569EC.c:318-328,513</c>).</param>
public readonly record struct ChaseCameraPreset(
    int State,
    uint Flags,
    int ViewIndex,
    double YawOffsetDegrees,
    double ElevationOffsetDegrees,
    int DistanceOffsetModelUnits);

/// <summary>
/// Retail chase-camera preset state machine and MapZone overlap gate:
/// <list type="bullet">
/// <item><c>gResetActorAndPlaceView</c> (<c>src/game/800573A4.c:237-243,260</c>): binds button mask <c>0x40000</c> (translated <c>PadButtons.Select</c>), initial phase <c>2</c> (idle), and state <c>0</c>.</item>
/// <item><c>gDecodeButtonEdge</c> (<c>src/game/8005780C.c:43-56</c>): four-phase press/held/release/idle edge decoder.</item>
/// <item><c>gUpdateChaseCamera</c> (<c>src/game/800569EC.c:228-246</c>): advances <c>info-&gt;state</c> <c>0..6</c> (wrapping at <c>7</c>) on leading press edge (<c>phase == 0</c>) when not frozen (<c>info-&gt;restart == 0</c>), then resets states <c>5</c> and <c>6</c> to <c>0</c> unless <c>gTestCameraZoneOverlap</c> succeeds.</item>
/// <item><c>gTestCameraZoneOverlap</c> (<c>src/game/80031B40.c:67-90</c>): tests radius-expanded X/Z overlap against linked MapZones carrying flag <c>0x40</c>.</item>
/// </list>
/// </summary>
public sealed class ChaseCameraState
{
    /// <summary>Translated pad button mask bound at <c>entity+0x44</c> (<c>800573A4.c:238</c>): <c>PadButtons.Select</c>.</summary>
    public const uint CameraButtonMask = 0x40000;

    /// <summary>MapZone flag marking zones that keep chase camera states 5 and 6 active (<c>80031B40.c:76</c>).</summary>
    public const byte CameraZoneFlag = 0x40;

    /// <summary>Number of chase camera preset states (<c>0..6</c>, wrapping at 7 to 0; <c>800569EC.c:233-234</c>).</summary>
    public const int PresetCount = 7;

    // Retail pitch delta in degrees: (entry.pitch - D_8009AD08[0].pitch) * 360 / 4096.
    // D_8009AD08[0].pitch = 0x14A (330), [5].pitch = 0x1AE (430, +100), [18].pitch = 0x0FF (255, -75).
    private const double DegreesPerPs1Angle = 360.0 / 4096.0;
    private const double State4ElevationDelta = (0x1AE - 0x14A) * DegreesPerPs1Angle;
    private const double State56ElevationDelta = (0x0FF - 0x14A) * DegreesPerPs1Angle;

    // Retail zoom shift along camera->axis70: zoom << 7 world units = (zoom << 7) / 16 = zoom * 8 model units
    // (800569EC.c:322,327,513; 1 model unit = 16 world units).
    private const int Zoom256ModelUnits = -(256 << 3); // -0x800
    private const int Zoom300ModelUnits = -(300 << 3); // -0x960

    private static readonly ChaseCameraPreset[] Presets =
    {
        new(0, 0x04, 0,  0.0,   0.0,                   0),
        new(1, 0x05, 0,  0.0,   0.0,                   Zoom256ModelUnits),
        new(2, 0x06, 0, -90.0,  0.0,                   0),
        new(3, 0x07, 0, -90.0,  0.0,                   Zoom256ModelUnits),
        new(4, 0x04, 5,  0.0,   State4ElevationDelta,  0),
        new(5, 0x08, 18, 0.0,   State56ElevationDelta, Zoom300ModelUnits),
        new(6, 0x0A, 18, -90.0, State56ElevationDelta, Zoom300ModelUnits),
    };

    private readonly record struct ViewPresetEntry(
        short Yaw,
        short Pitch,
        int Distance,
        int OffsetX,
        int OffsetY,
        int OffsetZ);

    // Retail D_8009AD08[0..18] (asm/us/main.s:161663-161758). Entries 0..8 get their boom
    // distance lazily from gComputeBoomDistance(pitch) (gResetActorAndPlaceView.c:198-206).
    private static readonly ViewPresetEntry[] ViewPresetTable =
    {
        new(0,                    0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0),
        new(0,                    0x0212, ComputeBoomDistance(0x0212), 0, 0,      0x2000),
        new(0,                    0x03A2, ComputeBoomDistance(0x03A2), 0, 0x4000, 0x2000),
        new(0x0400,               0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0x2000),
        new(0x0C00,               0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0x2000),
        new(0,                    0x01AE, ComputeBoomDistance(0x01AE), 0, 0x5000, 0),
        new(0x0200,               0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0x2000),
        new(0x0E00,               0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0x2000),
        new(0x0800,               0x014A, ComputeBoomDistance(0x014A), 0, 0x4000, 0x2000),
        new(0x0600,               0x0200, 0xB000,                      0, 0,      0),
        new(0x0A00,               0x0200, 0xB000,                      0, 0,      0),
        new(0x0E00,               0x0200, 0xB000,                      0, 0,      0),
        new(0x0200,               0x0200, 0xB000,                      0, 0,      0),
        new(0x0200,               0x0300, 0x9000,                      0, 0,      0),
        new(0x0600,               0x0300, 0x9000,                      0, 0,      0),
        new(0x0A00,               0x0300, 0x9000,                      0, 0,      0),
        new(unchecked((short)0xFE00), 0x0300, 0x9000,                  0, 0,      0),
        new(0,                    0x0200, 0xB000,                      0, 0,      0),
        new(0,                    0x00FF, -1,                          0, 0x5800, 0),
    };

    // Retail D_8009AEC4[0..6].indices (asm/us/main.s:161759-161800).
    private static readonly sbyte[][] PresetIndices =
    {
        new sbyte[] { 3, 0, 1, 2, -1 },
        new sbyte[] { 3, 0, 1, 2, -1 },
        new sbyte[] { 3, 0, 1, 2, -1 },
        new sbyte[] { 3, 0, 1, 2, -1 },
        new sbyte[] { 3, 5, 2, -1 },
        new sbyte[] { 3, 18, 0, 1, 2, -1 },
        new sbyte[] { 3, 18, 0, 1, 2, -1 },
    };

    /// <summary>Current chase camera preset state <c>0..6</c> (<c>info-&gt;state</c>, <c>800569EC.c:232-246</c>).</summary>
    public int State { get; set; }

    /// <summary>True once <see cref="PlaceAtSpawn"/> or <see cref="StepTransform"/> populated the camera record.</summary>
    public bool HasCamera { get; private set; }

    /// <summary>Active camera yaw (<c>gCamera-&gt;yaw</c> at <c>+0x20</c>, signed 12-bit).</summary>
    public int CameraYaw { get; private set; }

    /// <summary>Active camera pitch (<c>gCamera-&gt;pitch</c> at <c>+0x1C</c>, signed 12-bit).</summary>
    public int CameraPitch { get; private set; }

    /// <summary>Active camera eye (<c>gCamera-&gt;eye</c> at <c>+0x7C/+0x80/+0x84</c>, <c>gSetCameraPosition.c:54</c>).</summary>
    public (int X, int Y, int Z) Eye { get; private set; }

    /// <summary>
    /// Active camera eye before the two shake <c>gVectorMulAdd</c> displacements
    /// (<c>gUpdateChaseCamera.c:513-533</c>); equals <see cref="Eye"/> when no shake ran.
    /// </summary>
    public (int X, int Y, int Z) UnshakenEye { get; private set; }

    /// <summary>
    /// Row-major 16.16 camera rotation <c>gCamera-&gt;rotation</c> (<c>+0x58..+0x78</c>, built by
    /// <c>gBuildRotationMatrix(CameraYaw, CameraPitch, 0)</c> inside <c>gSetCameraRotation</c>).
    /// </summary>
    public ReadOnlySpan<int> Rotation => _rotation;

    /// <summary>Spring-eased follow height (<c>info+0xD4</c>, <c>gSpringFollowHeight.c:44-89</c>).</summary>
    public int FollowHeight { get; private set; }

    /// <summary>Zoom accumulator (<c>info-&gt;zoom</c> at <c>+0xA8</c>, <c>gUpdateChaseCamera.c:310-337</c>).</summary>
    public int Zoom { get; private set; }

    /// <summary>
    /// Current view slot <c>info-&gt;current</c> at <c>+0xA6</c>: the index this camera reads
    /// <c>D_8009AEC4[state].indices[+0xA6]</c> with (<c>gUpdateChaseCamera.c:365,374,387,402,420,433</c>).
    /// </summary>
    public int CurrentSlot => _currentSlot;

    /// <summary>
    /// Next view slot <c>info-&gt;next</c> at <c>+0xA7</c>: the candidate index the blocked-view walk
    /// steps and wraps to <c>2</c> on a negative entry (<c>gUpdateChaseCamera.c:235,403,407-408,420</c>).
    /// </summary>
    public int NextSlot => _nextSlot;

    /// <summary>
    /// Blocked-view timer <c>info-&gt;timer</c> at <c>+0xAA</c>: accumulates while the sight-line probe
    /// fails and restarts the walk past <c>120</c> (<c>gUpdateChaseCamera.c:237,375,382,385-386,422,427</c>).
    /// </summary>
    public int BlockedTimer => _blockedTimer;

    /// <summary>
    /// Active preset-placement slot <c>info-&gt;selected</c> at <c>+0x311</c> (<c>s8</c>):
    /// <c>17</c> while <c>info-&gt;lock</c> (<c>+0xA0</c>, set by <c>gUpdateResupplyEntity.c:175,187</c>)
    /// is non-zero, a clear random preset <c>9..16</c> (or <c>-1</c> if all eight are blocked) from
    /// <c>gFindClearCameraPreset</c> while <c>info-&gt;mode</c> (<c>+0xC0</c>, <see cref="MechBody.Lock"/>)
    /// is non-zero outside Precinct Assault (<c>gGameSession-&gt;mode != 1</c>), and <c>0</c> otherwise
    /// (<c>gUpdateChaseCamera.c:263-271,296-299</c>).
    /// </summary>
    public int SelectedPreset => _selectedPreset;

    /// <summary>Whether the last update took the preset cut rather than the normal chase pass.</summary>
    public bool UsedPresetCut { get; private set; }

    /// <summary>
    /// The <c>+0xAE</c> s16 word of the player's <c>+0xAC</c> control block: the HUD objective-label
    /// timer <c>gDrawInGameHud</c> gates on (<c>gDrawInGameHud.c:204-208</c>) and the same word
    /// <c>gUpdateChaseCamera</c> counts down (<c>gUpdateChaseCamera.c:339-351</c>). Spawn stores
    /// <c>900</c> (<c>gResetActorAndPlaceView.c:247</c> <c>fieldAE = 0x384</c>), Select-button preset
    /// cycling restores <c>900</c> (<c>gUpdateChaseCamera.c:232-238</c>), and player command
    /// <c>0x61</c> restarts it (<c>gDispatchQueuedPlayerCommands.c:94</c>). The setter writes the
    /// stored s16 word, like the command's halfword store.
    /// </summary>
    public int Cooldown
    {
        get => unchecked((short)_cooldown);
        set => _cooldown = unchecked((short)value);
    }

    /// <summary>
    /// The chase-camera words player command <c>0x61</c> stores in the same <c>+0xAC</c> control
    /// block as the objective label: current <c>+0xA6</c> = 1, next <c>+0xA7</c> = 1, blocked-view
    /// timer <c>+0xAA</c> = 0 (<c>gDispatchQueuedPlayerCommands.c:91-93</c>). Those are the words
    /// <c>gUpdateChaseCamera</c> reads and writes (<c>gUpdateChaseCamera.c:365-433</c>); the same
    /// 1/1/0 pattern is what actor placement stores at spawn
    /// (<c>gResetActorAndPlaceView.c:272-274</c>) and what <c>gPlacePlayerViews</c> re-stores after
    /// forcing a view (<c>gPlacePlayerViews.c:116-119</c>).
    /// </summary>
    public void ArmCommandWords()
    {
        _currentSlot = 1;
        _nextSlot = 1;
        _blockedTimer = 0;
    }

    private int _followAccum;
    private int _offsetX, _offsetY, _offsetZ;
    private int _currentSlot = 1;
    private int _nextSlot = 1;
    private int _blockedTimer;
    private sbyte _selectedPreset;
    private int _cooldown = 900;
    private int _halfTickAccum;
    // gCamera->rotation (+0x58..+0x78): three row-major 16.16 axes built by gBuildRotationMatrix.
    // Axis58 = [0..2] (+0x58), Axis64 = [3..5] (+0x64), Axis70 = [6..8] (+0x70).
    private readonly int[] _rotation = new int[9];

    /// <summary>
    /// Current camera words mapped into the <c>*gCamera</c> layout (<c>gSetCameraRotation.c:49-50</c>,
    /// <c>gSetCameraPosition.c:54</c>, <c>gUpdateCameraAnchor.c:4-13</c>).
    /// </summary>
    public CameraGroundAnchorCamera AnchorCamera =>
        new(_rotation[6], _rotation[7], _rotation[8], Eye.X, Eye.Y, Eye.Z);

    /// <summary>
    /// The shake charge <c>info+0xD0</c>: <c>gAddCameraShake</c> (func_80057358, called from
    /// <c>gApplyPlayerHealthDamage.c:130</c>) raises it and <c>gUpdateChaseCamera</c>
    /// (<c>800569EC.c:516-540</c>) decays and consumes it.
    /// </summary>
    public int Shake { get; private set; }

    /// <summary>
    /// The mission's primary stream <c>func_80019668</c> the shake jitter draws from
    /// (<c>gUpdateChaseCamera.c:525,531</c>, listed in <c>gAdvancePrimaryPrng.c</c>). A level hands
    /// its one per-level generator here (todo 246); a standalone camera keeps its own
    /// default-seeded instance.
    /// </summary>
    public RetailRandom Random { get; set; } = new();

    /// <summary>
    /// The two jitter offsets of the last camera update in C order: <c>Axis64</c> along camera
    /// <c>+0x64</c> and <c>Axis58</c> along <c>+0x58</c> (<c>gUpdateChaseCamera.c:525-533</c>).
    /// Retail draws them inside the update, once per camera update; the renderer maps these stored
    /// offsets instead of drawing a fresh pair per view.
    /// </summary>
    public (int Axis64, int Axis58) ShakeOffsets { get; private set; }

    /// <summary>
    /// The last update's +0x64 displacement in world units, using its recorded 16.16
    /// camera axis and the signed middle-product rounding of gVectorMulAdd.c:47-75.
    /// It remains valid after the update decays the charge to zero.
    /// </summary>
    public (int X, int Y, int Z) ShakeAxis64Displacement =>
        VectorMulAdd(default, _rotation[3], _rotation[4], _rotation[5], unchecked(ShakeOffsets.Axis64 << 3));

    /// <summary>
    /// The last update's +0x58 displacement in world units: the second <c>gVectorMulAdd</c> of the
    /// shake block (<c>gUpdateChaseCamera.c:529-533</c>), axis58 scaled by the second random
    /// <c>&lt;&lt; 3</c> with the same signed middle-product rounding. It remains valid after the
    /// update decays the charge to zero.
    /// </summary>
    public (int X, int Y, int Z) ShakeAxis58Displacement =>
        VectorMulAdd(default, _rotation[0], _rotation[1], _rotation[2], unchecked(ShakeOffsets.Axis58 << 3));

    /// <summary>Four-phase button edge state (<c>info+0x48</c>, <c>8005780C.c:43-56</c>); starts at <see cref="WeaponInput.PhaseIdle"/> (2).</summary>
    public int ButtonPhase { get; private set; } = WeaponInput.PhaseIdle;

    /// <summary>Returns the retail preset parameters for <paramref name="state"/> (<c>0..6</c>).</summary>
    public static ChaseCameraPreset GetPreset(int state)
    {
        int normalized = ((state % PresetCount) + PresetCount) % PresetCount;
        return Presets[normalized];
    }

    /// <summary>Resets state and button edge phase to actor-spawn defaults (<c>800573A4.c:237-243</c>).</summary>
    public void Reset()
    {
        State = 0;
        ButtonPhase = WeaponInput.PhaseIdle;
        Shake = 0;
        ShakeOffsets = default;
        HasCamera = false;
        CameraYaw = 0;
        CameraPitch = 0;
        Eye = default;
        UnshakenEye = default;
        FollowHeight = 0;
        Zoom = 0;
        _followAccum = 0;
        _offsetX = _offsetY = _offsetZ = 0;
        _currentSlot = 1;
        _nextSlot = 1;
        _blockedTimer = 0;
        _selectedPreset = 0;
        _cooldown = 900;
        _halfTickAccum = 0;
        Array.Clear(_rotation);
    }

    /// <summary>
    /// Initializes the chase camera at player spawn (<c>gResetActorAndPlaceView</c>,
    /// <c>src/game/gameplay-ai/gResetActorAndPlaceView.c:237-289</c>). Retail clears the
    /// form-change progress word (<c>state+0xBC</c>) to 0 before the spawn eye call
    /// (<c>gResetActorAndPlaceView.c:241,278-281</c>), so the spawn eye always passes
    /// <c>gComputeCameraEye</c>'s <c>arg8</c> height bias 0; the hover value 0x10000 is written
    /// only afterwards by <c>gResetCompoundEntityAnimation.c:127-129</c>, called at the end of
    /// <c>gInitPlayerUnit</c>. <paramref name="heightBias"/> remains for callers that place a
    /// camera outside the retail spawn path.
    /// </summary>
    public void PlaceAtSpawn(int posX, int posY, int posZ, int heading, int heightBias = 0)
    {
        Reset();
        var entry = ViewPresetTable[PresetIndices[0][1]];
        int yaw = unchecked(heading + entry.Yaw);
        Eye = ComputeCameraEye(posX, posY, posZ, heading, yaw, entry.Pitch, entry.Distance,
            entry.OffsetX, entry.OffsetY, entry.OffsetZ, zoom: 0, heightBias: heightBias);
        UnshakenEye = Eye;
        SetCameraRotation(yaw, entry.Pitch);
        _offsetX = entry.OffsetX;
        _offsetY = entry.OffsetY;
        _offsetZ = entry.OffsetZ;
        FollowHeight = posY;
        _followAccum = 0;
        HasCamera = true;
    }

    /// <summary>
    /// One player's half of <c>gPlacePlayerViews</c> (<c>func_80056634</c>,
    /// <c>gPlacePlayerViews.c:95-119</c>): the view of the focus entity through the preset its control
    /// byte +0x11E names, without easing. The table <c>D_8009ACF4</c> starts one 20-byte entry before
    /// <c>D_8009AD08</c>, so byte <c>n</c> is entry <c>n - 1</c> of <see cref="ViewPresetTable"/>. The
    /// stored yaw is the focus heading alone (<c>:112</c>); only the eye takes the preset's yaw.
    /// </summary>
    /// <remarks>
    /// Byte 0 and bytes past the 19 entries read neighbouring data in retail. Byte 0 is no usable record
    /// anyway: the next <c>gUpdateChaseCamera</c> takes state -1 and follows an index pointer read from
    /// that data (<c>gUpdateChaseCamera.c:282,303-308</c>, word 0x02050104 at 0x8009AEBC). Such a byte
    /// leaves the view as it is here.
    /// </remarks>
    public void PlaceAtFocus((int X, int Y, int Z) position, short heading, sbyte state, int heightBias)
    {
        int index = state - 1;
        if ((uint)index >= (uint)ViewPresetTable.Length) return;
        var entry = ViewPresetTable[index];
        Eye = ComputeCameraEye(position.X, position.Y, position.Z, heading, unchecked(heading + entry.Yaw),
            entry.Pitch, entry.Distance, entry.OffsetX, entry.OffsetY, entry.OffsetZ, Zoom, heightBias,
            focusActive: true);
        UnshakenEye = Eye;
        ShakeOffsets = default;
        SetCameraRotation(heading, entry.Pitch);
        ArmCommandWords();
        HasCamera = true;
    }

    /// <summary>
    /// Updates the camera transform for one frame (<c>gUpdateChaseCamera</c>,
    /// <c>src/game/gpu-2d-hud/gUpdateChaseCamera.c:249-564</c>): spring follow height, the
    /// <c>selected &gt; 0</c> preset-placement branch (<c>gUpdateChaseCamera.c:263-299</c>:
    /// preset <c>17</c> when <paramref name="presetLock"/> / <c>info-&gt;lock</c> at <c>+0xA0</c> is
    /// non-zero, or a clear random preset <c>9..16</c> from <c>gFindClearCameraPreset</c>
    /// (<c>gFindClearCameraPreset.c:54-79</c>) while <paramref name="formLock"/> / <c>info-&gt;mode</c>
    /// at <c>+0xC0</c> is non-zero with <paramref name="gameMode"/> (<c>gGameSession-&gt;mode</c>)
    /// <c>!= 1</c>, committed directly through <c>gPlaceCameraFromPreset</c>
    /// (<c>gPlaceCameraFromPreset.c:72-86</c>) with <c>Zoom</c> (<c>+0xA8</c>) and
    /// <paramref name="heightBias"/> (<c>+0xBC</c>)), and otherwise the normal chase-camera pass:
    /// sight-line fallback, yaw/pitch smoothing, offset lerp, <c>gComputeCameraEye</c> with
    /// <paramref name="heightBias"/> (<c>info-&gt;distance</c> / <c>state+0xBC</c> /
    /// <c>MechBody.Progress</c>, <c>gUpdateChaseCamera.c:371,399,418,511</c>),
    /// <c>gSetCameraRotation</c>, zoom shift, shake jitter, and <c>gSetCameraPosition</c>.
    /// </summary>
    public void StepTransform(
        int posX,
        int posY,
        int posZ,
        (int X, int Y, int Z) aimPoint,
        int heading,
        int elapsed,
        LevelMap? map = null,
        int heightBias = 0,
        int formLock = 0,
        int gameMode = 1,
        ushort presetLock = 0,
        (int X, int Y, int Z, short Heading, sbyte State)? focus = null)
    {
        int speed = unchecked(elapsed + _halfTickAccum) >> 1;
        _halfTickAccum = unchecked(elapsed + _halfTickAccum) & 1;

        int followY = SpringFollowHeight(posY, elapsed, speed);

        // gUpdateChaseCamera.c:263-271, 296-299: preset-placement cut while resupply-locked
        // (info->lock +0xA0 != 0 -> preset 17) or form-changing outside Precinct Assault
        // (info->mode +0xC0 != 0 && gGameSession->mode != 1 -> gFindClearCameraPreset 9..16).
        if (presetLock != 0)
        {
            _selectedPreset = 17;
        }
        else if (formLock != 0 && gameMode != 1)
        {
            if (_selectedPreset == 0)
                _selectedPreset = (sbyte)FindClearCameraPreset(aimPoint, heading, map, heightBias, focus.HasValue);
        }
        else if (_selectedPreset != 0)
        {
            _selectedPreset = 0;
        }

        // gUpdateChaseCamera.c:275-285 overrides only the local values; info->selected survives.
        int state = State;
        if (focus is { } active)
        {
            (posX, followY, posZ) = (active.X, active.Y, active.Z);
            aimPoint = (active.X, active.Y, active.Z); // local.previous = local.position
            heading = active.Heading;
            state = active.State - 1;
        }
        UsedPresetCut = focus is null && _selectedPreset > 0;
        if (UsedPresetCut)
        {
            PlaceCameraFromPreset(aimPoint, heading, _selectedPreset, heightBias);
            return;
        }

        state = ((state % PresetCount) + PresetCount) % PresetCount;
        var indices = PresetIndices[state];
        uint flags = Presets[state].Flags;

        if ((flags & 9) != 0)
        {
            Zoom = unchecked((short)(Zoom + elapsed));
            int limit = (flags & 1) != 0 ? 256 : 300;
            if (Zoom > limit) Zoom = limit;
        }
        else
        {
            Zoom = unchecked((short)(Zoom - elapsed));
            if (Zoom < 0) Zoom = 0;
        }

        // gUpdateChaseCamera.c:339-351: the s16 +0xAE gate, the (u16) decrement and the low-16-bit store.
        if (_cooldown > 0)
            _cooldown = unchecked((short)(_cooldown - elapsed));

        if ((flags & 2) != 0)
            heading = -1024;

        if ((flags & 4) != 0 && map is not null)
        {
            var probe = ViewPresetTable[indices[_currentSlot]];
            // gUpdateChaseCamera.c:371: arg8 = info->distance (state+0xBC / MechBody.Progress).
            var testEye = ComputeCameraEye(posX, followY, posZ, heading,
                unchecked(heading + probe.Yaw), probe.Pitch, probe.Distance,
                probe.OffsetX, probe.OffsetY, probe.OffsetZ, Zoom, heightBias, focus.HasValue);
            int blocked = TestCameraSightLine(map, aimPoint, testEye);
            if (blocked != 0 || _currentSlot != 1)
            {
                _blockedTimer = unchecked((short)(_blockedTimer + elapsed));
                if (_blockedTimer > 120)
                {
                    _blockedTimer = 0;
                    if (_currentSlot != 1)
                    {
                        var primary = ViewPresetTable[indices[1]];
                        // gUpdateChaseCamera.c:399: arg8 = info->distance (state+0xBC / MechBody.Progress).
                        var primaryEye = ComputeCameraEye(posX, followY, posZ, heading,
                            unchecked(heading + primary.Yaw), primary.Pitch, primary.Distance,
                            primary.OffsetX, primary.OffsetY, primary.OffsetZ, Zoom, heightBias, focus.HasValue);
                        if (TestCameraSightLine(map, aimPoint, primaryEye) == 0)
                        {
                            blocked = 0;
                            _currentSlot = 1;
                            _nextSlot = 1;
                        }
                    }
                    if (blocked != 0)
                    {
                        _nextSlot++;
                        if (indices[_nextSlot] < 0) _nextSlot = 2;
                        var candidate = ViewPresetTable[indices[_nextSlot]];
                        // gUpdateChaseCamera.c:418: arg8 = info->distance (state+0xBC / MechBody.Progress).
                        var candidateEye = ComputeCameraEye(posX, followY, posZ, heading,
                            unchecked(heading + candidate.Yaw), candidate.Pitch, candidate.Distance,
                            candidate.OffsetX, candidate.OffsetY, candidate.OffsetZ, Zoom, heightBias, focus.HasValue);
                        if (TestCameraSightLine(map, aimPoint, candidateEye) == 0)
                            _currentSlot = _nextSlot;
                        else
                            _blockedTimer = 120;
                    }
                }
            }
            else
            {
                _blockedTimer = 0;
            }
        }

        var offset = ViewPresetTable[indices[_currentSlot]];
        int yaw = EaseAngleShortest(CameraYaw, unchecked(heading + offset.Yaw), speed);
        int pitch = EaseAngleShortest(CameraPitch, offset.Pitch, speed);

        int pitchRate = (elapsed << 9) >> 8;
        int oldPitch = CameraPitch;
        if (pitch > oldPitch)
        {
            if (pitch - oldPitch > pitchRate) pitch = oldPitch + pitchRate;
        }
        else if (oldPitch - pitch > pitchRate)
        {
            pitch = oldPitch - pitchRate;
        }

        yaw &= 0xFFF;
        if (yaw >= 0x800) yaw -= 0x1000;
        int normalYaw = CameraYaw & 0xFFF;
        if (normalYaw >= 0x800) normalYaw -= 0x1000;
        CameraYaw = normalYaw;
        int yawDiff = normalYaw - yaw;
        if (Math.Abs(yawDiff) >= 0x800)
            yaw += yawDiff > 0 ? 0x1000 : -0x1000;

        int yawRate = (elapsed << 10) >> 8;
        int oldYaw = CameraYaw;
        if (yaw > oldYaw)
        {
            if (yaw - oldYaw > yawRate) yaw = oldYaw + yawRate;
        }
        else if (oldYaw - yaw > yawRate)
        {
            yaw = oldYaw - yawRate;
        }

        int distance = ComputeBoomDistance(pitch);
        int dx = unchecked(offset.OffsetX - _offsetX);
        int dy = unchecked(offset.OffsetY - _offsetY);
        int dz = unchecked(offset.OffsetZ - _offsetZ);
        int length = NormalizeGetLength(ref dx, ref dy, ref dz);
        int offsetRate = (elapsed * 5 << 8) >> 4;
        if (length < offsetRate)
        {
            _offsetX = offset.OffsetX;
            _offsetY = offset.OffsetY;
            _offsetZ = offset.OffsetZ;
        }
        else
        {
            _offsetX = unchecked(_offsetX + MechMath.Fmul(dx, offsetRate));
            _offsetY = unchecked(_offsetY + MechMath.Fmul(dy, offsetRate));
            _offsetZ = unchecked(_offsetZ + MechMath.Fmul(dz, offsetRate));
        }

        // gUpdateChaseCamera.c:511: arg8 = info->distance (state+0xBC / MechBody.Progress).
        var eye = ComputeCameraEye(posX, followY, posZ, heading, yaw, pitch, distance,
            _offsetX, _offsetY, _offsetZ, Zoom, heightBias, focus.HasValue);
        SetCameraRotation(yaw, pitch);
        eye = VectorMulAdd(eye, _rotation[6], _rotation[7], _rotation[8], unchecked(Zoom << 7));
        UnshakenEye = eye;
        // The shake draws both func_80019668 values right here, inside the camera update
        // (gUpdateChaseCamera.c:516-533, called from gUpdatePlayerEntity.c:292), so they take their
        // place in the primary stream in frame order. The renderer reuses the stored pair.
        ShakeOffsets = Shake != 0 ? ShakeJitter() : default;
        if (Shake != 0)
        {
            eye = VectorMulAdd(eye, _rotation[3], _rotation[4], _rotation[5], unchecked(ShakeOffsets.Axis64 << 3));
            eye = VectorMulAdd(eye, _rotation[0], _rotation[1], _rotation[2], unchecked(ShakeOffsets.Axis58 << 3));
        }
        Eye = eye;
        HasCamera = true;
    }

    /// <summary>
    /// <c>gFindClearCameraPreset</c> (<c>func_80056870</c>,
    /// <c>src/game/gpu-2d-hud/gFindClearCameraPreset.c:54-79</c>): picks a starting slot
    /// <c>(func_80019668() &amp; 7) + 9</c>, tests up to 8 presets <c>9..16</c> (wrapping
    /// <c>16 -&gt; 9</c>) via <c>gPlaceCameraFromPreset(..., apply: 0)</c> and
    /// <c>gTestCameraSightLine</c> from <paramref name="aimPoint"/> (<c>object +0x5C</c>), and
    /// returns the first unblocked slot or <c>-1</c>.
    /// </summary>
    private int FindClearCameraPreset(
        (int X, int Y, int Z) aimPoint, int heading, LevelMap? map, int heightBias, bool focusActive)
    {
        int slot = (Random.Next() & 7) + 9;
        int blocked = 0;
        for (int tries = 8; tries > 0; tries--)
        {
            var outEye = ComputePresetEye(aimPoint, heading, slot, heightBias, focusActive);
            blocked = map is not null ? TestCameraSightLine(map, aimPoint, outEye) : 0;
            if (blocked == 0)
                break;
            slot++;
            if (slot >= 17)
                slot = 9;
        }
        return blocked != 0 ? -1 : slot;
    }

    /// <summary>
    /// <c>gPlaceCameraFromPreset</c> (<c>func_8005678C</c>,
    /// <c>src/game/gpu-2d-hud/gPlaceCameraFromPreset.c:72-86</c>) with <c>apply = 0</c>: computes
    /// the camera eye from <paramref name="aimPoint"/> (<c>object +0x5C</c>),
    /// <paramref name="heading"/> (<c>object +0xB0</c>), <c>D_8009AD08[index]</c>,
    /// <see cref="Zoom"/> (<c>info +0xA8</c>), and <paramref name="heightBias"/> (<c>info +0xBC</c>).
    /// </summary>
    private (int X, int Y, int Z) ComputePresetEye(
        (int X, int Y, int Z) aimPoint, int heading, int index, int heightBias, bool focusActive = false)
    {
        var entry = ViewPresetTable[index];
        int signedHeading = unchecked((short)heading);
        return ComputeCameraEye(
            aimPoint.X, aimPoint.Y, aimPoint.Z,
            signedHeading, unchecked(signedHeading + entry.Yaw), entry.Pitch, entry.Distance,
            entry.OffsetX, entry.OffsetY, entry.OffsetZ,
            Zoom, heightBias, focusActive);
    }

    /// <summary>
    /// <c>gPlaceCameraFromPreset</c> (<c>func_8005678C</c>,
    /// <c>src/game/gpu-2d-hud/gPlaceCameraFromPreset.c:72-86</c>) with <c>apply = 1</c>: places the
    /// active camera rotation and eye directly and skips zoom shift and shake jitter/decay
    /// (<c>gUpdateChaseCamera.c:296-299</c> <c>goto done</c>).
    /// </summary>
    private void PlaceCameraFromPreset(
        (int X, int Y, int Z) aimPoint, int heading, int index, int heightBias)
    {
        var entry = ViewPresetTable[index];
        int signedHeading = unchecked((short)heading);
        var eye = ComputePresetEye(aimPoint, signedHeading, index, heightBias);
        SetCameraRotation(unchecked(signedHeading + entry.Yaw), entry.Pitch);
        UnshakenEye = eye;
        ShakeOffsets = default;
        Eye = eye;
        HasCamera = true;
    }

    private void SetCameraRotation(int yaw, int pitch)
    {
        // gSetCameraRotation (func_80017860, gSetCameraRotation.c:49-53): writes gCamera->rotation (+0x58..+0x78)
        // via gBuildRotationMatrix(yaw, pitch, 0), plus pitch (+0x1C) and yaw (+0x20).
        MechWalker.RotationMatrix(yaw, pitch, 0, _rotation);
        CameraPitch = pitch;
        CameraYaw = yaw;
    }

    private int SpringFollowHeight(int targetY, int elapsed, int speed)
    {
        int delta = unchecked(targetY - FollowHeight);
        int value = targetY;
        if (delta != 0)
        {
            int v = unchecked(delta << 3);
            int step = MechMath.Fmul(v, v);
            v = MechMath.Fmul(step, v);
            int rounded = v < 0 ? unchecked(v + 7) : v;
            v = rounded >> 3;
            if ((v ^ _followAccum) < 0) _followAccum = 0;
            for (int i = speed; i > 0; i--)
                _followAccum = unchecked(_followAccum + v);
            step = (_followAccum >> 14) * elapsed;
            if (Math.Abs(step) < 256) step = 0;
            if (Math.Abs(delta) < Math.Abs(step)) step = delta;
            value = unchecked(FollowHeight + step);
        }
        else
        {
            _followAccum = 0;
        }
        FollowHeight = value;
        return value;
    }

    /// <summary>
    /// Test seam for the spring of <c>gSpringFollowHeight</c> (func_80056530,
    /// <c>src/game/gpu-2d-hud/gSpringFollowHeight.c:44-89</c>): seeds the camera words <c>+0xD4</c>
    /// and <c>+0xD8</c>, then runs that retail path once and reports the returned value, the stored
    /// height and the stored velocity accumulator.
    /// </summary>
    internal (int Returned, int Height, int Accum) SpringFollowHeightProbe(
        int height, int accum, int targetY, int elapsed, int speed)
    {
        FollowHeight = height;
        _followAccum = accum;
        int returned = SpringFollowHeight(targetY, elapsed, speed);
        return (returned, FollowHeight, _followAccum);
    }

    /// <summary>
    /// The retail spring state words <c>+0xD4</c> (height) and <c>+0xD8</c> (velocity accumulator)
    /// left by <see cref="PlaceAtSpawn"/> or <see cref="StepTransform"/>.
    /// </summary>
    internal (int Height, int Accum) SpringFollowState => (FollowHeight, _followAccum);

    /// <summary>gComputeBoomDistance (func_800564A8, gComputeBoomDistance.c:38-59).</summary>
    public static int ComputeBoomDistance(int pitch)
    {
        int value = unchecked(0x10000 - (((pitch - 0x14A) << 16) / 600));
        value = unchecked(0x10000 - MechMath.Fmul(value, value));
        int r = unchecked(MechMath.Fmul(0x20000, value) + 0xD800);
        return r <= 0x8FFF ? 0x9000 : r;
    }

    /// <summary>
    /// <c>gEaseAngleShortest</c> (<c>func_8005605C</c>,
    /// <c>src/game/gpu-2d-hud/gEaseAngleShortest.c:49-83</c>): folds both angles to signed
    /// <c>-0x800..0x7FF</c>, shifts <paramref name="current"/> by <c>+/-0x1000</c> when the absolute
    /// signed gap is <c>&gt;= 0x800</c> (exactly half a turn included), applies
    /// <c>current = (current * 31 + target) / 32</c> <paramref name="steps"/> times, then breaks an
    /// integer-rounding stall with a linear step of at most <c>|difference|</c> capped by
    /// <paramref name="steps"/>. The result is returned signed-folded, not re-masked. Called before
    /// the rate limits at <c>gUpdateChaseCamera.c:438-450</c>. Internal only to pin the arithmetic
    /// from tests.
    /// </summary>
    internal static int EaseAngleShortest(int current, int target, int steps)
    {
        current &= 0xFFF;
        if (current >= 0x800) current -= 0x1000;
        target &= 0xFFF;
        if (target >= 0x800) target -= 0x1000;
        int difference = target - current;
        if (Math.Abs(difference) >= 0x800)
            current += difference > 0 ? 0x1000 : -0x1000;
        int start = current;
        for (int i = steps; i > 0; i--)
            current = (current * 31 + target) / 32;
        if (current == start && current != target)
        {
            if (difference < 0)
            {
                if (-difference < steps) steps = -difference;
                current -= steps;
            }
            else
            {
                if (difference < steps) steps = difference;
                current += steps;
            }
        }
        return current;
    }

    private static int NormalizeGetLength(ref int x, ref int y, ref int z)
    {
        int ax = x < 0 ? unchecked(-x) : x;
        int ay = y < 0 ? unchecked(-y) : y;
        int az = z < 0 ? unchecked(-z) : z;
        int m = Math.Max(ax, Math.Max(ay, az));
        if (m < 0x200)
        {
            x <<= 10; y <<= 10; z <<= 10;
        }
        else if (m > 0x800000)
        {
            x >>= 10; y >>= 10; z >>= 10;
        }
        int sum = unchecked(MechMath.Fmul(x, x) + MechMath.Fmul(y, y) + MechMath.Fmul(z, z));
        int len = MechMath.Sqrt12(sum);
        int t = len << 2;
        if (t >= 2)
        {
            int scale = unchecked((int)(0x80000000u / (uint)(t >> 1)));
            x = MechMath.Fmul(x, scale);
            y = MechMath.Fmul(y, scale);
            z = MechMath.Fmul(z, scale);
        }
        if (m < 0x200) t >>= 10;
        else if (m > 0x800000) t = len << 12;
        return t;
    }

    /// <summary>
    /// <c>gVectorMulAdd</c> (<c>func_8001AC28</c>, <c>src/game/utilities/gVectorMulAdd.c:41-76</c>):
    /// <c>out = a + b * scale</c> per component, with <c>b * scale</c> the middle 32 bits of the
    /// signed 64-bit product (<c>(hi &lt;&lt; 16) | (lo &gt;&gt; 16)</c>, i.e. <c>MechMath.Fmul</c>), so a
    /// negative fractional product floors. Moves the eye along <c>camera-&gt;axis70</c> by
    /// <c>zoom &lt;&lt; 7</c> and along <c>axis64</c>/<c>axis58</c> by the shake offsets
    /// (<c>gUpdateChaseCamera.c:513-533</c>). Internal only to pin the arithmetic from tests.
    /// </summary>
    internal static (int X, int Y, int Z) VectorMulAdd((int X, int Y, int Z) a, int bx, int by, int bz, int scale) =>
        (unchecked(a.X + MechMath.Fmul(bx, scale)),
         unchecked(a.Y + MechMath.Fmul(by, scale)),
         unchecked(a.Z + MechMath.Fmul(bz, scale)));

    private static (int X, int Y, int Z) ComputeCameraEye(
        int posX, int posY, int posZ,
        int heading, int angle, int pitch, int distance,
        int offsetX, int offsetY, int offsetZ,
        int zoom, int heightBias, bool focusActive = false)
    {
        var (sinH, cosH) = MechMath.SinCos(heading);
        int f = 0x100 - (zoom / 2);
        int vx = (offsetX * f) / 256;
        int vy = (offsetY * f) / 256 - ((heightBias * 21 * 256) >> 16);
        int vz = (offsetZ * f) / 256;
        vy = unchecked(vy + posY);
        distance = unchecked(distance + posY / 2);
        // gComputeCameraEye.c:120-124 clears the offset after adding the target height.
        if (focusActive) vx = vy = vz = 0;

        var (sinP, cosP) = MechMath.SinCos(pitch);
        int scale;
        if (cosP > 0)
        {
            scale = sinP > 0
                ? CameraGroundAnchor.Fmulu(cosP, 0x80000000u / (uint)(sinP >> 1))
                : -CameraGroundAnchor.Fmulu(cosP, 0x80000000u / (uint)((-sinP) >> 1));
        }
        else
        {
            scale = sinP <= 0
                ? CameraGroundAnchor.Fmulu(-cosP, 0x80000000u / (uint)((-sinP) >> 1))
                : -CameraGroundAnchor.Fmulu(-cosP, 0x80000000u / (uint)(sinP >> 1));
        }
        scale = MechMath.Fmul(unchecked(distance - vy), scale);
        if (scale < 0) scale = unchecked(-scale);

        int rx = unchecked(MechMath.Fmul(cosH, vz) - MechMath.Fmul(sinH, vx));
        int rz = unchecked(MechMath.Fmul(sinH, vz) + MechMath.Fmul(cosH, vx));
        var (sinA, cosA) = MechMath.SinCos(angle);
        int outX = unchecked(rz + posX - MechMath.Fmul(scale, sinA));
        int outZ = unchecked((rx + posZ) - MechMath.Fmul(scale, cosA));
        return (outX, distance, outZ);
    }

    private static int TestCameraSightLine(LevelMap map, (int X, int Y, int Z) from, (int X, int Y, int Z) to)
    {
        var start = new Vec3(from.X, from.Y, from.Z);
        var end = new Vec3(to.X, to.Y, to.Z);
        var mid = new Vec3((start.X + end.X) >> 1, (start.Y + end.Y) >> 1, (start.Z + end.Z) >> 1);
        if (start.Y <= 0x7FFF)
        {
            while (mid.Y > 0x8000)
            {
                end = mid;
                mid = new Vec3((start.X + end.X) >> 1, (start.Y + end.Y) >> 1, (start.Z + end.Z) >> 1);
            }
        }
        var ray = MechCollision.Ray(map, end, start, floors: true, callerS1: 1);
        if ((ray.Result & 0x8000) != 0 && ray.Hit is { } hit)
        {
            ray = MechCollision.Ray(map, start, hit, floors: true, callerS1: 1);
            if ((ray.Result & 0x8000) != 0)
                return 0;
        }
        return ray.Result;
    }

    /// <summary>
    /// <c>gAddCameraShake</c> (func_80057358, <c>src/game/gameplay-ai/gAddCameraShake.c</c>): the
    /// charge is only raised while it sits below 0x100, the amount is divided by four and capped
    /// at 0xFF before it is added.
    /// </summary>
    public void AddShake(int amount)
    {
        if (Shake >= 0x100) return;
        amount /= 4;
        if (amount >= 0x100) amount = 0xFF;
        Shake += amount;
    }

    /// <summary>
    /// The decay of <c>gUpdateChaseCamera</c> (<c>src/game/gpu-2d-hud/gUpdateChaseCamera.c:535-540</c>):
    /// a positive charge drops by the frame's elapsed ticks and clamps at zero.
    /// </summary>
    public void DecayShake(int elapsed)
    {
        if (Shake > 0) Shake = Shake > elapsed ? Shake - elapsed : 0;
    }

    /// <summary>
    /// The view jitter of <c>gUpdateChaseCamera</c> (<c>gUpdateChaseCamera.c:516-533</c>): a non-zero
    /// charge (capped at 255) becomes its highest power-of-two bit as a mask, and two draws of
    /// <c>func_80019668</c> (<see cref="Random"/>) in <c>[-mask/2, mask/2)</c> are the offsets along
    /// the camera axes +0x64 and +0x58, drawn in that C order. A zero charge yields no jitter and
    /// draws nothing.
    /// </summary>
    public (int Axis64, int Axis58) ShakeJitter()
    {
        int t = Shake;
        if (t <= 0) return (0, 0);
        if (t >= 256) t = 255;
        int mask = 1 << (31 - int.LeadingZeroCount(t));
        return ((Random.Next() & (mask - 1)) - mask / 2,
                (Random.Next() & (mask - 1)) - mask / 2);
    }

    /// <summary>
    /// Four-phase button edge decoder (<c>gDecodeButtonEdge</c>, <c>src/game/8005780C.c:43-56</c>).
    /// Returns <see cref="WeaponInput.PhasePressed"/> (0) only on the leading press edge from idle (2).
    /// </summary>
    public static int DecodeButtonEdge(uint translatedPadWord, uint mask, int phase)
    {
        if ((translatedPadWord & mask) != 0)
            return phase == WeaponInput.PhaseIdle ? WeaponInput.PhasePressed : WeaponInput.PhaseHeld;
        if (phase == WeaponInput.PhaseHeld) return WeaponInput.PhaseReleased;
        return phase != WeaponInput.PhaseIdle ? WeaponInput.PhaseIdle : phase;
    }

    /// <summary>Cycles the chase camera preset state <c>0..6</c> wrapping at <c>7</c> to <c>0</c> (<c>800569EC.c:233-234</c>).</summary>
    public void CyclePreset()
    {
        State++;
        if (State == PresetCount) State = 0;
    }

    /// <summary>
    /// Runs one frame of preset selection and MapZone overlap gating (<c>gUpdateChaseCamera</c>,
    /// <c>src/game/800569EC.c:228-246</c>).
    /// </summary>
    public int Step(uint translatedPadWord, IReadOnlyList<PurchasePad>? zones, int x, int z, int radius, bool frozen = false)
    {
        ButtonPhase = DecodeButtonEdge(translatedPadWord, CameraButtonMask, ButtonPhase);
        if (ButtonPhase == WeaponInput.PhasePressed && !frozen)
        {
            CyclePreset();
            _nextSlot = 1;
            _currentSlot = 1;
            _blockedTimer = 0;
            _cooldown = 900;
        }
        return ApplyCameraZoneOverlap(zones, x, z, radius);
    }

    /// <summary>
    /// Falls back to state 0 when the camera is in state 5 or 6 and no linked flag-0x40 MapZone
    /// overlaps the radius-expanded query position (<c>800569EC.c:240-246</c>, <c>80031B40.c:74-89</c>).
    /// </summary>
    public int ApplyCameraZoneOverlap(IReadOnlyList<PurchasePad>? zones, int x, int z, int radius)
    {
        if ((uint)(State - 5) < 2 && !HasCameraZoneOverlap(zones, x, z, radius))
            State = 0;
        return State;
    }

    /// <summary>
    /// <c>gTestCameraZoneOverlap</c> (<c>func_80031B40</c>, <c>src/game/80031B40.c:74-89</c>):
    /// returns true when any linked MapZone carrying flag <c>0x40</c> satisfies
    /// <c>|pos - node| - radius &lt;= extent</c> on both X and Z.
    /// </summary>
    public static bool HasCameraZoneOverlap(IReadOnlyList<PurchasePad>? zones, int x, int z, int radius)
    {
        if (zones is null || zones.Count == 0) return false;
        for (int i = zones.Count - 1; i >= 0; i--)
        {
            var node = zones[i];
            if (node.Kind != PurchasePadKind.MapZone || node.Released) continue;
            if ((node.Flags & CameraZoneFlag) == 0) continue;
            if (Math.Abs((long)x - node.WorldX) - radius <= node.ExtentX &&
                Math.Abs((long)z - node.WorldZ) - radius <= node.ExtentZ)
            {
                return true;
            }
        }
        return false;
    }
}
