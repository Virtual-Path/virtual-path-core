using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace VirtualPathCore.Helpers;

/// <summary>
/// Safe entry points for UI event handlers and other fire-and-forget async work. An exception escaping an
/// <c>async void</c> handler is rethrown on the UI thread and terminates the process, and an unobserved
/// faulted task hides the failure. Handlers therefore route their awaited work through <see cref="Run"/> /
/// <see cref="RunAsync"/>: every exception is observed, logged and forwarded to an optional error callback
/// (whose own failures are swallowed so reporting can never crash the UI).
/// </summary>
public static class SafeUiAction
{
    /// <summary>Fire-and-forget: start <paramref name="action"/> and observe its task (no unobserved task exception).</summary>
    public static void Run(Func<Task> action, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ = RunAsync(action, onError);
    }

    /// <summary>Await <paramref name="action"/>; never throws (cancellation is ignored, any other error is reported).</summary>
    public static async Task RunAsync(Func<Task> action, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is an expected outcome, not an error to surface.
        }
        catch (Exception ex)
        {
            Report(ex, onError);
        }
    }

    private static void Report(Exception ex, Action<Exception>? onError)
    {
        Debug.WriteLine($"[SafeUiAction] Unhandled exception in async UI action: {ex}");
        if (onError == null) return;
        try
        {
            onError(ex);
        }
        catch (Exception callbackError)
        {
            Debug.WriteLine($"[SafeUiAction] Error callback failed: {callbackError}");
        }
    }
}
