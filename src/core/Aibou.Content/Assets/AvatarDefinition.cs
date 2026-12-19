using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Resolved avatar data. Joint indices address the model skeleton, never source nodes.</summary>
public sealed class AvatarDefinition
{
    /// <summary>Source identity and license terms.</summary>
    public AvatarMetadata Metadata { get; init; } = new();
    /// <summary>Named presets and custom expressions in source order.</summary>
    public AvatarExpression[] Expressions { get; init; } = [];
    /// <summary>Root-to-tip secondary motion chains.</summary>
    public AvatarSpring[] Springs { get; init; } = [];
    /// <summary>Joint-local collision shapes shared by springs.</summary>
    public AvatarCollider[] Colliders { get; init; } = [];
    /// <summary>Joint constraints in declaration order.</summary>
    public AvatarConstraint[] Constraints { get; init; } = [];
    /// <summary>Optional bone or expression gaze mapping.</summary>
    public AvatarLookAt? LookAt { get; init; }
    /// <summary>Optional eye point and mesh visibility rules.</summary>
    public AvatarFirstPerson? FirstPerson { get; init; }

    internal static AvatarExpression[] ResolveNames(IEnumerable<AvatarExpression> source)
    {
        var expressions = source.ToArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Reserve canonical preset keys before disambiguating custom names without reordering the array.
        foreach (int i in Enumerable.Range(0, expressions.Length).OrderByDescending(i => expressions[i].IsPreset))
        {
            var expression = expressions[i];
            string stem = string.IsNullOrWhiteSpace(expression.Name) ? $"Expression_{i}" : expression.Name;
            string name = stem;
            for (int suffix = 2; !names.Add(name); suffix++)
            {
                name = $"{stem}#{suffix}";
            }
            if (name != expression.Name)
            {
                expressions[i] = new AvatarExpression
                {
                    Name = name, IsBinary = expression.IsBinary, OverrideBlink = expression.OverrideBlink,
                    OverrideLookAt = expression.OverrideLookAt, OverrideMouth = expression.OverrideMouth,
                    MorphBinds = expression.MorphBinds, MaterialBinds = expression.MaterialBinds,
                    TextureBinds = expression.TextureBinds, BoneBinds = expression.BoneBinds
                };
            }
        }
        return expressions;
    }
}

/// <summary>Source identity and unmodified license terms, keyed by the source permission names.</summary>
public sealed class AvatarMetadata
{
    /// <summary>Source family: VRM0, VRM1, PMX, or empty for a non-avatar.</summary>
    public string Format { get; init; } = string.Empty;
    /// <summary>Authored display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Authored avatar version or PMX file version.</summary>
    public string Version { get; init; } = string.Empty;
    /// <summary>Authored credits.</summary>
    public string[] Authors { get; init; } = [];
    /// <summary>Copyright notice.</summary>
    public string CopyrightInformation { get; init; } = string.Empty;
    /// <summary>Author contact information.</summary>
    public string ContactInformation { get; init; } = string.Empty;
    /// <summary>Reference texts or PMX comments.</summary>
    public string[] References { get; init; } = [];
    /// <summary>Licenses for incorporated third-party works.</summary>
    public string ThirdPartyLicenses { get; init; } = string.Empty;
    /// <summary>Authored license URL, if present.</summary>
    public string LicenseUrl { get; init; } = string.Empty;
    /// <summary>Original permission names and values, including lowercase boolean literals. Absence is not a grant.</summary>
    public Dictionary<string, string> Permissions { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Effect on an automatic expression category.</summary>
public enum AvatarOverride
{
    /// <summary>Leave the category untouched.</summary>
    None,
    /// <summary>Suppress the category while active.</summary>
    Block,
    /// <summary>Reduce the category by the active weight.</summary>
    Blend
}

/// <summary>Preset names follow VRM 1 spelling; custom names retain source spelling.</summary>
public sealed class AvatarExpression
{
    /// <summary>Case-insensitive expression identifier. Importers suffix conflicting custom names.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Whether this expression is a standardized VRM preset.</summary>
    public bool IsPreset { get; init; }
    /// <summary>Whether input weight should be thresholded rather than interpolated.</summary>
    public bool IsBinary { get; init; }
    /// <summary>Effect on blink presets.</summary>
    public AvatarOverride OverrideBlink { get; init; }
    /// <summary>Effect on look-at presets.</summary>
    public AvatarOverride OverrideLookAt { get; init; }
    /// <summary>Effect on mouth presets.</summary>
    public AvatarOverride OverrideMouth { get; init; }
    /// <summary>Weighted primitive-local morph targets.</summary>
    public AvatarMorphBind[] MorphBinds { get; init; } = [];
    /// <summary>Material vector targets.</summary>
    public AvatarMaterialBind[] MaterialBinds { get; init; } = [];
    /// <summary>Material UV targets.</summary>
    public AvatarTextureBind[] TextureBinds { get; init; } = [];
    /// <summary>Local joint offsets.</summary>
    public AvatarBoneBind[] BoneBinds { get; init; } = [];
}

/// <summary>MorphIndex is local to the indicated primitive.</summary>
public readonly record struct AvatarMorphBind(int PrimitiveIndex, int MorphIndex, float Weight);
/// <summary>Absolute material vector target in engine parameter space.</summary>
public readonly record struct AvatarMaterialBind(int MaterialIndex, string Parameter, Vector4 Target);
/// <summary>Absolute texture transform in glTF UV space.</summary>
public readonly record struct AvatarTextureBind(int MaterialIndex, Vector2 Scale, Vector2 Offset);
/// <summary>Local translation and rotation deltas relative to the animated pose.</summary>
public readonly record struct AvatarBoneBind(int JointIndex, Vector3 Translation, Quaternion Rotation);

/// <summary>Root to tip; the last joint is the endpoint. CenterJointIndex -1 means world space.</summary>
public sealed class AvatarSpring
{
    /// <summary>Source name or description.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Joint defining the simulation frame, or -1.</summary>
    public int CenterJointIndex { get; init; } = -1;
    /// <summary>Joint chain including its endpoint.</summary>
    public AvatarSpringJoint[] Joints { get; init; } = [];
    /// <summary>Flattened, unique indices into <see cref="AvatarDefinition.Colliders"/>.</summary>
    public int[] ColliderIndices { get; init; } = [];
}

/// <summary>Per-joint spring settings in normalized model space, using meters for distances.</summary>
public readonly record struct AvatarSpringJoint(int JointIndex, float HitRadius, float Stiffness, float GravityPower, Vector3 GravityDirection, float DragForce);
/// <summary>Joint-local sphere when Tail equals Offset, otherwise a capsule.</summary>
public readonly record struct AvatarCollider(int JointIndex, Vector3 Offset, Vector3 Tail, float Radius);
/// <summary>Joint rotation behavior.</summary>
public enum AvatarConstraintKind
{
    /// <summary>Inherit local rotation.</summary>
    Rotation,
    /// <summary>Inherit only twist around the chosen axis.</summary>
    Roll,
    /// <summary>Align the chosen axis toward the source.</summary>
    Aim
}
/// <summary>Axis is a signed unit vector in the destination joint's local space.</summary>
public readonly record struct AvatarConstraint(int JointIndex, int SourceJointIndex, AvatarConstraintKind Kind, Vector3 Axis, float Weight);

/// <summary>Clamped linear mapping from angle magnitude to gaze output.</summary>
public readonly record struct AvatarRangeMap(float InputMaxDegrees, float OutputScale);
/// <summary>Output scales are degrees for bone gaze or expression weights for expression gaze.</summary>
public sealed class AvatarLookAt
{
    /// <summary>Drive directional presets instead of eye joints.</summary>
    public bool UseExpressions { get; init; }
    /// <summary>Gaze origin in head-local meters.</summary>
    public Vector3 OffsetFromHead { get; init; }
    /// <summary>Inward eye rotation mapping.</summary>
    public AvatarRangeMap HorizontalInner { get; init; } = new(90, 10);
    /// <summary>Outward eye rotation mapping.</summary>
    public AvatarRangeMap HorizontalOuter { get; init; } = new(90, 10);
    /// <summary>Upward eye rotation mapping.</summary>
    public AvatarRangeMap VerticalUp { get; init; } = new(90, 10);
    /// <summary>Downward eye rotation mapping.</summary>
    public AvatarRangeMap VerticalDown { get; init; } = new(90, 10);
}

/// <summary>View-dependent primitive visibility.</summary>
public enum AvatarVisibility
{
    /// <summary>Use head skinning to determine visibility.</summary>
    Auto,
    /// <summary>Show in both views.</summary>
    Both,
    /// <summary>Only visible from the avatar's perspective.</summary>
    FirstPersonOnly,
    /// <summary>Only visible from outside the avatar.</summary>
    ThirdPersonOnly
}
/// <summary>Visibility rule for a model primitive.</summary>
public readonly record struct AvatarMeshAnnotation(int PrimitiveIndex, AvatarVisibility Visibility);
/// <summary>First-person view settings.</summary>
public sealed class AvatarFirstPerson
{
    /// <summary>View origin joint, or -1 if unavailable.</summary>
    public int JointIndex { get; init; } = -1;
    /// <summary>Joint-local view offset in meters.</summary>
    public Vector3 Offset { get; init; }
    /// <summary>Explicit visibility annotations.</summary>
    public AvatarMeshAnnotation[] Annotations { get; init; } = [];
}
