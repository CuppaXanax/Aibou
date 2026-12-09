using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

public struct DirectionalLight
{
    public Vector3 Direction;
    public Vector3 Color;
    public float Intensity;
    public bool CastsShadows;
    public Matrix4x4 LightViewProjection;

    public static DirectionalLight CreateDefault()
    {
        var dir = Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        var view = Matrix4x4.CreateLookAt(-dir * 12f, Vector3.Zero, Vector3.UnitY);
        var proj = Matrix4x4.CreateOrthographic(12f, 12f, 0.5f, 30f);
        return new DirectionalLight
        {
            Direction = dir,
            Color = new Vector3(1.0f, 0.96f, 0.90f),
            Intensity = 2.4f,
            CastsShadows = true,
            LightViewProjection = view * proj
        };
    }
}
