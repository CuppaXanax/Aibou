using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Memory;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_FEATURE_LEVEL;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CPU_PAGE_PROPERTY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DEPTH_WRITE_MASK;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FEATURE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILL_MODE;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INDIRECT_ARGUMENT_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_MEMORY_POOL;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_LAYOUT;
using static TerraFX.Interop.DirectX.DXGI_ADAPTER_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;

namespace Aibou.RHI.D3D12;

public sealed unsafe partial class D3D12RHIDevice
{
    private long GetSwapChainAllocationBytes(uint width, uint height, RHIFormat format)
    {
        if (_budgets is null)
        {
            return 0;
        }

        D3D12_RESOURCE_DESC desc = new()
        {
            Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            Width = width,
            Height = height,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = ToDxgiFormat(format),
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN,
            Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET
        };
        ulong bytesPerBuffer = GetResourceAllocationBytes(in desc);
        return checked((long)checked(bytesPerBuffer * (ulong)FrameLatency));
    }

    private void ReleaseSwapChainAllocation()
    {
        if (_swapChainAllocationBytes != 0)
        {
            _budgets?.RecordRelease(MemoryDomain.GpuResident, _swapChainAllocationBytes);
            _swapChainAllocationBytes = 0;
        }
    }

    private void CreateOffscreenBackBuffer(uint width, uint height)
    {
        if (_offscreenBackBuffer.IsValid)
        {
            DestroyTexture(_offscreenBackBuffer);
        }

        _offscreenBackBuffer = CreateTexture(new RHITextureDesc(
            width, height,
            RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc,
            DebugName: "OffscreenBackBuffer"));
    }
    /// <summary>Configures the window swap chain.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "DXGI creation APIs populate native output pointers.")]
    public void ConfigureSwapChain(nint windowHandle, uint width, uint height)
    {
        WaitIdle();
        _backBufferWidth = width;
        _backBufferHeight = height;
        if (_displayCapabilitiesWindowHandle != windowHandle)
        {
            _displayCapabilitiesWindowHandle = windowHandle;
            _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
                supportsSdrSrgb: true, supportsHdr10Pq: false, supportsScRgb: false);
        }

        if (windowHandle == nint.Zero)
        {
            _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
            _actualDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
            _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
                supportsSdrSrgb: true, supportsHdr10Pq: false, supportsScRgb: false);
            CreateOffscreenBackBuffer(width, height);
            return;
        }

        if (_swapChain != null)
        {
            for (int i = 0; i < FrameLatency; i++)
            {
                if (_swapChainTextures[i].IsValid)
                {
                    DestroyTexture(_swapChainTextures[i]);
                }

                _swapChainTextures[i] = RHITextureHandle.Invalid;
            }

            FlushDeferredReleases(ulong.MaxValue);
            _swapChain->Release();
            _swapChain = null;
            ReleaseSwapChainAllocation();
        }

        _rtvSlots.EnsureAvailable(FrameLatency);
        _tearingSupported = QueryTearingSupport();
        uint swapChainFlags = _tearingSupported ? (uint)DXGI_SWAP_CHAIN_FLAG.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;

        var scDesc = new DXGI_SWAP_CHAIN_DESC1
        {
            Width = width,
            Height = height,
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            BufferUsage = DXGI.DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = (uint)FrameLatency,
            SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD,
            Flags = swapChainFlags
        };

        long reservedSwapChainBytes = 0;
        IDXGISwapChain1* sc1 = null;
        IDXGISwapChain3* sc3 = null;
        try
        {
            Marshal.ThrowExceptionForHR(_factory->CreateSwapChainForHwnd(
                (IUnknown*)_graphicsQueue,
                (HWND)windowHandle,
                &scDesc, null, null, &sc1));

            Guid sc3Guid = typeof(IDXGISwapChain3).GUID;
            Marshal.ThrowExceptionForHR(sc1->QueryInterface(&sc3Guid, (void**)&sc3));
            sc1->Release();
            sc1 = null;
            _swapChain = sc3;
            sc3 = null;

            _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
            NegotiateSwapChainOutput(width, height, swapChainFlags);
            reservedSwapChainBytes = GetSwapChainAllocationBytes(width, height, _backBufferFormat);
            _budgets?.RecordAllocation(MemoryDomain.GpuResident, reservedSwapChainBytes);

            Guid resGuid = typeof(ID3D12Resource).GUID;
            for (uint i = 0; i < FrameLatency; i++)
            {
                ID3D12Resource* bb = null;
                Marshal.ThrowExceptionForHR(_swapChain->GetBuffer(i, &resGuid, (void**)&bb));
                int rtvIdx = _rtvSlots.Allocate();
                var rtvHandle = GetRtvCpuHandle(rtvIdx);
                _device->CreateRenderTargetView(bb, null, rtvHandle);

                uint id = _textures.Allocate();
                _textures[id] = new TextureEntry
                {
                    Resource = bb,
                    Width = width,
                    Height = height,
                    SampleCount = 1,
                    Format = _backBufferFormat,
                    Usage = RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc,
                    RtvIndex = rtvIdx,
                    DsvIndex = -1,
                    BindlessIndex = BindlessDescriptorIndex.Invalid,
                    BindlessUavIndex = BindlessDescriptorIndex.Invalid,
                    IsSwapChainBackBuffer = true,
                    Active = true
                };
                _swapChainTextures[i] = new RHITextureHandle(id);
            }

            _swapChainAllocationBytes = reservedSwapChainBytes;
        }
        catch
        {
            if (sc1 != null)
            {
                sc1->Release();
            }

            if (sc3 != null)
            {
                sc3->Release();
            }

            if (_swapChain != null)
            {
                for (int i = 0; i < FrameLatency; i++)
                {
                    if (_swapChainTextures[i].IsValid)
                    {
                        DestroyTexture(_swapChainTextures[i]);
                        _swapChainTextures[i] = RHITextureHandle.Invalid;
                    }
                }

                FlushDeferredReleases(ulong.MaxValue);
                _swapChain->Release();
                _swapChain = null;
            }

            _budgets?.RecordRelease(MemoryDomain.GpuResident, reservedSwapChainBytes);
            throw;
        }
    }

    /// <inheritdoc />
    public RHIDisplayOutputMode ConfigureSwapChain(
        nint windowHandle,
        uint width,
        uint height,
        RHIDisplayOutputMode requestedOutputMode)
    {
        if ((byte)requestedOutputMode > (byte)RHIDisplayOutputMode.ScRgb)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedOutputMode));
        }
        _requestedDisplayOutputMode = requestedOutputMode;
        ConfigureSwapChain(windowHandle, width, height);
        return _actualDisplayOutputMode;
    }

    private void NegotiateSwapChainOutput(uint width, uint height, uint swapChainFlags)
    {
        bool sdr = IsColorSpaceSupported(0);
        if (_requestedDisplayOutputMode == RHIDisplayOutputMode.SdrSrgb)
        {
            if (!sdr || !SetColorSpace(0))
            {
                throw new NotSupportedException("The DXGI swap chain cannot provide the requested SDR/sRGB output.");
            }

            _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
            _actualDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
            RHIDisplayOutputCapabilities previous = _displayOutputCapabilities;
            _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
                supportsSdrSrgb: true,
                supportsHdr10Pq: previous.SupportsHdr10Pq,
                supportsScRgb: previous.SupportsScRgb);
            return;
        }

        RHIDisplayOutputMode[] preference = GetOutputModePreference(_requestedDisplayOutputMode);
        bool hdr10;
        bool scRgb;
        if (_requestedDisplayOutputMode == RHIDisplayOutputMode.Hdr10Pq)
        {
            scRgb = TryResizeAndCheckColorSpace(width, height, swapChainFlags,
                RHIFormat.R16G16B16A16_Float, 1);
            hdr10 = TryResizeAndCheckColorSpace(width, height, swapChainFlags,
                RHIFormat.R10G10B10A2_UNorm, 12);
        }
        else
        {
            hdr10 = TryResizeAndCheckColorSpace(width, height, swapChainFlags,
                RHIFormat.R10G10B10A2_UNorm, 12);
            scRgb = TryResizeAndCheckColorSpace(width, height, swapChainFlags,
                RHIFormat.R16G16B16A16_Float, 1);
        }
        _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
            supportsSdrSrgb: sdr, supportsHdr10Pq: hdr10, supportsScRgb: scRgb);

        foreach (RHIDisplayOutputMode candidate in preference)
        {
            bool supported = candidate switch
            {
                RHIDisplayOutputMode.SdrSrgb => sdr,
                RHIDisplayOutputMode.Hdr10Pq => hdr10,
                RHIDisplayOutputMode.ScRgb => scRgb,
                _ => false
            };
            if (!supported)
            {
                continue;
            }

            RHIFormat format = candidate switch
            {
                RHIDisplayOutputMode.Hdr10Pq => RHIFormat.R10G10B10A2_UNorm,
                RHIDisplayOutputMode.ScRgb => RHIFormat.R16G16B16A16_Float,
                _ => RHIFormat.R8G8B8A8_UNorm
            };
            uint colorSpace = candidate switch
            {
                RHIDisplayOutputMode.Hdr10Pq => 12u,
                RHIDisplayOutputMode.ScRgb => 1u,
                _ => 0u
            };
            if (_backBufferFormat != format && !ResizeToFormat(width, height, swapChainFlags, format))
            {
                continue;
            }
            if (!SetColorSpace(colorSpace))
            {
                continue;
            }

            _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
                supportsSdrSrgb: sdr, supportsHdr10Pq: hdr10, supportsScRgb: scRgb);
            _backBufferFormat = format;
            _actualDisplayOutputMode = candidate;
            return;
        }

        if (!ResizeToFormat(width, height, swapChainFlags, RHIFormat.R8G8B8A8_UNorm) ||
            !IsColorSpaceSupported(0) || !SetColorSpace(0))
        {
            throw new NotSupportedException("The DXGI swap chain cannot provide an SDR or requested HDR format.");
        }

        _backBufferFormat = RHIFormat.R8G8B8A8_UNorm;
        _actualDisplayOutputMode = RHIDisplayOutputMode.SdrSrgb;
        _displayOutputCapabilities = new RHIDisplayOutputCapabilities(
            supportsSdrSrgb: true, supportsHdr10Pq: hdr10, supportsScRgb: scRgb);
    }

    internal static RHIDisplayOutputMode[] GetOutputModePreference(RHIDisplayOutputMode requestedMode) =>
        requestedMode switch
        {
            RHIDisplayOutputMode.SdrSrgb => [RHIDisplayOutputMode.SdrSrgb],
            RHIDisplayOutputMode.Hdr10Pq =>
                [RHIDisplayOutputMode.Hdr10Pq, RHIDisplayOutputMode.ScRgb, RHIDisplayOutputMode.SdrSrgb],
            RHIDisplayOutputMode.ScRgb =>
                [RHIDisplayOutputMode.ScRgb, RHIDisplayOutputMode.Hdr10Pq, RHIDisplayOutputMode.SdrSrgb],
            _ => throw new ArgumentOutOfRangeException(nameof(requestedMode))
        };

    private bool TryResizeAndCheckColorSpace(
        uint width,
        uint height,
        uint swapChainFlags,
        RHIFormat format,
        uint colorSpace)
    {
        return ResizeToFormat(width, height, swapChainFlags, format) &&
            IsColorSpaceSupported(colorSpace);
    }

    private bool ResizeToFormat(uint width, uint height, uint swapChainFlags, RHIFormat format)
    {
        if (_backBufferFormat == format)
        {
            return true;
        }
        if (_swapChain->ResizeBuffers((uint)FrameLatency, width, height, ToDxgiFormat(format), swapChainFlags).FAILED)
        {
            return false;
        }

        _backBufferFormat = format;
        return true;
    }

    private bool IsColorSpaceSupported(uint colorSpace)
    {
        uint support = 0;
        return !_swapChain->CheckColorSpaceSupport((DXGI_COLOR_SPACE_TYPE)colorSpace, &support).FAILED &&
            (support & 1u) != 0;
    }

    private bool SetColorSpace(uint colorSpace) =>
        !_swapChain->SetColorSpace1((DXGI_COLOR_SPACE_TYPE)colorSpace).FAILED;

    /// <summary>Resizes the swap chain or offscreen back buffer.</summary>
    public void ResizeSwapChain(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        if (width == _backBufferWidth && height == _backBufferHeight)
        {
            return;
        }

        WaitIdle();
        FlushDeferredReleases(ulong.MaxValue);
        _backBufferWidth = width;
        _backBufferHeight = height;

        if (_swapChain == null)
        {
            CreateOffscreenBackBuffer(width, height);
            return;
        }

        long previousAllocationBytes = _swapChainAllocationBytes;
        long nextAllocationBytes = GetSwapChainAllocationBytes(width, height, _backBufferFormat);
        long growthBytes = System.Math.Max(0, nextAllocationBytes - previousAllocationBytes);
        _budgets?.RecordAllocation(MemoryDomain.GpuResident, growthBytes);

        // Release all swapchain backbuffer COM refs before ResizeBuffers
        int missingRtvs = 0;
        for (int i = 0; i < FrameLatency; i++)
        {
            if (!_swapChainTextures[i].IsValid)
            {
                missingRtvs++;
            }
        }
        _rtvSlots.EnsureAvailable(missingRtvs);
        for (int i = 0; i < FrameLatency; i++)
        {
            var h = _swapChainTextures[i];
            if (h.IsValid)
            {
                ref var tex = ref _textures[h.Value];
                if (tex.Resource != null)
                {
                    tex.Resource->Release();
                    tex.Resource = null;
                }
                tex.Active = false;
            }
        }

        uint resizeFlags = _tearingSupported ? (uint)DXGI_SWAP_CHAIN_FLAG.DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0u;
        try
        {
            Marshal.ThrowExceptionForHR(_swapChain->ResizeBuffers(
                (uint)FrameLatency, width, height, ToDxgiFormat(_backBufferFormat), resizeFlags));
            uint colorSpace = _actualDisplayOutputMode switch
            {
                RHIDisplayOutputMode.Hdr10Pq => 12u,
                RHIDisplayOutputMode.ScRgb => 1u,
                _ => 0u
            };
            Marshal.ThrowExceptionForHR(_swapChain->SetColorSpace1((DXGI_COLOR_SPACE_TYPE)colorSpace));
        }
        catch
        {
            _budgets?.RecordRelease(MemoryDomain.GpuResident, growthBytes);
            throw;
        }

        if (previousAllocationBytes > nextAllocationBytes)
        {
            _budgets?.RecordRelease(MemoryDomain.GpuResident, previousAllocationBytes - nextAllocationBytes);
        }

        _swapChainAllocationBytes = nextAllocationBytes;

        Guid resGuid = typeof(ID3D12Resource).GUID;
        for (uint i = 0; i < FrameLatency; i++)
        {
            ID3D12Resource* bb = null;
            Marshal.ThrowExceptionForHR(_swapChain->GetBuffer(i, &resGuid, (void**)&bb));
            var h = _swapChainTextures[i];
            int rtvIdx;
            if (h.IsValid)
            {
                rtvIdx = _textures[h.Value].RtvIndex;
            }
            else
            {
                rtvIdx = _rtvSlots.Allocate();
            }

            _device->CreateRenderTargetView(bb, null, GetRtvCpuHandle(rtvIdx));

            uint id;
            if (h.IsValid)
            {
                id = h.Value;
            }
            else
            {
                id = _textures.Allocate();
            }

            _textures[id] = new TextureEntry
            {
                Resource = bb,
                Width = width,
                Height = height,
                SampleCount = 1,
                Format = _backBufferFormat,
                Usage = RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc,
                RtvIndex = rtvIdx,
                DsvIndex = -1,
                BindlessIndex = BindlessDescriptorIndex.Invalid,
                BindlessUavIndex = BindlessDescriptorIndex.Invalid,
                IsSwapChainBackBuffer = true,
                Active = true
            };
            _swapChainTextures[i] = new RHITextureHandle(id);
        }
    }
    /// <summary>Gets the current presentation texture.</summary>
    public RHITextureHandle GetBackBufferTexture()
    {
        if (_swapChain != null)
        {
            uint idx = _swapChain->GetCurrentBackBufferIndex();
            return _swapChainTextures[idx];
        }
        return _offscreenBackBuffer;
    }
    /// <summary>Presents the current swap-chain back buffer.</summary>
    public void Present(bool vsync = true)
    {
        if (_swapChain != null)
        {
            uint flags = !vsync && _tearingSupported ? DXGI.DXGI_PRESENT_ALLOW_TEARING : 0u;
            _swapChain->Present(vsync ? 1u : 0u, flags);
        }
    }
    private bool QueryTearingSupport()
    {
        if (_factory == null)
        {
            return false;
        }

        Guid factory5Guid = typeof(IDXGIFactory5).GUID;
        void* rawFactory5 = null;
        if (_factory->QueryInterface(&factory5Guid, &rawFactory5).FAILED)
        {
            return false;
        }

        IDXGIFactory5* factory5 = (IDXGIFactory5*)rawFactory5;
        try
        {
            int allowTearing;
            if (factory5->CheckFeatureSupport(DXGI_FEATURE.DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allowTearing, sizeof(int)).FAILED)
            {
                return false;
            }

            return allowTearing != 0;
        }
        finally
        {
            factory5->Release();
        }
    }
}
