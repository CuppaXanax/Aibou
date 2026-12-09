using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

public sealed record ShaderCompileResult(
    byte[] Bytecode,
    string PermutationKey,
    bool FromCache);
