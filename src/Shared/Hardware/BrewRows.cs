using System.Runtime.InteropServices;
using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>Draws into the phone's 16-bit bitmaps a row at a time. Its arrays are kept between
/// draws and hold nothing of the run's state.</summary>
public sealed class BrewRows
{
    ushort[] _source = [], _target = [];
    byte[] _bytes = [];
    // a palette's colours met in the current draw, by raw value: the ones whose cell of _met holds the draw's number (a
    // tile is a few hundred pixels of a few colours: its whole palette would cost more than its pixels)
    readonly ushort[] _colours = new ushort[256];
    readonly long[] _met = new long[256];
    long _draw;

    /// <summary>
    /// The source's rectangle at <paramref name="xSource"/>, <paramref name="ySource"/> into the target's at
    /// <paramref name="x"/>, <paramref name="y"/>, both inside their bitmaps; a pixel whose raw value is
    /// <paramref name="transparent"/> is left (null: none is).
    /// </summary>
    public void Blit(ArmMemory mem, BrewPicture source, int xSource, int ySource, BrewPicture target, int x, int y, int columns, int rows, uint? transparent)
    {
        if (columns <= 0 || rows <= 0) return;
        if (!source.Rows || source.Meets(xSource, ySource, target, x, y, columns, rows))
        {
            // pixel by pixel, from the top left: over itself, a pixel drawn may be read again
            for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++)
                {
                    uint value = source.Value(xSource + column, ySource + row);
                    if (value != transparent) mem.Write16(target.RowAt(y + row) + (uint)(x + column) * 2, source.NativeOf(value));
                }
            return;
        }
        Room(columns);
        Span<ushort> from = _source.AsSpan(0, columns), into = _target.AsSpan(0, columns);
        _draw++;
        for (int row = 0; row < rows; row++)
        {
            uint at = target.RowAt(y + row) + (uint)x * 2;
            source.Read(xSource, ySource + row, from, _bytes);
            if (source.Native && transparent is null)
            {
                mem.Write(at, MemoryMarshal.AsBytes(from));
                continue;
            }
            // the pixels left are written back as they are
            if (transparent is not null) mem.Read(at, MemoryMarshal.AsBytes(into));
            for (int column = 0; column < from.Length; column++)
            {
                ushort value = from[column];
                if (value == transparent) continue;
                if (source.Native)
                {
                    into[column] = value;
                    continue;
                }
                if (_met[value] != _draw)
                {
                    _colours[value] = source.NativeOf(value);
                    _met[value] = _draw;
                }
                into[column] = _colours[value];
            }
            mem.Write(at, MemoryMarshal.AsBytes(into));
        }
    }

    /// <summary>One row's <paramref name="columns"/> pixels from <paramref name="at"/> on set to
    /// <paramref name="colour"/>, or xored with it.</summary>
    public void Fill(ArmMemory mem, uint at, int columns, ushort colour, bool xor)
    {
        if (columns <= 0) return;
        Room(columns);
        var row = _target.AsSpan(0, columns);
        if (xor)
        {
            mem.Read(at, MemoryMarshal.AsBytes(row));
            for (int column = 0; column < row.Length; column++) row[column] ^= colour;
        }
        else row.Fill(colour);
        mem.Write(at, MemoryMarshal.AsBytes(row));
    }

    void Room(int columns)
    {
        if (_source.Length >= columns) return;
        _source = new ushort[columns];
        _target = new ushort[columns];
        _bytes = new byte[2 * columns];
    }
}
