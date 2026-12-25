using System.Numerics;
using System.Runtime.Versioning;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.VirtualGeometry;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Samples.VirtualGeometry;

[SupportedOSPlatform("windows10.0")]
internal static class Program
{
    private const uint Width = 1280;
    private const uint Height = 720;

    private static int Main(string[] args)
    {
        int frameCount = ParseFrames(args);
        using var host = AibouHostBuilder.Create()
            .UseD3D12Rhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.AdapterPreference = args.Contains("--software")
                    ? RhiAdapterPreference.Software
                    : RhiAdapterPreference.Default;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableSky = false;
                options.EnableTemporalJitter = false;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        renderer.Scene.Camera.Position = new Vector3(0f, 2.5f, 5f);
        renderer.Scene.Camera.Target = Vector3.Zero;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(-0.4f, -1f, -0.6f)),
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = true
        };

        VirtualGeometryMesh mesh = CreateCookedDag();
        VirtualGeometryPageTable pageTable = VirtualGeometryPageTable.Build(mesh);
        var pagePool = new VirtualGeometryPagePool(
            mesh, pageTable, Math.Min(pageTable.Pages.Length, pageTable.RootPageCount + 16));
        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VirtualGeometrySampleMaterial",
            Scalars = { [MaterialParameterNames.Roughness] = 0.72f },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.16f, 0.48f, 0.82f, 1f),
                [MaterialParameterNames.Emissive] = Vector4.Zero
            }
        });

        renderer.Scene.AddVirtualGeometryInstance(
            mesh, pagePool, material, Matrix4x4.CreateTranslation(-0.8f, 0f, 0f));
        renderer.Scene.AddVirtualGeometryInstance(
            mesh, pagePool, material,
            Matrix4x4.CreateScale(0.58f) * Matrix4x4.CreateTranslation(0.9f, 0f, 0.05f));

        for (int frame = 0; frame < frameCount; frame++)
        {
            float orbit = frame / 60f;
            renderer.Scene.Camera.Position = new Vector3(MathF.Sin(orbit * 0.15f) * 5f, 2.5f, MathF.Cos(orbit * 0.15f) * 5f);
            host.Tick(1.0 / 60.0);
        }

        device.WaitIdle();
        Console.WriteLine(
            $"Virtual geometry scene: backend={device.BackendName}, clusters={mesh.Clusters.Length}, " +
            $"residentPages={pagePool.ResidentPageCount}/{pagePool.MaxResidentPages}, " +
            $"loaded={pagePool.TotalPagesLoaded}, uploadedBytesLastFrame={renderer.VirtualGeometryUploadedBytesLastFrame}");
        return 0;
    }

    private static int ParseFrames(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--frames" && int.TryParse(args[i + 1], out int frames))
            {
                return Math.Clamp(frames, 1, 3600);
            }
        }
        return 180;
    }

    private static VirtualGeometryMesh CreateCookedDag()
    {
        const int subdivisions = 48;
        var vertices = new AibouVertex[(subdivisions + 1) * (subdivisions + 1)];
        var indices = new uint[subdivisions * subdivisions * 6];
        for (int y = 0; y <= subdivisions; y++)
        {
            for (int x = 0; x <= subdivisions; x++)
            {
                float u = (float)x / subdivisions;
                float v = (float)y / subdivisions;
                float px = (u - 0.5f) * 4f;
                float pz = (v - 0.5f) * 4f;
                float py = 0.18f * MathF.Sin(px * 2f) * MathF.Cos(pz * 1.5f);
                vertices[y * (subdivisions + 1) + x] = new AibouVertex
                {
                    Position = new Vector3(px, py, pz),
                    Normal = Vector3.Normalize(new Vector3(
                        -0.36f * MathF.Cos(px * 2f) * MathF.Cos(pz * 1.5f),
                        1f,
                        0.27f * MathF.Sin(px * 2f) * MathF.Sin(pz * 1.5f))),
                    TexCoord = new Vector2(u, v),
                    Color = Vector4.One
                };
            }
        }

        int nextIndex = 0;
        for (int y = 0; y < subdivisions; y++)
        {
            for (int x = 0; x < subdivisions; x++)
            {
                uint lowerLeft = (uint)(y * (subdivisions + 1) + x);
                uint lowerRight = lowerLeft + 1;
                uint upperLeft = lowerLeft + (uint)subdivisions + 1;
                uint upperRight = upperLeft + 1;
                indices[nextIndex++] = lowerLeft;
                indices[nextIndex++] = upperRight;
                indices[nextIndex++] = lowerRight;
                indices[nextIndex++] = lowerLeft;
                indices[nextIndex++] = upperLeft;
                indices[nextIndex++] = upperRight;
            }
        }

        var source = new AibouMesh
        {
            Name = "VirtualGeometrySampleTerrain",
            Vertices = vertices,
            Indices = indices,
            Bounds = new BoundingBox(new(-2f, -0.18f, -2f), new(2f, 0.18f, 2f))
        };
        return ClusterDagBuilder.Build(source);
    }
}
