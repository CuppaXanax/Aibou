#pragma warning disable CS1591 // Codec members are documented by their versioned schema and deterministic wire format.
#pragma warning disable CA2263 // The shared netstandard2.0 target does not provide generic Enum.IsDefined overloads.
#pragma warning disable CA1510 // ArgumentNullException.ThrowIfNull is unavailable to the linked netstandard2.0 target.
#pragma warning disable CA1846 // The linked netstandard2.0 target parses strings without span APIs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Aibou.Shaders;

namespace Aibou.Shaders.Contracts;

#if NETSTANDARD2_0
internal
#else
public
#endif
static class ShaderContractCodec
{
    public const int CurrentSchemaVersion = ShaderContract.CurrentSchemaVersion;

    public static bool IsCompatible(int schemaVersion) => schemaVersion is 4 or CurrentSchemaVersion;

    public static bool TryParseStableId(string? value, out Guid assetId)
    {
        return Guid.TryParseExact(value, "D", out assetId)
            && string.Equals(value, assetId.ToString("D"), StringComparison.Ordinal);
    }

    public static bool IsCompatible(ShaderContract contract)
    {
        if (contract is null)
        {
            return false;
        }

        return IsCompatible(contract.SchemaVersion)
            && contract.Compatibility.MinimumReaderVersion <= contract.SchemaVersion
            && contract.Compatibility.MaximumReaderVersion >= contract.SchemaVersion;
    }

    public static string Serialize(ShaderContract contract)
    {
        if (contract is null)
        {
            throw new ArgumentNullException(nameof(contract));
        }

        Validate(contract);
        var json = new StringBuilder(512);
        json.Append('{');
        Property(json, "schemaVersion", contract.SchemaVersion);
        Property(json, "assetId", contract.AssetId);
        Property(json, "name", contract.Name);
        Property(json, "logicalPath", contract.LogicalPath);
        Property(json, "kind", contract.Kind.ToString());
        Property(json, "requiredFeatures", contract.RequiredFeatures);
        Property(json, "entries", contract.Entries.OrderBy(value => value.AssetId, StringComparer.Ordinal), WriteEntry);
        Property(json, "resources", contract.Resources.OrderBy(value => value.AssetId, StringComparer.Ordinal), WriteResource);
        Property(json, "dependencies", contract.Dependencies.OrderBy(value => value.AssetId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(value => value.Kind).ThenBy(value => value.Name, StringComparer.Ordinal)
            .ThenBy(value => value.LogicalPath ?? string.Empty, StringComparer.Ordinal).ThenBy(value => value.IsSystem), WriteDependency);
        Property(json, "variantDomains", contract.VariantDomains.OrderBy(value => value.AssetId, StringComparer.Ordinal), WriteVariantDomain);
        Property(json, "programs", contract.Programs.OrderBy(value => value.AssetId, StringComparer.Ordinal), WriteProgram);
        Property(json, "surfaces", contract.Surfaces.OrderBy(value => value.AssetId, StringComparer.Ordinal), WriteSurface);
        json.Append("\"compatibility\":{");
        Property(json, "minimumReaderVersion", contract.Compatibility.MinimumReaderVersion);
        Property(json, "maximumReaderVersion", contract.Compatibility.MaximumReaderVersion);
        Property(json, "minimumHlslProfile", contract.Compatibility.MinimumHlslProfile);
        TrimComma(json);
        json.Append("}}");
        return json.ToString();
    }

    public static ShaderContract Deserialize(string json)
    {
        if (json is null)
        {
            throw new ArgumentNullException(nameof(json));
        }

        object? parsed = new JsonParser(json).Parse();
        Dictionary<string, object?> root = AsObject(parsed, "$");
        CheckFields(root,
            "schemaVersion", "assetId", "name", "logicalPath", "kind", "requiredFeatures", "entries", "resources",
            "dependencies", "variantDomains", "programs", "surfaces", "compatibility");

        int schemaVersion = AsInt(Required(root, "schemaVersion"), "$.schemaVersion");
        if (!IsCompatible(schemaVersion))
        {
            throw new FormatException("Unsupported shader contract schema version " + schemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
        }

        Dictionary<string, object?> compatibilityObject = AsObject(Required(root, "compatibility"), "$.compatibility");
        CheckFields(compatibilityObject, "minimumReaderVersion", "maximumReaderVersion", "minimumHlslProfile");
        var compatibility = new ShaderCompatibility(
            AsInt(Required(compatibilityObject, "minimumReaderVersion"), "$.compatibility.minimumReaderVersion"),
            AsInt(Required(compatibilityObject, "maximumReaderVersion"), "$.compatibility.maximumReaderVersion"),
            AsNullableString(Required(compatibilityObject, "minimumHlslProfile"), "$.compatibility.minimumHlslProfile"));

        var contract = new ShaderContract(
            AsString(Required(root, "assetId"), "$.assetId"),
            AsString(Required(root, "name"), "$.name"),
            AsEnum<ShaderContractKind>(Required(root, "kind"), "$.kind"),
            AsArray(Required(root, "entries"), "$.entries").Select((value, index) => ReadEntry(value, "$.entries[" + index + "]")).ToArray(),
            AsArray(Required(root, "resources"), "$.resources").Select((value, index) => ReadResource(value, "$.resources[" + index + "]")).ToArray(),
            AsArray(Required(root, "dependencies"), "$.dependencies").Select((value, index) => ReadDependency(value, "$.dependencies[" + index + "]")).ToArray(),
            AsArray(Required(root, "variantDomains"), "$.variantDomains").Select((value, index) => ReadVariantDomain(value, "$.variantDomains[" + index + "]")).ToArray(),
            AsArray(Required(root, "programs"), "$.programs").Select((value, index) => ReadProgram(value, "$.programs[" + index + "]")).ToArray(),
            AsArray(Required(root, "surfaces"), "$.surfaces").Select((value, index) => ReadSurface(value, "$.surfaces[" + index + "]")).ToArray(),
            AsNullableString(Required(root, "logicalPath"), "$.logicalPath"),
            compatibility,
            schemaVersion,
            AsUInt(Required(root, "requiredFeatures"), "$.requiredFeatures"));
        Validate(contract);
        return contract;
    }

    private static void Validate(ShaderContract contract)
    {
        if (!IsCompatible(contract.SchemaVersion))
        {
            throw new ArgumentException("Unsupported shader contract schema version.", nameof(contract));
        }

        ValidateId(contract.AssetId, "$.assetId");
        if (string.IsNullOrWhiteSpace(contract.Name))
        {
            throw new ArgumentException("Shader contract name cannot be empty.", nameof(contract));
        }

        if (contract.Compatibility.MinimumReaderVersion < 1
            || contract.Compatibility.MaximumReaderVersion < contract.Compatibility.MinimumReaderVersion)
        {
            throw new ArgumentException("Shader contract compatibility range is invalid.", nameof(contract));
        }

        if (!Enum.IsDefined(typeof(ShaderContractKind), contract.Kind))
        {
            throw new ArgumentException("Shader contract kind is invalid.", nameof(contract));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal) { contract.AssetId };
        foreach (ShaderContractEntry entry in contract.Entries)
        {
            AddId(ids, entry.AssetId, "entry");
            RequireName(entry.Name, "entry");
            if (!Enum.IsDefined(typeof(ShaderContractStage), entry.Stage))
            {
                throw new ArgumentException("Shader entry stage is invalid.", nameof(contract));
            }

            if (entry.ThreadGroupSizeX < 0 || entry.ThreadGroupSizeY < 0 || entry.ThreadGroupSizeZ < 0)
            {
                throw new ArgumentException("Shader entry thread-group dimensions cannot be negative.", nameof(contract));
            }

            bool stageUsesThreadGroupSize = entry.Stage is
                ShaderContractStage.Compute or ShaderContractStage.Mesh or ShaderContractStage.Amplification;
            if (stageUsesThreadGroupSize
                ? entry.ThreadGroupSizeX == 0 || entry.ThreadGroupSizeY == 0 || entry.ThreadGroupSizeZ == 0
                : entry.ThreadGroupSizeX != 0 || entry.ThreadGroupSizeY != 0 || entry.ThreadGroupSizeZ != 0)
            {
                throw new ArgumentException(
                    "Thread-group dimensions are required for compute, mesh, and amplification entries and forbidden for other stages.",
                    nameof(contract));
            }

            foreach (ShaderInterfaceVariable variable in entry.Signature.Inputs.Concat(entry.Signature.Outputs))
            {
                RequireName(variable.Name, "interface variable");
                RequireName(variable.Semantic, "interface variable semantic");
                RequireName(variable.Type, "interface variable type");
                RequireName(variable.Interpolation, "interface variable interpolation");
            }
        }

        var entriesById = contract.Entries.ToDictionary(entry => entry.AssetId, StringComparer.Ordinal);
        foreach (ShaderContractEntry entry in contract.Entries.Where(entry => entry.FallbackEntryId is not null))
        {
            ValidateId(entry.FallbackEntryId!, "entry.fallbackEntryId");
            if (!entriesById.TryGetValue(entry.FallbackEntryId!, out ShaderContractEntry? fallback) ||
                fallback.Stage != entry.Stage ||
                (fallback.RequiredFeatures & entry.RequiredFeatures) != fallback.RequiredFeatures ||
                !SameSignature(entry.Signature, fallback.Signature))
            {
                throw new ArgumentException("Shader entry fallback must reference a stage- and interface-compatible entry with no additional feature requirements.");
            }

            var visited = new HashSet<string>(StringComparer.Ordinal) { entry.AssetId };
            ShaderContractEntry current = entry;
            while (current.FallbackEntryId is { } fallbackId)
            {
                if (!visited.Add(fallbackId))
                {
                    throw new ArgumentException("Shader entry fallback chains cannot contain cycles.");
                }

                if (!entriesById.TryGetValue(fallbackId, out ShaderContractEntry? next))
                {
                    throw new ArgumentException($"Missing shader fallback entry '{fallbackId}'.", nameof(contract));
                }
                current = next;
            }
        }

        var resourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ShaderResourceDescriptor resource in contract.Resources)
        {
            AddId(ids, resource.AssetId, "resource");
            resourceIds.Add(resource.AssetId);
            RequireName(resource.Name, "resource");
            RequireName(resource.Type, "resource type");
            if (!Enum.IsDefined(typeof(ShaderResourceKind), resource.Kind)
                || !Enum.IsDefined(typeof(ShaderResourceAccess), resource.Access)
                || !Enum.IsDefined(typeof(ShaderResourceSampleType), resource.SampleType)
                || !Enum.IsDefined(typeof(ShaderResourceSamplerType), resource.SamplerType)
                || resource.ArrayLength < 1
                || (resource.Visibility & ~ShaderContractStageMask.All) != 0
                || (resource.Kind == ShaderResourceKind.ConstantBuffer &&
                    (resource.ByteSize == 0 || string.IsNullOrWhiteSpace(resource.LayoutFingerprint)))
                || (resource.Kind is not (ShaderResourceKind.Texture or ShaderResourceKind.StorageTexture) &&
                    resource.SampleType != ShaderResourceSampleType.None)
                || (resource.Kind != ShaderResourceKind.Sampler && resource.SamplerType != ShaderResourceSamplerType.None))
            {
                throw new ArgumentException("Shader resource descriptor is invalid.", nameof(contract));
            }
        }

        var dependencyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ShaderDependency dependency in contract.Dependencies)
        {
            RequireName(dependency.Name, "dependency");
            if (!Enum.IsDefined(typeof(ShaderDependencyKind), dependency.Kind))
            {
                throw new ArgumentException("Shader dependency kind is invalid.", nameof(contract));
            }

            if (dependency.AssetId is not null)
            {
                ValidateId(dependency.AssetId, "dependency.assetId");
                dependencyIds.Add(dependency.AssetId);
            }
        }

        foreach (ShaderVariantDomain domain in contract.VariantDomains)
        {
            AddId(ids, domain.AssetId, "variant domain");
            RequireName(domain.Name, "variant domain");
            if (!Enum.IsDefined(typeof(ShaderVariantDomainKind), domain.Kind)
                || (domain.IsFinite && domain.Values.Count == 0)
                || domain.Values.Any(string.IsNullOrWhiteSpace)
                || domain.Values.Distinct(StringComparer.Ordinal).Count() != domain.Values.Count)
            {
                throw new ArgumentException("Shader variant domain is invalid.", nameof(contract));
            }
        }

        foreach (ShaderProgramDescriptor program in contract.Programs)
        {
            AddId(ids, program.AssetId, "program");
            RequireName(program.Name, "program");
            if (!Enum.IsDefined(typeof(ShaderProgramKind), program.Kind)
                || program.EntryIds.Count == 0
                || program.EntryIds.Distinct(StringComparer.Ordinal).Count() != program.EntryIds.Count
                || program.EntryIds.Any(id => contract.FindEntry(id) is null))
            {
                throw new ArgumentException("Shader program descriptor is invalid or references an unknown entry.", nameof(contract));
            }
        }

        foreach (ShaderSurfaceDescriptor surface in contract.Surfaces)
        {
            AddId(ids, surface.AssetId, "surface");
            RequireName(surface.Name, "surface");
            if (contract.SchemaVersion < 5 &&
                (surface.MaxDisplacement != 0.0f || surface.HasCoverage || surface.HasLightEvaluator || surface.HasSurfaceLighting ||
                 surface.LayoutVersion != 1 || surface.Parameters.Count != 0 || surface.UsesCustom0Texture))
            {
                throw new ArgumentException("Surface functions and typed surface parameter metadata require shader contract schema version 5.", nameof(contract));
            }

            if ((!IsFinite(surface.MaxDisplacement) || surface.MaxDisplacement < 0.0f) ||
                ((surface.HasEvaluator || surface.MaxDisplacement > 0.0f || surface.HasCoverage || surface.HasLightEvaluator || surface.HasSurfaceLighting ||
                  surface.UsesCustom0Texture) &&
                (surface.Family != ShaderSurfaceFamily.Standard ||
                 contract.Surfaces.Count != 1 || contract.Kind != ShaderContractKind.Template ||
                 surface.Passes.Count != 0 || contract.Entries.Count != 0 || contract.Resources.Count != 0 ||
                 contract.Programs.Count != 0)))
            {
                bool evaluatorOnly = surface.HasEvaluator &&
                    surface.MaxDisplacement == 0.0f &&
                    !surface.HasCoverage &&
                    !surface.HasLightEvaluator;
                bool lightEvaluatorOnly = surface.HasLightEvaluator &&
                    !surface.HasEvaluator &&
                    surface.MaxDisplacement == 0.0f &&
                    !surface.HasCoverage;
                string message = evaluatorOnly
                    ? "A surface evaluator requires a single Standard surface without entries, bindings or pass overrides."
                    : lightEvaluatorOnly
                        ? "A light evaluator requires a single Standard surface without entries, bindings or pass overrides."
                        : "Surface functions require a single Standard surface without entries, bindings or pass overrides.";
                throw new ArgumentException(message, nameof(contract));
            }
            if (surface.LayoutVersion < 1)
            {
                throw new ArgumentException("Surface layout versions must be positive.", nameof(contract));
            }

            if (surface.HasSurfaceLighting && (!surface.HasEvaluator || surface.HasLightEvaluator))
            {
                throw new ArgumentException("Surface lighting requires a surface evaluator and cannot replace and customize individual lights simultaneously.", nameof(contract));
            }

            if (surface.UsesCustom0Texture && !surface.HasEvaluator)
            {
                throw new ArgumentException(
                    "Custom0 surface texture usage requires a declared surface evaluator.",
                    nameof(contract));
            }

            var parameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parameterRows = new HashSet<int>();
            foreach (ShaderSurfaceParameterDescriptor parameter in surface.Parameters)
            {
                RequireName(parameter.Name, "surface parameter");
                if (ShaderSurfaceParameterRules.IsReservedName(parameter.Name))
                {
                    throw new ArgumentException(
                        "Surface parameter name '" + parameter.Name +
                        "' is reserved by the built-in material layout; choose a distinct name such as 'FinishRoughness'.",
                        nameof(contract));
                }

                if (!parameterNames.Add(parameter.Name) ||
                    !parameterRows.Add(parameter.Row) ||
                    parameter.Row < 0 || parameter.Row > 3 ||
                    !IsFinite(parameter.X) || !IsFinite(parameter.Y) ||
                    !IsFinite(parameter.Z) || !IsFinite(parameter.W))
                {
                    throw new ArgumentException(
                        "Surface parameters must have unique names and rows from zero through three, and finite defaults.",
                        nameof(contract));
                }
            }

            if (surface.Parameters.Count > 0 &&
                (surface.Family != ShaderSurfaceFamily.Standard ||
                 contract.Surfaces.Count != 1 ||
                 contract.Entries.Any(entry => entry.Stage is not (
                     ShaderContractStage.Vertex or ShaderContractStage.Pixel or
                     ShaderContractStage.Mesh or ShaderContractStage.Amplification))))
            {
                throw new ArgumentException(
                    "Typed surface parameters require a single Standard surface with graphics-stage entries.",
                    nameof(contract));
            }

            if (surface.ProgramIds.Distinct(StringComparer.Ordinal).Count() != surface.ProgramIds.Count
                || surface.ProgramIds.Any(id => contract.FindProgram(id) is null)
                || !Enum.IsDefined(typeof(ShaderSurfaceFamily), surface.Family)
                || (surface.Passes.Count > 0 && surface.Family == ShaderSurfaceFamily.None)
                || surface.Passes.Select(value => value.Pass).Distinct().Count() != surface.Passes.Count
                || surface.Passes.Any(value => value.LogicalPath is not null && string.IsNullOrWhiteSpace(value.LogicalPath)))
            {
                throw new ArgumentException("Shader surface descriptor references an unknown or duplicate program.", nameof(contract));
            }

            foreach (ShaderSurfacePassDescriptor pass in surface.Passes)
            {
                if (!Enum.IsDefined(typeof(ShaderSurfacePass), pass.Pass)
                    || contract.FindProgram(pass.ProgramId) is not { Kind: ShaderProgramKind.Graphics } program)
                {
                    throw new ArgumentException("Shader surface pass must reference a known graphics program.", nameof(contract));
                }

                ShaderContractEntry[] programEntries = program.EntryIds
                    .Select(id => contract.FindEntry(id)!)
                    .ToArray();
                ShaderContractEntry[] pixels = programEntries.Where(entry => entry.Stage == ShaderContractStage.Pixel).ToArray();
                ShaderContractEntry[] vertices = programEntries.Where(entry => entry.Stage == ShaderContractStage.Vertex).ToArray();
                ShaderContractEntry[] meshes = programEntries.Where(entry => entry.Stage == ShaderContractStage.Mesh).ToArray();
                ShaderContractEntry[] amplifications = programEntries
                    .Where(entry => entry.Stage == ShaderContractStage.Amplification)
                    .ToArray();
                if (pixels.Length != 1 || vertices.Length > 1 || meshes.Length > 1 ||
                    amplifications.Length > 1 || (vertices.Length == 0) == (meshes.Length == 0))
                {
                    throw new ArgumentException("Shader surface pass must contain a vertex/pixel or mesh/pixel graphics composition.", nameof(contract));
                }

                bool meshPass = meshes.Length == 1;
                if ((pass.Pass == ShaderSurfacePass.MeshletForward) != meshPass ||
                    (amplifications.Length > 0 && !meshPass))
                {
                    throw new ArgumentException(
                        "Only the meshlet-forward surface pass may use a mesh shader; all other surface passes require a vertex shader.", nameof(contract));
                }

                if (vertices.Any(vertex => !ShaderSurfacePassRules.IsCompatibleVertexLayout(vertex.Signature.Inputs)))
                {
                    throw new ArgumentException(
                        "Shader surface pass has a vertex input not provided by the standard mesh vertex layout.", nameof(contract));
                }

                ShaderContractEntry pixel = pixels[0];
                ShaderInterfaceVariable[] targets = pixel.Signature.Outputs
                    .Where(value => string.Equals(value.SystemValue, "Target", StringComparison.Ordinal))
                    .OrderBy(value => value.Location)
                    .ToArray();
                int expectedTargetCount = ShaderSurfacePassRules.ExpectedColorAttachmentCount(pass.Pass);
                if (targets.Length != expectedTargetCount ||
                    targets.Where((target, index) => target.Location != index).Any())
                {
                    throw new ArgumentException(
                        "Shader surface pass '" + pass.Pass + "' has an incompatible color attachment signature.", nameof(contract));
                }
            }

        }

        foreach (ShaderContractEntry entry in contract.Entries)
        {
            if (entry.ResourceIds.Any(id => !resourceIds.Contains(id))
                || entry.DependencyIds.Any(id => !dependencyIds.Contains(id)))
            {
                throw new ArgumentException("Shader entry references an unknown resource or dependency.", nameof(contract));
            }
        }
    }

    private static bool SameSignature(ShaderStageSignature left, ShaderStageSignature right) =>
        SameVariables(left.Inputs, right.Inputs) && SameVariables(left.Outputs, right.Outputs);

    private static bool SameVariables(
        IReadOnlyList<ShaderInterfaceVariable> left,
        IReadOnlyList<ShaderInterfaceVariable> right) =>
        left.Count == right.Count && left.Zip(right, (a, b) =>
            string.Equals(a.Semantic, b.Semantic, StringComparison.Ordinal) &&
            string.Equals(a.Type, b.Type, StringComparison.Ordinal) &&
            a.Location == b.Location &&
            string.Equals(a.Interpolation, b.Interpolation, StringComparison.Ordinal) &&
            string.Equals(a.SystemValue, b.SystemValue, StringComparison.Ordinal)).All(equal => equal);

    private static void RequireName(string value, string description)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Shader " + description + " cannot be empty.");
        }
    }

    private static void AddId(HashSet<string> ids, string id, string description)
    {
        ValidateId(id, description + ".assetId");
        if (!ids.Add(id))
        {
            throw new ArgumentException("Shader contract contains duplicate stable asset ID '" + id + "'.");
        }
    }

    private static void ValidateId(string id, string path)
    {
        if (!TryParseStableId(id, out _))
        {
            throw new ArgumentException(path + " must be a canonical lowercase GUID in D format.");
        }
    }

    private static void WriteEntry(StringBuilder json, ShaderContractEntry value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "stage", value.Stage.ToString());
        json.Append("\"signature\":{");
        Property(json, "inputs", value.Signature.Inputs, WriteInterfaceVariable);
        Property(json, "outputs", value.Signature.Outputs, WriteInterfaceVariable);
        TrimComma(json);
        json.Append("},");
        Property(json, "requiredFeatures", value.RequiredFeatures);
        Property(json, "threadGroupSizeX", value.ThreadGroupSizeX);
        Property(json, "threadGroupSizeY", value.ThreadGroupSizeY);
        Property(json, "threadGroupSizeZ", value.ThreadGroupSizeZ);
        Property(json, "resourceIds", value.ResourceIds.OrderBy(id => id, StringComparer.Ordinal));
        Property(json, "dependencyIds", value.DependencyIds.OrderBy(id => id, StringComparer.Ordinal));
        Property(json, "fallbackEntryId", value.FallbackEntryId);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderContractEntry ReadEntry(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "stage", "signature", "requiredFeatures",
            "threadGroupSizeX", "threadGroupSizeY", "threadGroupSizeZ", "resourceIds", "dependencyIds", "fallbackEntryId");
        Dictionary<string, object?> signature = AsObject(Required(item, "signature"), path + ".signature");
        CheckFields(signature, "inputs", "outputs");
        var stageSignature = new ShaderStageSignature(
            AsArray(Required(signature, "inputs"), path + ".signature.inputs")
                .Select((element, index) => ReadInterfaceVariable(element, path + ".signature.inputs[" + index + "]")).ToArray(),
            AsArray(Required(signature, "outputs"), path + ".signature.outputs")
                .Select((element, index) => ReadInterfaceVariable(element, path + ".signature.outputs[" + index + "]")).ToArray());
        return new ShaderContractEntry(
            AsString(Required(item, "assetId"), path + ".assetId"),
            AsString(Required(item, "name"), path + ".name"),
            AsEnum<ShaderContractStage>(Required(item, "stage"), path + ".stage"),
            stageSignature,
            AsUInt(Required(item, "requiredFeatures"), path + ".requiredFeatures"),
            AsInt(Required(item, "threadGroupSizeX"), path + ".threadGroupSizeX"),
            AsInt(Required(item, "threadGroupSizeY"), path + ".threadGroupSizeY"),
            AsInt(Required(item, "threadGroupSizeZ"), path + ".threadGroupSizeZ"),
            AsStringArray(Required(item, "resourceIds"), path + ".resourceIds"),
            AsStringArray(Required(item, "dependencyIds"), path + ".dependencyIds"),
            AsNullableString(Required(item, "fallbackEntryId"), path + ".fallbackEntryId"));
    }

    private static void WriteInterfaceVariable(StringBuilder json, ShaderInterfaceVariable value)
    {
        json.Append('{');
        Property(json, "name", value.Name);
        Property(json, "semantic", value.Semantic);
        Property(json, "type", value.Type);
        Property(json, "location", value.Location);
        Property(json, "interpolation", value.Interpolation);
        Property(json, "systemValue", value.SystemValue);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderInterfaceVariable ReadInterfaceVariable(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "name", "semantic", "type", "location", "interpolation", "systemValue");
        return new ShaderInterfaceVariable(
            AsString(Required(item, "name"), path + ".name"),
            AsString(Required(item, "semantic"), path + ".semantic"),
            AsString(Required(item, "type"), path + ".type"),
            AsInt(Required(item, "location"), path + ".location"),
            AsString(Required(item, "interpolation"), path + ".interpolation"),
            AsNullableString(Required(item, "systemValue"), path + ".systemValue"));
    }

    private static void WriteResource(StringBuilder json, ShaderResourceDescriptor value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "kind", value.Kind.ToString());
        Property(json, "access", value.Access.ToString());
        Property(json, "type", value.Type);
        Property(json, "group", value.Group);
        Property(json, "binding", value.Binding);
        Property(json, "arrayLength", value.ArrayLength);
        Property(json, "visibility", (int)value.Visibility);
        Property(json, "format", value.Format);
        Property(json, "hasDynamicOffset", value.HasDynamicOffset);
        Property(json, "register", value.Register);
        Property(json, "space", value.Space);
        Property(json, "byteSize", value.ByteSize);
        Property(json, "sampleType", value.SampleType.ToString());
        Property(json, "samplerType", value.SamplerType.ToString());
        Property(json, "layoutFingerprint", value.LayoutFingerprint);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderResourceDescriptor ReadResource(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "kind", "access", "type", "group", "binding",
            "arrayLength", "visibility", "format", "hasDynamicOffset", "register", "space", "byteSize",
            "sampleType", "samplerType", "layoutFingerprint");
        return new ShaderResourceDescriptor(
            AsString(Required(item, "assetId"), path + ".assetId"),
            AsString(Required(item, "name"), path + ".name"),
            AsEnum<ShaderResourceKind>(Required(item, "kind"), path + ".kind"),
            AsEnum<ShaderResourceAccess>(Required(item, "access"), path + ".access"),
            AsString(Required(item, "type"), path + ".type"),
            AsUInt(Required(item, "group"), path + ".group"),
            AsUInt(Required(item, "binding"), path + ".binding"),
            AsInt(Required(item, "arrayLength"), path + ".arrayLength"),
            (ShaderContractStageMask)AsInt(Required(item, "visibility"), path + ".visibility"),
            AsNullableString(Required(item, "format"), path + ".format"),
            AsBool(Required(item, "hasDynamicOffset"), path + ".hasDynamicOffset"),
            AsUInt(Required(item, "register"), path + ".register"),
            AsUInt(Required(item, "space"), path + ".space"),
            AsUInt(Required(item, "byteSize"), path + ".byteSize"),
            AsEnum<ShaderResourceSampleType>(Required(item, "sampleType"), path + ".sampleType"),
            AsEnum<ShaderResourceSamplerType>(Required(item, "samplerType"), path + ".samplerType"),
            AsNullableString(Required(item, "layoutFingerprint"), path + ".layoutFingerprint"));
    }

    private static void WriteDependency(StringBuilder json, ShaderDependency value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "kind", value.Kind.ToString());
        Property(json, "logicalPath", value.LogicalPath);
        Property(json, "isSystem", value.IsSystem);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderDependency ReadDependency(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "kind", "logicalPath", "isSystem");
        return new ShaderDependency(
            AsString(Required(item, "name"), path + ".name"),
            AsEnum<ShaderDependencyKind>(Required(item, "kind"), path + ".kind"),
            AsNullableString(Required(item, "assetId"), path + ".assetId"),
            AsNullableString(Required(item, "logicalPath"), path + ".logicalPath"),
            AsBool(Required(item, "isSystem"), path + ".isSystem"));
    }

    private static void WriteVariantDomain(StringBuilder json, ShaderVariantDomain value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "kind", value.Kind.ToString());
        Property(json, "values", value.Values.OrderBy(item => item, StringComparer.Ordinal));
        Property(json, "isFinite", value.IsFinite);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderVariantDomain ReadVariantDomain(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "kind", "values", "isFinite");
        return new ShaderVariantDomain(
            AsString(Required(item, "assetId"), path + ".assetId"),
            AsString(Required(item, "name"), path + ".name"),
            AsEnum<ShaderVariantDomainKind>(Required(item, "kind"), path + ".kind"),
            AsStringArray(Required(item, "values"), path + ".values"),
            AsBool(Required(item, "isFinite"), path + ".isFinite"));
    }

    private static void WriteProgram(StringBuilder json, ShaderProgramDescriptor value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "kind", value.Kind.ToString());
        Property(json, "entryIds", value.EntryIds);
        Property(json, "requiredFeatures", value.RequiredFeatures);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderProgramDescriptor ReadProgram(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "kind", "entryIds", "requiredFeatures");
        return new ShaderProgramDescriptor(
            AsString(Required(item, "assetId"), path + ".assetId"),
            AsString(Required(item, "name"), path + ".name"),
            AsEnum<ShaderProgramKind>(Required(item, "kind"), path + ".kind"),
            AsStringArray(Required(item, "entryIds"), path + ".entryIds"),
            AsUInt(Required(item, "requiredFeatures"), path + ".requiredFeatures"));
    }

    private static void WriteSurface(StringBuilder json, ShaderSurfaceDescriptor value)
    {
        json.Append('{');
        Property(json, "assetId", value.AssetId);
        Property(json, "name", value.Name);
        Property(json, "programIds", value.ProgramIds);
        Property(json, "family", value.Family.ToString());
        if (value.HasEvaluator)
        {
            Property(json, "hasEvaluator", true);
        }
        if (value.MaxDisplacement > 0.0f)
        {
            Property(json, "maxDisplacement", value.MaxDisplacement);
        }
        if (value.HasCoverage)
        {
            Property(json, "hasCoverage", true);
        }
        if (value.HasSurfaceLighting)
        {
            Property(json, "hasSurfaceLighting", true);
        }
        if (value.HasLightEvaluator)
        {
            Property(json, "hasLightEvaluator", true);
        }
        if (value.UsesCustom0Texture)
        {
            Property(json, "usesCustom0Texture", true);
        }
        Property(json, "layoutVersion", value.LayoutVersion);
        Property(json, "parameters", value.Parameters.OrderBy(parameter => parameter.Row), WriteSurfaceParameter);
        Property(json, "passes", value.Passes.OrderBy(pass => pass.Pass), WriteSurfacePass);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderSurfaceDescriptor ReadSurface(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "assetId", "name", "programIds", "family", "passes", "hasEvaluator", "maxDisplacement", "hasCoverage", "hasLightEvaluator", "hasSurfaceLighting", "layoutVersion", "parameters", "usesCustom0Texture");
        return new ShaderSurfaceDescriptor(
            AsString(Required(item, "assetId"), path + ".assetId"),
            AsString(Required(item, "name"), path + ".name"),
            AsStringArray(Required(item, "programIds"), path + ".programIds"),
            AsEnum<ShaderSurfaceFamily>(Required(item, "family"), path + ".family"),
            AsArray(Required(item, "passes"), path + ".passes")
                .Select((pass, index) => ReadSurfacePass(pass, path + ".passes[" + index + "]"))
                .ToArray(),
            item.TryGetValue("hasEvaluator", out object? evaluator) && AsBool(evaluator, path + ".hasEvaluator"),
            item.TryGetValue("maxDisplacement", out object? displacement) ? AsFloat(displacement, path + ".maxDisplacement") : 0.0f,
            item.TryGetValue("hasCoverage", out object? coverage) && AsBool(coverage, path + ".hasCoverage"),
            item.TryGetValue("hasLightEvaluator", out object? lightEvaluator) && AsBool(lightEvaluator, path + ".hasLightEvaluator"),
            item.TryGetValue("layoutVersion", out object? layoutVersion) ? AsInt(layoutVersion, path + ".layoutVersion") : 1,
            item.TryGetValue("parameters", out object? parameters)
                ? AsArray(parameters, path + ".parameters")
                    .Select((parameter, index) => ReadSurfaceParameter(parameter, path + ".parameters[" + index + "]"))
                    .ToArray()
                : Array.Empty<ShaderSurfaceParameterDescriptor>(),
            item.TryGetValue("usesCustom0Texture", out object? custom0) && AsBool(custom0, path + ".usesCustom0Texture"),
            item.TryGetValue("hasSurfaceLighting", out object? lighting) && AsBool(lighting, path + ".hasSurfaceLighting"));
    }

    private static void WriteSurfaceParameter(StringBuilder json, ShaderSurfaceParameterDescriptor value)
    {
        json.Append('{');
        Property(json, "name", value.Name);
        Property(json, "row", value.Row);
        Property(json, "isVector", value.IsVector);
        Property(json, "x", value.X);
        Property(json, "y", value.Y);
        Property(json, "z", value.Z);
        Property(json, "w", value.W);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderSurfaceParameterDescriptor ReadSurfaceParameter(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "name", "row", "isVector", "x", "y", "z", "w");
        return new ShaderSurfaceParameterDescriptor(
            AsString(Required(item, "name"), path + ".name"),
            AsInt(Required(item, "row"), path + ".row"),
            AsBool(Required(item, "isVector"), path + ".isVector"),
            AsFloat(Required(item, "x"), path + ".x"),
            AsFloat(Required(item, "y"), path + ".y"),
            AsFloat(Required(item, "z"), path + ".z"),
            AsFloat(Required(item, "w"), path + ".w"));
    }

    private static void WriteSurfacePass(StringBuilder json, ShaderSurfacePassDescriptor value)
    {
        json.Append('{');
        Property(json, "pass", value.Pass.ToString());
        Property(json, "programId", value.ProgramId);
        Property(json, "logicalPath", value.LogicalPath);
        TrimComma(json);
        json.Append('}');
    }

    private static ShaderSurfacePassDescriptor ReadSurfacePass(object? value, string path)
    {
        Dictionary<string, object?> item = AsObject(value, path);
        CheckFields(item, "pass", "programId", "logicalPath");
        return new ShaderSurfacePassDescriptor(
            AsEnum<ShaderSurfacePass>(Required(item, "pass"), path + ".pass"),
            AsString(Required(item, "programId"), path + ".programId"),
            AsNullableString(Required(item, "logicalPath"), path + ".logicalPath"));
    }

    private static void Property(StringBuilder json, string name, string? value)
    {
        Quote(json, name);
        json.Append(':');
        if (value is null)
        {
            json.Append("null,");
        }
        else
        {
            Quote(json, value);
            json.Append(',');
        }
    }

    private static void Property(StringBuilder json, string name, int value)
    {
        Quote(json, name);
        json.Append(':').Append(value.ToString(CultureInfo.InvariantCulture)).Append(',');
    }

    private static void Property(StringBuilder json, string name, uint value)
    {
        Quote(json, name);
        json.Append(':').Append(value.ToString(CultureInfo.InvariantCulture)).Append(',');
    }

    private static void Property(StringBuilder json, string name, float value)
    {
        Quote(json, name);
        json.Append(':').Append(value.ToString("R", CultureInfo.InvariantCulture)).Append(',');
    }

    private static void Property(StringBuilder json, string name, bool value)
    {
        Quote(json, name);
        json.Append(':').Append(value ? "true," : "false,");
    }

    private static void Property<T>(StringBuilder json, string name, IEnumerable<T> values, Action<StringBuilder, T> writeValue)
    {
        Quote(json, name);
        json.Append(":[");
        foreach (T value in values)
        {
            writeValue(json, value);
            json.Append(',');
        }

        TrimComma(json);
        json.Append("],");
    }

    private static void Property(StringBuilder json, string name, IEnumerable<string> values)
    {
        Quote(json, name);
        json.Append(":[");
        foreach (string value in values)
        {
            Quote(json, value);
            json.Append(',');
        }

        TrimComma(json);
        json.Append("],");
    }

    private static void Quote(StringBuilder json, string value)
    {
        json.Append('"');
        foreach (char character in value)
        {
            switch (character)
            {
                case '"':
                    json.Append("\\\"");
                    break;
                case '\\':
                    json.Append("\\\\");
                    break;
                case '\b':
                    json.Append("\\b");
                    break;
                case '\f':
                    json.Append("\\f");
                    break;
                case '\n':
                    json.Append("\\n");
                    break;
                case '\r':
                    json.Append("\\r");
                    break;
                case '\t':
                    json.Append("\\t");
                    break;
                default:
                    if (character < 0x20)
                    {
                        json.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        json.Append(character);
                    }

                    break;
            }
        }

        json.Append('"');
    }

    private static void TrimComma(StringBuilder json)
    {
        if (json.Length != 0 && json[json.Length - 1] == ',')
        {
            json.Length--;
        }
    }

    private static object? Required(Dictionary<string, object?> value, string name) =>
        value.TryGetValue(name, out object? result) ? result : throw new FormatException("Required property '" + name + "' is missing.");

    private static void CheckFields(Dictionary<string, object?> value, params string[] expected)
    {
        var expectedFields = new HashSet<string>(expected, StringComparer.Ordinal);
        foreach (string name in value.Keys)
        {
            if (!expectedFields.Contains(name))
            {
                throw new FormatException("Unknown shader contract property '" + name + "'.");
            }
        }
    }

    private static Dictionary<string, object?> AsObject(object? value, string path) =>
        value as Dictionary<string, object?> ?? throw new FormatException(path + " must be a JSON object.");

    private static List<object?> AsArray(object? value, string path) =>
        value as List<object?> ?? throw new FormatException(path + " must be a JSON array.");

    private static string AsString(object? value, string path) =>
        value as string ?? throw new FormatException(path + " must be a string.");

    private static string? AsNullableString(object? value, string path) =>
        value is null ? null : AsString(value, path);

    private static bool AsBool(object? value, string path) =>
        value is bool result ? result : throw new FormatException(path + " must be a boolean.");

    private static int AsInt(object? value, string path)
    {
        if (value is long number && number >= int.MinValue && number <= int.MaxValue)
        {
            return (int)number;
        }

        throw new FormatException(path + " must be a 32-bit integer.");
    }

    private static uint AsUInt(object? value, string path)
    {
        if (value is long number && number >= uint.MinValue && number <= uint.MaxValue)
        {
            return (uint)number;
        }

        throw new FormatException(path + " must be an unsigned 32-bit integer.");
    }

    private static float AsFloat(object? value, string path)
    {
        double number = value switch
        {
            long integer => integer,
            double floating => floating,
            _ => throw new FormatException(path + " must be a number."),
        };
        float result = (float)number;
        if (double.IsNaN(number) || double.IsInfinity(number) ||
            float.IsNaN(result) || float.IsInfinity(result))
        {
            throw new FormatException(path + " must be a finite 32-bit float.");
        }

        return result;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static TEnum AsEnum<TEnum>(object? value, string path)
        where TEnum : struct
    {
        string text = AsString(value, path);
        if (Enum.TryParse(text, ignoreCase: false, out TEnum result)
            && Enum.IsDefined(typeof(TEnum), result))
        {
            return result;
        }

        throw new FormatException(path + " contains an unknown enum value '" + text + "'.");
    }

    private static string[] AsStringArray(object? value, string path) =>
        AsArray(value, path).Select((element, index) => AsString(element, path + "[" + index + "]")).ToArray();

    private sealed class JsonParser
    {
        private readonly string _json;
        private int _position;

        public JsonParser(string json) => _json = json;

        public object? Parse()
        {
            SkipWhitespace();
            object? value = ReadValue();
            SkipWhitespace();
            if (_position != _json.Length)
            {
                throw Error("Unexpected trailing content.");
            }

            return value;
        }

        private object? ReadValue()
        {
            SkipWhitespace();
            if (_position >= _json.Length)
            {
                throw Error("Unexpected end of input.");
            }

            return _json[_position] switch
            {
                '{' => ReadObject(),
                '[' => ReadArray(),
                '"' => ReadString(),
                't' => ReadLiteral("true", true),
                'f' => ReadLiteral("false", false),
                'n' => ReadLiteral("null", null),
                '-' or >= '0' and <= '9' => ReadNumber(),
                _ => throw Error("Invalid JSON value."),
            };
        }

        private Dictionary<string, object?> ReadObject()
        {
            _position++;
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            SkipWhitespace();
            if (Consume('}'))
            {
                return result;
            }

            while (true)
            {
                SkipWhitespace();
                if (_position >= _json.Length || _json[_position] != '"')
                {
                    throw Error("Expected an object property name.");
                }

                string name = ReadString();
                SkipWhitespace();
                Require(':');
                object? value = ReadValue();
                if (result.ContainsKey(name))
                {
                    throw Error("Duplicate object property '" + name + "'.");
                }

                result.Add(name, value);
                SkipWhitespace();
                if (Consume('}'))
                {
                    return result;
                }

                Require(',');
            }
        }

        private List<object?> ReadArray()
        {
            _position++;
            var result = new List<object?>();
            SkipWhitespace();
            if (Consume(']'))
            {
                return result;
            }

            while (true)
            {
                result.Add(ReadValue());
                SkipWhitespace();
                if (Consume(']'))
                {
                    return result;
                }

                Require(',');
            }
        }

        private string ReadString()
        {
            Require('"');
            var result = new StringBuilder();
            while (_position < _json.Length)
            {
                char character = _json[_position++];
                if (character == '"')
                {
                    return result.ToString();
                }

                if (character < 0x20)
                {
                    throw Error("Unescaped control character in string.");
                }

                if (character != '\\')
                {
                    result.Append(character);
                    continue;
                }

                if (_position >= _json.Length)
                {
                    throw Error("Incomplete escape sequence.");
                }

                char escaped = _json[_position++];
                switch (escaped)
                {
                    case '"':
                        result.Append('"');
                        break;
                    case '\\':
                        result.Append('\\');
                        break;
                    case '/':
                        result.Append('/');
                        break;
                    case 'b':
                        result.Append('\b');
                        break;
                    case 'f':
                        result.Append('\f');
                        break;
                    case 'n':
                        result.Append('\n');
                        break;
                    case 'r':
                        result.Append('\r');
                        break;
                    case 't':
                        result.Append('\t');
                        break;
                    case 'u':
                        result.Append(ReadUnicodeEscape());
                        break;
                    default:
                        throw Error("Invalid string escape.");
                }
            }

            throw Error("Unterminated string.");
        }

        private char ReadUnicodeEscape()
        {
            if (_position + 4 > _json.Length
                || !ushort.TryParse(_json.Substring(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
            {
                throw Error("Invalid Unicode escape.");
            }

            _position += 4;
            return (char)code;
        }

        private object ReadNumber()
        {
            int start = _position;
            if (Consume('-') && _position >= _json.Length)
            {
                throw Error("Invalid number.");
            }

            if (Consume('0'))
            {
                if (_position < _json.Length && char.IsDigit(_json[_position]))
                {
                    throw Error("Leading zero in number.");
                }
            }
            else
            {
                ReadDigits();
            }

            if (Consume('.'))
            {
                ReadDigits();
            }

            if (Consume('e') || Consume('E'))
            {
                Consume('+');
                Consume('-');
                ReadDigits();
            }

            string text = _json.Substring(start, _position - start);
            bool hasFractionOrExponent = false;
            foreach (char character in text)
            {
                if (character is '.' or 'e' or 'E')
                {
                    hasFractionOrExponent = true;
                    break;
                }
            }

            if (hasFractionOrExponent)
            {
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double floating))
                {
                    return floating;
                }

                throw Error("Shader contract numbers must be finite.");
            }

            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
            {
                throw Error("Shader contract numbers must be signed 64-bit integers.");
            }

            return value;
        }

        private void ReadDigits()
        {
            int start = _position;
            while (_position < _json.Length && char.IsDigit(_json[_position]))
            {
                _position++;
            }

            if (start == _position)
            {
                throw Error("Expected a digit.");
            }
        }

        private object? ReadLiteral(string text, object? value)
        {
            if (_position + text.Length > _json.Length
                || string.CompareOrdinal(_json, _position, text, 0, text.Length) != 0)
            {
                throw Error("Invalid JSON literal.");
            }

            _position += text.Length;
            return value;
        }

        private bool Consume(char value)
        {
            if (_position < _json.Length && _json[_position] == value)
            {
                _position++;
                return true;
            }

            return false;
        }

        private void Require(char value)
        {
            SkipWhitespace();
            if (!Consume(value))
            {
                throw Error("Expected '" + value + "'.");
            }
        }

        private void SkipWhitespace()
        {
            while (_position < _json.Length
                && (_json[_position] == ' ' || _json[_position] == '\t' || _json[_position] == '\r' || _json[_position] == '\n'))
            {
                _position++;
            }
        }

        private FormatException Error(string message) =>
            new FormatException(message + " (offset " + _position.ToString(CultureInfo.InvariantCulture) + ").");
    }
}
