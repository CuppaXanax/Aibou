namespace Aibou.Vfx;

/// <summary>Single-slot spawn, update or kill operation; all slots are independent.</summary>
public delegate VfxPoint VfxUpdate(VfxPoint particle, VfxFrame frame, uint slot);
