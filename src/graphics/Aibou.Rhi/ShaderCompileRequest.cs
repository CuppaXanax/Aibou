using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

/// <summary>
/// Describes a shader source and entry point for the active graphics backend.
/// </summary>
public sealed record ShaderCompileRequest(
    string Name,
    string Source,
    string EntryPoint,
    ShaderStage Stage,
    IReadOnlyDictionary<string, string>? Defines = null,
    string TargetProfile = "6_0");
