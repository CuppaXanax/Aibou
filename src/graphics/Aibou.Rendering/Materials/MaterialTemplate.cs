using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Rendering.Shaders;
using Aibou.RHI.Materials;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Defines a reusable material template binding a <see cref="ShaderAsset"/>, parameter schema, defaults, and supported features.
/// </summary>
public sealed class MaterialTemplate
{
    private readonly Dictionary<string, MaterialParamId> _params = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MaterialTextureSlot> _textureSlots = new(StringComparer.OrdinalIgnoreCase);
    private MaterialCustomArray _defaultCustomData;
    private uint _usedCustomScalars;
    private uint _surfaceRows;
    private uint _surfaceVectorRows;

    /// <summary>
    /// Gets the unique template name (for example <c>Aibou/Standard</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the backing shader asset compiled for this template.
    /// </summary>
    public ShaderAsset Shader { get; }

    /// <summary>Gets the rendering domain of the backing shader asset.</summary>
    public MaterialDomain Domain { get; }

    /// <summary>
    /// Gets the shading model identifier associated with this template.
    /// </summary>
    public ShadingModelId ShadingModel { get; }

    /// <summary>
    /// Gets the bitmask of shader features supported by this template.
    /// </summary>
    public ShaderFeatureFlags SupportedFeatures { get; }

    /// <summary>
    /// Gets the default GPU parameter values for instances created from this template.
    /// </summary>
    public MaterialGpuParams DefaultParams { get; }

    /// <summary>Gets the stable surface reference used to create this template, if one was supplied.</summary>
    public ShaderSurfaceReference? Surface { get; private init; }

    /// <summary>Gets the version of the typed surface parameter layout, or 1 for templates without a typed surface.</summary>
    public int SurfaceLayoutVersion { get; private set; } = 1;

    /// <summary>
    /// Gets the default custom parameter values for instances created from this template. Parameters declared by the
    /// <see cref="ShaderAsset.Graph"/> of <see cref="Shader"/> or by the typed surface layout are initialized to their declared defaults.
    /// </summary>
    /// <remarks>
    /// Numeric graph parameters resolve through <see cref="TryGetParameterId"/> and take precedence over built-in parameters
    /// with the same name.
    /// </remarks>
    public MaterialCustomArray DefaultCustomData => _defaultCustomData;

    /// <summary>
    /// Initializes a new <see cref="MaterialTemplate"/>.
    /// </summary>
    /// <param name="name">The unique template name.</param>
    /// <param name="shader">The backing shader asset.</param>
    /// <param name="shadingModel">The shading model identifier.</param>
    /// <param name="defaultParams">Optional default GPU parameters; defaults to <see cref="MaterialGpuParams.CreateDefault"/>.</param>
    public MaterialTemplate(
        string name,
        ShaderAsset shader,
        ShadingModelId shadingModel,
        MaterialGpuParams? defaultParams = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(shader);

        Name = name;
        Shader = shader;
        Domain = shader.Graph?.Domain ?? MaterialDomain.Surface;
        ShadingModel = shadingModel;
        SupportedFeatures = shader.SupportedFeatures;
        DefaultParams = defaultParams ?? MaterialGpuParams.CreateDefault();

        RegisterBuiltInParams();
        if (shader.Graph is not null)
        {
            RegisterGraphParams(shader.Graph);
        }
    }

    private MaterialTemplate(MaterialTemplate source, ShaderAsset shader)
    {
        Name = source.Name;
        Shader = shader;
        Domain = source.Domain;
        ShadingModel = source.ShadingModel;
        SupportedFeatures = source.SupportedFeatures;
        DefaultParams = source.DefaultParams;
        Surface = source.Surface;
        SurfaceLayoutVersion = source.SurfaceLayoutVersion;
        _defaultCustomData = source._defaultCustomData;
        _usedCustomScalars = source._usedCustomScalars;
        _surfaceRows = source._surfaceRows;
        _surfaceVectorRows = source._surfaceVectorRows;
        foreach (KeyValuePair<string, MaterialParamId> parameter in source._params)
        {
            _params[parameter.Key] = parameter.Value;
        }

        foreach (KeyValuePair<string, MaterialTextureSlot> slot in source._textureSlots)
        {
            _textureSlots[slot.Key] = slot.Value;
        }
    }

    /// <summary>Creates a material template by resolving a typed surface reference through the supplied catalog.</summary>
    public static MaterialTemplate From(ShaderSurfaceReference surface, IShaderSurfaceResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        if (surface.ContractAssetId == Guid.Empty || surface.SurfaceId == Guid.Empty)
        {
            throw new ArgumentException("A typed surface reference must have non-empty stable IDs.", nameof(surface));
        }

        ShaderAsset shader = resolver.ResolveSurface(surface)
            ?? throw new InvalidOperationException($"The surface reference '{surface.SurfaceId:D}' could not be resolved.");
        ShaderSurfaceDescriptor descriptor = resolver.ResolveSurfaceDescriptor(surface)
            ?? throw new InvalidOperationException($"The surface descriptor '{surface.SurfaceId:D}' could not be resolved.");
        if (descriptor.LayoutVersion < 1)
        {
            throw new InvalidDataException(
                $"Shader surface '{descriptor.Name}' declares invalid layout version {descriptor.LayoutVersion}.");
        }

        var template = new MaterialTemplate(shader.Name, shader, shader.DefaultShadingModel)
        {
            Surface = surface,
            SurfaceLayoutVersion = descriptor.LayoutVersion
        };
        template.RegisterSurfaceParams(descriptor.Parameters);
        return template;
    }

    /// <summary>
    /// Returns a template whose pass is backed by a generated typed program composition.
    /// </summary>
    public MaterialTemplate WithPass(
        ShaderPassId pass,
        GeneratedShaderModule module,
        ShaderProgramReference program)
    {
        ShaderAsset shader = Shader.CloneWithPass(
            pass,
            ShaderProgramContractResolver.CreatePassSource(module, program),
            program);
        return new MaterialTemplate(this, shader);
    }

    /// <summary>Returns a template whose declared surface-family pass is backed by its generated override program.</summary>
    public MaterialTemplate WithPass(ShaderSurfacePassReference pass, GeneratedShaderModule module)
    {
        if (Surface is { } surface && surface != pass.Surface)
        {
            throw new InvalidOperationException(
                $"Surface pass override '{pass.Pass}' belongs to surface '{pass.Surface.SurfaceId:D}', not template surface '{surface.SurfaceId:D}'.");
        }

        ShaderPassId renderingPass = pass.Pass switch
        {
            ShaderSurfacePass.ForwardMain => ShaderPassId.ForwardMain,
            ShaderSurfacePass.Transparent => ShaderPassId.Transparent,
            ShaderSurfacePass.ShadowCaster => ShaderPassId.ShadowCaster,
            ShaderSurfacePass.RsmCaster => ShaderPassId.RsmCaster,
            ShaderSurfacePass.MeshletForward => ShaderPassId.MeshletForward,
            ShaderSurfacePass.Outline => ShaderPassId.Outline,
            ShaderSurfacePass.DepthPrePass => ShaderPassId.DepthPrePass,
            _ => throw new ArgumentOutOfRangeException(nameof(pass), "The surface pass is not supported by the rendering API.")
        };

        ShaderPassSource source = ShaderProgramContractResolver.CreatePassSource(module, pass);
        ShaderAsset shader = Shader.CloneWithPass(renderingPass, source, pass.Program);
        return new MaterialTemplate(this, shader);
    }

    internal MaterialCustomArray UpdateSurfaceMetadata(ShaderSurfaceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (Surface is null || descriptor.LayoutVersion < 1)
        {
            throw new InvalidOperationException("Only a typed surface template can update valid surface metadata.");
        }

        uint rows = 0;
        uint vectorRows = 0;
        foreach (ShaderSurfaceParameterDescriptor parameter in descriptor.Parameters)
        {
            if (parameter.Row is < 0 or > 3)
            {
                throw new InvalidDataException(
                    $"Shader surface parameter '{parameter.Name}' has invalid custom row {parameter.Row}.");
            }

            rows |= 1u << parameter.Row;
            if (parameter.IsVector)
            {
                vectorRows |= 1u << parameter.Row;
            }
        }

        if (rows != _surfaceRows || vectorRows != _surfaceVectorRows)
        {
            throw new InvalidOperationException(
                $"Shader surface '{descriptor.Name}' changed its custom parameter layout; register a new layout-compatible template.");
        }

        MaterialCustomArray previous = _defaultCustomData;
        foreach (ShaderSurfaceParameterDescriptor parameter in descriptor.Parameters)
        {
            if (parameter.IsVector)
            {
                _defaultCustomData[parameter.Row] = new Vector4(parameter.X, parameter.Y, parameter.Z, parameter.W);
            }
            else
            {
                Vector4 row = _defaultCustomData[parameter.Row];
                row.X = parameter.X;
                _defaultCustomData[parameter.Row] = row;
            }
        }

        SurfaceLayoutVersion = descriptor.LayoutVersion;
        return previous;
    }

    private void RegisterGraphParams(ShaderGraph graph)
    {
        foreach (ShaderGraphParameter parameter in graph.Parameters)
        {
            if (parameter.TextureSlot is { } slot)
            {
                _textureSlots[parameter.Name] = slot;
                continue;
            }

            // Graph parameters take precedence over built-in parameters with the same name.
            int offset = parameter.CustomOffset;
            ref float defaults = ref Unsafe.As<MaterialCustomArray, float>(ref _defaultCustomData);
            if (parameter.ValueType == ShaderValueType.Float)
            {
                _params[parameter.Name] = new MaterialParamId(offset, offset * sizeof(float), MaterialParamKind.CustomScalar);
                Unsafe.Add(ref defaults, offset) = parameter.DefaultValue.X;
                _usedCustomScalars |= 1u << offset;
            }
            else
            {
                _params[parameter.Name] = new MaterialParamId(offset / 4, offset * sizeof(float), MaterialParamKind.CustomVector);
                Unsafe.WriteUnaligned(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref defaults, offset)), parameter.DefaultValue);
                _usedCustomScalars |= 0xFu << offset;
            }
        }
    }

    private void RegisterSurfaceParams(IReadOnlyList<ShaderSurfaceParameterDescriptor> parameters)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        uint usedRows = 0;
        foreach (ShaderSurfaceParameterDescriptor parameter in parameters)
        {
            bool reservedName = ShaderSurfaceParameterRules.IsReservedName(parameter.Name);
            if (string.IsNullOrWhiteSpace(parameter.Name) ||
                parameter.Row is < 0 or > 3 ||
                reservedName ||
                !names.Add(parameter.Name) ||
                (usedRows & (1u << parameter.Row)) != 0 ||
                !float.IsFinite(parameter.X) ||
                !float.IsFinite(parameter.Y) ||
                !float.IsFinite(parameter.Z) ||
                !float.IsFinite(parameter.W))
            {
                if (reservedName)
                {
                    throw new InvalidDataException(
                        $"Shader surface parameter '{parameter.Name}' collides with a reserved built-in material parameter. Rename it to a surface-specific name such as 'surface{parameter.Name}'.");
                }

                throw new InvalidDataException(
                    $"Shader surface parameter '{parameter.Name}' has an invalid name, row, or default value.");
            }

            usedRows |= 1u << parameter.Row;
            _surfaceRows |= 1u << parameter.Row;
            if (parameter.IsVector)
            {
                _surfaceVectorRows |= 1u << parameter.Row;
                _defaultCustomData[parameter.Row] = new Vector4(parameter.X, parameter.Y, parameter.Z, parameter.W);
                _params[parameter.Name] = new MaterialParamId(
                    parameter.Row,
                    parameter.Row * 4 * sizeof(float),
                    MaterialParamKind.CustomVector);
                _usedCustomScalars |= 0xFu << (parameter.Row * 4);
            }
            else
            {
                Vector4 row = _defaultCustomData[parameter.Row];
                row.X = parameter.X;
                _defaultCustomData[parameter.Row] = row;
                int scalarOffset = parameter.Row * 4;
                _params[parameter.Name] = new MaterialParamId(
                    scalarOffset,
                    scalarOffset * sizeof(float),
                    MaterialParamKind.CustomScalar);
                _usedCustomScalars |= 1u << scalarOffset;
            }
        }
    }

    private void RegisterBuiltInParams()
    {
        // Vector4 / Color slots inside MaterialGpuParams
        _params["baseColor"] = new MaterialParamId(0, 0, MaterialParamKind.Color);
        _params["emissive"] = new MaterialParamId(1, 16, MaterialParamKind.Color);
        _params["emissiveCutoff"] = new MaterialParamId(1, 16, MaterialParamKind.Color);
        _params["shadeColor"] = new MaterialParamId(4, 64, MaterialParamKind.Color);
        _params["rimColor"] = new MaterialParamId(5, 80, MaterialParamKind.Color);

        // Scalar slots inside MaterialGpuParams
        _params["alphaCutoff"] = new MaterialParamId(10, 28, MaterialParamKind.Scalar);
        _params["metallic"] = new MaterialParamId(11, 32, MaterialParamKind.Scalar);
        _params["roughness"] = new MaterialParamId(12, 36, MaterialParamKind.Scalar);
        _params["normalScale"] = new MaterialParamId(13, 40, MaterialParamKind.Scalar);
        _params["occlusionStrength"] = new MaterialParamId(14, 44, MaterialParamKind.Scalar);
        _params["shadeShift"] = new MaterialParamId(15, 48, MaterialParamKind.Scalar);
        _params["toony"] = new MaterialParamId(16, 52, MaterialParamKind.Scalar);
        _params["rimPower"] = new MaterialParamId(17, 56, MaterialParamKind.Scalar);
        _params["outlineWidth"] = new MaterialParamId(18, 60, MaterialParamKind.Scalar);
        _params["custom0"] = new MaterialParamId(19, 76, MaterialParamKind.Scalar);
        _params["custom1"] = new MaterialParamId(20, 92, MaterialParamKind.Scalar);
    }

    /// <summary>
    /// Registers a named custom scalar mapped to <c>FrameConstants.MaterialCustom[0..3]</c> (up to 16 scalars).
    /// </summary>
    /// <param name="name">The custom scalar name.</param>
    /// <returns>The resolved <see cref="MaterialParamId"/>.</returns>
    public MaterialParamId RegisterCustomScalar(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_params.TryGetValue(name, out var existing))
        {
            return existing;
        }

        if (_usedCustomScalars == 0xFFFFu)
        {
            throw new InvalidOperationException($"MaterialTemplate '{Name}' exceeded maximum of 16 custom scalar slots.");
        }

        int slot = BitOperations.TrailingZeroCount(~_usedCustomScalars);
        _usedCustomScalars |= 1u << slot;
        var id = new MaterialParamId(slot, slot * sizeof(float), MaterialParamKind.CustomScalar);
        _params[name] = id;
        return id;
    }

    /// <summary>
    /// Resolves the material texture slot bound by a texture parameter of the shader graph.
    /// </summary>
    /// <param name="name">The texture parameter name.</param>
    /// <param name="slot">Receives the material texture slot when found.</param>
    /// <returns><see langword="true"/> if the shader graph declares a texture parameter named <paramref name="name"/>; otherwise <see langword="false"/>.</returns>
    public bool TryGetTextureSlot(string name, out MaterialTextureSlot slot)
    {
        if (string.IsNullOrEmpty(name))
        {
            slot = default;
            return false;
        }
        return _textureSlots.TryGetValue(name, out slot);
    }

    /// <summary>
    /// Resolves a parameter name to an allocation-free <see cref="MaterialParamId"/> handle.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="id">Receives the parameter identifier when found.</param>
    /// <returns><see langword="true"/> if the parameter exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetParameterId(string name, out MaterialParamId id)
    {
        if (string.IsNullOrEmpty(name))
        {
            id = MaterialParamId.Invalid;
            return false;
        }
        return _params.TryGetValue(name, out id);
    }
}
