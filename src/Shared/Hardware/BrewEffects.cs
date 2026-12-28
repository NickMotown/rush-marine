using System.Diagnostics;
using Core.Audio;

namespace Core.Games.ClassicBrew;

/// <summary>One sound asked for in a tick: which of the loaded sounds, to start from its beginning, or with
/// <paramref name="Stop"/> to cut where it is.</summary>
public readonly record struct BrewEffectRequest(int Sound, bool Stop = false);

/// <summary>
/// A game's QCP sounds played over its music: ours, since a phone's medium played one sound at a
/// time and Rush Marine's code never loads its seven (docs/invented-values.md, "The effects"). The sounds are decoded
/// once, at the run's start (<see cref="Load"/>), to the rate the music renders at; each tick the requests a run made
/// are taken (<see cref="Step"/>) and their samples added to the music's. It reads the run and changes nothing of it.
/// </summary>
public sealed class BrewEffects : ISampleSource
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The sounds at once: a new one past them replaces the oldest.</summary>
    public const int MaxVoices = 8;

    readonly IReadOnlyList<float[]> _sounds;
    readonly Func<IReadOnlyList<BrewEffectRequest>> _requests;
    readonly ISampleSource? _music;
    readonly float _gain;
    readonly List<Voice> _voices = [];

    sealed class Voice(int sound)
    {
        public int Sound = sound, At;
    }

    /// <param name="sounds">The sounds, each at <see cref="BrewMusic.Rate"/>, in -1 to 1 (<see cref="Load"/>).</param>
    /// <param name="requests">The requests of the tick just stepped, read once a <see cref="Step"/>.</param>
    /// <param name="music">The music the sounds are added to, stepped and rendered here; null: the sounds alone.</param>
    /// <param name="gain">What each sound's samples are multiplied by.</param>
    public BrewEffects(IReadOnlyList<float[]> sounds, Func<IReadOnlyList<BrewEffectRequest>> requests, ISampleSource? music, float gain)
    {
        if (music is not null && music.SampleRate != BrewMusic.Rate)
            throw new ArgumentException($"music at {music.SampleRate} Hz, where the sounds are made for {BrewMusic.Rate}", nameof(music));
        (_sounds, _requests, _music, _gain) = (sounds, requests, music, gain);
    }

    public int SampleRate => BrewMusic.Rate;

    /// <summary>The sounds playing.</summary>
    public int Sounding => _voices.Count;

    /// <summary>
    /// The raw resources <paramref name="ids"/> of <paramref name="bar"/>, each a QCP file, decoded
    /// (<see cref="BrewQcelp.Decode(BrewQlcm)"/>) and brought from 8,000 Hz to <see cref="BrewMusic.Rate"/> by linear
    /// interpolation between samples, as the synthesizer resamples. Its time and the memory it keeps are logged.
    /// </summary>
    public static IReadOnlyList<float[]> Load(BrewResourceFile bar, IReadOnlyList<uint> ids)
    {
        var watch = Stopwatch.StartNew();
        var sounds = new float[ids.Count][];
        long bytes = 0;
        for (int k = 0; k < ids.Count; k++)
        {
            short[] pcm = BrewQcelp.Decode(BrewQlcm.Read(bar.Bytes(bar.Find(BrewResourceFile.TypeRaw, ids[k]))));
            sounds[k] = Resample(pcm, BrewQcelp.SampleRate, BrewMusic.Rate);
            bytes += sounds[k].Length * sizeof(float);
        }
        Log.Info("brew:effects-loaded", new { sounds = ids.Count, bytes, ms = Math.Round(watch.Elapsed.TotalMilliseconds, 2) });
        return sounds;
    }

    /// <summary>16-bit samples at <paramref name="from"/> Hz as floats at <paramref name="to"/> Hz: each output sample
    /// the two input samples around its time, weighed by its distance to each; the last input sample held to the end.</summary>
    public static float[] Resample(ReadOnlySpan<short> pcm, int from, int to)
    {
        var output = new float[(int)((long)pcm.Length * to / from)];
        for (int n = 0; n < output.Length; n++)
        {
            long at = (long)n * from;
            int index = (int)(at / to);
            float part = (at % to) / (float)to;
            float a = pcm[index], b = index + 1 < pcm.Length ? pcm[index + 1] : a;
            output[n] = (a + (b - a) * part) / 32768f;
        }
        return output;
    }

    public void Step()
    {
        _music?.Step();
        foreach (var request in _requests())
        {
            if (request.Sound < 0 || request.Sound >= _sounds.Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"sound {request.Sound} asked, of {_sounds.Count}");
            // a sound asked again starts again: a held fire key asks the shot's every few ticks
            _voices.RemoveAll(v => v.Sound == request.Sound);
            if (request.Stop) continue;
            if (_voices.Count == MaxVoices) _voices.RemoveAt(0);
            _voices.Add(new Voice(request.Sound));
        }
    }

    public void Render(Span<float> output)
    {
        if (_music is not null) _music.Render(output);
        else output.Clear();
        for (int k = _voices.Count - 1; k >= 0; k--)
        {
            var voice = _voices[k];
            float[] samples = _sounds[voice.Sound];
            int run = Math.Min(output.Length, samples.Length - voice.At);
            for (int n = 0; n < run; n++) output[n] += samples[voice.At + n] * _gain;
            voice.At += run;
            if (voice.At >= samples.Length) _voices.RemoveAt(k);
        }
    }
}
