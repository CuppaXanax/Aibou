using Aibou.Modeling.Studio;
using Aibou.Modeling.Anime;
using Aibou.Rendering.Anime;
using Aibou.RHI.D3D12;
using Pilot;

PortraitStudio studio = new("pilot", new(1.554f, .32f), new(1.472f, .60f), new(1.517f, .40f),
    new(.867785f, 1.762f), new(.000801, 580, 1.442, 1.537f,
        [(0, 286, 0, 550), (30, 1720, 1460, 2000), (90, 755, 550, 1000), (180, 1240, 1000, 1460)]));
studio.Run(args, (parts, preview) =>
{
    HeadShape shape = Skull.Shape;
    HairStyle style = Locks.Style;
    var body = parts.Build("body", Body.Build, "Body", "Torso");
    var head = parts.Build("head", cache => shape.Build(cache, Features.Drawing), "Skull", "Features");
    var hair = parts.Build("hair", style.Build, "Locks", "Torso");
    return CharacterBuilder.Build("Pilot", body, head, hair, shape, style, Features.Drawing,
        new(0, 1.22f, .01f), new(0, 1.374f, -.024f), new(.89f, .69f, .65f), new(.64f, .62f, .78f),
        preview ? 640 : 1280);
}, (builder, size) =>
{
    if (!OperatingSystem.IsWindowsVersionAtLeast(10))
    {
        throw new PlatformNotSupportedException("--gpu needs Windows 10 and D3D12.");
    }
    builder.UseD3D12RHI(options =>
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            options.InitialWidth = options.InitialHeight = size;
        }
    });
});
