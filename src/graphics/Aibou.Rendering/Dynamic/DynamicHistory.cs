using System.Numerics;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Dynamic;

internal sealed class DynamicHistory
{
    private struct PixelHistory
    {
        public Vector3 Color;
        public Vector3 Normal;
        public float Depth;
        public uint InstanceId;
        public uint PrimitiveIndex;
        public int SampleCount;
        public bool Valid;
    }

    private readonly int _width;
    private readonly int _height;
    private readonly int _maxFrames;
    private readonly PixelHistory[][] _frames;
    private int _readIndex;
    private int _writeIndex = 1;
    private ulong _previousSceneRevision;
    private bool _hasCompletedFrame;
    private bool _canReadHistory;
    private ulong _frameRevision;
    private Matrix4x4 _frameView;
    private Matrix4x4 _frameViewProjection;
    private Matrix4x4 _previousView;
    private Matrix4x4 _previousViewProjection;

    internal DynamicHistory(int width, int height, int maxFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);

        _width = width;
        _height = height;
        _maxFrames = maxFrames;
        int pixelCount = checked(width * height);
        _frames = [new PixelHistory[pixelCount], new PixelHistory[pixelCount]];
    }

    internal int Accepted { get; private set; }
    internal int Rejected { get; private set; }

    internal void BeginFrame(in CameraState camera, ulong revision, bool cut)
    {
        float aspect = (float)_width / _height;
        _frameView = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up);
        Matrix4x4 unjitteredProjection = camera.CreateProjectionMatrix(aspect);
        _frameViewProjection = _frameView * unjitteredProjection;
        _frameRevision = revision;
        _canReadHistory = _hasCompletedFrame && !cut && revision == _previousSceneRevision;
        Accepted = 0;
        Rejected = 0;
        Array.Clear(_frames[_writeIndex]);
    }

    internal Vector3 Resolve(int pixel, in RayHit hit, Vector3 current, float reactivity, Vector3? previousPosition = null)
    {
        if ((uint)pixel >= (uint)_frames[_writeIndex].Length)
        {
            throw new ArgumentOutOfRangeException(nameof(pixel));
        }

        PixelHistory next = new()
        {
            Color = current,
            InstanceId = hit.InstanceId,
            PrimitiveIndex = hit.PrimitiveIndex,
            Normal = NormalizeOrZero(hit.Normal),
            Depth = -Vector3.Transform(hit.Position, _frameView).Z,
            SampleCount = 1,
            Valid = IsFinite(current) && IsFinite(hit.Position) && IsFinite(hit.Normal)
        };

        Vector3 result = current;
        if (_canReadHistory &&
            next.Valid &&
            TryGetPreviousPixel(previousPosition ?? hit.Position, out int previousPixel, out float previousDepth))
        {
            PixelHistory previous = _frames[_readIndex][previousPixel];
            float depthTolerance = MathF.Max(0.02f, previousDepth * 0.02f);
            if (previous.Valid &&
                previous.InstanceId == hit.InstanceId &&
                previous.PrimitiveIndex == hit.PrimitiveIndex &&
                MathF.Abs(previous.Depth - previousDepth) <= depthTolerance &&
                Vector3.Dot(previous.Normal, next.Normal) >= 0.85f)
            {
                int sampleCount = previous.SampleCount >= _maxFrames
                    ? _maxFrames
                    : previous.SampleCount + 1;
                float historyWeight = (sampleCount - 1f) / sampleCount;
                float responsive = float.IsFinite(reactivity) ? Math.Clamp(reactivity, 0f, 1f) : 1f;
                historyWeight *= 1f - responsive;
                result = Vector3.Lerp(current, previous.Color, historyWeight);
                next.Color = result;
                next.SampleCount = sampleCount;
                Accepted++;
            }
            else
            {
                Rejected++;
            }
        }
        else
        {
            Rejected++;
        }

        _frames[_writeIndex][pixel] = next;
        return result;
    }

    internal void EndFrame()
    {
        _readIndex = _writeIndex;
        _writeIndex = 1 - _readIndex;
        _previousView = _frameView;
        _previousViewProjection = _frameViewProjection;
        _previousSceneRevision = _frameRevision;
        _hasCompletedFrame = true;
    }

    private bool TryGetPreviousPixel(Vector3 position, out int pixel, out float depth)
    {
        Vector4 clip = Vector4.Transform(new Vector4(position, 1f), _previousViewProjection);
        if (!IsFinite(clip) || clip.W <= 1e-6f)
        {
            pixel = 0;
            depth = 0f;
            return false;
        }

        float inverseW = 1f / clip.W;
        float ndcX = clip.X * inverseW;
        float ndcY = clip.Y * inverseW;
        float ndcZ = clip.Z * inverseW;
        if (ndcX < -1f || ndcX >= 1f || ndcY <= -1f || ndcY > 1f || ndcZ < 0f || ndcZ > 1f)
        {
            pixel = 0;
            depth = 0f;
            return false;
        }

        int x = (int)((ndcX * 0.5f + 0.5f) * _width);
        int y = (int)((0.5f - ndcY * 0.5f) * _height);
        pixel = y * _width + x;
        depth = -Vector3.Transform(position, _previousView).Z;
        return (uint)x < (uint)_width && (uint)y < (uint)_height && float.IsFinite(depth) && depth > 0f;
    }

    private static Vector3 NormalizeOrZero(Vector3 value)
    {
        float lengthSquared = value.LengthSquared();
        return float.IsFinite(lengthSquared) && lengthSquared > 1e-12f
            ? value / MathF.Sqrt(lengthSquared)
            : Vector3.Zero;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}
