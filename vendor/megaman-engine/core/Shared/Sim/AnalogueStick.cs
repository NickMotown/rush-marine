namespace Core.Sim;

/// <summary>
/// The left stick's tilt in a tick's mask, so a replay holds it: <see cref="Buttons.StickField"/>,
/// <see cref="Full"/> steps each way on each axis, right and down positive. The field is laid out as a d-pad with a
/// strength: the axis tilted most holds the tilt's step, the other its share of it, so the stick pushed fully along a
/// diagonal is both directions at full strength, as the d-pad's diagonal is. The dead zone, the steps and the rounding:
/// docs/registers/invented-values.md, IV-game-analogue-stick. Shell input only: the simulation reads the steps.
/// </summary>
public static class AnalogueStick
{
    /// <summary>The steps of a full tilt: the most four bits hold.</summary>
    public const int Full = 15;

    /// <summary>The tilt, 0 to 1, under which the stick is at rest: XInput's
    /// <c>XINPUT_GAMEPAD_LEFT_THUMB_DEADZONE</c>, 7849 of 32767.</summary>
    public const float DeadZone = 7849f / 32767f;

    const int ShiftX = 20, ShiftY = 25;
    const uint Negative = 0x10;

    /// <summary>The field of a stick at (<paramref name="x"/>, <paramref name="y"/>), each axis -1 to 1, y down as the pad
    /// reports it: none in the dead zone; past it the tilt's step, 1 at the dead zone's edge to <see cref="Full"/> just
    /// before the rim (rounded up), on the axis tilted most, and its share, rounded to the nearest, on the other.</summary>
    public static uint Bits(float x, float y)
    {
        float tilt = MathF.Sqrt(x * x + y * y);
        if (tilt <= DeadZone) return 0;
        int step = Math.Clamp((int)MathF.Ceiling((tilt - DeadZone) / (1 - DeadZone) * Full), 1, Full);
        float most = Math.Max(Math.Abs(x), Math.Abs(y));
        return Steps(Share(x, most, step), Share(y, most, step));
    }

    static int Share(float axis, float most, int step) => (int)MathF.Round(axis / most * step, MidpointRounding.AwayFromZero);

    /// <summary>The field holding <paramref name="x"/> and <paramref name="y"/> steps, each -<see cref="Full"/> to
    /// <see cref="Full"/>.</summary>
    public static uint Steps(int x, int y) => Axis(x) << ShiftX | Axis(y) << ShiftY;

    static uint Axis(int steps)
    {
        if (steps is < -Full or > Full) throw new ArgumentOutOfRangeException(nameof(steps), steps, $"a stick's axis is {-Full} to {Full} steps");
        return steps < 0 ? (uint)-steps | Negative : (uint)steps;
    }

    /// <summary>The steps <paramref name="mask"/> holds, right and down positive; (0, 0): the stick at rest.</summary>
    public static (int X, int Y) Read(uint mask) => (StepsOf(mask >> ShiftX), StepsOf(mask >> ShiftY));

    static int StepsOf(uint field)
    {
        int steps = (int)(field & Full);
        return (field & Negative) != 0 ? -steps : steps;
    }
}
