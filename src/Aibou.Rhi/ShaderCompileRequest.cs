using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

public sealed record ShaderCompileRequest(
    string Name,
    string HlslSource,
    string EntryPoint,
    ShaderStage Stage,
    IReadOnlyDictionary<string, string>? Defines = null,
    string TargetProfile = "6_0");
