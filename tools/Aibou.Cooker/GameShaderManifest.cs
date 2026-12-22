using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Aibou.Rendering.Shaders;
using Aibou.Shaders;

namespace Aibou.Cooker;

/// <summary>Reads the generator's cook descriptors from untrimmed assemblies without loading them.</summary>
internal sealed class GameShaderManifest
{
    public SortedDictionary<string, GeneratedShaderModule> Modules { get; } = new(StringComparer.Ordinal);
    public string Identity { get; }

    public GameShaderManifest(IEnumerable<string> assemblies)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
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
                if (!type.GetCustomAttributes().Any(h => IsShader(reader, h)))
                {
                    continue;
                }
                string descriptor = ReadConstant(reader, type, "__AibouShaderManifest");
                if (descriptor.Length == 0)
                {
                    continue; // Preprocessor template, not a standalone module.
                }
                GeneratedShaderModule module = Decode(reader, type, descriptor);
                if (BuiltInShaders.FindModule(module.Name) is not null || !Modules.TryAdd(module.Name, module))
                {
                    throw new InvalidDataException($"Duplicate shader module '{module.Name}' in '{path}'. Shader names must be unique.");
                }
                writer.Write(descriptor);
                foreach (GeneratedShaderArtifact artifact in module.Artifacts)
                {
                    writer.Write(artifact.Source);
                }
            }
        }
        Identity = Convert.ToHexString(SHA256.HashData(data.GetBuffer().AsSpan(0, (int)data.Length)));
    }

    private static bool IsShader(MetadataReader reader, CustomAttributeHandle handle)
    {
        EntityHandle constructor = reader.GetCustomAttribute(handle).Constructor;
        if (constructor.Kind != HandleKind.MemberReference)
        {
            return false;
        }
        EntityHandle parent = reader.GetMemberReference((MemberReferenceHandle)constructor).Parent;
        if (parent.Kind != HandleKind.TypeReference)
        {
            return false;
        }
        TypeReference type = reader.GetTypeReference((TypeReferenceHandle)parent);
        return reader.StringComparer.Equals(type.Name, "AibouShaderAttribute") &&
            reader.StringComparer.Equals(type.Namespace, "Aibou.Shaders");
    }

    private static string ReadConstant(MetadataReader reader, TypeDefinition type, string name)
    {
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = reader.GetFieldDefinition(handle);
            if (reader.StringComparer.Equals(field.Name, name) && !field.GetDefaultValue().IsNil)
            {
                Constant value = reader.GetConstant(field.GetDefaultValue());
                BlobReader blob = reader.GetBlobReader(value.Value);
                return blob.ReadUTF16(blob.Length);
            }
        }
        throw new InvalidDataException(
            $"Shader '{reader.GetString(type.Name)}' in '{reader.GetString(reader.GetAssemblyDefinition().Name)}' is missing generated '{name}'. Rebuild with the matching Aibou shader generator.");
    }

    private static GeneratedShaderModule Decode(MetadataReader reader, TypeDefinition type, string descriptor)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(descriptor));
        using var input = new BinaryReader(stream, Encoding.UTF8);
        if (input.ReadByte() != 1)
        {
            throw new InvalidDataException($"Unsupported shader manifest for '{reader.GetString(type.Name)}'. Rebuild with the matching Aibou SDK.");
        }
        string name = input.ReadString();
        ShaderFeature features = (ShaderFeature)input.ReadInt32();
        string hlslPath = input.ReadString();
        string wgslPath = input.ReadString();
        string profile = input.ReadString();
        List<GeneratedShaderArtifact> artifacts = [];
        if (hlslPath.Length != 0)
        {
            artifacts.Add(new(ShaderLanguage.Hlsl, ReadConstant(reader, type, "Hlsl"), hlslPath, profile));
        }
        if (wgslPath.Length != 0)
        {
            artifacts.Add(new(ShaderLanguage.Wgsl, ReadConstant(reader, type, "Wgsl"), wgslPath));
        }
        List<GeneratedShaderEntry> entries = [];
        while (stream.Position < stream.Length)
        {
            entries.Add(new(input.ReadString(), (ShaderStageKind)input.ReadInt32(), input.ReadInt32(),
                input.ReadInt32(), input.ReadInt32(), (ShaderFeature)input.ReadInt32()));
        }
        if (entries.Count == 0)
        {
            throw new InvalidDataException($"Shader module '{name}' has no generated entries.");
        }
        return new GeneratedShaderModule(name, artifacts, entries, features);
    }
}
