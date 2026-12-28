namespace Core.Sim;

/// <summary>
/// A sim whose original game has a right-stick weapon circle of its own (the X8 demake's <c>HotSwap</c>), which its
/// own code draws and picks from: the shell writes into <see cref="Buttons.WheelField"/>, on every tick they are held, the
/// right stick's direction and R3 (<see cref="WeaponWheel.HeldBits"/>), never our wheel's one-tick choice, and the game reads
/// them as its own stick. Read whatever the Lab's "Weapon wheel" says, as a game's own weapon keys are
/// (<see cref="IOwnWeaponKeys"/>, docs/decisions/2026-11-17-input-own-weapon-keys-ungated.md): the option adds our wheel to
/// games lacking one. Rush Marine reads the same field: its options are its own, never the Lab's, so its sim holds
/// our wheel itself (<see cref="WeaponWheel.ReadHeld"/>) and its part draws it. The session keeps the field for such a sim (<see cref="GameSession.Step"/>).
/// </summary>
public interface IOwnWeaponWheel
{
}
