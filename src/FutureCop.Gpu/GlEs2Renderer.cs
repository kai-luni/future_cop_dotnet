namespace FutureCop.Gpu;

/// <summary>
/// Draws a PS1 primitive stream with GL ES 2.0. All GL traffic goes through <see cref="IGpuApi"/>,
/// whose surface is deliberately free of floating point parameters (softfp/hardfp ABI on Tizen).
/// </summary>
/// <remarks>
/// <para>
/// One frame becomes one dynamic VBO: primitives are expanded to triangles in stream order and
/// consecutive triangles with identical GL state (texture, blend state, draw area) are merged into
/// one glDrawArrays. No sorting happens here; painter's order comes from the caller.
/// </para>
/// <para>
/// The per-primitive PS1 rules (discard, semi-transparency, flat colour) travel in a per-vertex
/// mode (<see cref="Ps1AlphaMode"/>) instead of uniforms, and the texture pages share one atlas
/// texture, so a frame usually needs only a handful of draw calls. That matters on the TV, where
/// every GL call crosses the softfp/hardfp trampoline. Only a semi-transparent ABR 2 primitive
/// (reverse subtract) still costs a blend state change and two passes.
/// </para>
/// <para>
/// Every frame starts with a two-triangle backdrop quad covering the whole viewport. GLView clears
/// its own framebuffer and leaves areas without geometry to the window background, and
/// glClearColor is not available (float parameters do not survive the device's softfp/hardfp
/// boundary), so the fill colour has to arrive as a vec4 uniform on real geometry.
/// </para>
/// <para>
/// With <see cref="SetPresentScale"/> the frame is drawn into an offscreen target of the PS1's own
/// 320x240 pixels (times the scale) and then copied onto the window nearest-neighbour: the picture
/// keeps the original resolution and the GPU fills a fraction of the window's pixels.
/// </para>
/// <para>
/// <see cref="SetOverlay"/> adds a 320x240 premultiplied RGBA layer that is drawn over the last
/// primitive of every frame, outside any draw area (the front end's software-painted HUD).
/// </para>
/// </remarks>
public sealed class GlEs2Renderer : IDisposable
{
    public const int ScreenWidth = 320;
    public const int ScreenHeight = 240;
    /// <summary>Vertices of the two triangles that cover the whole frame.</summary>
    private const int BackdropVertices = 6;

    /// <summary>x, y, u, v, r, g, b, mode.</summary>
    public const int FloatsPerVertex = 8;
    private const int StrideBytes = FloatsPerVertex * sizeof(float);
    private const int AttribPosition = 0;
    private const int AttribTexCoord = 1;
    private const int AttribColor = 2;
    private const int AttribMode = 3;
    private const int InitialVertices = 3 * 256;

    /// <summary>Bytes of one <see cref="SetOverlay"/> layer: 320x240 RGBA8.</summary>
    public const int OverlayBytes = ScreenWidth * ScreenHeight * 4;

    /// <summary>Edge of the page atlas in texels; it holds <see cref="AtlasSlots"/> 256x256 pages.</summary>
    public const int AtlasSize = 2048;
    private const int AtlasPagesPerRow = AtlasSize / VramTextureCache.TextureSize;
    public const int AtlasSlots = AtlasPagesPerRow * AtlasPagesPerRow;

    /// <summary>Blend state of every mode except the subtractive ones (see <see cref="Ps1AlphaMode"/>).</summary>
    public const int PremultipliedBlend = 0;
    /// <summary>GL_FUNC_REVERSE_SUBTRACT, ONE, ONE: background minus foreground (ABR 2).</summary>
    public const int SubtractBlend = 1;

    /// <summary>
    /// Texture of a run whose triangles sample nothing (backdrop, flat polygons): it joins the
    /// neighbouring textured run instead of forcing a texture switch.
    /// </summary>
    private const int AnyTexture = -1;

    private readonly IGpuApi _gl;
    private readonly int _program;
    private readonly int _buffer;
    private readonly int _uScreen;
    private readonly int _uTexScale;
    private readonly int _uTexture;
    private readonly int _uBackdrop;

    /// <summary>Page identity -> atlas slot.</summary>
    private readonly Dictionary<TextureKey, int> _slots = new();
    private readonly Stack<int> _freeSlots = new();
    private int _nextSlot;
    private int _atlas;
    /// <summary>Pages that no longer fit into the atlas, one 256x256 texture each.</summary>
    private readonly Dictionary<TextureKey, int> _textures = new();
    private readonly List<DrawRun> _runs = new();
    private readonly float[] _screenUniform = { ScreenWidth, ScreenHeight, 0f, 0f };
    private readonly float[] _texScaleUniform = new float[4];
    private readonly float[] _backdropUniform = { 0f, 0f, 0f, 1f };

    private float[] _vertices = new float[InitialVertices * FloatsPerVertex];
    private int _capacityVertices = InitialVertices;
    private int _vertexCount;

    private int _defaultTexture;
    private int _boundTexture = -1;
    private int _blendState = -1;
    private int _texScaleTexture = -1;
    private int _viewportWidth = ScreenWidth;
    private int _viewportHeight = ScreenHeight;
    /// <summary>Size of the framebuffer the scene is drawn into (the window or the offscreen target).</summary>
    private int _targetWidth = ScreenWidth;
    private int _targetHeight = ScreenHeight;

    private int _presentScale;
    private int _offscreenTexture;
    private int _offscreenFramebuffer;
    private int _offscreenWidth, _offscreenHeight;

    private int _overlayTexture;
    private bool _overlayActive;

    /// <summary>Draw area in effect while the current frame is being expanded (null = whole screen).</summary>
    private Ps1DrawArea? _frameArea;
    /// <summary>Draw area currently set in GL; <see cref="_appliedAreaKnown"/> is false after a resize.</summary>
    private Ps1DrawArea? _appliedArea;
    private bool _appliedAreaKnown = true;
    private bool _disposed;

    public GlEs2Renderer(IGpuApi gl)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));

        int vertexShader = 0, fragmentShader = 0;
        try
        {
            vertexShader = CompileShader(GlEnums.VertexShader, Ps1Shaders.Vertex);
            fragmentShader = CompileShader(GlEnums.FragmentShader, Ps1Shaders.Fragment);
            _program = gl.CreateProgram();
            gl.AttachShader(_program, vertexShader);
            gl.AttachShader(_program, fragmentShader);
            gl.BindAttribLocation(_program, AttribPosition, "aPosition");
            gl.BindAttribLocation(_program, AttribTexCoord, "aTexCoord");
            gl.BindAttribLocation(_program, AttribColor, "aColor");
            gl.BindAttribLocation(_program, AttribMode, "aMode");
            gl.LinkProgram(_program);
            if (gl.GetProgramParameter(_program, GlEnums.LinkStatus) == 0)
                throw new InvalidOperationException(
                    $"PS1 shader program failed to link: {gl.GetProgramInfoLog(_program)}{GlErrorSuffix(gl, "link")}");

            _uScreen = RequireUniform(gl, _program, "uScreen");
            _uTexScale = RequireUniform(gl, _program, "uTexScale");
            _uTexture = RequireUniform(gl, _program, "uTexture");
            _uBackdrop = RequireUniform(gl, _program, "uBackdrop");

            _buffer = gl.GenBuffer();
            gl.BindBuffer(GlEnums.ArrayBuffer, _buffer);
            gl.BufferData(GlEnums.ArrayBuffer, _vertices.Length * sizeof(float), IntPtr.Zero, GlEnums.DynamicDraw);
            BindAttributePointers();

            gl.UseProgram(_program);
            gl.Uniform1i(_uTexture, 0);
            SetScreenUniform();
            gl.ActiveTexture(GlEnums.Texture0);
            gl.Disable(GlEnums.DepthTest);
            gl.Disable(GlEnums.CullFace);
            gl.Disable(GlEnums.Blend);
            // Dither changes the 8-bit modulation result. An inherited scissor clips the frame.
            gl.Disable(GlEnums.Dither);
            gl.Disable(GlEnums.ScissorTest);

            _defaultTexture = gl.GenTexture();
            UploadPixels(_defaultTexture, 1, stackalloc byte[] { 255, 255, 255, 255 });
            gl.Viewport(0, 0, _viewportWidth, _viewportHeight);
            ThrowOnGlError("renderer setup");
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (vertexShader != 0) gl.DeleteShader(vertexShader);
            if (fragmentShader != 0) gl.DeleteShader(fragmentShader);
        }
    }

    private static int RequireUniform(IGpuApi gl, int program, string name)
    {
        int location = gl.GetUniformLocation(program, name);
        if (location < 0)
            throw new InvalidOperationException(
                $"Shader program has no uniform '{name}'; the GLSL source and GlEs2Renderer disagree.");
        return location;
    }

    private static string GlErrorSuffix(IGpuApi gl, string stage)
    {
        int error = gl.GetError();
        return error == GlEnums.NoError ? string.Empty : $" (GL error 0x{error:X4} during {stage})";
    }

    private void ThrowOnGlError(string stage)
    {
        int error = _gl.GetError();
        if (error != GlEnums.NoError)
            throw new InvalidOperationException($"GL error 0x{error:X4} during {stage}.");
    }

    /// <summary>Draw calls (glDrawArrays) issued by the last successful <see cref="Render(ReadOnlySpan{Ps1Primitive})"/>.</summary>
    public int LastDrawCalls { get; private set; }

    /// <summary>
    /// Scene triangles submitted by the last successful <see cref="Render(ReadOnlySpan{Ps1Primitive})"/>; the
    /// two backdrop triangles are not counted.
    /// </summary>
    public int LastTriangleCount { get; private set; }

    /// <summary>Number of uploaded texture pages; the built-in white fallback is not counted.</summary>
    public int TextureCount => _slots.Count + _textures.Count;

    /// <summary>Number of vertices the dynamic VBO can hold without growing.</summary>
    public int VertexCapacity => _capacityVertices;

    /// <summary>Offscreen scale in use: 0 draws straight into the window.</summary>
    public int PresentScale => _offscreenFramebuffer != 0 ? _presentScale : 0;

    /// <summary>Why the offscreen target could not be created, or null.</summary>
    public string? OffscreenError { get; private set; }

    /// <summary>
    /// Colour the backdrop quad paints behind every frame, components in 0..1. Default is opaque
    /// black. The value reaches the shader as a pinned float4 through glUniform4fv, never as a
    /// float parameter: on the device every float argument arrives as 0.0.
    /// </summary>
    public (float R, float G, float B) BackdropColor =>
        (_backdropUniform[0], _backdropUniform[1], _backdropUniform[2]);

    /// <summary>
    /// Sets the frame backdrop. Clamped to 0..1; alpha stays 1 so the quad always overwrites the
    /// window (GLView clears its own framebuffer, ours must cover it).
    /// </summary>
    public void SetBackdropColor(float red, float green, float blue)
    {
        ThrowIfDisposed();
        _backdropUniform[0] = Math.Clamp(red, 0f, 1f);
        _backdropUniform[1] = Math.Clamp(green, 0f, 1f);
        _backdropUniform[2] = Math.Clamp(blue, 0f, 1f);
        _backdropUniform[3] = 1f;
    }

    /// <summary>Window size in pixels; primitives still use the fixed 320x240 screen space.</summary>
    public void SetViewport(int width, int height)
    {
        ThrowIfDisposed();
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        _viewportWidth = width;
        _viewportHeight = height;
        _gl.Viewport(0, 0, width, height);
        // The GL scissor rectangle is in framebuffer pixels, so it must be recomputed.
        _appliedAreaKnown = false;
    }

    /// <summary>
    /// Draws the scene at <paramref name="scale"/> times the PS1's 320x240 pixels into an offscreen
    /// target and copies it onto the window (nearest-neighbour). 0 draws straight into the window
    /// at its full size. If the driver cannot create the target, the renderer stays direct and
    /// reports why in <see cref="OffscreenError"/>.
    /// </summary>
    public void SetPresentScale(int scale)
    {
        ThrowIfDisposed();
        if (scale < 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (scale == _presentScale) return;
        DeleteOffscreen();
        _presentScale = scale;
        OffscreenError = null;
    }

    /// <summary>True while a <see cref="SetOverlay"/> layer is drawn over every frame.</summary>
    public bool HasOverlay => _overlayActive;

    /// <summary>
    /// Sets the overlay layer drawn over every following frame: 320x240 RGBA8, top row first,
    /// premultiplied (rgb is the colour already scaled by its coverage, alpha the coverage), so the
    /// frame becomes <c>overlay.rgb + scene * (1 - overlay.a)</c>. Pixels with rgba 0 leave the
    /// scene untouched. The layer is kept until it is replaced or <see cref="ClearOverlay"/> runs.
    /// </summary>
    public unsafe void SetOverlay(ReadOnlySpan<byte> rgba320x240)
    {
        ThrowIfDisposed();
        if (rgba320x240.Length != OverlayBytes)
            throw new ArgumentException($"Expected {OverlayBytes} bytes of RGBA8, got {rgba320x240.Length}.",
                nameof(rgba320x240));
        bool created = _overlayTexture == 0;
        if (created) _overlayTexture = _gl.GenTexture();
        _gl.BindTexture(GlEnums.Texture2D, _overlayTexture);
        _boundTexture = _overlayTexture;
        fixed (byte* pixels = rgba320x240)
        {
            if (created)
            {
                SetNearestClamp();
                _gl.TexImage2D(GlEnums.Texture2D, 0, GlEnums.Rgba, ScreenWidth, ScreenHeight, 0, GlEnums.Rgba,
                    GlEnums.UnsignedByte, (IntPtr)pixels);
            }
            else
            {
                _gl.TexSubImage2D(GlEnums.Texture2D, 0, 0, 0, ScreenWidth, ScreenHeight, GlEnums.Rgba,
                    GlEnums.UnsignedByte, (IntPtr)pixels);
            }
        }
        int error = _gl.GetError();
        if (error != GlEnums.NoError)
        {
            DeleteOverlay();
            throw new InvalidOperationException($"GL error 0x{error:X4} while uploading the overlay layer.");
        }
        _overlayActive = true;
    }

    /// <summary>Stops drawing the overlay layer; the texture is kept for the next one.</summary>
    public void ClearOverlay()
    {
        ThrowIfDisposed();
        _overlayActive = false;
    }

    private void DeleteOverlay()
    {
        if (_overlayTexture != 0)
        {
            _gl.DeleteTexture(_overlayTexture);
            if (_boundTexture == _overlayTexture) _boundTexture = -1;
            if (_texScaleTexture == _overlayTexture) _texScaleTexture = -1;
        }
        _overlayTexture = 0;
        _overlayActive = false;
    }

    /// <summary>
    /// Uploads a decoded 256x256 RGBA8 texture page. Calling it again for the same key replaces the
    /// page's pixels in place. If the upload fails, the page is removed so callers can retry and
    /// no longer sample pixels from a page whose contents may be stale.
    /// </summary>
    public void UploadTexture(TextureKey key, ReadOnlySpan<byte> rgba256x256)
    {
        ThrowIfDisposed();
        if (rgba256x256.Length != VramTextureCache.BytesPerTexture)
            throw new ArgumentException(
                $"Expected {VramTextureCache.BytesPerTexture} bytes of RGBA8, got {rgba256x256.Length}.",
                nameof(rgba256x256));

        TextureKey identity = TextureIdentity(key);
        if (_textures.ContainsKey(identity))
        {
            UploadSeparate(identity, key, rgba256x256);
            return;
        }
        bool existing = _slots.TryGetValue(identity, out int slot);
        if (!existing)
        {
            if (_freeSlots.Count > 0) slot = _freeSlots.Pop();
            else if (_nextSlot < AtlasSlots) slot = _nextSlot++;
            else
            {
                UploadSeparate(identity, key, rgba256x256);
                return;
            }
        }
        try
        {
            EnsureAtlas(key);
            UploadAtlasPage(slot, rgba256x256);
            int error = _gl.GetError();
            if (error != GlEnums.NoError)
                throw new InvalidOperationException(
                    $"GL error 0x{error:X4} while uploading texture {key.Tpage:X4}/{key.Clut:X4}.");
            if (!existing) _slots.Add(identity, slot);
        }
        catch
        {
            _slots.Remove(identity);
            _freeSlots.Push(slot);
            throw;
        }
    }

    private void EnsureAtlas(TextureKey key)
    {
        if (_atlas != 0) return;
        int atlas = _gl.GenTexture();
        _gl.BindTexture(GlEnums.Texture2D, atlas);
        _boundTexture = atlas;
        SetNearestClamp();
        _gl.TexImage2D(GlEnums.Texture2D, 0, GlEnums.Rgba, AtlasSize, AtlasSize, 0, GlEnums.Rgba,
            GlEnums.UnsignedByte, IntPtr.Zero);
        int error = _gl.GetError();
        if (error != GlEnums.NoError)
        {
            _boundTexture = -1;
            _gl.DeleteTexture(atlas);
            throw new InvalidOperationException(
                $"GL error 0x{error:X4} while uploading texture {key.Tpage:X4}/{key.Clut:X4} (creating the page atlas).");
        }
        _atlas = atlas;
    }

    private unsafe void UploadAtlasPage(int slot, ReadOnlySpan<byte> rgba)
    {
        _gl.BindTexture(GlEnums.Texture2D, _atlas);
        _boundTexture = _atlas;
        var (x, y) = SlotOrigin(slot);
        fixed (byte* pixels = rgba)
        {
            _gl.TexSubImage2D(GlEnums.Texture2D, 0, x, y, VramTextureCache.TextureSize, VramTextureCache.TextureSize,
                GlEnums.Rgba, GlEnums.UnsignedByte, (IntPtr)pixels);
        }
    }

    /// <summary>Top-left texel of an atlas slot.</summary>
    public static (int X, int Y) SlotOrigin(int slot) =>
        (slot % AtlasPagesPerRow * VramTextureCache.TextureSize, slot / AtlasPagesPerRow * VramTextureCache.TextureSize);

    /// <summary>Overflow path once the atlas is full: one GL texture per page.</summary>
    private void UploadSeparate(TextureKey identity, TextureKey key, ReadOnlySpan<byte> rgba)
    {
        bool existing = _textures.TryGetValue(identity, out int texture);
        if (!existing) texture = _gl.GenTexture();
        try
        {
            UploadPixels(texture, VramTextureCache.TextureSize, rgba);
            int error = _gl.GetError();
            if (error != GlEnums.NoError)
                throw new InvalidOperationException(
                    $"GL error 0x{error:X4} while uploading texture {key.Tpage:X4}/{key.Clut:X4}.");
            if (!existing) _textures.Add(identity, texture);
        }
        catch
        {
            _textures.Remove(identity);
            _boundTexture = -1;
            if (texture != 0) _gl.DeleteTexture(texture);
            throw;
        }
    }

    private unsafe void UploadPixels(int texture, int size, ReadOnlySpan<byte> rgba)
    {
        _gl.BindTexture(GlEnums.Texture2D, texture);
        _boundTexture = texture;
        SetNearestClamp();
        fixed (byte* pixels = rgba)
        {
            _gl.TexImage2D(GlEnums.Texture2D, 0, GlEnums.Rgba, size, size, 0, GlEnums.Rgba,
                GlEnums.UnsignedByte, (IntPtr)pixels);
        }
    }

    private void SetNearestClamp()
    {
        _gl.TexParameteri(GlEnums.Texture2D, GlEnums.TextureMinFilter, GlEnums.Nearest);
        _gl.TexParameteri(GlEnums.Texture2D, GlEnums.TextureMagFilter, GlEnums.Nearest);
        _gl.TexParameteri(GlEnums.Texture2D, GlEnums.TextureWrapS, GlEnums.ClampToEdge);
        _gl.TexParameteri(GlEnums.Texture2D, GlEnums.TextureWrapT, GlEnums.ClampToEdge);
    }

    public bool HasTexture(TextureKey key)
    {
        TextureKey identity = TextureIdentity(key);
        return _slots.ContainsKey(identity) || _textures.ContainsKey(identity);
    }

    /// <summary>
    /// Discards the decoded VRAM pages while retaining the shader and vertex buffer. The atlas
    /// texture itself stays allocated: its slots are simply rewritten by the next uploads.
    /// </summary>
    public void ClearTextures()
    {
        ThrowIfDisposed();
        _slots.Clear();
        _freeSlots.Clear();
        _nextSlot = 0;
        foreach (int texture in _textures.Values) _gl.DeleteTexture(texture);
        _textures.Clear();
        _boundTexture = -1;
        _texScaleTexture = -1;
    }

    /// <summary>
    /// Texture identity without the blend mode. tpage bits 5..6 (ABR) select how a texel is blended
    /// into the framebuffer, not what the texel is, so the same page in four ABR variants still needs
    /// one 256x256 page instead of four.
    /// </summary>
    private static TextureKey TextureIdentity(TextureKey key) => key with { Tpage = (ushort)(key.Tpage & ~0x0060) };

    /// <summary>
    /// Draws a command stream: the stream order is the draw order, and a draw-area command starts a
    /// new clipping rectangle (<see cref="Ps1DrawArea"/>).
    /// </summary>
    public void Render(Ps1CommandStream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        RenderFrame(stream.Primitives, stream.DrawAreas);
    }

    /// <summary>Draws the primitives in the given order, batching adjacent triangles with equal state.</summary>
    public void Render(ReadOnlySpan<Ps1Primitive> primitives) => RenderFrame(primitives, null);

    private void RenderFrame(ReadOnlySpan<Ps1Primitive> primitives, IReadOnlyList<Ps1DrawAreaCommand>? drawAreas)
    {
        ThrowIfDisposed();

        _vertexCount = 0;
        _runs.Clear();
        _frameArea = null;
        // GLView owns and clears its own framebuffer, and fragments without geometry keep showing
        // the window background. Every frame therefore starts with a full-screen quad that paints
        // the backdrop colour; it is an ordinary triangle pair in the same VBO and usually in the
        // same draw call as the first scene triangles.
        AppendBackdrop();
        int triangleCount = 0;
        int nextArea = 0;

        for (int i = 0; i < primitives.Length; i++)
        {
            // A draw area holds from its own primitive to the next command, like the 0xE3/0xE4 pair
            // the region pass writes into its display list (gSubmitRenderFrame.c:251-264).
            while (drawAreas is not null && nextArea < drawAreas.Count && drawAreas[nextArea].First <= i)
                _frameArea = drawAreas[nextArea++].Area;
            ref readonly Ps1Primitive prim = ref primitives[i];
            int abr = prim.Key.Abr;
            if (prim.Key.IsFlat)
            {
                // Untextured polygon: vertex colour only. A semi-transparent one (a 0x62 TILE)
                // blends by the ABR its key carries; an opaque one (a model face) replaces.
                // Neither samples a texel, so either one joins the run of its textured neighbours.
                if (!prim.SemiTransparent)
                    AppendTriangle(in prim, AnyTexture, 0, 0, PremultipliedBlend, Ps1AlphaMode.Flat);
                else
                    AppendTriangle(in prim, AnyTexture, 0, 0, abr == 2 ? SubtractBlend : PremultipliedBlend,
                        Ps1AlphaMode.SemiFlatAverage + abr);
                triangleCount++;
                continue;
            }
            ResolveTexture(prim.Key, out int texture, out int uOffset, out int vOffset);
            if (!prim.SemiTransparent)
                AppendTriangle(in prim, texture, uOffset, vOffset, PremultipliedBlend, Ps1AlphaMode.Single);
            else if (abr == 2)
            {
                // Subtraction cannot share the premultiplied state: STP texels first, then the rest.
                AppendTriangle(in prim, texture, uOffset, vOffset, SubtractBlend, Ps1AlphaMode.SemiSubtract);
                AppendTriangle(in prim, texture, uOffset, vOffset, PremultipliedBlend, Ps1AlphaMode.OpaqueTexels);
            }
            else
            {
                AppendTriangle(in prim, texture, uOffset, vOffset, PremultipliedBlend, Ps1AlphaMode.SemiAverage + abr);
            }
            triangleCount++;
        }

        if (_overlayActive) AppendOverlayQuad();
        int drawCalls = DrawFrame();
        // Check the whole batch once, before publishing the frame's counters.
        ThrowOnGlError("frame draw (glDrawArrays)");
        LastDrawCalls = drawCalls;
        LastTriangleCount = triangleCount;
    }

    /// <summary>Scene draw calls, plus the copy onto the window when an offscreen target is active.</summary>
    private int DrawFrame()
    {
        bool offscreen = _presentScale > 0 && EnsureOffscreen();
        int window = 0;
        if (offscreen)
        {
            // GLView may render through its own framebuffer object: return to whatever was bound.
            window = _gl.GetInteger(GlEnums.FramebufferBinding);
            _gl.BindFramebuffer(GlEnums.Framebuffer, _offscreenFramebuffer);
            SetTarget(_offscreenWidth, _offscreenHeight);
        }
        else
        {
            SetTarget(_viewportWidth, _viewportHeight);
        }

        int sceneRuns = _runs.Count;
        if (offscreen) AppendPresentQuad();
        UploadVertices();

        _gl.UseProgram(_program);
        _gl.BindBuffer(GlEnums.ArrayBuffer, _buffer);
        _gl.ActiveTexture(GlEnums.Texture0);
        // One upload per frame rather than per vertex: the float4 pointer must stay valid only
        // during the call, and glUniform4fv is the only way to get a colour to the device.
        SetBackdropUniform();

        int draws = DrawRuns(0, sceneRuns);
        if (offscreen)
        {
            _gl.BindFramebuffer(GlEnums.Framebuffer, window);
            SetTarget(_viewportWidth, _viewportHeight);
            draws += DrawRuns(sceneRuns, _runs.Count);
        }
        return draws;
    }

    private void SetTarget(int width, int height)
    {
        if (width != _targetWidth || height != _targetHeight) _appliedAreaKnown = false;
        _targetWidth = width;
        _targetHeight = height;
        _gl.Viewport(0, 0, width, height);
    }

    private bool EnsureOffscreen()
    {
        if (_offscreenFramebuffer != 0) return true;
        if (OffscreenError is not null) return false;
        int width = ScreenWidth * _presentScale, height = ScreenHeight * _presentScale;
        int window = _gl.GetInteger(GlEnums.FramebufferBinding);
        int texture = _gl.GenTexture();
        _gl.BindTexture(GlEnums.Texture2D, texture);
        _boundTexture = texture;
        SetNearestClamp();
        _gl.TexImage2D(GlEnums.Texture2D, 0, GlEnums.Rgba, width, height, 0, GlEnums.Rgba, GlEnums.UnsignedByte,
            IntPtr.Zero);
        int framebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(GlEnums.Framebuffer, framebuffer);
        _gl.FramebufferTexture2D(GlEnums.Framebuffer, GlEnums.ColorAttachment0, GlEnums.Texture2D, texture, 0);
        int status = _gl.CheckFramebufferStatus(GlEnums.Framebuffer);
        _gl.BindFramebuffer(GlEnums.Framebuffer, window);
        int error = _gl.GetError();
        if (status != GlEnums.FramebufferComplete || error != GlEnums.NoError)
        {
            _gl.DeleteFramebuffer(framebuffer);
            _gl.DeleteTexture(texture);
            _boundTexture = -1;
            OffscreenError = $"offscreen {width}x{height} unavailable (status 0x{status:X4}, GL error 0x{error:X4})";
            return false;
        }
        _offscreenTexture = texture;
        _offscreenFramebuffer = framebuffer;
        _offscreenWidth = width;
        _offscreenHeight = height;
        return true;
    }

    private void DeleteOffscreen()
    {
        if (_offscreenFramebuffer != 0) _gl.DeleteFramebuffer(_offscreenFramebuffer);
        if (_offscreenTexture != 0) _gl.DeleteTexture(_offscreenTexture);
        if (_offscreenTexture != 0 && _boundTexture == _offscreenTexture) _boundTexture = -1;
        _texScaleTexture = -1;
        _offscreenFramebuffer = 0;
        _offscreenTexture = 0;
    }

    /// <summary>
    /// Two triangles that copy the offscreen frame onto the whole window. The vertex shader adds half
    /// a pixel to every position, so the corners sit half a pixel outside to land on the NDC edge;
    /// the texture coordinate counts rows from the bottom, where GL stored the bottom row.
    /// </summary>
    private void AppendPresentQuad()
    {
        EnsureVertexCapacity(_vertexCount + 6);
        int first = _vertexCount;
        const float l = -0.5f, t = -0.5f, r = ScreenWidth - 0.5f, b = ScreenHeight - 0.5f;
        int o = first * FloatsPerVertex;
        WritePlainVertex(_vertices, o, l, t, 0f, ScreenHeight, Ps1AlphaMode.Present);
        WritePlainVertex(_vertices, o + FloatsPerVertex, r, t, ScreenWidth, ScreenHeight, Ps1AlphaMode.Present);
        WritePlainVertex(_vertices, o + 2 * FloatsPerVertex, l, b, 0f, 0f, Ps1AlphaMode.Present);
        WritePlainVertex(_vertices, o + 3 * FloatsPerVertex, r, t, ScreenWidth, ScreenHeight, Ps1AlphaMode.Present);
        WritePlainVertex(_vertices, o + 4 * FloatsPerVertex, r, b, ScreenWidth, 0f, Ps1AlphaMode.Present);
        WritePlainVertex(_vertices, o + 5 * FloatsPerVertex, l, b, 0f, 0f, Ps1AlphaMode.Present);
        _vertexCount = first + 6;
        _runs.Add(new DrawRun(first, 6, _offscreenTexture, PremultipliedBlend));
    }

    /// <summary>
    /// Two triangles that lay the overlay layer over the whole frame, outside any draw area. The
    /// corners sit half a pixel outside like the present quad, so each PS1 pixel samples its own
    /// texel centre; the layer's first row is the top of the screen.
    /// </summary>
    private void AppendOverlayQuad()
    {
        EnsureVertexCapacity(_vertexCount + 6);
        int first = _vertexCount;
        const float l = -0.5f, t = -0.5f, r = ScreenWidth - 0.5f, b = ScreenHeight - 0.5f;
        int o = first * FloatsPerVertex;
        WritePlainVertex(_vertices, o, l, t, 0f, 0f, Ps1AlphaMode.Overlay);
        WritePlainVertex(_vertices, o + FloatsPerVertex, r, t, ScreenWidth, 0f, Ps1AlphaMode.Overlay);
        WritePlainVertex(_vertices, o + 2 * FloatsPerVertex, l, b, 0f, ScreenHeight, Ps1AlphaMode.Overlay);
        WritePlainVertex(_vertices, o + 3 * FloatsPerVertex, r, t, ScreenWidth, 0f, Ps1AlphaMode.Overlay);
        WritePlainVertex(_vertices, o + 4 * FloatsPerVertex, r, b, ScreenWidth, ScreenHeight, Ps1AlphaMode.Overlay);
        WritePlainVertex(_vertices, o + 5 * FloatsPerVertex, l, b, 0f, ScreenHeight, Ps1AlphaMode.Overlay);
        _vertexCount = first + 6;
        _runs.Add(new DrawRun(first, 6, _overlayTexture, PremultipliedBlend));
    }

    private void ResolveTexture(TextureKey key, out int texture, out int uOffset, out int vOffset)
    {
        TextureKey identity = TextureIdentity(key);
        if (_slots.TryGetValue(identity, out int slot))
        {
            texture = _atlas;
            (uOffset, vOffset) = SlotOrigin(slot);
            return;
        }
        uOffset = vOffset = 0;
        texture = _textures.TryGetValue(identity, out int separate) ? separate : _defaultTexture;
    }

    public void Dispose()
    {
        if (_disposed) return;
        ClearTextures();
        if (_atlas != 0) _gl.DeleteTexture(_atlas);
        if (_boundTexture == _atlas) _boundTexture = -1;
        _atlas = 0;
        DeleteOffscreen();
        DeleteOverlay();
        _disposed = true;
        if (_defaultTexture != 0) _gl.DeleteTexture(_defaultTexture);
        _defaultTexture = 0;
        if (_buffer != 0) _gl.DeleteBuffer(_buffer);
        if (_program != 0)
        {
            // A current program stays live after glDeleteProgram until it is unbound.
            _gl.UseProgram(0);
            _gl.DeleteProgram(_program);
        }
    }

    // ------------------------------------------------------------------ setup

    private int CompileShader(int type, string source)
    {
        int shader = _gl.CreateShader(type);
        try
        {
            _gl.ShaderSource(shader, source);
            _gl.CompileShader(shader);
            if (_gl.GetShaderParameter(shader, GlEnums.CompileStatus) == 0)
                throw new InvalidOperationException($"PS1 shader failed to compile: {_gl.GetShaderInfoLog(shader)}");
            return shader;
        }
        catch
        {
            if (shader != 0) _gl.DeleteShader(shader);
            throw;
        }
    }

    private void BindAttributePointers()
    {
        _gl.EnableVertexAttribArray(AttribPosition);
        _gl.VertexAttribPointer(AttribPosition, 2, GlEnums.Float, false, StrideBytes, 0);
        _gl.EnableVertexAttribArray(AttribTexCoord);
        _gl.VertexAttribPointer(AttribTexCoord, 2, GlEnums.Float, false, StrideBytes, 2 * sizeof(float));
        _gl.EnableVertexAttribArray(AttribColor);
        _gl.VertexAttribPointer(AttribColor, 3, GlEnums.Float, false, StrideBytes, 4 * sizeof(float));
        _gl.EnableVertexAttribArray(AttribMode);
        _gl.VertexAttribPointer(AttribMode, 1, GlEnums.Float, false, StrideBytes, 7 * sizeof(float));
    }

    private unsafe void SetScreenUniform()
    {
        fixed (float* values = _screenUniform) _gl.Uniform4fv(_uScreen, 1, (IntPtr)values);
    }

    // ----------------------------------------------------------------- backdrop

    /// <summary>
    /// Appends the two triangles of the frame backdrop. They live in primitive space
    /// (0,0)-(ScreenWidth,ScreenHeight), which is exactly the NDC square the vertex shader maps
    /// onto, so the quad covers the viewport regardless of <see cref="SetViewport"/>'s size.
    /// </summary>
    private void AppendBackdrop()
    {
        EnsureVertexCapacity(BackdropVertices);
        float[] target = _vertices;
        WritePlainVertex(target, 0, 0f, 0f, 0f, 0f, Ps1AlphaMode.Backdrop);
        WritePlainVertex(target, FloatsPerVertex, ScreenWidth, 0f, 0f, 0f, Ps1AlphaMode.Backdrop);
        WritePlainVertex(target, 2 * FloatsPerVertex, 0f, ScreenHeight, 0f, 0f, Ps1AlphaMode.Backdrop);
        WritePlainVertex(target, 3 * FloatsPerVertex, ScreenWidth, 0f, 0f, 0f, Ps1AlphaMode.Backdrop);
        WritePlainVertex(target, 4 * FloatsPerVertex, ScreenWidth, ScreenHeight, 0f, 0f, Ps1AlphaMode.Backdrop);
        WritePlainVertex(target, 5 * FloatsPerVertex, 0f, ScreenHeight, 0f, 0f, Ps1AlphaMode.Backdrop);
        _vertexCount = BackdropVertices;

        // The shader samples nothing in backdrop mode, so the quad joins the first scene run. A
        // run that never meets a textured triangle still binds the white page (see DrawRuns):
        // a bound texture keeps the sampler state valid on drivers that validate it anyway.
        _runs.Add(new DrawRun(0, BackdropVertices, AnyTexture, PremultipliedBlend));
    }

    private static void WritePlainVertex(float[] target, int offset, float x, float y, float u, float v, Ps1AlphaMode mode)
    {
        target[offset] = x;
        target[offset + 1] = y;
        target[offset + 2] = u;
        target[offset + 3] = v;
        target[offset + 4] = 255f;
        target[offset + 5] = 255f;
        target[offset + 6] = 255f;
        target[offset + 7] = (float)mode;
    }

    private unsafe void SetBackdropUniform()
    {
        fixed (float* values = _backdropUniform) _gl.Uniform4fv(_uBackdrop, 1, (IntPtr)values);
    }

    // ----------------------------------------------------------------- batches

    private void AppendTriangle(in Ps1Primitive prim, int texture, int uOffset, int vOffset, int blend, Ps1AlphaMode mode)
    {
        EnsureVertexCapacity(_vertexCount + 3);
        int first = _vertexCount;
        int o = first * FloatsPerVertex;
        float m = (float)mode;
        WriteVertex(_vertices, o, in prim.V0, uOffset, vOffset, m);
        WriteVertex(_vertices, o + FloatsPerVertex, in prim.V1, uOffset, vOffset, m);
        WriteVertex(_vertices, o + 2 * FloatsPerVertex, in prim.V2, uOffset, vOffset, m);
        _vertexCount = first + 3;

        int last = _runs.Count - 1;
        if (last >= 0)
        {
            DrawRun run = _runs[last];
            // A different draw area starts a new run: one glDrawArrays must never cover two passes.
            bool sameTexture = run.Texture == texture || texture == AnyTexture || run.Texture == AnyTexture;
            if (run.First + run.Count == first && sameTexture && run.Blend == blend
                && Nullable.Equals(run.Area, _frameArea))
            {
                if (run.Texture == AnyTexture) run.Texture = texture;
                run.Count += 3;
                _runs[last] = run;
                return;
            }
        }
        _runs.Add(new DrawRun(first, 3, texture, blend, _frameArea));
    }

    private static void WriteVertex(float[] target, int offset, in Ps1Vertex v, int uOffset, int vOffset, float mode)
    {
        target[offset] = v.X;
        target[offset + 1] = v.Y;
        target[offset + 2] = v.U + uOffset;
        target[offset + 3] = v.V + vOffset;
        target[offset + 4] = v.R;
        target[offset + 5] = v.G;
        target[offset + 6] = v.B;
        target[offset + 7] = mode;
    }

    private void EnsureVertexCapacity(int vertices)
    {
        if (vertices <= _capacityVertices) return;

        int capacity = _capacityVertices * 2;
        if (capacity < vertices) capacity = vertices;
        Array.Resize(ref _vertices, capacity * FloatsPerVertex);

        _gl.BindBuffer(GlEnums.ArrayBuffer, _buffer);
        _gl.BufferData(GlEnums.ArrayBuffer, _vertices.Length * sizeof(float), IntPtr.Zero, GlEnums.DynamicDraw);
        ThrowOnGlError("glBufferData (vertex buffer growth)");
        BindAttributePointers();
        _capacityVertices = capacity;
    }

    private unsafe void UploadVertices()
    {
        if (_vertexCount == 0) return;
        int bytes = _vertexCount * FloatsPerVertex * sizeof(float);
        _gl.BindBuffer(GlEnums.ArrayBuffer, _buffer);
        fixed (float* vertices = _vertices)
        {
            _gl.BufferSubData(GlEnums.ArrayBuffer, 0, bytes, (IntPtr)vertices);
        }
        ThrowOnGlError("glBufferSubData (vertex upload)");
    }

    private int DrawRuns(int from, int to)
    {
        int draws = 0;
        for (int i = from; i < to; i++)
        {
            DrawRun run = _runs[i];
            ApplyDrawArea(run.Area);
            ApplyBlend(run.Blend);
            int texture = run.Texture == AnyTexture ? TextureForUntexturedRun() : run.Texture;
            if (_boundTexture != texture)
            {
                _gl.BindTexture(GlEnums.Texture2D, texture);
                _boundTexture = texture;
            }
            ApplyTexScale(texture);
            _gl.DrawArrays(GlEnums.Triangles, run.First, run.Count);
            draws++;
        }
        return draws;
    }

    /// <summary>
    /// A run that samples nothing keeps whatever page is bound (no rebind); only the offscreen frame
    /// is avoided, because it may be the framebuffer the run draws into.
    /// </summary>
    private int TextureForUntexturedRun() =>
        _boundTexture > 0 && _boundTexture != _offscreenTexture ? _boundTexture : _defaultTexture;

    /// <summary>
    /// Clips the following draws to the run's draw area: glScissorTest plus glScissor, in framebuffer
    /// pixels. A PS1 pixel maps onto the target by its size, and GL's origin is the bottom left
    /// while the primitives are top left, so the rectangle is flipped vertically. Without a draw
    /// area the scissor test is off, which is the solo frame.
    /// </summary>
    private void ApplyDrawArea(Ps1DrawArea? area)
    {
        if (_appliedAreaKnown && Nullable.Equals(area, _appliedArea)) return;
        if (area is { } a)
        {
            int left = a.X0 * _targetWidth / ScreenWidth;
            int right = a.X1 * _targetWidth / ScreenWidth;
            int top = a.Y0 * _targetHeight / ScreenHeight;
            int bottom = a.Y1 * _targetHeight / ScreenHeight;
            _gl.Enable(GlEnums.ScissorTest);
            _gl.Scissor(left, _targetHeight - bottom, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }
        else
        {
            _gl.Disable(GlEnums.ScissorTest);
        }
        _appliedArea = area;
        _appliedAreaKnown = true;
    }

    private void ApplyBlend(int blend)
    {
        if (blend == _blendState) return;
        _gl.Enable(GlEnums.Blend);
        if (blend == SubtractBlend)
        {
            _gl.BlendEquation(GlEnums.FuncReverseSubtract);
            _gl.BlendFunc(GlEnums.One, GlEnums.One);
        }
        else
        {
            _gl.BlendEquation(GlEnums.FuncAdd);
            _gl.BlendFunc(GlEnums.One, GlEnums.OneMinusSrcAlpha);
        }
        _blendState = blend;
    }

    /// <summary>Texel-to-normalized scale of the bound texture: atlas, single page, offscreen frame or overlay.</summary>
    private unsafe void ApplyTexScale(int texture)
    {
        if (texture == _texScaleTexture) return;
        if (texture == _atlas && _atlas != 0)
        {
            _texScaleUniform[0] = _texScaleUniform[1] = 1f / AtlasSize;
        }
        else if ((texture == _offscreenTexture && _offscreenTexture != 0)
                 || (texture == _overlayTexture && _overlayTexture != 0))
        {
            _texScaleUniform[0] = 1f / ScreenWidth;
            _texScaleUniform[1] = 1f / ScreenHeight;
        }
        else
        {
            _texScaleUniform[0] = _texScaleUniform[1] = 1f / VramTextureCache.TextureSize;
        }
        fixed (float* values = _texScaleUniform) _gl.Uniform4fv(_uTexScale, 1, (IntPtr)values);
        _texScaleTexture = texture;
    }

    private struct DrawRun
    {
        public readonly int First;
        public int Texture;
        public readonly int Blend;
        public readonly Ps1DrawArea? Area;
        public int Count;

        public DrawRun(int first, int count, int texture, int blend, Ps1DrawArea? area = null)
        {
            First = first;
            Count = count;
            Texture = texture;
            Blend = blend;
            Area = area;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GlEs2Renderer));
    }
}
