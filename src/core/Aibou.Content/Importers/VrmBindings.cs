using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using static Aibou.Content.Assets.MaterialParameterNames;

namespace Aibou.Content.Importers;

/// <summary>Per-import resolver. No source indices or JSON elements escape into runtime assets.</summary>
internal sealed partial class VrmBindings
{
    private readonly JsonElement _root;
    private readonly JsonElement _vrm;
    private readonly bool _legacy;
    private readonly AibouModelPackage _package;
    private readonly IReadOnlyDictionary<int, int> _joints;
    private readonly List<(int Start, int Count)> _meshes = [];

    internal VrmBindings(JsonElement root, AibouModelPackage package, IReadOnlyDictionary<int, int> joints)
    {
        _root = root;
        _package = package;
        _joints = joints;
        var extensions = Get(root, "extensions");
        _legacy = Get(extensions, "VRMC_vrm").ValueKind == JsonValueKind.Undefined;
        _vrm = Get(extensions, _legacy ? "VRM" : "VRMC_vrm");
        int start = 0;
        foreach (var mesh in Items(root, "meshes"))
        {
            int count = Items(mesh, "primitives").Count();
            _meshes.Add((start, count));
            start += count;
        }
    }

    internal void Resolve(IReadOnlyDictionary<int, int> textures)
    {
        ConvertMaterials(textures);
        if (_vrm.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        ReadSprings();
        _package.Avatar = new AvatarDefinition
        {
            Metadata = Metadata(),
            Expressions = AvatarDefinition.ResolveNames(Expressions()),
            Constraints = Constraints().ToArray(),
            Springs = _springs.ToArray(),
            Colliders = _colliders.ToArray(),
            FirstPerson = FirstPerson(),
            LookAt = LookAt()
        };
    }

    private static JsonElement Get(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var result) ? result : default;

    private static IEnumerable<JsonElement> Items(JsonElement parent, string key) =>
        Get(parent, key) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : Array.Empty<JsonElement>();

    private static IEnumerable<JsonProperty> Fields(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object ? value.EnumerateObject() : Array.Empty<JsonProperty>();

    private static string Text(JsonElement value, string key, string fallback = "") =>
        Get(value, key) is { ValueKind: JsonValueKind.String } text ? text.GetString()! : fallback;

    private static int Index(JsonElement value, string key) =>
        Get(value, key) is { ValueKind: JsonValueKind.Number } number ? number.GetInt32() : -1;

    private static float Number(JsonElement value, string key, float fallback = 0) =>
        Get(value, key) is { ValueKind: JsonValueKind.Number } number ? number.GetSingle() : fallback;

    private static Vector2 Pair(JsonElement value, Vector2 fallback) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= 2
            ? new(value[0].GetSingle(), value[1].GetSingle()) : fallback;

    private static Vector3 Vector(JsonElement value, Vector3 fallback = default) => value.ValueKind switch
    {
        JsonValueKind.Array when value.GetArrayLength() >= 3 =>
            new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle()),
        JsonValueKind.Object => new(Number(value, "x"), Number(value, "y"), Number(value, "z")),
        _ => fallback
    };

    private static Vector4 Color(JsonElement value, float alpha = 1) =>
        new(Vector(value), value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= 4 ? value[3].GetSingle() : alpha);

    private Vector3 Direction(JsonElement value, Vector3 fallback = default)
    {
        Vector3 v = Vector(value, fallback);
        return _legacy ? new(-v.X, v.Y, -v.Z) : v;
    }

    private int Joint(int node) => _joints.TryGetValue(node, out int joint)
        ? joint : throw new InvalidDataException($"Missing avatar joint for node {node}.");

    private IEnumerable<int> Primitives(JsonElement reference)
    {
        int mesh = Index(reference, "mesh");
        if (!_legacy)
        {
            int node = Index(reference, "node");
            var nodes = _root.GetProperty("nodes");
            mesh = (uint)node < (uint)nodes.GetArrayLength() ? Index(nodes[node], "mesh") : -1;
        }
        if ((uint)mesh >= (uint)_meshes.Count)
        {
            yield break;
        }
        (int start, int count) = _meshes[mesh];
        for (int i = 0; i < count; i++)
        {
            yield return start + i;
        }
    }

    private AvatarMetadata Metadata()
    {
        var meta = Get(_vrm, "meta");
        string[] Strings(string key, string legacyKey) => _legacy
            ? Text(meta, legacyKey) is { Length: > 0 } text ? [text] : []
            : Items(meta, key).Select(v => v.GetString() ?? "").ToArray();

        var result = new AvatarMetadata
        {
            Format = _legacy ? "VRM0" : "VRM1",
            Name = Text(meta, _legacy ? "title" : "name", _package.Name),
            Version = Text(meta, "version"),
            Authors = Strings("authors", "author"),
            References = Strings("references", "reference"),
            CopyrightInformation = Text(meta, "copyrightInformation"),
            ContactInformation = Text(meta, "contactInformation"),
            ThirdPartyLicenses = Text(meta, "thirdPartyLicenses"),
            LicenseUrl = Text(meta, _legacy ? "otherLicenseUrl" : "licenseUrl")
        };
        foreach (var field in Fields(meta))
        {
            if (field.Name is "title" or "name" or "version" or "authors" or "author" or "reference" or "references"
                or "contactInformation" or "copyrightInformation" or "thirdPartyLicenses" or "texture" or "thumbnailImage")
            {
                continue;
            }
            result.Permissions[field.Name] = field.Value.ValueKind == JsonValueKind.String
                ? field.Value.GetString()! : field.Value.GetRawText();
        }
        return result;
    }

    private IEnumerable<AvatarExpression> Expressions()
    {
        if (!_legacy)
        {
            var expressions = Get(_vrm, "expressions");
            foreach (string section in new[] { "preset", "custom" })
            {
                foreach (var field in Fields(Get(expressions, section)))
                {
                    yield return Expression(field.Value, field.Name, section == "preset");
                }
            }
            yield break;
        }

        foreach (var group in Items(Get(_vrm, "blendShapeMaster"), "blendShapeGroups"))
        {
            string preset = Text(group, "presetName").ToUpperInvariant();
            string name = preset switch
            {
                "A" => "aa",
                "I" => "ih",
                "U" => "ou",
                "E" => "ee",
                "O" => "oh",
                "JOY" => "happy",
                "SORROW" => "sad",
                "FUN" => "relaxed",
                "ANGRY" => "angry",
                "NEUTRAL" => "neutral",
                "BLINK" => "blink",
                "BLINK_L" => "blinkLeft",
                "BLINK_R" => "blinkRight",
                "LOOKUP" => "lookUp",
                "LOOKDOWN" => "lookDown",
                "LOOKLEFT" => "lookLeft",
                "LOOKRIGHT" => "lookRight",
                "" or "UNKNOWN" => Text(group, "name"),
                _ => Text(group, "presetName")
            };
            yield return Expression(group, name, preset is not ("" or "UNKNOWN"));
        }
    }

    private AvatarExpression Expression(JsonElement source, string name, bool preset)
    {
        var morphs = new List<AvatarMorphBind>();
        var materials = new List<AvatarMaterialBind>();
        var textures = new List<AvatarTextureBind>();
        foreach (var bind in Items(source, _legacy ? "binds" : "morphTargetBinds"))
        {
            int index = Index(bind, "index");
            float weight = _legacy ? Number(bind, "weight", 100) / 100 : Number(bind, "weight", 1);
            foreach (int primitive in Primitives(bind))
            {
                if ((uint)index < (uint)_package.Meshes[primitive].MorphTargets.Length)
                {
                    morphs.Add(new(primitive, index, weight));
                }
            }
        }

        foreach (var bind in Items(source, _legacy ? "materialValues" : "materialColorBinds"))
        {
            int index = _legacy ? _package.Materials.FindIndex(m => m.Name == Text(bind, "materialName")) : Index(bind, "material");
            if ((uint)index >= (uint)_package.Materials.Count)
            {
                continue;
            }
            string key = Text(bind, _legacy ? "propertyName" : "type");
            var target = Get(bind, "targetValue");
            if (key == "_MainTex_ST")
            {
                Vector4 st = Color(target);
                textures.Add(new(index, new(st.X, st.Y), new(st.Z, 1 - st.Y - st.W)));
                continue;
            }
            string parameter = ColorParameter(key);
            materials.Add(new(index, parameter, Color(target, _package.Materials[index].GetVector(parameter).W)));
        }
        foreach (var bind in Items(source, "textureTransformBinds"))
        {
            int index = Index(bind, "material");
            if ((uint)index < (uint)_package.Materials.Count)
            {
                textures.Add(new(index, Pair(Get(bind, "scale"), Vector2.One), Pair(Get(bind, "offset"), Vector2.Zero)));
            }
        }
        AvatarOverride ReadOverride(string key) => Text(source, key) switch
        {
            "block" => AvatarOverride.Block,
            "blend" => AvatarOverride.Blend,
            _ => AvatarOverride.None
        };
        return new AvatarExpression
        {
            Name = name,
            IsPreset = preset,
            IsBinary = Get(source, "isBinary").ValueKind == JsonValueKind.True,
            OverrideBlink = ReadOverride("overrideBlink"),
            OverrideLookAt = ReadOverride("overrideLookAt"),
            OverrideMouth = ReadOverride("overrideMouth"),
            MorphBinds = morphs.ToArray(),
            MaterialBinds = materials.ToArray(),
            TextureBinds = textures.ToArray()
        };
    }

    private static string ColorParameter(string key) => key switch
    {
        "color" or "_Color" => BaseColor,
        "emissionColor" or "_EmissionColor" => Emissive,
        "shadeColor" or "_ShadeColor" => ShadeColor,
        "rimColor" or "_RimColor" => RimColor,
        "outlineColor" or "_OutlineColor" => OutlineColor,
        "matcapColor" or "_SphereAdd" => "matcapColor",
        _ => key
    };

    private AvatarFirstPerson? FirstPerson()
    {
        var first = Get(_vrm, "firstPerson");
        if (first.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var annotations = new List<AvatarMeshAnnotation>();
        foreach (var entry in Items(first, "meshAnnotations"))
        {
            var visibility = Text(entry, _legacy ? "firstPersonFlag" : "type").ToUpperInvariant() switch
            {
                "BOTH" => AvatarVisibility.Both,
                "FIRSTPERSONONLY" => AvatarVisibility.FirstPersonOnly,
                "THIRDPERSONONLY" => AvatarVisibility.ThirdPersonOnly,
                _ => AvatarVisibility.Auto
            };
            foreach (int primitive in Primitives(entry))
            {
                annotations.Add(new(primitive, visibility));
            }
        }
        int node = Index(first, "firstPersonBone");
        return new AvatarFirstPerson
        {
            JointIndex = node >= 0 ? Joint(node) : _package.Skeleton?.HeadBoneIndex ?? -1,
            Offset = _legacy ? Direction(Get(first, "firstPersonBoneOffset")) : Vector(Get(Get(_vrm, "lookAt"), "offsetFromHeadBone")),
            Annotations = annotations.ToArray()
        };
    }

    private AvatarLookAt? LookAt()
    {
        var gaze = Get(_vrm, _legacy ? "firstPerson" : "lookAt");
        if (gaze.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        bool expressions = _legacy ? Text(gaze, "lookAtTypeName") == "BlendShape" : Text(gaze, "type") == "expression";
        AvatarRangeMap Range(string suffix)
        {
            var range = Get(gaze, (_legacy ? "lookAt" : "rangeMap") + suffix);
            return new(Number(range, _legacy ? "xRange" : "inputMaxValue", 90),
                Number(range, _legacy ? "yRange" : "outputScale", expressions ? 1 : 10));
        }
        return new AvatarLookAt
        {
            UseExpressions = expressions,
            OffsetFromHead = Direction(Get(gaze, _legacy ? "firstPersonBoneOffset" : "offsetFromHeadBone")),
            HorizontalInner = Range("HorizontalInner"),
            HorizontalOuter = Range("HorizontalOuter"),
            VerticalUp = Range("VerticalUp"),
            VerticalDown = Range("VerticalDown")
        };
    }
}
