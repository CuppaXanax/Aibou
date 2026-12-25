using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Rendering;
using Aibou.Rendering.Shaders.Modules;
using Xunit;

namespace Aibou.UnitTests;

public sealed class LocalLightGpuLayoutTests
{
    [Fact]
    public void LocalLightControls_AreAppendedWithoutChangingExistingFieldOffsets()
    {
        Assert.Equal(80, Unsafe.SizeOf<LocalLightGpuData>());
        Assert.Equal(64, Marshal.OffsetOf<LocalLightGpuData>(nameof(LocalLightGpuData.Controls)).ToInt32());

        Assert.Equal(80, Unsafe.SizeOf<BindingsModule.LocalLightData>());
        Assert.Equal(64, Marshal.OffsetOf<BindingsModule.LocalLightData>(nameof(BindingsModule.LocalLightData.Controls)).ToInt32());
    }
}
