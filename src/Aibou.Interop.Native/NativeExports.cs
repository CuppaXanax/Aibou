using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Interop.Native;

public static unsafe class NativeExports
{
    private const int AIBOU_OK = 0;
    private const int AIBOU_E_INVALID_ARG = -1;
    private const int AIBOU_E_NO_INTERFACE = -2;
    private const int AIBOU_E_INTERNAL = -3;
    private const int AIBOU_E_NOT_FOUND = -4;

    private static readonly AibouGuid IidUnknown = new() { Data1 = 0x00000001u, Data2 = 0xA1B0, Data3 = 0x4000, Data4 = 0x0100000000000080UL };
    private static readonly AibouGuid IidEngine  = new() { Data1 = 0x00000002u, Data2 = 0xA1B0, Data3 = 0x4000, Data4 = 0x0100000000000080UL };

    private static readonly IAibouEngineVtbl* StaticEngineVtbl = AllocateVtbl();

    private static IAibouEngineVtbl* AllocateVtbl()
    {
        var vtbl = (IAibouEngineVtbl*)NativeMemory.Alloc((nuint)sizeof(IAibouEngineVtbl));
        vtbl->QueryInterface = &QueryInterface;
        vtbl->AddRef = &AddRef;
        vtbl->Release = &Release;
        vtbl->GetCapabilities = &GetCapabilities;
        vtbl->LoadBuiltinSampleModel = &LoadBuiltinSampleModel;
        vtbl->SpawnModelInstance = &SpawnModelInstance;
        vtbl->UpdateInstancePosition = &UpdateInstancePosition;
        vtbl->SetCamera = &SetCamera;
        vtbl->Tick = &Tick;
        vtbl->GetFrameStats = &GetFrameStats;
        return vtbl;
    }

    [UnmanagedCallersOnly(EntryPoint = "aibou_create_engine", CallConvs = [typeof(CallConvStdcall)])]
    public static int CreateEngine(AibouEngineConfig* config, NativeEngineObject** outEngine)
    {
        if (config == null || outEngine == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var wrapper = new ManagedEngineWrapper(*config);
            var obj = (NativeEngineObject*)NativeMemory.Alloc((nuint)sizeof(NativeEngineObject));
            obj->Vtbl = StaticEngineVtbl;
            obj->RefCount = 1;
            obj->ManagedHandle = GCHandle.ToIntPtr(GCHandle.Alloc(wrapper));
            *outEngine = obj;
            return AIBOU_OK;
        }
        catch
        {
            return AIBOU_E_INTERNAL;
        }
    }

    private static ManagedEngineWrapper GetWrapper(NativeEngineObject* self) =>
        (ManagedEngineWrapper)GCHandle.FromIntPtr(self->ManagedHandle).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(NativeEngineObject* self, AibouGuid* iid, void** outObj)
    {
        if (self == null || iid == null || outObj == null) return AIBOU_E_INVALID_ARG;
        if (iid->Equals(IidUnknown) || iid->Equals(IidEngine))
        {
            Interlocked.Increment(ref self->RefCount);
            *outObj = self;
            return AIBOU_OK;
        }
        *outObj = null;
        return AIBOU_E_NO_INTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(NativeEngineObject* self)
    {
        if (self == null) return 0;
        return Interlocked.Increment(ref self->RefCount);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(NativeEngineObject* self)
    {
        if (self == null) return 0;
        uint remaining = Interlocked.Decrement(ref self->RefCount);
        if (remaining == 0)
        {
            try
            {
                var handle = GCHandle.FromIntPtr(self->ManagedHandle);
                if (handle.Target is ManagedEngineWrapper w) w.Dispose();
                handle.Free();
            }
            catch { /* never throw across native boundary */ }
            NativeMemory.Free(self);
        }
        return remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetCapabilities(NativeEngineObject* self, AibouCapabilities* outCaps)
    {
        if (self == null || outCaps == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var caps = GetWrapper(self).Rhi.Capabilities;
            *outCaps = new AibouCapabilities
            {
                DedicatedVramBytes = caps.DedicatedVideoMemoryBytes,
                ShaderModelMajor = caps.ShaderModelMajor,
                ShaderModelMinor = caps.ShaderModelMinor,
                BindlessTier = caps.BindlessTier,
                MeshShaderTier = caps.MeshShaderTier,
                RayTracingTier = caps.RayTracingTier,
                IsSoftwareAdapter = caps.IsSoftwareAdapter ? 1 : 0
            };
            return AIBOU_OK;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int LoadBuiltinSampleModel(NativeEngineObject* self, uint sampleKind, uint* outModelId)
    {
        if (self == null || outModelId == null) return AIBOU_E_INVALID_ARG;
        try
        {
            *outModelId = GetWrapper(self).LoadSample(sampleKind);
            return AIBOU_OK;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SpawnModelInstance(NativeEngineObject* self, uint modelId, float x, float y, float z, uint* outInstanceId)
    {
        if (self == null || outInstanceId == null) return AIBOU_E_INVALID_ARG;
        try
        {
            return GetWrapper(self).TrySpawn(modelId, new Vector3(x, y, z), out *outInstanceId)
                ? AIBOU_OK
                : AIBOU_E_NOT_FOUND;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int UpdateInstancePosition(NativeEngineObject* self, uint instanceId, float x, float y, float z, float rotYRad)
    {
        if (self == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var m = Matrix4x4.CreateRotationY(rotYRad) * Matrix4x4.CreateTranslation(x, y, z);
            return GetWrapper(self).Renderer.Scene.UpdateTransform(instanceId, m) ? AIBOU_OK : AIBOU_E_NOT_FOUND;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetCamera(NativeEngineObject* self, float px, float py, float pz, float tx, float ty, float tz)
    {
        if (self == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var w = GetWrapper(self);
            w.Renderer.Scene.Camera.Position = new Vector3(px, py, pz);
            w.Renderer.Scene.Camera.Target = new Vector3(tx, ty, tz);
            return AIBOU_OK;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Tick(NativeEngineObject* self, double deltaTimeSeconds)
    {
        if (self == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var w = GetWrapper(self);
            long t0 = Stopwatch.GetTimestamp();
            w.Host.Tick(deltaTimeSeconds);
            long t1 = Stopwatch.GetTimestamp();
            w.LastCpuFrameMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
            return AIBOU_OK;
        }
        catch { return AIBOU_E_INTERNAL; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetFrameStats(NativeEngineObject* self, AibouFrameStats* outStats)
    {
        if (self == null || outStats == null) return AIBOU_E_INVALID_ARG;
        try
        {
            var w = GetWrapper(self);
            *outStats = new AibouFrameStats
            {
                FrameIndex = w.Host.FrameCount,
                LastCpuFrameMs = w.LastCpuFrameMs,
                LastGpuFrameMs = w.Rhi.LastGpuFrameTimeMs,
                DrawCalls = w.Renderer.DrawCallsLastFrame,
                RenderGraphPasses = w.Renderer.RenderGraphPassesCount,
                ActiveInstances = w.Renderer.Scene.ActiveInstanceCount
            };
            return AIBOU_OK;
        }
        catch { return AIBOU_E_INTERNAL; }
    }
}
