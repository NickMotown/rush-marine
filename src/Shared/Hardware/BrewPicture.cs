using System.Runtime.InteropServices;
using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>A bitmap's header read once, for a draw that reads many of its pixels (read again at
/// each pixel, the headers were most of a draw's memory accesses).</summary>
public readonly struct BrewPicture
{
    readonly ArmMemory _mem;
    readonly uint _dib, _pixels, _palette;
    readonly ushort _count;
    readonly byte _depth;

    public BrewPicture(ArmMemory mem, uint dib)
    {
        (_mem, _dib) = (mem, dib);
        _depth = mem.Read8(dib + BrewDib.Depth);
        _pixels = mem.Read32(dib + BrewDib.Pixels);
        Pitch = (short)mem.Read16(dib + BrewDib.Pitch);
        _count = mem.Read16(dib + BrewDib.PaletteCount);
        _palette = mem.Read32(dib + BrewDib.Palette);
        Native = _depth == BrewDib.NativeDepth && mem.Read8(dib + BrewDib.ColourScheme) == BrewDib.Scheme565;
    }

    /// <summary>A row's bytes, negative when the rows go up.</summary>
    public int Pitch { get; }

    /// <summary>Its raw values are the phone's 565 pixels.</summary>
    public bool Native { get; }

    /// <summary>A row can be read whole (<see cref="BrewRows"/>): the phone's pixels, or 8 bits or less through a palette.</summary>
    public bool Rows => Native || (_depth is 1 or 2 or 4 or 8 && _count != 0);

    /// <summary>The raw value of pixel <paramref name="x"/>, <paramref name="y"/> (<see cref="BrewDib.Pixel"/>).</summary>
    public uint Value(int x, int y)
    {
        uint row = RowAt(y);
        if (_depth == BrewDib.NativeDepth) return _mem.Read16(row + (uint)x * 2);
        if (_depth is not (1 or 2 or 4 or 8)) throw new InvalidOperationException($"BREW: a {_depth}-bit bitmap at 0x{_dib:x8}: 1, 2, 4, 8 and 16 bits are read");
        int bit = x * _depth;
        return (uint)(_mem.Read8(row + (uint)(bit / 8)) >> (8 - _depth - bit % 8)) & ((1u << _depth) - 1);
    }

    /// <summary>A raw value as a 565 pixel (<see cref="BrewDib.NativeOf"/>).</summary>
    public ushort NativeOf(uint value)
    {
        if (Native) return (ushort)value;
        if (_count == 0 || value >= _count)
            throw new InvalidOperationException($"BREW: pixel value {value} of the {_depth}-bit bitmap at 0x{_dib:x8}, {_count} palette entries");
        return BrewDib.FromArgb(_mem.Read32(_palette + value * 4));
    }

    /// <summary>The address of row <paramref name="y"/>'s first byte.</summary>
    public uint RowAt(int y) => _pixels + (uint)(y * Pitch);

    /// <summary>Whether the bytes of these columns and rows of the picture share any with those of
    /// <paramref name="target"/>'s: a row copied whole would then read pixels already drawn, or not yet.</summary>
    public bool Meets(int x, int y, BrewPicture target, int targetX, int targetY, int columns, int rows)
    {
        var (low, high) = Extent(x, y, columns, rows);
        var (targetLow, targetHigh) = target.Extent(targetX, targetY, columns, rows);
        return low < targetHigh && targetLow < high;
    }

    (long Low, long High) Extent(int x, int y, int columns, int rows)
    {
        long first = _pixels + (long)y * Pitch, last = first + (long)(rows - 1) * Pitch;
        return (Math.Min(first, last) + (long)x * _depth / 8, Math.Max(first, last) + ((long)(x + columns) * _depth + 7) / 8);
    }

    /// <summary>The raw values of <paramref name="into"/>'s length of pixels from <paramref name="x"/> on in row
    /// <paramref name="y"/>, for a picture whose <see cref="Rows"/> can be read; <paramref name="bytes"/> holds 2 a pixel.</summary>
    public void Read(int x, int y, Span<ushort> into, Span<byte> bytes)
    {
        uint row = RowAt(y);
        if (Native)
        {
            _mem.Read(row + (uint)x * 2, MemoryMarshal.AsBytes(into));
            return;
        }
        int bit = x * _depth, start = bit / 8, end = (bit + into.Length * _depth + 7) / 8;
        var packed = bytes[..(end - start)];
        _mem.Read(row + (uint)start, packed);
        int mask = (1 << _depth) - 1;
        bit -= 8 * start;
        for (int k = 0; k < into.Length; k++, bit += _depth)
            into[k] = (ushort)(packed[bit >> 3] >> (8 - _depth - (bit & 7)) & mask);
    }
}
