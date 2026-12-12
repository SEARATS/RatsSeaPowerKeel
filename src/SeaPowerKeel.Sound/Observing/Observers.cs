using System;
using System.Collections.Generic;
using System.Linq;

namespace SeaPowerKeel.Sound.Observing;

/// <summary>
/// The handlers mods registered for one kind of news (sound events, game events, state changes), each under a name pattern
/// (<see cref="PointNames"/>). A handler that throws is counted and logged once; the others and the game go on.
/// </summary>
internal sealed class Observers<T>
{
    private readonly List<Subscription> all = new();
    private readonly Dictionary<string, Subscription[]> byName = new(StringComparer.Ordinal);   // the hot path: one lookup per event
    private readonly Action<string> warn;

    /// <summary>Called with each new pattern, so the game parts it needs are hooked only now (costs only what is used).</summary>
    public Action<string> Wanted;

    public Observers(Action<string> warn) => this.warn = warn;

    public int Count => all.Count;

    /// <summary>Every pattern handlers wait for (at start, so hooks for handlers added before are placed too).</summary>
    public IEnumerable<string> Patterns => all.Select(s => s.Pattern).ToArray();

    public IDisposable Add(string pattern, Action<T> handler, string owner)
    {
        if (handler == null)
            throw new ArgumentNullException(nameof(handler));
        var s = new Subscription(this, pattern, handler, owner);
        all.Add(s);
        byName.Clear();
        Wanted?.Invoke(pattern);
        return s;
    }

    /// <summary>True when any handler waits for news of this name: hooks ask first and skip their work when nobody does.</summary>
    public bool Wants(string name) => Matching(name).Length > 0;

    /// <summary>True when any handler's pattern shares a branch with this name (a hook group serving it is needed).</summary>
    public bool WantsBranch(string name) => all.Any(s => PointNames.Related(s.Pattern, name));

    public void Raise(string name, T news)
    {
        foreach (Subscription s in Matching(name))
        {
            if (s.Closed)
                continue;
            try
            {
                s.Handler(news);
            }
            catch (Exception ex)
            {
                if (s.Errors++ == 0)
                    warn?.Invoke($"{s.Owner}: its handler for {s.Pattern} threw on {name} ({ex.GetType().Name}: {ex.Message}); further errors are only counted.");
            }
        }
    }

    /// <summary>One line per handler for the report: who, what, how many errors.</summary>
    public IEnumerable<string> Describe() =>
        all.Select(s => s.Errors == 0 ? $"{s.Owner}: {s.Pattern}" : $"{s.Owner}: {s.Pattern} ({s.Errors} errors)");

    private Subscription[] Matching(string name)
    {
        if (!byName.TryGetValue(name, out Subscription[] hit))
        {
            hit = all.Where(s => PointNames.Matches(s.Pattern, name)).ToArray();
            byName[name] = hit;
        }
        return hit;
    }

    private void Remove(Subscription s)
    {
        all.Remove(s);
        byName.Clear();
    }

    private sealed class Subscription(Observers<T> list, string pattern, Action<T> handler, string owner) : IDisposable
    {
        public readonly string Pattern = pattern;
        public readonly Action<T> Handler = handler;
        public readonly string Owner = owner;
        public int Errors;
        public bool Closed;

        public void Dispose()
        {
            if (Closed)
                return;
            Closed = true;
            list.Remove(this);
        }
    }
}
