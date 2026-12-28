using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// A bitmap of the phone's as the applet sees it: an <c>IDIB</c> in its memory, the SDK's
/// <c>AEEIDIB.h</c> layout, its pixels where <see cref="Pixels"/> points. The game reads the header itself (0x1030:
/// the depth at +0x1C, the size at +0x14 and +0x16) and walks the pixels row by row.
/// </summary>
public static class BrewDib
{
    /// <summary>The header's fields (the SDK's <c>struct IDIB</c>): the vtable at +0, then these.</summary>
    public const uint PaletteMap = 0x04, Pixels = 0x08, Palette = 0x0C, Transparent = 0x10, Width = 0x14, Height = 0x16,
        Pitch = 0x18, PaletteCount = 0x1A, Depth = 0x1C, ColourScheme = 0x1D, Reserved = 0x1E, Size = 0x24;

    /// <summary>The phone's own pixels: 16 bits, 5 red, 6 green, 5 blue (the SDK's <c>IDIB_COLORSCHEME_565</c>;
    /// docs/invented-values.md, "The runtime").</summary>
    public const byte NativeDepth = 16, Scheme565 = 16;

    /// <summary>A row's bytes: whole 32-bit words (docs/invented-values.md, "The runtime").</summary>
    public static uint RowBytes(ushort width, byte depth) => ((uint)width * depth + 31) / 32 * 4;

    /// <summary>Writes a header at <paramref name="dib"/> (its vtable word kept), its pixels at
    /// <paramref name="pixels"/>.</summary>
    public static void Write(ArmMemory mem, uint dib, uint pixels, ushort width, ushort height, byte depth, byte scheme)
    {
        for (uint k = 4; k < Size; k++) mem.Write8(dib + k, 0);
        mem.Write32(dib + Pixels, pixels);
        mem.Write16(dib + Width, width);
        mem.Write16(dib + Height, height);
        mem.Write16(dib + Pitch, (ushort)RowBytes(width, depth));
        mem.Write8(dib + Depth, depth);
        mem.Write8(dib + ColourScheme, scheme);
    }

    /// <summary>A 16-bit bitmap's pixels, row by row from the top, read through its header (its pixels' address, size
    /// and pitch).</summary>
    public static ushort[] ReadPixels(ArmMemory mem, uint dib)
    {
        if (mem.Read8(dib + Depth) != NativeDepth)
            throw new InvalidOperationException($"BREW: the bitmap at 0x{dib:x8} is {mem.Read8(dib + Depth)}-bit; a frame is read from 16-bit pixels");
        uint pixels = mem.Read32(dib + Pixels), pitch = mem.Read16(dib + Pitch);
        int width = mem.Read16(dib + Width), height = mem.Read16(dib + Height);
        var frame = new ushort[width * height];
        for (int y = 0; y < height; y++)
            mem.Read(pixels + (uint)y * pitch, System.Runtime.InteropServices.MemoryMarshal.AsBytes(frame.AsSpan(y * width, width)));
        return frame;
    }

    /// <summary>The raw value of pixel <paramref name="x"/>, <paramref name="y"/>: 16 bits, or 1, 2, 4 or 8 bits with the
    /// leftmost pixel of a byte in its high bits (as the game's converter writes them, 0x1470-0x147C).</summary>
    public static uint Pixel(ArmMemory mem, uint dib, int x, int y) => new BrewPicture(mem, dib).Value(x, y);

    /// <summary>A raw pixel value as the phone's 565: itself in a 16-bit 565 bitmap, else its palette entry (AEEIDIB.h:
    /// 32-bit entries, blue in the first byte, red in the third, so 0x00RRGGBB read little-endian).</summary>
    public static ushort NativeOf(ArmMemory mem, uint dib, uint value) => new BrewPicture(mem, dib).NativeOf(value);

    /// <summary>An RGBVAL (the SDK's <c>MAKE_RGB</c>: red at bits 8-15, green 16-23, blue 24-31) as a 565 pixel.</summary>
    public static ushort Native(uint rgb) => Rgb565((byte)(rgb >> 8), (byte)(rgb >> 16), (byte)(rgb >> 24));

    /// <summary>A 565 pixel as an RGBVAL, each channel widened as the game's own converter widens them (0x1340-0x13A8:
    /// c × 255 / 31, or / 63 for green; docs/invented-values.md, "The runtime").</summary>
    public static uint Rgb(ushort native)
    {
        uint red = (uint)(native >> 11) * 255 / 31, green = (uint)((native >> 5) & 63) * 255 / 63, blue = (uint)(native & 31) * 255 / 31;
        return red << 8 | green << 16 | blue << 24;
    }

    /// <summary>565 pixels as RGBA8 bytes for a picture shown, each channel widened as
    /// <see cref="Rgb"/> widens it, alpha 255; <paramref name="rgba"/> holds 4 bytes a pixel.</summary>
    public static void ToRgba8(ReadOnlySpan<ushort> pixels, Span<byte> rgba)
    {
        if (rgba.Length < 4 * pixels.Length) throw new ArgumentException($"{rgba.Length} bytes for {pixels.Length} pixels: 4 a pixel", nameof(rgba));
        for (int k = 0; k < pixels.Length; k++)
        {
            uint rgb = Rgb(pixels[k]);
            rgba[4 * k] = (byte)(rgb >> 8);
            rgba[4 * k + 1] = (byte)(rgb >> 16);
            rgba[4 * k + 2] = (byte)(rgb >> 24);
            rgba[4 * k + 3] = 0xFF;
        }
    }

    /// <summary>0xAARRGGBB's colour as a 565 pixel, each channel's top bits.</summary>
    public static ushort FromArgb(uint argb) => Rgb565((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    static ushort Rgb565(byte red, byte green, byte blue) => (ushort)((red >> 3) << 11 | (green >> 2) << 5 | blue >> 3);
}
