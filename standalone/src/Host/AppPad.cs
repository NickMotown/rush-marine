using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// The pad and the keys as a tick's mask, the ones the game reads in megaman-engine's main app:
/// the eight buttons, Triangle (S on a keyboard) and Circle (C), the right stick and R3 for the weapon wheel, the left
/// stick's tilt.
/// </summary>
public static class AppPad
{
    const string Triangle = "pad_north", Circle = "pad_east";

    public static void Install() => InputActions.InstallAlone((Triangle, Key.S, JoyButton.Y), (Circle, Key.C, JoyButton.B));

    /// <summary>Esc: the app closes.</summary>
    public static bool Leaves => InputActions.Held(InputActions.ToSelect);

    /// <summary>What is held now, for <paramref name="sim"/>.</summary>
    public static uint Mask(ISimulation sim)
    {
        uint mask = InputActions.HeldButtons() | InputActions.StickTilt(sim);
        if (InputActions.Held(Triangle)) mask |= (uint)Buttons.Triangle;
        if (sim is ICircleButton { ReadsCircle: true } && InputActions.Held(Circle)) mask |= (uint)Buttons.Circle;
        var (x, y) = InputActions.RightStick();
        return mask | WeaponWheel.HeldBits(x, y, InputActions.AnyPadHeld(JoyButton.RightStick));
    }
}
