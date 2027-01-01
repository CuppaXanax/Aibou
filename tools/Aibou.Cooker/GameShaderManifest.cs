using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Aibou.Rendering.Shaders;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Cooker;

/// <summary>Reads generated shader contracts and source properties from untrimmed assemblies.</summary>
internal sealed class GameShaderManifest
{
    private readonly Dictionary<string, LoadedShaderAssembly> _loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

    public SortedDictionary<string, ShaderContract> Contracts { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, GeneratedShaderModule> Modules { get; } = new(StringComparer.Ordinal);

    /// <summary>Changes with any contract or source read from the assemblies, and not with their other code.</summary>
    public string Identity { get; }

    internal bool TryResolveSurface(
        ShaderSurfaceReference reference,
        out ShaderContract? contract,
        out ShaderSurfaceDescriptor? surface,
        out GeneratedShaderModule? module)
    {
        contract = null;
        surface = null;
        module = null;
        if (reference.ContractAssetId == Guid.Empty || reference.SurfaceId == Guid.Empty ||
            !Contracts.TryGetValue(reference.ContractAssetId.ToString("D"), out contract) ||
            (surface = contract.FindSurface(reference.SurfaceId)) is null ||
            !Modules.TryGetValue(contract.Name, out module))
        {
            contract = null;
            surface = null;
            module = null;
            return false;
        }

        return true;
    }

    public GameShaderManifest(IEnumerable<string> assemblies)
    {
        var contractDescriptors = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var contractSources = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        var declaredIds = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (string path in assemblies.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            using var file = File.OpenRead(path);
            using var image = new PEReader(file);
            if (!image.HasMetadata)
            {
                continue;
            }

            MetadataReader reader = image.GetMetadataReader();
            // The renderer's own modules are selected by the pass plan, not by game discovery.
            if (reader.StringComparer.Equals(reader.GetAssemblyDefinition().Name, "Aibou.Rendering") ||
                !reader.AssemblyReferences.Any(h => reader.StringComparer.Equals(reader.GetAssemblyReference(h).Name, "Aibou.Shaders")))
            {
                continue;
            }

            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                TypeDefinition type = reader.GetTypeDefinition(handle);
                ShaderDeclaration declaration = FindShaderDeclaration(reader, type);
                if (declaration == ShaderDeclaration.None)
                {
                    continue;
                }

                string typeName = reader.GetString(type.Name);
                string assemblyName = reader.GetString(reader.GetAssemblyDefinition().Name);
                string descriptor = ReadConstant(reader, type, "__AibouShaderManifest", typeName, assemblyName);
                ShaderContract contract = ParseContractDescriptor(descriptor, typeName, assemblyName);

                ValidateAssetId(contract.AssetId, typeName, assemblyName);
                string fullTypeName = GetFullTypeName(reader, handle);
                SortedDictionary<string, string> sources = ReadArtifactSources(
                    reader, type, contract, typeName, assemblyName, path, fullTypeName);
                if (Contracts.TryGetValue(contract.AssetId, out ShaderContract? existing))
                {
                    string previousDescriptor = contractDescriptors[contract.AssetId];
                    if (!string.Equals(previousDescriptor, descriptor, StringComparison.Ordinal) ||
                        !HaveSameSources(contractSources[contract.AssetId], sources))
                    {
                        throw InvalidManifest(
                            typeName,
                            assemblyName,
                            $"reuses stable shader asset ID '{contract.AssetId}' with a different contract or artifact source than '{existing.Name}'.");
                    }

                    continue;
                }

                ValidateDeclaredIds(contract, typeName, assemblyName, declaredIds);
                Contracts.Add(contract.AssetId, contract);
                contractDescriptors.Add(contract.AssetId, descriptor);
                contractSources.Add(contract.AssetId, sources);

                if (contract.Kind == ShaderContractKind.Program || contract.Surfaces.Count > 0)
                {
                    GeneratedShaderModule module = CreateModule(contract, sources, typeName, assemblyName);
                    if (BuiltInShaders.FindModule(module.Name) is not null || !Modules.TryAdd(module.Name, module))
                    {
                        throw new InvalidDataException(
                            $"Duplicate shader module '{module.Name}' in '{path}'. Shader program names must be unique.");
                    }
                }
                else if (declaration == ShaderDeclaration.AibouShader && contract.Kind == ShaderContractKind.Include)
                {
                    throw InvalidManifest(
                        typeName,
                        assemblyName,
                        "declares an Include contract on [AibouShader]. Include contracts must be declared with [ShaderModule].");
                }
            }
        }

        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true))
        {
            foreach ((string assetId, string descriptor) in contractDescriptors)
            {
                writer.Write(assetId);
                writer.Write(descriptor);
                foreach ((string language, string source) in contractSources[assetId])
                {
                    writer.Write(language);
                    writer.Write(source);
                }
            }
        }
        Identity = Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
    }

    internal static ShaderContract ParseContractDescriptor(string? descriptor, string typeName, string assemblyName)
    {
        if (string.IsNullOrWhiteSpace(descriptor))
        {
            throw InvalidManifest(typeName, assemblyName, "is missing generated '__AibouShaderManifest'. Rebuild with the matching Aibou shader generator.");
        }

        ShaderContract contract;
        try
        {
            contract = ShaderContractCodec.Deserialize(descriptor);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            throw InvalidManifest(typeName, assemblyName, $"has an invalid shader contract: {exception.Message}", exception);
        }

        if (!ShaderContractCodec.IsCompatible(contract))
        {
            throw InvalidManifest(
                typeName,
                assemblyName,
                $"uses an incompatible shader contract schema version or reader range (schema {contract.SchemaVersion}, readers {contract.Compatibility.MinimumReaderVersion}-{contract.Compatibility.MaximumReaderVersion}). Rebuild with a compatible Aibou SDK.");
        }

        foreach (ShaderVariantDomain domain in contract.VariantDomains)
        {
            if (!domain.IsFinite)
            {
                throw InvalidManifest(typeName, assemblyName,
                    $"declares unbounded shader variant domain '{domain.Name}'. Declare finite choices before packaging.");
            }
        }
        string canonical;
        try
        {
            canonical = ShaderContractCodec.Serialize(contract);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            throw InvalidManifest(typeName, assemblyName, $"cannot be serialized canonically: {exception.Message}", exception);
        }

        if (!string.Equals(descriptor, canonical, StringComparison.Ordinal))
        {
            throw InvalidManifest(typeName, assemblyName, "is not in canonical shader-contract format. Rebuild with the matching Aibou shader generator.");
        }

        return contract;
    }

    private static ShaderDeclaration FindShaderDeclaration(MetadataReader reader, TypeDefinition type)
    {
        foreach (CustomAttributeHandle handle in type.GetCustomAttributes())
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            if (!TryGetAttributeType(reader, attribute, out StringHandle typeName, out StringHandle typeNamespace))
            {
                continue;
            }

            if (reader.StringComparer.Equals(typeNamespace, "Aibou.VFX") &&
                (reader.StringComparer.Equals(typeName, "AibouVFXAttribute") ||
                 reader.StringComparer.Equals(typeName, "AibouGridAttribute")))
            {
                return ShaderDeclaration.AibouShader;
            }

            if (!reader.StringComparer.Equals(typeNamespace, "Aibou.Shaders"))
            {
                continue;
            }

            if (reader.StringComparer.Equals(typeName, "AibouShaderAttribute"))
            {
                return ShaderDeclaration.AibouShader;
            }

            if (reader.StringComparer.Equals(typeName, "ShaderModuleAttribute"))
            {
                if (HasConstructorParameters(reader, attribute.Constructor))
                {
                    return ShaderDeclaration.SourceModule;
                }

                if (HasConstantField(reader, type, "__AibouShaderManifest"))
                {
                    return ShaderDeclaration.LibraryModule;
                }
            }
        }

        return ShaderDeclaration.None;
    }

    private static bool HasConstantField(MetadataReader reader, TypeDefinition type, string name) =>
        type.GetFields().Any(handle =>
        {
            FieldDefinition field = reader.GetFieldDefinition(handle);
            return reader.StringComparer.Equals(field.Name, name);
        });

    private static bool TryGetAttributeType(
        MetadataReader reader,
        CustomAttribute attribute,
        out StringHandle name,
        out StringHandle typeNamespace)
    {
        EntityHandle parent = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            _ => default
        };
        if (parent.Kind == HandleKind.TypeReference)
        {
            TypeReference type = reader.GetTypeReference((TypeReferenceHandle)parent);
            name = type.Name;
            typeNamespace = type.Namespace;
            return true;
        }
        if (parent.Kind == HandleKind.TypeDefinition)
        {
            TypeDefinition type = reader.GetTypeDefinition((TypeDefinitionHandle)parent);
            name = type.Name;
            typeNamespace = type.Namespace;
            return true;
        }

        name = default;
        typeNamespace = default;
        return false;
    }

    private static bool HasConstructorParameters(MetadataReader reader, EntityHandle constructor)
    {
        BlobHandle signature = constructor.Kind switch
        {
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Signature,
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).Signature,
            _ => default
        };
        if (signature.IsNil)
        {
            return false;
        }

        BlobReader blob = reader.GetBlobReader(signature);
        _ = blob.ReadSignatureHeader();
        return blob.ReadCompressedInteger() > 0;
    }

    private static void ValidateDeclaredIds(
        ShaderContract contract,
        string typeName,
        string assemblyName,
        Dictionary<string, string> declaredIds)
    {
        AddDeclaredId(contract.AssetId, "shader contract", contract.Name);
        foreach (ShaderContractEntry entry in contract.Entries)
        {
            AddDeclaredId(entry.AssetId, "shader entry", entry.Name);
        }
        foreach (ShaderResourceDescriptor resource in contract.Resources)
        {
            AddDeclaredId(resource.AssetId, "shader resource", resource.Name);
        }
        foreach (ShaderVariantDomain domain in contract.VariantDomains)
        {
            AddDeclaredId(domain.AssetId, "shader variant domain", domain.Name);
        }
        foreach (ShaderProgramDescriptor program in contract.Programs)
        {
            AddDeclaredId(program.AssetId, "shader program", program.Name);
        }
        foreach (ShaderSurfaceDescriptor surface in contract.Surfaces)
        {
            AddDeclaredId(surface.AssetId, "shader surface", surface.Name);
        }

        void AddDeclaredId(string assetId, string kind, string name)
        {
            ValidateAssetId(assetId, typeName, assemblyName);
            if (declaredIds.TryGetValue(assetId, out string? previous))
            {
                throw InvalidManifest(
                    typeName,
                    assemblyName,
                    $"declares stable ID '{assetId}' for {kind} '{name}', already used by {previous}.");
            }

            declaredIds.Add(assetId, $"{kind} '{name}' in contract '{contract.Name}'");
        }
    }

    private static void ValidateAssetId(string assetId, string typeName, string assemblyName)
    {
        if (!ShaderContractCodec.TryParseStableId(assetId, out _))
        {
            throw InvalidManifest(
                typeName,
                assemblyName,
                $"contains non-canonical stable asset ID '{assetId}'. IDs must be lowercase GUIDs in D format.");
        }
    }

    private static string EntryField(ShaderLanguage language, string entryId) =>
        $"__AibouShaderEntry{language}_{Guid.Parse(entryId):N}";

    private SortedDictionary<string, string> ReadArtifactSources(
        MetadataReader reader,
        TypeDefinition type,
        ShaderContract contract,
        string typeName,
        string assemblyName,
        string assemblyPath,
        string fullTypeName)
    {
        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        ReadArtifact("Hlsl", "__AibouShaderHlslPath", "__AibouShaderHlslProfile");
        ReadArtifact("Wgsl", "__AibouShaderWgslPath", null);
        foreach (var entry in contract.Entries)
        {
            foreach (var language in Enum.GetValues<ShaderLanguage>())
            {
                string field = EntryField(language, entry.AssetId);
                if (ReadOptionalConstant(reader, type, field + "Path").Length == 0)
                {
                    continue;
                }
                ReadArtifact(field, field + "Path", language == ShaderLanguage.Hlsl ? field + "Profile" : null);
                sources.Add(field + "Fingerprint", ReadGeneratedString(
                    assemblyPath, fullTypeName, field + "Fingerprint", typeName, assemblyName));
            }
        }
        return sources;

        void ReadArtifact(string sourceField, string pathField, string? profileField)
        {
            string logicalPath = ReadOptionalConstant(reader, type, pathField);
            if (logicalPath.Length == 0)
            {
                return;
            }

            string source = ReadGeneratedString(assemblyPath, fullTypeName, sourceField, typeName, assemblyName);
            string profile = profileField is null
                ? string.Empty
                : ReadOptionalConstant(reader, type, profileField);
            if (profile.Length == 0 && profileField is not null)
            {
                profile = contract.Compatibility.MinimumHlslProfile ?? string.Empty;
            }
            if (source.Length == 0)
            {
                throw InvalidManifest(typeName, assemblyName, $"declares shader artifact '{logicalPath}' with empty source.");
            }

            sources.Add(sourceField, source);
            sources.Add(pathField, logicalPath);
            if (profileField is not null)
            {
                sources.Add(profileField, profile);
            }
        }
    }

    private static GeneratedShaderModule CreateModule(
        ShaderContract contract,
        IReadOnlyDictionary<string, string> sources,
        string typeName,
        string assemblyName)
    {
        GeneratedShaderEntry[] entries = contract.Entries
            .Select(entry =>
            {
                if (!Enum.IsDefined((ShaderStageKind)entry.Stage))
                {
                    throw InvalidManifest(typeName, assemblyName, $"entry '{entry.Name}' has unsupported stage '{entry.Stage}'.");
                }

                return new GeneratedShaderEntry(
                    entry.Name,
                    (ShaderStageKind)entry.Stage,
                    entry.ThreadGroupSizeX,
                    entry.ThreadGroupSizeY,
                    entry.ThreadGroupSizeZ,
                    (ShaderFeature)entry.RequiredFeatures,
                    entry.AssetId,
                    entry.FallbackEntryId);
            })
            .ToArray();
        bool isEntryFreeStandardSurface = contract.Kind == ShaderContractKind.Template &&
            contract.Surfaces.Count == 1 &&
            contract.Surfaces[0] is { Family: ShaderSurfaceFamily.Standard } surface &&
            (surface.HasEvaluator || surface.MaxDisplacement > 0f || surface.HasCoverage || surface.HasLightEvaluator || surface.HasSurfaceLighting);
        if (entries.Length == 0 && !isEntryFreeStandardSurface)
        {
            throw InvalidManifest(typeName, assemblyName, $"program contract '{contract.Name}' has no generated entries.");
        }

        List<GeneratedShaderArtifact> artifacts = [];
        AddArtifact("Hlsl", "__AibouShaderHlslPath", "__AibouShaderHlslProfile");
        AddArtifact("Wgsl", "__AibouShaderWgslPath", null);
        foreach (var entry in entries)
        {
            foreach (var language in Enum.GetValues<ShaderLanguage>())
            {
                string field = EntryField(language, entry.AssetId);
                if (!sources.TryGetValue(field, out string? source))
                {
                    continue;
                }
                artifacts.Add(new GeneratedShaderArtifact(language, source, sources[field + "Path"],
                    language == ShaderLanguage.Hlsl ? sources[field + "Profile"] : null,
                    fingerprint: sources[field + "Fingerprint"], entryIds: [entry.AssetId]));
            }
        }
        if (artifacts.Count == 0)
        {
            throw InvalidManifest(typeName, assemblyName, $"program contract '{contract.Name}' has no generated shader artifacts.");
        }

        uint requiredFeatures = contract.RequiredFeatures |
            contract.Programs.Aggregate(0u, static (features, program) => features | program.RequiredFeatures);
        return new GeneratedShaderModule(
            contract.Name,
            artifacts,
            entries,
            (ShaderFeature)requiredFeatures,
            contract);

        void AddArtifact(string sourceField, string pathField, string? profileField)
        {
            if (!sources.TryGetValue(sourceField, out string? source))
            {
                return;
            }

            string path = sources[pathField];
            string? profile = profileField is null ? null : sources[profileField];
            artifacts.Add(sourceField == "Hlsl"
                ? new GeneratedShaderArtifact(ShaderLanguage.Hlsl, source, path, profile)
                : new GeneratedShaderArtifact(ShaderLanguage.Wgsl, source, path));
        }
    }

    private static bool HaveSameSources(
        IReadOnlyDictionary<string, string> left,
        IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out string? value) &&
            string.Equals(pair.Value, value, StringComparison.Ordinal));

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Shader assemblies are produced untrimmed, and their generated source members are discovered from those assemblies' metadata.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = "Shader assemblies are produced untrimmed, and their generated source members are discovered from those assemblies' metadata.")]
    private string ReadGeneratedString(
        string assemblyPath,
        string fullTypeName,
        string memberName,
        string typeName,
        string assemblyName)
    {
        string fullPath = Path.GetFullPath(assemblyPath);
        if (!_loadedAssemblies.TryGetValue(fullPath, out LoadedShaderAssembly? loaded))
        {
            var context = new ShaderAssemblyLoadContext(Path.GetDirectoryName(fullPath)!);
            Assembly assembly = context.LoadUnlocked(fullPath);
            loaded = new LoadedShaderAssembly(context, assembly);
            _loadedAssemblies.Add(fullPath, loaded);
        }

        Type? type = loaded.Assembly.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
        if (type is null)
        {
            throw InvalidManifest(typeName, assemblyName, $"cannot load generated shader type '{fullTypeName}'.");
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        string? value = type.GetProperty(memberName, flags)?.GetValue(null) as string ??
                        type.GetField(memberName, flags)?.GetValue(null) as string;
        if (value is null)
        {
            throw InvalidManifest(typeName, assemblyName, $"is missing generated '{memberName}'.");
        }

        return value;
    }

    private static string GetFullTypeName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        TypeDefinition type = reader.GetTypeDefinition(handle);
        string name = reader.GetString(type.Name);
        TypeDefinitionHandle declaringType = type.GetDeclaringType();
        if (!declaringType.IsNil)
        {
            return GetFullTypeName(reader, declaringType) + "+" + name;
        }

        string ns = reader.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private static string ReadOptionalConstant(MetadataReader reader, TypeDefinition type, string name)
    {
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = reader.GetFieldDefinition(handle);
            if (reader.StringComparer.Equals(field.Name, name) && !field.GetDefaultValue().IsNil)
            {
                Constant value = reader.GetConstant(field.GetDefaultValue());
                if (value.TypeCode != ConstantTypeCode.String)
                {
                    throw new InvalidDataException($"Generated shader metadata field '{name}' is not a string constant.");
                }
                BlobReader blob = reader.GetBlobReader(value.Value);
                return blob.ReadUTF16(blob.Length);
            }
        }

        return string.Empty;
    }

    private static string ReadConstant(
        MetadataReader reader,
        TypeDefinition type,
        string name,
        string typeName,
        string assemblyName)
    {
        string value = ReadOptionalConstant(reader, type, name);
        if (value.Length == 0)
        {
            throw InvalidManifest(
                typeName,
                assemblyName,
                $"is missing generated '{name}'. Rebuild with the matching Aibou shader generator.");
        }

        return value;
    }

    private static InvalidDataException InvalidManifest(
        string typeName,
        string assemblyName,
        string message,
        Exception? inner = null) =>
        new($"Shader '{typeName}' in '{assemblyName}' {message}", inner);

    private enum ShaderDeclaration
    {
        None,
        AibouShader,
        SourceModule,
        LibraryModule
    }

    private sealed record LoadedShaderAssembly(ShaderAssemblyLoadContext Context, Assembly Assembly);

    private sealed class ShaderAssemblyLoadContext(string directory) : AssemblyLoadContext(isCollectible: true)
    {
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2026",
            Justification = "Shader assemblies are produced untrimmed and loaded only by the content cooker.")]
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is not { } name)
            {
                return null;
            }

            string path = Path.Combine(directory, name + ".dll");
            return File.Exists(path) ? LoadUnlocked(path) : null;
        }

        // Loading by path would keep the file locked, so a build could not replace it.
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2026",
            Justification = "Shader assemblies are produced untrimmed and loaded only by the content cooker.")]
        public Assembly LoadUnlocked(string path)
        {
            using FileStream file = File.OpenRead(path);
            return LoadFromStream(file);
        }
    }
}
