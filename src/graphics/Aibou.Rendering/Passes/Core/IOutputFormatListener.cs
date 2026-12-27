using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal interface IOutputFormatListener
{
    void InvalidateOutputPipelines(RHIFormat previousFormat);
}
