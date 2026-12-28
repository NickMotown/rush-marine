using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// The weapon wheel's pictures for a sim that cuts its own labels (<see cref="IWeaponWheelPictures"/>: RM7FC, RM8FC),
/// for the weapon wheel's picture squares (the main app's view): each label uploaded as the sim gives it (alpha 0 see-through), an
/// unowned weapon's dark grey where it is not black (IV-weapon-wheel-pictures). Each picture made once and kept.
/// </summary>
public sealed class WheelPictureArt(IWeaponWheelPictures sim) : IDisposable
{
    static readonly Color Dark = new(0x20 / 255f, 0x20 / 255f, 0x20 / 255f), DarkLetter = new(0x58 / 255f, 0x58 / 255f, 0x58 / 255f);

    readonly Dictionary<(int Weapon, bool Owned), ImageTexture?> _pictures = [];

    /// <summary>Every picture made, on the main thread (the wheel's owner, the main app's view, calls it when
    /// it is freed; left to the finalizer they raced the main thread).</summary>
    public void Dispose() => GodotDisposal.Dispose(_pictures.Values);

    /// <summary>The labels' size, every one the same.</summary>
    public Vector2I Size => new(sim.WheelPictureSize.Width, sim.WheelPictureSize.Height);

    /// <summary>The picture of <paramref name="slot"/>'s weapon (<see cref="WheelSlot.Weapon"/>, a square stands at
    /// its loadout slot's place or off the eight directions, so its direction names no weapon), or null where the sim has
    /// none.</summary>
    public ImageTexture? Picture(WheelSlot slot)
    {
        var weapon = slot.Weapon ?? throw new InvalidOperationException($"the weapon wheel's square {slot.Direction} names no weapon: a picture wheel's sim names each (IWeaponWheelPictures)");
        var key = (weapon, slot.Owned);
        if (_pictures.TryGetValue(key, out var known)) return known;
        if (sim.WheelPictureOf(weapon) is not { } argb) return _pictures[key] = null;
        var (width, height) = sim.WheelPictureSize;
        if (argb.Length != width * height)
            throw new InvalidOperationException($"the weapon wheel's picture of weapon {weapon} holds {argb.Length} pixels, not {width} × {height}");
        return _pictures[key] = Textures.Rgba(Shaded(argb, width, height, slot.Owned), width, height);
    }

    /// <summary>A picture (0xAARRGGBB row by row) as the wheel's squares draw it, in RGBA bytes for <see cref="Textures.Rgba"/>:
    /// as it is owned, else dark grey where it is not black, the rest dark, its alpha kept. The stage select's weapon pick
    /// draws MM7's and MM8's symbols with it.</summary>
    public static byte[] Shaded(uint[] argb, int width, int height, bool owned)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < argb.Length; i++)
        {
            var p = argb[i];
            var at = i * 4;
            var grey = (p & 0xffffff) != 0 ? DarkLetter : Dark;
            rgba[at] = owned ? (byte)(p >> 16) : (byte)Math.Round(grey.R * 255);
            rgba[at + 1] = owned ? (byte)(p >> 8) : (byte)Math.Round(grey.G * 255);
            rgba[at + 2] = owned ? (byte)p : (byte)Math.Round(grey.B * 255);
            rgba[at + 3] = (byte)(p >> 24);
        }
        return rgba;
    }
}
