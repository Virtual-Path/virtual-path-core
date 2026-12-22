using System.Text;
using VirtualPathCore.Services;

namespace VirtualPathCore.CameraBridge;

/// <summary>
/// 第三段：把引擎场景渲染成 MJPEG 视频流，供 <c>virtual-path-vision</c> 的
/// <c>Network Stream</c> 源直接消费（vision 侧零代码改动）。
///
/// 启动后保持运行，Ctrl+C 退出：
/// <code>
/// VirtualPathCore.CameraBridge --serve --port 8080 --fps 30
/// # 然后在 vision app 里：Source = Network Stream, URL = http://127.0.0.1:8080/cam1
/// </code>
/// </summary>
internal static class ServeProgram
{
    public static int Run(int width, int height, int port, double fps, IndustrialSceneOptions? sceneOptions = null)
    {
        bool generatedScene = sceneOptions != null;
        Console.WriteLine();
        Console.WriteLine("=== virtual camera server ===");
        Console.WriteLine($"  scene      : {(generatedScene ? sceneOptions!.SceneType.ToString() : "DemoScene (animated production line)")}");
        Console.WriteLine($"  resolution : {width}x{height}");
        Console.WriteLine($"  fps        : {fps:0.##}");
        Console.WriteLine($"  stream url : http://127.0.0.1:{port}/cam1");
        Console.WriteLine($"  depth url  : http://127.0.0.1:{port}/cam1/depth");
        Console.WriteLine($"  rgb url    : http://127.0.0.1:{port}/cam1/rgb");
        Console.WriteLine($"  calib url  : http://127.0.0.1:{port}/cam1/intrinsics");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;   // 阻止进程被立即杀掉，走优雅退出
            Console.WriteLine("\n[serve] shutting down...");
            cts.Cancel();
        };

        using var host = new HeadlessGraphicsHost(width, height);
        using var target = new OffscreenTarget(host, width, height);
        var broker = new CameraSnapshotBroker();
        async Task<(byte[] Body, string ContentType)?> HandleEndpoint(string path, CancellationToken ct)
        {
            switch (path.ToLowerInvariant())
            {
                case "/cam1/depth":
                    return (await broker.RequestDepthAsync(ct).ConfigureAwait(false), "image/png");
                case "/cam1/rgb":
                    return (await broker.RequestRgbAsync(ct).ConfigureAwait(false), "image/jpeg");
                case "/cam1/intrinsics":
                    return (Encoding.UTF8.GetBytes(broker.GetIntrinsicsJson()), "application/json");
                default:
                    return null;
            }
        }
        using var server = new MjpegServer(port, HandleEndpoint);

        var sceneService = new SceneService();
        var drawing = new SimpleDrawingService();

        // 宿主负责绑定绘制目标：绘图服务假定 FBO 已就绪
        // （Avalonia 的 Renderer.RenderScene() 也是这么做的）
        host.OnRender += delta =>
        {
            target.Bind();
            drawing.Render(delta);
        };
        host.OnUpdate += delta => drawing.Update(delta);

        drawing.Load(new object[] { host, sceneService });
        if (generatedScene)
        {
            IndustrialSceneGenerator.Build(sceneService, sceneOptions);
            var preset = IndustrialSceneGenerator.GetCameraPreset(sceneOptions!.SceneType);
            drawing.SetCameraPose(preset.Target, preset.Distance, preset.PitchDegrees, preset.YawDegrees);
            drawing.SetCameraFov(preset.FovDegrees);
            // Generated scenes ship with a looping preset animation; play it for the live stream.
            sceneService.Animation?.Play();
        }
        else
        {
            DemoScene.Build(sceneService);
            DemoScene.FrameCamera(drawing);
        }

        Console.WriteLine($"  camera pos : {drawing.CameraPosition}");
        if (generatedScene && sceneService.Animation is { } presetAnimation)
            Console.WriteLine($"  animation  : looping preset ({presetAnimation.MaxTime:0.#} s)");

        server.Start();

        // 用 Stopwatch 控制节拍：真实节拍比"每轮固定开销"更接近相机行为
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double frameInterval = 1.0 / Math.Max(1.0, fps);
        long nextFrameDue = 0;
        int frameIndex = 0;
        int pushed = 0;

        Console.WriteLine("[serve] waiting for client (Ctrl+C to stop)");

        while (!cts.IsCancellationRequested)
        {
            // 到点才渲染：无客户端时不必空转占 GPU
            if (clock.Elapsed.TotalMilliseconds < nextFrameDue)
            {
                cts.Token.WaitHandle.WaitOne(2);
                continue;
            }

            double delta = frameInterval;
            if (!generatedScene) DemoScene.Animate(sceneService, delta);
            host.RenderFrameAlways(delta);
            frameIndex++;

            broker.UpdateIntrinsics(DepthSnapshot.BuildIntrinsicsJson(
                width, height, drawing.CameraFovDegrees, drawing.CameraPosition,
                drawing.CameraFront, drawing.CameraRight, drawing.CameraUp,
                drawing.CameraNear, drawing.CameraFar));

            if (broker.HasDepthRequests)
            {
                float[] depthNorm = target.ReadDepthNormalized();
                ushort[] mm = DepthSnapshot.ToMillimetres(depthNorm, width, height, drawing.CameraNear, drawing.CameraFar);
                broker.CompleteDepth(Png16Writer.EncodeGray16(mm, width, height));
            }

            bool hasClient = server.HasClient;
            bool rgbRequested = broker.HasRgbRequests;
            if (hasClient || rgbRequested)
            {
                byte[] rgba = target.ReadPixelsRgba();
                byte[] jpegBytes = JpegEncoder.Encode(rgba, width, height, 80);
                if (rgbRequested) broker.CompleteRgb(jpegBytes);
                if (hasClient && server.PushFrame(jpegBytes))
                {
                    pushed++;
                    if (pushed == 1 || pushed % 150 == 0)
                        Console.WriteLine($"[serve] streaming... frame {frameIndex}, pushed {pushed}");
                }
            }

            // 下一帧到期时间（以绝对时刻为准，避免累积漂移）
            nextFrameDue = (long)(clock.Elapsed.TotalMilliseconds + frameInterval * 1000.0);
        }

        Console.WriteLine($"[serve] stopped after {frameIndex} frames, {pushed} pushed");
        drawing.Unload();
        return 0;
    }
}
