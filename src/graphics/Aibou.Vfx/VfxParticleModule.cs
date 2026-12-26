namespace Aibou.Vfx;

/// <summary>Modifies one particle in place. Modules are shared by all instances; store varying inputs in parameters.</summary>
public delegate void VfxParticleModule(ref VfxParticle particle, in VfxModuleContext context);
