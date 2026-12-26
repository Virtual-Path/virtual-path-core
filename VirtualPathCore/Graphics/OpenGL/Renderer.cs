using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Silk.NET.OpenGLES;

namespace VirtualPathCore.Graphics.OpenGL;

// Avalonia 12 only hit-tests controls that draw geometry themselves or implement
// ICustomHitTest; OpenGlControlBase renders directly through GL, so without this
// the viewport would receive no pointer input (no orbit / zoom / picking / gizmo).
public unsafe class Renderer : OpenGlControlBase, IGraphicsHost<GL>, IRenderSurface, ICustomHitTest
{
    /// <summary>The whole viewport surface accepts pointer input.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private readonly Stopwatch _stopwatch = new();

    private GL? context;

    private uint _sceneFbo;
    private uint _sceneColorTex;
    private uint _sceneDepthRbo;
    private uint _msaaFbo;
    private uint _msaaColorRbo;
    private uint _msaaDepthRbo;
    private bool _msaaActive;
    private int _sceneW, _sceneH, _sceneSamples;
    // Set from the UI thread by RequestRender / property setters and cleared on the render thread while
    // rendering: volatile so the render thread cannot miss a request made between its check and next frame.
    private volatile bool _sceneDirty = true;
    private double _lastFrameTime;

    // Work posted from the UI thread that must run with the OpenGL context current (render thread only).
    private readonly ConcurrentQueue<Action> _renderThreadRequests = new();
    private int _renderThreadId = -1;

    /// <summary>True when the caller is executing on the render thread inside the OpenGL callbacks (the only thread on which the context is current).</summary>
    public bool IsOnRenderThread => _renderThreadId >= 0 && Environment.CurrentManagedThreadId == Volatile.Read(ref _renderThreadId);

    /// <summary>
    /// Run <paramref name="func"/> on the render thread with the OpenGL context current. Runs inline when already
    /// on the render thread; otherwise queues it and executes it after the next frame is blitted. GL objects and
    /// the scene framebuffer (depth / colour read-back, FBO deletes) must only be touched this way.
    /// </summary>
    public Task<T?> RunOnRenderThreadAsync<T>(Func<T?> func) where T : class
    {
        ArgumentNullException.ThrowIfNull(func);
        if (IsOnRenderThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T?>(ex);
            }
        }

        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _renderThreadRequests.Enqueue(() =>
        {
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        RequestRender();
        return tcs.Task;
    }

    private void DrainRenderThreadRequests()
    {
        while (_renderThreadRequests.TryDequeue(out var request))
        {
            try
            {
                request();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Renderer] Render-thread request failed: {ex.Message}");
            }
        }
    }

    // Presentation post-processing (bloom + vignette). Runs only when blitting to the
    // window framebuffer; the scene FBO stays clean for depth / colour export.
    private RenderPipeline? _postPipeline;
    private uint _quadVao, _quadVbo;
    private uint _bloomFboA, _bloomTexA, _bloomFboB, _bloomTexB;
    private int _bloomW, _bloomH;

    private int _msaaSamples = 4;

    public int MsaaSamples
    {
        get => _msaaSamples;
        set
        {
            int clamped = Math.Clamp(value, 1, 16);
            if (_msaaSamples == clamped)
                return;

            _msaaSamples = clamped;
            _sceneDirty = true;
            RequestRender();
        }
    }

    private float _renderScale = 1f;

    /// <summary>Internal 3D render resolution multiplier (0.5–1.5); presentation still fills the viewport.</summary>
    public float RenderScale
    {
        get => _renderScale;
        set
        {
            float clamped = Math.Clamp(value, 0.5f, 1.5f);
            if (MathF.Abs(_renderScale - clamped) < 0.0001f)
                return;

            _renderScale = clamped;
            _sceneDirty = true;
            RequestRender();
        }
    }

    private bool _postProcessingEnabled = true;

    /// <summary>Enable bloom + vignette when presenting the resolved scene to the window.</summary>
    public bool PostProcessingEnabled
    {
        get => _postProcessingEnabled;
        set
        {
            if (_postProcessingEnabled == value)
                return;

            _postProcessingEnabled = value;
            RequestRender();
        }
    }

    public event Action? OnLoad;
    public event Action? OnUnload;
    public event DeltaAction? OnUpdate;
    public event DeltaAction? OnRender;
    public event SizeAction? OnResize;

    public int PixelWidth => (int)(Bounds.Width * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));
    public int PixelHeight => (int)(Bounds.Height * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));

    public int SurfaceWidth => PixelWidth;
    public int SurfaceHeight => PixelHeight;

    public int RenderTargetWidth => _sceneW > 0 ? _sceneW : Math.Max(1, (int)MathF.Round(PixelWidth * _renderScale));
    public int RenderTargetHeight => _sceneH > 0 ? _sceneH : Math.Max(1, (int)MathF.Round(PixelHeight * _renderScale));

    /// <summary>Width of the resolved scene FBO that holds the current frame.</summary>
    public int SceneWidth => _sceneW;

    /// <summary>Height of the resolved scene FBO that holds the current frame.</summary>
    public int SceneHeight => _sceneH;

    /// <summary>
    /// Read the resolved scene depth attachment normalized to [0,1], flipped top-down.
    /// Returns null if the renderer has not produced a frame yet.
    /// Must be called on the render thread (see <see cref="RunOnRenderThreadAsync{T}"/>): the GL context is not
    /// current on the UI thread.
    /// </summary>
    public float[]? ReadDepthNormalized()
    {
        if (context == null || _sceneFbo == 0 || _sceneW <= 0 || _sceneH <= 0)
            return null;
        var raw = new float[_sceneW * _sceneH];
        var gl = context;
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, _sceneFbo);
        unsafe
        {
            fixed (float* ptr = raw)
            {
                gl.ReadPixels(0, 0, (uint)_sceneW, (uint)_sceneH, GLEnum.DepthComponent, GLEnum.Float, ptr);
            }
        }
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, 0);
        var flipped = new float[raw.Length];
        for (int y = 0; y < _sceneH; y++)
            Array.Copy(raw, y * _sceneW, flipped, (_sceneH - 1 - y) * _sceneW, _sceneW);
        return flipped;
    }

    /// <summary>Read the resolved scene colour texture as top-down RGBA8 bytes. Null before the first frame. Must be called on the render thread.</summary>
    public byte[]? ReadColorRgba()
    {
        if (context == null || _sceneFbo == 0 || _sceneW <= 0 || _sceneH <= 0)
            return null;
        int stride = _sceneW * 4;
        var raw = new byte[stride * _sceneH];
        var gl = context;
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, _sceneFbo);
        unsafe
        {
            fixed (byte* ptr = raw)
            {
                gl.ReadPixels(0, 0, (uint)_sceneW, (uint)_sceneH, GLEnum.Rgba, GLEnum.UnsignedByte, ptr);
            }
        }
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, 0);
        var flipped = new byte[raw.Length];
        for (int y = 0; y < _sceneH; y++)
            Array.Copy(raw, y * stride, flipped, (_sceneH - 1 - y) * stride, stride);
        return flipped;
    }

    public void RequestRender()
    {
        _sceneDirty = true;
        RequestNextFrameRendering();
    }

    private void EnsureSceneFbo(int pixelWidth, int pixelHeight)
    {
        int w = Math.Max(1, (int)MathF.Round(pixelWidth * _renderScale));
        int h = Math.Max(1, (int)MathF.Round(pixelHeight * _renderScale));
        if (w <= 0 || h <= 0 || context == null)
            return;

        if (_sceneFbo != 0 && w == _sceneW && h == _sceneH && _sceneSamples == MsaaSamples)
            return;

        DestroySceneFbo();

        _sceneW = w;
        _sceneH = h;
        _sceneSamples = Math.Clamp(MsaaSamples, 1, 16);
        _sceneDirty = true;

        var gl = context;
        _sceneColorTex = gl.GenTexture();
        gl.BindTexture(GLEnum.Texture2D, _sceneColorTex);
        gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba8, (uint)w, (uint)h, 0,
            GLEnum.Rgba, GLEnum.UnsignedByte, null);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        gl.BindTexture(GLEnum.Texture2D, 0);

        _sceneFbo = gl.GenFramebuffer();
        gl.BindFramebuffer(GLEnum.Framebuffer, _sceneFbo);
        gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _sceneColorTex, 0);

        // Resolved scene FBO always owns a depth attachment so the desktop editor can export depth maps.
        _sceneDepthRbo = gl.GenRenderbuffer();
        gl.BindRenderbuffer(GLEnum.Renderbuffer, _sceneDepthRbo);
        gl.RenderbufferStorage(GLEnum.Renderbuffer, GLEnum.DepthComponent24, (uint)w, (uint)h);
        gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);
        gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Renderbuffer, _sceneDepthRbo);

        if (_sceneSamples > 1)
        {
            _msaaFbo = gl.GenFramebuffer();
            _msaaColorRbo = gl.GenRenderbuffer();
            _msaaDepthRbo = gl.GenRenderbuffer();

            gl.BindRenderbuffer(GLEnum.Renderbuffer, _msaaColorRbo);
            gl.RenderbufferStorageMultisample(GLEnum.Renderbuffer, (uint)_sceneSamples, GLEnum.Rgba8, (uint)w, (uint)h);
            gl.BindRenderbuffer(GLEnum.Renderbuffer, _msaaDepthRbo);
            gl.RenderbufferStorageMultisample(GLEnum.Renderbuffer, (uint)_sceneSamples, GLEnum.DepthComponent24, (uint)w, (uint)h);
            gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);

            gl.BindFramebuffer(GLEnum.Framebuffer, _msaaFbo);
            gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Renderbuffer, _msaaColorRbo);
            gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Renderbuffer, _msaaDepthRbo);

            _msaaActive = gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete;
            if (!_msaaActive)
            {
                DeleteMsaaResources();
            }
        }

        if (!_msaaActive)
        {
            // Non-MSAA rendering writes directly into _sceneFbo, whose depth attachment was created above.
        }

        if (gl.CheckFramebufferStatus(GLEnum.Framebuffer) != GLEnum.FramebufferComplete)
        {
            DestroySceneFbo();
        }

        gl.BindFramebuffer(GLEnum.Framebuffer, 0);
    }

    private void DeleteMsaaResources()
    {
        var gl = context;
        if (gl == null)
            return;

        if (_msaaFbo != 0) { gl.DeleteFramebuffer(_msaaFbo); _msaaFbo = 0; }
        if (_msaaColorRbo != 0) { gl.DeleteRenderbuffer(_msaaColorRbo); _msaaColorRbo = 0; }
        if (_msaaDepthRbo != 0) { gl.DeleteRenderbuffer(_msaaDepthRbo); _msaaDepthRbo = 0; }
        _msaaActive = false;
    }

    private void DestroySceneFbo()
    {
        var gl = context;
        if (gl == null)
            return;

        DeleteMsaaResources();
        if (_sceneFbo != 0) { gl.DeleteFramebuffer(_sceneFbo); _sceneFbo = 0; }
        if (_sceneColorTex != 0) { gl.DeleteTexture(_sceneColorTex); _sceneColorTex = 0; }
        if (_sceneDepthRbo != 0) { gl.DeleteRenderbuffer(_sceneDepthRbo); _sceneDepthRbo = 0; }
    }

    private void RenderScene()
    {
        if (_sceneFbo == 0 || context == null)
            return;

        var gl = context;
        gl.BindFramebuffer(GLEnum.Framebuffer, _msaaActive ? _msaaFbo : _sceneFbo);
        gl.Viewport(0, 0, (uint)_sceneW, (uint)_sceneH);
        OnRender?.Invoke(CurrentDelta);
    }

    private void ResolveScene()
    {
        if (!_msaaActive || context == null)
            return;

        var gl = context;
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, _msaaFbo);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, _sceneFbo);
        gl.BlitFramebuffer(0, 0, _sceneW, _sceneH, 0, 0, _sceneW, _sceneH,
            (uint)(GLEnum.ColorBufferBit | GLEnum.DepthBufferBit), GLEnum.Nearest);
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, 0);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, 0);
    }

    private void BlitToFb(uint targetFb)
    {
        if (_sceneFbo == 0 || context == null)
            return;

        int targetW = Math.Max(1, PixelWidth);
        int targetH = Math.Max(1, PixelHeight);
        if (TryRenderPostProcess(targetFb, targetW, targetH))
            return;

        var gl = context;
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, _sceneFbo);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, targetFb);
        var filter = _sceneW == targetW && _sceneH == targetH ? GLEnum.Nearest : GLEnum.Linear;
        gl.BlitFramebuffer(0, 0, _sceneW, _sceneH, 0, 0, targetW, targetH,
            (uint)GLEnum.ColorBufferBit, filter);
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, 0);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, 0);
    }

    private unsafe void InitializePostProcessing()
    {
        if (context == null) return;
        string shaderPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Shaders");
        string vertPath = Path.Combine(shaderPath, "Post.vert");
        string fragPath = Path.Combine(shaderPath, "Post.frag");
        if (!File.Exists(vertPath) || !File.Exists(fragPath))
            return;

        try
        {
            using Shader vs = new(this, ShaderType.VertexShader, File.ReadAllText(vertPath));
            using Shader fs = new(this, ShaderType.FragmentShader, File.ReadAllText(fragPath));
            _postPipeline = new RenderPipeline(this, vs, fs);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Renderer] Failed to initialise post-processing: {ex.Message}");
            _postPipeline = null;
            return;
        }

        var gl = context;
        _quadVao = gl.GenVertexArray();
        _quadVbo = gl.GenBuffer();
        gl.BindVertexArray(_quadVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _quadVbo);
        float[] quad =
        {
            -1f, -1f, 0f, 0f,
             1f, -1f, 1f, 0f,
            -1f,  1f, 0f, 1f,
             1f,  1f, 1f, 1f
        };
        gl.BufferData<float>(GLEnum.ArrayBuffer, (uint)(quad.Length * sizeof(float)), quad, GLEnum.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, GLEnum.Float, false, 16, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 2, GLEnum.Float, false, 16, (void*)8);
        gl.BindVertexArray(0);
    }

    private void DestroyPostProcessing()
    {
        if (context == null) return;
        var gl = context;
        _postPipeline?.Dispose();
        _postPipeline = null;
        if (_quadVbo != 0) { gl.DeleteBuffer(_quadVbo); _quadVbo = 0; }
        if (_quadVao != 0) { gl.DeleteVertexArray(_quadVao); _quadVao = 0; }
        DestroyBloomTargets();
    }

    private void DestroyBloomTargets()
    {
        if (context == null) return;
        var gl = context;
        if (_bloomFboA != 0) { gl.DeleteFramebuffer(_bloomFboA); _bloomFboA = 0; }
        if (_bloomFboB != 0) { gl.DeleteFramebuffer(_bloomFboB); _bloomFboB = 0; }
        if (_bloomTexA != 0) { gl.DeleteTexture(_bloomTexA); _bloomTexA = 0; }
        if (_bloomTexB != 0) { gl.DeleteTexture(_bloomTexB); _bloomTexB = 0; }
        _bloomW = 0;
        _bloomH = 0;
    }

    private bool EnsureBloomTargets(int width, int height)
    {
        if (context == null || width <= 0 || height <= 0) return false;
        if (_bloomFboA != 0 && _bloomFboB != 0 && _bloomW == width && _bloomH == height)
            return true;

        DestroyBloomTargets();
        var gl = context;

        (uint fbo, uint tex) CreateTarget()
        {
            uint tex = gl.GenTexture();
            gl.BindTexture(GLEnum.Texture2D, tex);
            gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba8, (uint)width, (uint)height, 0,
                GLEnum.Rgba, GLEnum.UnsignedByte, null);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
            gl.BindTexture(GLEnum.Texture2D, 0);

            uint fbo = gl.GenFramebuffer();
            gl.BindFramebuffer(GLEnum.Framebuffer, fbo);
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, tex, 0);
            bool complete = gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete;
            gl.BindFramebuffer(GLEnum.Framebuffer, 0);
            return (fbo, complete ? tex : 0);
        }

        (_bloomFboA, _bloomTexA) = CreateTarget();
        (_bloomFboB, _bloomTexB) = CreateTarget();
        if (_bloomTexA == 0 || _bloomTexB == 0)
        {
            DestroyBloomTargets();
            return false;
        }
        _bloomW = width;
        _bloomH = height;
        return true;
    }

    private unsafe bool TryRenderPostProcess(uint targetFb, int targetW, int targetH)
    {
        if (!_postProcessingEnabled || context == null || _postPipeline == null || _quadVao == 0 || _sceneColorTex == 0)
            return false;
        int bw = Math.Max(1, _sceneW / 2);
        int bh = Math.Max(1, _sceneH / 2);
        if (!EnsureBloomTargets(bw, bh))
            return false;

        var gl = context;
        var pipeline = _postPipeline;

        gl.Disable(GLEnum.DepthTest);
        gl.Disable(GLEnum.CullFace);
        gl.Disable(GLEnum.ScissorTest);
        gl.Disable(GLEnum.Blend);
        gl.DepthMask(false);
        gl.ColorMask(true, true, true, true);
        gl.BindVertexArray(_quadVao);
        pipeline.Bind();
        gl.Disable(GLEnum.DepthTest);

        // 1. Bright-pass + downsample into bloom A.
        gl.BindFramebuffer(GLEnum.Framebuffer, _bloomFboA);
        gl.Viewport(0, 0, (uint)bw, (uint)bh);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, _sceneColorTex);
        pipeline.SetUniform("SceneTex", 0);
        pipeline.SetUniform("Mode", 0);
        pipeline.SetUniform("TexelSize", new Silk.NET.Maths.Vector2D<float>(1f / _sceneW, 1f / _sceneH));
        gl.DrawArrays(GLEnum.TriangleStrip, 0, 4);

        // 2. Horizontal blur: A -> B.
        gl.BindFramebuffer(GLEnum.Framebuffer, _bloomFboB);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, _bloomTexA);
        pipeline.SetUniform("SceneTex", 0);
        pipeline.SetUniform("Mode", 1);
        pipeline.SetUniform("TexelSize", new Silk.NET.Maths.Vector2D<float>(1f / bw, 0f));
        gl.DrawArrays(GLEnum.TriangleStrip, 0, 4);

        // 3. Vertical blur: B -> A.
        gl.BindFramebuffer(GLEnum.Framebuffer, _bloomFboA);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, _bloomTexB);
        pipeline.SetUniform("SceneTex", 0);
        pipeline.SetUniform("Mode", 2);
        pipeline.SetUniform("TexelSize", new Silk.NET.Maths.Vector2D<float>(0f, 1f / bh));
        gl.DrawArrays(GLEnum.TriangleStrip, 0, 4);

        // 4. Composite scene + bloom onto the window framebuffer.
        gl.BindFramebuffer(GLEnum.Framebuffer, targetFb);
        gl.Viewport(0, 0, (uint)targetW, (uint)targetH);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, _sceneColorTex);
        pipeline.SetUniform("SceneTex", 0);
        gl.ActiveTexture(GLEnum.Texture1);
        gl.BindTexture(GLEnum.Texture2D, _bloomTexA);
        pipeline.SetUniform("BloomTex", 1);
        pipeline.SetUniform("Mode", 3);
        pipeline.SetUniform("BloomStrength", 0.70f);
        pipeline.SetUniform("VignetteStrength", 0.14f);
        gl.DrawArrays(GLEnum.TriangleStrip, 0, 4);

        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, 0);
        gl.BindVertexArray(0);
        gl.UseProgram(0);
        gl.DepthMask(true);
        gl.Enable(GLEnum.DepthTest);
        return true;
    }

    private double CurrentDelta { get; set; }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        Volatile.Write(ref _renderThreadId, Environment.CurrentManagedThreadId);
        _stopwatch.Restart();
        _lastFrameTime = 0;

        try
        {
            context ??= GL.GetApi(gl.GetProcAddress);
            InitializePostProcessing();
            OnLoad?.Invoke();
            OnResize?.Invoke(PixelWidth, PixelHeight);
            RequestRender();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Renderer] OpenGL initialization failed: {ex}");
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _stopwatch.Stop();
        // Complete queued render-thread work (e.g. a pending capture) while the context is still current.
        if (IsOnRenderThread)
            DrainRenderThreadRequests();
        OnUnload?.Invoke();
        DestroyPostProcessing();
        DestroySceneFbo();
        context?.Dispose();
        context = null;
        Volatile.Write(ref _renderThreadId, -1);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (context == null)
            return;

        int w = PixelWidth, h = PixelHeight;
        double now = _stopwatch.Elapsed.TotalSeconds;
        CurrentDelta = _lastFrameTime > 0 ? Math.Max(0, now - _lastFrameTime) : 0;
        _lastFrameTime = now;

        OnUpdate?.Invoke(CurrentDelta);
        EnsureSceneFbo(w, h);

        bool needsAnotherFrame = _sceneDirty;
        if (_sceneDirty)
        {
            _sceneDirty = false;
            RenderScene();
            ResolveScene();
        }

        BlitToFb((uint)fb);

        // Run UI-thread requests that need the GL context (read-back for depth / colour export) after the
        // frame is presented, while the context is current and the scene FBO still holds this frame.
        DrainRenderThreadRequests();

        if (needsAnotherFrame || _sceneDirty)
            RequestNextFrameRendering();
    }

    public event Action<float, float>? OnMouseDown;
    public event Action? OnMouseUp;
    public event Action<float, float>? OnMouseMove;
    public event Action<float>? OnScroll;
    public event Action<float, float>? OnRightMouseDown;
    public event Action? OnRightMouseUp;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            OnRightMouseDown?.Invoke((float)point.Position.X, (float)point.Position.Y);
        }
        else
        {
            OnMouseDown?.Invoke((float)point.Position.X, (float)point.Position.Y);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        OnMouseUp?.Invoke();
        OnRightMouseUp?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        OnMouseMove?.Invoke((float)point.Position.X, (float)point.Position.Y);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        OnScroll?.Invoke((float)e.Delta.Y);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        if (context != null)
        {
            OnResize?.Invoke((int)e.NewSize.Width, (int)e.NewSize.Height);
            RequestRender();
        }
    }

    public GL GetContext()
    {
        if (context == null)
        {
            throw new InvalidOperationException("The OpenGL context has not been initialized yet.");
        }

        return context;
    }
}
