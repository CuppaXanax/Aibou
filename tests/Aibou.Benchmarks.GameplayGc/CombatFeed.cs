using System.Globalization;
using System.Runtime.CompilerServices;

namespace Aibou.Benchmarks.GameplayGc;

// The same optional managed script runs in every mode. Batch combat notices for
// one simulation tick instead of using wall-clock timers or thread-pool delays.
internal sealed class CombatFeed
{
    private const int HistoryCapacity = 512;
    private readonly Queue<string> _history = new(HistoryCapacity);
    private readonly NextTick _nextTick = new();
    private Task<List<string>>? _pending;

    // Resume inline so formatting allocations always belong to the measured tick thread.
    private sealed class NextTick : INotifyCompletion
    {
        private Action? _continuation;
        public NextTick GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult() { }
        public void OnCompleted(Action continuation) => _continuation = continuation;
        internal void Resume()
        {
            var resume = _continuation ?? throw new InvalidOperationException("Missing combat feed continuation.");
            _continuation = null;
            resume();
        }
    }

    internal ulong Advance(ReadOnlySpan<RaidCombatEvent> events, ulong digest)
    {
        if (_pending is not null)
        {
            _nextTick.Resume();
            var lines = _pending.GetAwaiter().GetResult();
            foreach (string line in lines)
            {
                if (_history.Count == HistoryCapacity)
                {
                    _history.Dequeue();
                }

                _history.Enqueue(line);
                foreach (char c in line)
                {
                    digest = RaidRng.Fold(digest, (int)c);
                }
            }
        }

        _pending = null;
        if (!events.IsEmpty)
        {
            var totals = new Dictionary<(int Target, RaidEventKind Kind), int>();
            foreach (ref readonly var item in events)
            {
                var key = (item.TargetId, item.Kind);
                totals[key] = totals.GetValueOrDefault(key) + item.Amount;
            }

            _pending = FormatAsync(totals, _nextTick);
        }

        return digest;
    }

    private static async Task<List<string>> FormatAsync(
        Dictionary<(int Target, RaidEventKind Kind), int> totals, NextTick nextTick)
    {
        await nextTick;
        var lines = new List<string>(totals.Count);
        foreach (var (key, amount) in totals)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{key.Kind}: actor {key.Target} ({amount})"));
        }

        return lines;
    }
}
