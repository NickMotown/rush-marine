namespace Core.Sim;

/// <summary>
/// A sim that reads Triangle (a pad's top face button, S on a keyboard) as <see cref="Buttons.Triangle"/> on every tick
/// it is held, as a button of its own game's pad (the SNES games' X,
/// repos/mme-x-snes/docs/decisions/2026-12-06-snes-pad-buttons-in-place.md), not as the Lab's buster button's equipped-weapon fire
/// (<see cref="IBusterButton"/>). The shell sets the bit for such a sim; the session keeps it.
/// </summary>
public interface ITriangleButton
{
}
