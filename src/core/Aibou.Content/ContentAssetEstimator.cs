using Aibou.Content.Assets;

namespace Aibou.Content;

internal static class ContentAssetEstimator
{
    internal static long Estimate(AibouMaterial asset) =>
        96L + StringBytes(asset.Name) + StringBytes(asset.ShaderTemplate) +
        (asset.ShaderSurfaceContractId.HasValue ? 32L : 0L) +
        sizeof(int) +
        (asset.FeatureOverrides?.Sum(StringBytes) ?? 0) +
        asset.Scalars.Sum(pair => StringBytes(pair.Key) + sizeof(float) + 24L) +
        asset.Vectors.Sum(pair => StringBytes(pair.Key) + 16L + 24L) +
        asset.Textures.Sum(pair => StringBytes(pair.Key) + sizeof(uint) * 2L + 24L);

    internal static long Estimate(AibouSkeleton asset) =>
        32L + asset.Joints.Sum(joint => 112L + StringBytes(joint.Name) + StringBytes(joint.HumanoidBoneName));

    internal static long Estimate(AibouAnimationClip asset)
    {
        long bytes = 32L + StringBytes(asset.Name);
        foreach (JointAnimationChannel channel in asset.JointChannels)
        {
            bytes += 16L + channel.Times.Length * sizeof(float) +
                (channel.Translations?.Length ?? 0) * 12L +
                (channel.Rotations?.Length ?? 0) * 16L +
                (channel.Scales?.Length ?? 0) * 12L;
        }

        foreach (MorphAnimationChannel channel in asset.MorphChannels)
        {
            bytes += 16L + (channel.Times.Length + channel.Weights.Length) * sizeof(float);
        }

        return bytes;
    }

    internal static long Estimate(AibouModel asset) =>
        96L + StringBytes(asset.Name) + StringBytes(asset.SourceUri) +
        asset.Meshes.Length * 8L + asset.Materials.Length * 8L +
        asset.Primitives.Length * 24L + asset.Animations.Length * 8L +
        asset.Nodes.Sum(node => 64L + StringBytes(node.Name)) +
        Estimate(asset.Avatar);

    private static long Estimate(AvatarDefinition avatar)
    {
        AvatarMetadata meta = avatar.Metadata;
        return 160L + StringBytes(meta.Format) + StringBytes(meta.Name) + StringBytes(meta.Version) +
            StringBytes(meta.CopyrightInformation) + StringBytes(meta.ContactInformation) +
            StringBytes(meta.ThirdPartyLicenses) + StringBytes(meta.LicenseUrl) +
            meta.Authors.Sum(StringBytes) + meta.References.Sum(StringBytes) +
            meta.Permissions.Sum(pair => StringBytes(pair.Key) + StringBytes(pair.Value) + 24L) +
            avatar.Expressions.Sum(e => 64L + StringBytes(e.Name) + e.MorphBinds.Length * 12L +
                e.MaterialBinds.Sum(b => 32L + StringBytes(b.Parameter)) + e.TextureBinds.Length * 20L + e.BoneBinds.Length * 32L) +
            avatar.Springs.Sum(s => 48L + StringBytes(s.Name) + s.Joints.Length * 32L + s.ColliderIndices.Length * 4L) +
            avatar.Colliders.Length * 32L + avatar.Constraints.Length * 28L +
            (avatar.LookAt is null ? 0 : 64L) + (avatar.FirstPerson?.Annotations.Length ?? 0) * 8L;
    }

    private static long StringBytes(string? value) => (value?.Length ?? 0) * sizeof(char);
}
