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
using Aibou.Rendering.Shaders.Graph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Runtime;

namespace Aibou.Benchmarks;

/// <summary>
/// Interactive Direct3D 12 showcase window demonstrating Aibou's data-driven EvaluateSurface material system,
/// Preetham sky + octahedral IBL, 4-cascade CSM, GTAO, and DDGI probe GI via a raymarched volumetric nebula
/// and thin-film iridescent crystal orb.
/// </summary>
public static class ShaderShowcaseWindowRunner
{
    private const string NebulaOrbSurfaceHlsl = """
    // Procedural 3D value noise + FBM for volumetric raymarching inside the orb
    float hash31(float3 p)
    {
        p = frac(p * 0.1031);
        p += dot(p, p.yzx + 33.33);
        return frac((p.x + p.y) * p.z);
    }

    float noise3(float3 p)
    {
        float3 i = floor(p);
        float3 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);

        float n000 = hash31(i + float3(0, 0, 0));
        float n100 = hash31(i + float3(1, 0, 0));
        float n010 = hash31(i + float3(0, 1, 0));
        float n110 = hash31(i + float3(1, 1, 0));
        float n001 = hash31(i + float3(0, 0, 1));
        float n101 = hash31(i + float3(1, 0, 1));
        float n011 = hash31(i + float3(0, 1, 1));
        float n111 = hash31(i + float3(1, 1, 1));

        float nx00 = lerp(n000, n100, f.x);
        float nx10 = lerp(n010, n110, f.x);
        float nx01 = lerp(n001, n101, f.x);
        float nx11 = lerp(n011, n111, f.x);
        float nxy0 = lerp(nx00, nx10, f.y);
        float nxy1 = lerp(nx01, nx11, f.y);
        return lerp(nxy0, nxy1, f.z);
    }

    float fbm3(float3 p)
    {
        float v = 0.0;
        float a = 0.5;
        for (int k = 0; k < 4; k++)
        {
            v += a * noise3(p);
            p = p * 2.04 + float3(1.7, 9.2, 4.3);
            a *= 0.5;
        }
        return v;
    }

    float3 rotY(float3 p, float a)
    {
        float s = sin(a);
        float c = cos(a);
        return float3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
    }

    // Physically inspired spectral thin-film interference (Airy phase shift across RGB wavelengths)
    float3 thinFilmSpectral(float cosTheta, float thicknessNm)
    {
        float nFilm = 1.38;
        float sinT2 = max(0.0, 1.0 - cosTheta * cosTheta) / (nFilm * nFilm);
        float cosT = sqrt(max(0.0, 1.0 - sinT2));
        float opd = 2.0 * nFilm * thicknessNm * cosT;
        float3 wavelengths = float3(650.0, 532.0, 450.0);
        float3 phase = 6.2831853 * opd / wavelengths + float3(0.0, 0.5, 1.0);
        return 0.5 + 0.5 * cos(phase);
    }

    // Signed distance to a faceted octahedral crystal core
    float sdOctahedron(float3 p, float s)
    {
        p = abs(p);
        return (p.x + p.y + p.z - s) * 0.57735027;
    }

    SurfaceOutput EvaluateSurface(SurfaceInput i)
    {
        SurfaceOutput s = DefaultSurfaceOutput(i);

        float t = MaterialCustom[0].x;
        float preset = MaterialCustom[0].y;
        float orbRadius = max(0.1, MaterialCustom[0].z);
        float3 orbCenter = MaterialCustom[1].xyz;

        float3 N = normalize(i.WorldNormal);
        float3 V = normalize(i.ViewDir);
        float ndv = saturate(dot(N, V));
        float fresnel = pow(1.0 - ndv, 3.2);

        // Refract view ray into the orb's interior volume
        float ior = preset > 1.5 && preset < 2.5 ? 1.18 : 1.42;
        float3 rayDir = normalize(refract(-V, N, 1.0 / ior));
        float3 localEntry = (i.WorldPos - orbCenter) / orbRadius;

        // Raymarch 26 volumetric slices through the unit sphere interior
        float3 accum = float3(0.0, 0.0, 0.0);
        float transmittance = 1.0;
        const int STEPS = 26;
        float stepLen = 1.85 / (float)STEPS;

        for (int step = 0; step < STEPS; step++)
        {
            float dist = ((float)step + 0.5) * stepLen;
            float3 p = localEntry + rayDir * dist;
            float r2 = dot(p, p);
            if (r2 > 1.02) break;

            float r = sqrt(r2);
            // Swirl coordinates around Y-axis faster near the center
            float swirl = t * (preset > 1.5 && preset < 2.5 ? 0.9 : 0.65) + (1.0 - r) * 2.6;
            float3 q = rotY(p, swirl);

            if (preset < 0.5)
            {
                // Preset 0 (Key 1): Cosmic Volumetric Nebula + Glowing Crystal Core
                float n = fbm3(q * 2.6 + float3(0.0, -t * 0.28, t * 0.18));
                float filament = pow(saturate(1.0 - abs(n * 2.0 - 1.0)), 3.2);
                float shellFade = smoothstep(1.0, 0.25, r);
                float density = filament * shellFade * 0.42;

                float3 nebCol = lerp(float3(0.14, 0.05, 0.55), float3(0.05, 0.78, 1.05), saturate(n * 1.4));
                nebCol = lerp(nebCol, float3(1.15, 0.22, 0.78), smoothstep(0.55, 0.88, filament));

                // Central glowing faceted octahedron crystal
                float coreD = sdOctahedron(rotY(p, -t * 1.1), 0.36);
                float coreGlow = exp(-max(0.0, coreD) * 14.0) * 0.65;
                float3 coreCol = float3(1.8, 1.45, 2.4) * coreGlow;

                accum += transmittance * (nebCol * density + coreCol * 0.22);
                transmittance *= exp(-density * 1.6);
            }
            else if (preset < 1.5)
            {
                // Preset 1 (Key 2): Liquid Soap-Bubble Thin-Film Pearl
                float n = fbm3(q * 3.1 + float3(t * 0.2, -t * 0.15, 0.0));
                float swirlBands = 0.5 + 0.5 * sin((p.y * 5.0 + n * 4.5 - t * 1.3));
                float3 irid = thinFilmSpectral(saturate(ndv + 0.15 * n), 340.0 + 380.0 * swirlBands);
                float coreGlow = exp(-r * 3.6) * 0.28;
                accum += transmittance * (irid * (0.045 * smoothstep(1.0, 0.3, r)) + float3(0.95, 0.98, 1.05) * coreGlow * 0.2);
                transmittance *= 0.96;
            }
            else if (preset < 2.5)
            {
                // Preset 2 (Key 3): Dual-Tone Portal Event-Horizon Vortex
                float angle = atan2(q.z, q.x);
                float spiral = sin(angle * 3.0 + r * 10.0 - t * 3.4);
                float n = fbm3(q * 3.4 + float3(0.0, t * 0.4, 0.0));
                float ring = exp(-abs(r - 0.58) * 7.5) * (0.65 + 0.35 * spiral);
                float3 cyan = float3(0.05, 0.88, 1.65);
                float3 orange = float3(1.85, 0.52, 0.05);
                float blend = smoothstep(-0.35, 0.35, p.x + 0.35 * (n - 0.5));
                float3 plasma = lerp(cyan, orange, blend);
                float density = (ring * 0.55 + n * 0.18 * smoothstep(1.0, 0.1, r)) * 0.5;
                accum += transmittance * plasma * density * 1.4;
                transmittance *= exp(-density * 1.4);
            }
            else
            {
                // Preset 3 (Key 4): Molten Alien Geode (Obsidian Crust + Deep Magma Veins)
                float n = fbm3(q * 3.8 + float3(0.0, t * 0.12, 0.0));
                float crack = pow(saturate(1.0 - abs(n * 2.0 - 1.0)), 4.5);
                float core = exp(-r * 2.9);
                float3 magma = lerp(float3(1.4, 0.18, 0.02), float3(2.8, 1.35, 0.22), saturate(crack * 1.4 + core));
                float density = (crack * 0.55 + core * 0.35) * 0.55;
                accum += transmittance * magma * density;
                transmittance *= exp(-density * 1.8);
            }

            if (transmittance < 0.04) break;
        }

        // Animated outer thin-film iridescence on the glass shell
        float filmWave = fbm3(localEntry * 2.2 + float3(t * 0.18, -t * 0.14, t * 0.11));
        float thicknessNm = preset < 0.5 ? (360.0 + 320.0 * filmWave)
                          : preset < 1.5 ? (420.0 + 480.0 * filmWave)
                          : preset < 2.5 ? (300.0 + 260.0 * filmWave)
                          : (220.0 + 180.0 * filmWave);
        float3 iridSheen = thinFilmSpectral(ndv, thicknessNm);

        float iridStrength = preset < 1.5 && preset > 0.5 ? 1.35 : 0.68;
        float3 rimGlow = iridSheen * fresnel * iridStrength;

        // Combine glossy PBR shell (gets real Preetham Sky + Octahedral IBL reflections!) + volumetric emissive interior
        s.BaseColor = lerp(float3(0.03, 0.04, 0.07), iridSheen * 0.55, fresnel * 0.75 + (preset > 0.5 && preset < 1.5 ? 0.35 : 0.0));
        s.Metallic = preset > 0.5 && preset < 1.5 ? 0.92 : 0.78;
        s.Roughness = preset > 2.5 ? 0.16 : 0.06;
        s.Emissive = accum * 1.55 + rimGlow * 1.25;
        return s;
    }
    """;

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
            .UseD3D12Rhi(o => { o.InitialWidth = width; o.InitialHeight = height; })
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
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Register custom EvaluateSurface shaders via our new ShaderLibrary + MaterialRegistry
        renderer.ShaderLibrary!.InMemorySources.SetSource("Surfaces/NebulaOrb.surface.hlsl", NebulaOrbSurfaceHlsl);
        ShaderAsset orbShader = renderer.ShaderLibrary.RegisterSurfaceShader("Custom/NebulaOrb", "Surfaces/NebulaOrb.surface.hlsl", null, ShadingModelId.Pbr);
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
            if (input.IsKeyDown(KeyCode.D1)) preset = 0;
            if (input.IsKeyDown(KeyCode.D2)) preset = 1;
            if (input.IsKeyDown(KeyCode.D3)) preset = 2;
            if (input.IsKeyDown(KeyCode.D4)) preset = 3;

            bool spaceDown = input.IsKeyDown(KeyCode.Space);
            if (spaceDown && !spaceWasDown) paused = !paused;
            spaceWasDown = spaceDown;

            if (input.IsKeyDown(KeyCode.W) || input.IsKeyDown(KeyCode.Up))
                distance = MathF.Max(2.5f, distance - 3.5f * dt);
            if (input.IsKeyDown(KeyCode.S) || input.IsKeyDown(KeyCode.Down))
                distance = MathF.Min(12.0f, distance + 3.5f * dt);
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
                distance = System.Math.Clamp(distance - input.ScrollWheelDelta * 0.45f, 2.5f, 12.0f);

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
                simTime += dt;

            // Update custom shader uniforms (0 B steady-state!)
            orbInstance.CustomData[0] = new Vector4(simTime, preset, 1.45f, 0f);
            orbInstance.CustomData[1] = new Vector4(orbCenter, 1f);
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
