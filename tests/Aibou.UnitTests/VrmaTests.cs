using System.Numerics;
using System.Text;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VrmaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceAndCookedMotion_RetargetBodyAndSampleFaceAndGaze(bool cooked)
    {
        byte[] bytes = GenerateMotion();
        if (cooked)
        {
            using var source = new MemoryStream(bytes);
            var package = await new VrmaAssetImporter().ImportModelAsync("wave.vrma", source);
            using var output = new MemoryStream();
            AibouBinaryCodec.WriteModelPackage(output, package);
            bytes = output.ToArray();
        }

        using var host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddContentProvider(_ => new MotionProvider(bytes))
            .Build();
        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var handle = await content.LoadModelAsync(cooked ? "mem://wave.aiboubin" : "mem://wave.VRMA");
        Assert.True(content.TryGetModel(handle, out var model));
        Assert.Empty(model!.Meshes);
        Assert.True(content.TryGetSkeleton(model.Skeleton, out var sourceRig));
        Assert.True(content.TryGetAnimationClip(Assert.Single(model.Animations), out var clip));
        Assert.Equal("wave", clip!.Name);
        var map = HumanoidAvatarMap.BuildFromSkeleton(sourceRig!);
        int hips = map.GetJointIndex(HumanoidBone.Hips);
        int head = map.GetJointIndex(HumanoidBone.Head);
        Assert.True(hips >= 0 && head > hips);
        Assert.Equal(hips, sourceRig!.Joints[head].ParentIndex);
        Assert.Equal(head, sourceRig.HeadBoneIndex);

        var target = new AibouSkeleton
        {
            Joints =
            [
                new SkeletonJoint { Name = "root" },
                new SkeletonJoint { Name = "hips", ParentIndex = 0,
                    RestLocalTransform = new Transform(Vector3.UnitY * 2, Quaternion.Identity, Vector3.One) },
                new SkeletonJoint { Name = "head", ParentIndex = 1 }
            ]
        };
        var pose = new SkeletonPose(target);
        var player = new VrmaPlayer(sourceRig, clip, HumanoidAvatarMap.BuildFromSkeleton(target));
        player.Sample(1.5f, pose, loop: true);
        Assert.Equal(new Vector3(1, 2, 0), pose.LocalPositions[1]);
        Quaternion expected = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4);
        Assert.True(Quaternion.Dot(expected, pose.LocalRotations[2]) > 0.9999f);
        Assert.True(Quaternion.Dot(expected, player.LookAtRotation!.Value) > 0.9999f);
        Assert.Equal(new Vector3(0, 0.2f, 0.1f), player.LookAtOffsetFromHeadBone);
        Assert.Equal(0.75f, player.Expressions["happy"]);
        Assert.Equal(0f, player.Expressions["grin"]);
        player.Sample(2, pose);
        Assert.Equal(1f, player.Expressions["happy"]);
        Assert.Equal(1f, player.Expressions["grin"]);
    }

    [Theory]
    [InlineData("VRMC_vrm_animation", "VRMC_vrm")]
    [InlineData("\"head\":{\"node\":0}", "\"head\":{\"node\":1}")]
    [InlineData("\"children\":[0]", "\"children\":[1]")]
    [InlineData("\"output\":1", "\"output\":2")]
    [InlineData("\"byteLength\":24", "\"byteLength\":8")]
    public async Task InvalidMotion_FailsImport(string original, string replacement)
    {
        using var stream = new MemoryStream(GenerateMotion(MotionJson.Replace(original, replacement, StringComparison.Ordinal)));
        await Assert.ThrowsAsync<InvalidDataException>(() => new VrmaAssetImporter().ImportModelAsync("bad.vrma", stream));
    }

    private sealed class MotionProvider(byte[] bytes) : IContentProvider
    {
        public string Name => "VRMA fixture";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.Ordinal);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }

    private const string MotionJson = """
        {
          "asset":{"version":"2.0"},
          "extensionsUsed":["VRMC_vrm_animation"],
          "extensions":{"VRMC_vrm_animation":{
            "specVersion":"1.0",
            "humanoid":{"humanBones":{"hips":{"node":1},"head":{"node":0}}},
            "expressions":{"preset":{"happy":{"node":2}},"custom":{"grin":{"node":3}}},
            "lookAt":{"node":4,"offsetFromHeadBone":[0,0.2,0.1]}
          }},
          "nodes":[{"name":"pelvis"},{"name":"skull","translation":[0,1,0],"children":[0]},{},{},{}],
          "animations":[{"name":"wave","samplers":[
            {"input":0,"output":1},{"input":0,"output":2},{"input":0,"output":3},
            {"input":0,"output":3,"interpolation":"STEP"}
          ],"channels":[
            {"sampler":0,"target":{"node":1,"path":"translation"}},
            {"sampler":1,"target":{"node":0,"path":"rotation"}},
            {"sampler":1,"target":{"node":4,"path":"rotation"}},
            {"sampler":2,"target":{"node":2,"path":"translation"}},
            {"sampler":3,"target":{"node":3,"path":"translation"}}
          ]}],
          "buffers":[{"byteLength":88}],
          "bufferViews":[
            {"buffer":0,"byteLength":8},
            {"buffer":0,"byteOffset":8,"byteLength":24},
            {"buffer":0,"byteOffset":32,"byteLength":32},
            {"buffer":0,"byteOffset":64,"byteLength":24}
          ],
          "accessors":[
            {"bufferView":0,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[1]},
            {"bufferView":1,"componentType":5126,"count":2,"type":"VEC3"},
            {"bufferView":2,"componentType":5126,"count":2,"type":"VEC4"},
            {"bufferView":3,"componentType":5126,"count":2,"type":"VEC3"}
          ]
        }
        """;

    private static byte[] GenerateMotion(string json = MotionJson)
    {
        byte[] text = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) & ~3));
        float[] data = [0, 1, 0, 1, 0, 1, 1, 0, 0, 0, 0, 1, 0, 0.7071068f, 0, 0.7071068f, 0, 0, 0, 1.5f, 0, 0];
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x46546C67);
        writer.Write(2);
        writer.Write(28 + text.Length + data.Length * sizeof(float));
        writer.Write(text.Length);
        writer.Write(0x4E4F534A);
        writer.Write(text);
        writer.Write(data.Length * sizeof(float));
        writer.Write(0x004E4942);
        foreach (float value in data)
        {
            writer.Write(value);
        }
        return stream.ToArray();
    }
}
