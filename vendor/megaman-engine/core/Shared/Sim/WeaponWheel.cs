namespace Core.Sim;

/// <summary>
/// One stick's weapon wheel (the Lab's General "Weapon wheel", off by default;
/// docs/decisions/2026-11-19-input-weapon-wheel.md; the right stick's, and the left stick's since an earlier change,
/// <c>Core.Select.StickWheels</c>): pushing the stick past <see cref="Engage"/> opens the wheel and
/// highlights the square in its direction; letting it back under <see cref="Release"/> chooses that square, as one tick of
/// <see cref="Buttons.WheelField"/> in the mask (so a replay reproduces the choice); R3 chooses the buster. Eight
/// sectors of 45° centred on the directions, found by comparisons, not trigonometry. Shell input only: the
/// simulation reads the bits.
/// </summary>
public sealed class WeaponWheel
{
    /// <summary>Stick magnitudes (0-1): the wheel opens at <see cref="Engage"/>, and closes under <see cref="Release"/>; between
    /// the two the highlight stays where it was (a stick springing back passes through every direction).
    /// docs/features/mix/invented-values.md IV-weapon-wheel-thresholds.</summary>
    public const float Engage = 0.5f, Release = 0.25f;

    // tan(22.5°) = √2 − 1: a sector edge on the axes' side is where |small| = 0.4142 · |large|
    const float EdgeTan = 0.41421356f;

    /// <summary>Where <see cref="Buttons.WheelField"/> starts in the mask.</summary>
    public const int Shift = 12;

    /// <summary>The field's value for the buster (R3); 1-8 are the directions plus one.</summary>
    public const int BusterValue = 9;

    /// <summary>What <see cref="Chosen"/> gives for the buster.</summary>
    public const int BusterChoice = BusterValue - 1;

    bool _open, _clicked;
    int _direction = -1;

    /// <summary>Whether the stick holds the wheel open.</summary>
    public bool Open => _open;

    /// <summary>The highlighted direction 0-7 while open (-1: none, or the square is not owned).</summary>
    public int Highlight { get; private set; } = -1;

    /// <summary>How many choices this wheel has sent (the buster's included), and the last one (<see cref="Chosen(uint)"/>'s
    /// numbers; -1 before any): the overlay plays the demake circle's flash on a new one. Drawing data only.</summary>
    public int Picks { get; private set; }

    /// <inheritdoc cref="Picks"/>
    public int LastPick { get; private set; } = -1;

    /// <summary>The direction 0-7 of a stick position (y down, as the pad reports it): 0 up, 1 up-right, 2 right … 7 up-left.</summary>
    public static int Sector(float x, float y)
    {
        float ax = Math.Abs(x), ay = Math.Abs(y);
        if (ay <= EdgeTan * ax) return x > 0 ? 2 : 6;
        if (ax <= EdgeTan * ay) return y < 0 ? 0 : 4;
        return (x > 0, y < 0) switch { (true, true) => 1, (true, false) => 3, (false, false) => 5, _ => 7 };
    }

    /// <summary>The direction 0-7 of a square on the 3 × 3 grid, column and row −1 to 1 (row −1 the top); null for the
    /// centre.</summary>
    public static int? DirectionOf(int col, int row) => (col, row) switch
    {
        (0, -1) => 0,
        (1, -1) => 1,
        (1, 0) => 2,
        (1, 1) => 3,
        (0, 1) => 4,
        (-1, 1) => 5,
        (-1, 0) => 6,
        (-1, -1) => 7,
        _ => null,
    };

    /// <summary>The stick pushed fully toward <paramref name="direction"/> (0-7, y down): <see cref="Sector"/>'s
    /// inverse, and the direction's column and row on the 3 × 3 grid (<see cref="DirectionOf"/>'s).</summary>
    public static (int X, int Y) StickOf(int direction) => direction switch
    {
        0 => (0, -1),
        1 => (1, -1),
        2 => (1, 0),
        3 => (1, 1),
        4 => (0, 1),
        5 => (-1, 1),
        6 => (-1, 0),
        7 => (-1, -1),
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "a wheel direction is 0-7"),
    };

    /// <summary>The first choice off the eight directions: a square of <see cref="IWeaponWheel.OffWheelSlots"/>,
    /// <see cref="FirstOffWheel"/> to <see cref="LastOffWheel"/>.</summary>
    public const int FirstOffWheel = BusterChoice + 1;

    /// <summary>The last choice off the wheel (its field value 21: four bits and <see cref="Buttons.WheelHigh"/>): twelve
    /// squares off the wheel, as many as a host whose utilities take no guest lists at most: RM7FC's four utility
    /// entries and the eight guests a loadout's sixteen slots leave past its eight directions (MM1 nine past its seven).</summary>
    public const int LastOffWheel = FirstOffWheel + 11;

    /// <summary>The mask's field value choosing <paramref name="direction"/>: 0-7 a direction, <see cref="BusterChoice"/>
    /// the buster, <see cref="FirstOffWheel"/>-<see cref="LastOffWheel"/> a square off the wheel.</summary>
    public static uint Bits(int direction)
    {
        if (direction is < 0 or > LastOffWheel) throw new ArgumentOutOfRangeException(nameof(direction), direction, $"a wheel choice is 0-{LastOffWheel}");
        var value = (uint)(direction + 1);
        return (value & 0xf) << Shift | ((value & 0x10) != 0 ? (uint)Buttons.WheelHigh : 0);
    }

    /// <summary>The field for a game with a circle of its own (<see cref="IOwnWeaponWheel"/>, the X8 demake): what the right
    /// stick and R3 hold this tick, on every tick they hold it: R3 held the buster's value, else the stick's sector once it is
    /// pushed past <see cref="Engage"/> (IV-weapon-wheel-thresholds), else nothing. <see cref="Chosen(uint)"/> reads it.</summary>
    public static uint HeldBits(float x, float y, bool buster) =>
        buster ? (uint)BusterValue << Shift : x * x + y * y >= Engage * Engage ? Bits(Sector(x, y)) : 0u;

    /// <summary>The wheel's choice in <paramref name="mask"/>: 0-7 a direction, <see cref="BusterChoice"/> the buster,
    /// <see cref="FirstOffWheel"/> and up a square off the wheel, -1 none.</summary>
    public static int Chosen(uint mask) =>
        (int)((mask >> Shift & 0xf) | ((mask & (uint)Buttons.WheelHigh) != 0 ? 0x10u : 0)) - 1;

    /// <summary>The choice of a sim whose shoulders switch weapons (MM1-MM6): <see cref="Chosen(uint)"/>, or the buster
    /// while L1 and R1 are both held, as R3 does it — on the read one of them is newly pressed
    /// (<paramref name="shouldersPressed"/>, mask bits), and on every read after while the weapon held is not the buster
    /// (<paramref name="onBuster"/>): a shoulder pressed a frame before the other has stepped once and started a change
    /// the game may guard for a few frames, and the held chord then lands on the buster once the guard lets it
    /// (docs/decisions/2026-11-17-input-weapon-switch-shoulders.md).</summary>
    public static int Chosen(uint mask, uint shouldersPressed, bool onBuster) =>
        (mask & (uint)Buttons.WeaponSwitch) == (uint)Buttons.WeaponSwitch
        && ((shouldersPressed & (uint)Buttons.WeaponSwitch) != 0 || !onBuster) ? BusterChoice : Chosen(mask);

    /// <summary>The field of a mask for this read: the stick at (<paramref name="x"/>, <paramref name="y"/>) and R3
    /// <paramref name="buster"/> held, <paramref name="on"/> the Lab's option and the game's having a wheel,
    /// <paramref name="owned"/> by direction (an unowned square is never highlighted nor chosen). Called once a frame.
    /// <paramref name="onReach"/>: the X8 demake's circle's timing (<see cref="IWeaponWheel.DemakeCircle"/>; its
    /// <c>HotSwap._on_cursor_area_entered</c>): an owned square is chosen on the read the stick reaches its sector past
    /// <see cref="Engage"/>, each new sector on the way too (a stick swept past a neighbour picks it, as the demake's cursor
    /// touching its icon), and letting the stick go chooses nothing; still one tick of the field.</summary>
    public uint Read(bool on, float x, float y, bool buster, Func<int, bool> owned, bool onReach = false)
    {
        var bits = ReadField(on, x, y, buster, owned, onReach);
        if (bits != 0)
        {
            Picks++;
            LastPick = Chosen(bits);
        }
        return bits;
    }

    /// <summary>This wheel read inside a sim (<see cref="IOwnWeaponWheel"/>, Rush Marine's) from what the stick and
    /// R3 hold this tick in <paramref name="mask"/> (<see cref="HeldBits"/>): the same opening, highlight and choice on
    /// the release as <see cref="Read"/>, the stick let go where the field leaves it (under <see cref="Engage"/>). The
    /// sim hashes <see cref="StateBits"/>.</summary>
    public uint ReadHeld(bool on, uint mask, Func<int, bool> owned)
    {
        var held = Chosen(mask);
        var (x, y) = held is >= 0 and < BusterChoice ? StickOf(held) : (0, 0);
        return Read(on, x, y, held == BusterChoice, owned);
    }

    /// <summary>All the wheel remembers from one read to the next, for the state hash of a sim that reads it itself
    /// (<see cref="ReadHeld"/>).</summary>
    public int StateBits => (_open ? 1 : 0) | (_clicked ? 2 : 0) | _direction + 1 << 2;

    uint ReadField(bool on, float x, float y, bool buster, Func<int, bool> owned, bool onReach)
    {
        if (!on) { _open = _clicked = false; _direction = Highlight = -1; return 0; }
        var press = buster && !_clicked;
        _clicked = buster;
        var magnitude = MathF.Sqrt(x * x + y * y);
        uint bits = 0;
        if (press) bits = (uint)BusterValue << Shift;
        if (magnitude >= Engage)
        {
            _open = true;
            var sector = Sector(x, y);
            if (onReach && bits == 0 && sector != _direction && owned(sector)) bits = Bits(sector);
            _direction = sector;
        }
        else if (_open && magnitude < Release)
        {
            _open = false;
            if (!onReach && bits == 0 && _direction >= 0 && owned(_direction)) bits = Bits(_direction);
            _direction = -1;
        }
        Highlight = _open && _direction >= 0 && owned(_direction) ? _direction : -1;
        return bits;
    }
}
