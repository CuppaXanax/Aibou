using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Lamplighters.Game;
using Lamplighters.Players;
using static System.Numerics.Matrix4x4;

namespace Lamplighters.Presentation;

sealed class WorldPresentation
{
    private readonly RenderScene _scene;
    private readonly AssetHandle<AibouMesh> _cube;
    private readonly Dictionary<PlayerColor, AssetHandle<AibouMaterial>> _playerMaterials = [];
    private readonly AssetHandle<AibouMaterial> _stone;
    private readonly AssetHandle<AibouMaterial> _lantern;
    private readonly AssetHandle<AibouMaterial> _litLantern;
    private readonly AssetHandle<AibouMaterial> _plate;
    private readonly uint[] _characterInstances = new uint[4];
    private readonly uint[] _lanternInstances = new uint[12];
    private readonly uint[] _litLanternInstances = new uint[12];
    private readonly uint _gate;

    public WorldPresentation(RendererSubsystem renderer, ContentManager content, Courtyard game)
    {
        _scene = renderer.Scene;
        _cube = content.RegisterMesh(CreateCube());
        _stone = RegisterMaterial(content, "Courtyard stone", new Vector4(.07f, .105f, .13f, 1f));
        _lantern = RegisterMaterial(content, "Lantern brass", new Vector4(.42f, .2f, .08f, 1f), new Vector3(.16f, .045f, .008f));
        _litLantern = RegisterMaterial(content, "Lit lantern", new Vector4(1f, .78f, .3f, 1f), new Vector3(1f, .52f, .12f));
        _plate = RegisterMaterial(content, "Pressure plate", new Vector4(.12f, .8f, .72f, 1f), new Vector3(.02f, .3f, .27f));
        AssetHandle<AibouMaterial> pitMaterial = RegisterMaterial(content, "Courtyard pit", new Vector4(.008f, .012f, .022f, 1f));
        _playerMaterials[PlayerColor.Amber] = RegisterMaterial(content, "Player amber", new Vector4(1f, .48f, .06f, 1f), new Vector3(.42f, .12f, .01f));
        _playerMaterials[PlayerColor.Teal] = RegisterMaterial(content, "Player teal", new Vector4(.04f, .8f, .72f, 1f), new Vector3(.01f, .27f, .24f));
        _playerMaterials[PlayerColor.Magenta] = RegisterMaterial(content, "Player magenta", new Vector4(.92f, .12f, .72f, 1f), new Vector3(.32f, .02f, .21f));
        _playerMaterials[PlayerColor.Lime] = RegisterMaterial(content, "Player lime", new Vector4(.57f, .9f, .12f, 1f), new Vector3(.18f, .31f, .01f));

        Add(_stone, CreateScale(19f, .3f, 14f) * CreateTranslation(0f, -.3f, 0f));
        Add(_stone, CreateScale(19f, 2f, .35f) * CreateTranslation(0f, 1f, 7f));
        Add(_stone, CreateScale(19f, 2f, .35f) * CreateTranslation(0f, 1f, -7f));
        Add(_stone, CreateScale(.35f, 2f, 14f) * CreateTranslation(9.5f, 1f, 0f));
        Add(_stone, CreateScale(.35f, 2f, 14f) * CreateTranslation(-9.5f, 1f, 0f));
        for (int i = 0; i < _lanternInstances.Length; i++)
        {
            Vector2 position = game.Lanterns[i];
            _lanternInstances[i] = Add(_lantern,
                CreateScale(.28f, .55f, .28f) * CreateTranslation(position.X, .55f, position.Y));
            _litLanternInstances[i] = Add(_litLantern,
                CreateScale(.01f) * CreateTranslation(0f, -100f, 0f));
        }

        for (int i = 0; i < game.Plates.Length; i++)
        {
            Vector2 position = game.Plates[i];
            Add(_plate,
                CreateScale(1.3f, .08f, 1.3f) * CreateTranslation(position.X, .05f, position.Y));
        }

        for (int i = 0; i < game.PitPositions.Length; i++)
        {
            Vector2 position = game.PitPositions[i];
            Add(pitMaterial,
                CreateScale(1.3f, .08f, 1.3f) * CreateTranslation(position.X, .025f, position.Y));
        }

        _gate = Add(_lantern, CreateScale(2.2f, 2.4f, .35f) * CreateTranslation(0f, 1.2f, 4f));
        for (int i = 0; i < _characterInstances.Length; i++)
        {
            _characterInstances[i] = Add(_playerMaterials[(PlayerColor)i], CreateScale(.65f, 1.2f, .65f));
        }

        _scene.SunLight.Direction = Vector3.Normalize(new Vector3(-.4f, -1f, -.35f));
        _scene.SunLight.Intensity = 1.3f;
        _scene.SunLight.CastsShadows = true;
        _scene.Sky.IblIntensity = .22f;
        _scene.PointLightCount = 0;
    }

    public void Draw(Courtyard game, float time)
    {
        for (int i = 0; i < _characterInstances.Length; i++)
        {
            PlayerCharacter? character = game.GetCharacter(i + 1);
            if (character is null || character.IsFalling)
            {
                _scene.UpdateTransform(_characterInstances[i],
                    CreateScale(.01f) * CreateTranslation(0f, -100f, 0f));
                continue;
            }

            if (_scene.UpdateTransform(_characterInstances[i],
                CreateScale(.65f, 1.2f, .65f) * CreateTranslation(character.Position.X, .68f, character.Position.Y)))
            {
                continue;
            }

            _characterInstances[i] = Add(_playerMaterials[(PlayerColor)i],
                CreateScale(.65f, 1.2f, .65f) * CreateTranslation(character.Position.X, .68f, character.Position.Y));
        }

        for (int i = 0; i < _lanternInstances.Length; i++)
        {
            float pulse = 1f + .07f * MathF.Sin(time * 3f + i);
            Vector2 position = game.Lanterns[i];
            bool lit = game.IsLanternLit(i);
            Matrix4x4 visible = CreateScale(.28f * pulse, .55f, .28f * pulse) * CreateTranslation(position.X, .55f, position.Y);
            Matrix4x4 hidden = CreateScale(.01f) * CreateTranslation(0f, -100f, 0f);
            _scene.UpdateTransform(_lanternInstances[i], lit ? hidden : visible);
            _scene.UpdateTransform(_litLanternInstances[i], lit ? visible : hidden);
        }

        Matrix4x4 gateTransform = game.GateOpen
            ? CreateScale(2.2f, 2.4f, .35f) * CreateTranslation(0f, 3.8f, 4f)
            : CreateScale(2.2f, 2.4f, .35f) * CreateTranslation(0f, 1.2f, 4f);
        _scene.UpdateTransform(_gate, gateTransform);
        _scene.PointLightCount = 0;
        for (int i = 0; i < game.Lanterns.Length; i++)
        {
            if (!game.IsLanternLit(i) && _scene.PointLightCount < 30)
            {
                Vector2 position = game.Lanterns[i];
                _scene.PointLights[_scene.PointLightCount++] = new PointLight
                {
                    Position = new Vector3(position.X, 1.15f, position.Y),
                    Color = new Vector3(1f, .37f, .08f),
                    Intensity = 2.2f,
                    Range = 3.5f
                };
            }
        }

    }

    private uint Add(AssetHandle<AibouMaterial> material, Matrix4x4 transform) =>
        _scene.AddInstance(_cube, material, transform);

    private static AssetHandle<AibouMaterial> RegisterMaterial(
        ContentManager content,
        string name,
        Vector4 color,
        Vector3? emissive = null) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = name,
            ShadingModel = MaterialShadingModel.Unlit,
            CullMode = MaterialCullMode.Back,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = color,
                [MaterialParameterNames.Emissive] = new Vector4(emissive ?? Vector3.Zero, 1f)
            }
        });

    private static AibouMesh CreateCube()
    {
        List<AibouVertex> vertices = new(24);
        List<uint> indices = new(36);
        AddFace(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        AddFace(-Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ);
        AddFace(Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX);
        AddFace(-Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX);
        AddFace(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
        AddFace(-Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY);
        return new AibouMesh
        {
            Name = "Lamplighters cube",
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Bounds = new BoundingBox(-Vector3.One, Vector3.One),
            Lods = [new() { IndexCount = (uint)indices.Count }]
        };

        void AddFace(Vector3 normal, Vector3 u, Vector3 v)
        {
            uint first = (uint)vertices.Count;
            Vector3 center = normal;
            vertices.Add(Vertex(center - u - v, normal));
            vertices.Add(Vertex(center + u - v, normal));
            vertices.Add(Vertex(center + u + v, normal));
            vertices.Add(Vertex(center - u + v, normal));
            indices.Add(first);
            indices.Add(first + 1);
            indices.Add(first + 2);
            indices.Add(first);
            indices.Add(first + 2);
            indices.Add(first + 3);
        }

        static AibouVertex Vertex(Vector3 position, Vector3 normal) => new()
        {
            Position = position,
            Normal = normal,
            Tangent = new(Vector3.UnitX, 1f),
            Color = Vector4.One
        };
    }
}
