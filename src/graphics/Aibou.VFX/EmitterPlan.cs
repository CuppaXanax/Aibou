namespace Aibou.VFX;

internal sealed record EmitterPlan(VFXEmitterDescriptor Descriptor, VFXParticleModule[] Spawn,
    VFXParticleModule[] Update, EventRoute[] Routes, float? Floor, float Restitution, VFXParameter<float>? Rate,
    VFXKernel? Integrator, VFXParameter<VFXFrame>? Controls);
