namespace Aibou.Rendering.Anime;

/// <summary>Declares a static, parameterless character builder for the desktop cooker.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CharacterModelAttribute(string name) : Attribute
{
    /// <summary>Stable model identifier, independent of the method and project names.</summary>
    public string Name { get; } = name;
    /// <summary>Also export a binary glTF alongside the cook output.</summary>
    public bool Glb { get; init; }
    /// <summary>Also export a VRM 1 avatar; supply Author and License.</summary>
    public bool Vrm { get; init; }
    /// <summary>Avatar author for VRM metadata.</summary>
    public string? Author { get; init; }
    /// <summary>URL for additional avatar license conditions.</summary>
    public string? License { get; init; }
}
