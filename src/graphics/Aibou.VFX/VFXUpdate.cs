namespace Aibou.VFX;

/// <summary>Single-slot spawn, update or kill operation; all slots are independent.</summary>
public delegate VFXPoint VFXUpdate(VFXPoint particle, VFXFrame frame, uint slot);
