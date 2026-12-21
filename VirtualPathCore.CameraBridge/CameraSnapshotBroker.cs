namespace VirtualPathCore.CameraBridge;

/// <summary>Thread-safe hand-off of on-demand HTTP snapshots from the render thread.</summary>
internal sealed class CameraSnapshotBroker
{
    private readonly object _lock = new();
    private List<TaskCompletionSource<byte[]>> _depthWaiters = new();
    private List<TaskCompletionSource<byte[]>> _rgbWaiters = new();
    private string _intrinsicsJson = "{}";

    public bool HasDepthRequests { get { lock (_lock) return _depthWaiters.Count > 0; } }
    public bool HasRgbRequests { get { lock (_lock) return _rgbWaiters.Count > 0; } }

    public Task<byte[]> RequestDepthAsync(CancellationToken ct) => AddWaiter(isDepth: true, ct);
    public Task<byte[]> RequestRgbAsync(CancellationToken ct) => AddWaiter(isDepth: false, ct);

    private Task<byte[]> AddWaiter(bool isDepth, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (isDepth) _depthWaiters.Add(tcs);
            else _rgbWaiters.Add(tcs);
        }
        ct.Register(() =>
        {
            lock (_lock)
            {
                if (isDepth) _depthWaiters.Remove(tcs);
                else _rgbWaiters.Remove(tcs);
            }
            tcs.TrySetCanceled(ct);
        });
        return tcs.Task;
    }

    public void CompleteDepth(byte[] png)
    {
        List<TaskCompletionSource<byte[]>> waiters;
        lock (_lock)
        {
            waiters = _depthWaiters;
            _depthWaiters = new List<TaskCompletionSource<byte[]>>();
        }
        foreach (var waiter in waiters) waiter.TrySetResult(png);
    }

    public void CompleteRgb(byte[] jpeg)
    {
        List<TaskCompletionSource<byte[]>> waiters;
        lock (_lock)
        {
            waiters = _rgbWaiters;
            _rgbWaiters = new List<TaskCompletionSource<byte[]>>();
        }
        foreach (var waiter in waiters) waiter.TrySetResult(jpeg);
    }

    public void UpdateIntrinsics(string json)
    {
        lock (_lock) _intrinsicsJson = json;
    }

    public string GetIntrinsicsJson()
    {
        lock (_lock) return _intrinsicsJson;
    }
}
