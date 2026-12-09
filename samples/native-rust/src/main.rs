use std::ffi::c_void;
use std::ptr;
use std::time::Instant;

#[repr(C)]
#[derive(Clone, Copy)]
struct AibouGuid {
    data1: u32,
    data2: u16,
    data3: u16,
    data4: [u8; 8],
}

const IID_IAIBOU_UNKNOWN: AibouGuid = AibouGuid {
    data1: 0x0000_0001,
    data2: 0xA1B0,
    data3: 0x4000,
    data4: [0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01],
};

const IID_IAIBOU_ENGINE: AibouGuid = AibouGuid {
    data1: 0x0000_0002,
    data2: 0xA1B0,
    data3: 0x4000,
    data4: [0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01],
};

#[repr(C)]
struct AibouEngineConfig {
    width: u32,
    height: u32,
    adapter_preference: u32,
    enable_temporal_jitter: u32,
}

#[repr(C)]
#[derive(Default, Debug)]
struct AibouCapabilities {
    dedicated_vram_bytes: u64,
    shader_model_major: i32,
    shader_model_minor: i32,
    bindless_tier: i32,
    mesh_shader_tier: i32,
    ray_tracing_tier: i32,
    is_software_adapter: i32,
}

#[repr(C)]
#[derive(Default, Debug)]
struct AibouFrameStats {
    frame_index: u64,
    last_cpu_frame_ms: f64,
    last_gpu_frame_ms: f64,
    draw_calls: i32,
    render_graph_passes: i32,
    active_instances: i32,
}

#[repr(C)]
struct IAibouEngineVtbl {
    query_interface: unsafe extern "system" fn(*mut IAibouEngine, *const AibouGuid, *mut *mut c_void) -> i32,
    add_ref: unsafe extern "system" fn(*mut IAibouEngine) -> u32,
    release: unsafe extern "system" fn(*mut IAibouEngine) -> u32,
    get_capabilities: unsafe extern "system" fn(*mut IAibouEngine, *mut AibouCapabilities) -> i32,
    load_builtin_sample_model: unsafe extern "system" fn(*mut IAibouEngine, u32, *mut u32) -> i32,
    spawn_model_instance: unsafe extern "system" fn(*mut IAibouEngine, u32, f32, f32, f32, *mut u32) -> i32,
    update_instance_position: unsafe extern "system" fn(*mut IAibouEngine, u32, f32, f32, f32, f32) -> i32,
    set_camera: unsafe extern "system" fn(*mut IAibouEngine, f32, f32, f32, f32, f32, f32) -> i32,
    tick: unsafe extern "system" fn(*mut IAibouEngine, f64) -> i32,
    get_frame_stats: unsafe extern "system" fn(*mut IAibouEngine, *mut AibouFrameStats) -> i32,
}

#[repr(C)]
struct IAibouEngine {
    vtbl: *const IAibouEngineVtbl,
}

type CreateEngineFn = unsafe extern "system" fn(*const AibouEngineConfig, *mut *mut IAibouEngine) -> i32;

#[link(name = "kernel32")]
extern "system" {
    fn LoadLibraryA(lp_lib_file_name: *const u8) -> *mut c_void;
    fn GetProcAddress(h_module: *mut c_void, lp_proc_name: *const u8) -> *mut c_void;
}

/// Safe Rust RAII wrapper around the reference-counted IAibouEngine binary ABI.
struct AibouEngine {
    raw: *mut IAibouEngine,
}

impl AibouEngine {
    fn create(dll_path: &str, width: u32, height: u32) -> Result<Self, String> {
        let mut path_bytes = dll_path.as_bytes().to_vec();
        path_bytes.push(0);
        let module = unsafe { LoadLibraryA(path_bytes.as_ptr()) };
        if module.is_null() {
            return Err(format!("Failed to load Native AOT library at '{dll_path}'"));
        }

        let proc = unsafe { GetProcAddress(module, b"aibou_create_engine\0".as_ptr()) };
        if proc.is_null() {
            return Err("Symbol 'aibou_create_engine' not found".to_string());
        }

        let create_fn: CreateEngineFn = unsafe { std::mem::transmute(proc) };
        let cfg = AibouEngineConfig {
            width,
            height,
            adapter_preference: 0,
            enable_temporal_jitter: 1,
        };
        let mut raw: *mut IAibouEngine = ptr::null_mut();
        let hr = unsafe { create_fn(&cfg, &mut raw) };
        if hr != 0 || raw.is_null() {
            return Err(format!("aibou_create_engine failed with code {hr}"));
        }
        Ok(Self { raw })
    }

    fn vtbl(&self) -> &IAibouEngineVtbl {
        unsafe { &*(*self.raw).vtbl }
    }

    fn query_interface(&self, iid: &AibouGuid) -> Result<*mut c_void, i32> {
        let mut out: *mut c_void = ptr::null_mut();
        let hr = unsafe { (self.vtbl().query_interface)(self.raw, iid, &mut out) };
        if hr == 0 { Ok(out) } else { Err(hr) }
    }

    fn capabilities(&self) -> Result<AibouCapabilities, i32> {
        let mut caps = AibouCapabilities::default();
        let hr = unsafe { (self.vtbl().get_capabilities)(self.raw, &mut caps) };
        if hr == 0 { Ok(caps) } else { Err(hr) }
    }

    fn load_sample_model(&self, kind: u32) -> Result<u32, i32> {
        let mut id = 0u32;
        let hr = unsafe { (self.vtbl().load_builtin_sample_model)(self.raw, kind, &mut id) };
        if hr == 0 { Ok(id) } else { Err(hr) }
    }

    fn spawn_instance(&self, model_id: u32, x: f32, y: f32, z: f32) -> Result<u32, i32> {
        let mut id = 0u32;
        let hr = unsafe { (self.vtbl().spawn_model_instance)(self.raw, model_id, x, y, z, &mut id) };
        if hr == 0 { Ok(id) } else { Err(hr) }
    }

    fn update_position(&self, instance_id: u32, x: f32, y: f32, z: f32, rot_y: f32) -> Result<(), i32> {
        let hr = unsafe { (self.vtbl().update_instance_position)(self.raw, instance_id, x, y, z, rot_y) };
        if hr == 0 { Ok(()) } else { Err(hr) }
    }

    fn set_camera(&self, px: f32, py: f32, pz: f32, tx: f32, ty: f32, tz: f32) -> Result<(), i32> {
        let hr = unsafe { (self.vtbl().set_camera)(self.raw, px, py, pz, tx, ty, tz) };
        if hr == 0 { Ok(()) } else { Err(hr) }
    }

    fn tick(&self, dt: f64) -> Result<(), i32> {
        let hr = unsafe { (self.vtbl().tick)(self.raw, dt) };
        if hr == 0 { Ok(()) } else { Err(hr) }
    }

    fn frame_stats(&self) -> Result<AibouFrameStats, i32> {
        let mut stats = AibouFrameStats::default();
        let hr = unsafe { (self.vtbl().get_frame_stats)(self.raw, &mut stats) };
        if hr == 0 { Ok(stats) } else { Err(hr) }
    }
}

impl Drop for AibouEngine {
    fn drop(&mut self) {
        unsafe {
            (self.vtbl().release)(self.raw);
        }
    }
}

fn main() {
    let dll_path = std::env::args()
        .nth(1)
        .unwrap_or_else(|| r"D:\gamedev\aibou\src\Aibou.Interop.Native\bin\arm64\Release\net11.0\win-arm64\publish\Aibou.Interop.Native.dll".to_string());

    println!("=== Aibou Rust Native Consumer (COM-Inspired Native AOT ABI) ===");
    let engine = AibouEngine::create(&dll_path, 640, 360).expect("Failed to create Aibou engine");

    // Verify COM QueryInterface + AddRef/Release ref-counting
    let qi_ptr = engine.query_interface(&IID_IAIBOU_UNKNOWN).expect("QI(IAibouUnknown) failed");
    assert!(!qi_ptr.is_null());
    unsafe { (engine.vtbl().release)(qi_ptr as *mut IAibouEngine); }

    let qi_eng = engine.query_interface(&IID_IAIBOU_ENGINE).expect("QI(IAibouEngine) failed");
    assert!(!qi_eng.is_null());
    unsafe { (engine.vtbl().release)(qi_eng as *mut IAibouEngine); }

    let caps = engine.capabilities().expect("GetCapabilities failed");
    println!("Capabilities : SM {}.{}, Bindless={}, RT={}, MeshShader={}, SW={}",
        caps.shader_model_major, caps.shader_model_minor, caps.bindless_tier,
        caps.ray_tracing_tier, caps.mesh_shader_tier, caps.is_software_adapter);

    // Load both glTF 2.0 PBR (kind=0) and VRM 1.0 animated avatar (kind=1)
    let pbr_model = engine.load_sample_model(0).expect("Load PBR failed");
    let vrm_model = engine.load_sample_model(1).expect("Load VRM failed");
    let pbr_inst = engine.spawn_instance(pbr_model, -1.2, 0.2, 0.0).expect("Spawn PBR failed");
    let _vrm_inst = engine.spawn_instance(vrm_model, 1.0, 0.1, 0.4).expect("Spawn VRM failed");

    engine.set_camera(0.0, 1.2, 3.8, 0.0, 0.2, 0.0).expect("SetCamera failed");

    for f in 0..60 {
        let angle = (f as f32) * 0.05;
        engine.update_position(pbr_inst, -1.2, 0.2, 0.0, angle).expect("UpdatePosition failed");
        engine.tick(1.0 / 60.0).expect("Tick failed");
    }

    let stats = engine.frame_stats().expect("GetFrameStats failed");
    println!("Frame Stats  : frames={}, cpu={:.3} ms, gpu={:.3} ms, draws={}, passes={}, instances={}",
        stats.frame_index, stats.last_cpu_frame_ms, stats.last_gpu_frame_ms,
        stats.draw_calls, stats.render_graph_passes, stats.active_instances);

    // Microbenchmark: COM vtable dispatch cost across Native AOT boundary (100,000 calls)
    let iters = 100_000u32;
    let t0 = Instant::now();
    for _ in 0..iters {
        let _ = engine.frame_stats().unwrap();
    }
    let elapsed_ns = t0.elapsed().as_nanos() as f64;
    println!("ABI Dispatch : {:.1} ns/call ({} GetFrameStats calls across Rust -> Native AOT vtable)",
        elapsed_ns / (iters as f64), iters);
}
