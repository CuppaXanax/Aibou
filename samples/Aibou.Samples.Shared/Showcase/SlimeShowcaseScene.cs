using System.Numerics;
using Aibou.Animation.Procedural;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Teachable Jelly/Slime Rendering Showcase demonstrating:
/// <list type="bullet">
///   <item>A 15-line pure-C# translucent jelly shader (<see cref="ShaderGraphBuilder"/>) with thick-rim Fresnel, backlit subsurface glow, and glossy wet highlights (compiled to both HLSL and WGSL).</item>
///   <item>Volume-preserving squash-and-stretch (<c>scaleXZ = 1 / sqrt(scaleY)</c>) driven by <see cref="ProceduralSpringDamper"/> on every hop and landing.</item>
///   <item>Secondary spring-lagged floating inner cores and glossy eyes visible inside the translucent jelly body.</item>
/// </list>
/// Press <c>SPACE</c> to make all slimes hop and squish!
/// </summary>
public sealed class SlimeShowcaseScene : IShowcaseScene
{
    private const string SlimeTemplateName = "Custom/JellySlime";

    private sealed class SlimeActor
    {
        public Vector3 HomePosition;
        public float Radius;
        public float PhaseOffset;
        public float Height;
        public float VerticalVelocity;
        public float NextAutoHopTime;

        // Primary spring drives body squash-and-stretch (rest = 1.0).
        public float SquashValue;
        public float SquashVelocity;

        // Secondary softer spring gives the floating inner core a playful lag.
        public float CoreLagValue;
        public float CoreLagVelocity;

        public uint BodyInstanceId;
        public uint CoreInstanceId;
        public uint LeftEyeInstanceId;
        public uint RightEyeInstanceId;
        public uint LeftSparkleInstanceId;
        public uint RightSparkleInstanceId;

        public AssetHandle<AibouMaterial> JellyMatHandle;
        public AibouMaterial? JellyMat;
        public MaterialInstance? JellyMatInstance;
        public MaterialParamId TimeParam;
        public MaterialParamId JellyColorParam;
        public MaterialParamId RimTintParam;
        public MaterialParamId BaseAlphaParam;
        public Vector3 JellyColor;
        public Vector3 RimTint;
    }

    private readonly List<uint> _staticInstances = [];
    private readonly SlimeActor[] _slimes = new SlimeActor[5];
    private bool _assetsInitialized;
    private PostProcessCameraOverride? _lookOverride;
    private PostProcessCameraOverride? _previousLookOverride;

    private AssetHandle<AibouMesh> _slimeDomeMesh;
    private AssetHandle<AibouMesh> _sphereMesh;
    private AssetHandle<AibouMesh> _floorMesh;
    private AssetHandle<AibouMaterial> _floorMat;
    private AssetHandle<AibouMaterial> _eyeBlackMat;
    private AssetHandle<AibouMaterial> _eyeSparkleMat;
    private readonly AssetHandle<AibouMaterial>[] _coreMats = new AssetHandle<AibouMaterial>[5];

    private float _simTime;

    /// <inheritdoc />
    public string Id => "jelly-slimes";

    /// <inheritdoc />
    public string DisplayName => "Jelly Slimes (ShaderGraph + Springs)";

    /// <inheritdoc />
    public int ActiveEntityCount => _staticInstances.Count + _slimes.Length * 6;

    /// <inheritdoc />
    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx);
        _simTime = 0f;

        var scene = ctx.Renderer.Scene;
        PostProcessProfile candyProfile = PostProcessProfile.CreateNintendo();
        candyProfile.Exposure = 0.95f;
        candyProfile.BloomIntensity = 0.08f;
        candyProfile.BloomThreshold = 1.6f;
        candyProfile.TonemapSettings = new TonemapSettings { Saturation = 1.18f, Contrast = 1.06f };
        scene.ApplyPostProcessProfile(candyProfile);
        PostProcessProfile cinematicProfile = PostProcessProfile.CreateCinematic();
        cinematicProfile.FilmGrainIntensity = 0.035f;
        cinematicProfile.ChromaticAberration = 0.45f;
        cinematicProfile.LensFlareIntensity = 0.18f;
        _lookOverride = new PostProcessCameraOverride { Profile = cinematicProfile, Weight = 0f };
        _previousLookOverride = scene.PostProcessCameraOverrides[0];
        scene.PostProcessCameraOverrides[0] = _lookOverride;

        // Rich studio lighting with crisp rim contrast so translucent jelly slimes pop
        scene.Sky.Turbidity = 3.2f;
        scene.Sky.IblIntensity = 0.35f;
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.55f, -0.62f, -0.56f));
        scene.SunLight.Color = new Vector3(1.0f, 0.95f, 0.88f);
        scene.SunLight.Intensity = 1.45f;
        scene.SunLight.CastsShadows = true;

        scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(0f, 2.8f, 2.6f),
            Range = 12f,
            Color = new Vector3(0.75f, 0.88f, 1.0f),
            Intensity = 0.55f
        };
        scene.PointLightCount = 1;
        scene.SpotLightCount = 0;

        Matrix4x4 floorWorld = Matrix4x4.Identity;
        _staticInstances.Add(scene.AddInstance(_floorMesh, _floorMat, in floorWorld));

        for (int i = 0; i < _slimes.Length; i++)
        {
            SlimeActor s = _slimes[i];
            s.Height = 0f;
            s.VerticalVelocity = 0f;
            s.NextAutoHopTime = 0.8f + i * 0.55f;
            s.SquashValue = 1f;
            s.SquashVelocity = 0f;
            s.CoreLagValue = 0f;
            s.CoreLagVelocity = 0f;

            Matrix4x4 ident = Matrix4x4.Identity;
            s.CoreInstanceId = scene.AddInstance(_sphereMesh, _coreMats[i], in ident);
            s.LeftEyeInstanceId = scene.AddInstance(_sphereMesh, _eyeBlackMat, in ident);
            s.RightEyeInstanceId = scene.AddInstance(_sphereMesh, _eyeBlackMat, in ident);
            s.LeftSparkleInstanceId = scene.AddInstance(_sphereMesh, _eyeSparkleMat, in ident);
            s.RightSparkleInstanceId = scene.AddInstance(_sphereMesh, _eyeSparkleMat, in ident);
            s.BodyInstanceId = scene.AddInstance(_slimeDomeMesh, s.JellyMatHandle, in ident);
        }

        ctx.SetCameraPreset(new Vector3(0f, 0.85f, 0f), yaw: 0.18f, pitch: 0.24f, distance: 6.4f);
        UpdateSlimeTransforms(ctx, 0.016f);
    }

    /// <inheritdoc />
    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
        {
            _simTime += dt;
            UpdateSlimePhysics(dt);
            if (_lookOverride is not null)
            {
                _lookOverride.Weight = 0.5f - 0.5f * MathF.Cos(_simTime * 0.4f);
            }
        }

        UpdateSlimeTransforms(ctx, dt);
    }

    /// <inheritdoc />
    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        // SPACE launches every slime into a playful staggered hop with instant launch stretch!
        for (int i = 0; i < _slimes.Length; i++)
        {
            LaunchHop(_slimes[i], strength: 5.4f + (i == 0 ? 1.1f : (i % 3) * 0.45f));
        }
    }

    /// <inheritdoc />
    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        if (ReferenceEquals(scene.PostProcessCameraOverrides[0], _lookOverride))
        {
            scene.PostProcessCameraOverrides[0] = _previousLookOverride;
        }
        _lookOverride = null;
        _previousLookOverride = null;
        for (int i = 0; i < _staticInstances.Count; i++)
        {
            scene.RemoveInstance(_staticInstances[i]);
        }

        _staticInstances.Clear();

        for (int i = 0; i < _slimes.Length; i++)
        {
            SlimeActor s = _slimes[i];
            scene.RemoveInstance(s.BodyInstanceId);
            scene.RemoveInstance(s.CoreInstanceId);
            scene.RemoveInstance(s.LeftEyeInstanceId);
            scene.RemoveInstance(s.RightEyeInstanceId);
            scene.RemoveInstance(s.LeftSparkleInstanceId);
            scene.RemoveInstance(s.RightSparkleInstanceId);
        }

        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;
    }

    private static void LaunchHop(SlimeActor s, float strength)
    {
        s.VerticalVelocity = strength;
        s.SquashVelocity += 5.5f;   // Stretch vertically on takeoff!
        s.CoreLagVelocity -= 1.8f;  // Inner core lags behind briefly
    }

    private void UpdateSlimePhysics(float dt)
    {
        const float gravity = -15.5f;
        for (int i = 0; i < _slimes.Length; i++)
        {
            SlimeActor s = _slimes[i];

            if (_simTime >= s.NextAutoHopTime && s.Height <= 0.001f && s.VerticalVelocity <= 0f)
            {
                LaunchHop(s, strength: 4.3f + (i % 3) * 0.65f);
                s.NextAutoHopTime = _simTime + 2.4f + (i * 0.43f % 1.4f);
            }

            // Integrate simple parabolic hop
            if (s.Height > 0f || s.VerticalVelocity > 0f)
            {
                s.VerticalVelocity += gravity * dt;
                s.Height += s.VerticalVelocity * dt;
                if (s.Height <= 0f)
                {
                    float impactSpeed = MathF.Abs(s.VerticalVelocity);
                    s.Height = 0f;
                    s.VerticalVelocity = 0f;
                    // Juicy landing squish proportional to impact speed!
                    s.SquashVelocity -= MathF.Min(impactSpeed * 1.65f, 9.5f);
                    s.CoreLagVelocity -= MathF.Min(impactSpeed * 0.45f, 2.5f);
                }
            }

            // Idle breathing + analytic underdamped spring-damper jelly jiggle (zeta = 0.28 -> bouncy!)
            float breathTarget = 1.0f + MathF.Sin(_simTime * 2.8f + s.PhaseOffset) * 0.055f;
            ProceduralSpringDamper.Step(ref s.SquashValue, ref s.SquashVelocity, breathTarget, angularFrequency: 15.5f, dampingRatio: 0.28f, dt);
            ProceduralSpringDamper.Step(ref s.CoreLagValue, ref s.CoreLagVelocity, 0f, angularFrequency: 9.0f, dampingRatio: 0.34f, dt);
        }
    }

    private void UpdateSlimeTransforms(ShowcaseContext ctx, float dt)
    {
        _ = dt;
        var scene = ctx.Renderer.Scene;

        for (int i = 0; i < _slimes.Length; i++)
        {
            SlimeActor s = _slimes[i];
            if (s.JellyMatInstance is not null)
            {
                s.JellyMatInstance.SetScalar(s.TimeParam, _simTime + s.PhaseOffset);
                s.JellyMatInstance.SetColor(s.JellyColorParam, new Vector4(s.JellyColor, 1f));
                s.JellyMatInstance.SetColor(s.RimTintParam, new Vector4(s.RimTint, 1f));
                s.JellyMatInstance.SetScalar(s.BaseAlphaParam, 0.46f);
            }

            // Volume-preserving squash & stretch: scaleX * scaleY * scaleZ == 1
            float scaleY = Math.Clamp(s.SquashValue, 0.58f, 1.48f);
            float scaleXZ = 1.0f / MathF.Sqrt(scaleY);

            // Subtle playful wobble tilt while hopping
            float sway = MathF.Sin(_simTime * 3.1f + s.PhaseOffset) * 0.05f;
            float r = s.Radius;

            Vector3 basePos = new(s.HomePosition.X, s.Height, s.HomePosition.Z);
            Matrix4x4 bodyWorld =
                Matrix4x4.CreateScale(r * scaleXZ, r * scaleY, r * scaleXZ) *
                Matrix4x4.CreateRotationZ(sway) *
                Matrix4x4.CreateTranslation(basePos);
            scene.UpdateTransform(s.BodyInstanceId, in bodyWorld);

            // Floating inner core bobs softly inside the translucent dome
            float coreY = s.Height + (r * 0.56f * scaleY) + Math.Clamp(s.CoreLagValue, -0.18f, 0.18f) * r;
            float coreScale = r * 0.34f;
            Matrix4x4 coreWorld =
                Matrix4x4.CreateScale(coreScale * (0.95f + 0.08f * scaleXZ), coreScale * (0.95f + 0.08f * scaleY), coreScale) *
                Matrix4x4.CreateTranslation(s.HomePosition.X, coreY, s.HomePosition.Z);
            scene.UpdateTransform(s.CoreInstanceId, in coreWorld);

            // Cute glossy eyes riding on the front (+Z) face of the jelly dome
            float eyeY = s.Height + r * 0.58f * scaleY;
            float eyeZ = s.HomePosition.Z + r * 0.84f * scaleXZ;
            float eyeSep = r * 0.28f * scaleXZ;
            float eyeRadius = r * 0.11f;
            float sparkleRadius = eyeRadius * 0.38f;

            Matrix4x4 leftEye = Matrix4x4.CreateScale(eyeRadius) *
                Matrix4x4.CreateTranslation(s.HomePosition.X - eyeSep, eyeY, eyeZ);
            Matrix4x4 rightEye = Matrix4x4.CreateScale(eyeRadius) *
                Matrix4x4.CreateTranslation(s.HomePosition.X + eyeSep, eyeY, eyeZ);
            scene.UpdateTransform(s.LeftEyeInstanceId, in leftEye);
            scene.UpdateTransform(s.RightEyeInstanceId, in rightEye);

            Matrix4x4 leftSparkle = Matrix4x4.CreateScale(sparkleRadius) *
                Matrix4x4.CreateTranslation(s.HomePosition.X - eyeSep + eyeRadius * 0.35f, eyeY + eyeRadius * 0.35f, eyeZ + eyeRadius * 0.82f);
            Matrix4x4 rightSparkle = Matrix4x4.CreateScale(sparkleRadius) *
                Matrix4x4.CreateTranslation(s.HomePosition.X + eyeSep + eyeRadius * 0.35f, eyeY + eyeRadius * 0.35f, eyeZ + eyeRadius * 0.82f);
            scene.UpdateTransform(s.LeftSparkleInstanceId, in leftSparkle);
            scene.UpdateTransform(s.RightSparkleInstanceId, in rightSparkle);
        }
    }

    private void EnsureAssets(ShowcaseContext ctx)
    {
        if (_assetsInitialized)
        {
            return;
        }

        var renderer = ctx.Renderer;
        var content = ctx.Content;

        if (renderer.ShaderLibrary is not null && renderer.Materials is not null)
        {
            ShaderAsset slimeShader = renderer.ShaderLibrary.RegisterShaderGraph(BuildSlimeJellyGraph(), ShadingModelId.Pbr);
            renderer.Materials.RegisterTemplate(new MaterialTemplate(SlimeTemplateName, slimeShader, ShadingModelId.Pbr));
        }

        _slimeDomeMesh = content.RegisterMesh(CreateSlimeDomeMesh("Showcase_SlimeDome", rings: 32, slices: 48));
        _sphereMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_SlimePartSphere", 1.0f, rings: 18, slices: 24));
        _floorMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateFloorQuad("Showcase_SlimeFloor", 22f));

        _floorMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Showcase_SlimeFloorMat",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.07f, 0.085f, 0.115f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.18f, [MaterialParameterNames.Roughness] = 0.34f }
        });

        _eyeBlackMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Showcase_SlimeEyeBlack",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.03f, 0.03f, 0.05f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.1f, [MaterialParameterNames.Roughness] = 0.08f }
        });

        _eyeSparkleMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Showcase_SlimeEyeSparkle",
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = Vector4.One,
                [MaterialParameterNames.Emissive] = new Vector4(1.4f, 1.4f, 1.4f, 1f)
            },
            Scalars = { [MaterialParameterNames.Metallic] = 0f, [MaterialParameterNames.Roughness] = 0.05f }
        });

        // Five jewel-toned slimes arranged in a cheerful studio semicircle
        (Vector3 Pos, float Radius, Vector3 Jelly, Vector3 Rim, Vector3 Core)[] specs =
        [
            (new Vector3(0.0f, 0f, 0.35f),   1.05f, new Vector3(0.04f, 0.95f, 0.28f), new Vector3(0.42f, 1.00f, 0.58f), new Vector3(0.02f, 0.38f, 0.12f)), // Emerald Hero
            (new Vector3(-2.15f, 0f, -0.35f), 0.78f, new Vector3(0.98f, 0.12f, 0.38f), new Vector3(1.00f, 0.54f, 0.70f), new Vector3(0.48f, 0.04f, 0.15f)), // Sakura Berry
            (new Vector3(2.15f, 0f, -0.35f),  0.80f, new Vector3(0.02f, 0.46f, 0.98f), new Vector3(0.38f, 0.78f, 1.00f), new Vector3(0.02f, 0.15f, 0.52f)), // Sky Mint
            (new Vector3(-1.25f, 0f, -1.65f), 0.68f, new Vector3(1.00f, 0.48f, 0.02f), new Vector3(1.00f, 0.78f, 0.30f), new Vector3(0.52f, 0.20f, 0.01f)), // Yuzu Citrus
            (new Vector3(1.25f, 0f, -1.65f),  0.72f, new Vector3(0.52f, 0.12f, 0.98f), new Vector3(0.74f, 0.48f, 1.00f), new Vector3(0.22f, 0.04f, 0.46f)), // Cosmic Grape
        ];

        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            _coreMats[i] = content.RegisterMaterial(new AibouMaterial
            {
                Name = $"Showcase_SlimeCore_{i}",
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = new Vector4(spec.Core, 1f),
                    [MaterialParameterNames.Emissive] = new Vector4(spec.Jelly * 0.45f, 1f)
                },
                Scalars = { [MaterialParameterNames.Metallic] = 0.25f, [MaterialParameterNames.Roughness] = 0.18f }
            });

            var jellyMat = new AibouMaterial
            {
                Name = $"Showcase_SlimeJelly_{i}",
                ShaderTemplate = renderer.ShaderLibrary is not null ? SlimeTemplateName : null,
                ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                BlendMode = MaterialBlendMode.AlphaBlend,
                CullMode = MaterialCullMode.Back,
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = new Vector4(spec.Jelly, 0.62f),
                    [MaterialParameterNames.Emissive] = new Vector4(spec.Rim * 0.25f, 1f)
                },
                Scalars = { [MaterialParameterNames.Metallic] = 0.05f, [MaterialParameterNames.Roughness] = 0.06f }
            };
            var jellyHandle = content.RegisterMaterial(jellyMat);

            var actor = new SlimeActor
            {
                HomePosition = spec.Pos,
                Radius = spec.Radius,
                PhaseOffset = i * 1.25f,
                JellyMatHandle = jellyHandle,
                JellyMat = jellyMat,
                JellyColor = spec.Jelly,
                RimTint = spec.Rim,
            };

            if (renderer.Materials is not null)
            {
                actor.JellyMatInstance = renderer.Materials.Resolve(jellyHandle, jellyMat);
                actor.JellyMatInstance.Template.TryGetParameterId("SimTime", out actor.TimeParam);
                actor.JellyMatInstance.Template.TryGetParameterId("JellyColor", out actor.JellyColorParam);
                actor.JellyMatInstance.Template.TryGetParameterId("RimTint", out actor.RimTintParam);
                actor.JellyMatInstance.Template.TryGetParameterId("BaseAlpha", out actor.BaseAlphaParam);
            }

            _slimes[i] = actor;
        }

        _assetsInitialized = true;
    }

    /// <summary>
    /// Builds the pure-C# translucent jelly shader compiled to both HLSL (D3D12) and WGSL (WebGPU).
    /// </summary>
    public static ShaderGraph BuildSlimeJellyGraph()
    {
        var g = new ShaderGraphBuilder(SlimeTemplateName);
        Expr<float> time = g.Param("SimTime", 0f);
        Expr<Vector3> jellyColor = g.Param("JellyColor", new Vector3(0.12f, 0.86f, 0.46f));
        Expr<Vector3> rimTint = g.Param("RimTint", new Vector3(0.68f, 1.0f, 0.82f));
        Expr<float> baseAlpha = g.Param("BaseAlpha", 0.46f);

        // 1. Thick-rim Fresnel: clear center reveals the floating core; grazing edges look dense & glossy.
        Expr<float> fresnel = g.Fresnel(2.5f);

        // 2. Subtle jelly surface shimmer traveling upward across the skin.
        Expr<float> ripple = 0.5f + 0.5f * g.Sin(g.WorldPos().Y * 9.0f - time * 3.4f);

        // 3. Rich translucent jelly body + subtle subsurface glow + crisp glossy rim.
        Expr<Vector3> albedo = g.Lerp(jellyColor * 0.65f, rimTint * 0.90f, fresnel * 0.55f);
        Expr<Vector3> emissive = jellyColor * (0.10f + ripple * 0.05f) + rimTint * (fresnel * 0.38f);

        // 4. Clear jelly center -> dense glossy rim alpha.
        Expr<float> alpha = g.Saturate(g.Lerp(baseAlpha, 0.95f, fresnel));

        g.Surface(albedo: albedo, metallic: 0.05f, roughness: 0.06f, emissive: emissive, alpha: alpha);
        return g.Build();
    }

    /// <summary>
    /// Generates a squishy unit-radius droplet/slime dome mesh resting cleanly on <c>Y = 0</c>.
    /// </summary>
    private static AibouMesh CreateSlimeDomeMesh(string name, int rings, int slices)
    {
        var verts = new List<AibouVertex>((rings + 1) * (slices + 1));
        var indices = new List<uint>(rings * slices * 6);

        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;          // 0 = top pole, 1 = bottom center
            float phi = v * MathF.PI;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            // Smooth, C1-continuous plump gumdrop profile resting flat on Y = 0 (exponent > 1 flattens the base!)
            float h = 0.5f * (1.0f + cosPhi); // 1 at top pole -> 0 at bottom pole
            float y = MathF.Pow(h, 1.45f) * 1.48f;
            float belly = 1.0f + 0.14f * MathF.Exp(-MathF.Pow((v - 0.62f) * 3.8f, 2f));
            float rad = sinPhi * belly;

            // Analytic tangent along phi for exact outward surface normal (zero normal mismatch!)
            float eps = 1e-3f;
            float vNext = MathF.Min(1f, v + eps);
            float vPrev = MathF.Max(0f, v - eps);
            float phiNext = vNext * MathF.PI;
            float phiPrev = vPrev * MathF.PI;
            float yNext = MathF.Pow(0.5f * (1f + MathF.Cos(phiNext)), 1.45f) * 1.48f;
            float yPrev = MathF.Pow(0.5f * (1f + MathF.Cos(phiPrev)), 1.45f) * 1.48f;
            float rNext = MathF.Sin(phiNext) * (1f + 0.14f * MathF.Exp(-MathF.Pow((vNext - 0.62f) * 3.8f, 2f)));
            float rPrev = MathF.Sin(phiPrev) * (1f + 0.14f * MathF.Exp(-MathF.Pow((vPrev - 0.62f) * 3.8f, 2f)));
            float dy = yNext - yPrev;
            float dr = rNext - rPrev;
            // As phi increases (top -> bottom), dy < 0; outward normal = (-dy * radial + dr * up)
            float nRad = -dy;
            float nUp = dr;

            for (int s = 0; s <= slices; s++)
            {
                float u = (float)s / slices;
                float theta = u * MathF.PI * 2f;
                float cosT = MathF.Cos(theta);
                float sinT = MathF.Sin(theta);
                float x = rad * cosT;
                float z = rad * sinT;
                Vector3 pos = new(x, y, z);
                Vector3 nrm = Vector3.Normalize(new Vector3(nRad * cosT, nUp, nRad * sinT));

                verts.Add(new AibouVertex
                {
                    Position = pos,
                    Normal = nrm,
                    TexCoord = new Vector2(u, v),
                    Tangent = new Vector4(-sinT, 0f, cosT, 1f),
                    Color = Vector4.One
                });
            }
        }

        int stride = slices + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < slices; s++)
            {
                uint a = (uint)(r * stride + s);
                uint b = (uint)((r + 1) * stride + s);
                uint c = (uint)((r + 1) * stride + s + 1);
                uint d = (uint)(r * stride + s + 1);
                // Outward-facing CCW winding (FrontCounterClockwise = TRUE on D3D12 & WebGPU)
                indices.Add(a);
                indices.Add(c);
                indices.Add(b);
                indices.Add(a);
                indices.Add(d);
                indices.Add(c);
            }
        }

        return new AibouMesh
        {
            Name = name,
            Vertices = verts.ToArray(),
            Indices = indices.ToArray(),
            Bounds = new Aibou.Core.Math.BoundingBox(new Vector3(0f, 0.72f, 0f), new Vector3(1.15f, 0.78f, 1.15f)),
            Lods = [new MeshLod { IndexOffset = 0, IndexCount = (uint)indices.Count }]
        };
    }
}
