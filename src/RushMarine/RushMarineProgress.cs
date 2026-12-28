using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The save of a run that halts: the game's own save routine 0x183F8 run once more on the
/// applet's memory as the halt left it, so the file is the one EVT_APP_STOP (0x17938-0x1793C) would have written
/// (docs/findings/rushmarine-2026-12.md, "What the save holds"). The routine takes the applet alone (r0), reads its
/// progress and its shell and nothing of the call the halt cut short, and the runtime writes the file only when the
/// routine releases it, its 29 bytes given: a second halt inside it leaves the file as it was. Nothing is saved before
/// the game has read its save: its progress then holds none of the player's.
/// </summary>
public sealed class RushMarineProgress
{
    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    /// <summary>In the game's init, where the read of the save (0x16674, called at 0x132B4) and, when there was none,
    /// its first write (0x132C4) both lead once done: <c>mov r2, #0</c>, r4 the applet. The init's failures before it
    /// leave by 0x1309C and never come here.</summary>
    public const uint SaveRead = 0x132D0, SaveReadWord = 0xE3A02000;

    /// <summary>The save routine (r0 the applet; 1 when the file was written, else 0), and EVT_APP_STOP's call of
    /// it.</summary>
    public const uint Save = 0x183F8, SaveWord = 0xE92D41FC, StopSaves = 0x1793C, StopSavesWord = 0xEB0002AD;

    readonly BrewRuntime _runtime;
    // the applet whose save was read; 0 until then
    uint _applet;

    /// <summary>Whether the game's code is the one these were read in: without them a halt saves nothing.</summary>
    public bool Installed { get; }

    public RushMarineProgress(BrewRuntime runtime)
    {
        _runtime = runtime;
        var cpu = runtime.Module.Cpu;
        uint read = cpu.Mem.Read32(BrewModule.Base + SaveRead), save = cpu.Mem.Read32(BrewModule.Base + Save), stop = cpu.Mem.Read32(BrewModule.Base + StopSaves);
        Installed = read == SaveReadWord && save == SaveWord && stop == StopSavesWord;
        Log.Info("rushmarine:progress", new { installed = Installed, read = $"0x{read:x8}", save = $"0x{save:x8}", stop = $"0x{stop:x8}" });
        if (!Installed) return;
        var routines = cpu.Routines ?? [];
        int cells = (int)(SaveRead >> 2) + 1;
        if (routines.Length < cells) Array.Resize(ref routines, cells);
        // false: the instruction then runs
        routines[SaveRead >> 2] = c => { _applet = c.R[4]; return false; };
        cpu.RoutinesBase = BrewModule.Base;
        cpu.Routines = routines;
    }

    /// <summary>
    /// The save written after a halt, logged either way and never thrown: the halt is what the run reports. The
    /// routine runs from the stack's top, since nothing returns to the frames the halt left (and a halt may have come of a full
    /// stack), and the registers are then put back as the halt left them, for a bug report's snapshot.
    /// </summary>
    public void SaveAtHalt(long tick)
    {
        if (!Installed || _applet == 0)
        {
            Log.Warn("rushmarine:halt_not_saved", new { tick, why = Installed ? "the game had not read its save yet" : "not the code the save was read in" });
            return;
        }
        var cpu = _runtime.Module.Cpu;
        uint[] registers = [.. cpu.R];
        var (n, z, c, v, thumb, instructions) = (cpu.N, cpu.Z, cpu.C, cpu.V, cpu.Thumb, cpu.Instructions);
        try
        {
            cpu.R[ArmCpu.Sp] = BrewModule.StackTop;
            bool written = _runtime.Module.Call(BrewModule.Base + Save, RushMarineGame.MaxInstructions, _applet) != 0;
            if (written) Log.Info("rushmarine:halt_saved", new { tick, file = RushMarineGame.SaveFile, bytes = SavedBytes(), instructions = cpu.Instructions - instructions });
            else Log.Warn("rushmarine:halt_not_saved", new { tick, why = "the game's save routine answered 0: its file did not open or took no byte" });
        }
        catch (Exception e) when (e is BrewCall or BrewRefusal or ArmHalt or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log.Error("rushmarine:halt_save_halt", e, new { tick, halt = e.GetType().Name, message = e.Message, cpu = _runtime.Module.RegistersAndStack() });
        }
        finally
        {
            registers.CopyTo(cpu.R, 0);
            (cpu.N, cpu.Z, cpu.C, cpu.V, cpu.Thumb, cpu.Instructions) = (n, z, c, v, thumb, instructions);
        }
    }

    long SavedBytes() => _runtime.Files is { } files ? new FileInfo(Path.Combine(files.Folder, RushMarineGame.SaveFile)).Length : 0;
}
