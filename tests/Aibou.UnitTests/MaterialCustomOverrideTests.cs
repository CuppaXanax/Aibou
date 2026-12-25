using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Dispatch;
using Aibou.Rendering.Materials;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MaterialCustomOverrideTests
{
    [Fact]
    public void RenderScene_CustomOverridesAreIsolatedAndClearRestoresMaterialValues()
    {
        var scene = new RenderScene(maxInstances: 2);
        var material = new AssetHandle<AibouMaterial>(17);
        uint scalarInstance = scene.AddInstance(default, material, Matrix4x4.Identity);
        uint vectorInstance = scene.AddInstance(default, material, Matrix4x4.Identity);
        MaterialCustomArray materialData = default;
        materialData[0] = new Vector4(1f, 2f, 3f, 4f);
        materialData[1] = new Vector4(5f, 6f, 7f, 8f);

        Assert.True(scene.SetMaterialCustomScalar(scalarInstance, MaterialParameterNames.Custom0, 9f));
        Assert.True(scene.SetMaterialCustomVector(vectorInstance, MaterialParameterNames.Custom0, new Vector4(10f, 11f, 12f, 13f)));
        Assert.True(scene.SetMaterialCustomScalar(scalarInstance, MaterialParameterNames.Custom1, 14f));

        Assert.True(scene.TryGetInstance(scalarInstance, out RenderInstance scalar));
        Assert.True(scene.TryGetInstance(vectorInstance, out RenderInstance vector));
        Assert.Equal(material, scalar.Material);
        Assert.Equal(material, vector.Material);
        Assert.Equal(
            new Vector4(9f, 2f, 3f, 4f),
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in scalar)[0]);
        Assert.Equal(
            new Vector4(10f, 11f, 12f, 13f),
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in vector)[0]);
        Assert.Equal(
            new Vector4(14f, 6f, 7f, 8f),
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in scalar)[1]);

        Assert.True(scene.ClearMaterialCustomOverride(scalarInstance, MaterialParameterNames.Custom0));
        Assert.True(scene.TryGetInstance(scalarInstance, out scalar));
        Assert.Equal(
            materialData[0],
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in scalar)[0]);
        Assert.Equal(
            new Vector4(10f, 11f, 12f, 13f),
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in vector)[0]);
    }

    [Fact]
    public void RenderScene_RemovingInstanceDoesNotLeakCustomOverridesIntoReusedSlot()
    {
        var scene = new RenderScene(maxInstances: 1);
        uint original = scene.AddInstance(default, default, Matrix4x4.Identity);
        Assert.True(scene.SetMaterialCustomVector(original, MaterialParameterNames.Custom3, new Vector4(1f, 2f, 3f, 4f)));
        Assert.True(scene.RemoveInstance(original));

        uint reused = scene.AddInstance(default, default, Matrix4x4.Identity);
        Assert.NotEqual(original, reused);
        Assert.True(scene.TryGetInstance(reused, out RenderInstance instance));
        MaterialCustomArray materialData = default;
        materialData[3] = new Vector4(5f, 6f, 7f, 8f);
        Assert.Equal(
            materialData[3],
            FrameObjectUploader.ResolveMaterialCustomData(materialData, in instance)[3]);
    }

    [Fact]
    public void RenderScene_CustomOverrideNamesAreLimitedToTheFourTypedRows()
    {
        var scene = new RenderScene(maxInstances: 1);
        uint instance = scene.AddInstance(default, default, Matrix4x4.Identity);

        Assert.Throws<ArgumentException>(() =>
            scene.SetMaterialCustomVector(instance, "custom4", Vector4.One));
    }
}
