namespace Core.Sim;

/// <summary>
/// The deterministic game: no Godot, no wall clock, no unseeded randomness
/// (code.md "Determinism"). The same input masks from the same start state
/// give the same states, tick for tick, on every machine — which is what makes
/// replays, bots and bug reports exact.
/// </summary>
public interface ISimulation
{
    /// <summary>A stable name, recorded in replays so one is never played against another sim.</summary>
    string Name { get; }

    /// <summary>Advance exactly one tick with this tick's input mask (bits: <see cref="Buttons"/>).</summary>
    void Step(uint input);

    /// <summary>A hash of the full state: equal hashes ⇔ equal states, for replay checks.</summary>
    ulong StateHash();

    /// <summary>
    /// The layout of <see cref="StateHash"/>: bumped whenever the fields it covers change. A replay records it, and
    /// one recorded under another layout skips the hash checks instead of reporting a divergence at every one.
    /// </summary>
    int HashFormat { get; }

    /// <summary>The full state as a JSON-serializable object, for bug reports and tools.</summary>
    object Snapshot();
}

/// <summary>Input bits of a tick's mask. The game maps InputMap actions onto these; bots set them directly.</summary>
[Flags]
public enum Buttons : uint
{
    None = 0,
    Left = 1 << 0,
    Right = 1 << 1,
    Up = 1 << 2,
    Down = 1 << 3,
    A = 1 << 4,
    B = 1 << 5,
    Start = 1 << 6,
    Select = 1 << 7,

    /// <summary>L1 while the Lab's General "Weapon switch" is on (<c>Controls.ReadMask</c>), or in a game with
    /// weapon keys of its own (<see cref="IOwnWeaponKeys"/>): the previous weapon.
    /// The same bit as <c>Core.Input.EmuPad.L</c>, the same button. Bits 8 and 9 stay the emulated pad's East and
    /// North (and RM7FC's test-only keyboard keys).</summary>
    WeaponPrevious = 1 << 10,

    /// <summary>R1 while the Lab's General "Weapon switch" is on: the next weapon; <c>EmuPad.R</c>'s bit.</summary>
    WeaponNext = 1 << 11,

    /// <summary>Circle (a pad's right face button, C on a keyboard) in a sim that reads it (<see cref="ICircleButton"/>,
    /// ): Bass's dash, in every host. The emulated pad's East bit (<c>EmuPad.East</c>), the same button.</summary>
    Circle = 1 << 8,

    /// <summary>Both weapon-switch bits: a sim that does not read them strips them before they reach its state.</summary>
    WeaponSwitch = WeaponPrevious | WeaponNext,

    /// <summary>Bits 12-15 and 18: the weapon wheel's choice (<see cref="WeaponWheel"/>), one tick on the stick's
    /// release or R3's press: 0 none, 1-8 the square in direction 0-7, 9 the buster, 10-21 the squares off the eight
    /// directions (<see cref="IWeaponWheel.OffWheelSlots"/>; bit 18 the value's fifth bit, <see cref="WheelHigh"/>).
    /// Only a sim with <see cref="IWeaponWheel"/> reads them, or, as the stick and R3 held every tick, one with a circle of
    /// its own (<see cref="IOwnWeaponWheel"/>, <see cref="WeaponWheel.HeldBits"/>); the session strips them for every other.</summary>
    WheelField = 0xf << 12 | WheelHigh,

    /// <summary>Bit 18: the wheel field's fifth bit, which a replay recorded before it never sets.</summary>
    WheelHigh = 1 << 18,

    /// <summary>Set on every tick while the Lab's General "Buster button" is on (<c>Controls.ReadMask</c>), in a
    /// sim that reads it (<see cref="IBusterButton"/>): B (Square) fires the buster whatever weapon is equipped, and
    /// <see cref="Triangle"/> the equipped weapon. The session strips it for every other sim.</summary>
    BusterButton = 1 << 16,

    /// <summary>Triangle (a pad's top face button, S on a keyboard) while <see cref="BusterButton"/> is on: the
    /// equipped weapon's fire.</summary>
    Triangle = 1 << 17,

    /// <summary>Both buster-button bits.</summary>
    BusterButtonField = BusterButton | Triangle,

    /// <summary>L2 held (a pad's left trigger, D on a keyboard) in a run whose guest character reads it
    /// (<see cref="IOwnButtons"/>, Doc Robot's form wheel); no other run's mask carries it.</summary>
    L2 = 1 << 19,

    /// <summary>Bits 20-29: the left stick's tilt (<see cref="AnalogueStick"/>), on every tick it is
    /// past its dead zone and no direction is held on the d-pad or the keyboard: across, then down, four bits of
    /// steps and a sign each. Only a sim with <see cref="IAnalogueStick"/> reads them; the session strips them for every
    /// other.</summary>
    StickField = 0x3ff << 20,
}

/// <summary>FNV-1a, 64-bit: a fixed, documented state hash (never GetHashCode, which is per-process).</summary>
public struct StateHasher
{
    const ulong Prime = 1099511628211UL;
    ulong _h;
    public StateHasher() => _h = 14695981039346656037UL;
    /// <summary>The value's 8 bytes, lowest first (written out, a loop with shifts cost every game's hash the most
    /// in the unoptimised build).</summary>
    public StateHasher Add(long value)
    {
        ulong h = _h;
        h = (h ^ (byte)value) * Prime;
        h = (h ^ (byte)(value >> 8)) * Prime;
        h = (h ^ (byte)(value >> 16)) * Prime;
        h = (h ^ (byte)(value >> 24)) * Prime;
        h = (h ^ (byte)(value >> 32)) * Prime;
        h = (h ^ (byte)(value >> 40)) * Prime;
        h = (h ^ (byte)(value >> 48)) * Prime;
        h = (h ^ (byte)(value >> 56)) * Prime;
        _h = h;
        return this;
    }

    /// <summary><paramref name="bytes"/> as big-endian 64-bit words, each an <see cref="Add"/> in turn (a Wii page,
    /// <c>WiiMemory.Hash</c>): word <c>g</c>'s bytes from its last to its first. The length is a multiple of 8.</summary>
    public void AddBigEndianWords(byte[] bytes)
    {
        if ((bytes.Length & 7) != 0) throw new ArgumentException($"{bytes.Length} bytes are no whole 64-bit words", nameof(bytes));
        ulong h = _h;
        for (int g = 0; g < bytes.Length; g += 8)
        {
            h = (h ^ bytes[g + 7]) * Prime;
            h = (h ^ bytes[g + 6]) * Prime;
            h = (h ^ bytes[g + 5]) * Prime;
            h = (h ^ bytes[g + 4]) * Prime;
            h = (h ^ bytes[g + 3]) * Prime;
            h = (h ^ bytes[g + 2]) * Prime;
            h = (h ^ bytes[g + 1]) * Prime;
            h = (h ^ bytes[g]) * Prime;
        }
        _h = h;
    }
    public readonly ulong Value => _h;
}
