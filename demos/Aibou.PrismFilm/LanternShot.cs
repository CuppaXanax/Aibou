using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace PrismFilm;

/// <summary>
/// A thirty-second portrait of Pip, a tiny moth-keeper learning that a little light
/// is enough. Geometry is rebuilt as a compact, smooth-shaded clay portrait per frame.
/// </summary>
internal static class LanternShot
{
    internal const double DurationSeconds = 30d;
    internal const int FramesPerSecond = 24;
    internal const uint MaterialClay = 1;
    internal const uint MaterialWings = 2;
    internal const uint MaterialBelly = 3;
    internal const uint MaterialEyeWhite = 4;
    internal const uint MaterialPupil = 5;
    internal const uint MaterialCheek = 6;
    internal const uint MaterialMouth = 7;
    internal const uint MaterialScarf = 8;
    internal const uint MaterialLantern = 9;
    internal const uint MaterialLanternGlow = 10;
    internal const uint MaterialHardware = 11;
    internal const uint MaterialLanternEmitter = 12;
    internal const uint MaterialSet = 13;
    internal const uint KeyLightMaterialId = 14;

    private const uint SetMaterial = MaterialSet;
    private const uint CharacterInstance = 1;
    private const int SphereStacks = 10;
    private const int SphereSegments = 16;

    private static readonly PathMaterial[] Materials =
    [
        new(MaterialClay, new Vector3(0.74f, 0.31f, 0.16f), Roughness: 0.88f),
        new(MaterialWings, new Vector3(0.91f, 0.56f, 0.38f), Roughness: 0.9f),
        new(MaterialBelly, new Vector3(0.92f, 0.68f, 0.39f), Roughness: 0.92f),
        new(MaterialEyeWhite, new Vector3(0.96f, 0.86f, 0.68f), Roughness: 0.48f),
        new(MaterialPupil, new Vector3(0.009f, 0.012f, 0.026f), Roughness: 0.24f),
        new(MaterialCheek, new Vector3(0.91f, 0.27f, 0.25f), Roughness: 0.92f),
        new(MaterialMouth, new Vector3(0.07f, 0.009f, 0.012f), Roughness: 0.85f),
        new(MaterialScarf, new Vector3(0.12f, 0.48f, 0.44f), Roughness: 0.82f),
        new(MaterialLantern, new Vector3(0.79f, 0.37f, 0.12f), Metallic: 0.12f, Roughness: 0.4f),
        new(MaterialLanternGlow, new Vector3(0.95f, 0.69f, 0.28f), Roughness: 0.32f),
        new(MaterialHardware, new Vector3(0.19f, 0.32f, 0.34f), Metallic: 0.28f, Roughness: 0.46f),
        new(MaterialLanternEmitter, Vector3.Zero, Roughness: 0.3f, Emission: new Vector3(240f, 105f, 16f)),
        new(MaterialSet, new Vector3(0.052f, 0.1f, 0.21f), Roughness: 0.96f)
    ];

    /// <summary>Evaluates the posed path-tracing scene and its shot camera at an animation time in seconds.</summary>
    internal static (PathScene Scene, PathCamera Camera) Evaluate(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Animation time must be finite.");
        }

        float time = (float)Math.Clamp(seconds, 0d, DurationSeconds);
        float breath = MathF.Sin(time * 1.55f);
        float bob = 0.035f * breath;
        float happy = SmoothStep(3.7f, 6f, time) * (1f - SmoothStep(14f, 15.2f, time)) +
                      SmoothStep(19f, 22f, time) * (1f - SmoothStep(25.2f, 27f, time)) +
                      SmoothStep(27f, 29f, time);
        float delighted = SmoothStep(9.2f, 11f, time) * (1f - SmoothStep(14.1f, 15f, time)) +
                          SmoothStep(22f, 23.5f, time) * (1f - SmoothStep(25f, 26f, time));
        float lanternLift = SmoothStep(7.2f, 10.5f, time) * (1f - SmoothStep(22.5f, 26f, time));
        float headTilt = 0.07f * MathF.Sin(time * 0.72f) -
                         0.16f * SmoothStep(4.2f, 6f, time) +
                         0.24f * SmoothStep(9f, 11f, time) * (1f - SmoothStep(14f, 15f, time)) +
                         0.14f * SmoothStep(22f, 24f, time);
        float blink = MathF.Max(
            Blink(time, 2.6f),
            MathF.Max(Blink(time, 6.3f), MathF.Max(Blink(time, 13.55f),
            MathF.Max(Blink(time, 17.4f), MathF.Max(Blink(time, 24.3f), Blink(time, 28.2f))))));
        float eyeOpen = MathF.Max(0.075f, 1f - blink * 0.94f);
        float gazeX = 0.018f * MathF.Sin(time * 0.46f) + 0.045f * lanternLift;
        float gazeY = (0.016f * MathF.Sin(time * 0.9f) - 0.016f * lanternLift) * eyeOpen;
        float lanternX = 0.68f - 0.10f * lanternLift;
        float lanternY = 0.83f + 0.43f * lanternLift + 0.025f * MathF.Sin(time * 2f);
        float headY = 1.31f + bob;

        var mesh = new MeshBuilder();
        AddSet(mesh);
        AddCharacter(mesh, time, headY, headTilt, bob, eyeOpen, gazeX, gazeY, happy, delighted, lanternX, lanternY);

        AreaLight key = CreateSoftbox(
            new Vector3(-2.2f + 0.8f * MathF.Sin(time * 0.43f), 3.0f, 2.15f + 0.28f * MathF.Cos(time * 0.31f)),
            new Vector3(0f, 1.05f, 0f),
            2.1f,
            1.4f,
            620f,
            new Vector3(1f, 0.76f, 0.56f),
            sampleCount: 2);
        AreaLight fill = CreateSoftbox(
            new Vector3(2.35f, 1.9f, 1.8f),
            new Vector3(0f, 1.05f, 0f),
            1.5f,
            1.9f,
            270f,
            new Vector3(0.53f, 0.72f, 1f),
            sampleCount: 2);

        PathScene scene = PathSceneFactory.Create(
            mesh.Triangles.ToArray(),
            Materials,
            [key, fill],
            new Vector3(0.025f, 0.043f, 0.075f));

        bool closeShot = time >= 15f;
        float cameraSway = MathF.Sin(time * 0.22f) * (closeShot ? 0.035f : 0.06f);
        CameraState camera = CameraState.CreateDefault(720, 1280);
        camera.Position = closeShot
            ? new Vector3(cameraSway, 1.67f, 3.95f)
            : new Vector3(cameraSway, 1.62f, 4.65f);
        camera.Target = closeShot
            ? new Vector3(0.07f, 1.27f, 0.05f)
            : new Vector3(0f, 1.03f, 0f);
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = closeShot ? 0.68f : 0.73f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 40f;

        float shutterTravel = (closeShot ? 0.035f : 0.06f) * 0.22f * MathF.Cos(time * 0.22f) / 48f;
        return (scene, new PathCamera(camera, 0.012f, camera.Position.Z - 0.48f, Vector3.UnitX * shutterTravel));
    }

    private static void AddCharacter(
        MeshBuilder mesh,
        float time,
        float headY,
        float headTilt,
        float bob,
        float eyeOpen,
        float gazeX,
        float gazeY,
        float happy,
        float delighted,
        float lanternX,
        float lanternY)
    {
        Quaternion headRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, headTilt);

        // Soft, moth-like wing ears peek out behind the head.
        mesh.Ellipsoid(new Vector3(-0.46f, headY + 0.24f, -0.13f), new Vector3(0.22f, 0.38f, 0.12f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.38f + headTilt * 0.35f), MaterialWings);
        mesh.Ellipsoid(new Vector3(0.46f, headY + 0.24f, -0.13f), new Vector3(0.22f, 0.38f, 0.12f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.38f + headTilt * 0.35f), MaterialWings);
        mesh.Ellipsoid(new Vector3(0f, headY + 0.53f, -0.02f), new Vector3(0.11f, 0.18f, 0.12f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Sin(time * 0.8f) * 0.16f), MaterialClay);

        mesh.Ellipsoid(new Vector3(0f, 0.57f + bob * 0.55f, 0f), new Vector3(0.37f, 0.48f, 0.29f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.025f), MaterialClay);
        mesh.Ellipsoid(new Vector3(0f, 0.59f + bob * 0.55f, 0.248f), new Vector3(0.255f, 0.31f, 0.065f),
            Quaternion.Identity, MaterialBelly);

        // A broad clay head, raised brows, freckles, and big sleepy-to-sparkling eyes.
        mesh.Ellipsoid(new Vector3(0f, headY, 0f), new Vector3(0.57f, 0.53f, 0.44f), headRotation, MaterialClay);
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.19f;
            Vector3 eyeCenter = RotateAroundZ(new Vector3(x, headY + 0.035f, 0.407f), new Vector3(0f, headY, 0f), headTilt);
            mesh.Ellipsoid(eyeCenter, new Vector3(0.137f, 0.156f * eyeOpen, 0.074f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, headTilt), MaterialEyeWhite);
            Vector3 pupil = eyeCenter + new Vector3(gazeX - side * 0.009f, gazeY, 0.065f);
            mesh.Ellipsoid(pupil,
                new Vector3(0.068f, 0.09f * eyeOpen, 0.043f),
                Quaternion.Identity, MaterialPupil);
            mesh.Ellipsoid(pupil + new Vector3(-0.018f, 0.037f * eyeOpen, 0.037f),
                new Vector3(0.018f, 0.019f * eyeOpen, 0.009f), Quaternion.Identity, MaterialEyeWhite);
            Vector3 brow = eyeCenter + new Vector3(0f, 0.20f, -0.042f);
            mesh.Ellipsoid(brow, new Vector3(0.12f, 0.037f, 0.045f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -side * (0.08f + delighted * 0.18f) + headTilt), MaterialMouth);
            mesh.Ellipsoid(
                RotateAroundZ(new Vector3(side * 0.37f, headY - 0.14f, 0.342f), new Vector3(0f, headY, 0f), headTilt),
                new Vector3(0.105f, 0.058f, 0.04f), headRotation, MaterialCheek);
        }

        float mouthWidth = 0.115f + happy * 0.055f + delighted * 0.035f;
        float speaking = MathF.Max(
            DialogueMouth(time, 3f, 4.5f),
            MathF.Max(DialogueMouth(time, 10.8f, 12.8f), DialogueMouth(time, 19.7f, 22f)));
        float mouthHeight = 0.018f + happy * 0.028f + delighted * 0.028f + speaking * 0.041f;
        Vector3 mouthCenter = RotateAroundZ(new Vector3(0f, headY - 0.19f, 0.409f), new Vector3(0f, headY, 0f), headTilt);
        mesh.Ellipsoid(mouthCenter, new Vector3(mouthWidth, mouthHeight, 0.032f), headRotation, MaterialMouth, happy * 0.052f);
        if (delighted > 0.35f)
        {
            mesh.Ellipsoid(mouthCenter + new Vector3(0f, -mouthHeight * 0.42f, 0.023f),
                new Vector3(mouthWidth * 0.48f, mouthHeight * 0.29f, 0.014f), headRotation, MaterialCheek);
        }

        mesh.Ellipsoid(new Vector3(0f, 0.91f + bob * 0.6f, 0.015f), new Vector3(0.43f, 0.12f, 0.31f),
            Quaternion.Identity, MaterialScarf);
        mesh.Ellipsoid(new Vector3(0.25f, 0.73f + bob * 0.6f, 0.26f), new Vector3(0.12f, 0.30f, 0.085f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.24f), MaterialScarf);
        mesh.Ellipsoid(new Vector3(-0.19f, 0.79f + bob * 0.6f, 0.28f), new Vector3(0.105f, 0.22f, 0.07f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.28f), MaterialScarf);

        mesh.Ellipsoid(new Vector3(-0.22f, 0.10f, 0.10f), new Vector3(0.24f, 0.14f, 0.31f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.1f), MaterialHardware);
        mesh.Ellipsoid(new Vector3(0.22f, 0.10f, 0.10f), new Vector3(0.24f, 0.14f, 0.31f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.1f), MaterialHardware);

        Vector3 leftShoulder = new(-0.29f, 0.69f + bob * 0.5f, 0.05f);
        Vector3 leftHand = new(-0.48f + 0.04f * MathF.Sin(time * 1.6f), 0.43f + bob * 0.4f, 0.23f);
        mesh.Limb(leftShoulder, leftHand, 0.105f, MaterialClay);
        mesh.Ellipsoid(leftHand, new Vector3(0.13f, 0.12f, 0.12f), Quaternion.Identity, MaterialClay);

        Vector3 rightShoulder = new(0.29f, 0.68f + bob * 0.5f, 0.05f);
        Vector3 rightHand = new(lanternX - 0.17f, lanternY - 0.04f, 0.25f);
        mesh.Limb(rightShoulder, rightHand, 0.105f, MaterialClay);
        mesh.Ellipsoid(rightHand, new Vector3(0.13f, 0.12f, 0.12f), Quaternion.Identity, MaterialClay);

        // The little lantern rises with Pip's confidence; its warm core is a true path emitter.
        mesh.Ellipsoid(new Vector3(lanternX, lanternY, 0.23f), new Vector3(0.17f, 0.23f, 0.15f),
            Quaternion.Identity, MaterialLantern);
        mesh.Ellipsoid(new Vector3(lanternX, lanternY, 0.365f), new Vector3(0.115f, 0.16f, 0.075f),
            Quaternion.Identity, MaterialLanternGlow);
        mesh.Quad(
            new Vector3(lanternX - 0.065f, lanternY - 0.11f, 0.443f),
            new Vector3(lanternX + 0.065f, lanternY - 0.11f, 0.443f),
            new Vector3(lanternX + 0.065f, lanternY + 0.11f, 0.443f),
            new Vector3(lanternX - 0.065f, lanternY + 0.11f, 0.443f),
            Vector3.UnitZ,
            MaterialLanternEmitter);
        mesh.Ellipsoid(new Vector3(lanternX, lanternY + 0.22f, 0.23f), new Vector3(0.13f, 0.055f, 0.12f),
            Quaternion.Identity, MaterialHardware);
        mesh.Ellipsoid(new Vector3(lanternX, lanternY - 0.22f, 0.23f), new Vector3(0.12f, 0.05f, 0.11f),
            Quaternion.Identity, MaterialHardware);
        mesh.Ellipsoid(new Vector3(lanternX, lanternY + 0.34f, 0.20f), new Vector3(0.035f, 0.15f, 0.035f),
            Quaternion.Identity, MaterialHardware);
    }

    private static void AddSet(MeshBuilder mesh)
    {
        // A matte midnight-blue cyclorama and a broad floor keep the portrait grounded.
        Vector3 a = new(-4f, -0.015f, -3f);
        Vector3 b = new(-4f, -0.015f, 4f);
        Vector3 c = new(4f, -0.015f, 4f);
        Vector3 d = new(4f, -0.015f, -3f);
        mesh.Quad(a, b, c, d, Vector3.UnitY, SetMaterial);
        mesh.Quad(new Vector3(-4f, 0f, -2.7f), new Vector3(4f, 0f, -2.7f),
            new Vector3(4f, 4.5f, -2.7f), new Vector3(-4f, 4.5f, -2.7f), Vector3.UnitZ, SetMaterial);
        mesh.Ellipsoid(new Vector3(0f, 0.015f, 0f), new Vector3(1.18f, 0.065f, 0.79f),
            Quaternion.Identity, MaterialHardware);
    }

    private static AreaLight CreateSoftbox(
        Vector3 position,
        Vector3 target,
        float width,
        float height,
        float radiance,
        Vector3 color,
        int sampleCount)
    {
        Quaternion orientation = FromToRotation(Vector3.UnitZ, Vector3.Normalize(target - position));
        return AreaLight.CreateRectangle(position, orientation, width, height, 12f, radiance, color, sampleCount);
    }

    private static float Blink(float time, float center)
    {
        float distance = MathF.Abs(time - center);
        return 1f - SmoothStep(0.075f, 0.16f, distance);
    }

    private static float DialogueMouth(float time, float start, float end) =>
        SmoothStep(start, start + 0.22f, time) * (1f - SmoothStep(end - 0.22f, end, time));

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static Vector3 RotateAroundZ(Vector3 point, Vector3 pivot, float angle)
    {
        Vector3 relative = point - pivot;
        return pivot + Vector3.Transform(relative, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle));
    }

    private static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        float dot = Vector3.Dot(from, to);
        if (dot < -0.9999f)
        {
            return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        }

        Vector3 cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1f + dot));
    }

    private sealed class MeshBuilder
    {
        private readonly List<RayTriangle> _triangles = new(3_200);
        private uint _primitive;

        internal List<RayTriangle> Triangles => _triangles;

        internal void Ellipsoid(Vector3 center, Vector3 radii, Quaternion rotation, uint materialId, float smile = 0)
        {
            RayVertex Point(float phi, float theta)
            {
                var vertex = EllipsoidVertex(center, radii, rotation, phi, theta);
                if (smile == 0)
                {
                    return vertex;
                }
                float x = MathF.Cos(phi) * MathF.Cos(theta);
                return vertex with { Position = vertex.Position + Vector3.Transform(Vector3.UnitY * (smile * x * x), rotation) };
            }
            for (int stack = 0; stack < SphereStacks; stack++)
            {
                float phi0 = -MathF.PI * 0.5f + MathF.PI * stack / SphereStacks;
                float phi1 = -MathF.PI * 0.5f + MathF.PI * (stack + 1) / SphereStacks;
                for (int segment = 0; segment < SphereSegments; segment++)
                {
                    float theta0 = MathF.Tau * segment / SphereSegments;
                    float theta1 = MathF.Tau * (segment + 1) / SphereSegments;
                    RayVertex a = Point(phi0, theta0);
                    RayVertex b = Point(phi1, theta0);
                    RayVertex c = Point(phi1, theta1);
                    RayVertex d = Point(phi0, theta1);
                    if (stack > 0)
                    {
                        AddTriangle(a, b, d, materialId);
                    }
                    if (stack < SphereStacks - 1)
                    {
                        AddTriangle(b, c, d, materialId);
                    }
                }
            }
        }

        internal void Limb(Vector3 start, Vector3 end, float radius, uint materialId)
        {
            Vector3 direction = end - start;
            float length = direction.Length();
            Quaternion rotation = FromToRotation(Vector3.UnitY, direction / length);
            Ellipsoid((start + end) * 0.5f, new Vector3(radius, length * 0.5f + radius * 0.35f, radius),
                rotation, materialId);
        }

        internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, uint materialId)
        {
            RayVertex va = Vertex(a, normal, Vector3.UnitX, new Vector2(0f, 0f));
            RayVertex vb = Vertex(b, normal, Vector3.UnitX, new Vector2(0f, 1f));
            RayVertex vc = Vertex(c, normal, Vector3.UnitX, new Vector2(1f, 1f));
            RayVertex vd = Vertex(d, normal, Vector3.UnitX, new Vector2(1f, 0f));
            AddTriangle(va, vb, vc, materialId);
            AddTriangle(va, vc, vd, materialId);
        }

        private static RayVertex EllipsoidVertex(Vector3 center, Vector3 radii, Quaternion rotation, float phi, float theta)
        {
            float cosPhi = MathF.Cos(phi);
            Vector3 unit = new(cosPhi * MathF.Cos(theta), MathF.Sin(phi), cosPhi * MathF.Sin(theta));
            Vector3 localPosition = unit * radii;
            Vector3 localNormal = Vector3.Normalize(new Vector3(unit.X / radii.X, unit.Y / radii.Y, unit.Z / radii.Z));
            Vector3 tangent = Vector3.Normalize(new Vector3(-MathF.Sin(theta), 0f, MathF.Cos(theta)));
            return Vertex(
                center + Vector3.Transform(localPosition, rotation),
                Vector3.Normalize(Vector3.Transform(localNormal, rotation)),
                Vector3.Normalize(Vector3.Transform(tangent, rotation)),
                new Vector2(theta / MathF.Tau, phi / MathF.PI + 0.5f));
        }

        private static RayVertex Vertex(Vector3 position, Vector3 normal, Vector3 tangent, Vector2 uv) =>
            new(position, normal, new Vector4(tangent, 1f), uv, Vector4.One);

        private void AddTriangle(RayVertex a, RayVertex b, RayVertex c, uint materialId) =>
            _triangles.Add(new RayTriangle(
                CharacterInstance,
                _primitive++,
                a,
                b,
                c,
                new RaySurface(materialId, TwoSided: true)));
    }
}
