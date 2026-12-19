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
                    Name = name,
                    IsPreset = expression.IsPreset,
                    IsBinary = expression.IsBinary,
                    OverrideBlink = expression.OverrideBlink,
                    OverrideLookAt = expression.OverrideLookAt,
                    OverrideMouth = expression.OverrideMouth,
                    MorphBinds = expression.MorphBinds,
                    MaterialBinds = expression.MaterialBinds,
                    TextureBinds = expression.TextureBinds,
                    BoneBinds = expression.BoneBinds
                };
            }
        }
        return expressions;
    }
}
