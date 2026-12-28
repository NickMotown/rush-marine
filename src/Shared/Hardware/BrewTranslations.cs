using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The module's routines translated to C#, in the CPU's table of routines, a cell a word from
/// the module's base: the two divides, the screen fade, the word search. Each is installed only over the bytes it was
/// translated from.
/// </summary>
public static class BrewTranslations
{
    /// <summary>Gives a module's CPU its table; no table when no routine is the one translated.</summary>
    public static void Install(ArmCpu cpu, byte[] image, uint imageBase)
    {
        var routines = new Func<ArmCpu, bool>?[(Math.Max(BrewFade.Entry, BrewFind.Entry) >> 2) + 1];
        bool divides = BrewDivide.Install(routines, image);
        bool fade = BrewFade.Install(routines, image, imageBase, divides);
        bool find = BrewFind.Install(routines, image);
        if (!divides && !fade && !find) return;
        cpu.RoutinesBase = imageBase;
        cpu.Routines = routines;
    }
}
