namespace Core.Sim;

/// <summary>
/// A sim that reads the left stick's tilt (Rush Marine's submarine), as
/// <see cref="Buttons.StickField"/> (<see cref="AnalogueStick"/>), beside the four directions the stick also holds past
/// its half travel. The shell sets the field for such a sim only (<c>InputActions.StickTilt</c>); the session keeps it.
/// </summary>
public interface IAnalogueStick
{
}
