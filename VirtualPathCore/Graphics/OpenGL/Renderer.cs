using System;
using System.Diagnostics;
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
    private bool _sceneDirty = true;
    private double _lastFrameTime;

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

    public event Action? OnLoad;
    public event Action? OnUnload;
    public event DeltaAction? OnUpdate;
    public event DeltaAction? OnRender;
    public event SizeAction? OnResize;

    public int PixelWidth => (int)(Bounds.Width * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));
    public int PixelHeight => (int)(Bounds.Height * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0));

    public int SurfaceWidth => PixelWidth;
    public int SurfaceHeight => PixelHeight;

    /// <summary>Width of the resolved scene FBO that holds the current frame.</summary>
    public int SceneWidth => _sceneW;

    /// <summary>Height of the resolved scene FBO that holds the current frame.</summary>
    public int SceneHeight => _sceneH;

    /// <summary>
    /// Read the resolved scene depth attachment normalized to [0,1], flipped top-down.
    /// Returns null if the renderer has not produced a frame yet.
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

    /// <summary>Read the resolved scene colour texture as top-down RGBA8 bytes. Null before the first frame.</summary>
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

    private void EnsureSceneFbo(int w, int h)
    {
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

        var gl = context;
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, _sceneFbo);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, targetFb);
        gl.BlitFramebuffer(0, 0, _sceneW, _sceneH, 0, 0, _sceneW, _sceneH,
            (uint)GLEnum.ColorBufferBit, GLEnum.Nearest);
        gl.BindFramebuffer(GLEnum.ReadFramebuffer, 0);
        gl.BindFramebuffer(GLEnum.DrawFramebuffer, 0);
    }

    private double CurrentDelta { get; set; }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _stopwatch.Restart();
        _lastFrameTime = 0;

        try
        {
            context ??= GL.GetApi(gl.GetProcAddress);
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
        OnUnload?.Invoke();
        DestroySceneFbo();
        context?.Dispose();
        context = null;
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
