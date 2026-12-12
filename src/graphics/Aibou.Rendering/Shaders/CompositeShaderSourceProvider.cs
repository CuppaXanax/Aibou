namespace Aibou.Rendering.Shaders;

/// <summary>
/// Resolves shader sources by querying an ordered chain of <see cref="IShaderSourceProvider"/> instances.
/// </summary>
public sealed class CompositeShaderSourceProvider : IShaderSourceProvider
{
    private readonly List<IShaderSourceProvider> _providers;

    /// <summary>
    /// Initializes a new <see cref="CompositeShaderSourceProvider"/> with the specified ordered providers.
    /// </summary>
    public CompositeShaderSourceProvider(params IShaderSourceProvider[] providers)
    {
        _providers = new List<IShaderSourceProvider>(providers ?? throw new ArgumentNullException(nameof(providers)));
    }

    /// <summary>
    /// Inserts a provider at the front of the lookup chain so it overrides existing providers.
    /// </summary>
    public void Prepend(IShaderSourceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _providers.Insert(0, provider);
    }

    /// <summary>
    /// Gets the ordered providers currently active in the lookup chain.
    /// </summary>
    public IReadOnlyList<IShaderSourceProvider> Providers => _providers;

    /// <summary>
    /// Appends a fallback provider to the end of the lookup chain.
    /// </summary>
    public void Append(IShaderSourceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _providers.Add(provider);
    }

    /// <summary>
    /// Removes the specified provider from the lookup chain.
    /// </summary>
    public bool Remove(IShaderSourceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return _providers.Remove(provider);
    }

    /// <summary>
    /// Removes all providers from the lookup chain.
    /// </summary>
    public void Clear() => _providers.Clear();

    /// <inheritdoc />
    public bool TryReadSource(string logicalPath, out string source)
    {
        for (int i = 0; i < _providers.Count; i++)
        {
            if (_providers[i].TryReadSource(logicalPath, out source))
            {
                return true;
            }
        }

        source = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public async ValueTask<string?> ReadSourceAsync(string logicalPath, CancellationToken cancellationToken = default)
    {
        for (int i = 0; i < _providers.Count; i++)
        {
            string? src = await _providers[i].ReadSourceAsync(logicalPath, cancellationToken).ConfigureAwait(false);
            if (src is not null)
            {
                return src;
            }
        }

        return null;
    }
}
