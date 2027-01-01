using System.Collections.Concurrent;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.Shaders.Cooker;

namespace Aibou.Cooker;

/// <summary>Compiles a shader set on every available job and produces the same archive as <see cref="ShaderSetCooker"/>.</summary>
internal static class ParallelShaderSetCooker
{
    // Each waiting request holds its source, often a few hundred kilobytes.
    private const int MaxWaitingRequests = 512;

    public static byte[] Cook(
        ShaderSet shaderSet,
        string format,
        RHIShaderTarget target,
        IShaderSourceProvider sources,
        IShaderCompiler compiler,
        ShaderVariantArchiveMetadata metadata,
        CookJobs jobs)
    {
        if (jobs.Count == 1)
        {
            return ShaderSetCooker.Cook(shaderSet, format, target, sources, compiler, metadata);
        }

        // The first pass records a token for each variant while the real compiles run. The second swaps in the results.
        var planner = new PlanningCompiler(compiler, jobs.CreateQueue(MaxWaitingRequests));
        byte[] plannedBytes;
        try
        {
            plannedBytes = ShaderSetCooker.Cook(shaderSet, format, target, sources, planner, metadata);
        }
        catch
        {
            // A shader that failed to compile was requested before whatever stopped the planning.
            planner.Complete();
            throw;
        }

        planner.Complete();
        ShaderVariantArchive planned = ShaderVariantArchive.Open(format, plannedBytes);
        ShaderVariantArchive archive = ShaderVariantArchive.Capture(format, planner.Results, metadata);
        foreach (string identity in planned.VariantIdentities)
        {
            byte[] token = planned.Resolve(identity, static () => throw new InvalidOperationException()).Bytecode;
            archive.Resolve(identity, () => new ShaderCompileRequest(Convert.ToHexString(token), string.Empty, string.Empty, default));
        }

        return archive.ToArray();
    }

    private sealed class PlanningCompiler(IShaderCompiler compiler, CookJobs.Queue queue) : IShaderCompiler
    {
        private readonly HashSet<string> _requested = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, Lazy<ShaderCompileResult>> _results = new(StringComparer.Ordinal);

        public IShaderCompiler Results => new CompiledResults(_results);

        public ShaderCompileResult Compile(ShaderCompileRequest request)
        {
            byte[] token = ReachableHlslCompiler.Hash(request);
            string key = Convert.ToHexString(token);
            if (_requested.Add(key))
            {
                queue.Add(() =>
                {
                    bool isFirst = true;
                    Lazy<ShaderCompileResult> result = compiler is ReachableHlslCompiler shared
                        ? shared.Share(request, out isFirst)
                        : new(() => compiler.Compile(request));
                    _results[key] = result;
                    if (isFirst)
                    {
                        _ = result.Value;
                    }
                });
            }

            return new ShaderCompileResult(token, key, FromCache: false);
        }

        public void Complete() => queue.Complete();
    }

    private sealed class CompiledResults(ConcurrentDictionary<string, Lazy<ShaderCompileResult>> results) : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) => results[request.Name].Value;
    }
}
