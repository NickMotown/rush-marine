using Core.Audio;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The phone's music, heard: the song of the runtime's playing medium
/// (<see cref="BrewMedia"/>) played on the synthesizer (<see cref="BrewSynth"/>), at the song position the media's
/// clock gives (<see cref="BrewRuntime.MediaTimeMs"/>), so the sound follows the run and never leads it, at the song's
/// own tempo whatever the speed the game runs at. Each tick it reads the medium (which song, its
/// position, paused or not, its volume of AEE_MAX_VOLUME's 100), and renders the tick's samples through the song's
/// events that fall in them. A paused medium is silent, its voices held where they are until Resume
/// It reads the run and changes nothing of it.
/// </summary>
public sealed class BrewMusic : ISampleSource
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The rate it renders at.</summary>
    public const int Rate = 44100;

    /// <summary>AEESound.h's AEE_MAX_VOLUME, the volume a medium plays at full.</summary>
    public const int MaxVolume = 100;

    /// <summary>The most of a song one tick's samples cover, in microseconds: past it (a stall, a resume, a first
    /// tick mid-song) the song is taken up at the phone's position instead of played through.</summary>
    public const long MaxSpanMicros = 100_000;

    readonly BrewRuntime _runtime;
    readonly BrewSynth _synth;
    uint _obj;
    int _plays;
    BrewMidi.Song? _song;
    long[] _times = [];     // each event's time from the song's start, in microseconds
    int _next;              // the first event not sent yet
    double _micros;         // the song's position the samples rendered reach
    double _span;           // what this tick's samples cover
    bool _paused;
    float _gain;

    public BrewMusic(BrewRuntime runtime, BrewSoundBank bank)
    {
        _runtime = runtime;
        _synth = new BrewSynth(bank, Rate);
    }

    public int SampleRate => Rate;

    /// <summary>The song playing, null when none.</summary>
    public BrewMidi.Song? Song => _song;

    /// <summary>The synthesizer's voices sounding.</summary>
    public int Sounding => _synth.Sounding;

    /// <summary>The presets every song of <paramref name="bar"/> plays, by bank and program: each channel's programs
    /// that a note follows, channel 10's in the percussion bank (General MIDI), program 0 where a note comes before
    /// any program change. A raw resource that is no song is passed over.</summary>
    public static IReadOnlyCollection<(int Bank, int Program)> Presets(BrewResourceFile bar)
    {
        var presets = new SortedSet<(int Bank, int Program)>();
        foreach (var resource in bar.Resources)
        {
            if (resource.Type != BrewResourceFile.TypeRaw || !bar.Bytes(resource).StartsWith("MThd"u8)) continue;
            var programs = new int[16];
            foreach (var e in BrewMidi.Read(bar.Bytes(resource)).Events)
            {
                if (e.Kind == BrewMidi.Program) programs[e.Channel] = e.Data1;
                else if (e.Kind == BrewMidi.NoteOn && e.Data2 > 0)
                    presets.Add((e.Channel == BrewSynth.PercussionChannel ? BrewSoundBank.PercussionBank : 0, programs[e.Channel]));
            }
        }
        return presets;
    }

    public void Step()
    {
        uint obj = 0;
        BrewMedia.Medium? medium = null;
        foreach (var (address, candidate) in _runtime.Media.Media)
            if (candidate.Playing && candidate.Song is not null && (medium is null || address < obj)) (obj, medium) = (address, candidate);
        if (medium?.Song is not { } song)
        {
            _paused = false;
            if (_song is not null)
            {
                Log.Debug("brew:music-end", new { obj = $"0x{_obj:x8}", sounding = _synth.Sounding });
                _synth.ReleaseAll();
                _song = null;
            }
            _span = 0;
            return;
        }
        double target = medium.Position(_runtime.MediaTimeMs) * 1000.0;
        if (obj != _obj || medium.Plays != _plays || !ReferenceEquals(song, _song))
        {
            (_obj, _plays, _song) = (obj, medium.Plays, song);
            _times = new long[song.Events.Count];
            for (int k = 0; k < _times.Length; k++) _times[k] = song.Microseconds(song.Events[k].Tick);
            Log.Info("brew:music-start", new { obj = $"0x{obj:x8}", events = _times.Length, lengthMs = medium.LengthMs, volume = medium.Volume, at = _runtime.MediaTimeMs });
            Seek(song, 0);
        }
        if (medium.Paused != _paused) Log.Debug("brew:music-pause", new { obj = $"0x{obj:x8}", paused = medium.Paused, at = _runtime.UpTimeMs });
        (_paused, _gain) = (medium.Paused, Math.Clamp(medium.Volume, 0, MaxVolume) / (float)MaxVolume);
        _span = target - _micros;
        if (_span < 0 || _span > MaxSpanMicros)
        {
            Log.Debug("brew:music-seek", new { obj = $"0x{obj:x8}", from = (long)_micros, to = (long)target });
            Seek(song, target);
            _span = 0;
        }
    }

    // the song taken up at a position: the synthesizer as a song finds it, every event before the position but the
    // notes sent again (programs, controllers, the wheel), the notes before it not played
    void Seek(BrewMidi.Song song, double micros)
    {
        _synth.Reset();
        _next = 0;
        while (_next < _times.Length && _times[_next] < micros)
        {
            var e = song.Events[_next++];
            if (e.Kind != BrewMidi.NoteOn && e.Kind != BrewMidi.NoteOff) _synth.Send(e.Status, e.Data1, e.Data2);
        }
        _micros = micros;
    }

    public void Render(Span<float> output)
    {
        output.Clear();
        // IMedia_Pause: nothing sounds, and the voices stand where they are, to go on from there at Resume (a voice
        // rendered on would hold its note for as long as the pause lasts, its note-off being an event not yet sent)
        if (output.Length == 0 || _paused) return;
        if (_song is not { } song)
        {
            _synth.Render(output, _gain);
            return;
        }
        double perSample = _span / output.Length;
        int done = 0;
        while (done < output.Length)
        {
            while (_next < _times.Length && _times[_next] <= _micros)
            {
                var e = song.Events[_next++];
                _synth.Send(e.Status, e.Data1, e.Data2);
            }
            int run = output.Length - done;
            if (_next < _times.Length && perSample > 0) run = Math.Min(run, Math.Max(1, (int)Math.Ceiling((_times[_next] - _micros) / perSample)));
            _synth.Render(output.Slice(done, run), _gain);
            _micros += run * perSample;
            done += run;
        }
    }
}
