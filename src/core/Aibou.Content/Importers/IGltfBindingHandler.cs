using System.Text.Json;

namespace Aibou.Content.Importers;

internal interface IGltfBindingHandler
{
    IEnumerable<int> GetAdditionalJoints(JsonElement root);
    void ResolveBindings(JsonElement root, AibouModelPackage package,
        IReadOnlyDictionary<int, int> joints, IReadOnlyDictionary<int, int> textures);
}
