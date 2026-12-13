using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

/// <summary>Defines the contract for shader compiler operations.</summary>
public interface IShaderCompiler
{
    /// <summary>Performs the compile operation.</summary>
    ShaderCompileResult Compile(ShaderCompileRequest request);
}
