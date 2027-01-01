#pragma warning disable CS1591 // Contract property names and codec serialization document this schema's fields.
#pragma warning disable AIBOU002 // Linked generator and runtime builds share the schema definitions in one source unit.

using System;
using System.Collections.Generic;
using System.Linq;
using Aibou.Shaders;

namespace Aibou.Shaders.Contracts;

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderContractKind
{
    Program = 0,
    Library = 1,
    Template = 2,
    Include = 3,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderContractStage
{
    Vertex = 0,
    Pixel = 1,
    Compute = 2,
    Mesh = 3,
    Amplification = 4,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderProgramKind
{
    Graphics = 0,
    Compute = 1,
    RayTracing = 2,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderResourceKind
{
    ConstantBuffer = 0,
    UniformBuffer = 1,
    StorageBuffer = 2,
    Texture = 3,
    StorageTexture = 4,
    Sampler = 5,
    AccelerationStructure = 6,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderResourceAccess
{
    ReadOnly = 0,
    WriteOnly = 1,
    ReadWrite = 2,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderResourceSampleType
{
    None = 0,
    Float = 1,
    UnfilterableFloat = 2,
    Depth = 3,
    Sint = 4,
    Uint = 5,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderResourceSamplerType
{
    None = 0,
    Filtering = 1,
    NonFiltering = 2,
    Comparison = 3,
}

[Flags]
#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderContractStageMask
{
    None = 0,
    Vertex = 1 << ShaderContractStage.Vertex,
    Pixel = 1 << ShaderContractStage.Pixel,
    Compute = 1 << ShaderContractStage.Compute,
    Mesh = 1 << ShaderContractStage.Mesh,
    Amplification = 1 << ShaderContractStage.Amplification,
    All = Vertex | Pixel | Compute | Mesh | Amplification,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderDependencyKind
{
    Module = 0,
    Include = 1,
    SystemInclude = 2,
    VirtualInclude = 3,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
enum ShaderVariantDomainKind
{
    Feature = 0,
    Quality = 1,
    Backend = 2,
    Capability = 3,
    Mesh = 4,
    Pass = 5,
    User = 6,
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderContract
{
    public const int CurrentSchemaVersion = 5;

    public ShaderContract(
        string assetId,
        string name,
        ShaderContractKind kind,
        IReadOnlyList<ShaderContractEntry>? entries = null,
        IReadOnlyList<ShaderResourceDescriptor>? resources = null,
        IReadOnlyList<ShaderDependency>? dependencies = null,
        IReadOnlyList<ShaderVariantDomain>? variantDomains = null,
        IReadOnlyList<ShaderProgramDescriptor>? programs = null,
        IReadOnlyList<ShaderSurfaceDescriptor>? surfaces = null,
        string? logicalPath = null,
        ShaderCompatibility? compatibility = null,
        int schemaVersion = CurrentSchemaVersion,
        uint requiredFeatures = 0)
    {
        AssetId = RequireText(assetId, nameof(assetId));
        Name = RequireText(name, nameof(name));
        Kind = kind;
        Entries = Copy(entries);
        Resources = Copy(resources);
        Dependencies = Copy(dependencies);
        VariantDomains = Copy(variantDomains);
        Programs = Copy(programs);
        Surfaces = Copy(surfaces);
        LogicalPath = logicalPath;
        Compatibility = compatibility ?? new ShaderCompatibility();
        SchemaVersion = schemaVersion;
        RequiredFeatures = requiredFeatures;
    }

    public int SchemaVersion { get; }
    public string AssetId { get; }
    public string Name { get; }
    public string? LogicalPath { get; }
    public ShaderContractKind Kind { get; }
    public IReadOnlyList<ShaderContractEntry> Entries { get; }
    public IReadOnlyList<ShaderResourceDescriptor> Resources { get; }
    public IReadOnlyList<ShaderDependency> Dependencies { get; }
    public IReadOnlyList<ShaderVariantDomain> VariantDomains { get; }
    public IReadOnlyList<ShaderProgramDescriptor> Programs { get; }
    public IReadOnlyList<ShaderSurfaceDescriptor> Surfaces { get; }
    public ShaderCompatibility Compatibility { get; }
    public uint RequiredFeatures { get; }

    public ShaderContractEntry? FindEntry(string assetId) =>
        Entries.FirstOrDefault(entry => string.Equals(entry.AssetId, assetId, StringComparison.Ordinal));

    public ShaderContractEntry? FindEntry(Guid assetId) => FindEntry(assetId.ToString("D"));

    public ShaderProgramDescriptor? FindProgram(string assetId) =>
        Programs.FirstOrDefault(program => string.Equals(program.AssetId, assetId, StringComparison.Ordinal));

    public ShaderProgramDescriptor? FindProgram(Guid assetId) => FindProgram(assetId.ToString("D"));

    public ShaderSurfaceDescriptor? FindSurface(string assetId) =>
        Surfaces.FirstOrDefault(surface => string.Equals(surface.AssetId, assetId, StringComparison.Ordinal));

    public ShaderSurfaceDescriptor? FindSurface(Guid assetId) => FindSurface(assetId.ToString("D"));

    private static string RequireText(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value cannot be null, empty, or whitespace.", parameterName);
        }

        return value;
    }

    private static IReadOnlyList<T> Copy<T>(IReadOnlyList<T>? source) =>
        source is null ? Array.Empty<T>() : Array.AsReadOnly(source.ToArray());
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderContractEntry
{
    public ShaderContractEntry(
        string assetId,
        string name,
        ShaderContractStage stage,
        ShaderStageSignature signature,
        uint requiredFeatures = 0,
        int threadGroupSizeX = 0,
        int threadGroupSizeY = 0,
        int threadGroupSizeZ = 0,
        IReadOnlyList<string>? resourceIds = null,
        IReadOnlyList<string>? dependencyIds = null,
        string? fallbackEntryId = null)
    {
        AssetId = assetId ?? throw new ArgumentNullException(nameof(assetId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Stage = stage;
        Signature = signature ?? throw new ArgumentNullException(nameof(signature));
        RequiredFeatures = requiredFeatures;
        ThreadGroupSizeX = threadGroupSizeX;
        ThreadGroupSizeY = threadGroupSizeY;
        ThreadGroupSizeZ = threadGroupSizeZ;
        ResourceIds = Copy(resourceIds);
        DependencyIds = Copy(dependencyIds);
        FallbackEntryId = fallbackEntryId;
    }

    public string AssetId { get; }
    public string Name { get; }
    public ShaderContractStage Stage { get; }
    public ShaderStageSignature Signature { get; }
    public uint RequiredFeatures { get; }
    public int ThreadGroupSizeX { get; }
    public int ThreadGroupSizeY { get; }
    public int ThreadGroupSizeZ { get; }
    public IReadOnlyList<string> ResourceIds { get; }
    public IReadOnlyList<string> DependencyIds { get; }
    public string? FallbackEntryId { get; }

    private static IReadOnlyList<string> Copy(IReadOnlyList<string>? source) =>
        source is null ? Array.Empty<string>() : Array.AsReadOnly(source.ToArray());
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderStageSignature
{
    public ShaderStageSignature(
        IReadOnlyList<ShaderInterfaceVariable>? inputs = null,
        IReadOnlyList<ShaderInterfaceVariable>? outputs = null)
    {
        Inputs = inputs is null ? Array.Empty<ShaderInterfaceVariable>() : Array.AsReadOnly(inputs.ToArray());
        Outputs = outputs is null ? Array.Empty<ShaderInterfaceVariable>() : Array.AsReadOnly(outputs.ToArray());
    }

    public IReadOnlyList<ShaderInterfaceVariable> Inputs { get; }
    public IReadOnlyList<ShaderInterfaceVariable> Outputs { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderInterfaceVariable
{
    public ShaderInterfaceVariable(
        string name,
        string semantic,
        string type,
        int location = -1,
        string interpolation = "Perspective",
        string? systemValue = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Semantic = semantic ?? throw new ArgumentNullException(nameof(semantic));
        Type = type ?? throw new ArgumentNullException(nameof(type));
        Location = location;
        Interpolation = interpolation ?? throw new ArgumentNullException(nameof(interpolation));
        SystemValue = systemValue;
    }

    public string Name { get; }
    public string Semantic { get; }
    public string Type { get; }
    public int Location { get; }
    public string Interpolation { get; }
    public string? SystemValue { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderResourceDescriptor
{
    public ShaderResourceDescriptor(
        string assetId,
        string name,
        ShaderResourceKind kind,
        ShaderResourceAccess access,
        string type,
        uint group = 0,
        uint binding = 0,
        int arrayLength = 1,
        ShaderContractStageMask visibility = ShaderContractStageMask.All,
        string? format = null,
        bool hasDynamicOffset = false,
        uint register = 0,
        uint space = 0,
        uint byteSize = 0,
        ShaderResourceSampleType sampleType = ShaderResourceSampleType.None,
        ShaderResourceSamplerType samplerType = ShaderResourceSamplerType.None,
        string? layoutFingerprint = null)
    {
        AssetId = assetId ?? throw new ArgumentNullException(nameof(assetId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Kind = kind;
        Access = access;
        Type = type ?? throw new ArgumentNullException(nameof(type));
        Group = group;
        Binding = binding;
        ArrayLength = arrayLength;
        Visibility = visibility;
        Format = format;
        HasDynamicOffset = hasDynamicOffset;
        Register = register;
        Space = space;
        ByteSize = byteSize;
        SampleType = sampleType;
        SamplerType = samplerType;
        LayoutFingerprint = layoutFingerprint;
    }

    public string AssetId { get; }
    public string Name { get; }
    public ShaderResourceKind Kind { get; }
    public ShaderResourceAccess Access { get; }
    public string Type { get; }
    public uint Group { get; }
    public uint Binding { get; }
    public int ArrayLength { get; }
    public ShaderContractStageMask Visibility { get; }
    public string? Format { get; }
    public bool HasDynamicOffset { get; }
    public uint Register { get; }
    public uint Space { get; }
    public uint ByteSize { get; }
    public ShaderResourceSampleType SampleType { get; }
    public ShaderResourceSamplerType SamplerType { get; }
    public string? LayoutFingerprint { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderDependency
{
    public ShaderDependency(
        string name,
        ShaderDependencyKind kind,
        string? assetId = null,
        string? logicalPath = null,
        bool isSystem = false)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Kind = kind;
        AssetId = assetId;
        LogicalPath = logicalPath;
        IsSystem = isSystem;
    }

    public string? AssetId { get; }
    public string Name { get; }
    public ShaderDependencyKind Kind { get; }
    public string? LogicalPath { get; }
    public bool IsSystem { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderVariantDomain
{
    public ShaderVariantDomain(
        string assetId,
        string name,
        ShaderVariantDomainKind kind,
        IReadOnlyList<string>? values = null,
        bool isFinite = true)
    {
        AssetId = assetId ?? throw new ArgumentNullException(nameof(assetId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Kind = kind;
        Values = values is null ? Array.Empty<string>() : Array.AsReadOnly(values.ToArray());
        IsFinite = isFinite;
    }

    public string AssetId { get; }
    public string Name { get; }
    public ShaderVariantDomainKind Kind { get; }
    public IReadOnlyList<string> Values { get; }
    public bool IsFinite { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderProgramDescriptor
{
    public ShaderProgramDescriptor(
        string assetId,
        string name,
        ShaderProgramKind kind,
        IReadOnlyList<string>? entryIds = null,
        uint requiredFeatures = 0)
    {
        AssetId = assetId ?? throw new ArgumentNullException(nameof(assetId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Kind = kind;
        EntryIds = entryIds is null ? Array.Empty<string>() : Array.AsReadOnly(entryIds.ToArray());
        RequiredFeatures = requiredFeatures;
    }

    public string AssetId { get; }
    public string Name { get; }
    public ShaderProgramKind Kind { get; }
    public IReadOnlyList<string> EntryIds { get; }
    public uint RequiredFeatures { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderSurfaceDescriptor
{
    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds = null,
        ShaderSurfaceFamily family = ShaderSurfaceFamily.None,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes = null)
        : this(assetId, name, programIds, family, passes, hasEvaluator: false, maxDisplacement: 0.0f, hasCoverage: false, hasLightEvaluator: false)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator)
        : this(assetId, name, programIds, family, passes, hasEvaluator, maxDisplacement: 0.0f, hasCoverage: false, hasLightEvaluator: false)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator,
        float maxDisplacement,
        bool hasCoverage,
        int layoutVersion,
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters)
        : this(assetId, name, programIds, family, passes, hasEvaluator, maxDisplacement, hasCoverage,
            hasLightEvaluator: false, layoutVersion: layoutVersion, parameters: parameters, usesCustom0Texture: false)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator,
        float maxDisplacement,
        bool hasCoverage)
        : this(assetId, name, programIds, family, passes, hasEvaluator, maxDisplacement, hasCoverage, hasLightEvaluator: false)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator,
        float maxDisplacement,
        bool hasCoverage,
        bool hasLightEvaluator = false)
        : this(assetId, name, programIds, family, passes, hasEvaluator, maxDisplacement, hasCoverage, hasLightEvaluator, 1, null)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator,
        float maxDisplacement,
        bool hasCoverage,
        bool hasLightEvaluator,
        int layoutVersion,
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters,
        bool usesCustom0Texture = false)
        : this(assetId, name, programIds, family, passes, hasEvaluator, maxDisplacement, hasCoverage,
            hasLightEvaluator, layoutVersion, parameters, usesCustom0Texture, hasSurfaceLighting: false)
    {
    }

    public ShaderSurfaceDescriptor(
        string assetId,
        string name,
        IReadOnlyList<string>? programIds,
        ShaderSurfaceFamily family,
        IReadOnlyList<ShaderSurfacePassDescriptor>? passes,
        bool hasEvaluator,
        float maxDisplacement,
        bool hasCoverage,
        bool hasLightEvaluator,
        int layoutVersion,
        IReadOnlyList<ShaderSurfaceParameterDescriptor>? parameters,
        bool usesCustom0Texture,
        bool hasSurfaceLighting)
    {
        AssetId = assetId ?? throw new ArgumentNullException(nameof(assetId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        ProgramIds = programIds is null ? Array.Empty<string>() : Array.AsReadOnly(programIds.ToArray());
        Family = family;
        Passes = passes is null ? Array.Empty<ShaderSurfacePassDescriptor>() : Array.AsReadOnly(passes.ToArray());
        HasEvaluator = hasEvaluator;
        MaxDisplacement = maxDisplacement;
        HasCoverage = hasCoverage;
        HasLightEvaluator = hasLightEvaluator;
        HasSurfaceLighting = hasSurfaceLighting;
        LayoutVersion = layoutVersion;
        Parameters = parameters is null ? Array.Empty<ShaderSurfaceParameterDescriptor>() : Array.AsReadOnly(parameters.ToArray());
        UsesCustom0Texture = usesCustom0Texture;
    }

    public string AssetId { get; }
    public string Name { get; }
    public IReadOnlyList<string> ProgramIds { get; }
    public ShaderSurfaceFamily Family { get; }
    public IReadOnlyList<ShaderSurfacePassDescriptor> Passes { get; }
    public bool HasEvaluator { get; }
    public float MaxDisplacement { get; }
    public bool HasCoverage { get; }
    public bool HasLightEvaluator { get; }
    public bool HasSurfaceLighting { get; }
    public int LayoutVersion { get; }
    public IReadOnlyList<ShaderSurfaceParameterDescriptor> Parameters { get; }
    public bool UsesCustom0Texture { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderSurfaceParameterDescriptor
{
    public ShaderSurfaceParameterDescriptor(
        string name,
        int row,
        bool isVector,
        float x,
        float y,
        float z,
        float w)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Row = row;
        IsVector = isVector;
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    public string Name { get; }
    public int Row { get; }
    public bool IsVector { get; }
    public float X { get; }
    public float Y { get; }
    public float Z { get; }
    public float W { get; }
}

#if NETSTANDARD2_0
internal
#else
public
#endif
static class ShaderSurfaceParameterRules
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "baseColor",
        "metallic",
        "roughness",
        "normalScale",
        "occlusionStrength",
        "emissive",
        "emissiveCutoff",
        "emissiveStrength",
        "shadeColor",
        "shadeShift",
        "toony",
        "rimColor",
        "rimPower",
        "outlineWidth",
        "outlineMinPixelWidth",
        "outlineColor",
        "normal",
        "metalRough",
        "occlusion",
        "ramp",
        "ilm",
        "sdfFace",
        "custom0",
        "custom1",
        "custom2",
        "custom3",
        "toonLighting",
        "toonUnlitExposure",
        "toonUnlitShade",
        "subsurfaceProfile",
        "subsurfaceColor",
        "subsurfaceStrength",
        "subsurfaceThickness",
        "subsurfaceWrap",
        "subsurfaceTransmission",
        "subsurfaceFocus",
        "subsurfaceDistortion",
        "subsurfaceDepth",
        "subsurfaceRadius",
    };

    /// <summary>Determines whether a name is reserved for a built-in material parameter or row.</summary>
    /// <param name="name">The proposed surface parameter name.</param>
    /// <returns><see langword="true"/> if the name is reserved; otherwise <see langword="false"/>.</returns>
    public static bool IsReservedName(string name) => ReservedNames.Contains(name);
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderSurfacePassDescriptor
{
    public ShaderSurfacePassDescriptor(ShaderSurfacePass pass, string programId, string? logicalPath = null)
    {
        Pass = pass;
        ProgramId = programId ?? throw new ArgumentNullException(nameof(programId));
        LogicalPath = logicalPath;
    }

    public ShaderSurfacePass Pass { get; }
    public string ProgramId { get; }
    public string? LogicalPath { get; }
}

internal static class ShaderSurfacePassRules
{
    public static bool IsCompatibleVertexLayout(IReadOnlyList<ShaderInterfaceVariable> inputs)
    {
        var semantics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locations = new HashSet<int>();
        foreach (ShaderInterfaceVariable input in inputs.Where(value => value.SystemValue is null))
        {
            if (!IsCompatibleVertexInput(input) ||
                !semantics.Add(input.Semantic) ||
                !locations.Add(input.Location))
            {
                return false;
            }
        }

        return semantics.Contains("POSITION0");
    }

    public static bool IsCompatibleVertexInput(ShaderInterfaceVariable input)
    {
        if (input.SystemValue is not null || !string.Equals(input.Interpolation, "Perspective", StringComparison.Ordinal))
        {
            return false;
        }

        (int Location, string Type) expected = input.Semantic.ToUpperInvariant() switch
        {
            "POSITION0" => (0, "Float3"),
            "NORMAL0" => (1, "Float3"),
            "TEXCOORD0" => (2, "Float2"),
            "TANGENT0" => (3, "Float4"),
            "BLENDINDICES0" => (4, "UInt4"),
            "BLENDWEIGHT0" => (5, "Float4"),
            "COLOR0" => (6, "Float4"),
            "TEXCOORD1" => (7, "Float2"),
            _ => (-1, string.Empty)
        };
        if (expected.Location < 0 || input.Location != expected.Location)
        {
            return false;
        }

        string shaderType = "global::Aibou.Shaders." + expected.Type;
        string scalarType = expected.Type switch
        {
            "Float2" => "float2",
            "Float3" => "float3",
            "Float4" => "float4",
            "UInt4" => "uint4",
            _ => string.Empty
        };
        return string.Equals(input.Type, shaderType, StringComparison.Ordinal) ||
               string.Equals(input.Type, scalarType, StringComparison.Ordinal);
    }

    public static int ExpectedColorAttachmentCount(ShaderSurfacePass pass) => pass switch
    {
        ShaderSurfacePass.ForwardMain or ShaderSurfacePass.Outline => 4,
        ShaderSurfacePass.RsmCaster => 3,
        ShaderSurfacePass.Transparent or ShaderSurfacePass.MeshletForward or ShaderSurfacePass.DepthPrePass => 1,
        ShaderSurfacePass.ShadowCaster => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(pass))
    };
}

#if NETSTANDARD2_0
internal
#else
public
#endif
sealed class ShaderCompatibility
{
    public ShaderCompatibility(
        int minimumReaderVersion = ShaderContract.CurrentSchemaVersion,
        int maximumReaderVersion = ShaderContract.CurrentSchemaVersion,
        string? minimumHlslProfile = null)
    {
        MinimumReaderVersion = minimumReaderVersion;
        MaximumReaderVersion = maximumReaderVersion;
        MinimumHlslProfile = minimumHlslProfile;
    }

    public int MinimumReaderVersion { get; }
    public int MaximumReaderVersion { get; }
    public string? MinimumHlslProfile { get; }
}

#if !NETSTANDARD2_0
/// <summary>Identifies one stable generated shader entry.</summary>
public readonly struct ShaderEntryReference : IEquatable<ShaderEntryReference>
{
    public ShaderEntryReference(Guid contractAssetId, Guid entryId, ShaderStageKind stage)
    {
        ContractAssetId = contractAssetId;
        EntryId = entryId;
        Stage = stage;
    }

    public Guid ContractAssetId { get; }
    public Guid EntryId { get; }
    public ShaderStageKind Stage { get; }
    public bool Equals(ShaderEntryReference other) =>
        ContractAssetId == other.ContractAssetId && EntryId == other.EntryId && Stage == other.Stage;
    public override bool Equals(object? obj) => obj is ShaderEntryReference other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(ContractAssetId, EntryId, Stage);
    public static bool operator ==(ShaderEntryReference left, ShaderEntryReference right) => left.Equals(right);
    public static bool operator !=(ShaderEntryReference left, ShaderEntryReference right) => !left.Equals(right);
}

/// <summary>Identifies one stable generated shader program composition.</summary>
public readonly struct ShaderProgramReference : IEquatable<ShaderProgramReference>
{
    public ShaderProgramReference(Guid contractAssetId, Guid programId)
    {
        ContractAssetId = contractAssetId;
        ProgramId = programId;
    }

    public Guid ContractAssetId { get; }
    public Guid ProgramId { get; }
    public bool Equals(ShaderProgramReference other) =>
        ContractAssetId == other.ContractAssetId && ProgramId == other.ProgramId;
    public override bool Equals(object? obj) => obj is ShaderProgramReference other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(ContractAssetId, ProgramId);
    public static bool operator ==(ShaderProgramReference left, ShaderProgramReference right) => left.Equals(right);
    public static bool operator !=(ShaderProgramReference left, ShaderProgramReference right) => !left.Equals(right);
}

/// <summary>Identifies one stable generated shader surface.</summary>
public readonly struct ShaderSurfaceReference : IEquatable<ShaderSurfaceReference>
{
    public ShaderSurfaceReference(Guid contractAssetId, Guid surfaceId)
    {
        ContractAssetId = contractAssetId;
        SurfaceId = surfaceId;
    }

    public Guid ContractAssetId { get; }
    public Guid SurfaceId { get; }
    public bool Equals(ShaderSurfaceReference other) =>
        ContractAssetId == other.ContractAssetId && SurfaceId == other.SurfaceId;
    public override bool Equals(object? obj) => obj is ShaderSurfaceReference other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(ContractAssetId, SurfaceId);
    public static bool operator ==(ShaderSurfaceReference left, ShaderSurfaceReference right) => left.Equals(right);
    public static bool operator !=(ShaderSurfaceReference left, ShaderSurfaceReference right) => !left.Equals(right);
}

/// <summary>Identifies one generated program override for a standard surface pass.</summary>
public readonly struct ShaderSurfacePassReference : IEquatable<ShaderSurfacePassReference>
{
    public ShaderSurfacePassReference(
        ShaderSurfaceReference surface,
        ShaderSurfacePass pass,
        ShaderProgramReference program)
    {
        Surface = surface;
        Pass = pass;
        Program = program;
    }

    public ShaderSurfaceReference Surface { get; }
    public ShaderSurfacePass Pass { get; }
    public ShaderProgramReference Program { get; }

    public bool Equals(ShaderSurfacePassReference other) =>
        Surface == other.Surface && Pass == other.Pass && Program == other.Program;
    public override bool Equals(object? obj) => obj is ShaderSurfacePassReference other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Surface, Pass, Program);
    public static bool operator ==(ShaderSurfacePassReference left, ShaderSurfacePassReference right) => left.Equals(right);
    public static bool operator !=(ShaderSurfacePassReference left, ShaderSurfacePassReference right) => !left.Equals(right);
}
#endif
