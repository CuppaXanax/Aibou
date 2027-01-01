using System.Numerics;
using Aibou.Animation;
using Aibou.Animation.Humanoid;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Modeling;
using Aibou.Modeling.Anime;
using Aibou.Modeling.HardSurface;
using Aibou.Modeling.Studio;
using Aibou.Rendering;
using Aibou.Rendering.Anime;
using Aibou.Rendering.Shaders;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CharacterModelingTests
{
    [Fact]
    public void DressForm_MapsCanonicalBonesAndWalkDrivesAlternatingLegsAndSecondaryMotion()
    {
        DressForm form = new(new(0, 1, 0), new(0, 1.1f, 0), new(0, 1.2f, 0), new(0, 1.3f, 0), new(0, 1.45f, 0),
            new(.16f, 1.4f, 0), new(.22f, 1.15f, 0), new(.24f, .92f, 0), new(.1f, .97f, 0),
            new(.08f, .52f, 0), new(.07f, .11f, 0), new(.07f, .03f, .11f), [], [], [], [], []);
        Rig rig = form.Skeleton(new(0, 1.53f, 0));
        AibouSkeleton skeleton = rig.Skeleton("fit", rig["Head"]);
        var map = HumanoidAvatarMap.BuildFromSkeleton(skeleton);
        Assert.All(Enum.GetValues<HumanoidBone>(), bone => Assert.Equal(rig[bone.ToString()], map.GetJointIndex(bone)));
        int cloth = rig["CoatSwing"];
        AnimeMotion motion = new(new(new(), skeleton, new(), default, default, default)
        {
            Springs = [new() { JointIndex = cloth, BoneLength = .46f, Stiffness = 160, Drag = .2f }]
        });
        void Sample(float phase) => motion.Sample(AnimePose.Walk, phase, Quaternion.Identity, 1f / 60,
            Matrix4x4.Identity, new(3, 0, 0));
        for (int tick = 0; tick < 12; tick++)
        {
            Sample(0);
        }
        Quaternion left = motion.Pose.LocalRotations[rig["LeftUpperLeg"]];
        Assert.NotEqual(left, motion.Pose.LocalRotations[rig["RightUpperLeg"]]);
        Assert.NotEqual(Quaternion.Identity, motion.Pose.LocalRotations[cloth]);
        Sample(.5f);
        Assert.Equal(left, motion.Pose.LocalRotations[rig["RightUpperLeg"]]);
    }

    [Fact]
    public void JoiningCachedLevels_RebasesEachIndexAndMeshletOnce()
    {
        var sheet = Forms.Grid(11, 10, (u, v) => new((float)u, (float)v, 0));
        var part = GeometryPreprocessor.BuildLodsAndMeshlets("panel", sheet.Vertices, sheet.Indices);
        string directory = Path.Combine(AppContext.BaseDirectory, $"lod-cache-{Guid.NewGuid():N}");
        try
        {
            PartCache cache = new(directory);
            cache.Part("panel", "v1", () => part);
            var cached = cache.Part("panel", "v1", () => throw new InvalidOperationException());
            var both = Forms.Join("pair", part, cached);
            Assert.Equal(part.Lods.Length, both.Lods.Length);
            for (int i = 0; i < part.Lods.Length; i++)
            {
                var a = part.Lods[i];
                var b = both.Lods[i];
                Assert.Equal(2 * a.IndexCount, b.IndexCount);
                Assert.Equal(b.IndexOffset + a.IndexCount, b.Meshlets[a.Meshlets.Length].TriangleOffset);
                Assert.Equal(part.Indices[a.IndexOffset] + (uint)part.Vertices.Length, both.Indices[b.IndexOffset + a.IndexCount]);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Lathe_PolesDoNotEmitCollapsedFacesOrInvertTheBase()
    {
        var cone = Tooling.Revolve([Vector2.Zero, Vector2.UnitX, Vector2.UnitY]);
        for (int i = 0; i < cone.Indices.Length; i += 3)
        {
            var a = cone.Vertices[cone.Indices[i]];
            var b = cone.Vertices[cone.Indices[i + 1]];
            var c = cone.Vertices[cone.Indices[i + 2]];
            var area = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            Assert.True(Vector3.Dot(area, a.Normal) > 0);
            if (a.Position.Y == 0 && b.Position.Y == 0 && c.Position.Y == 0)
            {
                Assert.True(area.Y < 0);
            }
        }
    }

    [Fact]
    public void ConcaveStock_MirroredCapsKeepWindingAndSharpSideNormals()
    {
        var mesh = Tooling.Transform(Tooling.Extrude(
            [new(0, 0), new(2, 0), new(2, 2), new(1, 1), new(0, 2)], 1), Matrix4x4.CreateScale(-1, 2, 1));
        float area = 0;
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            Vector3 cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);
            Assert.True(Vector3.Dot(Vector3.Normalize(cross), a.Normal) > .999f);
            area += Math.Max(0, cross.Z / 2);
        }
        Assert.Equal(6f, area, 5);
    }

    [Fact]
    public void Actor_TurnUsesHeadSpaceAndUpdatesOneExistingPose()
    {
        using var host = AibouHostBuilder.Create().AddContentSystem().AddAnimationSystem(2).Build();
        host.Start();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        Rig rig = new();
        int joint = rig.Add("Head", Vector3.UnitY);
        RenderScene scene = new(1);
        AibouMesh mesh = new()
        {
            HeadBoneIndex = joint,
            MorphTargets = [.. Enumerable.Range(0, 5).Select(_ => new AibouMorphTarget())]
        };
        AnimeCharacter character = new(mesh, rig.Skeleton("portrait", joint),
            new() { Width = 1, Height = 1, RgbaPixels = [0, 0, 0, 0] }, default, Vector3.One, Vector3.One);
        using var actor = new AnimeActor(character, host.Services.GetRequiredService<ContentManager>(), animation, scene);
        actor.Update(Vector3.UnitX, Quaternion.Identity);
        host.RunFrames(1);
        Assert.True(scene.TryGetInstance(actor.Instance, out var first));
        actor.Update(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), 1, .5f);
        host.RunFrames(1);
        Assert.True(scene.TryGetInstance(actor.Instance, out var second));
        Assert.Equal(first.Mesh, second.Mesh);
        Assert.Equal(first.Material, second.Material);
        Assert.True(animation.TryGetDeformation(first.Deformation, out var pose));
        Assert.Equal(1f, pose.PreviousMorphWeights[1]);
        Assert.Equal(0f, pose.CurrentMorphWeights[1]);
        Assert.NotEqual(pose.PreviousBoneMatrices[joint], pose.CurrentBoneMatrices[joint]);
    }

    [Fact]
    public void TurningLock_FollowsAnArcWithoutMovingOtherSurfaces()
    {
        Float3 root = new(.08f, 1.5f, 0);
        Float3 halfway = new(.04f, 1.5f, .04f);
        Float3 Correct(float u) => halfway + AnimeSurface.Displace(root, halfway, default, new(u, 0), 0,
            new(.5f, 0, 0, 0), default, default, default);
        Float3 lockPoint = Correct(20.5f);
        Assert.Equal(.08f, float.Hypot(lockPoint.x, lockPoint.z), 5);
        Assert.Equal(halfway, Correct(.5f));
    }

    [Fact]
    public void DrawnFace_RespondsToKeyVisibilityAndIrradiance()
    {
        SurfaceValues face = new() { TexCoord1 = new(4, .8f), BaseColor = new(1) };
        LightValues light = new() { LightDirection = new(0, 0, 1), LightColor = new(1, .5f, .25f), Shadow = 1 };
        Float3 lit = AnimeSurface.Light(face, light);
        Assert.True(lit.x > lit.y && lit.y > lit.z);
        light.Shadow = 0;
        Float3 shadow = AnimeSurface.Light(face, light);
        Assert.True(shadow.x < lit.x);
        light.LightDirection = new(0, 0, -1);
        Float3 back = AnimeSurface.Light(face, light);
        Assert.True(back.x < shadow.x);
        light.AmbientIrradiance = new(0, 0, 1);
        Assert.True(AnimeSurface.Light(face, light).z > back.z);
    }

    [Fact]
    public void Sheet_MatchesMeasuredQuarterAndUsesProfileAtSixty()
    {
        DrawingSheet sheet = new(.001, 0, 0, 0, [(0, 0, 0, 1), (30, 1, 1, 2), (90, 2, 2, 3)]);
        Assert.Equal(30, sheet.Nearest(-45));
        Assert.Equal(90, sheet.Nearest(60));
    }

    [Fact]
    public void PartCache_IsolatesRevisionsAndPreviewAndReturnsUnmodifiedStreams()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, $"model-cache-{Guid.NewGuid():N}");
        try
        {
            static AibouMesh Build() => Forms.Grid(1, 1, (u, v) => new((float)u, (float)v, 0));
            PartCache cache = new(directory);
            AibouMesh first = cache.Part("sheet", "a", Build);
            first.Vertices[0].Position = Vector3.One;
            AibouMesh second = cache.Part("sheet", "a", () => throw new InvalidOperationException());
            Assert.Equal(Vector3.Zero, second.Vertices[0].Position);
            cache.Part("sheet", "b", Build);
            PartCache preview = new(directory, preview: true);
            preview.Part("sheet", "b", Build);
            Assert.Equal(2, cache.Built);
            Assert.Equal(1, cache.Reused);
            Assert.Equal(1, preview.Built);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Carve_IsIndependentOfSchedulingAndHasAClosedEquator()
    {
        Field sphere = Solids.Ellipsoid(default, Vector3.One);
        AibouMesh a = Solids.Carve(sphere, new(-1.2f), new(1.2f), .15, 1);
        AibouMesh b = Solids.Carve(sphere, new(-1.2f), new(1.2f), .15, 2);
        Assert.Equal(a.Indices, b.Indices);
        Assert.Equal(a.Vertices.Select(v => v.Position), b.Vertices.Select(v => v.Position));
        Assert.All(a.Vertices, v => Assert.InRange(Vector3.Dot(v.Normal, v.Position), .999f, 1.001f));
        Vector3[] seam = Assert.Single(Seams.Trace(a, (_, y, _) => y));
        Assert.Equal(seam[0], seam[^1]);
        Assert.All(seam, p => Assert.InRange(Math.Abs(p.Y), 0, .00001f));
    }

    [Fact]
    public void Bind_CombinesDuplicateJointsBeforeTruncatingAndNormalizing()
    {
        Rig rig = new();
        for (int i = 0; i < 5; i++)
        {
            rig.Add($"Bone{i}", Vector3.UnitY * i, i - 1);
        }
        AibouVertex vertex = new();
        rig.Bind(ref vertex, (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (0, 5));
        Assert.Equal(0u, vertex.BoneIndex0);
        Assert.Equal(2u, vertex.BoneIndex3);
        Assert.Equal(new Vector4(6, 5, 4, 3) / 18, vertex.BoneWeights);
    }

    [Fact]
    public void HeadlessPhoto_ResolvesNearestMeshWithAnimeSurface()
    {
        var catalog = BuiltInMaterialShaderCatalog.Create(new WgslGraphEmitter());
        Assert.True(catalog.RegisterSurface(AnimeSurface.Surface, AnimeSurface.Module).HasSurfaceLighting);
        AibouMesh Quad(float z, Vector4 color)
        {
            AibouMesh mesh = Forms.Grid(1, 1, (u, v) => new((float)u - .5f, (float)v - .5f, z));
            foreach (ref AibouVertex vertex in mesh.Vertices.AsSpan())
            {
                vertex.Color = color;
                vertex.TexCoord1 = new((float)AnimeKind.Face, .8f);
            }
            return mesh;
        }
        PhotoStudio studio = new() { Size = 16, SamplesPerAxis = 1 };
        Photo shot = studio.Shoot(new("front", 0, 0, 2), [Quad(.2f, Vector4.UnitX), Quad(0, Vector4.UnitY)], AnimeSurface.Light);
        Assert.InRange(shot.Pixels[(8 * 16 + 8) * 4], (byte)254, (byte)255);
        Assert.Equal(0, shot.Pixels[(8 * 16 + 8) * 4 + 1]);
    }
}
