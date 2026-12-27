using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.VFX.Shaders;

/// <summary>2D/3D ping-pong diffusion and decay kernel. Control0.x is diffusion rate; Control0.y is decay rate.</summary>
[AibouGrid("AibouGridDiffusion")]
internal static partial class GridDiffusion
{
    private static Float4 Update(Int3 cell, VFXGridFrame frame)
    {
        Float4 center = Read(cell.x, cell.y, cell.z);
        Float4 sum = Read(cell.x - 1, cell.y, cell.z)
            + Read(cell.x + 1, cell.y, cell.z)
            + Read(cell.x, cell.y - 1, cell.z)
            + Read(cell.x, cell.y + 1, cell.z)
            + Read(cell.x, cell.y, cell.z - 1)
            + Read(cell.x, cell.y, cell.z + 1);
        Float4 laplacian = sum - center * 6.0f;
        float damping = Max(0.0f, 1.0f - frame.Control0.y * frame.DeltaTime);
        return (center + laplacian * (frame.Control0.x * frame.DeltaTime)) * damping;
    }
}
