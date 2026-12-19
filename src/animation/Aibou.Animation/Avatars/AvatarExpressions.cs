using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Animation.Avatars;

internal sealed class AvatarExpressions
{
    private static readonly Vector4 IdentityUv = new(1, 1, 0, 0);
    private readonly AvatarExpression[] _expressions;
    private readonly Dictionary<(int, string), Vector4> _baselines = [];

    public Dictionary<string, float> Effective { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<(int, string), Vector4> Materials { get; } = [];
    public Dictionary<int, Vector4> Textures { get; } = [];
    public float[][] Morphs { get; }

    public AvatarExpressions(AibouModel model, IContentManager? content)
    {
        _expressions = model.Avatar.Expressions;
        var counts = new int[model.Primitives.Length];
        foreach (AvatarExpression expression in _expressions)
        {
            Effective.Add(expression.Name, 0f);
            foreach (AvatarMorphBind bind in expression.MorphBinds)
            {
                ref int count = ref counts[bind.PrimitiveIndex];
                count = Math.Max(count, checked(bind.MorphIndex + 1));
            }

            foreach (AvatarMaterialBind bind in expression.MaterialBinds)
            {
                Vector4 baseline = bind.Parameter switch
                {
                    MaterialParameterNames.BaseColor or "matcapColor" => Vector4.One,
                    MaterialParameterNames.ShadeColor => new Vector4(0.65f, 0.58f, 0.72f, 1f),
                    MaterialParameterNames.RimColor => new Vector4(0.9f, 0.95f, 1f, 0f),
                    _ => Vector4.Zero,
                };
                if (content is not null && content.TryGetMaterial(model.Materials[bind.MaterialIndex], out var material)
                    && material is not null)
                {
                    baseline = material.GetVector(bind.Parameter, baseline);
                }

                _baselines[(bind.MaterialIndex, bind.Parameter)] = baseline;
                Materials[(bind.MaterialIndex, bind.Parameter)] = baseline;
            }

            foreach (AvatarTextureBind bind in expression.TextureBinds)
            {
                Textures[bind.MaterialIndex] = IdentityUv;
            }
        }

        Morphs = new float[counts.Length][];
        for (int i = 0; i < counts.Length; i++)
        {
            int count = counts[i];
            if (count > 0 && content is not null && content.TryGetMesh(model.Primitives[i].Mesh, out var mesh)
                && mesh is not null)
            {
                if (count > mesh.MorphTargets.Length)
                {
                    throw new ArgumentException($"Morph binding exceeds primitive {i}'s target count.", nameof(model));
                }

                count = mesh.MorphTargets.Length;
            }

            Morphs[i] = count == 0 ? [] : new float[count];
        }
    }

    public float Apply(Dictionary<string, float> inputs, Vector2 gaze, SkeletonPose pose)
    {
        float blink = 0f;
        float mouth = 0f;
        float look = 0f;
        foreach (AvatarExpression expression in _expressions)
        {
            string name = expression.Name;
            float weight = Math.Clamp(inputs.GetValueOrDefault(name) + GazeWeight(name, gaze), 0f, 1f);
            if (expression.IsBinary)
            {
                weight = weight > 0.5f ? 1f : 0f;
            }

            Effective[name] = weight;
            if (weight > 0f)
            {
                Group group = Classify(name);
                blink += Override(group != Group.Blink, expression.OverrideBlink, weight);
                mouth += Override(group != Group.Mouth, expression.OverrideMouth, weight);
                look += Override(group != Group.Look, expression.OverrideLookAt, weight);
            }
        }

        foreach (float[] weights in Morphs)
        {
            Array.Clear(weights);
        }

        foreach (var (key, value) in _baselines)
        {
            Materials[key] = value;
        }

        foreach (int material in Textures.Keys)
        {
            Textures[material] = IdentityUv;
        }

        // Compute all suppression from the unattenuated binary/continuous inputs, independent of declaration order.
        foreach (AvatarExpression expression in _expressions)
        {
            float suppression = Classify(expression.Name) switch
            {
                Group.Blink => blink,
                Group.Mouth => mouth,
                Group.Look => look,
                _ => 0f,
            };
            float weight = expression.IsBinary && suppression > 0f
                ? 0f : Effective[expression.Name] * MathF.Max(0f, 1f - suppression);
            Effective[expression.Name] = weight;
            if (weight > 0f)
            {
                Accumulate(expression, weight, pose);
            }
        }

        foreach (float[] weights in Morphs)
        {
            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = Math.Clamp(weights[i], 0f, 1f);
            }
        }

        return MathF.Max(0f, 1f - look);
    }

    private void Accumulate(AvatarExpression expression, float weight, SkeletonPose pose)
    {
        foreach (AvatarMorphBind bind in expression.MorphBinds)
        {
            Morphs[bind.PrimitiveIndex][bind.MorphIndex] += weight * bind.Weight;
        }

        foreach (AvatarMaterialBind bind in expression.MaterialBinds)
        {
            var key = (bind.MaterialIndex, bind.Parameter);
            Materials[key] += (bind.Target - _baselines[key]) * weight;
        }

        foreach (AvatarTextureBind bind in expression.TextureBinds)
        {
            var target = new Vector4(bind.Scale, bind.Offset.X, bind.Offset.Y);
            Textures[bind.MaterialIndex] += (target - IdentityUv) * weight;
        }

        foreach (AvatarBoneBind bind in expression.BoneBinds)
        {
            int i = bind.JointIndex;
            pose.LocalPositions[i] += bind.Translation * weight;
            Quaternion delta = Quaternion.Slerp(Quaternion.Identity, bind.Rotation, weight);
            pose.LocalRotations[i] = SkeletonPose.NormalizeOrIdentity(pose.LocalRotations[i] * delta);
        }
    }

    private enum Group { Other, Blink, Mouth, Look }

    private static Group Classify(string name) => name switch
    {
        "blink" or "blinkLeft" or "blinkRight" => Group.Blink,
        "aa" or "ih" or "ou" or "ee" or "oh" => Group.Mouth,
        "lookUp" or "lookDown" or "lookLeft" or "lookRight" => Group.Look,
        _ => Group.Other,
    };

    private static float GazeWeight(string name, Vector2 gaze) => name switch
    {
        "lookUp" => MathF.Max(gaze.Y, 0f),
        "lookDown" => MathF.Max(-gaze.Y, 0f),
        "lookRight" => MathF.Max(gaze.X, 0f),
        "lookLeft" => MathF.Max(-gaze.X, 0f),
        _ => 0f,
    };

    private static float Override(bool enabled, AvatarOverride mode, float weight) => !enabled ? 0f : mode switch
    {
        AvatarOverride.Block => 1f,
        AvatarOverride.Blend => weight,
        _ => 0f,
    };
}
