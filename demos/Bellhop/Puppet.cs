using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.Exporters;
using Aibou.Core.Math;
using static Bellhop.Dye;
using static Bellhop.Form;

namespace Bellhop;

sealed class Puppet(Action<string, Form, Dye, Transform> emit)
{
    public void Pip(float time, Dye skin, bool smile)
    {
        Part("Shell", Bell, skin, default, new(.385f, .366f, .385f));
        Part("Brass rim", Tin, Gold, new(0, -.335f, 0), new(.39f, .037f, .39f));
        Part("Clapper", Puff, Lamp, new(0, -.41f, 0), new(.11f));
        Part("Handle", Halo, Gold, new(0, .4f, 0), new(.15f, .51f, .15f), MathF.PI / 2);
        Face(time, .345f, -.035f, .275f, smile);
    }

    public void Face(float time, float r, float y, float z, bool smile)
    {
        bool blink = MathF.Sin(time * 2.35f + r) > .985f;
        for (int s = -1; s <= 1; s += 2)
        {
            Part(s < 0 ? "Eye.L" : "Eye.R", Puff, Ink, new(s * r * .39f, y, z),
                new(.105f * r, (blink ? .04f : .21f) * r, .095f * r));
            if (!blink)
            {
                Part(s < 0 ? "Glint.L" : "Glint.R", Puff, Snow,
                new(s * r * .39f + .028f * r, y + .079f * r, z + .09f * r), new(.038f * r));
            }

            Part(s < 0 ? "Blush.L" : "Blush.R", Puff, Blush, new(s * r * .62f, y - .195f * r, z - .128f * r),
                new(.13f * r, .07f * r, .056f * r));
        }
        Part("Mouth", Puff, Wine, new(0, y - .22f * r, z + .058f * r),
            new(.087f * r, (smile ? .135f : .046f) * r, .044f * r));
    }

    void Part(string name, Form shape, Dye dye, Vector3 position, Vector3 scale, float pitch = 0) =>
        emit(name, shape, dye, new(position, Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch), scale));

    public static void Bake(string path)
    {
        var scene = new GltfSceneBuilder();
        int pivot = scene.AddNode("Pip");
        var palette = Workshop.Palette(portable: true);
        Dictionary<Form, AibouMesh> meshes = [];
        var puppet = new Puppet((name, shape, dye, local) =>
        {
            if (!meshes.TryGetValue(shape, out var mesh))
            {
                meshes[shape] = mesh = Workshop.Carve(shape);
            }

            scene.AddNode(name, mesh, palette[dye], local, pivot);
        });
        puppet.Pip(0, Spirit, true);
        using var output = new MemoryStream();
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".glb":
                scene.WriteGlb(output);
                break;
            case ".gltf":
                scene.WriteGltf(output);
                break;
            default:
                throw new ArgumentException("Choose a .glb or .gltf destination.", nameof(path));
        }
        File.WriteAllBytes(path, output.GetBuffer().AsSpan(0, (int)output.Length));
        Console.WriteLine($"Baked Pip: {meshes.Count} shared shapes, {output.Length:N0} bytes -> {path}");
    }
}
