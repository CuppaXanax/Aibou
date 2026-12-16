namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Mutable ordered recipe for composing a renderer pass stack. Pass instances inserted into a recipe
/// are owned by the recipe until it is transferred to a graph.
/// </summary>
public sealed class RenderPassRecipe : IDisposable
{
    private readonly List<PassEntry> _passes = [];
    private readonly Dictionary<string, RenderPassPhaseOptions> _phases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);
    private bool _transferred;

    /// <summary>Gets the current pass sequence.</summary>
    public IReadOnlyList<IRenderPass> Passes => _passes.Select(static p => p.Pass).ToArray();
    /// <summary>Gets the number of passes in the recipe.</summary>
    public int Count => _passes.Count;

    /// <summary>Creates an empty recipe.</summary>
    public RenderPassRecipe() { }

    /// <summary>Creates a recipe from an existing sequence.</summary>
    public RenderPassRecipe(IEnumerable<IRenderPass> passes)
    {
        ArgumentNullException.ThrowIfNull(passes);
        foreach (IRenderPass pass in passes)
        {
            Add(pass);
        }
    }

    /// <summary>Declares a named phase and its ordering constraints.</summary>
    public RenderPassRecipe AddPhase(string name, Action<RenderPassPhaseOptions>? configure = null)
    {
        EnsureMutable();
        ValidateName(name);
        if (_phases.ContainsKey(name) || _aliases.ContainsKey(name))
        {
            throw new InvalidOperationException($"Render pass phase '{name}' is already registered.");
        }

        var options = new RenderPassPhaseOptions();
        configure?.Invoke(options);
        ValidateOptions(options);
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
        foreach (string alias in options.Aliases)
        {
            if (!aliases.Add(alias) || _phases.ContainsKey(alias) || _aliases.ContainsKey(alias))
            {
                throw new InvalidOperationException($"Render pass phase alias '{alias}' is already registered.");
            }
        }

        _phases.Add(name, options);
        foreach (string alias in options.Aliases)
        {
            _aliases.Add(alias, name);
        }

        return this;
    }

    /// <summary>Adds a phase when it has not already been declared.</summary>
    public bool TryAddPhase(string name, Action<RenderPassPhaseOptions>? configure = null)
    {
        ValidateName(name);
        if (_phases.ContainsKey(name) || _aliases.ContainsKey(name))
        {
            return false;
        }

        AddPhase(name, configure);
        return true;
    }

    /// <summary>Declares an alias for an existing phase.</summary>
    public RenderPassRecipe AddPhaseAlias(string alias, string phase)
    {
        EnsureMutable();
        ValidateName(alias);
        string target = ResolvePhase(phase);
        if (!_phases.ContainsKey(target))
        {
            throw new InvalidOperationException($"Unknown render pass phase '{phase}'.");
        }

        if (_phases.ContainsKey(alias) || _aliases.ContainsKey(alias))
        {
            throw new InvalidOperationException($"Render pass phase alias '{alias}' is already registered.");
        }

        _aliases.Add(alias, target);
        return this;
    }

    /// <summary>Adds a pass to the end of the recipe.</summary>
    public RenderPassRecipe Add(IRenderPass pass) => Add("Default", pass);

    /// <summary>Adds a pass to a named phase.</summary>
    public RenderPassRecipe Add(string phase, IRenderPass pass)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(pass);
        string resolved = ResolveOrCreatePhase(phase);
        EnsureUnique(pass);
        _passes.Add(new PassEntry(pass, resolved));
        return this;
    }

    /// <summary>Adds a pass to a named phase.</summary>
    public RenderPassRecipe Add(IRenderPass pass, string phase) => Add(phase, pass);

    /// <summary>Adds a pass when the same instance is not already present.</summary>
    public bool TryAdd(IRenderPass pass) => TryAdd("Default", pass);

    /// <summary>Adds a pass to a named phase when the same instance is not already present.</summary>
    public bool TryAdd(string phase, IRenderPass pass)
    {
        ArgumentNullException.ThrowIfNull(pass);
        if (_passes.Any(p => ReferenceEquals(p.Pass, pass)))
        {
            return false;
        }

        Add(phase, pass);
        return true;
    }

    /// <summary>Adds a pass to a named phase when the same instance is not already present.</summary>
    public bool TryAdd(IRenderPass pass, string phase) => TryAdd(phase, pass);

    /// <summary>Inserts a pass before the first pass with <paramref name="name"/>.</summary>
    public bool InsertBefore(string name, IRenderPass pass) => Insert(name, pass, before: true);
    /// <summary>Inserts a pass after the first pass with <paramref name="name"/>.</summary>
    public bool InsertAfter(string name, IRenderPass pass) => Insert(name, pass, before: false);

    /// <summary>Replaces the first pass with <paramref name="name"/>.</summary>
    public bool Replace(string name, IRenderPass replacement)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(replacement);
        int index = IndexOf(name);
        if (index < 0)
        {
            return false;
        }

        EnsureUnique(replacement);
        PassEntry old = _passes[index];
        _passes[index] = new PassEntry(replacement, old.Phase);
        DisposePass(old.Pass);
        return true;
    }

    /// <summary>Replaces a pass when a pass with <paramref name="name"/> exists.</summary>
    public bool TryReplace(string name, IRenderPass replacement) => Replace(name, replacement);

    /// <summary>Removes the first pass with <paramref name="name"/>.</summary>
    public bool Remove(string name)
    {
        EnsureMutable();
        int index = IndexOf(name);
        if (index < 0)
        {
            return false;
        }

        PassEntry old = _passes[index];
        _passes.RemoveAt(index);
        DisposePass(old.Pass);
        return true;
    }

    internal void AddTo(RenderGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        EnsureMutable();
        var added = new List<IRenderPass>(_passes.Count);
        try
        {
            foreach (PassEntry entry in OrderedPasses())
            {
                graph.AddPass(entry.Pass);
                added.Add(entry.Pass);
            }
            _transferred = true;
            _passes.Clear();
        }
        catch
        {
            for (int i = added.Count - 1; i >= 0; i--)
            {
                graph.RemovePass(added[i], dispose: false);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_transferred)
        {
            return;
        }

        foreach (PassEntry entry in _passes)
        {
            DisposePass(entry.Pass);
        }

        _passes.Clear();
    }

    private IEnumerable<PassEntry> OrderedPasses()
    {
        Dictionary<string, int> ranks = ResolvePhaseOrder();
        return _passes.OrderBy(p => ranks[p.Phase]).ThenBy(p => p.Pass.Stage).ThenBy(p => p.Pass.Order);
    }

    private Dictionary<string, int> ResolvePhaseOrder()
    {
        string[] names = _phases.Keys.ToArray();
        var indegree = names.ToDictionary(x => x, _ => 0, StringComparer.OrdinalIgnoreCase);
        var edges = names.ToDictionary(x => x, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _phases)
        {
            foreach (string after in pair.Value.After)
            {
                AddEdge(ResolvePhase(after), pair.Key, edges, indegree);
            }

            foreach (string before in pair.Value.Before)
            {
                AddEdge(pair.Key, ResolvePhase(before), edges, indegree);
            }
        }
        var ranks = names.Select((name, index) => (name, index))
            .ToDictionary(x => x.name, x => x.index, StringComparer.OrdinalIgnoreCase);
        var ready = new PriorityQueue<string, int>();
        foreach (string name in names)
        {
            if (indegree[name] == 0)
            {
                ready.Enqueue(name, ranks[name]);
            }
        }

        var result = new List<string>(names.Length);
        while (ready.TryDequeue(out string? current, out _))
        {
            result.Add(current);
            foreach (string next in edges[current])
            {
                if (--indegree[next] == 0)
                {
                    ready.Enqueue(next, ranks[next]);
                }
            }
        }
        if (result.Count != names.Length)
        {
            throw new InvalidOperationException("Render pass phase ordering contains a cycle.");
        }

        return result.Select((name, index) => (name, index))
            .ToDictionary(x => x.name, x => x.index, StringComparer.OrdinalIgnoreCase);
    }

    private static void AddEdge(string from, string to, Dictionary<string, List<string>> edges, Dictionary<string, int> indegree)
    {
        if (!edges.TryGetValue(from, out List<string>? outgoing) || !indegree.TryGetValue(to, out int degree))
        {
            throw new InvalidOperationException($"Unknown render pass phase '{from}' or '{to}'.");
        }

        if (!outgoing.Contains(to, StringComparer.OrdinalIgnoreCase))
        {
            outgoing.Add(to);
            indegree[to] = degree + 1;
        }
    }

    private string ResolveOrCreatePhase(string phase)
    {
        ValidateName(phase);
        if (_aliases.TryGetValue(phase, out string? target))
        {
            return target;
        }

        if (_phases.ContainsKey(phase))
        {
            return phase;
        }

        AddPhase(phase);
        return phase;
    }

    private string ResolvePhase(string phase)
    {
        ValidateName(phase);
        return _aliases.TryGetValue(phase, out string? target) ? target : phase;
    }

    private void EnsureUnique(IRenderPass pass)
    {
        if (_passes.Any(p => ReferenceEquals(p.Pass, pass)))
        {
            throw new InvalidOperationException("A render pass instance may only be owned by one recipe.");
        }
    }

    private int IndexOf(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        for (int i = 0; i < _passes.Count; i++)
        {
            if (string.Equals(_passes[i].Pass.Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private bool Insert(string name, IRenderPass pass, bool before)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(pass);
        int index = IndexOf(name);
        if (index < 0)
        {
            return false;
        }

        EnsureUnique(pass);
        _passes.Insert(before ? index : index + 1, new PassEntry(pass, _passes[index].Phase));
        return true;
    }

    private void EnsureMutable()
    {
        if (_transferred)
        {
            throw new InvalidOperationException("A render pass recipe can only be transferred once.");
        }
    }

    private static void DisposePass(IRenderPass pass)
    {
        if (pass is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Phase name is required.", nameof(name));
        }
    }

    private static void ValidateOptions(RenderPassPhaseOptions options)
    {
        foreach (string name in options.After.Concat(options.Before).Concat(options.Aliases))
        {
            ValidateName(name);
        }
    }

    private readonly record struct PassEntry(IRenderPass Pass, string Phase);
}
