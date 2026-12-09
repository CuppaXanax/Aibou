using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Rhi;

public interface IShaderCompiler
{
    ShaderCompileResult Compile(ShaderCompileRequest request);
}
