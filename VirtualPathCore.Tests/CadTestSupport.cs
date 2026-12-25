using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services.Cad;

namespace VirtualPathCore.Tests;

/// <summary>Shared fixtures for the CAD pipeline tests (no Python or real sidecar needed).</summary>
internal static class CadTestEnv
{
    public static string NewTempDirectory(string prefix = "vp-cad-")
    {
        string dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception)
        {
            // Best-effort test cleanup.
        }
    }

    /// <summary>Create a directory that looks like <c>tools/cad-convert</c> (only the package marker file).</summary>
    public static string CreateSidecarDirectory(string parent, string folderName = "tools/cad-convert")
    {
        string dir = Path.Combine(parent, folderName.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.Combine(dir, "cad_convert"));
        File.WriteAllText(Path.Combine(dir, "cad_convert", "__main__.py"), "# fake sidecar marker\n");
        return dir;
    }

    public static CadMetadata SampleMetadata(string format, string sha256, string inputPath, int triangles = 12)
    {
        var root = new CadNode
        {
            Id = "root",
            Name = Path.GetFileNameWithoutExtension(inputPath),
            Kind = CadNodeKinds.Root,
            SourceId = format + ":root",
            ClassName = format.ToUpperInvariant(),
            TriangleCount = triangles,
            VertexCount = 24,
            BoundingBox = new CadBoundingBox { Min = new CadVec3(0, 0, -500), Max = new CadVec3(1000, 100, 0) }
        };
        var placeholders = new List<CadBlockPlaceholder>();
        var layers = new List<CadLayerInfo>();
        if (format == "dxf")
        {
            var insert = new CadBlockInsert
            {
                BlockName = "CNC_850",
                Layer = "EQUIPMENT",
                Handle = "AB12",
                Position = new CadVec3(250, 0, -300),
                RotationDeg = 90,
                Scale = new CadVec3(1, 1, 1),
                Attributes = new Dictionary<string, string> { ["EQ_TAG"] = "CNC-01" }
            };
            var placeholderNode = new CadNode
            {
                Id = "insert:AB12",
                Name = "CNC_850",
                Kind = CadNodeKinds.Placeholder,
                SourceId = "insert:AB12",
                ClassName = "INSERT",
                Layer = "EQUIPMENT",
                Insert = insert
            };
            var wallNode = new CadNode
            {
                Id = "layer:WALLS",
                Name = "WALLS",
                Kind = CadNodeKinds.Layer,
                SourceId = "layer:WALLS",
                ClassName = "Layer",
                Layer = "WALLS",
                TriangleCount = triangles,
                VertexCount = 24,
                BoundingBox = new CadBoundingBox { Min = new CadVec3(0, 0, -500), Max = new CadVec3(1000, 0, 0) },
                Material = new CadMaterialHint { Name = "Layer WALLS", BaseColor = "#ffffff", Opacity = 1.0 }
            };
            wallNode.Children.Add(placeholderNode);
            var equipmentNode = new CadNode
            {
                Id = "layer:EQUIPMENT",
                Name = "EQUIPMENT",
                Kind = CadNodeKinds.Layer,
                SourceId = "layer:EQUIPMENT",
                ClassName = "Layer",
                Layer = "EQUIPMENT",
                Material = new CadMaterialHint { Name = "Layer EQUIPMENT", BaseColor = "#00ff00", Opacity = 1.0 }
            };
            root.Children.Add(wallNode);
            root.Children.Add(equipmentNode);
            placeholders.Add(new CadBlockPlaceholder
            {
                NodeId = placeholderNode.Id,
                BlockName = insert.BlockName,
                Layer = insert.Layer,
                Handle = insert.Handle,
                Position = insert.Position,
                RotationDeg = insert.RotationDeg,
                Scale = insert.Scale,
                Attributes = new Dictionary<string, string>(insert.Attributes)
            });
            layers.Add(new CadLayerInfo { Name = "WALLS", Color = "#ffffff", Visible = true, EntityCount = 5, TriangleCount = triangles });
            layers.Add(new CadLayerInfo { Name = "EQUIPMENT", Color = "#00ff00", Visible = true, EntityCount = 1, TriangleCount = 0 });
        }
        else
        {
            root.Children.Add(new CadNode
            {
                Id = "part:0",
                Name = "Part 1",
                Kind = CadNodeKinds.Component,
                SourceId = "part:0",
                ClassName = format == "step" ? "Component" : "IfcWall",
                TriangleCount = triangles,
                VertexCount = 24,
                BoundingBox = new CadBoundingBox { Min = new CadVec3(0, 0, -500), Max = new CadVec3(1000, 100, 0) },
                Material = new CadMaterialHint { Name = "Part material", BaseColor = "#b4bcc8", Opacity = 1.0 }
            });
        }

        var metadata = new CadMetadata
        {
            SchemaVersion = "1.0",
            Generator = "test-fake 0.1.0",
            Source = new CadSourceInfo
            {
                Path = inputPath,
                FileName = Path.GetFileName(inputPath),
                Format = format,
                SizeBytes = File.Exists(inputPath) ? new FileInfo(inputPath).Length : 0,
                Sha256 = sha256
            },
            SourceUnits = "mm",
            SourceUnitScaleToMm = 1.0,
            ConvertedUnits = "mm",
            UpAxis = "Y",
            Handedness = "right",
            Deflection = 1.0,
            Glb = new CadGlbInfo
            {
                Path = "model.glb",
                SizeBytes = 8,
                TriangleCount = triangles,
                VertexCount = 24,
                NodeCount = 2,
                MaterialCount = 1
            },
            Statistics = new CadStatistics
            {
                Nodes = 2,
                Meshes = 1,
                Triangles = triangles,
                Vertices = 24,
                Layers = layers.Count,
                Inserts = placeholders.Count,
                Entities = 5,
                SkippedEntities = 1
            },
            BoundingBox = new CadBoundingBox { Min = new CadVec3(0, 0, -500), Max = new CadVec3(1000, 100, 0) },
            Tree = new List<CadNode> { root },
            BlockPlaceholders = placeholders,
            Layers = layers,
            Warnings = new List<string> { "sample warning" }
        };
        metadata.Statistics.Nodes = metadata.EnumerateNodes().Count();
        return metadata;
    }
}

/// <summary>In-memory sidecar process driven by channels; no child process is spawned.</summary>
internal sealed class FakeCadSidecarProcess : ICadSidecarProcess
{
    private readonly Channel<string> _stdout = Channel.CreateUnbounded<string>();
    private readonly Channel<string> _stderr = Channel.CreateUnbounded<string>();
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _exitCode = -1;

    public Action<FakeCadSidecarProcess>? OnStart { get; set; }

    /// <summary>When true the process stays alive after <see cref="Start"/> until <see cref="Complete"/> or <see cref="Kill"/>.</summary>
    public bool BlockUntilKilled { get; set; }

    /// <summary>When true <see cref="Start"/> throws <see cref="Win32Exception"/>.</summary>
    public bool ThrowOnStart { get; set; }

    /// <summary>Exit code passed to <see cref="Complete"/> when <see cref="BlockUntilKilled"/> is false.</summary>
    public int ExitCodeToReturn { get; set; }

    public bool StartCalled { get; private set; }
    public bool Killed { get; private set; }
    public bool Disposed { get; private set; }

    public bool HasExited => _exited.Task.IsCompleted;

    public int ExitCode => _exitCode;

    public void Start()
    {
        StartCalled = true;
        if (ThrowOnStart)
            throw new Win32Exception("The system cannot find the file specified.");
        OnStart?.Invoke(this);
        if (!BlockUntilKilled)
            Complete(ExitCodeToReturn);
    }

    public void Complete(int exitCode)
    {
        _exitCode = exitCode;
        _stdout.Writer.TryComplete();
        _stderr.Writer.TryComplete();
        _exited.TrySetResult();
    }

    public void Emit(string line) => _stdout.Writer.TryWrite(line);

    public void EmitError(string line) => _stderr.Writer.TryWrite(line);

    public void Kill()
    {
        Killed = true;
        _exitCode = -1;
        _stdout.Writer.TryComplete();
        _stderr.Writer.TryComplete();
        _exited.TrySetResult();
    }

    public async Task<string?> ReadStandardOutputLineAsync(CancellationToken cancellationToken)
    {
        while (await _stdout.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_stdout.Reader.TryRead(out string? line))
                return line;
        }
        return null;
    }

    public async Task<string?> ReadStandardErrorLineAsync(CancellationToken cancellationToken)
    {
        while (await _stderr.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_stderr.Reader.TryRead(out string? line))
                return line;
        }
        return null;
    }

    public Task WaitForExitAsync(CancellationToken cancellationToken) => _exited.Task.WaitAsync(cancellationToken);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _stdout.Writer.TryComplete();
        _stderr.Writer.TryComplete();
        _exited.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeCadSidecarFactory : ICadSidecarProcessFactory
{
    private readonly Func<CadSidecarInvocation, FakeCadSidecarProcess> _script;
    private readonly object _gate = new();

    public FakeCadSidecarFactory(Func<CadSidecarInvocation, FakeCadSidecarProcess> script) => _script = script;

    public List<CadSidecarInvocation> Invocations { get; } = new();

    public List<FakeCadSidecarProcess> Processes { get; } = new();

    public int CallCount
    {
        get { lock (_gate) return Invocations.Count; }
    }

    public ICadSidecarProcess Create(CadSidecarInvocation invocation)
    {
        FakeCadSidecarProcess process = _script(invocation);
        lock (_gate)
        {
            Invocations.Add(invocation);
            Processes.Add(process);
        }
        return process;
    }
}

/// <summary>Thread-safe synchronous progress collector (unlike <see cref="Progress{T}"/> it never posts asynchronously).</summary>
internal sealed class CollectingProgress : IProgress<CadConversionProgress>
{
    private readonly object _gate = new();
    private readonly List<CadConversionProgress> _events = new();
    private readonly List<(string Stage, TaskCompletionSource Tcs)> _waiters = new();

    public void Report(CadConversionProgress value)
    {
        lock (_gate)
        {
            _events.Add(value);
            foreach (var waiter in _waiters.Where(w => string.Equals(w.Stage, value.Stage, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                waiter.Tcs.TrySetResult();
                _waiters.Remove(waiter);
            }
        }
    }

    public IReadOnlyList<CadConversionProgress> Events
    {
        get { lock (_gate) return _events.ToList(); }
    }

    public Task WaitForStageAsync(string stage, TimeSpan timeout)
    {
        TaskCompletionSource tcs;
        lock (_gate)
        {
            if (_events.Any(e => string.Equals(e.Stage, stage, StringComparison.OrdinalIgnoreCase)))
                return Task.CompletedTask;
            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((stage, tcs));
        }
        return tcs.Task.WaitAsync(timeout);
    }
}

/// <summary>Ready-made fake sidecar scripts writing outputs into the invocation's output directory.</summary>
internal static class FakeCadScripts
{
    public static readonly byte[] FakeGlb = { (byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 4, 0, 0, 0, 1, 0, 0, 0 };

    public static FakeCadSidecarProcess Success(
        CadSidecarInvocation invocation,
        string? format = null,
        int triangles = 12,
        string? metadataJson = null,
        bool writeMetadata = true,
        bool writeGlb = true,
        Action<FakeCadSidecarProcess>? afterOutputs = null)
    {
        var process = new FakeCadSidecarProcess();
        process.OnStart = p =>
        {
            string resolvedFormat = format ?? (invocation.Format == "auto" ? "dxf" : invocation.Format);
            string sha = CadConversionService.ComputeFileSha256(invocation.InputPath);
            p.Emit("{\"stage\":\"detect\",\"progress\":0.05,\"message\":\"Format: " + resolvedFormat + "\"}");
            p.Emit("{\"stage\":\"parse\",\"progress\":0.3,\"message\":\"Parsed\"}");
            p.Emit("{\"stage\":\"convert\",\"progress\":0.6}");
            p.Emit("{\"stage\":\"export\",\"progress\":0.9}");
            if (writeMetadata)
            {
                string json = metadataJson ?? CadMetadataJson.Serialize(CadTestEnv.SampleMetadata(resolvedFormat, sha, invocation.InputPath, triangles));
                File.WriteAllText(Path.Combine(invocation.OutputDirectory, "metadata.json"), json);
            }
            if (writeGlb)
                File.WriteAllBytes(Path.Combine(invocation.OutputDirectory, "model.glb"), FakeGlb);
            p.Emit("{\"stage\":\"done\",\"progress\":1.0,\"message\":\"Conversion complete\"}");
            afterOutputs?.Invoke(p);
        };
        return process;
    }

    public static FakeCadSidecarProcess Failure(string error, string code = "conversion_failed", string? hint = null, string stderr = "sidecar traceback line", int exitCode = 1)
    {
        var process = new FakeCadSidecarProcess { ExitCodeToReturn = exitCode };
        process.OnStart = p =>
        {
            p.Emit("{\"stage\":\"parse\",\"progress\":0.2,\"message\":\"Parsing\"}");
            string escaped = error.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string hintJson = hint == null ? "" : ",\"hint\":\"" + hint.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            p.Emit("{\"stage\":\"error\",\"progress\":0.2,\"error\":\"" + escaped + "\",\"code\":\"" + code + "\"" + hintJson + "}");
            if (!string.IsNullOrEmpty(stderr))
                p.EmitError(stderr);
        };
        return process;
    }
}
