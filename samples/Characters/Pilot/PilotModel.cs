using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Modeling.Anime;
using Aibou.Rendering.Anime;

namespace Pilot;

/// <summary>Deterministic character construction; no content registry or graphics device required.</summary>
public static class PilotModel
{
    /// <summary>Build complete runtime assets without a disk cache.</summary>
    public static AnimeCharacter Build() => Build((name, make, _) =>
    {
        var mesh = make(new PartCache(""));
        return GeometryPreprocessor.BuildLodsAndMeshlets(name, mesh.Vertices, mesh.Indices);
    }, preview: false, parade: false, levels: true);

    internal static AnimeCharacter Build(Func<string, Func<PartCache, AibouMesh>, string[], AibouMesh> part,
        bool preview, bool parade, bool levels)
    {
        HeadShape shape = Skull.Shape;
        HairStyle style = Locks.Style;
        Rig rig = Body.Form.Skeleton(shape.Pivot);
        AibouMesh Wear(string name, Action<Wardrobe> fit, string inputs) => part(name, quality =>
        {
            Wardrobe wardrobe = new(Body.Form, rig, quality);
            fit(wardrobe);
            return wardrobe.Finish(name);
        }, ["Body", "Torso", "Skull", inputs]);

        List<AibouMesh> garments =
        [
            Wear("body", Body.Base, "Body"), Wear("coat", Uniform.Jacket, "Uniform"),
            Wear("boots", Uniform.Boots, "Uniform"), Wear("gear", Uniform.Equipment, "Uniform")
        ];
        if (parade)
        {
            garments.Add(Wear("parade", Uniform.DressUniform, "Uniform"));
        }
        var head = part("head", quality => shape.Build(quality, Features.Drawing), ["Skull", "Features"]);
        var hair = part("hair", style.Build, ["Locks", "Torso"]);
        return CharacterBuilder.Build("Pilot", Forms.Join("Uniform", [.. garments]), head, hair, shape, style, Features.Drawing,
            Body.Form, new(.89f, .69f, .65f), new(.64f, .62f, .78f), preview ? 640 : 1280, levels);
    }
}
