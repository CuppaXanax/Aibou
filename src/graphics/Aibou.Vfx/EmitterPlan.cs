namespace Aibou.Vfx;

internal sealed record EmitterPlan(VfxEmitterDescriptor Descriptor, VfxParticleModule[] Spawn,
    VfxParticleModule[] Update, EventRoute[] Routes, float? Floor, float Restitution, VfxParameter<float>? Rate,
    VfxKernel? Integrator, VfxParameter<VfxFrame>? Controls);
