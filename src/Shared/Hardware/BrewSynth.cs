namespace Core.Games.ClassicBrew;

/// <summary>
/// The phone's General MIDI synthesizer, ours: the channel events of a song played on a sound
/// bank's presets (<see cref="BrewSoundBank"/>) as the SoundFont 2.04 specification says a region sounds: its sample
/// at the key's pitch (root key, tuning, scale tuning, the pitch wheel), looped by its sample mode, under its volume
/// envelope (delay, attack, hold, decay, sustain, release; section 8.1.2's generators 33 to 40), its attenuation and
/// its low-pass filter (generators 8 and 9), the note's velocity and the channel's volume and expression as the
/// default modulators weigh them (section 8.4). One channel of sound, the phone's one speaker. What it leaves out
/// (the modulation envelope, the LFOs, the effects sends, the pan, the file's own modulators) and its own numbers
/// (the voices, the output's gain): docs/invented-values.md, "The synthesizer". It is heard, never part of a run's
/// state: a replay's sound is rendered again from the run.
/// </summary>
public sealed class BrewSynth
{
    /// <summary>The most voices sounding at once: a note past them takes the oldest one's place.</summary>
    public const int MaxVoices = 64;

    /// <summary>The gain of the voices' sum (docs/invented-values.md, "The synthesizer").</summary>
    public const float Gain = 0.8f;

    /// <summary>MIDI's channel of percussion, counted from 0.</summary>
    public const int PercussionChannel = 9;

    const int Channels = 16;

    // a voice's envelope stages, in order
    const int Delay = 0, Attack = 1, Hold = 2, Decay = 3, Sustain = 4, Release = 5, Done = 6;

    sealed class Channel
    {
        public int Program, Volume = 100, Expression = 127, Bend = 8192, BendRange = 200, Rpn = 0x3FFF;
    }

    sealed class Voice
    {
        public int Stage = Done, Channel, Key, ExclusiveClass, Mode, End, LoopStart, LoopEnd;
        public long Order;
        public bool Held;
        public short[] Frames = [];
        public double Position, Step, BaseStep;
        public float Level, Amplitude, AttackStep, DecayFactor, ReleaseFactor, SustainLevel;
        public int Countdown, HoldSamples;
        public bool Filtered;
        public float B0, B1, B2, A1, A2, Z1, Z2;
    }

    readonly BrewSoundBank _bank;
    readonly int _rate;
    readonly Channel[] _channels = new Channel[Channels];
    readonly Voice[] _voices = new Voice[MaxVoices];
    long _order;

    public BrewSynth(BrewSoundBank bank, int rate)
    {
        (_bank, _rate) = (bank, rate);
        for (int c = 0; c < Channels; c++) _channels[c] = new Channel();
        for (int v = 0; v < MaxVoices; v++) _voices[v] = new Voice();
    }

    /// <summary>The voices sounding.</summary>
    public int Sounding => _voices.Count(v => v.Stage != Done);

    /// <summary>Every channel as a song finds it (General MIDI's reset: program 0, volume 100, expression 127, the
    /// wheel centred with a range of 2 semitones), every voice silenced at once.</summary>
    public void Reset()
    {
        for (int c = 0; c < Channels; c++) _channels[c] = new Channel();
        foreach (var voice in _voices) voice.Stage = Done;
    }

    /// <summary>Every held note let go, to ring out under its release.</summary>
    public void ReleaseAll()
    {
        foreach (var voice in _voices) Let(voice);
    }

    /// <summary>A channel event of a song (<see cref="BrewMidi.Event"/>): its status byte and data bytes.</summary>
    public void Send(byte status, byte data1, byte data2)
    {
        int c = status & 0x0F;
        var channel = _channels[c];
        switch (status & 0xF0)
        {
            case BrewMidi.NoteOn when data2 > 0:
                NoteOn(c, data1, data2);
                break;
            case BrewMidi.NoteOn or BrewMidi.NoteOff:
                foreach (var voice in _voices)
                    if (voice.Channel == c && voice.Key == data1 && voice.Held) Let(voice);
                break;
            case BrewMidi.Program:
                channel.Program = data1;
                break;
            case BrewMidi.PitchBend:
                channel.Bend = data1 | data2 << 7;
                foreach (var voice in _voices)
                    if (voice.Stage != Done && voice.Channel == c) voice.Step = voice.BaseStep * Ratio(BendCents(channel));
                break;
            case BrewMidi.Control:
                Control(channel, c, data1, data2);
                break;
        }
    }

    // the controllers read: volume 7, expression 11, the registered parameter 0 (the wheel's range, by data entry 6
    // and 38), reset all controllers 121, all sound off 120, all notes off 123; the others are not played
    void Control(Channel channel, int c, int controller, int value)
    {
        switch (controller)
        {
            case 7:
                channel.Volume = value;
                break;
            case 11:
                channel.Expression = value;
                break;
            case 101:
                channel.Rpn = channel.Rpn & 0x7F | value << 7;
                break;
            case 100:
                channel.Rpn = channel.Rpn & 0x3F80 | value;
                break;
            case 6 when channel.Rpn == 0:
                channel.BendRange = value * 100 + channel.BendRange % 100;
                break;
            case 38 when channel.Rpn == 0:
                channel.BendRange = channel.BendRange / 100 * 100 + value;
                break;
            case 121:
                (channel.Expression, channel.Bend, channel.Rpn) = (127, 8192, 0x3FFF);
                break;
            case 120:
                foreach (var voice in _voices)
                    if (voice.Channel == c) voice.Stage = Done;
                break;
            case 123:
                foreach (var voice in _voices)
                    if (voice.Channel == c) Let(voice);
                break;
        }
    }

    static float BendCents(Channel channel) => (channel.Bend - 8192) / 8192f * channel.BendRange;

    static double Ratio(double cents) => Math.Pow(2, cents / 1200);

    // timecents to seconds (section 8.1.2: 2 to the power of a 1200th)
    static double Seconds(int timecents) => timecents <= -12000 ? 0 : Math.Pow(2, Math.Min(timecents, 8000) / 1200.0);

    void NoteOn(int c, int key, int velocity)
    {
        var channel = _channels[c];
        var wanted = (c == PercussionChannel ? BrewSoundBank.PercussionBank : 0, channel.Program);
        if (!_bank.Presets.TryGetValue(wanted, out var preset)) return;
        foreach (var region in preset.Regions)
        {
            if (!region.Plays(key, velocity)) continue;
            int exclusive = region.Gen[BrewSoundBank.GenExclusiveClass];
            // a region of an exclusive class silences the channel's voices of that class (section 8.1.2, 57)
            if (exclusive != 0)
                foreach (var other in _voices)
                    if (other.Stage != Done && other.Channel == c && other.ExclusiveClass == exclusive) other.Stage = Done;
            Start(Free(), c, key, velocity, region, channel);
        }
    }

    // a free voice, or the oldest one
    Voice Free()
    {
        var oldest = _voices[0];
        foreach (var voice in _voices)
        {
            if (voice.Stage == Done) return voice;
            if (voice.Order < oldest.Order) oldest = voice;
        }
        return oldest;
    }

    void Start(Voice voice, int c, int key, int velocity, BrewSoundBank.Region region, Channel channel)
    {
        var gen = region.Gen;
        var sample = region.Sample;
        int start = Math.Clamp(gen[BrewSoundBank.GenStartOffset] + gen[BrewSoundBank.GenStartCoarse] * 32768, 0, sample.Frames.Length);
        voice.End = Math.Clamp(sample.Frames.Length + gen[BrewSoundBank.GenEndOffset] + gen[BrewSoundBank.GenEndCoarse] * 32768, 0, sample.Frames.Length);
        voice.LoopStart = Math.Clamp(sample.LoopStart + gen[BrewSoundBank.GenLoopStartOffset] + gen[BrewSoundBank.GenLoopStartCoarse] * 32768, 0, voice.End);
        voice.LoopEnd = Math.Clamp(sample.LoopEnd + gen[BrewSoundBank.GenLoopEndOffset] + gen[BrewSoundBank.GenLoopEndCoarse] * 32768, 0, voice.End);
        // sample modes (54): 1 loops, 3 loops until the key is let go; a loop too short to step through does not
        voice.Mode = voice.LoopEnd - voice.LoopStart >= 2 ? gen[BrewSoundBank.GenSampleModes] & 3 : 0;
        if (start >= voice.End) return;
        (voice.Channel, voice.Key, voice.ExclusiveClass, voice.Order, voice.Held) = (c, key, gen[BrewSoundBank.GenExclusiveClass], _order++, true);
        (voice.Frames, voice.Position) = (sample.Frames, start);
        int root = gen[BrewSoundBank.GenRootKey] >= 0 ? gen[BrewSoundBank.GenRootKey] : sample.OriginalKey;
        double cents = (key - root) * gen[BrewSoundBank.GenScaleTuning] + gen[BrewSoundBank.GenCoarseTune] * 100 + gen[BrewSoundBank.GenFineTune] + sample.Correction;
        voice.BaseStep = Ratio(cents) * sample.Rate / _rate;
        voice.Step = voice.BaseStep * Ratio(BendCents(channel));
        // the attenuation in centibels (48), and the velocity as the default modulator weighs it (section 8.4.1:
        // concave, 96 dB over the range, which is the velocity's square)
        double attenuation = Math.Clamp(gen[BrewSoundBank.GenAttenuation], 0, 1440);
        voice.Amplitude = (float)(Math.Pow(10, -attenuation / 200) * velocity * velocity / (127.0 * 127.0));
        // the envelope: attack linear in amplitude, decay and release linear in decibels, 100 dB in their time
        double hold = Seconds(gen[BrewSoundBank.GenHoldVolEnv] + (60 - key) * gen[BrewSoundBank.GenKeyToHold]);
        double decay = Seconds(gen[BrewSoundBank.GenDecayVolEnv] + (60 - key) * gen[BrewSoundBank.GenKeyToDecay]);
        double attack = Seconds(gen[BrewSoundBank.GenAttackVolEnv]);
        voice.Countdown = (int)(Seconds(gen[BrewSoundBank.GenDelayVolEnv]) * _rate);
        voice.AttackStep = (float)(1 / Math.Max(attack * _rate, 1));
        voice.HoldSamples = (int)(hold * _rate);
        voice.DecayFactor = Fall(decay);
        voice.ReleaseFactor = Fall(Seconds(gen[BrewSoundBank.GenReleaseVolEnv]));
        voice.SustainLevel = (float)Math.Pow(10, -Math.Clamp(gen[BrewSoundBank.GenSustainVolEnv], 0, 1440) / 200.0);
        (voice.Level, voice.Stage) = (0, Delay);
        // the low-pass filter (8: its cutoff in absolute cents, 8.176 Hz at 0; 9: its resonance in centibels), left out
        // when it is open (the default 13500 cents, 20 kHz) or above what the output's rate holds
        double cutoff = 8.176 * Ratio(Math.Clamp(gen[BrewSoundBank.GenFilterFc], 1500, 13500));
        voice.Filtered = gen[BrewSoundBank.GenFilterFc] < 13500 && cutoff < _rate * 0.45;
        if (voice.Filtered)
        {
            // a biquad low-pass (Bristow-Johnson's cookbook), its Q the resonance over a flat response's 3 dB
            double q = Math.Pow(10, (Math.Clamp(gen[BrewSoundBank.GenFilterQ], 0, 960) / 10.0 - 3.01) / 20);
            double w = 2 * Math.PI * cutoff / _rate, alpha = Math.Sin(w) / (2 * q), cos = Math.Cos(w), a0 = 1 + alpha;
            (voice.B0, voice.B1, voice.B2) = ((float)((1 - cos) / 2 / a0), (float)((1 - cos) / a0), (float)((1 - cos) / 2 / a0));
            (voice.A1, voice.A2) = ((float)(-2 * cos / a0), (float)((1 - alpha) / a0));
            (voice.Z1, voice.Z2) = (0, 0);
        }
    }

    // the factor a sample that falls 100 dB in the given seconds (1 ms at least) takes
    float Fall(double seconds) => (float)Math.Pow(10, -5 / (Math.Max(seconds, 0.001) * _rate));

    static void Let(Voice voice)
    {
        if (voice.Stage == Done || !voice.Held) return;
        (voice.Held, voice.Stage) = (false, Release);
    }

    /// <summary>Adds the next <c>output.Length</c> samples of the voices to <paramref name="output"/>, at
    /// <paramref name="gain"/> times <see cref="Gain"/>.</summary>
    public void Render(Span<float> output, float gain)
    {
        float scale = gain * Gain / 32768f;
        foreach (var voice in _voices)
        {
            if (voice.Stage == Done) continue;
            var channel = _channels[voice.Channel];
            // the channel's volume and expression as the default modulators weigh them (section 8.4.5, 8.4.6): squared
            float level = scale * voice.Amplitude * (channel.Volume * channel.Volume / 16129f) * (channel.Expression * channel.Expression / 16129f);
            var frames = voice.Frames;
            for (int k = 0; k < output.Length && voice.Stage != Done; k++)
            {
                Envelope(voice);
                int at = (int)voice.Position;
                if (at >= voice.End)
                {
                    voice.Stage = Done;
                    break;
                }
                float fraction = (float)(voice.Position - at);
                int next = at + 1 < voice.End ? at + 1 : at;
                float value = frames[at] + (frames[next] - frames[at]) * fraction;
                if (voice.Filtered)
                {
                    float filtered = voice.B0 * value + voice.Z1;
                    voice.Z1 = voice.B1 * value - voice.A1 * filtered + voice.Z2;
                    voice.Z2 = voice.B2 * value - voice.A2 * filtered;
                    value = filtered;
                }
                output[k] += value * voice.Level * level;
                voice.Position += voice.Step;
                bool loops = voice.Mode == 1 || (voice.Mode == 3 && voice.Held);
                if (loops && voice.Position >= voice.LoopEnd) voice.Position -= voice.LoopEnd - voice.LoopStart;
            }
        }
    }

    // one sample of a voice's volume envelope
    static void Envelope(Voice voice)
    {
        switch (voice.Stage)
        {
            case Delay:
                if (voice.Countdown-- <= 0) voice.Stage = Attack;
                break;
            case Attack:
                voice.Level += voice.AttackStep;
                if (voice.Level >= 1) (voice.Level, voice.Stage, voice.Countdown) = (1, Hold, voice.HoldSamples);
                break;
            case Hold:
                if (voice.Countdown-- <= 0) voice.Stage = Decay;
                break;
            case Decay:
                voice.Level *= voice.DecayFactor;
                if (voice.Level <= voice.SustainLevel) (voice.Level, voice.Stage) = (voice.SustainLevel, Sustain);
                if (voice.Level < 1e-5f) voice.Stage = Done;
                break;
            case Release:
                voice.Level *= voice.ReleaseFactor;
                if (voice.Level < 1e-5f) voice.Stage = Done;
                break;
        }
    }
}
