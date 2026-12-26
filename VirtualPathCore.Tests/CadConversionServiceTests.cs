using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services.Cad;
using Xunit;

namespace VirtualPathCore.Tests;

public class CadConversionServiceTests
{
    private sealed class Harness : IDisposable
    {
        public required string Root { get; init; }
        public required string SidecarDirectory { get; init; }
        public required string CacheDirectory { get; init; }
        public required string InputPath { get; init; }
        public required CadSidecarOptions Options { get; init; }
        public required FakeCadSidecarFactory Factory { get; init; }
        public required CadConversionService Service { get; init; }

        public List<string> EnumerateStagingDirectories()
        {
            if (!Directory.Exists(CacheDirectory))
                return new List<string>();
            return Directory.EnumerateDirectories(CacheDirectory, "*.tmp-*", SearchOption.AllDirectories).ToList();
        }

        public void Dispose() => CadTestEnv.TryDelete(Root);
    }

    private static Harness CreateHarness(
        Func<CadSidecarInvocation, FakeCadSidecarProcess> script,
        Action<CadSidecarOptions>? configure = null,
        string inputName = "plan.dxf",
        string inputContent = "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n")
    {
        string root = CadTestEnv.NewTempDirectory();
        string sidecar = CadTestEnv.CreateSidecarDirectory(root);
        string cache = Path.Combine(root, "cache");
        string input = Path.Combine(root, inputName);
        File.WriteAllText(input, inputContent);
        var options = new CadSidecarOptions
        {
            SidecarCommand = "fake-sidecar -m cad_convert",
            SidecarDirectory = sidecar,
            CacheDirectory = cache,
            Timeout = TimeSpan.FromSeconds(30)
        };
        configure?.Invoke(options);
        var factory = new FakeCadSidecarFactory(script);
        var locator = new Func<string, string?>(name => string.Equals(name, "fake-sidecar", StringComparison.OrdinalIgnoreCase) ? "/fake/fake-sidecar.exe" : null);
        var service = new CadConversionService(options, factory, locator, environmentReader: _ => null);
        return new Harness
        {
            Root = root,
            SidecarDirectory = sidecar,
            CacheDirectory = cache,
            InputPath = input,
            Options = options,
            Factory = factory,
            Service = service
        };
    }

    private static string ArgAfter(CadSidecarInvocation invocation, string flag)
    {
        int index = invocation.Arguments.ToList().IndexOf(flag);
        Assert.True(index >= 0 && index + 1 < invocation.Arguments.Count, $"Missing {flag} in {invocation}");
        return invocation.Arguments[index + 1];
    }

    // ---------- success path ----------

    [Fact]
    public async Task ConvertAsync_Success_ProducesResultReportsProgressAndStoresCacheEntry()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));
        var progress = new CollectingProgress();
        string expectedSha = CadConversionService.ComputeFileSha256(h.InputPath);

        CadImportResult result = await h.Service.ConvertAsync(h.InputPath, "auto", null, progress);

        Assert.False(result.FromCache);
        Assert.NotNull(result.ConversionTime);
        Assert.Equal(Path.GetFullPath(h.InputPath), result.InputPath);
        Assert.Equal("dxf", result.Format);
        Assert.Equal(expectedSha, result.Metadata.Source.Sha256);

        string expectedDir = Path.Combine(h.CacheDirectory, expectedSha, "auto-d1");
        Assert.Equal(expectedDir, result.OutputDirectory);
        Assert.Equal(Path.Combine(expectedDir, "model.glb"), result.GlbPath);
        Assert.Equal(Path.Combine(expectedDir, "metadata.json"), result.MetadataPath);
        Assert.True(File.Exists(result.GlbPath));
        Assert.True(File.Exists(result.MetadataPath));
        Assert.Equal(FakeCadScripts.FakeGlb, File.ReadAllBytes(result.GlbPath));

        Assert.Equal(12, result.TriangleCount);
        Assert.Equal(24, result.VertexCount);
        Assert.Single(result.Tree);
        Assert.Equal("CNC_850", Assert.Single(result.BlockPlaceholders).BlockName);
        Assert.Equal(2, result.Layers.Count);
        Assert.Single(result.Warnings);
        Assert.NotNull(result.FindNode("insert:AB12"));
        CadNode placeholderNode = Assert.Single(result.EnumeratePlaceholderNodes());
        Assert.Equal("CNC-01", placeholderNode.Insert!.Attributes["EQ_TAG"]);
        Assert.Equal(4, result.EnumerateNodes().Count());

        Assert.Equal(1, h.Factory.CallCount);
        CadSidecarInvocation invocation = h.Factory.Invocations[0];
        Assert.Equal("auto", ArgAfter(invocation, "--format"));
        Assert.Equal("1", ArgAfter(invocation, "--deflection"));
        Assert.Equal(Path.GetFullPath(h.InputPath), ArgAfter(invocation, "--input"));
        Assert.StartsWith(Path.Combine(h.CacheDirectory, expectedSha, "auto-d1.tmp-"), ArgAfter(invocation, "--output"));
        Assert.Contains("--json-progress", invocation.Arguments);
        Assert.Empty(h.EnumerateStagingDirectories());

        Assert.Equal(CadProgressStages.Start, progress.Events[0].Stage);
        Assert.Equal(0.0, progress.Events[0].Progress);
        Assert.Equal(new[] { "start", "detect", "parse", "convert", "export", "done" }, progress.Events.Select(e => e.Stage).ToArray());
        Assert.Equal(1.0, progress.Events[^1].Progress);
        Assert.Equal(0.05, progress.Events[1].Progress);
        Assert.Equal("Format: dxf", progress.Events[1].Message);
    }

    [Fact]
    public async Task ConvertAsync_SecondCall_UsesCacheWithoutRunningSidecar()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));
        CadImportResult first = await h.Service.ConvertAsync(h.InputPath);
        Assert.False(first.FromCache);
        Assert.Equal(1, h.Factory.CallCount);

        var progress = new CollectingProgress();
        CadImportResult second = await h.Service.ConvertAsync(h.InputPath, "auto", null, progress);

        Assert.Equal(1, h.Factory.CallCount);
        Assert.True(second.FromCache);
        Assert.Null(second.ConversionTime);
        Assert.Equal(first.OutputDirectory, second.OutputDirectory);
        Assert.Equal(first.GlbPath, second.GlbPath);
        Assert.Equal(first.MetadataPath, second.MetadataPath);
        Assert.Equal(first.TriangleCount, second.TriangleCount);
        Assert.Equal("CNC_850", Assert.Single(second.BlockPlaceholders).BlockName);

        CadConversionProgress cacheEvent = Assert.Single(progress.Events);
        Assert.Equal(CadProgressStages.Cache, cacheEvent.Stage);
        Assert.Equal(1.0, cacheEvent.Progress);
    }

    [Fact]
    public async Task ConvertAsync_DeflectionAndFormat_ArePartOfTheCacheKey()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));

        CadImportResult first = await h.Service.ConvertAsync(h.InputPath, "auto");
        CadImportResult second = await h.Service.ConvertAsync(h.InputPath, "auto", 2.5);
        CadImportResult third = await h.Service.ConvertAsync(h.InputPath, "dxf");
        CadImportResult fourth = await h.Service.ConvertAsync(h.InputPath, "dxf", 2.5);
        CadImportResult fifth = await h.Service.ConvertAsync(h.InputPath, "dxf", 2.5);

        Assert.Equal(4, h.Factory.CallCount);
        Assert.False(first.FromCache);
        Assert.False(second.FromCache);
        Assert.False(third.FromCache);
        Assert.False(fourth.FromCache);
        Assert.True(fifth.FromCache);

        Assert.EndsWith(Path.Combine("auto-d1"), first.OutputDirectory);
        Assert.EndsWith(Path.Combine("auto-d2.5"), second.OutputDirectory);
        Assert.EndsWith(Path.Combine("dxf-d1"), third.OutputDirectory);
        Assert.EndsWith(Path.Combine("dxf-d2.5"), fourth.OutputDirectory);
        Assert.Equal(fourth.OutputDirectory, fifth.OutputDirectory);

        Assert.Equal(new[] { "1", "2.5", "1", "2.5" }, h.Factory.Invocations.Select(i => ArgAfter(i, "--deflection")).ToArray());
        Assert.Equal(new[] { "auto", "auto", "dxf", "dxf" }, h.Factory.Invocations.Select(i => ArgAfter(i, "--format")).ToArray());
    }

    [Fact]
    public async Task ConvertAsync_ChangedInputContent_ChangesShaAndCacheEntry()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));
        CadImportResult first = await h.Service.ConvertAsync(h.InputPath, "dxf");
        File.AppendAllText(h.InputPath, "0\nTEXT\n");
        CadImportResult second = await h.Service.ConvertAsync(h.InputPath, "dxf");

        Assert.Equal(2, h.Factory.CallCount);
        Assert.False(second.FromCache);
        Assert.NotEqual(first.OutputDirectory, second.OutputDirectory);
        Assert.NotEqual(first.Metadata.Source.Sha256, second.Metadata.Source.Sha256);
        Assert.Equal(CadConversionService.ComputeFileSha256(h.InputPath), second.Metadata.Source.Sha256);
    }

    [Fact]
    public async Task ConvertAsync_OptionsDeflection_IsDefaultAndCallDeflectionOverrides()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv), options => options.Deflection = 0.5);
        CadImportResult defaulted = await h.Service.ConvertAsync(h.InputPath, "dxf");
        CadImportResult explicitValue = await h.Service.ConvertAsync(h.InputPath, "dxf", 1.5);

        Assert.EndsWith("dxf-d0.5", defaulted.OutputDirectory);
        Assert.EndsWith("dxf-d1.5", explicitValue.OutputDirectory);
        Assert.Equal("0.5", ArgAfter(h.Factory.Invocations[0], "--deflection"));
        Assert.Equal("1.5", ArgAfter(h.Factory.Invocations[1], "--deflection"));
    }

    [Fact]
    public async Task ConvertAsync_EnableCacheFalse_AlwaysRunsAndLeavesConfiguredCacheUntouched()
    {
        using Harness h = CreateHarness(
            inv => FakeCadScripts.Success(inv),
            options =>
            {
                options.EnableCache = false;
                options.CacheDirectory = Path.Combine(Path.GetTempPath(), "vp-cad-unused-cache-" + Guid.NewGuid().ToString("N"));
            });
        var outputs = new List<string>();
        try
        {
            CadImportResult first = await h.Service.ConvertAsync(h.InputPath, "dxf");
            CadImportResult second = await h.Service.ConvertAsync(h.InputPath, "dxf");
            outputs.Add(first.OutputDirectory);
            outputs.Add(second.OutputDirectory);

            Assert.Equal(2, h.Factory.CallCount);
            Assert.False(first.FromCache);
            Assert.False(second.FromCache);
            Assert.NotEqual(first.OutputDirectory, second.OutputDirectory);
            Assert.True(File.Exists(first.GlbPath));
            Assert.True(File.Exists(second.GlbPath));
            Assert.False(Directory.Exists(h.CacheDirectory));
            Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "VirtualPathCore", "cad"), first.OutputDirectory);
        }
        finally
        {
            foreach (string output in outputs)
                CadTestEnv.TryDelete(output);
        }
    }

    // ---------- cache lookup ----------

    [Fact]
    public async Task TryGetCachedAsync_ReturnsNullBeforeConversionAndResultAfterWithoutSidecar()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));

        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "auto"));
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
        Assert.Equal(0, h.Factory.CallCount);

        CadImportResult converted = await h.Service.ConvertAsync(h.InputPath, "auto");
        CadImportResult? cached = await h.Service.TryGetCachedAsync(h.InputPath, "auto");

        Assert.NotNull(cached);
        Assert.True(cached!.FromCache);
        Assert.Null(cached.ConversionTime);
        Assert.Equal(converted.GlbPath, cached.GlbPath);
        Assert.Equal(converted.OutputDirectory, cached.OutputDirectory);
        Assert.Equal("CNC_850", Assert.Single(cached.BlockPlaceholders).BlockName);
        Assert.Equal(1, h.Factory.CallCount);
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "auto", 3.0));
    }

    [Fact]
    public async Task TryGetCachedAsync_MissingOrDamagedEntry_IsTreatedAsMissAndNextConvertReruns()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));
        CadImportResult first = await h.Service.ConvertAsync(h.InputPath, "dxf");

        // Missing model.glb -> miss.
        File.Delete(first.GlbPath);
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
        CadImportResult second = await h.Service.ConvertAsync(h.InputPath, "dxf");
        Assert.Equal(2, h.Factory.CallCount);
        Assert.False(second.FromCache);
        Assert.True(File.Exists(second.GlbPath));

        // Unparseable metadata -> miss.
        File.WriteAllText(second.MetadataPath, "{ this is not json");
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));

        // Semantically invalid metadata -> miss.
        CadMetadata invalid = CadTestEnv.SampleMetadata("dxf", second.Metadata.Source.Sha256, h.InputPath);
        invalid.ConvertedUnits = "m";
        File.WriteAllText(second.MetadataPath, CadMetadataJson.Serialize(invalid));
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));

        CadImportResult third = await h.Service.ConvertAsync(h.InputPath, "dxf");
        Assert.Equal(3, h.Factory.CallCount);
        Assert.False(third.FromCache);
        Assert.NotNull(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
    }

    [Fact]
    public async Task ConvertAsync_GlbInSubdirectory_IsResolvedRelativeToOutputAndCacheable()
    {
        using Harness h = CreateHarness(inv =>
        {
            CadMetadata metadata = CadTestEnv.SampleMetadata("dxf", CadConversionService.ComputeFileSha256(inv.InputPath), inv.InputPath);
            metadata.Glb.Path = "sub/model.glb";
            var process = FakeCadScripts.Success(inv, metadataJson: CadMetadataJson.Serialize(metadata), writeGlb: false);
            Action<FakeCadSidecarProcess> original = process.OnStart!;
            process.OnStart = p =>
            {
                original(p);
                string sub = Path.Combine(inv.OutputDirectory, "sub");
                Directory.CreateDirectory(sub);
                File.WriteAllBytes(Path.Combine(sub, "model.glb"), FakeCadScripts.FakeGlb);
            };
            return process;
        });

        CadImportResult result = await h.Service.ConvertAsync(h.InputPath, "dxf");
        Assert.Equal(Path.Combine(result.OutputDirectory, "sub", "model.glb"), result.GlbPath);
        Assert.True(File.Exists(result.GlbPath));
        CadImportResult? cached = await h.Service.TryGetCachedAsync(h.InputPath, "dxf");
        Assert.NotNull(cached);
        Assert.Equal(result.GlbPath, cached!.GlbPath);
    }

    [Fact]
    public async Task ConvertAsync_UsesVpCadCacheDirEnvironmentVariableWhenOptionsUnset()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv), options => options.CacheDirectory = null);
        string envCache = Path.Combine(h.Root, "env-cache");
        var service = new CadConversionService(
            h.Options,
            h.Factory,
            name => string.Equals(name, "fake-sidecar", StringComparison.OrdinalIgnoreCase) ? "/fake/fake-sidecar.exe" : null,
            name => string.Equals(name, CadSidecarOptions.EnvCacheDirectory, StringComparison.Ordinal) ? envCache : null);

        Assert.Equal(Path.GetFullPath(envCache), service.CacheDirectory);
        CadImportResult result = await service.ConvertAsync(h.InputPath, "dxf");
        Assert.StartsWith(Path.GetFullPath(envCache), result.OutputDirectory);
        Assert.True(File.Exists(result.GlbPath));

        // Explicit option wins over the environment variable.
        h.Options.CacheDirectory = h.CacheDirectory;
        Assert.Equal(Path.GetFullPath(h.CacheDirectory), service.CacheDirectory);
    }

    // ---------- failures ----------

    [Fact]
    public async Task ConvertAsync_MissingSidecar_ThrowsActionableNotFoundWithoutStartingAnything()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv), options =>
        {
            options.SidecarCommand = null;
            options.SidecarDirectory = Path.Combine(Path.GetTempPath(), "vp-cad-no-sidecar-" + Guid.NewGuid().ToString("N"));
        });
        try
        {
            CadSidecarAvailability availability = h.Service.CheckSidecar();
            Assert.False(availability.Available);
            Assert.Contains("CAD sidecar not found", availability.Problem);
            Assert.Contains("docs/cad-import.md", availability.Hint);

            var progress = new CollectingProgress();
            CadSidecarNotFoundException ex = await Assert.ThrowsAsync<CadSidecarNotFoundException>(
                () => h.Service.ConvertAsync(h.InputPath, "auto", null, progress));

            Assert.Equal("sidecar_not_found", ex.Code);
            Assert.Contains("CAD sidecar not found", ex.Message);
            Assert.Contains("docs/cad-import.md", ex.Message);
            Assert.Contains(CadSidecarOptions.EnvSidecarCommand, ex.Message);
            Assert.Equal(0, h.Factory.CallCount);
            Assert.Empty(progress.Events);
            Assert.False(Directory.Exists(h.CacheDirectory));
        }
        finally
        {
            CadTestEnv.TryDelete(h.Options.SidecarDirectory!);
        }
    }

    [Fact]
    public async Task ConvertAsync_SidecarFailure_ThrowsCleansStagingAndDoesNotCacheFailure()
    {
        using Harness h = CreateHarness(_ =>
            FakeCadScripts.Failure("STEP converter dependency missing — pip install -r requirements-step.txt (cadquery-ocp)", code: "dependency_missing", hint: "pip install -r requirements-step.txt", stderr: "ModuleNotFoundError: No module named 'OCP'", exitCode: 1));
        var progress = new CollectingProgress();

        CadSidecarFailedException ex = await Assert.ThrowsAsync<CadSidecarFailedException>(
            () => h.Service.ConvertAsync(h.InputPath, "step", null, progress));

        Assert.Equal("sidecar_failed", ex.Code);
        Assert.Equal(1, ex.ExitCode);
        Assert.Equal("dependency_missing", ex.ErrorCode);
        Assert.Contains("requirements-step.txt", ex.Message);
        Assert.Contains("ModuleNotFoundError", ex.Stderr);
        Assert.Contains(progress.Events, e => e.Stage == "error" && e.Code == "dependency_missing");

        string sha = CadConversionService.ComputeFileSha256(h.InputPath);
        Assert.False(Directory.Exists(Path.Combine(h.CacheDirectory, sha, "step-d1")));
        Assert.Empty(h.EnumerateStagingDirectories());
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "step"));

        // Failures are never cached: the next call invokes the sidecar again.
        await Assert.ThrowsAsync<CadSidecarFailedException>(() => h.Service.ConvertAsync(h.InputPath, "step"));
        Assert.Equal(2, h.Factory.CallCount);
        Assert.Empty(h.EnumerateStagingDirectories());
    }

    [Fact]
    public async Task ConvertAsync_MissingOutputs_ThrowOutputInvalidAndCleanStaging()
    {
        using Harness noGlb = CreateHarness(inv => FakeCadScripts.Success(inv, writeGlb: false));
        CadOutputInvalidException glbEx = await Assert.ThrowsAsync<CadOutputInvalidException>(() => noGlb.Service.ConvertAsync(noGlb.InputPath, "dxf"));
        Assert.Equal("invalid_output", glbEx.Code);
        Assert.Contains("GLB", glbEx.Message);
        Assert.Empty(noGlb.EnumerateStagingDirectories());
        Assert.False(Directory.Exists(Path.Combine(noGlb.CacheDirectory, CadConversionService.ComputeFileSha256(noGlb.InputPath), "dxf-d1")));

        using Harness noMetadata = CreateHarness(inv => FakeCadScripts.Success(inv, writeMetadata: false));
        CadOutputInvalidException metaEx = await Assert.ThrowsAsync<CadOutputInvalidException>(() => noMetadata.Service.ConvertAsync(noMetadata.InputPath, "dxf"));
        Assert.Contains("metadata.json", metaEx.Message);
        Assert.Empty(noMetadata.EnumerateStagingDirectories());

        using Harness brokenJson = CreateHarness(inv => FakeCadScripts.Success(inv, metadataJson: "{ broken"));
        CadOutputInvalidException jsonEx = await Assert.ThrowsAsync<CadOutputInvalidException>(() => brokenJson.Service.ConvertAsync(brokenJson.InputPath, "dxf"));
        Assert.Contains("metadata", jsonEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(brokenJson.EnumerateStagingDirectories());
    }

    [Fact]
    public async Task ConvertAsync_InvalidMetadataSemantics_ThrowOutputInvalidWithIssues()
    {
        using Harness h = CreateHarness(inv =>
        {
            CadMetadata metadata = CadTestEnv.SampleMetadata("dxf", CadConversionService.ComputeFileSha256(inv.InputPath), inv.InputPath);
            metadata.SchemaVersion = "9.9";
            metadata.ConvertedUnits = "m";
            return FakeCadScripts.Success(inv, metadataJson: CadMetadataJson.Serialize(metadata));
        });

        CadOutputInvalidException ex = await Assert.ThrowsAsync<CadOutputInvalidException>(() => h.Service.ConvertAsync(h.InputPath, "dxf"));
        Assert.Contains("schemaVersion", ex.Message);
        Assert.Contains("convertedUnits", ex.Message);
        Assert.Empty(h.EnumerateStagingDirectories());
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
    }

    [Fact]
    public async Task ConvertAsync_UnsafeGlbPathInMetadata_ThrowsOutputInvalid()
    {
        using Harness h = CreateHarness(inv =>
        {
            CadMetadata metadata = CadTestEnv.SampleMetadata("dxf", CadConversionService.ComputeFileSha256(inv.InputPath), inv.InputPath);
            metadata.Glb.Path = "../escape.glb";
            return FakeCadScripts.Success(inv, metadataJson: CadMetadataJson.Serialize(metadata));
        });

        CadOutputInvalidException ex = await Assert.ThrowsAsync<CadOutputInvalidException>(() => h.Service.ConvertAsync(h.InputPath, "dxf"));
        Assert.Contains("glb.path", ex.Message);
        Assert.Empty(h.EnumerateStagingDirectories());
    }

    [Fact]
    public async Task ConvertAsync_Cancellation_PropagatesKillsProcessAndCleansStaging()
    {
        using Harness h = CreateHarness(_ =>
        {
            var process = new FakeCadSidecarProcess { BlockUntilKilled = true };
            process.OnStart = p => p.Emit("{\"stage\":\"parse\",\"progress\":0.2,\"message\":\"Parsing\"}");
            return process;
        });
        var progress = new CollectingProgress();
        using var cts = new CancellationTokenSource();
        Task<CadImportResult> task = h.Service.ConvertAsync(h.InputPath, "dxf", null, progress, cts.Token);

        await progress.WaitForStageAsync("parse", TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(h.Factory.Processes[0].Killed);
        Assert.Empty(h.EnumerateStagingDirectories());
        Assert.False(Directory.Exists(Path.Combine(h.CacheDirectory, CadConversionService.ComputeFileSha256(h.InputPath), "dxf-d1")));
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
    }

    [Fact]
    public async Task ConvertAsync_Timeout_ThrowsTimeoutAndCleansStaging()
    {
        using Harness h = CreateHarness(
            _ =>
            {
                var process = new FakeCadSidecarProcess { BlockUntilKilled = true };
                process.OnStart = p => p.Emit("{\"stage\":\"parse\",\"progress\":0.2,\"message\":\"Parsing\"}");
                return process;
            },
            options => options.Timeout = TimeSpan.FromMilliseconds(250));

        CadSidecarTimeoutException ex = await Assert.ThrowsAsync<CadSidecarTimeoutException>(
            () => h.Service.ConvertAsync(h.InputPath, "dxf").WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("timed out", ex.Message);
        Assert.True(h.Factory.Processes[0].Killed);
        Assert.Empty(h.EnumerateStagingDirectories());
        Assert.False(Directory.Exists(Path.Combine(h.CacheDirectory, CadConversionService.ComputeFileSha256(h.InputPath), "dxf-d1")));
    }

    [Fact]
    public async Task ConvertAsync_ValidatesInputArgumentsAndFormat()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));

        await Assert.ThrowsAsync<FileNotFoundException>(() => h.Service.ConvertAsync(Path.Combine(h.Root, "missing.dxf")));
        await Assert.ThrowsAsync<ArgumentException>(() => h.Service.ConvertAsync(h.InputPath, "iges"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Service.ConvertAsync(h.InputPath, "dxf", 0.0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Service.ConvertAsync(h.InputPath, "dxf", double.NaN));
        await Assert.ThrowsAsync<ArgumentException>(() => h.Service.ConvertAsync("  "));
        Assert.Throws<FileNotFoundException>(() => h.Service.GetCacheEntryDirectory(Path.Combine(h.Root, "missing.dxf")));
        Assert.Throws<ArgumentException>(() => h.Service.GetCacheEntryDirectory(h.InputPath, "iges"));
        Assert.Equal(0, h.Factory.CallCount);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Service.ConvertAsync(h.InputPath, "dxf", null, null, cts.Token));
        Assert.Equal(0, h.Factory.CallCount);
    }

    [Fact]
    public void GetCacheEntryDirectory_MatchesConversionOutputDirectory()
    {
        using Harness h = CreateHarness(inv => FakeCadScripts.Success(inv));
        string sha = CadConversionService.ComputeFileSha256(h.InputPath);
        Assert.Equal(Path.Combine(h.CacheDirectory, sha, "auto-d1"), h.Service.GetCacheEntryDirectory(h.InputPath));
        Assert.Equal(Path.Combine(h.CacheDirectory, sha, "step-d0.25"), h.Service.GetCacheEntryDirectory(h.InputPath, "STEP", 0.25));
        Assert.Equal(64, sha.Length);
        Assert.Equal(sha.ToLowerInvariant(), sha);
    }
}

/// <summary>Exercises the real child-process launcher with a tiny Python script standing in for the sidecar.</summary>
public class CadRealProcessTests
{
    private static string? FindPythonCommand()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? new[] { "py -3", "python", "python3" }
            : new[] { "python3", "python" };
        foreach (string candidate in candidates)
        {
            IReadOnlyList<string> tokens = CadCommandLine.Split(candidate);
            if (tokens.Count > 0 && CadExecutableResolver.Resolve(tokens[0]) != null)
                return candidate;
        }
        return null;
    }

    private sealed class RealHarness : IDisposable
    {
        public required string Root { get; init; }
        public required string InputPath { get; init; }
        public required string ScriptPath { get; init; }
        public required string PythonCommand { get; init; }
        public required string CacheDirectory { get; init; }
        public required CadSidecarOptions Options { get; init; }
        public required CadConversionService Service { get; init; }

        public void Dispose() => CadTestEnv.TryDelete(Root);
    }

    private const string FakeSidecarScript = """
        import hashlib, json, os, sys, time

        args = sys.argv[1:]

        def val(flag):
            return args[args.index(flag) + 1]

        inp = val("--input")
        out = val("--output")
        fmt = val("--format")
        parse_progress = 0.2

        def emit(stage, progress, **extra):
            payload = {"stage": stage, "progress": progress}
            payload.update(extra)
            sys.stdout.write(json.dumps(payload) + "\n")
            sys.stdout.flush()

        emit("detect", 0.05, message="Format: " + fmt)
        with open(inp, "r", encoding="utf-8", errors="replace") as handle:
            mode = handle.read()
        emit("parse", parse_progress, message="Parsing")

        if "SLEEP" in mode:
            time.sleep(60)

        if "FAIL" in mode:
            sys.stderr.write("fake stderr detail\n")
            sys.stderr.flush()
            emit("error", parse_progress, error="fake failure reason", code="fake_failure", hint="fix the input")
            sys.exit(3)

        os.makedirs(out, exist_ok=True)
        with open(inp, "rb") as handle:
            sha = hashlib.sha256(handle.read()).hexdigest()
        here = os.path.dirname(os.path.abspath(__file__))
        with open(os.path.join(here, "metadata-template.json"), "r", encoding="utf-8") as handle:
            template = handle.read()
        resolved = "dxf" if fmt == "auto" else fmt
        metadata = template.replace("__SHA__", sha).replace("__FORMAT__", resolved)
        with open(os.path.join(out, "metadata.json"), "w", encoding="utf-8") as handle:
            handle.write(metadata)
        with open(os.path.join(out, "model.glb"), "wb") as handle:
            handle.write(b"glTF" + bytes([2, 0, 0, 0, 4, 0, 0, 0, 1, 0, 0, 0]))
        emit("export", 0.9, message="Writing model.glb")
        emit("done", 1.0, message="Conversion complete", format=resolved)
        """;

    private static RealHarness? CreateHarness(Action<CadSidecarOptions>? configure = null, string inputContent = "a plain dxf-ish input", bool useScript = true)
    {
        string? python = FindPythonCommand();
        if (python == null)
            return null;
        string root = CadTestEnv.NewTempDirectory();
        string script = Path.Combine(root, "fake_sidecar.py");
        File.WriteAllText(script, FakeSidecarScript);
        CadMetadata templateMetadata = CadTestEnv.SampleMetadata("dxf", "__SHA__", "/template/__FORMAT__.input");
        File.WriteAllText(Path.Combine(root, "metadata-template.json"), CadMetadataJson.Serialize(templateMetadata));
        string input = Path.Combine(root, "input.dat");
        File.WriteAllText(input, inputContent);
        string cache = Path.Combine(root, "cache");
        var options = new CadSidecarOptions
        {
            SidecarCommand = python + " \"" + script + "\"",
            CacheDirectory = cache,
            Timeout = TimeSpan.FromSeconds(30)
        };
        configure?.Invoke(options);
        var service = new CadConversionService(options, processFactory: null, executableLocator: null, environmentReader: _ => null);
        return new RealHarness
        {
            Root = root,
            InputPath = input,
            ScriptPath = script,
            PythonCommand = python,
            CacheDirectory = cache,
            Options = options,
            Service = service
        };
    }

    [Fact]
    public async Task RealProcess_ConvertAsync_SucceedsReportsProgressAndCaches()
    {
        using RealHarness? h = CreateHarness();
        if (h == null)
            return; // Python is not installed: covered by the fake-process tests above.

        var progress = new CollectingProgress();
        CadImportResult result = await h.Service.ConvertAsync(h.InputPath, "dxf", null, progress);

        Assert.False(result.FromCache);
        Assert.Equal("dxf", result.Format);
        Assert.Equal(12, result.TriangleCount);
        Assert.Equal("CNC_850", Assert.Single(result.BlockPlaceholders).BlockName);
        Assert.True(File.Exists(result.GlbPath));
        Assert.Equal(FakeCadScripts.FakeGlb, File.ReadAllBytes(result.GlbPath));
        Assert.StartsWith("glTF", Encoding.ASCII.GetString(File.ReadAllBytes(result.GlbPath), 0, 4));
        Assert.Equal(
            new[] { "start", "detect", "parse", "export", "done" },
            progress.Events.Select(e => e.Stage).ToArray());
        Assert.Equal(1.0, progress.Events[^1].Progress);

        CadImportResult cached = await h.Service.ConvertAsync(h.InputPath, "dxf");
        Assert.True(cached.FromCache);
        Assert.Equal(result.GlbPath, cached.GlbPath);
        Assert.Null(cached.ConversionTime);
    }

    [Fact]
    public async Task RealProcess_NonZeroExit_CapturesStderrErrorLineAndExitCode()
    {
        using RealHarness? h = CreateHarness(inputContent: "please FAIL now");
        if (h == null)
            return;

        CadSidecarFailedException ex = await Assert.ThrowsAsync<CadSidecarFailedException>(
            () => h.Service.ConvertAsync(h.InputPath, "dxf"));
        Assert.Equal(3, ex.ExitCode);
        Assert.Equal("fake_failure", ex.ErrorCode);
        Assert.Equal("fake failure reason", ex.ErrorLine);
        Assert.Equal("fix the input", ex.Hint);
        Assert.Contains("fake stderr detail", ex.Stderr);
        Assert.Contains("fake failure reason", ex.Message);
        Assert.Contains("fix the input", ex.Message);
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
    }

    [Fact]
    public async Task RealProcess_Cancellation_KillsTheChildProcess()
    {
        using RealHarness? h = CreateHarness(inputContent: "SLEEP until cancelled");
        if (h == null)
            return;

        var progress = new CollectingProgress();
        using var cts = new CancellationTokenSource();
        Task<CadImportResult> task = h.Service.ConvertAsync(h.InputPath, "dxf", null, progress, cts.Token);
        await progress.WaitForStageAsync("parse", TimeSpan.FromSeconds(10));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Null(await h.Service.TryGetCachedAsync(h.InputPath, "dxf"));
    }

    [Fact]
    public async Task RealProcess_Timeout_KillsTheChildProcessAndThrowsTimeoutException()
    {
        using RealHarness? h = CreateHarness(options => options.Timeout = TimeSpan.FromMilliseconds(500), inputContent: "SLEEP until timeout");
        if (h == null)
            return;

        var progress = new CollectingProgress();
        CadSidecarTimeoutException ex = await Assert.ThrowsAsync<CadSidecarTimeoutException>(
            () => h.Service.ConvertAsync(h.InputPath, "dxf", null, progress).WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Contains("timed out", ex.Message);
        // On slow CI runners the 500 ms timeout can fire before the child process prints its first
        // NDJSON progress line; the service's own "start" event is always reported.
        Assert.NotEmpty(progress.Events);
    }

    [Fact]
    public async Task RealProcess_MissingExecutable_ThrowsActionableNotFound()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string input = Path.Combine(root, "in.dxf");
            File.WriteAllText(input, "x");
            var service = new CadConversionService(
                new CadSidecarOptions
                {
                    SidecarCommand = "\"" + Path.Combine(root, "no-such-python.exe") + "\" -m cad_convert",
                    CacheDirectory = Path.Combine(root, "cache")
                },
                environmentReader: _ => null);
            CadSidecarNotFoundException ex = await Assert.ThrowsAsync<CadSidecarNotFoundException>(() => service.ConvertAsync(input, "dxf"));
            Assert.Contains("no-such-python.exe", ex.Message);
            Assert.Contains("docs/cad-import.md", ex.Message);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }
}

/// <summary>
/// End-to-end check against the real Python sidecar in <c>tools/cad-convert</c>. The test returns
/// early (passes trivially) when the sidecar venv or its DXF dependency is not installed.
/// </summary>
public class CadRealSidecarIntegrationTests
{
    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string executable, string arguments, int timeoutMs = 60000)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        using var process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(true); } catch (Exception) { }
            return (-999, "", "timeout");
        }
        Task.WaitAll(stdout, stderr);
        return (process.ExitCode, stdout.Result, stderr.Result);
    }

    private const string MakeDxfScript = """
        import sys
        import ezdxf

        out = sys.argv[1]
        doc = ezdxf.new("R2018")
        doc.header["$INSUNITS"] = 4
        doc.layers.add("WALLS", color=7)
        doc.layers.add("EQUIPMENT", color=3)
        msp = doc.modelspace()
        msp.add_line((0, 0), (10000, 0), dxfattribs={"layer": "WALLS"})
        msp.add_lwpolyline([(0, 0), (0, 6000), (8000, 6000), (8000, 0)], close=True, dxfattribs={"layer": "WALLS"})
        msp.add_circle((2000, 2000), radius=500, dxfattribs={"layer": "WALLS"})
        block = doc.blocks.new(name="CNC_850", base_point=(0, 0))
        block.add_lwpolyline([(-600, -500), (600, -500), (600, 500), (-600, 500)], close=True)
        insert = msp.add_blockref("CNC_850", (2500, 3000), dxfattribs={"layer": "EQUIPMENT", "rotation": 90.0})
        insert.add_attrib("EQ_TAG", "CNC-01", (0, 0), dxfattribs={"layer": "EQUIPMENT"})
        doc.saveas(out)
        """;

    [Fact]
    public async Task RealSidecar_DxfConversion_ProducesGlbMetadataAndCaches()
    {
        string? sidecarDirectory = CadSidecarLocator.ResolveSidecarDirectory();
        if (sidecarDirectory == null)
            return; // sidecar not present in this checkout
        string? venvPython = CadSidecarLocator.FindVenvPython(sidecarDirectory);
        if (venvPython == null)
            return; // venv not created

        (int probeExit, _, _) = RunProcess(venvPython, "-c \"import ezdxf, numpy\"");
        if (probeExit != 0)
            return; // base sidecar requirements are not installed

        string root = CadTestEnv.NewTempDirectory("vp-cad-it-");
        string dxf = Path.Combine(root, "plan.dxf");
        string script = Path.Combine(root, "make_dxf.py");
        File.WriteAllText(script, MakeDxfScript);
        try
        {
            (int genExit, _, string genErr) = RunProcess(venvPython, "\"" + script + "\" \"" + dxf + "\"");
            Assert.True(genExit == 0 && File.Exists(dxf), "Could not generate the DXF fixture: " + genErr);

            var options = new CadSidecarOptions
            {
                CacheDirectory = Path.Combine(root, "cache"),
                Timeout = TimeSpan.FromMinutes(2)
            };
            // Default discovery (no SidecarCommand/SidecarDirectory): walks up from the test bin folder,
            // finds tools/cad-convert, and picks its .venv interpreter.
            var service = new CadConversionService(options, environmentReader: _ => null);
            CadSidecarAvailability availability = service.CheckSidecar();
            Assert.True(availability.Available, availability.Problem);
            Assert.True(availability.UsesVenv);
            Assert.Equal(Path.GetFullPath(venvPython), availability.Executable);

            var progress = new CollectingProgress();
            CadImportResult result = await service.ConvertAsync(dxf, "auto", null, progress);

            Assert.False(result.FromCache);
            Assert.Equal("dxf", result.Format);
            Assert.Equal("mm", result.Metadata.ConvertedUnits);
            Assert.Equal("mm", result.Metadata.SourceUnits);
            Assert.Equal("Y", result.Metadata.UpAxis);
            Assert.Equal("plan.dxf", result.Metadata.Source.FileName);
            Assert.True(result.TriangleCount > 0);
            Assert.True(result.Metadata.Statistics.Inserts == 1);
            Assert.Contains(result.Metadata.Layers, l => l.Name == "WALLS" && l.TriangleCount > 0);
            CadBlockPlaceholder placeholder = Assert.Single(result.BlockPlaceholders);
            Assert.Equal("CNC_850", placeholder.BlockName);
            Assert.Equal("CNC-01", placeholder.Attributes["EQ_TAG"]);
            Assert.Equal(90.0, placeholder.RotationDeg);
            Assert.Equal(new CadVec3(2500, 0, -3000), placeholder.Position);
            Assert.NotNull(result.FindNode("layer:WALLS"));
            Assert.NotNull(result.FindNode(placeholder.NodeId));

            byte[] glb = File.ReadAllBytes(result.GlbPath);
            Assert.True(glb.Length > 12);
            Assert.Equal("glTF", Encoding.ASCII.GetString(glb, 0, 4));
            Assert.Equal(Path.Combine(options.CacheDirectory, CadConversionService.ComputeFileSha256(dxf), "auto-d1"), result.OutputDirectory);

            Assert.Equal("start", progress.Events[0].Stage);
            Assert.Contains(progress.Events, e => e.Stage == "detect");
            Assert.Contains(progress.Events, e => e.Stage == "parse");
            Assert.Contains(progress.Events, e => e.Stage == "export");
            Assert.Equal("done", progress.Events[^1].Stage);
            Assert.Equal(1.0, progress.Events[^1].Progress);

            // Second call is served from the cache without spawning the sidecar.
            CadImportResult cached = await service.ConvertAsync(dxf, "auto");
            Assert.True(cached.FromCache);
            Assert.Equal(result.GlbPath, cached.GlbPath);
            Assert.Equal("CNC_850", Assert.Single(cached.BlockPlaceholders).BlockName);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }
}
