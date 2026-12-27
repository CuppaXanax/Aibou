namespace Aibou.VFX;

/// <summary>Modifies one particle in place. Modules are shared by all instances; store varying inputs in parameters.</summary>
public delegate void VFXParticleModule(ref VFXParticle particle, in VFXModuleContext context);
