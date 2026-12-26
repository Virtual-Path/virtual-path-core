using System;
using System.Threading;
using Silk.NET.OpenGLES;

namespace VirtualPathCore.Graphics.OpenGL;

/// <summary>
/// 表示一个抽象的图形资源类，用于管理与 OpenGL 相关的资源
/// 该类继承自 <see cref="Disposable"/>，确保资源在不再需要时被正确释放
/// </summary>
/// <param name="graphicsHost">图形宿主实例，用于获取 OpenGL 上下文</param>
public abstract class GraphicsResource(IGraphicsHost<GL> graphicsHost) : Disposable
{
    // GL object handles belong to the context of the thread that created them. Disposing from another thread
    // (e.g. the UI thread disposing a scene mesh) must not call GL.Delete* directly: the deletion is queued
    // for the GL-owning thread instead.
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    /// <summary>
    /// 获取图形宿主实例
    /// </summary>
    protected IGraphicsHost<GL> GraphicsHost { get; } = graphicsHost;

    /// <summary>
    /// 获取当前 OpenGL 上下文
    /// </summary>
    protected GL GL => GraphicsHost.GetContext();

    /// <summary>
    /// 获取或设置图形资源的句柄
    /// </summary>
    public uint Handle { get; protected set; }

    /// <summary>True when the current thread is the one that created the GL object (and owns its context).</summary>
    protected bool IsOnOwnerThread => Environment.CurrentManagedThreadId == _ownerThreadId;

    /// <summary>
    /// Delete the GL object immediately when called on the owning (GL) thread; otherwise defer the deletion to
    /// the GL thread (<see cref="RenderThreadDisposal"/>). The callback must only use captured handles and GL
    /// calls, never touch UI state.
    /// </summary>
    protected void DeleteOnOwnerThread(Action delete)
    {
        ArgumentNullException.ThrowIfNull(delete);
        if (IsOnOwnerThread)
            delete();
        else
            RenderThreadDisposal.Enqueue(delete);
    }
}
