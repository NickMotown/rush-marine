namespace Core.Sim;

/// <summary>
/// A sim that reads Circle (a pad's right face button, C on a keyboard) as <see cref="Buttons.Circle"/>:
/// Bass's dash in every host (decision 2026-11-21-characters-bass-dash-on-circle). The shell sets
/// the bit only while <see cref="ReadsCircle"/> holds, so no other run records it.
/// </summary>
public interface ICircleButton
{
    /// <summary>Whether this run reads Circle now (played as Bass).</summary>
    bool ReadsCircle { get; }
}
