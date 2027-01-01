namespace Aibou.GameApplication;

internal sealed record SessionRequest
{
    public const int CurrentProtocol = 1;

    public int Protocol { get; init; }
    public string? Command { get; init; }
    public int? Frames { get; init; }
    public bool UntilChoice { get; init; }
    public string[]? Hold { get; init; }
    public float[]? Pointer { get; init; }
    public int? Number { get; init; }
    public string? Id { get; init; }
    public bool Components { get; init; }
    public string? Entity { get; init; }
    public string? Path { get; init; }
}
