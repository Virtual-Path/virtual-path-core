using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Graphics.OpenGL;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;
using Xunit;

namespace VirtualPathCore.Tests;

/// <summary>
/// Thread-ownership regressions for the UI thread audit: safe fire-and-forget helpers, render-thread GL
/// disposal, copy-on-write scene graph snapshots, animation locking, playback load-generation / progress
/// marshalling / disposal, CAD wizard stale progress and MainViewModel teardown.
/// </summary>
public class ThreadingAuditTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate the repository root from " + AppContext.BaseDirectory);
    }

    private static string CoreDirectory => Path.Combine(FindRepoRoot(), "VirtualPathCore");

    private const string SmallEvents =
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":0,\"type\":\"job.arrive\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":0,\"type\":\"job.start\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":10,\"type\":\"job.finish\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":10,\"type\":\"order.done\",\"entityId\":\"wo_1\",\"entityType\":\"order\",\"orderId\":\"wo_1\",\"data\":{\"produced\":1,\"scrap\":0}}\n";

    // ---------- SafeUiAction ----------

    [Fact]
    public async Task SafeUiAction_ObservesSynchronousAndFaultedTaskExceptions()
    {
        var captured = new List<string>();

        // Thrown before a task is even returned.
        SafeUiAction.Run(() => throw new InvalidOperationException("sync boom"), ex => captured.Add(ex.Message));
        // Faulted task.
        await SafeUiAction.RunAsync(() => Task.FromException(new InvalidOperationException("task boom")), ex => captured.Add(ex.Message));

        Assert.Contains("sync boom", captured);
        Assert.Contains("task boom", captured);
    }

    [Fact]
    public async Task SafeUiAction_IgnoresCancellation_AndSurvivesThrowingErrorCallback()
    {
        int errors = 0;
        await SafeUiAction.RunAsync(() => Task.FromCanceled(new CancellationToken(canceled: true)), _ => errors++);
        Assert.Equal(0, errors);

        // A broken error callback must not escape RunAsync either.
        await SafeUiAction.RunAsync(() => Task.FromException(new InvalidOperationException("boom")), _ => throw new ApplicationException("callback failed"));
        Assert.True(true);
    }

    [Fact]
    public async Task SafeUiAction_Run_HandlesActionThatThrowsAfterAwait()
    {
        var tcs = new TaskCompletionSource();
        var error = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        SafeUiAction.Run(async () =>
        {
            await tcs.Task;
            throw new InvalidOperationException("async boom");
        }, ex => error.TrySetResult(ex));
        tcs.SetResult();
        Exception caught = await error.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("async boom", caught.Message);
    }

    // ---------- render-thread GL disposal ----------

    private static void WaitUntil(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException("Timed out waiting for " + what);
            Thread.Sleep(2);
        }
    }

    [Fact]
    public void RenderThreadDisposal_DrainsOnCallingThread_AndDropsFailingCallbacks()
    {
        // Leave the shared queue clean even if an earlier test left something behind.
        RenderThreadDisposal.Drain();
        Assert.Equal(0, RenderThreadDisposal.PendingCount);

        int deletedOnThread = -1;
        int broken = 0, healthy = 0;
        RenderThreadDisposal.Enqueue(() => { deletedOnThread = Environment.CurrentManagedThreadId; healthy++; });
        RenderThreadDisposal.Enqueue(() => { broken++; throw new InvalidOperationException("context lost"); });
        RenderThreadDisposal.Enqueue(() => healthy++);
        Assert.Equal(3, RenderThreadDisposal.PendingCount);

        int drained = 0;
        var thread = new Thread(() => drained = RenderThreadDisposal.Drain());
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));

        Assert.Equal(3, drained);
        Assert.Equal(0, RenderThreadDisposal.PendingCount);
        Assert.Equal(2, healthy);
        Assert.Equal(1, broken);
        // The callbacks ran on the thread that drained (the GL thread), not on the UI thread that queued them.
        Assert.NotEqual(Environment.CurrentManagedThreadId, deletedOnThread);
        Assert.Equal(0, RenderThreadDisposal.Drain());
    }

    [Fact]
    public void GraphicsResources_DeleteThroughOwnerThreadHelper_AndDrawingServiceDrainsOnTheRenderThread()
    {
        string resource = File.ReadAllText(Path.Combine(CoreDirectory, "Graphics", "OpenGL", "GraphicsResource.cs"));
        Assert.Contains("DeleteOnOwnerThread(Action delete)", resource);
        Assert.Contains("RenderThreadDisposal.Enqueue(delete)", resource);
        Assert.Contains("IsOnOwnerThread", resource);

        foreach (string file in new[] { "Mesh.cs", "Texture.cs", "Shader.cs", "RenderPipeline.cs" })
        {
            string text = File.ReadAllText(Path.Combine(CoreDirectory, "Graphics", "OpenGL", file));
            Assert.Contains("DeleteOnOwnerThread(", text);
            Assert.Contains("GL.Delete", text);
        }

        string drawing = File.ReadAllText(Path.Combine(CoreDirectory, "Services", "SimpleDrawingService.cs"));
        // Update / Render / Unload each drain the deferred deletion queue on the GL thread.
        Assert.True(Regex.Matches(drawing, @"RenderThreadDisposal\.Drain\(\);").Count >= 3);
        foreach (string method in new[] { "public void Update(double deltaSeconds)", "public void Render(double deltaSeconds)", "public void Unload()" })
        {
            int start = drawing.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method + " not found");
            string bodyStart = drawing.Substring(start, Math.Min(400, drawing.Length - start));
            Assert.Contains("RenderThreadDisposal.Drain();", bodyStart);
        }

        string renderer = File.ReadAllText(Path.Combine(CoreDirectory, "Graphics", "OpenGL", "Renderer.cs"));
        Assert.Contains("public Task<T?> RunOnRenderThreadAsync<T>(Func<T?> func) where T : class", renderer);
        Assert.Contains("DrainRenderThreadRequests();", renderer);
        Assert.Contains("private volatile bool _sceneDirty", renderer);
        Assert.Contains("Volatile.Write(ref _renderThreadId, Environment.CurrentManagedThreadId)", renderer);

        string mainView = File.ReadAllText(Path.Combine(CoreDirectory, "Views", "Components", "MainView.axaml.cs"));
        Assert.Contains("glRenderer1.RunOnRenderThreadAsync(CaptureFrameOnRenderThread)", mainView);
        Assert.DoesNotContain("CaptureFrameProvider = CaptureFrame;", mainView);

        string vm = File.ReadAllText(Path.Combine(CoreDirectory, "ViewModels", "MainViewModel.cs"));
        Assert.Contains("public Func<Task<CameraCapture?>>? CaptureFrameProvider", vm);
        Assert.True(Regex.Matches(vm, @"await CaptureFrameProvider\(\)").Count >= 3);

        // No blocking waits anywhere in the core project (DialogService's `Result` is a record property, not Task.Result).
        foreach (string file in Directory.EnumerateFiles(CoreDirectory, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                continue;
            string text = File.ReadAllText(file);
            Assert.DoesNotContain(".GetAwaiter().GetResult()", text);
            Assert.DoesNotContain(".Wait()", text);
            Assert.DoesNotContain("Task.Run(", Path.GetRelativePath(CoreDirectory, file).StartsWith("ViewModels", StringComparison.OrdinalIgnoreCase) ? text : "");
        }
    }

    // ---------- scene graph snapshots & animation lock ----------

    [Fact]
    public void SceneObject_Children_IsCopyOnWriteSnapshot_UnderReparenting()
    {
        var a = new SceneObject { Name = "A" };
        var b = new SceneObject { Name = "B" };
        var child = new SceneObject { Name = "Child" };

        a.AddChild(child);
        var firstSnapshot = a.Children;
        Assert.Single(firstSnapshot);
        Assert.Same(child, firstSnapshot[0]);
        Assert.Same(a, child.Parent);
        Assert.Same(a.Transform, child.Transform.Parent);

        // Reparenting swaps the snapshot atomically: the previously observed snapshot stays intact.
        child.Parent = b;
        Assert.Single(firstSnapshot);
        Assert.Empty(a.Children);
        Assert.Single(b.Children);
        Assert.Same(b, child.Parent);
        Assert.Same(b.Transform, child.Transform.Parent);
        Assert.Empty(a.Transform.Children);
        Assert.Single(b.Transform.Children);

        // Adding the same child twice is idempotent.
        b.AddChild(child);
        Assert.Single(b.Children);
        Assert.Single(b.Transform.Children);

        // Detaching clears both the scene graph and the transform hierarchy.
        child.Parent = null;
        Assert.Empty(b.Children);
        Assert.Empty(b.Transform.Children);
        Assert.Null(child.Transform.Parent);
    }

    [Fact]
    public async Task SceneObject_ConcurrentReparentingAndEnumeration_DoesNotThrow()
    {
        var roots = Enumerable.Range(0, 4).Select(i => new SceneObject { Name = "Root" + i }).ToArray();
        var children = Enumerable.Range(0, 8).Select(i => new SceneObject { Name = "Child" + i }).ToArray();
        foreach (var child in children)
            roots[0].AddChild(child);

        using var cts = new CancellationTokenSource();
        Exception? failure = null;
        Task mutator = Task.Run(() =>
        {
            try
            {
                var rng = new Random(1234);
                int step = 0;
                while (!cts.IsCancellationRequested)
                {
                    var child = children[step % children.Length];
                    var target = roots[rng.Next(0, roots.Length - 1)]; // never root[0] so the reader sees changes
                    if (ReferenceEquals(child.Parent, target))
                        roots[roots.Length - 1].AddChild(child);
                    else
                        target.AddChild(child);
                    step++;
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        try
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 400 && failure == null)
            {
                // Simulates the render thread walking the hierarchy (SimpleDrawingService.CollectSceneObjects).
                int seen = 0;
                foreach (var root in roots)
                {
                    foreach (var child in root.Children)
                    {
                        if (child != null) seen++;
                    }
                }
                // Snapshots are internally consistent even though children move between roots while we walk.
                Assert.True(seen >= 0);
            }
        }
        finally
        {
            cts.Cancel();
            await mutator.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Null(failure);
    }

    [Fact]
    public async Task AnimationService_ConcurrentEditsAndRenderThreadReads_AreSerialized()
    {
        var animated = new SceneObject { Name = "Animated" };
        var other = new SceneObject { Name = "Other" };
        var animation = new AnimationService();
        animation.AddKeyframe(animated, 0, new Silk.NET.Maths.Vector3D<float>(0, 0, 0), Silk.NET.Maths.Quaternion<float>.Identity, Silk.NET.Maths.Vector3D<float>.One);
        animation.AddKeyframe(animated, 2, new Silk.NET.Maths.Vector3D<float>(10, 0, 0), Silk.NET.Maths.Quaternion<float>.Identity, Silk.NET.Maths.Vector3D<float>.One);
        animation.Play();

        Assert.True(animation.IsAnimated(animated));
        Assert.False(animation.IsAnimated(other));

        Exception? failure = null;
        using var cts = new CancellationTokenSource();
        Task editor = Task.Run(() =>
        {
            try
            {
                int i = 0;
                while (!cts.IsCancellationRequested)
                {
                    double t = 3 + (i % 20) * 0.25;
                    animation.AddKeyframe(other, t, new Silk.NET.Maths.Vector3D<float>(i, 0, 0), Silk.NET.Maths.Quaternion<float>.Identity, Silk.NET.Maths.Vector3D<float>.One, (EasingMode)(i % 5));
                    if (i % 3 == 0) animation.MoveKeyframe(other, t, t + 0.125);
                    if (i % 5 == 0) animation.RemoveKeyframe(other, t + 0.125);
                    if (i % 7 == 0) animation.IsAnimated(other);
                    if (i % 11 == 0) animation.ClearKeyframes(other);
                    i++;
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        try
        {
            for (int frame = 0; frame < 4000 && failure == null; frame++)
            {
                animation.Update(1.0 / 60.0);
                animation.Seek((frame % 120) * 0.05);
                Assert.True(animation.IsAnimated(animated));
                _ = animation.GetKeyframes(animated).Count;
            }
        }
        finally
        {
            cts.Cancel();
            await editor.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Null(failure);
        // The permanently animated object kept its two keyframes.
        Assert.Equal(2, animation.GetKeyframes(animated).Count);
    }

    [Fact]
    public void SceneService_IsAnimatedOrDescendant_UsesLockedKeyframeChecks()
    {
        var scene = new SceneService();
        var root = new SceneObjectViewModel(new SceneObject { Name = "Root" });
        var child = new SceneObjectViewModel(new SceneObject { Name = "Child" });
        root.AddChildViewModel(child);
        Assert.False(scene.IsAnimatedOrDescendant(child.SceneObject));

        var animation = new AnimationService();
        scene.Animation = animation;
        Assert.False(scene.IsAnimatedOrDescendant(child.SceneObject));

        animation.AddKeyframe(root.SceneObject, 0, Silk.NET.Maths.Vector3D<float>.Zero, Silk.NET.Maths.Quaternion<float>.Identity, Silk.NET.Maths.Vector3D<float>.One);
        Assert.True(scene.IsAnimatedOrDescendant(child.SceneObject));
        Assert.True(scene.IsAnimatedOrDescendant(root.SceneObject));
        Assert.False(scene.IsAnimatedOrDescendant(new SceneObject()));

        animation.ClearKeyframes(root.SceneObject);
        Assert.False(scene.IsAnimatedOrDescendant(child.SceneObject));
    }

    // ---------- playback view model: disposal, load generation, progress marshalling ----------

    private sealed class ManualClock : IPlaybackClock
    {
        public bool IsRunning { get; private set; }
        public Action<TimeSpan>? OnTick { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public void Start(Action<TimeSpan> onTick)
        {
            OnTick = onTick;
            IsRunning = true;
            StartCount++;
        }

        public void Stop()
        {
            IsRunning = false;
            StopCount++;
        }

        public void TickSeconds(double seconds)
        {
            if (IsRunning) OnTick?.Invoke(TimeSpan.FromSeconds(seconds));
        }
    }

    private sealed class GatedEventsCall
    {
        public TaskCompletionSource<PlaybackEventLog> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<int>? Progress { get; init; }
        public CancellationToken Token { get; init; }
    }

    private sealed class GatedSimClient : ISimRunClient
    {
        private readonly ConcurrentQueue<GatedEventsCall> _eventsCalls = new();
        public SimRunRecord Record { get; set; } = PlaybackTestData.LoadMachiningRun();
        public IReadOnlyList<GatedEventsCall> EventsCalls => _eventsCalls.ToArray();

        public async Task<SimRunRecord> GetRunAsync(string baseUrl, string runId, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return Record;
        }

        public Task<PlaybackEventLog> GetEventsAsync(string baseUrl, string runId, int? seed, double? horizon = null,
            IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            var call = new GatedEventsCall { Progress = progress, Token = cancellationToken };
            _eventsCalls.Enqueue(call);
            cancellationToken.Register(() => call.Gate.TrySetCanceled(cancellationToken));
            return call.Gate.Task;
        }

        public Task<ScenarioV1> GetScenarioAsync(string baseUrl, string scenarioId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task PlaybackViewModel_Dispose_StopsClockDetachesEngine_AndRejectsFurtherLoads()
    {
        var client = new GatedSimClient();
        var clock = new ManualClock();
        var vm = new PlaybackViewModel(client, clock, PlaybackTestData.Layout4);
        Assert.True(vm.LoadFromJson(null, SmallEvents, "unit"));
        vm.Play();
        Assert.True(clock.IsRunning);
        Assert.True(vm.IsPlaying);
        Assert.NotNull(vm.Engine);

        vm.Dispose();

        Assert.False(clock.IsRunning);
        Assert.False(vm.IsPlaying);
        Assert.Null(vm.Engine);
        Assert.Null(vm.Log);
        Assert.Null(vm.Run);
        Assert.False(vm.HasEvents);
        Assert.True(clock.StopCount >= 1);
        // Disposing again is a safe no-op.
        vm.Dispose();
        // A disposed view model cannot start new loads.
        vm.RunId = "run_a1b2c3d4e5f60718";
        Assert.False(await vm.LoadFromServerAsync());
        Assert.False(vm.IsLoading);
        // Ticking a stopped clock cannot advance anything.
        clock.TickSeconds(1);
        Assert.Equal(0.0, vm.CurrentTime, 9);
    }

    [Fact]
    public async Task PlaybackViewModel_Reset_CancelsInFlightLoad_AndLateCompletionCannotRepopulate()
    {
        var client = new GatedSimClient();
        var clock = new ManualClock();
        var vm = new PlaybackViewModel(client, clock, PlaybackTestData.Layout4);
        vm.RunId = "run_a1b2c3d4e5f60718";

        Task<bool> load = vm.LoadFromServerAsync();
        WaitUntil(() => client.EventsCalls.Count == 1, "events request");
        Assert.True(vm.IsLoading);

        vm.Reset();

        Assert.False(vm.IsLoading);
        Assert.True(client.EventsCalls[0].Token.IsCancellationRequested);
        Assert.False(await load.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(vm.Run);
        Assert.Null(vm.Log);
        Assert.False(vm.HasEvents);
        Assert.False(vm.IsLoading);
        // The cancelled load must not have written a "cancelled" status after Reset cleared it.
        Assert.Equal("", vm.StatusText);
        vm.Dispose();
    }

    [Fact]
    public async Task PlaybackViewModel_Dispose_CancelsInFlightLoad()
    {
        var client = new GatedSimClient();
        var vm = new PlaybackViewModel(client, new ManualClock(), PlaybackTestData.Layout4);
        vm.RunId = "run_a1b2c3d4e5f60718";

        Task<bool> load = vm.LoadFromServerAsync();
        WaitUntil(() => client.EventsCalls.Count == 1, "events request");
        vm.Dispose();

        Assert.True(client.EventsCalls[0].Token.IsCancellationRequested);
        Assert.False(await load.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(vm.IsLoading);
        Assert.Null(vm.Run);
    }

    [Fact]
    public async Task PlaybackViewModel_SecondLoad_SupersedesFirst_AndDropsStaleProgress()
    {
        var client = new GatedSimClient();
        var vm = new PlaybackViewModel(client, new ManualClock(), PlaybackTestData.Layout4);
        vm.RunId = "run_first";
        Task<bool> first = vm.LoadFromServerAsync();
        WaitUntil(() => client.EventsCalls.Count == 1, "first events request");
        Assert.True(vm.IsLoading);

        // A second load started while the first is still downloading supersedes it instead of being ignored.
        vm.RunId = "run_second";
        Task<bool> second = vm.LoadFromServerAsync();
        WaitUntil(() => client.EventsCalls.Count == 2, "second events request");
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(client.EventsCalls[0].Token.IsCancellationRequested);
        Assert.False(client.EventsCalls[1].Token.IsCancellationRequested);
        Assert.True(vm.IsLoading);

        // Progress from the superseded load must not overwrite the current load's status.
        client.EventsCalls[0].Progress!.Report(777);
        Assert.DoesNotContain("777", vm.StatusText);
        client.EventsCalls[1].Progress!.Report(5);
        Assert.Contains("5 events", vm.StatusText);

        // A late completion of the superseded load is ignored; the current load still applies.
        client.EventsCalls[0].Gate.TrySetResult(PlaybackEventLog.LoadText(SmallEvents));
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(vm.Run);

        client.EventsCalls[1].Gate.TrySetResult(PlaybackEventLog.LoadText(SmallEvents));
        Assert.True(await second.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.NotNull(vm.Run);
        Assert.NotNull(vm.Log);
        Assert.False(vm.IsLoading);
        Assert.Contains("Loaded", vm.StatusText);
        Assert.DoesNotContain("777", vm.StatusText);
        vm.Dispose();
    }

    private sealed class QueueSyncContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private int _posts;
        public int PostCount => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            _queue.Enqueue((d, state));
        }

        public int Pump()
        {
            int ran = 0;
            while (_queue.TryDequeue(out var item))
            {
                ran++;
                item.Callback(item.State);
            }
            return ran;
        }
    }

    private sealed class CrossThreadProgressClient : ISimRunClient
    {
        private readonly string _events;
        public int ReportThreadId = -1;
        public Exception? Failure;

        public CrossThreadProgressClient(string events) => _events = events;

        public Task<SimRunRecord> GetRunAsync(string baseUrl, string runId, CancellationToken cancellationToken = default)
            => Task.FromResult(PlaybackTestData.LoadMachiningRun());

        public Task<PlaybackEventLog> GetEventsAsync(string baseUrl, string runId, int? seed, double? horizon = null,
            IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            var tcs = new TaskCompletionSource<PlaybackEventLog>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Report progress from a thread-pool thread, like PlaybackEventLog.LoadAsync does after its
            // internal ConfigureAwait(false), then complete the download.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ReportThreadId = Environment.CurrentManagedThreadId;
                    progress?.Report(42);
                    tcs.TrySetResult(PlaybackEventLog.LoadText(_events));
                }
                catch (Exception ex)
                {
                    Failure = ex;
                    tcs.TrySetException(ex);
                }
            });
            return tcs.Task;
        }

        public Task<ScenarioV1> GetScenarioAsync(string baseUrl, string scenarioId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task PlaybackViewModel_ProgressCallbacks_AreMarshalledToTheCapturedUiContext()
    {
        var client = new CrossThreadProgressClient(SmallEvents);
        var vm = new PlaybackViewModel(client, new ManualClock(), PlaybackTestData.Layout4);
        vm.RunId = "run_a1b2c3d4e5f60718";

        int uiThreadId = Environment.CurrentManagedThreadId;
        var context = new QueueSyncContext();
        var statusWrites = new List<(int ThreadId, string Text)>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlaybackViewModel.StatusText))
                statusWrites.Add((Environment.CurrentManagedThreadId, vm.StatusText));
        };

        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        Task<bool> load;
        try
        {
            load = vm.LoadFromServerAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        var watch = Stopwatch.StartNew();
        while (!load.IsCompleted)
        {
            context.Pump();
            if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException("load did not complete");
            Thread.Sleep(1);
        }
        context.Pump();
        Assert.True(await load);
        Assert.Null(client.Failure);

        // The fake client really reported from a pool thread...
        Assert.NotEqual(uiThreadId, client.ReportThreadId);
        Assert.True(context.PostCount >= 2); // progress hop + await continuation
        // ...yet every StatusText write (progress and loaded state) happened on the captured UI context.
        Assert.NotEmpty(statusWrites);
        Assert.All(statusWrites, write => Assert.Equal(uiThreadId, write.ThreadId));
        Assert.Contains(statusWrites, write => write.Text.Contains("42 events"));
        Assert.Contains("Loaded", vm.StatusText);
        Assert.True(vm.HasRun);
        Assert.True(vm.HasEvents);
        vm.Dispose();
    }

    // ---------- CAD import wizard: stale progress & cancellation races ----------

    [Fact]
    public async Task CadImport_StaleProgressAfterCompletion_IsIgnored_AndCancelAfterFinishIsSafe()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-cad-thread-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "plan.dxf");
        File.WriteAllText(path, "0\nEOF\n");
        try
        {
            CadImportResult result = CadSynthetic.Dxf(path, Array.Empty<(string, CadVec3, double, Dictionary<string, string>?)>());
            IProgress<CadConversionProgress>? captured = null;
            var vm = new CadImportViewModel(null, (req, progress, ct) =>
            {
                captured = progress;
                progress.Report(new CadConversionProgress { Stage = CadProgressStages.Parse, Progress = 0.4, Message = "Parsing" });
                return Task.FromResult(result);
            });
            vm.SetInputFile(path);
            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsSuccess);
            Assert.Equal(1.0, vm.ProgressValue, 6);
            Assert.Equal(CadProgressStages.Done, vm.ProgressStage);
            string finalStage = vm.StageText;

            // A queued progress post from the converter arriving after completion must not overwrite the result.
            captured!.Report(new CadConversionProgress { Stage = CadProgressStages.Parse, Progress = 0.2, Message = "stale" });
            Assert.Equal(1.0, vm.ProgressValue, 6);
            Assert.Equal(CadProgressStages.Done, vm.ProgressStage);
            Assert.Equal(finalStage, vm.StageText);
            Assert.True(vm.IsSuccess);

            // Cancel after completion reaches a released token source: no-op instead of ObjectDisposedException.
            vm.CancelCommand.Execute(null);
            Assert.True(vm.IsSuccess);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task CadImport_CancelDuringConversion_ThenNewRun_DropsFirstRunsLateProgress()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-cad-thread-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "plan.dxf");
        File.WriteAllText(path, "0\nEOF\n");
        try
        {
            CadImportResult result = CadSynthetic.Dxf(path, Array.Empty<(string, CadVec3, double, Dictionary<string, string>?)>());
            var gates = new List<TaskCompletionSource<CadImportResult>>();
            var progresses = new List<IProgress<CadConversionProgress>>();
            var vm = new CadImportViewModel(null, async (req, progress, ct) =>
            {
                var gate = new TaskCompletionSource<CadImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                gates.Add(gate);
                progresses.Add(progress);
                await gate.Task.WaitAsync(ct);
                return result;
            });
            vm.SetInputFile(path);

            // First run: start, then cancel while in flight.
            Task first = vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsConverting);
            vm.CancelCommand.Execute(null);
            await first.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(CadImportState.Cancelled, vm.State);

            // Second run: start and leave in flight.
            Task second = vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsConverting);
            Assert.Equal(2, gates.Count);

            // Late progress posted for the cancelled first run must be ignored while the second run is active.
            double before = vm.ProgressValue;
            progresses[0].Report(new CadConversionProgress { Stage = CadProgressStages.Export, Progress = 0.95, Message = "stale first run" });
            Assert.Equal(before, vm.ProgressValue, 6);
            progresses[1].Report(new CadConversionProgress { Stage = CadProgressStages.Parse, Progress = 0.25, Message = "second run" });
            Assert.Equal(0.25, vm.ProgressValue, 6);

            gates[1].SetResult(result);
            await second.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(CadImportState.Success, vm.State);
            Assert.Equal(1.0, vm.ProgressValue, 6);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ---------- MainViewModel teardown ----------

    [Fact]
    public async Task MainViewModel_Dispose_UnsubscribesFromUndoManager_AndStopsTimers()
    {
        bool previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            UndoRedoManager.Instance.Clear();
            var vm = new MainViewModel(new SceneService());
            vm.AddCubeCommand.Execute(null);
            Assert.True(vm.CanUndo);

            vm.Dispose();
            vm.Dispose(); // idempotent

            // UndoRedoManager.StateChanged must no longer reach the disposed view model: clearing the history
            // would otherwise flip CanUndo back to false through OnUndoStateChanged.
            UndoRedoManager.Instance.Clear();
            Assert.True(vm.CanUndo);
            // The playback clock and load generation are disposed with the editor.
            Assert.False(vm.Playback.IsLoading);
            // Surfaces errors safely even without an Application / window.
            await vm.ShowUnexpectedErrorAsync("kaboom");
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public async Task MainViewModel_ExportCommands_AwaitTheCaptureProvider_AndReportNoFrame()
    {
        bool previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            int calls = 0;
            vm.CaptureFrameProvider = () =>
            {
                calls++;
                return Task.FromResult<CameraCapture?>(null);
            };
            await vm.ExportDepthMapCommand.ExecuteAsync(null);
            await vm.ExportCameraIntrinsicsCommand.ExecuteAsync(null);
            await vm.ExportVisionPackageCommand.ExecuteAsync(null);
            Assert.Equal(3, calls);
            vm.Dispose();
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }
}
