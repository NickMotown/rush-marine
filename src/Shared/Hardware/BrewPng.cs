using System.Buffers.Binary;
using System.IO.Compression;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The pictures of the game's resource file, decoded as the phone's viewer does: PNG, the
/// kinds the file holds alone (docs/findings, "The pictures"): palette colour at 1, 2, 4 or 8 bits with or without
/// <c>tRNS</c>, and 8-bit RGBA, never interlaced. Another kind is refused, naming it.
/// </summary>
public static class BrewPng
{
    static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    const byte ColourPalette = 3, ColourRgba = 6;

    /// <summary>A decoded picture: its size and its pixels, row after row, as 0xAARRGGBB.</summary>
    public sealed record Picture(int Width, int Height, uint[] Argb);

    public static Picture Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature.AsSpan())) throw new InvalidDataException("not a PNG: its signature is missing");
        int width = 0, height = 0, depth = 0, colour = -1;
        uint[] palette = [];
        using var compressed = new MemoryStream();
        int at = 8;
        while (true)
        {
            if (at + 12 > png.Length) throw new InvalidDataException("a PNG ending before its IEND chunk");
            int length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            var type = System.Text.Encoding.ASCII.GetString(png.Slice(at + 4, 4));
            if (length < 0 || at + 12 + length > png.Length) throw new InvalidDataException($"a PNG chunk {type} of {length} bytes past the end");
            var data = png.Slice(at + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    depth = data[8];
                    colour = data[9];
                    if (data[12] != 0) throw new InvalidDataException("an interlaced PNG: none of the game's is");
                    if (!(colour == ColourPalette && depth is 1 or 2 or 4 or 8) && !(colour == ColourRgba && depth == 8))
                        throw new InvalidDataException($"a PNG of colour type {colour} at {depth} bits: none of the game's is (palette, or 8-bit RGBA)");
                    break;
                case "PLTE":
                    palette = new uint[length / 3];
                    for (int k = 0; k < palette.Length; k++)
                        palette[k] = 0xFF000000u | (uint)data[3 * k] << 16 | (uint)data[3 * k + 1] << 8 | data[3 * k + 2];
                    break;
                case "tRNS":
                    if (colour != ColourPalette) throw new InvalidDataException($"a tRNS chunk in a PNG of colour type {colour}: none of the game's has one");
                    for (int k = 0; k < length && k < palette.Length; k++)
                        palette[k] = (palette[k] & 0x00FFFFFFu) | (uint)data[k] << 24;
                    break;
                case "IDAT":
                    compressed.Write(data);
                    break;
            }
            at += 12 + length;
            if (type == "IEND") break;
        }
        if (width <= 0 || height <= 0) throw new InvalidDataException("a PNG with no IHDR");
        int bitsPerPixel = colour == ColourRgba ? 32 : depth;
        int stride = (width * bitsPerPixel + 7) / 8;
        var raw = Inflate(compressed.ToArray(), (stride + 1) * height);
        var pixels = new uint[width * height];
        var previous = new byte[stride];
        var line = new byte[stride];
        int step = Math.Max(1, bitsPerPixel / 8);
        for (int y = 0; y < height; y++)
        {
            int row = y * (stride + 1);
            raw.AsSpan(row + 1, stride).CopyTo(line);
            Unfilter(raw[row], line, previous, step);
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = colour == ColourRgba
                    ? (uint)line[4 * x + 3] << 24 | (uint)line[4 * x] << 16 | (uint)line[4 * x + 1] << 8 | line[4 * x + 2]
                    : Entry(palette, Index(line, x, depth));
            (previous, line) = (line, previous);
        }
        return new Picture(width, height, pixels);
    }

    static byte[] Inflate(byte[] zlib, int expected)
    {
        using var input = new ZLibStream(new MemoryStream(zlib), CompressionMode.Decompress);
        var raw = new byte[expected];
        int read = 0;
        while (read < expected)
        {
            int n = input.Read(raw, read, expected - read);
            if (n == 0) throw new InvalidDataException($"a PNG's image data holds {read} bytes of the {expected} its size needs");
            read += n;
        }
        return raw;
    }

    static int Index(byte[] line, int x, int depth)
    {
        int bit = x * depth;
        return (line[bit >> 3] >> (8 - depth - (bit & 7))) & ((1 << depth) - 1);
    }

    static uint Entry(uint[] palette, int index) =>
        index < palette.Length ? palette[index] : throw new InvalidDataException($"a PNG pixel of index {index} past its {palette.Length}-colour palette");

    /// <summary>The PNG filters (None, Sub, Up, Average, Paeth), in place on one row.</summary>
    static void Unfilter(byte filter, byte[] line, byte[] previous, int step)
    {
        for (int k = 0; k < line.Length; k++)
        {
            int left = k >= step ? line[k - step] : 0, up = previous[k], corner = k >= step ? previous[k - step] : 0;
            int add = filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) >> 1,
                4 => Paeth(left, up, corner),
                _ => throw new InvalidDataException($"a PNG row with filter {filter}"),
            };
            line[k] = (byte)(line[k] + add);
        }
    }

    static int Paeth(int left, int up, int corner)
    {
        int p = left + up - corner, pa = Math.Abs(p - left), pb = Math.Abs(p - up), pc = Math.Abs(p - corner);
        return pa <= pb && pa <= pc ? left : pb <= pc ? up : corner;
    }
}
