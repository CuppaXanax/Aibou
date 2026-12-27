using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal interface IOutputFormatListener
{
    void InvalidateOutputPipelines(RhiFormat previousFormat);
}
