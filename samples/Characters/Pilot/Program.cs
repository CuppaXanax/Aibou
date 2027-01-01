using Aibou.Modeling.Studio;
using Aibou.RHI.D3D12;
using Pilot;

PortraitStudio studio = new("pilot", new(1.554f, .32f), new(1.472f, .60f), new(1.517f, .40f),
    new(.85f, 1.79f), new(.000801, 580, 1.442, 1.537f,
        [(0, 286, 0, 550), (30, 1720, 1460, 2000), (90, 755, 550, 1000), (180, 1240, 1000, 1460)]))
{
    Details = [new("hands", -68, .84f, .223f, -.067f), new("gear", 50, .822f, .455f, .065f),
        new("boots", 32, .206f, .45f), new("chest", 24, 1.222f, .605f)]
};
studio.Run(args, (parts, preview) =>
{
    return PilotModel.Build(parts.Build, preview, args.Contains("--parade"), parts.Levels);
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
