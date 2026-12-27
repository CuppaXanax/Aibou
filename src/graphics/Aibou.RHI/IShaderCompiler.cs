using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI;

/// <summary>Defines the contract for shader compiler operations.</summary>
public interface IShaderCompiler
{
    /// <summary>Compiles the supplied source into the requested shader stage.</summary>
    ShaderCompileResult Compile(ShaderCompileRequest request);
}
