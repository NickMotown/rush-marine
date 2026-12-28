using Core.Sim;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The pad as the phone's keys: each button the key the applet reads in its place. The applet
/// reads the four directions, SELECT, CLR and in play AVK_0, which turns auto-fire on and off (its key checks 0x15F68
/// and 0x122B4, the play's 0x227E8 and AVK_0's 0x2287C, the back key's 0x162E0; docs/findings/rushmarine-2026-12.md,
/// "The keys"); which pad button presses which key is ours (docs/invented-values.md, "The run"), and Cross, Square and
/// Triangle have their own meaning in the play (<see cref="PlayMap"/>). Triangle reaches the run
/// only as a game's own button (<see cref="ITriangleButton"/>, which <see cref="RushMarineSim"/> is).
/// </summary>
public static class RushMarinePad
{
    /// <summary>Each button and the phone's key it holds down, <see cref="PlayButtons"/>' outside the play.</summary>
    public static IReadOnlyList<(Buttons Button, ushort Key)> Map { get; } =
    [
        (Buttons.Up, BrewRuntime.AvkUp),
        (Buttons.Down, BrewRuntime.AvkDown),
        (Buttons.Left, BrewRuntime.AvkLeft),
        (Buttons.Right, BrewRuntime.AvkRight),
        // SELECT answers every menu: A and B press it, and Start on every screen but the play, where it presses CLR
        // (Held's startBacks)
        (Buttons.A, BrewRuntime.AvkSelect),
        (Buttons.B, BrewRuntime.AvkSelect),
        (Buttons.Start, BrewRuntime.AvkSelect),
        // CLR, the phone's back key (0x162F0 → 0x17F14)
        (Buttons.Select, BrewRuntime.AvkClr),
    ];

    /// <summary>What Cross and Triangle hold down in the play: AVK_0 flips the auto-fire flag
    /// +0x4AD (0x2288C), SELECT fires the weapon selected (taken at 0x22870). Square presses no key there: it fires the
    /// buster (<see cref="RushMarineWeapons.FireBuster"/>).</summary>
    public static IReadOnlyList<(Buttons Button, ushort Key)> PlayMap { get; } =
    [
        (Buttons.A, BrewRuntime.Avk0),
        (Buttons.Triangle, BrewRuntime.AvkSelect),
    ];

    /// <summary>The buttons whose meaning in the play is its own: Cross, Square and Triangle.</summary>
    public const uint PlayButtons = (uint)(Buttons.A | Buttons.B | Buttons.Triangle);

    /// <summary>The keys the pad presses, each once, lowest code first: bit k of <see cref="Held"/> is key k.</summary>
    public static IReadOnlyList<ushort> Keys { get; } = [.. Map.Concat(PlayMap).Select(m => m.Key).Distinct().Order()];

    /// <summary>The keys <paramref name="input"/> holds down, a bit a key of <see cref="Keys"/>: a key is down while any
    /// of its buttons is. With <paramref name="startBacks"/> Start holds CLR, the phone's pause key in play ("Pause:
    /// CLR", the game's help text), in SELECT's place (docs/invented-values.md, "The run"). With
    /// <paramref name="rotated"/> each direction holds the key that points its way on a phone turned a quarter turn
    /// counter-clockwise (<see cref="Turned"/>). With <paramref name="circleBacks"/> Circle holds CLR, the back key
    /// that leaves a menu (docs/invented-values.md, "The run"); without it Circle holds nothing.
    /// <paramref name="inPlay"/>: those of <see cref="PlayButtons"/> that went down in the play, which hold
    /// <see cref="PlayMap"/>'s keys in place of <see cref="Map"/>'s.</summary>
    public static int Held(uint input, bool startBacks = false, bool rotated = false, bool circleBacks = false, uint inPlay = 0)
    {
        int held = circleBacks && (input & (uint)Buttons.Circle) != 0 ? 1 << IndexOf(BrewRuntime.AvkClr) : 0;
        foreach (var (button, key) in PlayMap)
            if ((input & inPlay & (uint)button) != 0) held |= 1 << IndexOf(key);
        foreach (var (button, key) in Map)
            if ((input & ~(inPlay & PlayButtons) & (uint)button) != 0) held |= 1 << IndexOf(button == Buttons.Start && startBacks ? BrewRuntime.AvkClr : rotated ? Turned(key) : key);
        return held;
    }

    /// <summary>
    /// The key under the holder's thumb for <paramref name="key"/>'s direction once the phone is turned as the rotated
    /// game is held: the game's key checks, rotated, read up as the right key, right as down, down as left and left as
    /// up (0x122CC-0x12304, 0x15F80-0x15FB8: constants 0x123E0-0x123EC), so the pad's Up still moves up the picture.
    /// Another key is itself.
    /// </summary>
    public static ushort Turned(ushort key) => key switch
    {
        BrewRuntime.AvkUp => BrewRuntime.AvkRight,
        BrewRuntime.AvkRight => BrewRuntime.AvkDown,
        BrewRuntime.AvkDown => BrewRuntime.AvkLeft,
        BrewRuntime.AvkLeft => BrewRuntime.AvkUp,
        _ => key,
    };

    static int IndexOf(ushort key)
    {
        for (int k = 0; k < Keys.Count; k++)
            if (Keys[k] == key) return k;
        throw new ArgumentException($"0x{key:x4} is no key of the pad's", nameof(key));
    }
}
