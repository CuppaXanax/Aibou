using Aibou.Content.Assets;

namespace Aibou.Content;

internal sealed class ContentDependencyTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<uint, HashSet<uint>> _textureToMaterials = new();
    private readonly Dictionary<uint, HashSet<uint>> _materialToTextures = new();
    private readonly Dictionary<uint, HashSet<uint>> _materialToModels = new();
    private readonly Dictionary<uint, HashSet<uint>> _meshToModels = new();
    private readonly Dictionary<uint, HashSet<uint>> _textureToModels = new();
    private readonly Dictionary<uint, (uint[] Meshes, uint[] Materials, uint[] Textures)> _modelDependencies = new();

    internal void RecordMaterial(uint materialId, AibouMaterial material)
    {
        lock (_gate)
        {
            if (_materialToTextures.TryGetValue(materialId, out var oldTextures))
            {
                foreach (uint textureId in oldTextures)
                {
                    if (_textureToMaterials.TryGetValue(textureId, out var materials))
                    {
                        materials.Remove(materialId);
                    }
                }

                oldTextures.Clear();
            }

            foreach (var (_, handle) in material.Textures)
            {
                if (!handle.IsValid)
                {
                    continue;
                }

                if (!_textureToMaterials.TryGetValue(handle.Id, out var materials))
                {
                    _textureToMaterials[handle.Id] = materials = [];
                }

                materials.Add(materialId);
                if (oldTextures is null)
                {
                    _materialToTextures[materialId] = oldTextures = [];
                }

                oldTextures.Add(handle.Id);
            }
        }
    }

    internal void ClearMaterial(uint materialId) => RecordMaterial(materialId, new AibouMaterial());

    internal void RecordModel(
        uint modelId,
        AssetHandle<AibouMesh>[] meshes,
        AssetHandle<AibouMaterial>[] materials,
        uint[] textureIds)
    {
        lock (_gate)
        {
            RemoveModelLinks(modelId);
            var meshIds = new uint[meshes.Length];
            for (int i = 0; i < meshes.Length; i++)
            {
                uint id = meshes[i].Id;
                meshIds[i] = id;
                if (id != 0)
                {
                    Add(_meshToModels, id, modelId);
                }
            }

            var materialIds = new uint[materials.Length];
            for (int i = 0; i < materials.Length; i++)
            {
                uint id = materials[i].Id;
                materialIds[i] = id;
                if (id != 0)
                {
                    Add(_materialToModels, id, modelId);
                }
            }

            foreach (uint id in textureIds)
            {
                if (id != 0)
                {
                    Add(_textureToModels, id, modelId);
                }
            }

            _modelDependencies[modelId] = (meshIds, materialIds, textureIds);
        }
    }

    internal (uint[] Meshes, uint[] Materials, uint[] Textures) RemoveModel(
        uint modelId,
        uint[] fallbackMeshes,
        uint[] fallbackMaterials)
    {
        lock (_gate)
        {
            var dependencies = _modelDependencies.TryGetValue(modelId, out var found)
                ? found
                : (fallbackMeshes, fallbackMaterials, Array.Empty<uint>());
            RemoveModelLinks(modelId);
            return dependencies;
        }
    }

    internal bool IsMeshReferenced(uint id)
    {
        lock (_gate)
        {
            return HasUsers(_meshToModels, id);
        }
    }
    internal bool IsMaterialReferenced(uint id)
    {
        lock (_gate)
        {
            return HasUsers(_materialToModels, id);
        }
    }
    internal bool IsTextureReferenced(uint id)
    {
        lock (_gate)
        {
            return HasUsers(_textureToModels, id) || HasUsers(_textureToMaterials, id);
        }
    }

    internal (uint[] Materials, uint[] Models) GetTextureDependents(uint id)
    {
        lock (_gate)
        {
            return (Copy(_textureToMaterials, id), Copy(_textureToModels, id));
        }
    }

    internal uint[] GetMaterialDependents(uint id)
    {
        lock (_gate)
        {
            return Copy(_materialToModels, id);
        }
    }
    internal uint[] GetMeshDependents(uint id)
    {
        lock (_gate)
        {
            return Copy(_meshToModels, id);
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _textureToMaterials.Clear();
            _materialToTextures.Clear();
            _materialToModels.Clear();
            _meshToModels.Clear();
            _textureToModels.Clear();
            _modelDependencies.Clear();
        }
    }

    private void RemoveModelLinks(uint id)
    {
        if (!_modelDependencies.Remove(id, out var previous))
        {
            return;
        }

        RemoveUsers(_meshToModels, previous.Meshes, id);
        RemoveUsers(_materialToModels, previous.Materials, id);
        RemoveUsers(_textureToModels, previous.Textures, id);
    }

    private static void Add(Dictionary<uint, HashSet<uint>> map, uint key, uint value)
    {
        if (!map.TryGetValue(key, out var users))
        {
            map[key] = users = [];
        }

        users.Add(value);
    }

    private static void RemoveUsers(Dictionary<uint, HashSet<uint>> map, uint[] ids, uint user)
    {
        foreach (uint id in ids)
        {
            if (map.TryGetValue(id, out var users))
            {
                users.Remove(user);
            }
        }
    }

    private static bool HasUsers(Dictionary<uint, HashSet<uint>> map, uint id) =>
        map.TryGetValue(id, out var users) && users.Count != 0;

    private static uint[] Copy(Dictionary<uint, HashSet<uint>> map, uint id) =>
        map.TryGetValue(id, out var users) && users.Count > 0 ? [.. users] : [];
}
