using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>Uploads immutable local-light profiles into frame-rotated structured buffers.</summary>
internal sealed class LightProfileGpuBuffer : IDisposable
{
    internal const int BakeWidth = 64;
    internal const int BakeHeight = 64;
    internal const int SamplesPerProfile = BakeWidth * BakeHeight;
    private const int MaxProfileSlots = 2048;

    private readonly IRhiDevice _device;
    private readonly RhiBufferHandle[] _buffers = new RhiBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly int[] _capacities = new int[RendererResourceSet.FrameSlotCount];
    private readonly long[][] _uploadedVersions = CreateUploadedVersions();
    private readonly Dictionary<LightProfile, int> _profileSlots = new();
    private readonly HashSet<LightProfile> _activeProfiles = new();
    private readonly LightProfile[] _pruneScratch = new LightProfile[MaxProfileSlots];
    private readonly Stack<int> _freeSlots = new(MaxProfileSlots);
    private readonly bool[] _slotActive = new bool[MaxProfileSlots];
    private readonly long[] _slotVersions = new long[MaxProfileSlots];
    private float[] _samples = [];
    private int _nextSlot;
    private bool _framePrepared;

    internal LightProfileGpuBuffer(IRhiDevice device)
    {
        _device = device;
        _activeProfiles.EnsureCapacity(MaxProfileSlots);
        _profileSlots.EnsureCapacity(MaxProfileSlots);
    }

    internal RhiBufferHandle GetBuffer(int frameSlot) => _buffers[frameSlot];

    internal void BeginFrame() => _framePrepared = false;

    /// <summary>Assigns stable 1-based sample offsets and uploads newly registered profiles for this frame slot.</summary>
    internal RhiBufferHandle PrepareFrame(int frameSlot, RenderScene scene, Span<LocalLightGpuData> lights)
    {
        if (!_framePrepared)
        {
            PrepareProfileSlots(scene);
            _framePrepared = true;
        }

        AssignLightSlots(scene, lights);
        EnsureCapacity(frameSlot, GetRequiredSampleCount());
        UploadDirtyProfiles(frameSlot);
        return _buffers[frameSlot];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        for (int i = 0; i < _buffers.Length; i++)
        {
            if (_buffers[i].IsValid)
            {
                _device.DestroyBuffer(_buffers[i]);
            }
        }
    }

    private static long[][] CreateUploadedVersions()
    {
        var versions = new long[RendererResourceSet.FrameSlotCount][];
        for (int i = 0; i < versions.Length; i++)
        {
            versions[i] = new long[MaxProfileSlots];
        }

        return versions;
    }

    private void PrepareProfileSlots(RenderScene scene)
    {
        _activeProfiles.Clear();
        for (int i = 0; i < scene.PointLightCount; i++)
        {
            AddActiveProfile(scene.PointLights[i].IesProfile, expectedIes: true);
        }

        for (int i = 0; i < scene.SpotLightCount; i++)
        {
            ref readonly SpotLight light = ref scene.SpotLights[i];
            AddActiveProfile(light.Cookie, expectedIes: false);
            AddActiveProfile(light.IesProfile, expectedIes: true);
        }

        int pruneCount = 0;
        foreach (LightProfile profile in _profileSlots.Keys)
        {
            if (!_activeProfiles.Contains(profile))
            {
                _pruneScratch[pruneCount++] = profile;
            }
        }

        for (int i = 0; i < pruneCount; i++)
        {
            LightProfile profile = _pruneScratch[i];
            int slot = _profileSlots[profile];
            _profileSlots.Remove(profile);
            _slotActive[slot] = false;
            _freeSlots.Push(slot);
        }
        Array.Clear(_pruneScratch, 0, pruneCount);

        for (int i = 0; i < scene.PointLightCount; i++)
        {
            RegisterProfile(scene.PointLights[i].IesProfile);
        }

        for (int i = 0; i < scene.SpotLightCount; i++)
        {
            ref readonly SpotLight light = ref scene.SpotLights[i];
            RegisterProfile(light.Cookie);
            RegisterProfile(light.IesProfile);
        }
    }

    private void AddActiveProfile(LightProfile? profile, bool expectedIes)
    {
        if (profile is null)
        {
            return;
        }

        if (profile.IsIes != expectedIes)
        {
            string expected = expectedIes ? "IES" : "cookie";
            throw new InvalidOperationException($"A local-light {expected} slot requires a matching LightProfile; profile type mismatch.");
        }

        _activeProfiles.Add(profile);
    }

    private void RegisterProfile(LightProfile? profile)
    {
        if (profile is null || _profileSlots.ContainsKey(profile))
        {
            return;
        }

        int slot;
        if (_freeSlots.Count > 0)
        {
            slot = _freeSlots.Pop();
        }
        else
        {
            if (_nextSlot >= MaxProfileSlots)
            {
                throw new NotSupportedException($"A frame may use at most {MaxProfileSlots} distinct light profiles.");
            }

            slot = _nextSlot++;
        }

        int sampleOffset = checked(slot * SamplesPerProfile);
        EnsureSampleCapacity(checked(sampleOffset + SamplesPerProfile));
        profile.Bake(_samples.AsSpan(sampleOffset, SamplesPerProfile), BakeWidth, BakeHeight);
        _profileSlots.Add(profile, slot);
        _slotActive[slot] = true;
        AdvanceSlotVersion(slot);
    }

    private void AssignLightSlots(RenderScene scene, Span<LocalLightGpuData> lights)
    {
        for (int i = 0; i < scene.PointLightCount; i++)
        {
            LightProfile? profile = scene.PointLights[i].IesProfile;
            if (profile is not null)
            {
                lights[i].Controls.Z = GetAssignedSlot(profile);
            }
        }

        int spotOffset = scene.PointLightCount;
        for (int i = 0; i < scene.SpotLightCount; i++)
        {
            ref readonly SpotLight light = ref scene.SpotLights[i];
            ref LocalLightGpuData gpuLight = ref lights[spotOffset + i];
            if (light.Cookie is { } cookie)
            {
                gpuLight.Controls.Y = GetAssignedSlot(cookie);
            }

            if (light.IesProfile is { } iesProfile)
            {
                gpuLight.Controls.Z = GetAssignedSlot(iesProfile);
            }
        }
    }

    private float GetAssignedSlot(LightProfile profile)
    {
        if (!_profileSlots.TryGetValue(profile, out int slot))
        {
            throw new InvalidOperationException("A light profile changed after the frame profile table was prepared.");
        }

        return checked(slot * SamplesPerProfile + 1);
    }

    private int GetRequiredSampleCount()
    {
        for (int slot = _nextSlot - 1; slot >= 0; slot--)
        {
            if (_slotActive[slot])
            {
                return checked((slot + 1) * SamplesPerProfile);
            }
        }

        return 1;
    }

    private void UploadDirtyProfiles(int frameSlot)
    {
        long[] uploadedVersions = _uploadedVersions[frameSlot];
        int slot = 0;
        while (slot < _nextSlot)
        {
            if (!_slotActive[slot] || uploadedVersions[slot] == _slotVersions[slot])
            {
                slot++;
                continue;
            }

            int first = slot;
            while (slot < _nextSlot && _slotActive[slot] && uploadedVersions[slot] != _slotVersions[slot])
            {
                slot++;
            }

            int count = slot - first;
            int sampleOffset = first * SamplesPerProfile;
            int sampleCount = count * SamplesPerProfile;
            _device.UploadBufferData<float>(
                _buffers[frameSlot],
                _samples.AsSpan(sampleOffset, sampleCount),
                (ulong)sampleOffset * sizeof(float));
            for (int i = first; i < slot; i++)
            {
                uploadedVersions[i] = _slotVersions[i];
            }
        }
    }

    private void AdvanceSlotVersion(int slot)
    {
        if (_slotVersions[slot] == long.MaxValue)
        {
            for (int i = 0; i < _uploadedVersions.Length; i++)
            {
                _uploadedVersions[i][slot] = 0;
            }

            _slotVersions[slot] = 1;
        }
        else
        {
            _slotVersions[slot]++;
        }
    }

    private void EnsureSampleCapacity(int requiredSamples)
    {
        if (_samples.Length >= requiredSamples)
        {
            return;
        }

        int maximumSamples = MaxProfileSlots * SamplesPerProfile;
        Array.Resize(ref _samples, System.Math.Min(
            maximumSamples,
            System.Math.Max(requiredSamples, System.Math.Max(SamplesPerProfile, _samples.Length * 2))));
    }

    private void EnsureCapacity(int frameSlot, int requiredSamples)
    {
        if (_capacities[frameSlot] >= requiredSamples)
        {
            return;
        }

        int capacity = System.Math.Max(requiredSamples, System.Math.Max(SamplesPerProfile, _capacities[frameSlot] * 2));
        RhiBufferHandle buffer = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)capacity * sizeof(float),
            RhiBufferUsage.ShaderResource,
            RhiHeapType.Upload,
            StructureStrideBytes: sizeof(float),
            DebugName: $"LightProfiles_{frameSlot}"));
        if (_buffers[frameSlot].IsValid)
        {
            _device.DestroyBuffer(_buffers[frameSlot]);
        }

        _buffers[frameSlot] = buffer;
        _capacities[frameSlot] = capacity;
        Array.Clear(_uploadedVersions[frameSlot]);
    }
}
