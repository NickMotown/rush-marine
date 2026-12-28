namespace Game;

/// <summary>
/// Buffers of one tick's sound, kept and handed out again by their length: a tick's sample count leans by
/// ±0.5 % around 1/60 s (<see cref="SoundStream"/>), so a handful of lengths recur and each tick used to allocate its
/// arrays anew, about 600 KB a second. A buffer is the caller's until it asks this holder for one of the same length
/// again: use it within the tick. Godot's <c>PushBuffer</c> copies what it is given, so a pushed buffer can be reused.
/// </summary>
public sealed class TickBuffers<T> where T : struct
{
    // far more lengths than a stream's lean makes: a rate change, never a steady state; start over then
    const int MaxLengths = 64;

    readonly Dictionary<int, T[]> _byLength = [];

    /// <summary>A buffer of <paramref name="length"/> elements, cleared.</summary>
    public T[] Cleared(int length)
    {
        var buffer = Of(length);
        Array.Clear(buffer);
        return buffer;
    }

    /// <summary>A buffer of <paramref name="length"/> elements, holding what its last user left in it.</summary>
    public T[] Of(int length)
    {
        if (_byLength.TryGetValue(length, out var kept)) return kept;
        if (_byLength.Count >= MaxLengths) _byLength.Clear();
        var made = new T[length];
        _byLength[length] = made;
        return made;
    }
}
