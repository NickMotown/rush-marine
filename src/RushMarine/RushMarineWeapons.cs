using Core.Armv7;
using Core.Sim;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The two things the pad does with the weapons that the phone's keys do not (the maintainer:
/// "square always fires buster shot even when weapon is equipped", "radial weapon selection as in the classic games"),
/// each by the game's own code (docs/findings, "The fire and the weapon from the pad"):
/// <list type="bullet">
/// <item>the buster whatever weapon is selected (<see cref="FireBuster"/>): the play's routine 0x227E8 holds the shot
/// auto-fire makes (0x242AC-0x242F8), which calls 0xF5C4 with weapon 0 whatever +0x384 holds; a press runs it once;</item>
/// <item>the wheel: the eight weapons past the buster on the right stick, the buster on R3
/// (<see cref="WeaponWheel.ReadHeld"/>), the choice set as the pause's WEAPON SELECT sets its own
/// (0x1748C-0x1749C: 0xEC38 when it is not the one selected).</item>
/// </list>
/// The wheel's order is in docs/invented-values.md, "The weapons from the pad".
/// </summary>
public sealed class RushMarineWeapons
{
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>The instructions this steps in at or calls, and the words they are in 1.0.7: the auto-fire's shot
    /// (0x242AC, its first instruction past its conditions), the instruction every path through it reaches (0x242FC, the
    /// load of "SELECT taken"), and the routine that sets the weapon (0xEC38).</summary>
    public const uint AutoShot = 0x242AC, AutoShotWord = 0xE59400C4, SelectShot = 0x242FC, SelectShotWord = 0xE59D002C,
        SetWeapon = 0xEC38, SetWeaponWord = 0xE92D4038;

    // the play routine's second argument in its frame there (0x242A0): not 0, the game plays Mega Man itself
    const uint NoControl = 0xB0;

    /// <summary>The applet's weapon selected, a halfword (0 the buster; docs/findings, "the weapon"), and its nine
    /// weapons' ammo after it.</summary>
    public const uint Selected = 0x384, Ammo = 0x386;

    // the bytes the pause's WEAPON SELECT reads to list a weapon (0x15A34-0x15BB4), in its order, and the weapon each
    // one lists (0x173A0-0x17438)
    const uint Owned = 0x4A1;

    /// <summary>The weapons on the wheel's eight directions, clockwise from up: WEAPON SELECT's own order.</summary>
    public static IReadOnlyList<int> Order { get; } = [7, 6, 8, 4, 5, 2, 3, 1];

    // Mega Man's place and the camera's (64 bits, 8 of them a pixel's fraction; y counted up from the picture's foot), the
    // width and height of the picture he was last drawn with (0x9DBC writes them, 0xA1C0-0xA1C4, in his record +0x124),
    // the game's screen
    const uint PlaceX = 0xD0, PlaceY = 0xD8, CameraX = 0x39C, CameraY = 0x3A4, DrawnWidth = 0x168, DrawnHeight = 0x16C,
        ScreenAcross = 0x488, ScreenDown = 0x48C;

    // the play's weapon pictures: the pictures' table +0x4D4, its sixth (0xC3A4 with 5), the bitmap at +4 of it; each
    // picture's x, y, width and height, four halfwords, from 0x28E3C on (0xBCD0-0xBCF4), and the one each weapon takes
    // (0xBC54-0xBCC8)
    const uint Pictures = 0x4D4, WeaponSheet = 5, Rectangles = 0x28E3C;
    static readonly byte[] Rectangle = [9, 16, 14, 12, 10, 15, 13, 11, 17];

    /// <summary>A weapon picture's width and height, each of the nine's in that table.</summary>
    public const int PictureSize = 20;

    readonly BrewRuntime _runtime;
    readonly WeaponWheel _wheel = new();
    readonly Func<int, bool> _owned;
    // Square pressed in the play and its shot not made yet: it waits for the play's routine as a key waits in the
    // applet's list
    bool _buster;

    /// <summary>Whether the game's code is the one these were read in: without them Square fires nothing in the play and
    /// the wheel stays shut.</summary>
    public bool Installed { get; }

    public RushMarineWeapons(BrewRuntime runtime)
    {
        _runtime = runtime;
        _owned = direction => Owns(Order[direction]);
        var cpu = runtime.Module.Cpu;
        uint auto = cpu.Mem.Read32(BrewModule.Base + AutoShot), select = cpu.Mem.Read32(BrewModule.Base + SelectShot), set = cpu.Mem.Read32(BrewModule.Base + SetWeapon);
        Installed = auto == AutoShotWord && select == SelectShotWord && set == SetWeaponWord;
        Log.Info("rushmarine:weapons", new { installed = Installed, auto = $"0x{auto:x8}", select = $"0x{select:x8}", set = $"0x{set:x8}" });
        if (!Installed) return;
        var routines = cpu.Routines ?? [];
        int cells = (int)(SelectShot >> 2) + 1;
        if (routines.Length < cells) Array.Resize(ref routines, cells);
        routines[SelectShot >> 2] = AtSelectShot;
        cpu.RoutinesBase = BrewModule.Base;
        cpu.Routines = routines;
    }

    ArmMemory Mem => _runtime.Module.Cpu.Mem;

    /// <summary>The weapon selected, 0 the buster.</summary>
    public int Weapon => Mem.Read16(_runtime.Applet + Selected);

    /// <summary>Whether WEAPON SELECT lists <paramref name="weapon"/>: the buster always (0x15BD8).</summary>
    public bool Owns(int weapon)
    {
        if (weapon == 0) return true;
        for (int row = 0; row < Order.Count; row++)
            if (Order[row] == weapon) return Mem.Read8(_runtime.Applet + Owned + (uint)row) != 0;
        return false;
    }

    /// <summary>Square pressed in the play: one buster shot, at the play's next step with Mega Man in the player's
    /// hands.</summary>
    public void FireBuster() => _buster = Installed;

    /// <summary>The wheel's read of this tick's <paramref name="input"/>, before the applet runs: on only in the
    /// <paramref name="play"/>, and a buster shot still waiting is dropped out of it. Returns the weapon to
    /// <see cref="Set"/>, or null.</summary>
    public int? Read(bool play, uint input)
    {
        if (!play) _buster = false;
        int chosen = WeaponWheel.Chosen(_wheel.ReadHeld(play && Installed, input, _owned));
        if (chosen < 0) return null;
        int weapon = chosen == WeaponWheel.BusterChoice ? 0 : Order[chosen];
        return weapon == Weapon ? null : weapon;
    }

    /// <summary>Selects <paramref name="weapon"/> between two of the applet's steps, as WEAPON SELECT does between two
    /// of its own: 0xEC38 with the applet and the weapon, which takes the player's shots off the screen (0x9A08) and
    /// loads the weapon's shot picture.</summary>
    public void Set(int weapon, long tick)
    {
        int from = Weapon;
        _runtime.Module.Call(BrewModule.Base + SetWeapon, RushMarineGame.MaxInstructions, _runtime.Applet, (uint)weapon);
        Log.Info("rushmarine:weapon", new { tick, from, to = Weapon, ammo = Mem.Read16(_runtime.Applet + Ammo + 2 * (uint)weapon) });
    }

    // at 0x242FC of the play's routine (r4 the applet), reached each step past auto-fire's own shot: a buster shot
    // waiting goes back to that shot's first instruction, which fires weapon 0 and comes here again, the wait over
    bool AtSelectShot(ArmCpu cpu)
    {
        if (!_buster || cpu.R[4] != _runtime.Applet || cpu.Mem.Read32(cpu.R[ArmCpu.Sp] + NoControl) != 0) return false;
        _buster = false;
        cpu.R[ArmCpu.Pc] = BrewModule.Base + AutoShot;
        return true;
    }

    /// <summary>All this remembers from one tick to the next, for the run's hash.</summary>
    public int StateBits => (_buster ? 1 : 0) | _wheel.StateBits << 1;

    /// <summary>Whether the right stick holds the wheel open, and the direction pointed at (-1: none, or a weapon not
    /// owned).</summary>
    public bool WheelOpen => _wheel.Open;

    /// <inheritdoc cref="WheelOpen"/>
    public int WheelHighlight => _wheel.Highlight;

    /// <summary>The wheel's eight squares now, for the view.</summary>
    public IReadOnlyList<WheelSlot> WheelSlots()
    {
        int weapon = Weapon;
        return [.. Order.Select((w, direction) => new WheelSlot(direction, [], Owns(w), w == weapon, Weapon: w))];
    }

    /// <summary>The middle of Mega Man in the game's picture (as the player sees it: the rotated game's is 220 × 176),
    /// and that picture's size.</summary>
    public (int X, int Y, int Across, int Down) MegaMan()
    {
        uint applet = _runtime.Applet;
        int across = Mem.Read16(applet + ScreenAcross), down = Mem.Read16(applet + ScreenDown);
        long x = Read64(applet + PlaceX) - Read64(applet + CameraX) >> 8, y = Read64(applet + PlaceY) - Read64(applet + CameraY) >> 8;
        return ((int)x + (int)Mem.Read32(applet + DrawnWidth) / 2, down - (int)y - (int)Mem.Read32(applet + DrawnHeight) / 2, across, down);
    }

    long Read64(uint address) => (long)((ulong)Mem.Read32(address + 4) << 32 | Mem.Read32(address));

    /// <summary>The picture the play shows for <paramref name="weapon"/> beside its gauge, 0xAARRGGBB a pixel row by row,
    /// <see cref="PictureSize"/> wide and tall, its see-through pixels alpha 0; null while its sheet is not loaded.</summary>
    public uint[]? Picture(int weapon)
    {
        var mem = Mem;
        uint sheet = mem.Read32(mem.Read32(_runtime.Applet + Pictures) + 4 * WeaponSheet);
        uint bitmap = sheet == 0 ? 0 : mem.Read32(sheet + 4);
        if (bitmap == 0) return null;
        uint rectangle = BrewModule.Base + Rectangles + 8u * Rectangle[weapon];
        int left = mem.Read16(rectangle), top = mem.Read16(rectangle + 2);
        int width = mem.Read16(bitmap + BrewDib.Width), height = mem.Read16(bitmap + BrewDib.Height);
        uint clear = mem.Read32(bitmap + BrewDib.Transparent);
        var argb = new uint[PictureSize * PictureSize];
        for (int y = 0; y < PictureSize && top + y < height; y++)
            for (int x = 0; x < PictureSize && left + x < width; x++)
            {
                uint value = BrewDib.Pixel(mem, bitmap, left + x, top + y);
                if (value == clear) continue;
                // an RGBVAL holds red at bits 8-15, green at 16-23, blue at 24-31
                uint rgb = BrewDib.Rgb(BrewDib.NativeOf(mem, bitmap, value));
                argb[y * PictureSize + x] = 0xFF000000 | (rgb >> 8 & 0xFF) << 16 | (rgb >> 16 & 0xFF) << 8 | rgb >> 24;
            }
        return argb;
    }
}
