namespace Game;

/// <summary>
/// The own app's command line, the user arguments after "--": <c>--pack &lt;dir&gt;</c>,
/// <c>--ticks &lt;n&gt;</c>, <c>--windowed</c>, <c>--fullscreen</c>, <c>--shot &lt;tick&gt; &lt;file&gt;</c>,
/// <c>--build &lt;stamp&gt;</c>, <c>--mute</c>, <c>--wav &lt;file&gt;</c>. An option it does not know fails loudly (Godot itself ignores unknown flags).
/// </summary>
public sealed record AppArguments
{
    public const string Usage = "-- [--pack DIR] [--ticks N] [--windowed | --fullscreen] [--shot TICK /DIR/FILE.png] [--build STAMP] [--mute] [--wav FILE]";

    /// <summary>The folder of the game's pack; null: the user folder's.</summary>
    public string? Pack { get; init; }

    /// <summary>Quit once this many ticks have run: a run a script drives, which reads no pad and no key.</summary>
    public long? Ticks { get; init; }

    /// <summary>Whether the app opens full screen: what <c>--fullscreen</c> or <c>--windowed</c> asked, else yes for a
    /// player and no for a run a script drives (<see cref="Ticks"/>), as megaman-engine's main app.</summary>
    public bool FullScreen => Asked ?? Ticks is null;

    /// <summary><c>--fullscreen</c>: true; <c>--windowed</c>: false; neither: null.</summary>
    public bool? Asked { get; init; }

    /// <summary>A picture (PNG) of the window as shown at this tick, written to this file; the run then goes on.</summary>
    public (long Tick, string Path)? Shot { get; init; }

    /// <summary>The build stamp a scripted run's last line repeats.</summary>
    public string Build { get; init; } = "";

    /// <summary>No sound from the speakers (a WAV file is still written with <see cref="Wav"/>).</summary>
    public bool Mute { get; init; }

    /// <summary>Also writes the sound to this WAV file (headless too).</summary>
    public string? Wav { get; init; }

    public static AppArguments Parse(IReadOnlyList<string> args)
    {
        var read = new AppArguments();
        for (int i = 0; i < args.Count; i++)
        {
            string name = args[i];
            string Value() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"option '{name}' needs a value");
            read = name switch
            {
                "--pack" => read with { Pack = Value() },
                "--ticks" => read with { Ticks = long.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture) },
                "--windowed" => read with { Asked = false },
                "--fullscreen" => read with { Asked = true },
                "--shot" => read with { Shot = (long.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture), Value()) },
                "--build" => read with { Build = Value() },
                "--mute" => read with { Mute = true },
                "--wav" => read with { Wav = Value() },
                _ => throw new ArgumentException($"unknown option '{name}'"),
            };
        }
        if (read.Shot is { } shot)
        {
            if (shot.Tick < 1 || shot.Tick > (read.Ticks ?? long.MaxValue))
                throw new ArgumentException($"--shot {shot.Tick}: the run never shows that tick");
            // Godot runs in the project's folder, not in the caller's
            if (!Path.IsPathRooted(shot.Path)) throw new ArgumentException($"--shot needs a file's full path, not '{shot.Path}'");
        }
        return read;
    }
}
