using System.Diagnostics;
using System.Numerics;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.D3D12;

namespace Aibou.Benchmarks;

/// <summary>
/// Interactive Direct3D 12 window for live inspection of virtualized geometry PBR shading, Cluster IDs, Hybrid HW/SW rasterizer split, and LRU geometry page streaming.
/// </summary>
public static class VirtualGeometryWindowRunner
{
    public static void RunWindowed(float errorThresholdPixels = 0.75f)
    {
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }

        Console.WriteLine($"Virtual geometry screen-space error: {errorThresholdPixels:R} px");
        const uint width = 1280;
        const uint height = 720;

        Console.WriteLine("Building 500k-tri QEM Cluster DAG for interactive Visibility Buffer window...");
        var mesh = VirtualGeometryBenchmarkRunner.GenerateDisplacedGridMesh("Terrain500k", 500, size: 12f);
        var dag = ClusterDagBuilder.Build(mesh, maxLevels: 8);

        var vgPass = new VirtualizedGeometryPass(width, height)
        {
            ErrorThreshold = errorThresholdPixels,
            HwRasterThresholdPx = 12.0f,
            VisualizationMode = 0u
        };

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = "Aibou Virtualized Geometry | 1:PBR 2:Clusters 3:HW/SW Split | W/S:Zoom SPACE:Pause ESC:Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            })
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
            })
            .AddRenderPass(_ => vgPass)
            .Build();

        using var passLifetime = vgPass;
        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var compiler = host.Services.GetRequiredService<IShaderCompiler>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        vgPass.Initialize(rhi, compiler, dag, maxResidentPages: 128);
        if (vgPass.PagePool is not null)
        {
            vgPass.PagePool.MaxLoadsPerFrame = 8;
        }

        var window = platform.Window;
        var input = platform.Input;
        rhi.ConfigureSwapChain(window.NativeHandle, window.Width, window.Height);

        float angle = 0.4f;
        float distance = 12.0f;
        bool paused = false;
        bool spaceWasDown = false;
        var sw = Stopwatch.StartNew();
        double lastHudPrint = 0;

        Console.WriteLine("Controls: [1] PBR Shading | [2] Cluster IDs | [3] HW(Orange)/SW(Green) Split | [W/S] Zoom | [SPACE] Pause | [ESC] Exit");

        while (!window.IsClosing && window.PumpEvents())
        {
            if (input.IsKeyDown(KeyCode.Escape))
            {
                break;
            }

            if (input.IsKeyDown(KeyCode.D1))
            {
                vgPass.VisualizationMode = 0u;
            }

            if (input.IsKeyDown(KeyCode.D2))
            {
                vgPass.VisualizationMode = 1u;
            }

            if (input.IsKeyDown(KeyCode.D3))
            {
                vgPass.VisualizationMode = 2u;
            }

            bool spaceDown = input.IsKeyDown(KeyCode.Space);
            if (spaceDown && !spaceWasDown)
            {
                paused = !paused;
            }

            spaceWasDown = spaceDown;

            if (input.IsKeyDown(KeyCode.W) || input.IsKeyDown(KeyCode.Up))
            {
                distance = MathF.Max(3.5f, distance - 0.18f);
            }

            if (input.IsKeyDown(KeyCode.S) || input.IsKeyDown(KeyCode.Down))
            {
                distance = MathF.Min(45.0f, distance + 0.18f);
            }

            if (!paused)
            {
                angle += 0.008f;
            }

            renderer.Scene.Camera.Position = new Vector3(MathF.Sin(angle) * distance, distance * 0.52f, MathF.Cos(angle) * distance);
            renderer.Scene.Camera.Target = Vector3.Zero;

            host.RunFrames(1);

            double elapsed = sw.Elapsed.TotalSeconds;
            if (elapsed - lastHudPrint >= 1.0)
            {
                lastHudPrint = elapsed;
                string modeName = vgPass.VisualizationMode switch
                {
                    1u => "Clusters",
                    2u => "HW(Orange)/SW(Green)",
                    _ => "PBR"
                };
                double gpuMs = rhi.LastGpuFrameTimeMs;
                double fps = gpuMs > 0.01 ? 1000.0 / gpuMs : 0.0;
                int resPages = vgPass.PagePool?.ResidentPageCount ?? 0;
                int maxPages = vgPass.PagePool?.MaxResidentPages ?? 0;
                Console.WriteLine($"  [VG] Mode={modeName,-20} | Dist={distance,4:F1}m | Pages={resPages,3}/{maxPages,-3} | GPU={gpuMs,5:F2}ms ({fps,5:F0} FPS)");
            }
        }

        rhi.WaitIdle();
    }
}
