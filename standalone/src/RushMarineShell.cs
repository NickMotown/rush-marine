using Core.Audio;
using Core.Games.ClassicBrew;
using Core.Sim;
using Godot;

namespace Game;

/// <summary>
/// The root of mme-classic-brew's own app: Mega Man: Rush Marine played
/// alone, from its start as the phone starts it, its run built by the same entry as in megaman-engine's main app
/// (<see cref="RushMarineRun"/>). One tick a drawn frame: the pad read, the applet stepped, its music and its picture
/// (<see cref="AppScreen"/>). No picture filter, no run log and no replay, which are the main app's: an error is told on
/// the console, and one that stops the game in a dialog too. The applet is told to stop when the app closes, as the
/// phone does (its save written). It opens full screen, or in a window with <c>--windowed</c>. Its arguments: <see cref="AppArguments"/>. The pack is <c>--pack &lt;dir&gt;</c>, else
/// <c>user://packs/rushmarine</c> of this app's own user folder (<c>mme-classic-brew</c>, never the main app's), which the
/// installer (install.cmd) makes; with none there the player is told in plain words to run it. The applet's save is the
/// user folder's <c>saves/rushmarine/</c>.
/// </summary>
public partial class RushMarineShell : Node
{
    const string Title = "Mega Man: Rush Marine";

    /// <summary>What a player who started the app before installing the game reads.</summary>
    const string NotInstalled = "Mega Man: Rush Marine is not installed yet.\n\nClose this window and run install.cmd, in this app's folder. "
        + "It asks for the folder of your copy of the game (the one holding mmassault.mod) and sets everything up.";

    AppArguments _arguments = new();
    RushMarineRun? _run;
    readonly ShotFrameWait _shot = new(() => null);   // --shot: the wait for its tick's frame
    FrameTicks? _clock;
    SoundStream? _sound;
    ISampleSource? _samples;
    bool _headless, _quitting, _stopped;

    static Core.Log.Logger Log => Core.Log.Log.For(RushMarineGame.Game);

    public override void _Ready()
    {
        // the kit's logger with no file behind it, in both builds: errors and warnings on the console, nothing else
        Core.Log.Log.Hub.MinLevel = Core.Log.Level.Warn;
        Core.Log.Log.Hub.Configure(null, (level, line) =>
        {
            if (level == Core.Log.Level.Error) GD.PushError(line);
            else GD.PushWarning(line);
        });
        _headless = DisplayServer.GetName() == "headless";
        try
        {
            _arguments = AppArguments.Parse(OS.GetCmdlineUserArgs());
            if (_headless && _arguments.Shot is not null) throw new ArgumentException("--shot needs a window: a headless run draws nothing");
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
        {
            GD.PushError($"{RushMarineGame.Game}: {e.Message}. Usage: {AppArguments.Usage}");
            Quit("usage", 2);
            return;
        }
        try
        {
            AppPad.Install();
            var run = _run = Build();
            var screen = new AppScreen { Name = "Screen" };
            // wide enough for the widest FULL SCREEN
            screen.Open(run.View, Core.Display.CrtFit.FrameWidth + RushMarineGame.FrameExtra(RushMarineGame.WidestWidth));
            screen.Fill(RushMarineGame.Picture);
            run.View.Fitted = screen.Fill;   // the options' ORIENTATION and FULL SCREEN
            AddChild(screen);
            StartSound(run);
            // last, so that a start that fails tells it from the window, no full screen over its dialog
            if (FullScreen)
            {
                // borderless (never ExclusiveFullscreen), the mouse hidden: as megaman-engine's main app
                DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
                Input.MouseMode = Input.MouseModeEnum.Hidden;
            }
        }
        catch (Exception e)
        {
            Log.Error("rushmarine:start_failed", e);
            Tell(e is NoPackException ? NotInstalled : $"The game could not start:\n\n{e.Message}");
            Quit("start-failed", 1);
            return;
        }
        bool vsync = !_headless && DisplayServer.WindowGetVsyncMode() != DisplayServer.VSyncMode.Disabled;
        double refreshHz = _headless ? FrameTicks.TicksPerSecond : DisplayServer.ScreenGetRefreshRate();
        _clock = new FrameTicks(_headless || FrameTicks.Locks(refreshHz, vsync), guarded: !_headless);
    }

    bool FullScreen => !_headless && _arguments.FullScreen;

    // the run, from the pack: a player's starts on the FULL SCREEN, as wide as the window's shape gives, at the player's
    // speed, its sound on unasked. Full screen, that shape is the monitor's: the window takes it
    // after this, on macOS only once its animation is over
    RushMarineRun Build()
    {
        string pack = _arguments.Pack ?? ProjectSettings.GlobalizePath($"user://packs/{RushMarineGame.Game}");
        if (!File.Exists(Path.Combine(pack, "manifest.json"))) throw new NoPackException(pack);
        var window = FullScreen ? DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen()) : DisplayServer.WindowGetSize();
        ushort full = RushMarineGame.WideWidth(window.X, window.Y);
        return RushMarineRun.Start(pack, ProjectSettings.GlobalizePath($"user://saves/{RushMarineGame.Game}"), replay: false, recordedSave: null, Log,
            "run install.cmd again (Windows), or scripts/fetch-soundbank.sh then scripts/extract.sh <your game's folder> --soundbank <the bank>",
            full, RushMarineGame.PlayerSpeed, full, RushMarineSim.DamageFactors[0], deathOnTouch: false, soundOn: true);
    }

    // the speakers unless headless or --mute, a WAV file with --wav (headless too); silent with no sound bank in the pack
    void StartSound(RushMarineRun run)
    {
        bool live = !_headless && !_arguments.Mute;
        if (run.Bank is null || (!live && _arguments.Wav is null)) return;
        _samples = run.Music() ?? throw new InvalidOperationException("the run's sound bank is gone");
        _sound = new SoundStream(this, Core.Log.Log.For("audio"), _samples.SampleRate, live, _arguments.Wav ?? "", GodotNames.Of("Master"));
    }

    public override void _Process(double delta)
    {
        if (_run is not { } run || _clock is null || _quitting) return;
        // --shot holds the run at its tick until that tick's frame is saved
        if (_shot.Waiting)
        {
            if (_shot.Check(Log, _arguments.Shot?.Path)) Quit("shot-failed", 1);
            return;
        }
        bool scripted = _arguments.Ticks is not null;
        if (!scripted && AppPad.Leaves)
        {
            Quit("player", 0);
            return;
        }
        if (_clock.Steps(delta) == 0) return;
        try { run.Sim.Step(scripted ? 0 : AppPad.Mask(run.Sim)); }
        catch (Exception e)
        {
            Log.Error("rushmarine:stopped", e, new { tick = run.Sim.Ticks });
            Tell($"The game stopped:\n\n{e.Message}");
            Quit("stopped", 1);
            return;
        }
        if (_sound is not null && _samples is not null)
        {
            float[] left = _sound.Samples(_samples, out float[]? right);
            _sound.Output(left, right);
            _sound.CountTick();
        }
        run.View.ShowTick(run.Sim);
        if (_arguments.Shot is { } shot && run.Sim.Ticks == shot.Tick) Shoot(run, shot.Path);
        else QuitAtEnd(run);
    }

    void QuitAtEnd(RushMarineRun run)
    {
        // the game closed itself (its back key on the title, its EXIT): so does the app
        if (run.Sim.Closed) Quit("game-closed", 0);
        else if (_arguments.Ticks is { } limit && run.Sim.Ticks >= limit) Quit("ticks", 0);
    }

    // the window's picture once this tick's frame is drawn; the run then goes on
    async void Shoot(RushMarineRun run, string path)
    {
        _shot.Begin();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_shot.Done() is null) return;   // the deadline already failed the run
        using var picture = GetViewport().GetTexture().GetImage();
        var error = picture.SavePng(path);
        if (error != Error.Ok)
        {
            Log.Error("shot:failed", new { path, error = error.ToString() });
            Quit("shot-failed", 1);
            return;
        }
        GD.Print(System.Text.Json.JsonSerializer.Serialize(new { evt = "standalone:shot", path, tick = run.Sim.Ticks, size = $"{picture.GetWidth()}x{picture.GetHeight()}" }));
        QuitAtEnd(run);
    }

    // a dialog for a player at the window; a script reads the console
    void Tell(string message)
    {
        if (_headless || _arguments.Ticks is not null || _arguments.Pack is not null) return;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        OS.Alert(message, Title);
    }

    void Quit(string why, int code)
    {
        if (_quitting) return;
        _quitting = true;
        // a scripted run's last line, what its script judges it by (megaman-engine's scripts/gate/standalone.sh)
        if (_arguments.Ticks is not null)
            GD.Print(System.Text.Json.JsonSerializer.Serialize(new { evt = "standalone:quit", why, code, tick = _run?.Sim.Ticks ?? 0, build = _arguments.Build }));
        GetTree().Quit(code);
    }

    // the applet told to stop as the phone closes it (RushMarineSim.Stop: the game writes its save), once, as the app
    // closes: after Esc, the window's close, a run's tick limit or the game's own close (already told then)
    public override void _ExitTree()
    {
        if (_stopped) return;
        _stopped = true;
        _sound?.Finish();
        _run?.Sim.Stop();
    }

    sealed class NoPackException(string pack) : Exception(
        $"no {RushMarineGame.Game} pack at {pack}: run install.cmd (Windows), or scripts/extract.sh <your game's folder>, or give --pack <dir>");
}
