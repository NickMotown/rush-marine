using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// The weapon wheel's squares as every game's wheel draws them (IV-weapon-wheel-look), from the main app's
/// <c>WeaponWheelView</c> into the shell library for a part that draws its own wheel (Rush Marine's): each square's
/// place around the player, its fill and its frame.
/// </summary>
public static class WheelSquares
{
    /// <summary>The frame's rings round a square's label, and the pixels between two squares (the same between
    /// columns as between rows).</summary>
    public const int Ring = 3, Gap = 5;

    static readonly Color Edge = Grey(0x20), Inner = Grey(0x60), Light = Grey(0xe0), Shade = Grey(0x90),
        CurrentShade = new(0.12f, 0.3f, 0.8f), CurrentEdge = new(0.05f, 0.15f, 0.5f);

    /// <summary>The current weapon's middle ring and the pushed square's.</summary>
    public static readonly Color CurrentLight = new(0.35f, 0.6f, 1f), Pushed = Colors.White;

    /// <summary>The grey of value <paramref name="v"/> (0-255).</summary>
    public static Color Grey(int v) => new(v / 255f, v / 255f, v / 255f);

    /// <summary>The top left of the square in <paramref name="direction"/> (0-7) of a wheel around <paramref name="centre"/>
    /// whose squares are <paramref name="cell"/> wide and tall: the grid's columns and rows are the cell, the clear centre,
    /// the cell, one step apart both ways; the middle one is left clear for Mega Man (16 × 24 sprites, 32 tall in MM3's
    /// case).</summary>
    public static Vector2 Corner((int X, int Y) centre, int direction, int cell)
    {
        var (col, row) = WeaponWheel.StickOf(direction);
        var middle = new Vector2(centre.X + col * (cell + Gap), centre.Y + row * (cell + Gap));
        return (middle - new Vector2(cell, cell) / 2).Round();
    }

    /// <summary>A square's fill without its four corner pixels, which the frame's outer ring also leaves out (the rounding,
    /// ); the weapon pick's ring draws its squares with it.</summary>
    public static void Fill(CanvasItem item, Vector2 at, Vector2I cell, Color colour)
    {
        item.DrawRect(new Rect2(at + new Vector2(1, 0), new Vector2(cell.X - 2, cell.Y)), colour);
        item.DrawRect(new Rect2(at + new Vector2(0, 1), new Vector2(cell.X, cell.Y - 2)), colour);
    }

    /// <summary>A square's frame: three one-pixel rings, the outer one's corner pixels left out (the rounding), the middle
    /// one lit from the top left; the current weapon's rings are blue, the pushed square's middle ring white.</summary>
    public static void DrawFrame(CanvasItem item, Vector2 at, Vector2I cell, bool current, bool pushed)
    {
        Ring3(item, at, cell, 0, current ? CurrentEdge : Edge, current ? CurrentEdge : Edge, true);
        Ring3(item, at, cell, 1, pushed ? Pushed : current ? CurrentLight : Light, pushed ? Pushed : current ? CurrentShade : Shade, false);
        Ring3(item, at, cell, 2, current ? CurrentShade : Inner, current ? CurrentShade : Inner, false);
    }

    // one ring `inset` pixels in: top and left in `lit`, bottom and right in `shade`
    static void Ring3(CanvasItem item, Vector2 at, Vector2I cell, int inset, Color lit, Color shade, bool round)
    {
        var w = cell.X - 2 * inset;
        var h = cell.Y - 2 * inset;
        var o = at + new Vector2(inset, inset);
        var cut = round ? 1 : 0;
        item.DrawRect(new Rect2(o + new Vector2(cut, 0), new Vector2(w - 2 * cut, 1)), lit);
        item.DrawRect(new Rect2(o + new Vector2(0, cut), new Vector2(1, h - 2 * cut)), lit);
        item.DrawRect(new Rect2(o + new Vector2(cut, h - 1), new Vector2(w - 2 * cut, 1)), shade);
        item.DrawRect(new Rect2(o + new Vector2(w - 1, cut), new Vector2(1, h - 2 * cut)), shade);
    }
}
