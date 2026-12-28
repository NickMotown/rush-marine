using Core.Armv7;
using Core.Sim;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The runtime's whole state for a run's replay checks: the CPU, the memory the phone handed
/// out, and every table the runtime keeps beside it. The memory is hashed by the regions in use (the module's image
/// and its slack, the stack, the phone's tables and objects, the heap and the pixels up to their next block), never
/// the 16 MB regions whole: what lies past the next block was never written.
/// </summary>
public sealed partial class BrewRuntime
{
    /// <summary>Everything the run's next step depends on, into <paramref name="h"/>.</summary>
    public void Hash(ref StateHasher h)
    {
        var cpu = Module.Cpu;
        foreach (uint r in cpu.R) h = h.Add(r);
        foreach (uint s in cpu.S) h = h.Add(s);
        h = h.Add(Flags(cpu.N, cpu.Z, cpu.C, cpu.V)).Add(Flags(cpu.FpN, cpu.FpZ, cpu.FpC, cpu.FpV)).Add(cpu.Thumb ? 1 : 0)
            .Add(cpu.ItState).Add(cpu.Instructions);
        var mem = cpu.Mem;
        HashRange(ref h, mem, BrewModule.Base - BrewModule.HelperWordSize, BrewModule.Base + (uint)Module.Length + BrewModule.Slack);
        HashRange(ref h, mem, BrewModule.StackTop - BrewModule.StackSize, BrewModule.StackTop);
        HashRange(ref h, mem, BrewModule.Shell, BrewModule.Shell + 0x2000 + 4 * BrewModule.HelperSlots);
        HashRange(ref h, mem, BrewModule.Objects, BrewModule.Objects + BrewModule.ObjectSize * BrewModule.MaxObjects);
        HashRange(ref h, mem, HeapBase, _heapNext);
        HashRange(ref h, mem, PixelsBase, _pixelsNext);
        h = h.Add(_heapNext).Add(_pixelsNext).Add(UpTimeMs).Add(Updates).Add(ShellReferences).Add((long)_random)
            .Add((long)_randomSeed).Add(Screen).Add(Destination).Add(Applet);
        h = _clip is { } clip ? h.Add(1).Add(clip.X).Add(clip.Y).Add(clip.Width).Add(clip.Height) : h.Add(0);
        h = h.Add(_blocks.Count);
        foreach (var (address, size, freed) in _blocks) h = h.Add(address).Add(size).Add(freed ? 1 : 0);
        foreach (string table in Module.ObjectTables) h = Add(h, table);
        h = h.Add(_references.Count);
        foreach (var (obj, count) in _references.OrderBy(r => r.Key)) h = h.Add(obj).Add(count);
        h = h.Add(_resourceData.Count);
        foreach (uint data in _resourceData.Order()) h = h.Add(data);
        h = h.Add(_bitmaps.Count);
        foreach (var (bitmap, (width, height)) in _bitmaps.OrderBy(b => b.Key)) h = h.Add(bitmap).Add(width).Add(height);
        h = h.Add(_images.Count);
        foreach (uint image in _images.Keys.Order()) h = h.Add(image);
        h = h.Add(_openFiles.Count);
        foreach (var (file, open) in _openFiles.OrderBy(f => f.Key))
        {
            h = Add(h.Add(file), open.Name).Add(open.Position).Add(open.Writable ? 1 : 0).Add(open.Written ? 1 : 0).Add(open.Bytes.Count);
            foreach (byte b in open.Bytes) h = h.Add(b);
        }
        h = h.Add(MediaTimeMs).Add(Media.Media.Count);
        foreach (var (obj, m) in Media.Media.OrderBy(e => e.Key))
            h = h.Add(obj).Add(m.DataClass).Add(m.Data).Add(m.DataSize).Add(m.Notify).Add(m.NotifyUser).Add(m.TickTime)
                .Add(m.Volume).Add(m.Playing ? 1 : 0).Add(m.Paused ? 1 : 0).Add(m.Plays)
                .Add(m.LengthMs).Add(m.StartedAt).Add(m.PausedAt).Add(m.StartOwed ? 1 : 0).Add(m.NextTick);
        Timers.Hash(ref h);
        foreach (ushort pixel in Frame) h = h.Add(pixel);
    }

    /// <summary>Where the run stands, for a bug report (the memory is in the hash, not here).</summary>
    public object Snapshot() => new
    {
        clock = UpTimeMs,
        mediaClock = MediaTimeMs,
        updates = Updates,
        instructions = Module.Cpu.Instructions,
        pc = $"0x{Module.Cpu.R[ArmCpu.Pc]:x8}",
        heap = $"0x{_heapNext - HeapBase:x}",
        pixels = $"0x{_pixelsNext - PixelsBase:x}",
        blocks = _blocks.Count,
        objects = Module.LiveObjects,
        timers = Timers.Pending.Select(t => $"0x{t.Callback:x8}@{t.Due}").ToArray(),
        media = Media.Media.Count(m => m.Value.Playing),
    };

    static long Flags(bool n, bool z, bool c, bool v) => (n ? 8 : 0) | (z ? 4 : 0) | (c ? 2 : 0) | (v ? 1 : 0);

    static StateHasher Add(StateHasher h, string text)
    {
        h = h.Add(text.Length);
        foreach (char c in text) h = h.Add(c);
        return h;
    }

    // the pages a region touches, whole, 8 bytes an Add: every page of a region is mapped (ArmMemory.Map maps the pages
    // a range touches), so the rounding reads no unmapped byte
    static void HashRange(ref StateHasher h, ArmMemory mem, uint start, uint end)
    {
        if (end <= start) return;
        uint first = start & ~(uint)(ArmMemory.PageSize - 1);
        ulong last = ((ulong)end + ArmMemory.PageSize - 1) & ~(ulong)(ArmMemory.PageSize - 1);
        for (ulong a = first; a < last; a += 8) h = h.Add(mem.Read32((uint)a) | (long)mem.Read32((uint)a + 4) << 32);
    }
}
