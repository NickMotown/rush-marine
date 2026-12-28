namespace Core.Armv7;

/// <summary>A stop of the ARM machine that names its cause: an instruction, an address, an import.</summary>
public sealed class ArmHalt(string message) : Exception(message);

/// <summary>
/// The 32-bit address space of an <see cref="ArmCpu"/> (first an iOS armv7 process's), little-endian,
/// in 4 KB pages its user maps on demand (a loader, a harness). A read or write of an unmapped page halts with its
/// address (and, through <see cref="Describe"/>, what lives there: an import's stand-in), never reads zeros: a user
/// leaves the page at 0 unmapped, so a null pointer halts as it faults on the device.
/// </summary>
public sealed class ArmMemory
{
    public const int PageBits = 12, PageSize = 1 << PageBits;
    readonly byte[]?[] _pages = new byte[]?[1 << (32 - PageBits)];

    /// <summary>The pages by number, null where nothing is mapped: <see cref="ArmCpu"/>'s decoded run reads them itself.
    /// A page once mapped keeps its array.</summary>
    internal byte[]?[] Pages => _pages;

    /// <summary>Names an address for a halt report (the host's thunks); null when it has no name.</summary>
    public Func<uint, string?>? Describe;

    /// <summary>Maps (zero-filled) every page the range touches; pages already mapped keep their bytes.</summary>
    public void Map(uint start, uint size)
    {
        if (size == 0) return;
        ulong end = (ulong)start + size;
        for (ulong p = start >> PageBits; p <= (end - 1) >> PageBits; p++) _pages[p] ??= new byte[PageSize];
    }

    public bool IsMapped(uint address) => _pages[address >> PageBits] is not null;

    byte[] Page(uint address, string what)
    {
        var page = _pages[address >> PageBits];
        if (page is not null) return page;
        string? name = Describe?.Invoke(address);
        throw new ArmHalt($"{what} of unmapped memory at 0x{address:x8}{(name is null ? "" : $" ({name})")}");
    }

    public byte Read8(uint a) => Page(a, "read")[a & (PageSize - 1)];

    public void Write8(uint a, byte v) => Page(a, "write")[a & (PageSize - 1)] = v;

    public ushort Read16(uint a)
    {
        uint o = a & (PageSize - 1);
        if (o <= PageSize - 2) { var p = Page(a, "read"); return (ushort)(p[o] | p[o + 1] << 8); }
        return (ushort)(Read8(a) | Read8(a + 1) << 8);
    }

    public uint Read32(uint a)
    {
        uint o = a & (PageSize - 1);
        if (o <= PageSize - 4)
            return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(Page(a, "read").AsSpan((int)o, 4));
        return Read16(a) | (uint)Read16(a + 2) << 16;
    }

    public void Write16(uint a, ushort v)
    {
        uint o = a & (PageSize - 1);
        if (o <= PageSize - 2) { var p = Page(a, "write"); p[o] = (byte)v; p[o + 1] = (byte)(v >> 8); return; }
        Write8(a, (byte)v);
        Write8(a + 1, (byte)(v >> 8));
    }

    public void Write32(uint a, uint v)
    {
        uint o = a & (PageSize - 1);
        if (o <= PageSize - 4)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(Page(a, "write").AsSpan((int)o, 4), v);
            return;
        }
        Write16(a, (ushort)v);
        Write16(a + 2, (ushort)(v >> 16));
    }

    public byte[] ReadBytes(uint a, int count)
    {
        var bytes = new byte[count];
        Read(a, bytes);
        return bytes;
    }

    public void WriteBytes(uint a, ReadOnlySpan<byte> bytes) => Write(a, bytes);

    /// <summary>The bytes from <paramref name="a"/> on into <paramref name="into"/>, a page's share at a time (a row of a
    /// picture); halts at the first unmapped one, those before it read.</summary>
    public void Read(uint a, Span<byte> into)
    {
        while (into.Length > 0)
        {
            var from = Page(a, "read").AsSpan((int)(a & (PageSize - 1)));
            int count = Math.Min(from.Length, into.Length);
            from[..count].CopyTo(into);
            into = into[count..];
            a += (uint)count;
        }
    }

    /// <summary>The bytes <paramref name="from"/> to <paramref name="a"/> on, a page's share at a time; halts at the first
    /// unmapped one, those before it written.</summary>
    public void Write(uint a, ReadOnlySpan<byte> from)
    {
        while (from.Length > 0)
        {
            var into = Page(a, "write").AsSpan((int)(a & (PageSize - 1)));
            int count = Math.Min(into.Length, from.Length);
            from[..count].CopyTo(into);
            from = from[count..];
            a += (uint)count;
        }
    }

    /// <summary>A NUL-terminated string (ASCII/UTF-8 bytes), at most <paramref name="max"/> bytes.</summary>
    public string ReadCString(uint a, int max = 4096)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < max; i++)
        {
            byte b = Read8(a + (uint)i);
            if (b == 0) break;
            bytes.Add(b);
        }
        return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
    }
}
