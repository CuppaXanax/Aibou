using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiDeviceCapabilities(
    string AdapterName,
    ulong DedicatedVideoMemoryBytes,
    bool IsSoftwareAdapter,
    int ShaderModelMajor,
    int ShaderModelMinor,
    int BindlessTier,
    int MeshShaderTier,
    int RayTracingTier,
    bool SupportsIndirectDraw,
    bool SupportsWaveOps);
