using System.Numerics;
using Aibou.Rendering.Lighting;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class HdrEnvironmentGpuData : IDisposable
{
    private IRHIDevice? _device;
    private HdrEnvironment? _environment;
    private RHIBufferHandle _pixels = RHIBufferHandle.Invalid;
    private Vector4[] _pixelStaging = [];

    internal uint Width => (uint)(_environment?.Width ?? 0);
    internal uint Height => (uint)(_environment?.Height ?? 0);

    internal uint BufferIndex => _device is not null && _pixels.IsValid
        ? _device.GetBindlessIndex(_pixels).Index
        : uint.MaxValue;

    internal void Update(
        IRHIDevice device,
        HdrEnvironment? environment,
        RHIDeviceCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        RHIDeviceCapabilities effectiveCapabilities = capabilities ?? device.Capabilities;
        if (environment is not null && effectiveCapabilities.BindlessTier < 2)
        {
            throw new NotSupportedException(
                $"HDR environment rendering requires bindless structured-buffer support (BindlessTier >= 2); " +
                $"the effective device capabilities report tier {effectiveCapabilities.BindlessTier}.");
        }

        if (ReferenceEquals(_device, device) && ReferenceEquals(_environment, environment))
        {
            return;
        }

        Release();
        if (environment is null)
        {
            _device = device;
            return;
        }

        HdrEnvironmentLighting.ValidateEnvironment(environment);
        ReadOnlySpan<Vector3> source = environment.Pixels.Span;
        if (_pixelStaging.Length < source.Length)
        {
            Array.Resize(ref _pixelStaging, source.Length);
        }

        Span<Vector4> pixels = _pixelStaging.AsSpan(0, source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            pixels[i] = new Vector4(source[i], 1.0f);
        }

        ulong sizeBytes = checked((ulong)source.Length * (ulong)sizeof(float) * 4UL);
        RHIBufferHandle pixelsBuffer = device.CreateBuffer(new RHIBufferDesc(
            sizeBytes,
            RHIBufferUsage.ShaderResource,
            RHIHeapType.Upload,
            StructureStrideBytes: 16,
            DebugName: "HdrEnvironmentPixels"));
        try
        {
            device.UploadBufferData<Vector4>(pixelsBuffer, pixels);
        }
        catch
        {
            device.DestroyBuffer(pixelsBuffer);
            throw;
        }

        _device = device;
        _environment = environment;
        _pixels = pixelsBuffer;
    }

    public void Dispose() => Release();

    private void Release()
    {
        if (_device is not null && _pixels.IsValid)
        {
            _device.DestroyBuffer(_pixels);
        }

        _pixels = RHIBufferHandle.Invalid;
        _environment = null;
        _device = null;
    }
}
