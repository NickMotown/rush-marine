namespace Core.Games.ClassicBrew;

/// <summary>
/// A QCELP-13K decoder (TIA/EIA IS-733, read as 3GPP2 C.S0020-A v1.0, section 2.4; its tables in
/// <see cref="BrewQcelpTables"/>): one packet in, 160 samples of 8 kHz 16-bit mono out, the receiving decoder of
/// Figure 2.4.8-2 with its adaptive postfilter. Doubles throughout, with IEEE + − × ÷ and √ only, so a run gives the
/// same samples on every machine; the cosine is a fixed series (<see cref="CosPi"/>). The game's seven sounds are QCP
/// files (<see cref="BrewQlcm"/>; docs/findings/rushmarine-2026-12.md, "The sounds"). Each choice
/// the standard leaves open is in docs/invented-values.md, "QCELP".
/// </summary>
public sealed class BrewQcelp
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    public const int SamplesPerFrame = 160, SampleRate = 8000;

    /// <summary>The rate octets of RFC 3625's rate map (C.S0020-A, Table 2.3.2.1-1's packet types).</summary>
    public const int Blank = 0, Eighth = 1, Quarter = 2, Half = 3, Full = 4;

    // the transmission codes a packet carries (Table 2.4.1-2): LSPV1-5 or LSP1-10 share the first ten slots
    internal const int Lsp = 0, Plag = 10, Pfrac = 14, Pgain = 18, CbIndex = 22, CbGain = 38, CbSign = 54, CbSeed = 70, Codes = 71, Reserved = -1;

    // the bits each rate's packet carries (Table 2.4.1-1's totals: 264 + 2 reserved, 124, 52 + 2, 16 + 4)
    static readonly (int Code, int Bit)[] Rate1Bits = Packing(BrewQcelpTables.PackingRate1), Rate2Bits = Packing(BrewQcelpTables.PackingRate2),
        Rate4Bits = Packing(BrewQcelpTables.PackingRate4), Rate8Bits = Packing(BrewQcelpTables.PackingRate8);

    // the cosine's series, 1/(2k)! with alternating signs, and the fractional pitch filter's taps (2.4.5.2-3)
    const int CosTerms = 14;
    static readonly double[] CosSeries = BuildCosSeries();
    static readonly double[] HammSinc = BuildHammSinc();

    // LSP decoding (2.4.3.2.7-2, 2.4.3.3.1-1, 2.4.3.3.2), bandwidth expansion (2.4.3.3.6-1), the postfilter (2.4.8.6)
    const double LspPredictor = 0.90625, LspStep = 0.02, LspMinimum = 0.02, Beta = 0.9883, PostZero = 0.625, PostPole = 0.775, Tilt = 0.3;

    // the pitch filters reach back at most 143.5 + 4 samples (2.4.5.2-2): their memory keeps more than that
    const int History = 152;

    // erasures (2.4.8.7.1): Tables 2.4.8.7.1-1, -2, -3, by consecutive erasures, 1 to 4 or more
    static readonly int[] ErasureGainDrop = [0, 1, 2, 6];
    static readonly double[] ErasurePitchCeiling = [0.9, 0.6, 0.3, 0.0];
    static readonly double[] ErasureLspDecay = [1.0, 0.9, 0.9, 0.7];

    readonly double[] _lsp = new double[10];          // ŵ(previous frame), low-pass filtered (2.4.3.3.3)
    readonly double[] _previousLsp = new double[10];  // ŵ of the frame before, kept by Good for the interpolation
    readonly double[] _lspQuantized = new double[10]; // wq of the previous frame: the LSP predictor's state
    readonly double[] _pitch = new double[History + SamplesPerFrame];
    readonly double[] _prefilter = new double[History + SamplesPerFrame];
    readonly double[] _formant = new double[10];      // yd's last ten samples, newest first
    readonly double[] _postZeros = new double[10];
    readonly double[] _postPoles = new double[10];
    readonly double[] _bandPass = new double[20];     // Rate 1/4's last twenty rnd(n), oldest first
    readonly int[] _gainHistory = new int[3];          // Ĝ1 of the last three codebook subframes, newest first
    double _tilt, _scale = 1.0, _lastGain, _lastPitchGain;
    int _lastLag, _lastRate = Blank, _eighthRun, _erasures, _erasureSeed;

    /// <summary>Packets decoded as erasures since this decoder was made (2.4.8.7.1).</summary>
    public int Erasures { get; private set; }

    public BrewQcelp()
    {
        // 2.4.9: the receiving side's start; the filters' memories, the gains and the pitch start at zero
        for (int i = 0; i < 10; i++) _lsp[i] = _lspQuantized[i] = Bias(i);
    }

    /// <summary>A QCP file's packets decoded in order, 160 samples each.</summary>
    public static short[] Decode(BrewQlcm sound)
    {
        if (sound.BlockSize != SamplesPerFrame || sound.SampleRate != SampleRate)
            throw new InvalidDataException($"a QCELP file of {sound.BlockSize} samples a packet at {sound.SampleRate} Hz, where QCELP-13K has {SamplesPerFrame} at {SampleRate}");
        var decoder = new BrewQcelp();
        var pcm = new short[sound.Packets.Count * SamplesPerFrame];
        for (int k = 0; k < sound.Packets.Count; k++)
            decoder.Decode(sound.Packets[k].Rate, sound.Packets[k].Payload, pcm.AsSpan(k * SamplesPerFrame, SamplesPerFrame));
        Log.Debug("brew:qcelp-decoded", new { packets = sound.Packets.Count, samples = pcm.Length, erasures = decoder.Erasures });
        return pcm;
    }

    /// <summary>One packet of rate <paramref name="rate"/> (<see cref="Blank"/> to <see cref="Full"/>) into 160
    /// samples.</summary>
    public void Decode(int rate, ReadOnlySpan<byte> payload, Span<short> pcm)
    {
        if (pcm.Length < SamplesPerFrame) throw new ArgumentException($"{pcm.Length} samples of room, under a frame's {SamplesPerFrame}", nameof(pcm));
        (int Code, int Bit)[] bits = rate switch
        {
            Full => Rate1Bits,
            Half => Rate2Bits,
            Quarter => Rate4Bits,
            Eighth => Rate8Bits,
            Blank => [],
            _ => throw new InvalidDataException($"a QCELP packet of rate {rate}: only 0 (blank) to 4 (Rate 1) are decoded"),
        };
        if (payload.Length * 8 < bits.Length)
            throw new InvalidDataException($"a rate {rate} QCELP packet of {payload.Length} bytes, under the {(bits.Length + 7) / 8} its {bits.Length} bits take");

        var excitation = new double[SamplesPerFrame];
        var lags = new int[4];          // twice the pitch lag, so 0.5 steps stay integers; 0 for no pitch filter
        var pitchGains = new double[4];
        var lpc = new double[4][];
        if (rate == Blank) BlankFrame(lags, pitchGains, lpc);
        else
        {
            var codes = new int[Codes];
            bool reserved = Unpack(bits, payload, codes);
            bool good = !reserved && rate switch
            {
                Full or Half => SpeechFrame(rate, codes, excitation, lags, pitchGains, lpc),
                Quarter => QuarterFrame(codes, excitation, lpc),
                _ => EighthFrame(codes, excitation, lpc),
            };
            if (!good) ErasedFrame(excitation, lags, pitchGains, lpc);
        }
        Synthesize(excitation, lags, pitchGains, lpc, pcm);
    }

    // ---- the packets' frames ----

    // Rate 1 and Rate 1/2 (2.4.11.2, steps 2 and 3): false for a packet to erase
    bool SpeechFrame(int rate, int[] codes, double[] excitation, int[] lags, double[] pitchGains, double[][] lpc)
    {
        if (AllZero(codes)) return false;                                   // 2.4.8.7.1, the third case
        var wq = VectorLsp(codes);
        // 2.4.8.7.3, Rate 1 and Rate 1/2
        if (wq[9] <= 0.66 || wq[9] >= 0.985) return false;
        for (int n = 4; n < 10; n++) if (Math.Abs(wq[n] - wq[n - 4]) < 0.0931) return false;
        // 2.4.5.2: b̂ = 0 when PLAG is 0, else (PGAIN + 1) / 4 and L̂ = PLAG + 16 + PFRAC / 2; 140.5 to 143.5 are invalid
        for (int s = 0; s < 4; s++)
        {
            int plag = codes[Plag + s], pfrac = codes[Pfrac + s];
            if (plag == 0) continue;
            if (pfrac == 1 && plag + 16 >= 140) return false;
            lags[s] = 2 * (plag + 16) + pfrac;
            pitchGains[s] = (codes[Pgain + s] + 1) / 4.0;
        }
        // 2.4.6.2.1: 16 codebook subframes of 10 samples at Rate 1, 4 of 40 at Rate 1/2
        int subframes = rate == Full ? 16 : 4, length = SamplesPerFrame / subframes;
        var codebook = rate == Full ? BrewQcelpTables.FullCodebook : BrewQcelpTables.HalfCodebook;
        for (int s = 0; s < subframes; s++)
        {
            int g1;
            if (rate == Full && s % 4 == 3)
            {
                // every 4th Rate 1 subframe is coded differentially: Table 2.4.6.1.4-4's QG(d) = 4 CBGAIN − 6, plus the
                // predictor PG = FG1(⌊mean of the last three Ĝ1⌋) (2.4.6.1.4-4, -5)
                int mean = (_gainHistory[0] + _gainHistory[1] + _gainHistory[2]) / 3;
                g1 = 4 * codes[CbGain + s] - 6 + Math.Clamp(mean, 6, 38);
            }
            else g1 = 4 * codes[CbGain + s];                                // Table 2.4.6.2.1-2
            PushGain(g1);
            bool negative = codes[CbSign + s] == 1;                          // Table 2.4.6.2.1-1
            int index = negative ? (codes[CbIndex + s] - 89) & 127 : codes[CbIndex + s];
            double gain = LinearGain(g1) * (negative ? -1 : 1);
            // 2.4.8.1.1: cd(n) = Ĝ c((n − Î) mod 128), n counted in the subframe
            for (int n = 0; n < length; n++) excitation[s * length + n] = gain * Codebook(codebook, (n - index) & 127);
            _lastGain = gain;
        }
        Good(rate, wq, smoothing: 0.0);
        InterpolatedLpc(lpc);
        _eighthRun = 0;
        (_lastLag, _lastPitchGain) = (lags[3], pitchGains[3]);
        return true;
    }

    // Rate 1/4 (2.4.11.2, step 4): false for a packet to erase
    bool QuarterFrame(int[] codes, double[] excitation, double[][] lpc)
    {
        if (AllZero(codes)) return false;
        var wq = VectorLsp(codes);
        // 2.4.8.7.3, Rate 1/4: the LSPs, then the five gains in dB (Table 2.4.6.2.1-2)
        if (wq[9] <= 0.70 || wq[9] >= 0.97) return false;
        for (int n = 3; n < 10; n++) if (Math.Abs(wq[n] - wq[n - 3]) < 0.08) return false;
        var g0 = new int[5];
        for (int s = 0; s < 5; s++) g0[s] = 4 * codes[CbGain + s];
        for (int s = 0; s < 4; s++) if (Math.Abs(g0[s + 1] - g0[s]) > 40) return false;
        for (int s = 0; s < 3; s++) if (Math.Abs(g0[s + 2] - 2 * g0[s + 1] + g0[s]) > 48) return false;

        // 2.4.6.2.2: Ĝ1 = Ĝ0, Ĝ = Ĝa, interpolated a 20-sample segment at a time (2.4.6.2.2-1)
        var g = new double[5];
        for (int s = 0; s < 5; s++) { PushGain(g0[s]); g[s] = LinearGain(g0[s]); }
        double[] segment = [g[0], 0.6 * g[0] + 0.4 * g[1], g[1], 0.2 * g[1] + 0.8 * g[2], 0.8 * g[2] + 0.2 * g[3], g[3], 0.4 * g[3] + 0.6 * g[4], g[4]];
        // 2.4.6.1.5, Table 2.4.6.1.5-1: the seed, MSB first, LSPV5[1..0], LSPV4[5..0], LSPV3[6..5], LSPV2[2..0], LSPV1[5..3]
        int seed = ((codes[Lsp + 4] & 3) << 14) | ((codes[Lsp + 3] & 63) << 8) | (((codes[Lsp + 2] >> 5) & 3) << 6)
            | ((codes[Lsp + 1] & 7) << 3) | ((codes[Lsp + 0] >> 3) & 7);
        var rnd = new double[20 + SamplesPerFrame];
        _bandPass.CopyTo(rnd, 0);
        Random(seed, rnd.AsSpan(20));
        // Table 2.4.8.1.2-1's FIR (its taps are symmetric), its state kept from the last Rate 1/4 frame; cd(n) has no
        // fractional bits (2.4.8.1.2)
        for (int n = 0; n < SamplesPerFrame; n++)
        {
            double filtered = 0;
            for (int k = 0; k < 21; k++) filtered += BrewQcelpTables.RandomBandPass[k] * rnd[n + 20 - k];
            excitation[n] = RoundHalfAway(segment[n / 20] * filtered);
        }
        rnd.AsSpan(SamplesPerFrame, 20).CopyTo(_bandPass);
        _lastGain = g[4];
        Good(Quarter, wq, smoothing: 0.0);
        InterpolatedLpc(lpc);
        _eighthRun = 0;
        (_lastLag, _lastPitchGain) = (0, 0);
        return true;
    }

    // Rate 1/8 (2.4.11.2, step 5): false for a packet to erase
    bool EighthFrame(int[] codes, double[] excitation, double[][] lpc)
    {
        // the first 16 bits as sent: CBSEED and LSP1-10 interleaved, then CBGAIN (Table 2.4.7.4-1); all ones is an
        // erasure (2.4.8.7.1, the second case), and they seed the excitation (2.4.8.1.3)
        int seed = 0;
        for (int k = 0; k < 16; k++)
        {
            var (code, bit) = Rate8Bits[k];
            seed = (seed << 1) | ((codes[code] >> bit) & 1);
        }
        if (seed == 0xFFFF) return false;

        // Figure 2.4.3.3.1-1: wq = Bias + Qw⁻¹(LSP) + 0.90625 (wq(previous) − Bias), then 2.4.3.3.2's ordering
        var wq = new double[10];
        for (int i = 0; i < 10; i++) wq[i] = Bias(i) + (codes[Lsp + i] == 1 ? LspStep : -LspStep) + LspPredictor * (_lspQuantized[i] - Bias(i));
        Order(wq);

        // 2.4.6.2.3: Ĝ1 = QG + PG, QG = 2 CBGAIN − 4 (Table 2.4.6.1.6-2), PG = FG2(round of the last two Ĝ1's mean)
        int sum = _gainHistory[0] + _gainHistory[1];
        int mean = (sum + 1) / 2;
        int predicted = mean <= 4 ? 4 : mean >= 59 ? 58 : mean - 1;
        int g1 = 2 * codes[CbGain] - 4 + predicted;
        PushGain(g1);
        double previous = Math.Abs(_lastGain), current = 0.5 * previous + 0.5 * LinearGain(g1);
        var rnd = new double[SamplesPerFrame];
        Random(seed, rnd);
        // 2.4.6.2.3-2: eighths of the way from Ĝ'(previous) to Ĝ'(current), a 20-sample segment at a time
        for (int n = 0; n < SamplesPerFrame; n++)
        {
            int step = n / 20 + 1;
            double gain = step == 8 ? current : (8 - step) / 8.0 * previous + step / 8.0 * current;
            excitation[n] = RoundHalfAway(gain * rnd[n]);
        }
        _lastGain = current;
        _eighthRun++;
        // 2.4.3.3.3-2 and Table 2.4.3.3.4-1, Rate 1/8: one LPC set for the frame, 0.375 previous and 0.625 current
        double smoothing = _eighthRun < 10 ? 0.125 : 0.9;
        Good(Eighth, wq, smoothing);
        var w = new double[10];
        for (int i = 0; i < 10; i++) w[i] = 0.375 * _previousLsp[i] + 0.625 * _lsp[i];
        var a = Lpc(w);
        for (int s = 0; s < 4; s++) lpc[s] = a;
        (_lastLag, _lastPitchGain) = (0, 0);
        return true;
    }

    // 2.4.8.7.1: an erasure decays the gain, the pitch and the LSPs toward their starting values
    void ErasedFrame(double[] excitation, int[] lags, double[] pitchGains, double[][] lpc)
    {
        Erasures++;
        _erasures++;
        int run = Math.Min(_erasures, 4) - 1;
        Array.Clear(excitation);
        Array.Clear(lags);
        Array.Clear(pitchGains);

        int g1 = Math.Max(_gainHistory[0] - ErasureGainDrop[run], 0);
        PushGain(g1);
        double previous = Math.Abs(_lastGain), current = 0.5 * previous + 0.5 * LinearGain(g1);
        _erasureSeed = (521 * _erasureSeed + 259) & 0xFFFF;
        int index = _erasureSeed >> 9;
        // 2.4.8.7.1-2, -3: quarters of the way a 40-sample segment at a time, Ĝs 1, Table 2.4.6.1-2's codebook
        for (int n = 0; n < SamplesPerFrame; n++)
        {
            int step = n / 40 + 1;
            double gain = step == 4 ? current : (4 - step) / 4.0 * previous + step / 4.0 * current;
            excitation[n] = gain * Codebook(BrewQcelpTables.FullCodebook, (n - index) & 127);
        }
        _lastGain = current;

        if (_lastRate is Full or Half)
        {
            _lastPitchGain = Math.Min(_lastPitchGain, ErasurePitchCeiling[run]);
            for (int s = 0; s < 4; s++) (lags[s], pitchGains[s]) = (_lastLag, _lastPitchGain);
        }
        else (_lastLag, _lastPitchGain) = (0, 0);

        // Figure 2.4.3.3.1-1 with no bits: the predictor's state decayed (Table 2.4.8.7.1-3), SM 0.875, and the frame
        // spoken with ŵ(previous) (Table 2.4.3.3.4-1)
        var wq = new double[10];
        for (int i = 0; i < 10; i++) wq[i] = Bias(i) + ErasureLspDecay[run] * LspPredictor * (_lspQuantized[i] - Bias(i));
        var a = Lpc(_lsp);
        for (int s = 0; s < 4; s++) lpc[s] = a;
        for (int i = 0; i < 10; i++) _lsp[i] = 0.875 * _lsp[i] + 0.125 * wq[i];
        wq.CopyTo(_lspQuantized, 0);
    }

    // 2.4.8.7.2: no excitation, the last pitch repeated (its gain at most 1), the last LSPs uninterpolated; no state but
    // the filters' moves
    void BlankFrame(int[] lags, double[] pitchGains, double[][] lpc)
    {
        for (int s = 0; s < 4; s++) (lags[s], pitchGains[s]) = (_lastLag, Math.Min(_lastPitchGain, 1.0));
        var a = Lpc(_lsp);
        for (int s = 0; s < 4; s++) lpc[s] = a;
    }

    // a good packet of Rate 1/8 or more: the LSPs low-pass filtered (2.4.3.3.3-1) into ŵ, the last ŵ kept for the
    // interpolation, wq kept for the predictor
    void Good(int rate, double[] wq, double smoothing)
    {
        _lsp.CopyTo(_previousLsp, 0);
        for (int i = 0; i < 10; i++) _lsp[i] = smoothing * _lsp[i] + (1 - smoothing) * wq[i];
        wq.CopyTo(_lspQuantized, 0);
        _lastRate = rate;
        _erasures = 0;
    }

    // Table 2.4.3.3.4-1, Rates 1, 1/2 and 1/4: a quarter, a half, three quarters and all of the way from ŵ(previous) to
    // ŵ(current) for the four 40-sample subframes, after Good
    void InterpolatedLpc(double[][] lpc)
    {
        var w = new double[10];
        for (int s = 0; s < 4; s++)
        {
            double weight = (s + 1) / 4.0;
            for (int i = 0; i < 10; i++) w[i] = (1 - weight) * _previousLsp[i] + weight * _lsp[i];
            lpc[s] = Lpc(w);
        }
    }

    // ---- synthesis (2.4.8.2 to 2.4.8.6) ----

    void Synthesize(double[] excitation, int[] lags, double[] pitchGains, double[][] lpc, Span<short> pcm)
    {
        var formant = new double[40];
        var post = new double[40];
        for (int s = 0; s < 4; s++)
        {
            int from = s * 40;
            int lag = lags[s];
            double b = pitchGains[s], prefilterGain = 0.5 * Math.Min(b, 1.0);   // 2.4.8.3-1
            double energyIn = 0, energyOut = 0;
            for (int n = from; n < from + 40; n++)
            {
                // 2.4.5.2-1: p(n) = b̂ p(n − L̂) + cd(n), then the pre-filter 1/P'(z) on p(n)
                double p = excitation[n] + b * Past(_pitch, n, lag);
                _pitch[History + n] = p;
                double pre = p + prefilterGain * Past(_prefilter, n, lag);
                _prefilter[History + n] = pre;
                energyIn += p * p;
                energyOut += pre * pre;
            }
            // 2.4.8.3-4, -5: the pre-filter's output brought back to its input's energy
            double gainControl = energyOut > 0 ? Math.Sqrt(energyIn / energyOut) : 1.0;
            var a = lpc[s];
            for (int n = 0; n < 40; n++)
            {
                // 1/A(z): yd(n) = p'd(n) + Σ âi yd(n − i) (2.4.8.4)
                double y = gainControl * _prefilter[History + from + n];
                for (int i = 0; i < 10; i++) y += a[i] * _formant[i];
                Shift(_formant, y);
                formant[n] = y;
            }
            // 2.4.8.6-1, -2: A(z/0.625) / A(z/0.775), then B(z) = 1 / (1 + 0.3 z⁻¹)
            double energyY = 0, energyPost = 0;
            for (int n = 0; n < 40; n++)
            {
                double zero = formant[n], scaleZero = 1, scalePole = 1, pole;
                double sumZero = 0, sumPole = 0;
                for (int i = 0; i < 10; i++)
                {
                    scaleZero *= PostZero;
                    scalePole *= PostPole;
                    sumZero += a[i] * scaleZero * _postZeros[i];
                    sumPole += a[i] * scalePole * _postPoles[i];
                }
                Shift(_postZeros, zero);
                pole = zero - sumZero + sumPole;
                Shift(_postPoles, pole);
                _tilt = pole - Tilt * _tilt;
                post[n] = _tilt;
                energyY += zero * zero;
                energyPost += _tilt * _tilt;
            }
            // 2.4.8.6-5 to -7: the postfilter's gain, smoothed from one 40-sample subframe to the next
            double gain = energyPost > 0 ? Math.Sqrt(energyY / energyPost) : 1.0;
            _scale = 0.9375 * _scale + 0.0625 * gain;
            for (int n = 0; n < 40; n++)
            {
                // the 14-bit speech of 2.4.2.1.1 widened to 16 bits
                double sample = RoundHalfAway(4 * _scale * post[n]);
                pcm[from + n] = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
            }
        }
        // keep the last History samples of both pitch memories for the next frame
        Array.Copy(_pitch, SamplesPerFrame, _pitch, 0, History);
        Array.Copy(_prefilter, SamplesPerFrame, _prefilter, 0, History);
    }

    // p(n − L̂) from a pitch memory, L̂ given doubled: an integer lag reads one sample, a fractional one the 8-tap
    // interpolation of 2.4.5.2-2 around L̂ − 0.5; no lag reads 0
    static double Past(double[] memory, int n, int lag)
    {
        if (lag == 0) return 0;
        int at = History + n;
        if ((lag & 1) == 0) return memory[at - lag / 2];
        int whole = lag / 2;                      // L̂ − 0.5
        double sum = 0;
        for (int i = -4; i <= 3; i++) sum += HammSinc[i + 4] * memory[at + i - whole];
        return sum;
    }

    // ---- LSPs and LPC (2.4.3.3) ----

    // 2.4.3.3.1: wq from the five VQ codebooks, each pair added to the last frequency (Tables 2.4.3.2.6.3-1 to -5,
    // quantized to 14 fractional bits by 2.4.3.2.6.3-1)
    static double[] VectorLsp(int[] codes)
    {
        var wq = new double[10];
        double last = 0;
        for (int k = 0; k < 5; k++)
        {
            var table = k switch
            {
                0 => BrewQcelpTables.LspVq1,
                1 => BrewQcelpTables.LspVq2,
                2 => BrewQcelpTables.LspVq3,
                3 => BrewQcelpTables.LspVq4,
                _ => BrewQcelpTables.LspVq5,
            };
            int row = codes[Lsp + k];
            wq[2 * k] = last + Quantize(table[2 * row], 10000, 16384);
            wq[2 * k + 1] = wq[2 * k] + Quantize(table[2 * row + 1], 10000, 16384);
            last = wq[2 * k + 1];
        }
        return wq;
    }

    // 2.4.3.3.2: the frequencies kept in order and 0.02 apart, upward from 0 then downward from 1
    static void Order(double[] wq)
    {
        double below = 0;
        for (int i = 0; i < 10; i++)
        {
            if (wq[i] - below < LspMinimum) wq[i] = below + LspMinimum;
            below = wq[i];
        }
        double above = 1.0;
        for (int i = 9; i >= 0; i--)
        {
            if (above - wq[i] < LspMinimum) wq[i] = above - LspMinimum;
            above = wq[i];
        }
    }

    // 2.4.3.3.5, 2.4.3.3.6: P(z) from the odd frequencies, Q(z) from the even ones, A(z) = (P + Q) / 2 = 1 − Σ a'i z⁻ⁱ,
    // and âi = βⁱ a'i
    static double[] Lpc(double[] w)
    {
        var p = new double[12];
        var q = new double[12];
        (p[0], p[1], q[0], q[1]) = (1, 1, 1, -1);
        int degree = 1;
        for (int j = 0; j < 5; j++)
        {
            Multiply(p, degree, -2 * CosPi(w[2 * j]));
            Multiply(q, degree, -2 * CosPi(w[2 * j + 1]));
            degree += 2;
        }
        var a = new double[10];
        double power = 1;
        for (int i = 1; i <= 10; i++)
        {
            power *= Beta;
            a[i - 1] = -(p[i] + q[i]) / 2 * power;
        }
        return a;
    }

    // poly × (1 + c z⁻¹ + z⁻²), in place, for a polynomial of the given degree
    static void Multiply(double[] poly, int degree, double c)
    {
        for (int k = degree + 2; k >= 0; k--)
        {
            double v = poly[k];
            if (k >= 1) v += c * poly[k - 1];
            if (k >= 2) v += poly[k - 2];
            poly[k] = v;
        }
    }

    // ---- helpers ----

    // Biasi = i / (P + 1), P = 10 (2.4.3.2.7-1), i counted from 1
    static double Bias(int i) => (i + 1) / 11.0;

    // Table 2.4.6.2.1-3, kept in eighths
    static double LinearGain(int g1) => BrewQcelpTables.GainEighths[g1] / 8.0;

    // Tables 2.4.6.1-1 and -2, quantized to 13 fractional bits (2.4.6.1-1)
    static double Codebook(short[] table, int n) => Quantize(table[n], 100, 8192);

    // round(value / unit × scale) / scale, the tables' fixed point; ties cannot occur for these units
    static double Quantize(int value, int unit, int scale)
    {
        long scaled = (long)value * scale, half = unit / 2;
        long rounded = scaled >= 0 ? (scaled + half) / unit : -((-scaled + half) / unit);
        return rounded / (double)scale;
    }

    // 2.4.8.1.2's generator: decrv = (521 decrv + 259) mod 2¹⁶, as a signed 16-bit value times √1.887 / 32768
    static void Random(int seed, Span<double> rnd)
    {
        double scale = Math.Sqrt(1.887) / 32768.0;
        int value = seed;
        for (int n = 0; n < rnd.Length; n++)
        {
            value = (521 * value + 259) & 0xFFFF;
            rnd[n] = (short)value * scale;
        }
    }

    void PushGain(int g1)
    {
        (_gainHistory[2], _gainHistory[1], _gainHistory[0]) = (_gainHistory[1], _gainHistory[0], g1);
    }

    static bool AllZero(int[] codes)
    {
        foreach (int code in codes) if (code != 0) return false;
        return true;
    }

    static void Shift(double[] memory, double newest)
    {
        Array.Copy(memory, 0, memory, 1, memory.Length - 1);
        memory[0] = newest;
    }

    static double RoundHalfAway(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    // the transmission codes from a packet, its first bit the first byte's MSB; true when a reserved bit is set
    static bool Unpack((int Code, int Bit)[] bits, ReadOnlySpan<byte> payload, int[] codes)
    {
        bool reserved = false;
        for (int k = 0; k < bits.Length; k++)
        {
            int bit = (payload[k >> 3] >> (7 - (k & 7))) & 1;
            var (code, at) = bits[k];
            if (code == Reserved) reserved |= bit == 1;
            else codes[code] |= bit << at;
        }
        return reserved;
    }

    /// <summary>A packing table's text (<see cref="BrewQcelpTables"/>) as each bit's code and bit, first sent
    /// first.</summary>
    internal static (int Code, int Bit)[] Packing(string table)
    {
        var tokens = table.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bits = new (int Code, int Bit)[tokens.Length];
        for (int k = 0; k < tokens.Length; k++)
        {
            string token = tokens[k];
            if (token == "RESERVED") { bits[k] = (Reserved, 0); continue; }
            int open = token.IndexOf('['), digits = open;
            while (digits > 0 && char.IsAsciiDigit(token[digits - 1])) digits--;
            string name = token[..digits];
            // a code numbered from 1 (LSPV3, CBGAIN16) takes that slot of its group; CBSEED has no number
            int number = digits == open ? 0 : int.Parse(token[digits..open], System.Globalization.CultureInfo.InvariantCulture) - 1;
            int bit = token[open + 1] - '0';
            int code = name switch
            {
                "LSPV" or "LSP" => Lsp,
                "PLAG" => Plag,
                "PFRAC" => Pfrac,
                "PGAIN" => Pgain,
                "CINDEX" => CbIndex,
                "CBGAIN" => CbGain,
                "CBSIGN" => CbSign,
                "CBSEED" => CbSeed,
                _ => throw new InvalidDataException($"packing token '{token}': no such code"),
            };
            bits[k] = (code + number, bit);
        }
        return bits;
    }

    // cos(πt) by its Taylor series around 0 on [0, π/2], after folding t into [0, 1/2]: the same bits on every machine
    internal static double CosPi(double t)
    {
        t = Math.Abs(t);
        t -= 2.0 * Math.Floor(t / 2.0);
        if (t > 1.0) t = 2.0 - t;
        bool negate = t > 0.5;
        if (negate) t = 1.0 - t;
        double x = t * Math.PI, x2 = x * x, sum = 0;
        for (int k = CosTerms - 1; k >= 0; k--) sum = sum * x2 + CosSeries[k];
        return negate ? -sum : sum;
    }

    static double[] BuildCosSeries()
    {
        var series = new double[CosTerms];
        series[0] = 1;
        for (int k = 1; k < CosTerms; k++) series[k] = -series[k - 1] / ((2 * k - 1) * (2 * k));
        return series;
    }

    // hammsinc(x) = sin(πx) / (πx) × (0.5 + 0.46 cos(πx / 4)) at x = i + 0.5, i = −4 … 3 (2.4.5.2-3): sin(πx) is
    // (−1)ⁱ there
    static double[] BuildHammSinc()
    {
        var taps = new double[8];
        for (int i = -4; i <= 3; i++)
        {
            double x = i + 0.5, sign = (i & 1) == 0 ? 1 : -1;
            taps[i + 4] = sign / (Math.PI * x) * (0.5 + 0.46 * CosPi(x / 4));
        }
        return taps;
    }
}
