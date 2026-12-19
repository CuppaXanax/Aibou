using System.Text.Json;
using Aibou.Content.Assets;

namespace Aibou.Content.Importers;

internal interface IGltfBindingHandler
{
    IEnumerable<int> GetAdditionalJoints(JsonElement root);
    void ResolveBindings(JsonElement root, AibouModelPackage package,
        IReadOnlyDictionary<int, int> joints, IReadOnlyDictionary<int, int> textures);
}

/// <summary>
/// Extension hook allowing format-specific importers (such as <see cref="VrmAssetImporter"/>) to compose
/// <see cref="GltfAssetImporter"/> and interpret custom glTF 2.0 JSON extensions without coupling them into the core glTF parser.
/// </summary>
public interface IGltfExtensionHandler
{
    /// <summary>
    /// Returns <see langword="true"/> when the document requires a 180-degree Y-axis root orientation normalization
    /// (for example, legacy VRM 0.x assets authored facing +Z).
    /// </summary>
    /// <param name="root">Root JSON element of the glTF document.</param>
    bool ShouldRotateRoot180Y(JsonElement root) => false;

    /// <summary>
    /// Invoked after a standard glTF PBR material has been parsed so extensions can apply additional shading models or parameters.
    /// </summary>
    /// <param name="materialElement">Source JSON element for the glTF material.</param>
    /// <param name="material">Runtime material populated with base glTF PBR parameters.</param>
    /// <returns>The original or replacement <see cref="AibouMaterial"/>.</returns>
    AibouMaterial OnMaterialParsed(JsonElement materialElement, AibouMaterial material) => material;

    /// <summary>
    /// Invoked after textures, materials, and meshes have been parsed and before skeleton construction,
    /// allowing extensions to populate humanoid bone mappings and model metadata (such as facial expressions).
    /// </summary>
    /// <param name="root">Root JSON element of the glTF document.</param>
    /// <param name="package">Partially populated <see cref="AibouModelPackage"/>.</param>
    /// <param name="humanoidBoneMap">Map from glTF node index to canonical humanoid bone name.</param>
    void OnDocumentParsed(JsonElement root, AibouModelPackage package, IDictionary<int, string> humanoidBoneMap)
    {
    }
}
