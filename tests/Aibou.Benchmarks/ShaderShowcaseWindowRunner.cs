using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.Runtime;

namespace Aibou.Benchmarks;

/// <summary>
/// Interactive Direct3D 12 showcase window demonstrating Aibou's C# shader graph material system,
/// Preetham sky + octahedral IBL, 4-cascade CSM, GTAO, and DDGI probe GI with a procedural emissive orb.
/// </summary>
public static class ShaderShowcaseWindowRunner
{
    private static ShaderGraph BuildOrbGraph()
    {
        var g = new ShaderGraphBuilder("Custom/NebulaOrb");
        Expr<float> time = g.Param("SimTime", 0f);
        Expr<float> preset = g.Param("Preset", 0f);
        Expr<Vector2> position = g.WorldPos().Xz;
        Expr<float> radius = g.Length(position);
        Expr<float> pulse = 0.5f + 0.5f * g.Sin(time * 1.7f + radius * 5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(radius - 1.1f) * -8f);
        Expr<Vector3> nebula = g.Lerp(g.Param("NebulaA", new Vector3(0.18f, 0.04f, 0.62f)), g.Param("NebulaB", new Vector3(0.02f, 0.72f, 1.1f)), pulse);
        Expr<Vector3> soap = g.Lerp(g.Param("SoapA", new Vector3(0.72f, 0.82f, 1.05f)), g.Param("SoapB", new Vector3(0.12f, 0.78f, 0.82f)), pulse);
        Expr<Vector3> portal = g.Lerp(g.Param("PortalA", new Vector3(0.04f, 0.72f, 1.25f)), g.Param("PortalB", new Vector3(1.3f, 0.3f, 0.04f)), pulse);
        Expr<Vector3> geode = g.Lerp(g.Param("GeodeA", new Vector3(0.18f, 0.025f, 0.01f)), g.Param("GeodeB", new Vector3(1.5f, 0.52f, 0.05f)), pulse);
        Expr<Vector3> color = g.Lerp(nebula, soap, g.Saturate(preset));
        color = g.Lerp(color, portal, g.Saturate(preset - 1f));
        color = g.Lerp(color, geode, g.Saturate(preset - 2f));
        Expr<Vector3> emissive = color * (0.25f + ring * 1.2f);
        g.Surface(albedo: color, metallic: 0.78f, roughness: 0.12f, emissive: emissive);
        return g.Build();
    }

    // Dark obsidian tiles with glowing concentric energy rings beneath the orb, authored as a C# shader graph and
    // compiled to both HLSL and WGSL by ShaderGraphCompiler.
    private static ShaderGraph BuildPedestalGraph()
    {
        var g = new ShaderGraphBuilder("Custom/Pedestal");
        Expr<float> t = g.Param("SimTime", 0f);
        Expr<Vector2> p = g.WorldPos().Xz;
        Expr<float> r = g.Length(p);

        Expr<Vector2> grid = g.Abs(g.Frac(p * 0.5f - 0.5f) - 0.5f) / g.Param("LineWidth", 0.04f);
        Expr<float> lineMask = 1f - g.Saturate(g.Min(grid.X, grid.Y));
        Expr<float> pulse = 0.75f + 0.25f * g.Sin(t * 2.5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(r - 2.15f) * -8f) * pulse;
        Expr<float> ring2 = g.Pow(2.7182817f, g.Abs(r - 3.6f) * -10f) * 0.35f;

        Expr<Vector3> albedo = g.Lerp(g.Param("TileColor", new Vector3(0.06f, 0.07f, 0.095f)), new Vector3(0.14f, 0.17f, 0.22f), lineMask * 0.35f);
        Expr<Vector3> emissive = g.Param("InnerRingColor", new Vector3(0.12f, 0.65f, 1.25f)) * ring
            + g.Param("OuterRingColor", new Vector3(0.75f, 0.22f, 0.95f)) * ring2;

        g.Surface(albedo: albedo, metallic: 0.65f, roughness: g.Lerp<float>(0.18f, 0.42f, lineMask), emissive: emissive);
        return g.Build();
    }

    public static void RunWindowed()
    {
        const uint width = 1280;
        const uint height = 720;

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = "Aibou Shader Showcase | [1] Nebula Orb  [2] Soap Bubble  [3] Portal Vortex  [4] Molten Geode | Drag/Orbit  W/S Zoom  SPACE Pause  ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            })
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableSky = true;
                o.EnableSsao = true;
                o.EnableProbeGi = true;
                o.EnableTemporalJitter = false;
            })
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Register custom EvaluateSurface shaders via our new ShaderLibrary + MaterialRegistry
        ShaderAsset orbShader = renderer.ShaderLibrary!.RegisterShaderGraph(BuildOrbGraph(), ShadingModelId.Pbr);
        var orbTemplate = new MaterialTemplate("Custom/NebulaOrb", orbShader, ShadingModelId.Pbr);
        renderer.Materials!.RegisterTemplate(orbTemplate);

        ShaderAsset pedShader = renderer.ShaderLibrary.RegisterShaderGraph(BuildPedestalGraph(), ShadingModelId.Pbr);
        var pedTemplate = new MaterialTemplate("Custom/Pedestal", pedShader, ShadingModelId.Pbr);
        renderer.Materials.RegisterTemplate(pedTemplate);

        // Build high-res UV sphere for the hero orb + smooth floor pedestal + 4 orbiting moons
        var sphereMesh = content.RegisterMesh(CreateUvSphere(radius: 1.45f, slices: 72, stacks: 48));
        var moonMesh = content.RegisterMesh(CreateUvSphere(radius: 0.24f, slices: 28, stacks: 20));
        var floorMesh = content.RegisterMesh(CreateFloorQuad(24f));

        var orbAibouMat = new AibouMaterial
        {
            Name = "NebulaOrbMat",
            ShaderTemplate = "Custom/NebulaOrb",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One, [MaterialParameterNames.Emissive] = new Vector4(Vector3.One, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.8f, [MaterialParameterNames.Roughness] = 0.06f }
        };
        var orbMat = content.RegisterMaterial(orbAibouMat);

        var pedAibouMat = new AibouMaterial
        {
            Name = "PedestalMat",
            ShaderTemplate = "Custom/Pedestal",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One, [MaterialParameterNames.Emissive] = new Vector4(Vector3.One, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.65f, [MaterialParameterNames.Roughness] = 0.2f }
        };
        var pedMat = content.RegisterMaterial(pedAibouMat);

        var moonMatA = content.RegisterMaterial(new AibouMaterial
        {
            Name = "GoldMoon",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.78f, 0.35f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.95f, [MaterialParameterNames.Roughness] = 0.14f }
        });
        var moonMatB = content.RegisterMaterial(new AibouMaterial
        {
            Name = "ChromeMoon",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.85f, 0.92f, 1.0f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.98f, [MaterialParameterNames.Roughness] = 0.08f }
        });

        Vector3 orbCenter = new(0f, 1.95f, 0f);
        renderer.Scene.AddInstance(floorMesh, pedMat, Matrix4x4.Identity);
        renderer.Scene.AddInstance(sphereMesh, orbMat, Matrix4x4.CreateTranslation(orbCenter));

        uint[] moonIds = new uint[4];
        for (int m = 0; m < 4; m++)
        {
            moonIds[m] = renderer.Scene.AddInstance(moonMesh, (m & 1) == 0 ? moonMatA : moonMatB, Matrix4x4.Identity);
        }

        // Dramatic golden-hour Preetham sky + warm/cool point lights
        renderer.Scene.Sky.Turbidity = 2.6f;
        renderer.Scene.Sky.IblIntensity = 1.35f;
        renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.6f, -0.35f, -0.7f));
        renderer.Scene.SunLight.Color = new Vector3(1.0f, 0.90f, 0.78f);
        renderer.Scene.SunLight.Intensity = 3.2f;
        renderer.Scene.SunLight.CastsShadows = true;

        renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(0f, 1.95f, 0f),
            Range = 10f,
            Color = new Vector3(0.45f, 0.75f, 1.0f),
            Intensity = 3.5f
        };
        renderer.Scene.PointLightCount = 1;

        var orbInstance = renderer.Materials.Resolve(orbMat, orbAibouMat);
        orbInstance.Template.TryGetParameterId("SimTime", out MaterialParamId orbTimeParam);
        orbInstance.Template.TryGetParameterId("Preset", out MaterialParamId orbPresetParam);
        var pedInstance = renderer.Materials.Resolve(pedMat, pedAibouMat);
        pedInstance.Template.TryGetParameterId("SimTime", out MaterialParamId pedTimeParam);

        var window = platform.Window;
        var input = platform.Input;

        float yaw = 0.45f;
        float pitch = 0.24f;
        float distance = 5.2f;
        int preset = 0;
        bool paused = false;
        bool spaceWasDown = false;
        float simTime = 0f;

        var sw = Stopwatch.StartNew();
        double lastHud = 0;

        Console.WriteLine("Aibou Shader Showcase Running!");
        Console.WriteLine("  [1] Cosmic Nebula Orb  |  [2] Soap-Bubble Iridescence  |  [3] Portal Event-Horizon  |  [4] Molten Geode");
        Console.WriteLine("  [W/S/Wheel] Zoom  |  [Left-Drag] Orbit  |  [SPACE] Pause  |  [ESC] Exit");

        host.RunWithWindow(dtSec =>
        {
            float dt = (float)System.Math.Clamp(dtSec, 0.0001, 0.05);

            if (input.WasKeyPressed(KeyCode.Escape))
            {
                window.Dispose();
                return;
            }
            if (input.IsKeyDown(KeyCode.D1))
            {
                preset = 0;
            }

            if (input.IsKeyDown(KeyCode.D2))
            {
                preset = 1;
            }

            if (input.IsKeyDown(KeyCode.D3))
            {
                preset = 2;
            }

            if (input.IsKeyDown(KeyCode.D4))
            {
                preset = 3;
            }

            bool spaceDown = input.IsKeyDown(KeyCode.Space);
            if (spaceDown && !spaceWasDown)
            {
                paused = !paused;
            }

            spaceWasDown = spaceDown;

            if (input.IsKeyDown(KeyCode.W) || input.IsKeyDown(KeyCode.Up))
            {
                distance = MathF.Max(2.5f, distance - 3.5f * dt);
            }

            if (input.IsKeyDown(KeyCode.S) || input.IsKeyDown(KeyCode.Down))
            {
                distance = MathF.Min(12.0f, distance + 3.5f * dt);
            }

            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                distance = System.Math.Clamp(distance - input.ScrollWheelDelta * 0.45f, 2.5f, 12.0f);
            }

            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                yaw -= input.MouseDelta.X * 0.006f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -0.15f, 1.15f);
            }
            else if (!paused)
            {
                yaw += 0.32f * dt;
            }

            if (!paused)
            {
                simTime += dt;
            }

            // Update custom shader uniforms (0 B steady-state!)
            orbInstance.SetScalar(orbTimeParam, simTime);
            orbInstance.SetScalar(orbPresetParam, preset);
            pedInstance.SetScalar(pedTimeParam, simTime);

            // Orbit 4 metallic moons around the orb to show off real CSM shadows + IBL + GI
            for (int m = 0; m < 4; m++)
            {
                float a = simTime * (0.7f + m * 0.18f) + m * (MathF.PI * 0.5f);
                float r = 2.35f + (m & 1) * 0.55f;
                float y = 1.65f + MathF.Sin(simTime * 1.4f + m * 1.7f) * 0.65f;
                var pos = new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
                renderer.Scene.UpdateTransform(moonIds[m], Matrix4x4.CreateTranslation(pos));
            }

            // Tint center point light to match active preset
            renderer.Scene.PointLights[0].Color = preset switch
            {
                1 => new Vector3(0.85f, 0.92f, 1.0f),
                2 => new Vector3(0.95f, 0.55f, 0.25f),
                3 => new Vector3(1.0f, 0.35f, 0.08f),
                _ => new Vector3(0.45f, 0.72f, 1.0f)
            };

            float cp = MathF.Cos(pitch);
            renderer.Scene.Camera.Position = orbCenter + new Vector3(
                MathF.Sin(yaw) * cp * distance,
                MathF.Sin(pitch) * distance,
                MathF.Cos(yaw) * cp * distance);
            renderer.Scene.Camera.Target = orbCenter;

            double now = sw.Elapsed.TotalSeconds;
            if (now - lastHud >= 1.0)
            {
                lastHud = now;
                string name = preset switch
                {
                    1 => "Soap-Bubble Iridescence",
                    2 => "Portal Event-Horizon",
                    3 => "Molten Alien Geode",
                    _ => "Cosmic Nebula Orb"
                };
                double gpuMs = rhi.LastGpuFrameTimeMs;
                double fps = gpuMs > 0.01 ? 1000.0 / gpuMs : 0.0;
                Console.WriteLine($"  [Shader] Preset={name,-24} | GPU={gpuMs,5:F2}ms ({fps,4:F0} FPS)");
            }
        });

        rhi.WaitIdle();
    }

    private static AibouMesh CreateUvSphere(float radius, int slices, int stacks)
    {
        int vertCount = (stacks + 1) * (slices + 1);
        var verts = new AibouVertex[vertCount];
        var bounds = BoundingBox.Empty;

        int v = 0;
        for (int j = 0; j <= stacks; j++)
        {
            float tv = (float)j / stacks;
            float phi = tv * MathF.PI;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            for (int i = 0; i <= slices; i++)
            {
                float tu = (float)i / slices;
                float theta = tu * MathF.PI * 2f;
                var n = new Vector3(sinPhi * MathF.Cos(theta), cosPhi, sinPhi * MathF.Sin(theta));
                var pos = n * radius;
                var tan = new Vector3(-MathF.Sin(theta), 0f, MathF.Cos(theta));
                bounds.Encapsulate(pos);

                verts[v++] = new AibouVertex
                {
                    Position = pos,
                    Normal = n,
                    TexCoord = new Vector2(tu, tv),
                    Tangent = new Vector4(tan, 1f)
                };
            }
        }

        var indices = new uint[stacks * slices * 6];
        int idx = 0;
        for (int j = 0; j < stacks; j++)
        {
            for (int i = 0; i < slices; i++)
            {
                uint a = (uint)(j * (slices + 1) + i);
                uint b = a + (uint)(slices + 1);
                indices[idx++] = a;
                indices[idx++] = a + 1;
                indices[idx++] = b;
                indices[idx++] = b;
                indices[idx++] = a + 1;
                indices[idx++] = b + 1;
            }
        }

        return new AibouMesh { Name = "UvSphere", Vertices = verts, Indices = indices, Bounds = bounds };
    }

    private static AibouMesh CreateFloorQuad(float size)
    {
        float h = size * 0.5f;
        var verts = new AibouVertex[]
        {
            new() { Position = new Vector3(-h, 0f, -h), Normal = Vector3.UnitY, TexCoord = new Vector2(0, 0), Tangent = new Vector4(1, 0, 0, 1) },
            new() { Position = new Vector3( h, 0f, -h), Normal = Vector3.UnitY, TexCoord = new Vector2(1, 0), Tangent = new Vector4(1, 0, 0, 1) },
            new() { Position = new Vector3( h, 0f,  h), Normal = Vector3.UnitY, TexCoord = new Vector2(1, 1), Tangent = new Vector4(1, 0, 0, 1) },
            new() { Position = new Vector3(-h, 0f,  h), Normal = Vector3.UnitY, TexCoord = new Vector2(0, 1), Tangent = new Vector4(1, 0, 0, 1) }
        };
        uint[] indices = [0, 2, 1, 0, 3, 2];
        var bounds = new BoundingBox(new Vector3(-h, -0.05f, -h), new Vector3(h, 0.05f, h));
        return new AibouMesh { Name = "PedestalFloor", Vertices = verts, Indices = indices, Bounds = bounds };
    }
}
