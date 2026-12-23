using System.Security.Cryptography;
using System.Text;
using Aibou.Rhi;
using Aibou.Shaders.Contracts;

namespace Aibou.Shaders;

// Shared with Drawing.Gpu, which must not pull the renderer into media and UI hosts.
internal static class ShaderResourceLayout
{
    internal static RhiShaderLayout Link(ShaderContract contract, IReadOnlyList<GeneratedShaderEntry> entries)
    {
        List<RhiShaderBinding> bindings = [];
        foreach (var (resource, stages) in ResolveResources(contract, entries))
        {
            if ((resource.Visibility & stages) != stages)
            {
                throw new InvalidOperationException($"Resource '{resource.Name}' is not visible to {stages}.");
            }
            if (resource.ArrayLength != 1)
            {
                throw new NotSupportedException($"Resource '{resource.Name}' requires a descriptor array.");
            }
            var sample = (RhiBindingSampleType)resource.SampleType;
            var sampler = (RhiBindingSamplerType)resource.SamplerType;
            var kind = (resource.Kind, resource.Access) switch
            {
                (ShaderResourceKind.ConstantBuffer or ShaderResourceKind.UniformBuffer, ShaderResourceAccess.ReadOnly) =>
                    RhiBindingKind.UniformBuffer,
                (ShaderResourceKind.StorageBuffer, ShaderResourceAccess.ReadOnly) => RhiBindingKind.ReadOnlyStorageBuffer,
                (ShaderResourceKind.StorageBuffer, ShaderResourceAccess.ReadWrite or ShaderResourceAccess.WriteOnly) =>
                    RhiBindingKind.ReadWriteStorageBuffer,
                (ShaderResourceKind.Texture, ShaderResourceAccess.ReadOnly) =>
                    sample == RhiBindingSampleType.Depth ? RhiBindingKind.DepthTexture2D : RhiBindingKind.Texture2D,
                (ShaderResourceKind.StorageTexture, ShaderResourceAccess.ReadWrite or ShaderResourceAccess.WriteOnly) =>
                    RhiBindingKind.StorageTexture2D,
                (ShaderResourceKind.Sampler, ShaderResourceAccess.ReadOnly) =>
                    sampler == RhiBindingSamplerType.Comparison ? RhiBindingKind.ComparisonSampler : RhiBindingKind.Sampler,
                _ => throw new NotSupportedException(
                    $"Unsupported resource '{resource.Name}' ({resource.Kind}, {resource.Access}).")
            };
            RhiFormat storageFormat = kind != RhiBindingKind.StorageTexture2D ? RhiFormat.Unknown : resource.Format switch
            {
                "rgba16float" => RhiFormat.R16G16B16A16_Float,
                "rgba8unorm" => RhiFormat.R8G8B8A8_UNorm,
                "r32float" => RhiFormat.R32_Float,
                "r32uint" => RhiFormat.R32_UInt,
                _ => throw new NotSupportedException($"Unsupported storage texture format '{resource.Format}' on '{resource.Name}'.")
            };
            bindings.Add(new RhiShaderBinding(resource.Group, resource.Binding, kind, (RhiBindingVisibility)stages,
                resource.Register, resource.Space, resource.ByteSize, sample, sampler, resource.HasDynamicOffset,
                storageFormat, kind == RhiBindingKind.StorageTexture2D && resource.Access == ShaderResourceAccess.ReadWrite));
        }
        return new RhiShaderLayout([.. bindings]);
    }

    private static IEnumerable<(ShaderResourceDescriptor Resource, ShaderContractStageMask Stages)> ResolveResources(
        ShaderContract contract, IReadOnlyList<GeneratedShaderEntry> entries)
    {
        Dictionary<string, ShaderContractStageMask> visibility = new(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var descriptor = contract.Entries.FirstOrDefault(candidate => string.Equals(candidate.Name, entry.Name, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"Shader contract '{contract.Name}' does not define entry '{entry.Name}'.");
            var stage = (ShaderContractStageMask)(1 << (int)descriptor.Stage);
            foreach (string id in descriptor.ResourceIds)
            {
                visibility[id] = visibility.GetValueOrDefault(id) | stage;
            }
        }
        foreach (var resource in contract.Resources.OrderBy(static resource => resource.AssetId, StringComparer.Ordinal))
        {
            if (visibility.Remove(resource.AssetId, out var stages))
            {
                yield return (resource, stages);
            }
        }
        if (visibility.Count != 0)
        {
            throw new InvalidOperationException($"Shader contract '{contract.Name}' contains an entry that references an undeclared resource.");
        }
    }

    internal static string ComputeLayoutFingerprint(ShaderContract contract, IReadOnlyList<GeneratedShaderEntry> entries)
    {
        using MemoryStream bytes = new();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("AibouShaderLayout/v2");
            foreach (var (resource, stages) in ResolveResources(contract, entries))
            {
                writer.Write(resource.AssetId);
                writer.Write((int)resource.Kind);
                writer.Write((int)resource.Access);
                writer.Write(resource.Type);
                writer.Write(resource.Group);
                writer.Write(resource.Binding);
                writer.Write(resource.ArrayLength);
                writer.Write((int)stages);
                writer.Write(resource.Format ?? string.Empty);
                writer.Write(resource.HasDynamicOffset);
                writer.Write(resource.Register);
                writer.Write(resource.Space);
                writer.Write(resource.ByteSize);
                writer.Write((int)resource.SampleType);
                writer.Write((int)resource.SamplerType);
                writer.Write(resource.LayoutFingerprint ?? string.Empty);
            }
        }
        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
    }
}
