using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Authoring;

/// <summary>A value-parameter snapshot and ordered stack of reusable surface functions.</summary>
public sealed class Material<T> where T : struct, IMaterialSurface
{
    private readonly Func<T, SurfaceInput, Surface, Surface>[] _layers;

    internal Material(string name, T parameters, Func<T, SurfaceInput, Surface, Surface>[] layers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Parameters = parameters;
        _layers = layers;
    }

    /// <summary>Gets the asset name.</summary>
    public string Name { get; }
    /// <summary>Gets a copy of the instance parameters.</summary>
    public T Parameters { get; }

    /// <summary>Inherits every layer, overriding fields without mutating the parent.</summary>
    public Material<T> Derive(string name, Func<T, T> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        return new(name, overrides(Parameters), _layers);
    }

    /// <summary>Appends a function that can modify individual channels of the previous result.</summary>
    public Material<T> Layer(Func<T, SurfaceInput, Surface, Surface> function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return new(Name, Parameters, [.. _layers, function]);
    }

    /// <summary>Appends a masked layer, evaluated with the derived instance's parameters.</summary>
    public Material<T> Layer(Func<T, SurfaceInput, Surface> function, Func<T, SurfaceInput, float> mask)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(mask);
        return Layer((p, input, previous) => Surface.Blend(previous, function(p, input), mask(p, input)));
    }

    /// <summary>Evaluates the complete layer stack in authoring order.</summary>
    public Surface Evaluate(SurfaceInput input)
    {
        T parameters = Parameters;
        Surface result = parameters.Evaluate(input);
        foreach (var layer in _layers)
        {
            result = layer(parameters, input, result);
        }
        return result;
    }

    /// <summary>Compiles the UV surface once into standard renderer maps and registers an instance.</summary>
    public AssetHandle<AibouMaterial> Build(IContentManager content, int width, int height,
        MaterialBlendMode blend = MaterialBlendMode.Opaque, float alphaCutoff = 0,
        string? shaderTemplate = null, bool doubleSided = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int count = checked(width * height);
        var colors = new byte[checked(count * 4)];
        var properties = new byte[colors.Length];
        byte[]? normals = null;
        Vector3[]? emission = null;
        Vector3 peak = Vector3.Zero;
        for (int i = 0; i < count; i++)
        {
            var uv = new Vector2((i % width + 0.5f) / width, (i / width + 0.5f) / height);
            Surface s = Evaluate(new(uv));
            Pack(colors, i, s.BaseColor, color: true);
            Pack(properties, i, new(1, s.Roughness, s.Metallic, 1));
            if (s.UnitNormal != Vector3.UnitZ && normals is null)
            {
                normals = new byte[colors.Length];
                for (int j = 0; j < i; j++)
                {
                    Pack(normals, j, new(0.5f, 0.5f, 1, 1));
                }
            }
            if (normals is not null)
            {
                Pack(normals, i, new(s.UnitNormal * 0.5f + new Vector3(0.5f), 1));
            }
            if (s.Emissive != Vector3.Zero)
            {
                emission ??= new Vector3[count];
                emission[i] = Vector3.Max(s.Emissive, Vector3.Zero);
                peak = Vector3.Max(peak, emission[i]);
            }
        }

        var asset = new AibouMaterial
        {
            Name = Name, BlendMode = blend, AlphaCutoff = alphaCutoff,
            ShaderTemplate = shaderTemplate, DoubleSided = doubleSided
        };
        asset.Vectors[MaterialParameterNames.BaseColor] = Vector4.One;
        asset.Scalars[MaterialParameterNames.Metallic] = 1;
        asset.Scalars[MaterialParameterNames.Roughness] = 1;
        Add(MaterialParameterNames.BaseColor, colors);
        Add(MaterialParameterNames.MetalRough, properties);
        if (normals is not null)
        {
            Add(MaterialParameterNames.Normal, normals);
        }
        if (emission is not null)
        {
            Vector3 scale = Vector3.Max(peak, new Vector3(1e-8f));
            var pixels = new byte[colors.Length];
            for (int i = 0; i < count; i++)
            {
                Pack(pixels, i, new(emission[i] / scale, 1), color: true);
            }
            asset.Vectors[MaterialParameterNames.Emissive] = new(peak, 1);
            Add(MaterialParameterNames.Emissive, pixels);
        }
        return content.RegisterMaterial(asset);

        void Add(string slot, byte[] pixels) =>
            asset.Textures[slot] = content.RegisterTexture(new AibouTexture
            {
                Name = $"{Name}.{slot}", Width = (uint)width, Height = (uint)height,
                Format = AibouTextureFormat.Rgba8Unorm, IsSrgb = false, RgbaPixels = pixels
            });
    }

    private static void Pack(byte[] data, int index, Vector4 value, bool color = false)
    {
        for (int c = 0; c < 4; c++)
        {
            float channel = Math.Clamp(value[c], 0, 1);
            // Standard raster and path surfaces decode authored RGB with pow(x, 2.2).
            if (color && c < 3)
            {
                channel = MathF.Pow(channel, 1f / 2.2f);
            }
            data[index * 4 + c] = checked((byte)MathF.Round(channel * 255));
        }
    }
}
