using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Samples.Materials;
using static Aibou.Content.Assets.MaterialParameterNames;
using static System.Numerics.Matrix4x4;

namespace HeadLab;

sealed class StudyMesh
{
    const int KindCount = 6;
    const int Textured = 0;
    const int Seam = 1;

    readonly RenderScene scene;
    readonly AssetHandle<AibouMaterial>[,] materials = new AssetHandle<AibouMaterial>[KindCount, 2];
    readonly uint[,] instances = new uint[KindCount, 2];
    readonly bool[,] hasInstance = new bool[KindCount, 2];
    uint layers = ClaySurface.All;
    bool headOnly;
    Vector4 facing;

    public StudyMesh(Study study, ContentManager content, RenderScene scene)
    {
        ArgumentNullException.ThrowIfNull(study);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(scene);
        this.scene = scene;

        AssetHandle<AibouTexture> atlas = content.RegisterTexture(study.Atlas);
        AssetHandle<AibouTexture> fingerprints = content.RegisterTexture(new AibouTexture
        {
            Name = "HeadLab clay fingerprints",
            Width = ClayPrints.Size,
            Height = ClayPrints.Size,
            RgbaPixels = ClayPrints.Generate(),
            Format = AibouTextureFormat.Rgba8Unorm,
            IsSrgb = false
        });
        SeamTexture seamTexture = CreateSeamTexture(study.Rebuilt, study.Atlas.IsSrgb);
        AssetHandle<AibouTexture> seamColors = content.RegisterTexture(seamTexture.Texture);

        for (int kind = 0; kind < KindCount; kind++)
        {
            for (int part = Textured; part <= Seam; part++)
            {
                var material = new AibouMaterial
                {
                    Name = $"HeadLab Clay {kind} {(part == Seam ? "seams" : "atlas")}",
                    ShaderSurfaceContractId = ClayMaterial.Surface.ContractAssetId,
                    ShaderSurfaceId = ClayMaterial.Surface.SurfaceId,
                    ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                    CullMode = MaterialCullMode.None,
                    Scalars = { [Roughness] = study.Roughness },
                    Vectors = { [BaseColor] = Vector4.One },
                    Textures =
                    {
                        [Custom0] = fingerprints,
                        [BaseColor] = part == Seam ? seamColors : atlas
                    }
                };

                ClayMaterial.Parameters.SetKind(material, kind);
                materials[kind, part] = content.RegisterMaterial(material);
            }

            RegisterPart(study.Rebuilt, kind, Textured, content, seamTexture.Uvs);
            RegisterPart(study.Rebuilt, kind, Seam, content, seamTexture.Uvs);
        }
    }

    public void Update(uint layers, bool headOnly, Vector4 facing)
    {
        bool layersChanged = this.layers != layers;
        bool headOnlyChanged = this.headOnly != headOnly;
        bool facingChanged = this.facing != facing;
        if (!layersChanged && !headOnlyChanged && !facingChanged)
        {
            return;
        }

        for (int kind = 0; kind < KindCount; kind++)
        {
            for (int part = Textured; part <= Seam; part++)
            {
                if (!hasInstance[kind, part])
                {
                    continue;
                }

                uint instance = instances[kind, part];
                if (layersChanged)
                {
                    ClayMaterial.Parameters.SetLayers(scene, instance, (float)layers);
                }

                if (headOnlyChanged && kind >= 4)
                {
                    scene.SetViewMask(instance, headOnly ? 0u : uint.MaxValue);
                }

                if (facingChanged)
                {
                    ClayMaterial.Parameters.SetFacing(scene, instance, facing);
                }
            }
        }

        this.layers = layers;
        this.headOnly = headOnly;
        this.facing = facing;
    }

    static SeamTexture CreateSeamTexture(List<Vector4> packed, bool isSrgb)
    {
        // Study packs position, normal and paint for each of three corners.
        int triangleCount = packed.Count / 9;
        Vector2[] uvs = new Vector2[triangleCount];
        int seamCount = 0;
        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            if (packed[triangle * 9 + 2].W > 0.5f)
            {
                seamCount++;
            }
        }

        int width = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(seamCount)));
        int height = Math.Max(1, (seamCount + width - 1) / width);
        byte[] pixels = new byte[width * height * 4];
        int nextSeam = 0;
        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            int first = triangle * 9;
            if (packed[first + 2].W <= 0.5f)
            {
                continue;
            }

            int x = nextSeam % width;
            int y = nextSeam / width;
            uvs[triangle] = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
            Vector3 color = (LinearColor(first + 2) + LinearColor(first + 5) + LinearColor(first + 8)) / 3f;
            int pixel = (y * width + x) * 4;
            if (isSrgb)
            {
                color = new Vector3(EncodeSrgb(color.X), EncodeSrgb(color.Y), EncodeSrgb(color.Z));
            }
            pixels[pixel] = ToByte(color.X);
            pixels[pixel + 1] = ToByte(color.Y);
            pixels[pixel + 2] = ToByte(color.Z);
            pixels[pixel + 3] = 255;
            nextSeam++;
        }

        return new SeamTexture(new AibouTexture
        {
            Name = "HeadLab seam colors",
            Width = (uint)width,
            Height = (uint)height,
            RgbaPixels = pixels,
            Format = isSrgb ? AibouTextureFormat.Rgba8Srgb : AibouTextureFormat.Rgba8Unorm,
            IsSrgb = isSrgb,
            GenerateMips = false
        }, uvs);

        Vector3 LinearColor(int index)
        {
            Vector4 paint = packed[index];
            Vector3 color = new(paint.X, paint.Y, paint.Z);
            return isSrgb
                ? new Vector3(DecodeSrgb(color.X), DecodeSrgb(color.Y), DecodeSrgb(color.Z))
                : color;
        }

        static float DecodeSrgb(float value) =>
            value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);

        static float EncodeSrgb(float value) =>
            value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1f / 2.4f) - 0.055f;

        static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
    }

    void RegisterPart(List<Vector4> packed, int kind, int part, ContentManager content, Vector2[] seamUvs)
    {
        List<AibouVertex> vertices = [];
        List<uint> indices = [];
        Dictionary<(Vector3 Position, Vector3 Normal, Vector2 Uv), uint> shared = [];
        for (int i = 0; i + 2 < packed.Count; i += 3)
        {
            Vector4 point = packed[i];
            if ((int)point.W != kind)
            {
                continue;
            }

            Vector4 normal = packed[i + 1];
            Vector4 paint = packed[i + 2];
            bool isSeam = paint.W > 0.5f;
            if (isSeam != (part == Seam))
            {
                continue;
            }

            Vector3 position = new(point.X, point.Y, point.Z);
            Vector3 direction = new(normal.X, normal.Y, normal.Z);
            Vector2 uv = isSeam ? seamUvs[i / 9] : new Vector2(paint.X, paint.Y);
            var key = (position, direction, uv);
            if (!shared.TryGetValue(key, out uint index))
            {
                index = (uint)vertices.Count;
                shared.Add(key, index);
                vertices.Add(new AibouVertex
                {
                    Position = position,
                    Normal = direction,
                    TexCoord = uv,
                    Tangent = new Vector4(Vector3.UnitX, 1f),
                    Color = Vector4.One
                });
            }
            indices.Add(index);
        }

        if (indices.Count == 0)
        {
            return;
        }

        Vector3 min = vertices[0].Position;
        Vector3 max = min;
        foreach (AibouVertex vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }

        var mesh = new AibouMesh
        {
            Name = $"HeadLab rebuilt kind {kind} {(part == Seam ? "seams" : "atlas")}",
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Bounds = new BoundingBox(min, max),
            Lods = [new MeshLod { IndexCount = (uint)indices.Count }]
        };
        AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
        instances[kind, part] = scene.AddInstance(meshHandle, materials[kind, part], Identity);
        hasInstance[kind, part] = true;
    }

    readonly record struct SeamTexture(AibouTexture Texture, Vector2[] Uvs);
}
