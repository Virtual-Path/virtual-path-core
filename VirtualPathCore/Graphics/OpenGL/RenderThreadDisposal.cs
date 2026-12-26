using System;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace VirtualPathCore.Graphics.OpenGL;

/// <summary>
/// Thread-safe queue of OpenGL deletion callbacks requested from a thread that does not own the GL context
/// (typically the UI thread disposing meshes when a scene is cleared or replaced while the GL context lives on
/// Avalonia's render thread). The GL-owning thread drains the queue (see <c>SimpleDrawingService.Update</c> /
/// <c>Render</c> / <c>Unload</c>) so GL objects are only ever created, used and deleted with the context current.
/// </summary>
public static class RenderThreadDisposal
{
    private static readonly ConcurrentQueue<Action> Queue = new();

    /// <summary>Number of GL deletions waiting for the GL thread.</summary>
    public static int PendingCount => Queue.Count;

    /// <summary>Queue a deletion callback; it runs on the next <see cref="Drain"/> from the GL thread.</summary>
    public static void Enqueue(Action delete)
    {
        ArgumentNullException.ThrowIfNull(delete);
        Queue.Enqueue(delete);
    }

    /// <summary>
    /// Execute queued deletions on the calling (GL) thread. A failing callback (for example a host whose context
    /// was already released) is logged and dropped so cleanup can never break rendering. Returns the number of
    /// callbacks executed.
    /// </summary>
    public static int Drain()
    {
        int drained = 0;
        while (Queue.TryDequeue(out var delete))
        {
            drained++;
            try
            {
                delete();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RenderThreadDisposal] Deferred GL deletion failed: {ex.Message}");
            }
        }
        return drained;
    }
}
