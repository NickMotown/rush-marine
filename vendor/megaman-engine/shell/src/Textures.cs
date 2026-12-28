using Godot;

namespace Game;

/// <summary>
/// The one way the shell turns pixels into a texture: RGBA bytes, palette indices, or a picture file. No
/// mipmaps, <see cref="Image.Format.Rgba8"/>; the <see cref="Image"/> made on the way is disposed at once (an Image alive
/// at exit leaks). The caller owns the texture and disposes it (<see cref="GodotDisposal"/>).
/// </summary>
public static partial class Textures
{
    /// <summary>A texture of <paramref name="rgba"/>, four bytes a pixel row by row, <paramref name="width"/> ×
    /// <paramref name="height"/>.</summary>
    public static ImageTexture Rgba(byte[] rgba, int width, int height)
    {
        using var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba);
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>A texture of the picture file at <paramref name="path"/> (a pack's PNG), as Godot loads it.</summary>
    public static ImageTexture Load(string path)
    {
        using var image = Image.LoadFromFile(path);
        return ImageTexture.CreateFromImage(image);
    }
}
