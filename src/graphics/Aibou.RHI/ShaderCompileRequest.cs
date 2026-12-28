using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI;

/// <summary>
/// Describes a shader source and entry point for the active graphics backend, optionally with a stable program key.
/// </summary>
public sealed record ShaderCompileRequest(
    string Name,
    string Source,
    string EntryPoint,
    ShaderStage Stage,
    IReadOnlyDictionary<string, string>? Defines = null,
    string TargetProfile = "6_0",
    ShaderProgramKey? ProgramKey = null)
{
    /// <summary>Gets the optional device capabilities required to select this request.</summary>
    public ShaderCompileRequirements Requirements { get; init; }

    /// <summary>Preserves the original low-level compile request constructor signature.</summary>
    public ShaderCompileRequest(
        string Name,
        string Source,
        string EntryPoint,
        ShaderStage Stage,
        IReadOnlyDictionary<string, string>? Defines,
        string TargetProfile)
        : this(Name, Source, EntryPoint, Stage, Defines, TargetProfile, ProgramKey: null)
    {
    }

    /// <summary>Preserves the original six-value deconstruction shape.</summary>
    public void Deconstruct(
        out string Name,
        out string Source,
        out string EntryPoint,
        out ShaderStage Stage,
        out IReadOnlyDictionary<string, string>? Defines,
        out string TargetProfile)
    {
        Name = this.Name;
        Source = this.Source;
        EntryPoint = this.EntryPoint;
        Stage = this.Stage;
        Defines = this.Defines;
        TargetProfile = this.TargetProfile;
    }
}
