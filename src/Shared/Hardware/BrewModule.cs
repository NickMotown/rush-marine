using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// A BREW applet's <c>.mod</c> loaded into the kit's <see cref="ArmCpu"/>: its bytes at
/// <see cref="Base"/>, a stack, and the two things the phone hands a module's loader, an <c>IShell</c> object and the
/// helper table, both made of host addresses that stop the run. The code finds the helper table through the word
/// just before its own first byte, not through the argument (the start-up routine at 0xD8C reads it there, its
/// literal at 0xE60: docs/findings/rushmarine-2026-12.md, "The start-up"), so the loader writes it there too. A call into the phone goes to <see cref="Answer"/>
/// (<see cref="BrewRuntime"/>'s); one it does not answer ends the run as a <see cref="BrewCall"/> naming its table and
/// slot, the thing the runtime has to supply next.
/// Every address below is ours, not the phone's (docs/invented-values.md).
/// </summary>
public sealed class BrewModule
{
    /// <summary>Where the <c>.mod</c>'s first byte lies (docs/invented-values.md, "Load addresses").</summary>
    public const uint Base = 0x00100000;

    /// <summary>The zeroed memory mapped after the image, for data the code writes past its file's end.</summary>
    public const uint Slack = 0x00100000;

    /// <summary>The stack's top; it grows down over <see cref="StackSize"/> bytes.</summary>
    public const uint StackTop = 0x01000000, StackSize = 0x00010000;

    /// <summary>The <c>IShell</c> object (its first word points at its vtable) and the module pointer's slot.</summary>
    public const uint Shell = 0x00E00000, ShellVtable = 0x00E00100, ModuleSlot = 0x00E00F00;

    /// <summary>Host addresses: an <c>IShell</c> vtable slot, a helper table slot, the return of the entry.</summary>
    public const uint ShellCalls = ArmCpu.HostBase + 0x1000, HelperCalls = ArmCpu.HostBase + 0x10000, Return = 0xFFFFFFF0;

    /// <summary>The slots of each table: the helper table is the longer.</summary>
    public const int ShellSlots = 64, HelperSlots = 1024;

    /// <summary>The word before the image that holds the helper table's address.</summary>
    public const uint HelperWordSize = 4;

    /// <summary>The helper table's address, handed to the entry in r1 and written before the image.</summary>
    public const uint Helpers = 0x00E01000;

    /// <summary>The objects the phone hands out (<see cref="NewObject"/>): their memory, each object's bytes (its
    /// vtable pointer, then the vtable at +<see cref="ObjectVtable"/>), and how many fit.</summary>
    public const uint Objects = 0x00E10000, ObjectSize = 0x200, ObjectVtable = 0x100, MaxObjects = 64;

    /// <summary>The host addresses of the objects' vtables: one run of <see cref="ShellSlots"/> slots an object.</summary>
    public const uint ObjectCalls = ArmCpu.HostBase + 0x20000, ObjectCallsStride = 4 * ShellSlots;

    public ArmCpu Cpu { get; }

    /// <summary>The runtime's answer to a call into the phone: true when it answered (its result in r0), false to
    /// stop the run there as a <see cref="BrewCall"/>.</summary>
    public Func<string, int, ArmCpu, bool>? Answer { get; set; }

    /// <summary>Counts and times the calls into the phone while a measurement sets it; null in
    /// every run.</summary>
    public BrewCallMeter? Meter { get; set; }

    /// <summary>The image's length in bytes.</summary>
    public int Length { get; }

    /// <summary>The objects' slots, each one's table name in slot order; a freed slot reads <see cref="FreedTable"/>.</summary>
    public IReadOnlyList<string> ObjectTables => _objectTables;

    /// <summary>The table name of a slot whose object was freed: a call on it stops the run naming it.</summary>
    public const string FreedTable = "freed";

    /// <summary>How many objects are alive: the slots handed out less the freed ones.</summary>
    public int LiveObjects => _objectTables.Count - _freeSlots.Count;

    readonly List<string> _objectTables = [];
    readonly SortedSet<uint> _freeSlots = [];

    BrewModule(byte[] image)
    {
        var mem = new ArmMemory();
        Length = image.Length;
        mem.Map(Base - HelperWordSize, (uint)image.Length + Slack + HelperWordSize);
        for (int k = 0; k < image.Length; k++) mem.Write8(Base + (uint)k, image[k]);
        mem.Write32(Base - HelperWordSize, Helpers);
        mem.Map(StackTop - StackSize, StackSize);
        mem.Map(Shell, 0x2000 + 4 * HelperSlots);
        mem.Write32(Shell, ShellVtable);
        for (int k = 0; k < ShellSlots; k++) mem.Write32(ShellVtable + 4 * (uint)k, ShellCalls + 4 * (uint)k);
        for (int k = 0; k < HelperSlots; k++) mem.Write32(Helpers + 4 * (uint)k, HelperCalls + 4 * (uint)k);
        mem.Map(Objects, ObjectSize * MaxObjects);
        mem.Describe = Name;
        Cpu = new ArmCpu(mem) { Describe = Name, Host = Dispatch };
        Cpu.R[ArmCpu.Sp] = StackTop;
        BrewTranslations.Install(Cpu, image, Base);
    }

    /// <summary>A <c>.mod</c> from its file.</summary>
    public static BrewModule Load(string path) => new(File.ReadAllBytes(path));

    /// <summary>A <c>.mod</c> from its bytes (a test's code).</summary>
    public static BrewModule FromBytes(byte[] image) => new(image);

    /// <summary>
    /// Calls the entry at offset 0 in ARM state with r0 = the shell, r1 = the helper table, r2 = the module pointer's
    /// slot (the loader's three arguments, the shape read at the entry: docs/findings/rushmarine-2026-12.md, "The
    /// program"). Returns r0 when the entry returns; throws <see cref="BrewCall"/> at the first call into the phone and
    /// <see cref="ArmHalt"/> at an instruction the CPU does not run.
    /// </summary>
    public uint CallEntry(long maxInstructions)
    {
        Cpu.R[0] = Shell;
        Cpu.R[1] = Helpers;
        Cpu.R[2] = ModuleSlot;
        Cpu.Run(Base, Return, maxInstructions);
        return Cpu.R[0];
    }

    /// <summary>The sixteen registers and the stack's first 24 words, for a halt's or a refusal's record: the
    /// arguments a call passed and the frames that led to it. A word outside mapped memory ends the stack's list.</summary>
    public string RegistersAndStack()
    {
        var sb = new System.Text.StringBuilder();
        for (int n = 0; n < Cpu.R.Length; n++) sb.Append($"r{n}={Cpu.R[n]:x8} ");
        sb.Append("stack:");
        for (uint word = 0; word < 24; word++)
        {
            uint address = Cpu.R[ArmCpu.Sp] + 4 * word;
            if (!Cpu.Mem.IsMapped(address)) break;
            sb.Append($" {Cpu.Mem.Read32(address):x8}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Calls the routine at <paramref name="address"/> (ARM, or Thumb with bit 0 set) with up to four arguments in
    /// r0-r3, and returns its r0. Throws as <see cref="CallEntry"/> does.
    /// </summary>
    public uint Call(uint address, long maxInstructions, params uint[] arguments)
    {
        if (arguments.Length > 4) throw new ArgumentException($"{arguments.Length} arguments: a call takes r0-r3 only so far", nameof(arguments));
        for (int k = 0; k < arguments.Length; k++) Cpu.R[k] = arguments[k];
        Cpu.Run(address, Return, maxInstructions);
        return Cpu.R[0];
    }

    /// <summary>
    /// A new phone object whose vtable calls stop as <paramref name="table"/>'s slots (a class the shell creates,
    /// ). Returns its address; its first word points at its vtable.
    /// </summary>
    public uint NewObject(string table)
    {
        uint index;
        if (_freeSlots.Count > 0)
        {
            // the lowest freed slot first, so the addresses handed out depend on the run's calls alone
            index = _freeSlots.Min;
            _freeSlots.Remove(index);
            _objectTables[(int)index] = table;
        }
        else
        {
            if (_objectTables.Count >= MaxObjects) throw new InvalidOperationException($"a {MaxObjects + 1}th live phone object ({table}): raise MaxObjects");
            index = (uint)_objectTables.Count;
            _objectTables.Add(table);
        }
        uint address = Objects + ObjectSize * index;
        var mem = Cpu.Mem;
        for (uint k = 0; k < ObjectSize; k += 4) mem.Write32(address + k, 0);
        mem.Write32(address, address + ObjectVtable);
        for (uint k = 0; k < ShellSlots; k++) mem.Write32(address + ObjectVtable + 4 * k, ObjectCalls + ObjectCallsStride * index + 4 * k);
        return address;
    }

    /// <summary>
    /// Frees the object at <paramref name="address"/>, released to its last reference: its slot
    /// goes to the next <see cref="NewObject"/>, as a phone reuses a freed object's memory.
    /// </summary>
    public void FreeObject(uint address)
    {
        uint index = (address - Objects) / ObjectSize;
        if (address < Objects || (address - Objects) % ObjectSize != 0 || index >= _objectTables.Count || _freeSlots.Contains(index))
            throw new InvalidOperationException($"FreeObject of 0x{address:x8}, no live object");
        _objectTables[(int)index] = FreedTable;
        _freeSlots.Add(index);
    }

    void Dispatch(ArmCpu cpu)
    {
        uint pc = cpu.R[ArmCpu.Pc];
        if (Meter is { } meter)
        {
            // the slot's name before the call: a Release may free the object, and its slot's name with it
            string table = Table(pc);
            int slot = Slot(pc);
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            bool answered = Answer is not null && Answer(table, slot, cpu);
            meter.Add(table, slot, System.Diagnostics.Stopwatch.GetTimestamp() - from);
            if (answered) cpu.ReturnFromHost();
            else Stop(cpu);
            return;
        }
        if (Answer is not null && Answer(Table(pc), Slot(pc), cpu)) cpu.ReturnFromHost();
        else Stop(cpu);
    }

    void Stop(ArmCpu cpu)
    {
        uint pc = cpu.R[ArmCpu.Pc];
        throw new BrewCall(Table(pc), Slot(pc), cpu.R[ArmCpu.Lr], cpu.Instructions, [cpu.R[0], cpu.R[1], cpu.R[2], cpu.R[3]],
            $"{Name(pc) ?? $"host address 0x{pc:x8}"} called from {cpu.Where(cpu.R[ArmCpu.Lr] & ~1u)} after {cpu.Instructions} instructions; " +
            $"r0-r3 {cpu.R[0]:x8} {cpu.R[1]:x8} {cpu.R[2]:x8} {cpu.R[3]:x8}; recent {cpu.RecentTrace()}");
    }

    string Table(uint pc)
    {
        if (pc >= ObjectCalls)
        {
            uint index = (pc - ObjectCalls) / ObjectCallsStride;
            return index < _objectTables.Count ? _objectTables[(int)index] : "host";
        }
        return pc >= HelperCalls ? "helpers" : pc >= ShellCalls ? "IShell" : "host";
    }

    int Slot(uint pc)
    {
        if (pc >= ObjectCalls)
            return (pc - ObjectCalls) / ObjectCallsStride < _objectTables.Count ? (int)((pc - ObjectCalls) % ObjectCallsStride / 4) : -1;
        return pc >= HelperCalls ? (int)((pc - HelperCalls) / 4) : pc >= ShellCalls ? (int)((pc - ShellCalls) / 4) : -1;
    }

    string? Name(uint address)
    {
        if (address >= ArmCpu.HostBase) return Slot(address) < 0 ? null : $"{Table(address)}[{Slot(address)}]";
        if (address >= Base && address < Base + Length) return $"mod+0x{address - Base:x}";
        return null;
    }
}

/// <summary>The applet's code made a call into the phone that the runtime does not answer: the table, the slot, where from.</summary>
public sealed class BrewCall(string table, int slot, uint returnAddress, long instructions, uint[] arguments, string message)
    : Exception(message)
{
    /// <summary>r0-r3 at the call: its first four arguments.</summary>
    public IReadOnlyList<uint> Arguments { get; } = arguments;

    public string Table { get; } = table;
    public int Slot { get; } = slot;
    public uint ReturnAddress { get; } = returnAddress;
    public long Instructions { get; } = instructions;
}
