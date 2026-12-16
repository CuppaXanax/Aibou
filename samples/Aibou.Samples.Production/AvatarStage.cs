using System.Numerics;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Animation.Blending;
using Aibou.Animation.MotionCapture;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Samples.Production;

internal sealed class AvatarStage : IDisposable
{
    private readonly IAibouHost _host;
    private AnimationSubsystem Animation { get; }
    private IRhiDevice Device { get; }
    private readonly DeformationHandle _pose;
    private readonly int _head;
    private readonly Transform _rest;
    private readonly AibouSkeleton _skeleton;
    private MotionCaptureReplay? _replay;
    private SkeletonPose? _performancePose;
    private CaptureScalarChannel[] _expressions = [];
    private FrameRate _takeRate;
    private readonly int _left;
    private readonly int _right;
    private readonly uint _width;
    private readonly uint _height;

    public RenderScene Scene { get; }
    public Vector3 Background { get; }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]
    public AvatarStage(string path, uint width, uint height, bool measureBackground = false)
    {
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
            .AddAnimationSystem(2)
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.ShadowMapSize = 256;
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
            if (measureBackground)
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
            if (_head < 0 || !model.ExpressionMorphMap.TryGetValue("blinkLeft", out _left) ||
                !model.ExpressionMorphMap.TryGetValue("blinkRight", out _right) ||
                (uint)_left >= 8 || (uint)_right >= 8)
            {
                throw new NotSupportedException("This shot requires a head and both blink targets in the first eight GPU morph slots.");
            }

            _rest = skeleton.Joints[_head].RestLocalTransform;
            _pose = Animation.CreateInstance(model.Skeleton, Math.Max(_left, _right) + 1);
            var restWorld = new Matrix4x4[skeleton.Joints.Length];
            for (int i = 0; i < skeleton.Joints.Length; i++)
            {
                var joint = skeleton.Joints[i];
                Transform local = joint.RestLocalTransform;
                var parent = joint.ParentIndex < 0 ? Matrix4x4.Identity : restWorld[joint.ParentIndex];
                restWorld[i] = local.ToMatrix() * parent;
                if (joint.HumanoidBoneName is "leftUpperArm" or "rightUpperArm" || joint.Name == "robo_upper_arm.L")
                {
                    Vector3 axis = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, Matrix4x4.Transpose(parent)));
                    float angle = MathF.CopySign(1.3f, -restWorld[i].Translation.X);
                    local.Rotation = Quaternion.CreateFromAxisAngle(axis, angle) * local.Rotation;
                    Animation.SetJointLocalOverride(_pose, i, local);
                }
            }

            foreach (var primitive in model.Primitives)
            {
                Scene.AddInstance(primitive.Mesh, primitive.Material, Matrix4x4.Identity, deformation: _pose);
            }

            Scene.Camera.Position = new Vector3(0, 1.45f, 0.65f);
            Scene.Camera.Target = new Vector3(0, 1.34f, 0);
            Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.45f, -0.65f, -0.6f));
            Scene.SunLight.Intensity = 2.8f;
            _host.RunFrames(6);
        }
        catch
        {
            _host.Dispose();
            throw;
        }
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
                    Transform local = joint.RestLocalTransform;
                    local.Rotation = _performancePose.LocalRotations[i];
                    Animation.SetJointLocalOverride(_pose, i, local);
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

        head.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        Animation.SetJointLocalOverride(_pose, _head, head);
        Animation.SetMorphWeightOverride(_pose, _left, left);
        Animation.SetMorphWeightOverride(_pose, _right, right);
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

    public void Dispose() => _host.Dispose();
}
