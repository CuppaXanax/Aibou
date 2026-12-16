using System.Diagnostics;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Per-frame middleware that drains all registered <see cref="IChangeSource"/> instances at frame start,
/// dispatches asset reloads to <see cref="IContentManager"/>, commits ready reloads, and notifies registered
/// <see cref="IChangeSink"/> listeners with zero steady-state allocations when idle.
/// </summary>
public sealed class ReloadPumpMiddleware : IFrameMiddleware
{
    private readonly IChangeSource[] _sources;
    private readonly IChangeSink[] _sinks;
    private readonly IContentManager? _contentManager;
    private readonly Action<Exception>? _onError;
    private readonly Action<AssetChange> _onSourceChange;
    private readonly Action<AssetChange>? _onCommittedChange;

    /// <summary>
    /// Initializes a new instance of <see cref="ReloadPumpMiddleware"/>.
    /// </summary>
    /// <param name="sources">The registered change sources to drain each frame.</param>
    /// <param name="contentManager">Optional content manager to reload modified assets.</param>
    /// <param name="sinks">Optional change sinks notified of committed reloads and code updates.</param>
    /// <param name="onError">Optional callback invoked when an asynchronous asset reload fails.</param>
    public ReloadPumpMiddleware(
        IReadOnlyList<IChangeSource> sources,
        IContentManager? contentManager = null,
        IReadOnlyList<IChangeSink>? sinks = null,
        Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(sources);

        _sources = new IChangeSource[sources.Count];
        for (int i = 0; i < sources.Count; i++)
        {
            _sources[i] = sources[i];
        }

        if (sinks is not null && sinks.Count > 0)
        {
            _sinks = new IChangeSink[sinks.Count];
            for (int i = 0; i < sinks.Count; i++)
            {
                _sinks[i] = sinks[i];
            }

            _onCommittedChange = NotifySinks;
        }
        else
        {
            _sinks = [];
            _onCommittedChange = null;
        }

        _contentManager = contentManager;
        _onError = onError;
        _onSourceChange = HandleSourceChange;
    }

    /// <inheritdoc />
    public void Invoke([Aibou.Core.Diagnostics.FrameScoped] FrameContext context, FrameDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (HotReloadFeature.IsSupported)
        {
            for (int i = 0; i < _sources.Length; i++)
            {
                _sources[i].DrainChanges(_onSourceChange);
            }

            if (_contentManager is not null)
            {
                _ = _contentManager.CommitReloads(_onCommittedChange);
            }
        }

        next(context);
    }

    private void HandleSourceChange(AssetChange change)
    {
        using DevelopmentDiagnostics.ChangeScope diagnostics = DevelopmentDiagnostics.BeginChange(change.Kind);
        if (change.Kind == AssetKind.Code)
        {
            NotifySinks(change);
            return;
        }

        bool dispatchedToContentManager = false;
        if (_contentManager is not null && !string.IsNullOrWhiteSpace(change.Uri))
        {
#pragma warning disable AIBOU014 // The content manager owns the reload; this observer reports faults without blocking the commit pump.
            _ = ObserveReloadAsync(change.Payload.HasValue
                ? _contentManager.ReloadFromBytesAsync(change.Uri, change.Payload.Value)
                : _contentManager.ReloadAsync(change.Uri), change.Kind);
#pragma warning restore AIBOU014
            dispatchedToContentManager = true;
        }

        if (!dispatchedToContentManager ||
            change.Kind is not (AssetKind.Texture or AssetKind.Material or AssetKind.Model or AssetKind.Mesh))
        {
            NotifySinks(change);
        }
    }

    private void NotifySinks(AssetChange change)
    {
        for (int i = 0; i < _sinks.Length; i++)
        {
            _sinks[i].OnAssetChanged(in change);
        }
    }

    private async Task ObserveReloadAsync(Task<bool> reloadTask, AssetKind kind)
    {
        using Activity? activity = DevelopmentDiagnostics.StartReload(kind);
        try
        {
            _ = await reloadTask.ConfigureAwait(false);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Reload was canceled.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            DevelopmentDiagnostics.RecordError(kind, ex, activity);
            _onError?.Invoke(ex);
        }
    }
}
