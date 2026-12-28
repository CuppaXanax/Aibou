using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Generated;
using BuiltIn = Aibou.Rendering.Shaders.BuiltIn;

namespace Aibou.Rendering;

internal static class SpriteShaderRequests
{
    internal static IReadOnlyList<ShaderCompileRequest> SpriteBatch(
        RHIShaderTarget target,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        GeneratedShaderModule module = BuiltIn.SpriteBatchShader.Module;
        return
        [
            GeneratedShaderModuleCompilation.CreateShaderCompileRequest(
                module, target, BuiltIn.SpriteBatchShader.Entries.SpriteVS, "AibouSpriteVS", null, overrides, fallback),
            GeneratedShaderModuleCompilation.CreateShaderCompileRequest(
                module, target, BuiltIn.SpriteBatchShader.Entries.SpritePS, "AibouSpritePS", null, overrides, fallback)
        ];
    }

    internal static ShaderCompileRequest SpriteBatchUInt(RHIShaderTarget target) =>
        BuiltIn.SpriteBatchUIntShader.Module.CreateShaderCompileRequest(
            target, BuiltIn.SpriteBatchUIntShader.Entries.SpriteUIntPS, "AibouSpriteUIntPS");
}
