namespace Aibou.Rhi;

/// <summary>Immutable, validated resource bindings for a linked pipeline.</summary>
public sealed class RhiShaderLayout
{
    private readonly RhiShaderBinding[] _bindings;

    /// <summary>Gets the resources in logical group and binding order.</summary>
    public IReadOnlyList<RhiShaderBinding> Bindings { get; }

    /// <summary>Copies and validates the complete resource set before pipeline creation.</summary>
    public RhiShaderLayout(params RhiShaderBinding[] bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        _bindings = bindings.OrderBy(static b => b.Group).ThenBy(static b => b.Binding).ToArray();
        Bindings = Array.AsReadOnly(_bindings);
        HashSet<(uint Group, uint Binding)> addresses = [];
        HashSet<(uint Space, char Class, uint Index)> registers = [];
        foreach (var item in _bindings)
        {
            if (!addresses.Add((item.Group, item.Binding)))
            {
                throw new ArgumentException($"Overlapping shader binding {item.Group}:{item.Binding}.", nameof(bindings));
            }
            char registerClass = item.Kind switch
            {
                RhiBindingKind.UniformBuffer => 'b',
                RhiBindingKind.ReadOnlyStorageBuffer or RhiBindingKind.Texture2D or RhiBindingKind.DepthTexture2D => 't',
                RhiBindingKind.ReadWriteStorageBuffer or RhiBindingKind.StorageTexture2D => 'u',
                RhiBindingKind.Sampler or RhiBindingKind.ComparisonSampler => 's',
                _ => throw new ArgumentException($"Unknown shader resource kind {item.Kind}.", nameof(bindings))
            };
            if (!registers.Add((item.Space, registerClass, item.Register)))
            {
                throw new ArgumentException($"Overlapping shader register {registerClass}{item.Register} in space {item.Space}.", nameof(bindings));
            }
            const RhiBindingVisibility stages = RhiBindingVisibility.All | RhiBindingVisibility.Mesh | RhiBindingVisibility.Amplification;
            if (item.Visibility == RhiBindingVisibility.None || (item.Visibility & ~stages) != 0)
            {
                throw new ArgumentException($"Invalid stage visibility at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            if (item.ByteSize != 0 && (item.Kind != RhiBindingKind.UniformBuffer || item.ByteSize % sizeof(uint) != 0))
            {
                throw new ArgumentException($"Inline constants at {item.Group}:{item.Binding} require a whole number of 32-bit words.", nameof(bindings));
            }
            if (item.HasDynamicOffset && item.Kind is not (RhiBindingKind.UniformBuffer or
                RhiBindingKind.ReadOnlyStorageBuffer or RhiBindingKind.ReadWriteStorageBuffer))
            {
                throw new ArgumentException($"Only buffers support dynamic offsets at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            bool validSample = item.Kind switch
            {
                RhiBindingKind.DepthTexture2D => item.SampleType is RhiBindingSampleType.None or RhiBindingSampleType.Depth,
                RhiBindingKind.Texture2D => Enum.IsDefined(item.SampleType) && item.SampleType != RhiBindingSampleType.Depth,
                _ => item.SampleType == RhiBindingSampleType.None
            };
            bool validSampler = item.Kind switch
            {
                RhiBindingKind.ComparisonSampler => item.SamplerType is RhiBindingSamplerType.None or RhiBindingSamplerType.Comparison,
                RhiBindingKind.Sampler => item.SamplerType is RhiBindingSamplerType.None or RhiBindingSamplerType.Filtering or RhiBindingSamplerType.NonFiltering,
                _ => item.SamplerType == RhiBindingSamplerType.None
            };
            if (item.Kind != RhiBindingKind.StorageTexture2D &&
                (item.StorageFormat != RhiFormat.Unknown || item.StorageReadWrite))
            {
                throw new ArgumentException($"Only storage textures declare a storage format or access at {item.Group}:{item.Binding}.", nameof(bindings));
            }
            if (!validSample || !validSampler)
            {
                throw new ArgumentException($"Incompatible sample or sampler type at {item.Group}:{item.Binding}.", nameof(bindings));
            }
        }
    }

    /// <summary>Looks up a resource without allocating during command recording.</summary>
    public RhiShaderBinding GetBinding(uint group, uint binding)
    {
        foreach (ref readonly var item in _bindings.AsSpan())
        {
            if (item.Group == group && item.Binding == binding)
            {
                return item;
            }
        }
        throw new InvalidOperationException($"Active shader layout does not declare binding {group}:{binding}.");
    }

    /// <summary>Projects the logical resources to explicit bind-group entries.</summary>
    public RhiBindGroupLayoutEntry[] ToBindGroupLayout() =>
        Array.ConvertAll(_bindings, static b => new RhiBindGroupLayoutEntry(
            b.Group, b.Binding, b.Kind, b.SampleType, b.Visibility, b.HasDynamicOffset, b.SamplerType));
}
