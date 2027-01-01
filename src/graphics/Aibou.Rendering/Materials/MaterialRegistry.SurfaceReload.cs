using System.Numerics;
using Aibou.Rendering.Shaders;
using Aibou.RHI.Materials;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

public sealed partial class MaterialRegistry
{
    /// <summary>
    /// Replaces the generated module for an already registered typed surface and transactionally rebuilds cached
    /// pipelines that depend on its generated sources.
    /// </summary>
    /// <param name="surface">The stable surface identity originally registered by <see cref="RegisterSurface"/>.</param>
    /// <param name="module">The updated generated module.</param>
    /// <param name="errors">Compatibility or compilation diagnostics when the reload is rejected.</param>
    /// <returns><see langword="true"/> when the new composition is active; otherwise the last-good surface remains active.</returns>
    public bool TryReloadSurface(
        ShaderSurfaceReference surface,
        GeneratedShaderModule module,
        out IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (!_surfaceTemplates.TryGetValue(surface, out MaterialTemplate? template))
        {
            return RejectSurfaceReload(
                $"Surface '{surface.ContractAssetId:D}/{surface.SurfaceId:D}' is not registered.",
                out errors);
        }

        ShaderAsset shader = template.Shader;
        ShaderSurfaceComposition composition;
        string[] sourcePaths;
        try
        {
            composition = ShaderSurfaceComposition.Resolve(
                surface,
                module,
                _shaderLibrary.AllAssets,
                _shaderLibrary.GraphEmitter);
            sourcePaths = composition.GetGeneratedSourcePaths(module);
            if (!IsCompatibleSurfaceReload(shader, composition, sourcePaths, out string compatibilityError))
            {
                return RejectSurfaceReload(compatibilityError, out errors);
            }

            HashSet<string> replaceablePaths = new(shader.SurfaceSourcePaths, StringComparer.OrdinalIgnoreCase);
            composition.ValidateGeneratedSources(
                module,
                _shaderLibrary.SourceProvider,
                replaceablePaths,
                _shaderLibrary.InMemorySources);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return RejectSurfaceReload($"[{shader.Name}] {ex.Message}", out errors);
        }

        IReadOnlyList<(string Path, string Source)> generatedSources;
        ShaderAsset? previousShader = null;
        (string Path, bool HadSource, string? Source)[]? previousSources = null;
        try
        {
            generatedSources = composition.GetGeneratedSources(module);
            previousShader = shader.CreateReloadSnapshot();
            previousSources = new (string Path, bool HadSource, string? Source)[sourcePaths.Length];
            for (int i = 0; i < sourcePaths.Length; i++)
            {
                string path = sourcePaths[i];
                bool hadSource = _shaderLibrary.InMemorySources.TryReadSource(path, out string? oldSource);
                previousSources[i] = (path, hadSource, oldSource);
            }

            composition.ApplyTo(shader, module);
            foreach ((string path, string source) in generatedSources)
            {
                _shaderLibrary.InMemorySources.SetSource(path, source);
            }

            HashSet<string> changedPaths = new(sourcePaths, StringComparer.OrdinalIgnoreCase);
            _ = _shaderLibrary.Pipelines.InvalidateDependencies(changedPaths);
            if (_shaderLibrary.Pipelines.LastReloadError is not null)
            {
                shader.RestoreReloadSnapshot(previousShader!);
                RestoreSurfaceSources(previousSources!);
                errors = _shaderLibrary.Pipelines.LastReloadErrors.ToArray();
                return false;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            if (previousShader is not null)
            {
                shader.RestoreReloadSnapshot(previousShader);
            }

            if (previousSources is not null)
            {
                RestoreSurfaceSources(previousSources);
            }

            return RejectSurfaceReload($"[{shader.Name}] {ex.Message}", out errors);
        }

        _ = template.UpdateSurfaceMetadata(composition.Descriptor);
        UpdateCachedSurfaceInstanceDefaults(template, template.DefaultCustomData);
        errors = Array.Empty<string>();
        return true;
    }

    /// <summary>
    /// Creates an opt-in code-change listener that refreshes one stable surface at the reload pump's frame boundary.
    /// </summary>
    /// <param name="surface">The registered surface to refresh.</param>
    /// <param name="moduleFactory">A factory that returns the generated module after code metadata has been updated.</param>
    /// <param name="onError">Optional callback receiving diagnostics when the updated module cannot be activated.</param>
    /// <returns>A change sink to include in the host's <see cref="Aibou.Core.Reload.IChangeSink"/> registrations.</returns>
    public Aibou.Core.Reload.IChangeSink CreateSurfaceReloadSink(
        ShaderSurfaceReference surface,
        Func<GeneratedShaderModule> moduleFactory,
        Action<IReadOnlyList<string>>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(moduleFactory);
        return new SurfaceReloadChangeSink(this, surface, moduleFactory, onError);
    }

    /// <inheritdoc />
    public ShaderSurfaceDescriptor ResolveSurfaceDescriptor(ShaderSurfaceReference surface) =>
        _surfaceTemplates.TryGetValue(surface, out MaterialTemplate? template)
            ? template.Shader.SurfaceDescriptor
                ?? throw new InvalidOperationException($"Shader surface '{surface.SurfaceId:D}' has no generated descriptor.")
            : throw new InvalidOperationException(
                $"Shader surface '{surface.SurfaceId:D}' from contract '{surface.ContractAssetId:D}' is not registered.");

    private bool RejectSurfaceReload(string error, out IReadOnlyList<string> errors)
    {
        _shaderLibrary.Pipelines.RecordReloadError(error);
        errors = [error];
        return false;
    }

    private void RestoreSurfaceSources((string Path, bool HadSource, string? Source)[] previousSources)
    {
        foreach ((string path, bool hadSource, string? source) in previousSources)
        {
            if (hadSource && source is not null)
            {
                _shaderLibrary.InMemorySources.SetSource(path, source);
            }
            else
            {
                _shaderLibrary.InMemorySources.RemoveSource(path);
            }
        }
    }

    private static bool IsCompatibleSurfaceReload(
        ShaderAsset current,
        ShaderSurfaceComposition replacement,
        IReadOnlyList<string> replacementSourcePaths,
        out string error)
    {
        ShaderSurfaceDescriptor? descriptor = current.SurfaceDescriptor;
        if (current.SurfaceReference != replacement.Surface || descriptor is null)
        {
            error = "AIBOU_SURFACE_IDENTITY_INCOMPATIBLE: the registered shader does not own the requested stable surface identity.";
            return false;
        }

        if (!string.Equals(current.Name, replacement.Name, StringComparison.Ordinal) ||
            descriptor.Family != replacement.Descriptor.Family ||
            !string.Equals(current.SurfacePath, replacement.SurfacePath, StringComparison.Ordinal) ||
            !string.Equals(current.SurfaceModulePath, replacement.SurfaceModulePath, StringComparison.Ordinal))
        {
            error = "AIBOU_SURFACE_PROVIDER_INCOMPATIBLE: surface name, family, or generated provider path changed.";
            return false;
        }

        if (current.HasEvaluator != replacement.Descriptor.HasEvaluator ||
            current.MaxDisplacement != replacement.Descriptor.MaxDisplacement ||
            current.HasCoverage != replacement.Descriptor.HasCoverage ||
            current.HasLightEvaluator != replacement.Descriptor.HasLightEvaluator ||
            current.HasSurfaceLighting != replacement.Descriptor.HasSurfaceLighting ||
            descriptor.UsesCustom0Texture != replacement.Descriptor.UsesCustom0Texture)
        {
            error = "AIBOU_SURFACE_PROVIDER_INCOMPATIBLE: evaluator, displacement, coverage, or light-provider flags changed.";
            return false;
        }

        if (!string.Equals(descriptor.AssetId, replacement.Descriptor.AssetId, StringComparison.Ordinal) ||
            !string.Equals(descriptor.Name, replacement.Descriptor.Name, StringComparison.Ordinal) ||
            !SameIdentifiers(descriptor.ProgramIds, replacement.Descriptor.ProgramIds) ||
            !SameIdentifiers(current.SurfaceProgramEntryIds, replacement.ProgramEntryIds) ||
            !SameSurfacePasses(descriptor.Passes, replacement.Descriptor.Passes) ||
            !SamePaths(current.SurfaceSourcePaths, replacementSourcePaths))
        {
            error = "AIBOU_SURFACE_PROVIDER_INCOMPATIBLE: surface pass identities or generated provider paths changed.";
            return false;
        }

        if (descriptor.LayoutVersion != replacement.Descriptor.LayoutVersion ||
            !SameSurfaceParameterLayout(descriptor.Parameters, replacement.Descriptor.Parameters))
        {
            error = "AIBOU_SURFACE_LAYOUT_INCOMPATIBLE: layout version, parameter names, rows, or types changed; migrate materials and register a new surface layout.";
            return false;
        }

        if (!SameResources(current.SurfaceResources, replacement.Resources))
        {
            error = "AIBOU_SURFACE_BINDINGS_INCOMPATIBLE: generated resource bindings changed.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool SameSurfacePasses(
        IReadOnlyList<ShaderSurfacePassDescriptor> current,
        IReadOnlyList<ShaderSurfacePassDescriptor> replacement)
    {
        if (current.Count != replacement.Count)
        {
            return false;
        }

        foreach (ShaderSurfacePassDescriptor pass in current)
        {
            bool found = false;
            foreach (ShaderSurfacePassDescriptor candidate in replacement)
            {
                if (candidate.Pass == pass.Pass)
                {
                    found = string.Equals(pass.ProgramId, candidate.ProgramId, StringComparison.Ordinal) &&
                        string.Equals(pass.LogicalPath, candidate.LogicalPath, StringComparison.Ordinal);
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameSurfaceParameterLayout(
        IReadOnlyList<ShaderSurfaceParameterDescriptor> current,
        IReadOnlyList<ShaderSurfaceParameterDescriptor> replacement)
    {
        if (current.Count != replacement.Count)
        {
            return false;
        }

        foreach (ShaderSurfaceParameterDescriptor parameter in current)
        {
            bool found = false;
            foreach (ShaderSurfaceParameterDescriptor candidate in replacement)
            {
                if (string.Equals(parameter.Name, candidate.Name, StringComparison.OrdinalIgnoreCase))
                {
                    found = parameter.Row == candidate.Row && parameter.IsVector == candidate.IsVector;
                    found &= float.IsFinite(candidate.X) &&
                        float.IsFinite(candidate.Y) &&
                        float.IsFinite(candidate.Z) &&
                        float.IsFinite(candidate.W);
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameIdentifiers(IReadOnlyList<string> current, IReadOnlyList<string> replacement)
    {
        if (current.Count != replacement.Count)
        {
            return false;
        }

        foreach (string id in current)
        {
            bool found = false;
            foreach (string candidate in replacement)
            {
                if (string.Equals(id, candidate, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SamePaths(string[] current, IReadOnlyList<string> replacement)
    {
        if (current.Length != replacement.Count)
        {
            return false;
        }

        foreach (string path in current)
        {
            bool found = false;
            foreach (string candidate in replacement)
            {
                if (string.Equals(path, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameResources(
        IReadOnlyList<ShaderResourceDescriptor> current,
        IReadOnlyList<ShaderResourceDescriptor> replacement)
    {
        if (current.Count != replacement.Count)
        {
            return false;
        }

        foreach (ShaderResourceDescriptor resource in current)
        {
            ShaderResourceDescriptor? match = null;
            foreach (ShaderResourceDescriptor candidate in replacement)
            {
                if (string.Equals(resource.AssetId, candidate.AssetId, StringComparison.Ordinal))
                {
                    match = candidate;
                    break;
                }
            }

            if (match is null ||
                resource.Kind != match.Kind ||
                resource.Access != match.Access ||
                !string.Equals(resource.Type, match.Type, StringComparison.Ordinal) ||
                resource.Group != match.Group ||
                resource.Binding != match.Binding ||
                resource.ArrayLength != match.ArrayLength ||
                resource.Visibility != match.Visibility ||
                !string.Equals(resource.Format, match.Format, StringComparison.Ordinal) ||
                resource.Register != match.Register ||
                resource.Space != match.Space ||
                resource.ByteSize != match.ByteSize ||
                resource.SampleType != match.SampleType ||
                resource.SamplerType != match.SamplerType ||
                !string.Equals(resource.LayoutFingerprint, match.LayoutFingerprint, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private void UpdateCachedSurfaceInstanceDefaults(
        MaterialTemplate template,
        MaterialCustomArray nextDefaults)
    {
        foreach (CachedInstance cached in _instances.Values)
        {
            MaterialInstance instance = cached.Instance;
            if (!ReferenceEquals(instance.Template, template))
            {
                continue;
            }

            bool changed = false;
            uint overrides = instance.CustomOverrideMask;
            for (int row = 0; row < 4; row++)
            {
                Vector4 current = instance.CustomData[row];
                Vector4 next = nextDefaults[row];
                int offset = row * 4;
                if ((overrides & (1u << offset)) == 0u && current.X != next.X)
                {
                    current.X = next.X;
                    changed = true;
                }

                if ((overrides & (1u << (offset + 1))) == 0u && current.Y != next.Y)
                {
                    current.Y = next.Y;
                    changed = true;
                }

                if ((overrides & (1u << (offset + 2))) == 0u && current.Z != next.Z)
                {
                    current.Z = next.Z;
                    changed = true;
                }

                if ((overrides & (1u << (offset + 3))) == 0u && current.W != next.W)
                {
                    current.W = next.W;
                    changed = true;
                }

                instance.CustomData[row] = current;
            }

            if (changed)
            {
                instance.BumpVersion();
            }
        }
    }
}
