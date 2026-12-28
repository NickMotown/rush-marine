using Core.Games.ClassicBrew;
using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// Rush Marine's weapon wheel, drawn over the game's picture in its pixels while the right stick
/// holds it open: the classic games' squares around Mega Man (megaman-engine's <see cref="WheelSquares"/>), each with the
/// picture the game shows for the weapon beside its gauge (<see cref="RushMarineWeapons.Picture"/>), dark grey for one
/// not owned. Moved inside the picture where Mega Man is near its edge (docs/invented-values.md, "The weapons from the
/// pad").
/// </summary>
public partial class RushMarineWheelView : Node2D
{
    const int Cell = RushMarineWeapons.PictureSize + 2 * WheelSquares.Ring;
    // from the wheel's middle to its outer edge
    const int Reach = (3 * Cell + 2 * WheelSquares.Gap) / 2;

    readonly Dictionary<(int Weapon, bool Owned), ImageTexture> _pictures = [];
    RushMarineWeapons? _weapons;
    bool _wasOpen;

    public RushMarineWheelView() => TextureFilter = TextureFilterEnum.Nearest;

    /// <summary>After a tick: the wheel drawn again while it is open, and once as it closes.</summary>
    public void ShowTick(RushMarineSim sim)
    {
        _weapons = sim.Weapons;
        bool open = _weapons.WheelOpen;
        if (open || _wasOpen) QueueRedraw();
        _wasOpen = open;
    }

    public override void _Draw()
    {
        if (_weapons is not { WheelOpen: true } weapons) return;
        var (x, y, across, down) = weapons.MegaMan();
        var centre = (Inside(x, across), Inside(y, down));
        var cell = new Vector2I(Cell, Cell);
        foreach (var slot in weapons.WheelSlots())
        {
            var at = WheelSquares.Corner(centre, slot.Direction, Cell);
            WheelSquares.Fill(this, at, cell, Colors.Black);
            if (slot.Weapon is { } weapon && Picture(weapons, weapon, slot.Owned) is { } picture)
                DrawTexture(picture, at + new Vector2(WheelSquares.Ring, WheelSquares.Ring));
            WheelSquares.DrawFrame(this, at, cell, slot.Current, slot.Direction == weapons.WheelHighlight);
        }
    }

    // the wheel's middle, kept where the whole wheel is in a picture `size` across
    static int Inside(int at, int size) => Math.Clamp(at, Reach, Math.Max(Reach, size - Reach));

    // each picture made once; none while the game's sheet is not loaded
    ImageTexture? Picture(RushMarineWeapons weapons, int weapon, bool owned)
    {
        if (_pictures.TryGetValue((weapon, owned), out var known)) return known;
        if (weapons.Picture(weapon) is not { } argb) return null;
        const int Size = RushMarineWeapons.PictureSize;
        return _pictures[(weapon, owned)] = Textures.Rgba(WheelPictureArt.Shaded(argb, Size, Size, owned), Size, Size);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) GodotDisposal.Dispose(_pictures.Values);
    }
}
