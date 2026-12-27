using Aibou.Shaders;

namespace Aibou.VFX.Shaders;

#pragma warning disable CS0649 // These fields are populated by the host constant-buffer upload.
internal static class VFXDiagnosticsGpuShader
{
    internal struct Constants
    {
        public uint OutputWidth;
        public uint OutputHeight;
        public uint GridWidth;
        public uint GridHeight;
        public uint GridDepth;
        public uint Slice;
        public uint ParticleCount;
        public uint EventCapacity;
        public uint SpawnCapacity;
        public float ValueRange;
        public uint Padding0;
        public uint Padding1;
        public Float4 GridOriginSpacing;
    }
}
#pragma warning restore CS0649
