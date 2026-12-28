namespace Core.Games.ClassicBrew;

/// <summary>
/// The shell's timers, as the SDK's <c>AEEShell.h</c> states them: a timer expires at the
/// current time plus its milliseconds, a negative time counting as 0; setting one with the callback and user data of a
/// pending one replaces it; they do not repeat; CancelTimer drops the callback's timer for the user data, or every
/// timer of the user data when the callback is NULL. Timers expiring together fire in the order they were set.
/// </summary>
public sealed class BrewTimers
{
    /// <summary>A pending timer: when it expires on the runtime's clock, the order it was set in, its callback and the
    /// user data the callback is handed.</summary>
    public sealed record Timer(long Due, long Order, uint Callback, uint User);

    readonly List<Timer> _pending = [];
    long _order;

    /// <summary>The pending timers, in the order they were set.</summary>
    public IReadOnlyList<Timer> Pending => _pending;

    public void Set(long now, int milliseconds, uint callback, uint user)
    {
        _pending.RemoveAll(t => t.Callback == callback && t.User == user);
        _pending.Add(new Timer(now + Math.Max(milliseconds, 0), _order++, callback, user));
    }

    public void Cancel(uint callback, uint user) => _pending.RemoveAll(t => (callback == 0 || t.Callback == callback) && t.User == user);

    /// <summary>The pending timers and the next order a timer takes, into a run's state hash.</summary>
    public void Hash(ref Core.Sim.StateHasher h)
    {
        h = h.Add(_order).Add(_pending.Count);
        foreach (var t in _pending) h = h.Add(t.Due).Add(t.Order).Add(t.Callback).Add(t.User);
    }

    /// <summary>The first timer expiring at or before <paramref name="until"/>, left pending; null when none.</summary>
    public Timer? Peek(long until)
    {
        Timer? first = null;
        foreach (var t in _pending)
            if (t.Due <= until && (first is null || t.Due < first.Due || (t.Due == first.Due && t.Order < first.Order))) first = t;
        return first;
    }

    /// <summary>The first timer expiring at or before <paramref name="until"/>, taken off the list; null when none.</summary>
    public Timer? TakeDue(long until)
    {
        var first = Peek(until);
        if (first is not null) _pending.Remove(first);
        return first;
    }
}
