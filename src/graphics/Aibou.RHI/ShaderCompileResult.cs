using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI;

/// <summary>Represents the compiled bytecode output of a shader compilation request.</summary>
/// <param name="Bytecode">The compiled shader bytecode.</param>
/// <param name="PermutationKey">The cache permutation key.</param>
/// <param name="FromCache">Whether the bytecode was retrieved from cache.</param>
public sealed record ShaderCompileResult(
    byte[] Bytecode,
    string PermutationKey,
    bool FromCache);
