using System.Diagnostics;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The calls the applet makes into the phone, counted and timed by table and slot (what a game
/// update costs outside the ARM instructions). A measurement gives one to <see cref="BrewModule.Meter"/>; a run has none.
/// It reads the wall clock and gives nothing back to the run.
/// </summary>
public sealed class BrewCallMeter
{
    /// <summary>One table's slot: how many calls it took, and their time together in <see cref="Stopwatch"/> ticks.</summary>
    public sealed class Slot
    {
        public long Calls { get; internal set; }
        public long Elapsed { get; internal set; }
    }

    readonly Dictionary<(string Table, int Slot), Slot> _slots = new();

    public IReadOnlyDictionary<(string Table, int Slot), Slot> Slots => _slots;

    internal void Add(string table, int slot, long elapsed)
    {
        if (!_slots.TryGetValue((table, slot), out var counted)) _slots[(table, slot)] = counted = new Slot();
        counted.Calls++;
        counted.Elapsed += elapsed;
    }
}
