using Aibou.Rendering.Shaders;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Defines a reusable material template binding a <see cref="ShaderAsset"/>, parameter schema, defaults, and supported features.
/// </summary>
public sealed class MaterialTemplate
{
    private readonly Dictionary<string, MaterialParamId> _params = new(StringComparer.OrdinalIgnoreCase);
    private int _nextCustomSlot;

    /// <summary>
    /// Gets the unique template name (for example <c>Aibou/Standard</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the backing shader asset compiled for this template.
    /// </summary>
    public ShaderAsset Shader { get; }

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
        ShadingModel = shadingModel;
        SupportedFeatures = shader.SupportedFeatures;
        DefaultParams = defaultParams ?? MaterialGpuParams.CreateDefault();

        RegisterBuiltInParams();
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
            return existing;

        if (_nextCustomSlot >= 16)
            throw new InvalidOperationException($"MaterialTemplate '{Name}' exceeded maximum of 16 custom scalar slots.");

        int slot = _nextCustomSlot++;
        var id = new MaterialParamId(slot, slot * sizeof(float), MaterialParamKind.CustomScalar);
        _params[name] = id;
        return id;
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
