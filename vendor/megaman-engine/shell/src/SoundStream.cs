using Core.Audio;
using Godot;

namespace Game;

/// <summary>
/// The Godot side of a game's sound (from <c>AudioOut</c>): each tick's samples pushed to an
/// AudioStreamGenerator at <see cref="Rate"/> and/or written to a WAV file. Live, the tick's sample count leans up to
/// ±0.5 % to hold the buffer at its target fill, so the audio clock and the physics tick never drift apart
/// (docs/decisions/2026-11-04-audio-one-frame-per-tick.md). The main app's <c>AudioOut</c> renders a NES APU or a game's
/// samples into it; a part's standalone shell plays its sim's samples through it (<see cref="StandaloneHost"/>).
/// </summary>
public sealed class SoundStream
{
    const double TargetSeconds = 0.05, MaxLean = 0.005;

    readonly Core.Log.Logger _log;
    readonly AudioStreamPlayer? _player;
    AudioStreamGeneratorPlayback? _playback;
    WavWriter? _wav;
    int _capacity, _target;
    double _carry;
    long _ticks, _skips, _dropped;
    int _minFill = int.MaxValue;     // the lowest fill a tick found, since the last audio:fill record
    long _lastPush;                  // when the last tick's samples were pushed (a Stopwatch timestamp), 0 before the first
    // a tick's buffers, reused: the samples NewTick hands out, the right side, the WAV file's mean and the frames
    // pushed to the player, each kept by its length
    readonly TickBuffers<float> _left = new(), _right = new(), _mean = new();
    readonly TickBuffers<Vector2> _frames = new();

    /// <summary>The WAV file first (when <paramref name="wavPath"/> is not empty), then the player on
    /// <paramref name="bus"/> at <paramref name="volumeDb"/> (a guest's sounds at the host player's own volume), added to
    /// <paramref name="owner"/>, when <paramref name="live"/>.</summary>
    public SoundStream(Node owner, Core.Log.Logger log, int rate, bool live, string wavPath, StringName bus, float volumeDb = 0f)
    {
        _log = log;
        Rate = rate;
        if (wavPath.Length > 0) _wav = new WavWriter(wavPath, rate);
        if (live)
        {
            _player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = rate, BufferLength = 0.15f }, Bus = bus, VolumeDb = volumeDb };
            owner.AddChild(_player);
        }
    }

    /// <summary>The samples a second it plays and writes.</summary>
    public int Rate { get; }

    /// <summary>The WAV file's path, null without one.</summary>
    public string? WavPath => _wav?.PathOnDisk;

    /// <summary>Starts the player at the first tick, not at load: the load's stall would drain the buffer before the
    /// game runs. A no-op once playing, or with no player.</summary>
    public void EnsurePlaying()
    {
        if (_player is null || _playback is not null) return;
        _player.Play();
        _playback = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback();
        _capacity = _playback.GetFramesAvailable();
        _target = Math.Min((int)(Rate * TargetSeconds), _capacity / 2);
        _playback.PushBuffer(new Vector2[_target]);     // start at the target fill, in silence
        _log.Info("audio:start", new { capacity = _capacity, target = _target });
    }

    /// <summary>A buffer for this tick's samples, silent: the tick's nominal 1/60 s, leaned toward the target fill. It is
    /// reused by a later tick of the same length: output it within the tick, never keep it.</summary>
    public float[] NewTick() => _left.Cleared(SamplesThisTick());

    /// <summary>One tick of <paramref name="source"/>: playing started, the source stepped, its samples rendered into a
    /// tick buffer (<see cref="NewTick"/>, reused by a later tick, as is <paramref name="right"/>), which the caller
    /// outputs (<see cref="Output"/>, <see cref="CountTick"/>). A source set to stereo
    /// (<see cref="IStereoSampleSource"/>) renders the left side there and the right into
    /// <paramref name="right"/>; any other leaves it null (mono).</summary>
    public float[] Samples(ISampleSource source, out float[]? right)
    {
        EnsurePlaying();
        source.Step();
        var samples = NewTick();
        if (source is IStereoSampleSource { Stereo: true } stereo)
        {
            right = _right.Cleared(samples.Length);
            stereo.RenderStereo(samples, right);
        }
        else
        {
            right = null;
            source.Render(samples);
        }
        return samples;
    }

    /// <summary>Writes the tick's samples to the WAV file and pushes them to the player: <paramref name="samples"/> to
    /// both speakers, or the left side with <paramref name="right"/> the right (the WAV file keeps their mean, mono).</summary>
    public void Output(float[] samples, float[]? right = null)
    {
        if (_wav is not null)
        {
            if (right is null) _wav.Write(samples);
            else
            {
                var mean = _mean.Of(samples.Length);
                for (var i = 0; i < samples.Length; i++) mean[i] = (samples[i] + right[i]) / 2;
                _wav.Write(mean);
            }
        }
        if (_playback is not null) Push(samples, right);
    }

    /// <summary>Counts a played tick: every 600, the fill is logged (Debug).</summary>
    public void CountTick()
    {
        if (++_ticks % 600 == 0)
        {
            _log.Debug("audio:fill", new { ticks = _ticks, fill = Fill(), minFill = _minFill, target = _target, skips = _skips, dropped = _dropped });
            _minFill = int.MaxValue;
        }
    }

    int Fill() => _playback is null ? 0 : _capacity - _playback.GetFramesAvailable();

    // the tick's nominal 1/60 s, leaned toward the target fill: below it a little more, above it a little less
    int SamplesThisTick()
    {
        // a real division: Rate / 60 in ints asked 533 samples a tick of MM9's 32 kHz, not 533.33, and the
        // ±0.5 % lean then held the buffer about 12.5 % under its target
        double n = Rate / 60.0;
        if (_playback is not null) n *= 1 + MaxLean * Math.Clamp((_target - Fill()) / (double)_target, -1, 1);
        n += _carry;
        var whole = (int)n;
        _carry = n - whole;
        return whole;
    }

    void Push(float[] samples, float[]? right)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        _minFill = Math.Min(_minFill, Fill());
        var skips = _playback!.GetSkips();
        // the fill that came late: the time since the last push, against the tick's 1/60 s, and what the
        // buffer held when it came
        if (skips > _skips && (_skips == 0 || skips / 60 > _skips / 60))
        {
            var sincePushMs = _lastPush == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(_lastPush, now).TotalMilliseconds;
            _log.Warn("audio:underrun", new
            {
                skips,
                fill = Fill(),
                sincePushMs = Math.Round(sincePushMs, 1),
                lateMs = Math.Round(Math.Max(0, sincePushMs - 1000.0 / 60), 1),
                bufferedMs = Math.Round(Fill() * 1000.0 / Rate, 1),
                why = "the buffer ran dry: the game stalled, or a tick's audio came late",
            });
        }
        _skips = skips;
        _lastPush = now;
        if (!_playback.CanPushBuffer(samples.Length))
        {
            if (_dropped++ % 60 == 0) _log.Warn("audio:dropped", new { dropped = _dropped, fill = Fill(), why = "the buffer is full: ticks came faster than the audio plays" });
            return;
        }
        var frames = _frames.Of(samples.Length);
        for (var i = 0; i < samples.Length; i++) frames[i] = new Vector2(samples[i], right is null ? samples[i] : right[i]);
        _playback.PushBuffer(frames);
    }

    /// <summary>Closes the WAV file, if any, with its record in the log; later calls do nothing.</summary>
    public void Finish()
    {
        if (_wav is null) return;
        _log.Info("audio:wav_written", new { path = _wav.PathOnDisk, samples = _wav.Samples });
        _wav.Dispose();
        _wav = null;
    }
}
