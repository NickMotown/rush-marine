using Core.Audio;
using Core.Games.ClassicBrew;

namespace Game;

/// <summary>
/// A Mega Man: Rush Marine run ready to play: the phone game's own code on our runtime
/// (<see cref="RushMarineSim"/>) on the player's files of its pack folder, its screen (<see cref="RushMarineView"/>), the
/// save it started from and the music's sound bank. The one place both apps build a Rush Marine
/// run: the main app (megaman-engine's <c>game/src/Games/ClassicBrew/RushMarineEntry.cs</c>) and this repository's own
/// (<c>standalone/src/RushMarineShell.cs</c>), as mme-dos's <c>DosRun</c> is for its games. The applet's directory is
/// <c>&lt;saves&gt;</c> for a run the player started (the save there is read, base64, into <see cref="SaveStart"/>, which
/// the run's replay header records), <c>&lt;saves&gt;/replay</c> for a replay, which starts from the save its header
/// names and never writes over the player's.
/// </summary>
public sealed class RushMarineRun
{
    /// <summary>The folder a replay's applet directory is, under the player's.</summary>
    public const string ReplayFolder = "replay";

    public RushMarineSim Sim { get; }

    /// <summary>The phone's screen; the caller shows each tick with <see cref="RushMarineView.ShowTick"/>.</summary>
    public RushMarineView View { get; }

    /// <summary>The music's sound bank, read at the run's start (only the presets its songs play); null: the pack has
    /// none, or it is unreadable, and the game plays silent (logged).</summary>
    public BrewSoundBank? Bank { get; }

    /// <summary>The save the run started from, base64, for its replay's header; null: none.</summary>
    public string? SaveStart { get; }

    /// <summary>The game's seven sounds, decoded at the run's start.</summary>
    public IReadOnlyList<float[]> Effects { get; }

    /// <summary>What each of <see cref="Effects"/> is multiplied by over the music (docs/invented-values.md, "The
    /// effects").</summary>
    public const float EffectsGain = 0.5f;

    RushMarineRun(RushMarineSim sim, RushMarineView view, BrewSoundBank? bank, IReadOnlyList<float[]> effects, string? saveStart) =>
        (Sim, View, Bank, Effects, SaveStart) = (sim, view, bank, effects, saveStart);

    /// <summary>The run on the pack folder <paramref name="files"/>, its applet's directory under <paramref name="saves"/>
    /// (above). <paramref name="replay"/>: a replay's run, which starts from <paramref name="recordedSave"/> (its header's
    /// save, base64; null: none). <paramref name="width"/>, <paramref name="speed"/>: the screen the phone tells the game
    /// and its clock's speed in tenths at the start, the phone's own by default, and <paramref name="fullWidth"/>: the width of
    /// the options' FULL SCREEN. <paramref name="damage"/>, <paramref name="deathOnTouch"/>,
    /// <paramref name="soundOn"/>: the damage factor and death on collision at the start, and whether "Enable Sound?" is
    /// answered YES unseen. <paramref name="bankRemedy"/>: what the log tells a player whose pack holds no sound
    /// bank (each app's own command).</summary>
    public static RushMarineRun Start(string files, string saves, bool replay, string? recordedSave, Core.Log.Logger log, string bankRemedy,
        ushort width = RushMarineGame.Width, int speed = 10, ushort fullWidth = RushMarineGame.WidestWidth, int damage = 1,
        bool deathOnTouch = false, bool soundOn = false)
    {
        string dir = replay ? Path.Combine(saves, ReplayFolder) : saves;
        Directory.CreateDirectory(dir);
        string save = Path.Combine(dir, RushMarineGame.SaveFile);
        string? saveStart;
        if (replay)
        {
            // the replay's folder holds the save its header names, or none: the replayed run's own write of it (a
            // file of this folder alone) goes
            saveStart = recordedSave;
            if (saveStart is { } recorded) File.WriteAllBytes(save, Convert.FromBase64String(recorded));
            else if (File.Exists(save))
            {
                log.Info("rushmarine:replay_save_cleared", new { path = save });
                File.Delete(save);
            }
        }
        else saveStart = File.Exists(save) ? Convert.ToBase64String(File.ReadAllBytes(save)) : null;
        log.Info("rushmarine:run", new { files, saves = dir, replay, save = saveStart is null ? 0 : Convert.FromBase64String(saveStart).Length });
        var sim = new RushMarineSim(files, dir, width, RushMarineGame.Height, speed, fullWidth, damage, deathOnTouch, soundOn);
        var effects = BrewEffects.Load(BrewResourceFile.Load(Path.Combine(files, RushMarineGame.BarFile)), RushMarineEvents.Ids);
        return new RushMarineRun(sim, new RushMarineView(), LoadBank(files, log, bankRemedy), effects, saveStart);
    }

    /// <summary>The run's sound, a source for the app's sound output: the game's songs on the sound bank (none without
    /// a bank) and, over them, its seven sounds at the events we read (<see cref="RushMarineEvents"/>).</summary>
    public ISampleSource? Music() =>
        new BrewEffects(Effects, new RushMarineEvents(Sim.Runtime).Read, Bank is { } bank ? new BrewMusic(Sim.Runtime, bank) : null, EffectsGain);

    // the music's sound bank from the pack: the presets the game's songs play, read here, at the run's start
    static BrewSoundBank? LoadBank(string files, Core.Log.Logger log, string remedy)
    {
        string path = Path.Combine(files, RushMarineGame.SoundBankFile);
        if (!File.Exists(path))
        {
            log.Warn("rushmarine:no_sound_bank", new { path, why = "the pack holds no sound bank: the game plays silent", remedy });
            return null;
        }
        try
        {
            var wanted = BrewMusic.Presets(BrewResourceFile.Load(Path.Combine(files, RushMarineGame.BarFile)));
            var bank = BrewSoundBank.Load(path, wanted);
            log.Info("rushmarine:sound_bank", new { path, presets = bank.Presets.Count, sampleBytes = bank.SampleBytes });
            return bank;
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            log.Error("rushmarine:sound_bank_unreadable", e, new { path, why = "the game plays silent", remedy });
            return null;
        }
    }
}
