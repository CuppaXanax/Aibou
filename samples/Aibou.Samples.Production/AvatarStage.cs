using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Animation.Avatars;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Samples.Production;

internal sealed class AvatarStage : IDisposable
{
    private readonly IAibouHost _host;
    private AnimationSubsystem Animation { get; }
    private IRhiDevice Device { get; }
    private readonly AvatarRuntime _avatar;
    private readonly SkeletonPose _pose;
    private readonly int _head;
    private readonly Transform _rest;
    private readonly AibouSkeleton _skeleton;
    private MotionCaptureReplay? _replay;
    private SkeletonPose? _performancePose;
    private CaptureScalarChannel[] _expressions = [];
    private FrameRate _takeRate;
    private readonly bool _independentBlinks;
    private readonly uint _width;
    private readonly uint _height;
    private readonly uint? _thread;
    private readonly bool _hasBlink;
    private readonly MaterialProfileOverrides _overrides;
    private readonly MaterialSlot[] _slots;
    private readonly BoundingBox _bounds;
    private readonly BoundingBox _posedBounds;
    private readonly Vector3? _headWorld;
    private readonly IContentManager _content;
    private readonly MaterialRegistry _registry;
    private readonly AssetHandle<AibouMaterial>[] _sourceMaterials;
    private readonly bool _production;

    public RenderScene Scene { get; }
    public Vector3 Background { get; }

    /// <param name="production">
    /// Uses the <see cref="LookdevLook.Production"/> presentation: a 2048 shadow map fitted to the avatar, a neutral display
    /// transform and a 30° lens. Materials are art-directed separately by <see cref="ApplyArtDirection"/>.
    /// </param>
    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
    public AvatarStage(string path, uint width, uint height, bool cinematic = false, bool requireExpressions = true,
        bool production = false)
    {
        _production = production;
        _width = width;
        _height = height;
        _host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
                o.AdapterPreference = RhiAdapterPreference.Software;
            })
            .AddContentSystem(o => o.ContentRoot = Path.GetDirectoryName(Path.GetFullPath(path))!)
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.ShadowMapSize = production ? 2048u : 256u;
                if (production)
                {
                    // Fit the cascade to a person rather than a level so self-shadow edges stay sharp.
                    o.ShadowDistance = 6f;
                }

                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
                o.EnableBloom = false;
                o.EnableFxaa = false;
                o.EnableTemporalJitter = false;
                o.EnableTaa = false;
                o.EnableMotionBlur = false;
            })
            .Build();
        try
        {
            _host.Start();
            Device = _host.Services.GetRequiredService<IRhiDevice>();
            Animation = _host.Services.GetRequiredService<AnimationSubsystem>();
            Scene = _host.Services.GetRequiredService<RendererSubsystem>().Scene;
            if (cinematic)
            {
                // Key the actual post-tonemap clear, not the HDR geometry-pass color.
                Scene.VignetteStrength = 0;
                _host.RunFrames(6);
                byte[] blank = new byte[checked(width * height * 4)];
                Readback(blank);
                Background = new Vector3(blank[0], blank[1], blank[2]) / 255;
            }

            var content = _host.Services.GetRequiredService<IContentManager>();
            var handle = content.LoadModelAsync(Path.GetFileName(path)).GetAwaiter().GetResult();
            if (!content.TryGetModel(handle, out var model) || model is null ||
                !content.TryGetSkeleton(model.Skeleton, out var skeleton) || skeleton is null ||
                model.Primitives.Length == 0)
            {
                throw new InvalidDataException("Expected a skinned avatar with drawable primitives.");
            }

            _skeleton = skeleton;
            _head = Array.FindIndex(skeleton.Joints, j => j.HumanoidBoneName == "head");
            bool HasBlink(string name) => model.Avatar.Expressions.Any(e =>
                e.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && e.MorphBinds.Length != 0);
            _independentBlinks = HasBlink("blinkLeft") && HasBlink("blinkRight");
            _hasBlink = _independentBlinks || HasBlink("blink");
            if (requireExpressions && (_head < 0 || !_hasBlink))
            {
                throw new NotSupportedException("This shot requires a head and either a combined blink or both eye blink morphs.");
            }

            _rest = _head >= 0 ? skeleton.Joints[_head].RestLocalTransform : default;
            _bounds = model.Bounds;
            _pose = new SkeletonPose(skeleton);
            _avatar = new AvatarRuntime(model, skeleton, content);
            _avatar.Attach(Animation);
            var restWorld = new Matrix4x4[skeleton.Joints.Length];
            var posedWorld = new Matrix4x4[skeleton.Joints.Length];
            for (int i = 0; i < skeleton.Joints.Length; i++)
            {
                var joint = skeleton.Joints[i];
                Transform local = joint.RestLocalTransform;
                var parent = joint.ParentIndex < 0 ? Matrix4x4.Identity : restWorld[joint.ParentIndex];
                var posedParent = joint.ParentIndex < 0 ? Matrix4x4.Identity : posedWorld[joint.ParentIndex];
                restWorld[i] = local.ToMatrix() * parent;
                posedWorld[i] = local.ToMatrix() * posedParent;
                if (joint.HumanoidBoneName is "leftUpperArm" or "rightUpperArm" || joint.Name == "robo_upper_arm.L")
                {
                    Vector3 axis = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, Matrix4x4.Transpose(parent)));
                    // A PMX bind pose can already have lowered arms. Measure the elbow rather than assuming a T-pose.
                    float drop = 1.3f;
                    if (!requireExpressions)
                    {
                        string lowerArm = joint.HumanoidBoneName == "rightUpperArm" ? "rightLowerArm" : "leftLowerArm";
                        int elbow = Array.FindIndex(skeleton.Joints, j => j.HumanoidBoneName == lowerArm);
                        if (elbow < 0)
                        {
                            continue;
                        }

                        // PMX rigs often insert twist bones between the shoulder and elbow.
                        Vector3 offset = skeleton.Joints[elbow].RestLocalTransform.Position;
                        int ancestor = skeleton.Joints[elbow].ParentIndex;
                        while (production && ancestor >= 0 && ancestor != i)
                        {
                            offset = Vector3.Transform(offset, skeleton.Joints[ancestor].RestLocalTransform.ToMatrix());
                            ancestor = skeleton.Joints[ancestor].ParentIndex;
                        }

                        if (ancestor != i)
                        {
                            continue;
                        }

                        Vector3 arm = Vector3.TransformNormal(offset, restWorld[i]);
                        drop = (production ? 1.32f : 1.04f) + MathF.Atan2(arm.Y, MathF.Abs(arm.X));
                    }
                    float angle = -MathF.Sign(restWorld[i].Translation.X) * drop;
                    local.Rotation = Quaternion.CreateFromAxisAngle(axis, angle) * local.Rotation;
                    _pose.LocalRotations[i] = local.Rotation;
                    posedWorld[i] = local.ToMatrix() * posedParent;
                }
            }

            _headWorld = _head >= 0 ? restWorld[_head].Translation : null;
            _posedBounds = PosedBounds(_bounds, posedWorld);
            _content = content;
            _sourceMaterials = new AssetHandle<AibouMaterial>[model.Primitives.Length];
            _slots = new MaterialSlot[model.Primitives.Length];
            for (int i = 0; i < model.Primitives.Length; i++)
            {
                var primitive = model.Primitives[i];
                _sourceMaterials[i] = primitive.Material;
                uint instance = Scene.AddInstance(primitive.Mesh, primitive.Material, Matrix4x4.Identity, deformation: _avatar.GetDeformation(i));
                // Primitives skip empty materials, so the authored slot is the material's index in the model, not i.
                int slot = Array.IndexOf(model.Materials, primitive.Material);
                string name = content.TryGetMaterial(primitive.Material, out var material) && material is not null ? material.Name : "";
                _slots[i] = new MaterialSlot(instance, slot, name);
            }

            var renderer = _host.Services.GetRequiredService<RendererSubsystem>();
            _registry = renderer.Materials ?? throw new InvalidOperationException("The renderer has no material registry.");
            _overrides = new MaterialProfileOverrides(Scene, _registry, content);

            if (cinematic)
            {
                var gold = new AibouMaterial { Name = "Spun gold", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
                gold.SetVector(MaterialParameterNames.BaseColor, new Vector4(1, .52f, .045f, 1));
                gold.SetVector(MaterialParameterNames.Emissive, new Vector4(.68f, .24f, .012f, 1));
                gold.SetScalar(MaterialParameterNames.Metallic, .74f);
                gold.SetScalar(MaterialParameterNames.Roughness, .26f);
                _thread = Scene.AddInstance(content.RegisterMesh(CreateThread()), content.RegisterMaterial(gold), Matrix4x4.Identity);
                Scene.SunLight.Color = new Vector3(1, .80f, .66f);
                Scene.PointLights[0] = PointLight.Create(new(.52f, 1.72f, -.32f), 1.5f, new(1, .48f, .16f), .88f);
                Scene.PointLightCount = 1;
            }

            Scene.Camera.Position = new Vector3(0, 1.45f, 0.65f);
            Scene.Camera.Target = new Vector3(0, 1.34f, 0);
            Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.45f, -0.65f, -0.6f));
            Scene.SunLight.Intensity = 2.8f;
            if (production)
            {
                ProductionLook.ApplyScene(Scene);
                Scene.ColorGradingLut = ProductionLook.CreateShadowGrade(Device);
            }

            _host.RunFrames(6);
        }
        catch
        {
            _host.Dispose();
            throw;
        }
    }

    private static AibouMesh CreateThread()
    {
        const int segments = 320, sides = 10;
        var vertices = new AibouVertex[(segments + 1) * sides];
        var indices = new uint[segments * sides * 6];
        for (int i = 0; i <= segments; i++)
        {
            float x = 4f * i / segments - 2;
            // Bow toward the camera across the chest, then recede behind the shoulders.
            var (sin, cos) = MathF.SinCos(6 * x);
            // Ease out on the camera-left side so the close-up never looks along the strand.
            float spread = x < 0 ? .42f : .10f;
            float falloff = spread / (spread + x * x);
            var center = new Vector3(x, -.058f * cos, .36f * falloff - .16f);
            var tangent = Vector3.Normalize(new Vector3(1, .348f * sin, -.72f * x * falloff * falloff / spread));
            var side = Vector3.Normalize(Vector3.Cross(tangent, Vector3.UnitY));
            var up = Vector3.Cross(side, tangent);
            for (int j = 0; j < sides; j++)
            {
                var (s, c) = MathF.SinCos(MathF.Tau * j / sides);
                Vector3 normal = c * up + s * side;
                int k = i * sides + j;
                vertices[k] = new AibouVertex
                {
                    Position = center + .00165f * normal,
                    Normal = normal,
                    Tangent = new Vector4(tangent, 1),
                    Color = Vector4.One
                };
                if (i < segments)
                {
                    uint a = (uint)k, b = (uint)(i * sides + (j + 1) % sides);
                    indices[k * 6] = a;
                    indices[k * 6 + 1] = b;
                    indices[k * 6 + 2] = a + sides;
                    indices[k * 6 + 3] = b;
                    indices[k * 6 + 4] = b + sides;
                    indices[k * 6 + 5] = a + sides;
                }
            }
        }
        return GeometryPreprocessor.BuildLodsAndMeshlets("Thread", vertices, indices);
    }

    public void BindPerformance(MotionCaptureTake take, string actor)
    {
        _replay = new MotionCaptureReplay(take, actor, _skeleton, MotionCaptureNameMap.HumanoidWithArkit);
        _performancePose = new SkeletonPose(_skeleton);
        _expressions = new CaptureScalarChannel[2 * MotionCaptureTake.MaximumChannelsPerFrame];
        _takeRate = take.Timebase;
    }

    public void Render(float yaw, float blink, Span<byte> rgba, long tick = 0)
    {
        Transform head = _rest;
        float left = blink;
        float right = blink;
        if (_replay is not null && _performancePose is not null)
        {
            long time = PortraitSequence.Clock.ConvertFloor(tick, _takeRate);
            _replay.Evaluate(time, _performancePose);
            head.Rotation = _performancePose.LocalRotations[_head];
            for (int i = 0; i < _skeleton.Joints.Length; i++)
            {
                var joint = _skeleton.Joints[i];
                if (joint.HumanoidBoneName is "spine" or "chest" or "upperChest" or "neck")
                {
                    _pose.LocalRotations[i] = _performancePose.LocalRotations[i];
                }
            }

            int count = _replay.CopyChannelsAt(time, _expressions, out _);
            foreach (var channel in _expressions.AsSpan(0, count))
            {
                float amount = Math.Clamp(channel.Value, 0, 1);
                if (channel.Name is "ARKit.EyeBlinkLeft" or "blinkLeft" or "blink")
                {
                    left = Math.Max(left, amount);
                }

                if (channel.Name is "ARKit.EyeBlinkRight" or "blinkRight" or "blink")
                {
                    right = Math.Max(right, amount);
                }
            }
        }

        if (_head >= 0)
        {
            head.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            _pose.LocalRotations[_head] = head.Rotation;
        }

        if (_independentBlinks)
        {
            _avatar.SetExpression("blinkLeft", left);
            _avatar.SetExpression("blinkRight", right);
        }
        else if (_hasBlink)
        {
            _avatar.SetExpression("blink", Math.Max(left, right));
        }

        // Movie samples may be requested out of order; never inherit inertia from the last render.
        _avatar.Seek(_pose);
        if (_thread is uint thread)
        {
            float seconds = tick / (float)PortraitSequence.Clock.Numerator;
            float phase = MathF.PI * seconds;
            Scene.UpdateTransform(thread, Matrix4x4.CreateTranslation(
                .085f * MathF.Sin(phase), 1.33f - .035f * MathF.Cos(phase), 0));
        }
        _host.Tick(0);
        Readback(rgba);
    }

    private void Readback(Span<byte> rgba)
    {
        if (!Device.TryReadbackTexture2D(Device.GetBackBufferTexture(), rgba, out uint width, out uint height) ||
            width != _width || height != _height)
        {
            throw new InvalidOperationException("Headless RGBA readback failed.");
        }
    }

    /// <summary>Gets every drawable primitive with its authored material slot index and name.</summary>
    public IReadOnlyList<MaterialSlot> Slots => _slots;

    /// <summary>Applies a lookdev plan to the exact slots it names; untargeted slots keep their authored material.</summary>
    public int ApplyProfiles(LookdevPlan plan)
    {
        _overrides.ClearAll();
        int applied = 0;
        foreach (var slot in _slots)
        {
            if (plan.TryGetProfile(slot, out MaterialRenderProfile profile))
            {
                _overrides.Apply(slot.Instance, profile, plan.Subsurface, plan.CustomTemplate);
                applied++;
            }
        }

        return applied;
    }

    /// <summary>Restores every slot to its exact source material.</summary>
    public void ClearProfiles() => _overrides.ClearAll();

    /// <summary>Applies one profile to the given primitives only, restoring every other slot, to isolate their contribution.</summary>
    public void ApplySingleProfile(IEnumerable<MaterialSlot> slots, MaterialRenderProfile profile, LookdevPlan plan)
    {
        _overrides.ClearAll();
        foreach (MaterialSlot slot in slots)
        {
            _overrides.Apply(slot.Instance, profile, plan.Subsurface, plan.CustomTemplate);
        }
    }

    /// <summary>
    /// Art-directs every slot's current material, source or profile-derived, for <see cref="LookdevLook.Production"/>.
    /// Call again after <see cref="ApplyProfiles"/>: derived materials are re-resolved from their assets.
    /// </summary>
    /// <param name="renderScale">Render pixels per output pixel.</param>
    public void ApplyArtDirection(int renderScale)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            MaterialSlot slot = _slots[i];
            if (!_overrides.TryGetMaterialInstance(slot.Instance, out MaterialInstance? instance) || instance is null)
            {
                if (!_content.TryGetMaterial(_sourceMaterials[i], out var material) || material is null)
                {
                    continue;
                }

                instance = _registry.Resolve(_sourceMaterials[i], material);
            }

            ProductionLook.Direct(instance, ProductionLook.Classify(slot.Name), renderScale);
        }
    }

    /// <summary>Sets an explicit sub-pixel projection offset in render pixels, or restores normal sampling with null.</summary>
    public void SetJitter(Vector2? pixels) => Scene.Camera.ProjectionJitterPixels = pixels;

    /// <summary>Points the camera at the head (portrait) or the whole model bounds (full).</summary>
    public void Frame(LookdevFraming framing, float aspect)
    {
        if (_production)
        {
            FrameHero(framing, aspect);
            return;
        }

        Vector3 size = _bounds.Max - _bounds.Min;
        if (framing == LookdevFraming.Full || _headWorld is null || size.Y <= 0)
        {
            Vector3 center = _bounds.Center;
            float halfHeight = MathF.Max(size.Y, size.X / MathF.Max(aspect, .01f)) * .5f * 1.08f;
            float distance = halfHeight / MathF.Tan(Scene.Camera.FovYRadians * .5f) + size.Z * .5f;
            Scene.Camera.Target = center;
            Scene.Camera.Position = center + new Vector3(.35f * distance, size.Y * .08f, .94f * distance);
            Scene.PointLights[0] = PointLight.Create(center + new Vector3(-.55f, .38f, .52f) * size.Y,
                size.Y * 2, new Vector3(.58f, .72f, 1f), 3.5f * size.Y * size.Y);
            Scene.PointLightCount = 1;
            return;
        }

        float scale = Math.Clamp(size.Y / 1.6f, .25f, 4f);
        Vector3 head = _headWorld.Value;
        Scene.Camera.Target = head;
        Scene.Camera.Position = head + new Vector3(0, .11f, .65f) * scale;
    }

    /// <summary>
    /// Production framing: a 3/4 hero angle on the posed silhouette (arms lowered), so T-pose arm span never shrinks the
    /// figure, and a head-and-shoulders portrait that keeps the same angle. No fill light is added.
    /// </summary>
    private void FrameHero(LookdevFraming framing, float aspect)
    {
        Scene.PointLightCount = 0;
        Vector3 size = _posedBounds.Max - _posedBounds.Min;
        float tanHalf = MathF.Tan(Scene.Camera.FovYRadians * .5f);
        // From the model's left (+X), slightly above eye level.
        Vector3 view = Vector3.Normalize(new Vector3(.42f, .06f, .9f));
        if (framing == LookdevFraming.Full || _headWorld is null || size.Y <= 0)
        {
            Vector3 center = _posedBounds.Center;
            float halfHeight = MathF.Max(size.Y, size.X / MathF.Max(aspect, .01f)) * .5f * 1.06f;
            Scene.Camera.Target = center;
            Scene.Camera.Position = center + view * (halfHeight / tanHalf + size.Z * .5f);
            return;
        }

        float scale = Math.Clamp(size.Y / 1.6f, .25f, 4f);
        // The head joint sits at the skull base; aim between the eyes and show down to the collarbones.
        Vector3 target = _headWorld.Value + new Vector3(0, .05f, 0) * scale;
        float portraitHalfHeight = .28f * scale;
        Scene.Camera.Target = target;
        Scene.Camera.Position = target + view * (portraitHalfHeight / tanHalf);
    }

    private static BoundingBox PosedBounds(BoundingBox bind, Matrix4x4[] posedJoints)
    {
        if (posedJoints.Length == 0)
        {
            return bind;
        }

        var joints = BoundingBox.Empty;
        foreach (Matrix4x4 joint in posedJoints)
        {
            joints.Encapsulate(joint.Translation);
        }

        // Joints sit inside the mesh; pad horizontally by a hand's width but never beyond the bind-pose mesh.
        float pad = (bind.Max.Y - bind.Min.Y) * .08f;
        return new BoundingBox(
            new Vector3(MathF.Max(bind.Min.X, joints.Min.X - pad), bind.Min.Y, MathF.Max(bind.Min.Z, joints.Min.Z - pad)),
            new Vector3(MathF.Min(bind.Max.X, joints.Max.X + pad), bind.Max.Y, MathF.Min(bind.Max.Z, joints.Max.Z + pad)));
    }

    /// <summary>Sets the direction the key light travels.</summary>
    public void SetSun(Vector3 direction, float intensity)
    {
        Scene.SunLight.Direction = Vector3.Normalize(direction);
        Scene.SunLight.Intensity = intensity;
    }

    public void Dispose()
    {
        if (_production && Scene.ColorGradingLut.IsValid)
        {
            Device.DestroyTexture(Scene.ColorGradingLut);
            Scene.ColorGradingLut = RhiTextureHandle.Invalid;
        }
        _overrides.Dispose();
        _avatar.Detach();
        _host.Dispose();
    }
}
