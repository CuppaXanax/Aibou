using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering.Passes;

namespace Aibou.Samples.GameApplication;

public sealed class Game
{
    public const string Title = "Cornflower Hop";
    public static readonly Color4 CornflowerBlue = new(100f / 255, 149f / 255, 237f / 255);

    public Vector2 Position => _position;
    public float StarPosition => _star;
    public int Score => _score;

    private AssetHandle<AibouMaterial> _paint;
    private Vector2 _position;
    private float _velocity;
    private float _star = 72;
    private int _score;

    public async Task LoadContentAsync(IContentManager content, string root)
    {
        _paint = await content.LoadMaterialAsync(root + "Player.aiboumat");
    }

    public void Update(float dt, float move, bool jump)
    {
        // Gameplay uses a 320 x 180 stage, with positive Y pointing up from the floor.
        _position.X = Math.Clamp(_position.X + move * 112 * dt, -124, 124);
        if (jump && _position.Y == 0)
        {
            _velocity = 240;
        }

        _velocity -= 520 * dt;
        _position.Y = MathF.Max(0, _position.Y + _velocity * dt);
        if (_position.Y == 0)
        {
            _velocity = 0;
        }

        if (Vector2.DistanceSquared(_position, new Vector2(_star, 46)) < 14 * 14)
        {
            _score++;
            _star = -_star;
        }
    }

    public void Draw(UiOverlayPass ui, IContentManager content, int width, int height)
    {
        float scale = MathF.Min(width / 320f, height / 180f);
        Vector2 floor = new(width / 2f, height / 2f + 40 * scale);
        Color4 ink = new(.08f, .12f, .28f);
        ui.DrawRect(floor + new Vector2(-132, 0) * scale, new Vector2(264, 8) * scale, Color4.White);
        ui.DrawRect(floor + new Vector2(-132, 8) * scale, new Vector2(264, 3) * scale, ink);

        Vector2 star = floor + new Vector2(_star, -54) * scale;
        ui.DrawRect(star - new Vector2(2, 7) * scale, new Vector2(4, 14) * scale, Color4.White);
        ui.DrawRect(star - new Vector2(7, 2) * scale, new Vector2(14, 4) * scale, Color4.White);

        Vector4 tint = content.TryGetMaterial(_paint, out var material) && material is not null
            ? material.GetVector(MaterialParameterNames.BaseColor, Vector4.One)
            : Vector4.One;
        Vector2 player = floor + new Vector2(_position.X - 8, -_position.Y - 16) * scale;
        ui.DrawRect(player, new Vector2(16) * scale, new Color4(tint.X, tint.Y, tint.Z, tint.W));
        ui.DrawRect(player + new Vector2(3, 4) * scale, new Vector2(3, 4) * scale, ink);
        ui.DrawRect(player + new Vector2(10, 4) * scale, new Vector2(3, 4) * scale, ink);

        ui.DrawText(floor + new Vector2(-132, -116) * scale, $"STARS {_score}", ink, scale);
        ui.DrawText(floor + new Vector2(-132, 22) * scale, "A/D MOVE   SPACE JUMP   OR TAP", ink, scale);
    }
}
