using System.Collections.ObjectModel;
using System.Numerics;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>Creates an on-demand explanation of a registered surface and its actual cached pipeline variants.</summary>
public static class ShaderSurfaceDiagnostics
{
    /// <summary>
    /// Captures registered surface metadata, actual cached variants, and optional live material values without changing renderer state.
    /// Call this from a diagnostics path, not from the frame loop.
    /// </summary>
    /// <param name="asset">The registered shader asset for the surface.</param>
    /// <param name="pipelineCache">The cache containing the actual compiled pipeline variants.</param>
    /// <param name="plan">The variant plan whose rejections should be reported.</param>
    /// <param name="materialInstance">An optional live material instance whose custom rows and texture binding should be reported.</param>
    /// <returns>An immutable snapshot of the surface, runtime material data, and cached variants.</returns>
    public static ShaderSurfaceDiagnosticsSnapshot Create(
        ShaderAsset asset,
        PipelineVariantCache pipelineCache,
        ShaderVariantPlan? plan = null,
        MaterialInstance? materialInstance = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(pipelineCache);
        if (materialInstance is not null &&
            (materialInstance.Template.Shader.Id != asset.Id ||
             materialInstance.Template.Surface != asset.SurfaceReference))
        {
            throw new ArgumentException(
                "The material instance must use the registered shader asset and stable surface identity.",
                nameof(materialInstance));
        }

        ShaderSurfaceDescriptor? descriptor = asset.SurfaceDescriptor;
        ShaderSurfaceReference? surfaceReference = asset.SurfaceReference;
        IReadOnlyList<ShaderSurfaceVariantDiagnostic> cachedVariants =
            pipelineCache.GetCachedSurfaceVariants(asset);
        IReadOnlyList<ShaderSurfaceBindingDiagnostic> bindings = CreateBindings(asset.SurfaceResources);
        IReadOnlyList<ShaderSurfaceBindingDiagnostic> rendererBindings =
            descriptor?.UsesCustom0Texture == true
                ? CreateRendererBindings(materialInstance)
                : Array.Empty<ShaderSurfaceBindingDiagnostic>();
        IReadOnlyList<ShaderSurfaceRuntimeParameterDiagnostic> runtimeParameters =
            CreateRuntimeParameters(descriptor?.Parameters, materialInstance);
        IReadOnlyList<ShaderSurfaceUnsupportedPathDiagnostic> unsupportedPaths = CreateUnsupportedPaths(plan);
        (ShaderSurfaceFamily family, string familySelectionReason) = ResolveFamily(asset, descriptor);
        (PipelineVariantKey? selectedVariant, string variantSelectionReason) =
            ResolveCachedVariantSelection(cachedVariants, surfaceReference);

        return new ShaderSurfaceDiagnosticsSnapshot(
            surfaceReference,
            surfaceReference?.ContractAssetId ?? Guid.Empty,
            surfaceReference?.SurfaceId ?? Guid.Empty,
            descriptor?.Name ?? asset.Name,
            family,
            familySelectionReason,
            asset.SurfaceProviderNames,
            bindings,
            rendererBindings,
            descriptor?.LayoutVersion ?? 0,
            descriptor?.Parameters ?? Array.Empty<ShaderSurfaceParameterDescriptor>(),
            runtimeParameters,
            selectedVariant,
            variantSelectionReason,
            unsupportedPaths,
            cachedVariants);
    }

    private static (ShaderSurfaceFamily Family, string Reason) ResolveFamily(
        ShaderAsset asset,
        ShaderSurfaceDescriptor? descriptor)
    {
        if (descriptor is not null)
        {
            return (
                descriptor.Family,
                $"Selected from typed surface '{descriptor.Name}' declaring the {descriptor.Family} family.");
        }

        ShaderSurfaceFamily family = asset.DefaultShadingModel switch
        {
            ShadingModelId.Pbr => ShaderSurfaceFamily.Standard,
            ShadingModelId.MToon => ShaderSurfaceFamily.MToon,
            ShadingModelId.Unlit => ShaderSurfaceFamily.Unlit,
            _ => ShaderSurfaceFamily.None
        };
        string reason = family == ShaderSurfaceFamily.None
            ? $"Shader asset '{asset.Name}' has no typed surface-family declaration or standard family default."
            : $"Selected the {family} family from shader asset '{asset.Name}' default shading model.";
        return (family, reason);
    }

    private static IReadOnlyList<ShaderSurfaceBindingDiagnostic> CreateBindings(
        IReadOnlyList<ShaderResourceDescriptor> resources)
    {
        if (resources.Count == 0)
        {
            return Array.Empty<ShaderSurfaceBindingDiagnostic>();
        }

        ShaderSurfaceBindingDiagnostic[] bindings = new ShaderSurfaceBindingDiagnostic[resources.Count];
        for (int i = 0; i < resources.Count; i++)
        {
            ShaderResourceDescriptor resource = resources[i];
            bindings[i] = new ShaderSurfaceBindingDiagnostic(
                resource.AssetId,
                resource.Name,
                resource.Kind,
                resource.Access,
                resource.Type,
                resource.Group,
                resource.Binding,
                resource.Register,
                resource.Space,
                resource.Visibility,
                resource.ArrayLength,
                resource.Format,
                resource.SampleType,
                resource.SamplerType,
                resource.ByteSize,
                resource.HasDynamicOffset);
        }

        return Array.AsReadOnly(bindings);
    }

    private static ReadOnlyCollection<ShaderSurfaceBindingDiagnostic> CreateRendererBindings(MaterialInstance? materialInstance)
    {
        bool? custom0IsBound = materialInstance is null ? null : materialInstance.Custom0Texture.IsValid;
        ShaderSurfaceBindingDiagnostic[] bindings =
        [
            new ShaderSurfaceBindingDiagnostic(
                "renderer:Aibou/Bindings.custom0Tex",
                "custom0Tex",
                ShaderResourceKind.Texture,
                ShaderResourceAccess.ReadOnly,
                "GpuTexture2D<Float4>",
                1,
                8,
                4,
                0,
                ShaderContractStageMask.Pixel,
                1,
                null,
                ShaderResourceSampleType.Float,
                ShaderResourceSamplerType.None,
                0,
                HasDynamicOffset: false,
                IsRendererOwned: true,
                RuntimeBindingSlot: DrawBatchEncoder.Custom0TextureBindingSlot,
                IsBound: custom0IsBound),
            new ShaderSurfaceBindingDiagnostic(
                "renderer:Aibou/Bindings.linearWrap",
                "linearWrap",
                ShaderResourceKind.Sampler,
                ShaderResourceAccess.ReadOnly,
                "GpuSampler",
                1,
                1,
                0,
                0,
                ShaderContractStageMask.Pixel,
                1,
                null,
                ShaderResourceSampleType.None,
                ShaderResourceSamplerType.Filtering,
                0,
                HasDynamicOffset: false,
                IsRendererOwned: true,
                RuntimeBindingSlot: null,
                IsBound: true)
        ];
        return Array.AsReadOnly(bindings);
    }

    private static IReadOnlyList<ShaderSurfaceRuntimeParameterDiagnostic> CreateRuntimeParameters(
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters,
        MaterialInstance? materialInstance)
    {
        if (parameters is null || parameters.Count == 0 || materialInstance is null)
        {
            return Array.Empty<ShaderSurfaceRuntimeParameterDiagnostic>();
        }

        ShaderSurfaceRuntimeParameterDiagnostic[] values = new ShaderSurfaceRuntimeParameterDiagnostic[parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            ShaderSurfaceParameterDescriptor parameter = parameters[i];
            if ((uint)parameter.Row >= 4u)
            {
                throw new InvalidOperationException(
                    $"Surface parameter '{parameter.Name}' has invalid custom row {parameter.Row}.");
            }

            Vector4 value = materialInstance.CustomData[parameter.Row];
            values[i] = new ShaderSurfaceRuntimeParameterDiagnostic(
                parameter.Name,
                parameter.Row,
                parameter.IsVector,
                value.X,
                value.Y,
                value.Z,
                value.W);
        }

        return Array.AsReadOnly(values);
    }

    private static IReadOnlyList<ShaderSurfaceUnsupportedPathDiagnostic> CreateUnsupportedPaths(ShaderVariantPlan? plan)
    {
        if (plan is null || plan.Rejections.Count == 0)
        {
            return Array.Empty<ShaderSurfaceUnsupportedPathDiagnostic>();
        }

        ShaderSurfaceUnsupportedPathDiagnostic[] unsupportedPaths =
            new ShaderSurfaceUnsupportedPathDiagnostic[plan.Rejections.Count];
        for (int i = 0; i < plan.Rejections.Count; i++)
        {
            ShaderVariantPlanRejection rejection = plan.Rejections[i];
            unsupportedPaths[i] = new ShaderSurfaceUnsupportedPathDiagnostic(
                $"{rejection.Axis}: {rejection.Choice}",
                rejection.Reason);
        }

        return Array.AsReadOnly(unsupportedPaths);
    }

    private static (PipelineVariantKey? SelectedVariant, string Reason) ResolveCachedVariantSelection(
        IReadOnlyList<ShaderSurfaceVariantDiagnostic> cachedVariants,
        ShaderSurfaceReference? surfaceReference)
    {
        if (cachedVariants.Count == 1)
        {
            ShaderSurfaceVariantDiagnostic variant = cachedVariants[0];
            return (variant.Key, variant.SelectionReason);
        }

        if (cachedVariants.Count == 0)
        {
            return (null, $"No pipeline variants are cached for surface '{surfaceReference}'.");
        }

        return (
            null,
            $"{cachedVariants.Count} pipeline variants are cached; selection depends on the current draw context. See CachedVariants for each key's pass, features, shading model, and layouts.");
    }
}
