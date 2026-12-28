using System.Buffers.Binary;
using System.Text;

namespace Core.Games.ClassicBrew;

/// <summary>
/// A General MIDI sound bank read for the phone's synthesizer: a SoundFont 2 file (the
/// SoundFont 2.04 specification: a RIFF <c>sfbk</c>, its <c>pdta</c> lists of presets, instruments and sample
/// headers, its <c>sdta</c> 16-bit samples). Only the presets asked for are kept, each as its regions: a preset zone
/// met with an instrument zone, their generators combined as the specification says (section 9.4: an instrument's
/// local zone over its global one, the preset's added), and only the samples those regions play are read from the
/// file. Modulators and the 24-bit sample extension are not read (docs/invented-values.md, "The synthesizer").
/// </summary>
public sealed class BrewSoundBank
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>The specification's generator numbers (section 8.1.2) the synthesizer reads.</summary>
    public const int GenStartOffset = 0, GenEndOffset = 1, GenLoopStartOffset = 2, GenLoopEndOffset = 3, GenStartCoarse = 4,
        GenFilterFc = 8, GenFilterQ = 9, GenEndCoarse = 12, GenDelayVolEnv = 33, GenAttackVolEnv = 34, GenHoldVolEnv = 35,
        GenDecayVolEnv = 36, GenSustainVolEnv = 37, GenReleaseVolEnv = 38, GenKeyToHold = 39, GenKeyToDecay = 40,
        GenInstrument = 41, GenKeyRange = 43, GenVelRange = 44, GenLoopStartCoarse = 45, GenAttenuation = 48,
        GenLoopEndCoarse = 50, GenCoarseTune = 51, GenFineTune = 52, GenSampleId = 53, GenSampleModes = 54,
        GenScaleTuning = 56, GenExclusiveClass = 57, GenRootKey = 58;

    /// <summary>How many generators the specification numbers (0 to 60).</summary>
    public const int Generators = 61;

    /// <summary>The bank a General MIDI percussion preset is in (the specification, section 7.2).</summary>
    public const int PercussionBank = 128;

    /// <summary>A sample: its frames (16-bit, one channel), where its loop starts and ends in them, its rate, the key
    /// it was recorded at and its correction in cents.</summary>
    public sealed record Sample(string Name, short[] Frames, int LoopStart, int LoopEnd, int Rate, int OriginalKey, int Correction);

    /// <summary>A region of a preset: the keys and velocities it plays, its sample and its generators' final values,
    /// by generator number (the preset's amounts added to the instrument's).</summary>
    public sealed record Region(int KeyLow, int KeyHigh, int VelLow, int VelHigh, Sample Sample, int[] Gen)
    {
        public bool Plays(int key, int velocity) => key >= KeyLow && key <= KeyHigh && velocity >= VelLow && velocity <= VelHigh;
    }

    /// <summary>A preset: its name and regions.</summary>
    public sealed record Preset(string Name, int Bank, int Program, IReadOnlyList<Region> Regions);

    readonly Dictionary<(int Bank, int Program), Preset> _presets = new();

    /// <summary>The bank's name (its INFO list's INAM), empty when it has none.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The presets kept, by bank and program.</summary>
    public IReadOnlyDictionary<(int Bank, int Program), Preset> Presets => _presets;

    /// <summary>The bytes of the samples kept.</summary>
    public long SampleBytes { get; private set; }

    /// <summary>Reads the file at <paramref name="path"/>, keeping the presets of <paramref name="wanted"/> it holds
    /// (bank and program; one it lacks is named in the log, and its notes are not played).</summary>
    public static BrewSoundBank Load(string path, IReadOnlyCollection<(int Bank, int Program)> wanted)
    {
        using var file = File.OpenRead(path);
        var bank = Read(file, wanted, path);
        Log.Info("brew:soundbank", new { path, name = bank.Name, fileBytes = file.Length, presets = bank._presets.Count, wanted = wanted.Count, sampleBytes = bank.SampleBytes });
        return bank;
    }

    /// <summary>Reads a sound bank from <paramref name="file"/> (seekable), named <paramref name="name"/> in a refusal.</summary>
    public static BrewSoundBank Read(Stream file, IReadOnlyCollection<(int Bank, int Program)> wanted, string name = "the sound bank")
    {
        var head = new byte[12];
        file.ReadExactly(head);
        if (!head.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !head.AsSpan(8, 4).SequenceEqual("sfbk"u8))
            throw new InvalidDataException($"{name} is not a SoundFont 2 file: its RIFF sfbk header is missing");
        long end = Math.Min(file.Length, 8 + (long)BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)));
        var chunks = new Dictionary<string, (long Offset, long Size)>();
        long at = 12;
        while (at + 8 <= end)
        {
            var (id, size) = ChunkHead(file, at);
            if (id == "LIST")
            {
                long inner = at + 12, listEnd = Math.Min(end, at + 8 + size);
                while (inner + 8 <= listEnd)
                {
                    var (subId, subSize) = ChunkHead(file, inner);
                    chunks[subId] = (inner + 8, subSize);
                    inner += 8 + subSize + (subSize & 1);
                }
            }
            at += 8 + size + (size & 1);
        }
        foreach (string need in new[] { "phdr", "pbag", "pgen", "inst", "ibag", "igen", "shdr", "smpl" })
            if (!chunks.ContainsKey(need)) throw new InvalidDataException($"{name} has no {need} chunk: not a whole SoundFont 2 file");
        var bank = new BrewSoundBank();
        if (chunks.TryGetValue("INAM", out var inam)) bank.Name = Text(Bytes(file, inam.Offset, (int)Math.Min(inam.Size, 256)));
        byte[] phdr = Whole(file, chunks["phdr"]), pbag = Whole(file, chunks["pbag"]), pgen = Whole(file, chunks["pgen"]);
        byte[] inst = Whole(file, chunks["inst"]), ibag = Whole(file, chunks["ibag"]), igen = Whole(file, chunks["igen"]);
        byte[] shdr = Whole(file, chunks["shdr"]);
        var samples = new Dictionary<int, Sample>();
        // the last record of phdr, inst and shdr is the terminal one, which only ends the one before it
        for (int p = 0; p + 1 < phdr.Length / 38; p++)
        {
            int program = U16(phdr, p * 38 + 20), bankNumber = U16(phdr, p * 38 + 22);
            if (!wanted.Contains((bankNumber, program)) || bank._presets.ContainsKey((bankNumber, program))) continue;
            var regions = new List<Region>();
            int[]? presetGlobal = null;
            for (int bag = U16(phdr, p * 38 + 24); bag < U16(phdr, (p + 1) * 38 + 24); bag++)
            {
                var presetZone = Zone(pbag, pgen, bag, presetGlobal, 0);
                if (!presetZone.Set[GenInstrument])
                {
                    presetGlobal ??= presetZone.Amount;
                    continue;
                }
                int instrument = presetZone.Amount[GenInstrument];
                if (instrument + 1 >= inst.Length / 22) throw new InvalidDataException($"{name}: preset {bankNumber}:{program} names instrument {instrument}, past the {inst.Length / 22 - 1} it holds");
                int[]? instrumentGlobal = null;
                for (int ib = U16(inst, instrument * 22 + 20); ib < U16(inst, (instrument + 1) * 22 + 20); ib++)
                {
                    var zone = Zone(ibag, igen, ib, instrumentGlobal, 1);
                    if (!zone.Set[GenSampleId])
                    {
                        instrumentGlobal ??= zone.Amount;
                        continue;
                    }
                    var region = Combine(presetZone.Amount, zone.Amount);
                    if (region.KeyLow > region.KeyHigh || region.VelLow > region.VelHigh) continue;
                    int id = zone.Amount[GenSampleId] & 0xFFFF;
                    if (!samples.TryGetValue(id, out var sample))
                    {
                        sample = ReadSample(file, shdr, id, chunks["smpl"], name);
                        samples[id] = sample;
                        bank.SampleBytes += sample.Frames.Length * 2L;
                    }
                    regions.Add(new Region(region.KeyLow, region.KeyHigh, region.VelLow, region.VelHigh, sample, region.Gen));
                }
            }
            bank._presets[(bankNumber, program)] = new Preset(Text(phdr.AsSpan(p * 38, 20)), bankNumber, program, regions);
        }
        foreach (var missing in wanted.Where(w => !bank._presets.ContainsKey(w)).OrderBy(w => w.Bank).ThenBy(w => w.Program))
            Log.Warn("brew:soundbank-preset-missing", new { name, bank = missing.Bank, program = missing.Program, why = "the sound bank has no such preset: its notes are not played" });
        return bank;
    }

    /// <summary>A generator's value when no zone sets it (the specification, section 8.1.3).</summary>
    public static int Default(int generator) => generator switch
    {
        GenFilterFc => 13500,
        GenDelayVolEnv or GenAttackVolEnv or GenHoldVolEnv or GenDecayVolEnv or GenReleaseVolEnv => -12000,
        GenKeyRange or GenVelRange => 0x7F00,
        GenScaleTuning => 100,
        GenRootKey => -1,
        _ => 0,
    };

    // a zone's generators over its global zone's (or the defaults, for an instrument): the amounts and which are set;
    // level 0 a preset's (its amounts are offsets, starting from 0), 1 an instrument's
    static (int[] Amount, bool[] Set) Zone(byte[] bags, byte[] gens, int bag, int[]? global, int level)
    {
        var amount = new int[Generators];
        var set = new bool[Generators];
        if (global is not null) global.CopyTo(amount, 0);
        else
            for (int g = 0; g < Generators; g++) amount[g] = level == 1 || g is GenKeyRange or GenVelRange ? Default(g) : 0;
        if ((bag + 1) * 4 + 2 > bags.Length) throw new InvalidDataException($"a zone numbered {bag}, past the bag list's {bags.Length / 4}");
        for (int g = U16(bags, bag * 4); g < U16(bags, (bag + 1) * 4); g++)
        {
            if (g * 4 + 4 > gens.Length) throw new InvalidDataException($"a generator numbered {g}, past the list's {gens.Length / 4}");
            int op = U16(gens, g * 4);
            if (op >= Generators) continue;
            // ranges keep their two bytes; every other amount is signed
            amount[op] = op is GenKeyRange or GenVelRange or GenSampleId or GenInstrument ? U16(gens, g * 4 + 2) : (short)U16(gens, g * 4 + 2);
            set[op] = true;
        }
        return (amount, set);
    }

    // a preset zone's amounts added to an instrument zone's (section 9.4), the ranges met; the generators a preset
    // cannot hold (section 8.1.2: the sample's offsets, modes, exclusive class and root key) stay the instrument's
    static (int KeyLow, int KeyHigh, int VelLow, int VelHigh, int[] Gen) Combine(int[] preset, int[] instrument)
    {
        var gen = (int[])instrument.Clone();
        for (int g = 0; g < Generators; g++)
        {
            if (g is GenKeyRange or GenVelRange or GenInstrument or GenSampleId or GenSampleModes or GenExclusiveClass or GenRootKey
                or GenStartOffset or GenEndOffset or GenLoopStartOffset or GenLoopEndOffset or GenStartCoarse or GenEndCoarse
                or GenLoopStartCoarse or GenLoopEndCoarse) continue;
            gen[g] += preset[g];
        }
        int keyLow = Math.Max(preset[GenKeyRange] & 0xFF, instrument[GenKeyRange] & 0xFF), keyHigh = Math.Min(preset[GenKeyRange] >> 8, instrument[GenKeyRange] >> 8);
        int velLow = Math.Max(preset[GenVelRange] & 0xFF, instrument[GenVelRange] & 0xFF), velHigh = Math.Min(preset[GenVelRange] >> 8, instrument[GenVelRange] >> 8);
        return (keyLow, keyHigh, velLow, velHigh, gen);
    }

    // sample header id (46 bytes: name, start, end, loop start, loop end, rate, original key, correction, link, type),
    // its frames read from the smpl chunk
    static Sample ReadSample(Stream file, byte[] shdr, int id, (long Offset, long Size) smpl, string name)
    {
        if (id + 1 >= shdr.Length / 46) throw new InvalidDataException($"{name}: sample {id}, past the {shdr.Length / 46 - 1} it holds");
        int o = id * 46;
        long start = U32(shdr, o + 20), end = U32(shdr, o + 24), loopStart = U32(shdr, o + 28), loopEnd = U32(shdr, o + 32);
        if (end < start || end * 2 > smpl.Size) throw new InvalidDataException($"{name}: sample {id} runs from frame {start} to {end}, outside the {smpl.Size / 2} frames it holds");
        byte[] bytes = Bytes(file, smpl.Offset + start * 2, (int)((end - start) * 2));
        var frames = new short[bytes.Length / 2];
        for (int k = 0; k < frames.Length; k++) frames[k] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(k * 2));
        int key = shdr[o + 40];
        // an original key of 255 says the sample has no pitch: 60 is taken (section 7.10)
        return new Sample(Text(shdr.AsSpan(o, 20)), frames, (int)Math.Clamp(loopStart - start, 0L, (long)frames.Length), (int)Math.Clamp(loopEnd - start, 0L, (long)frames.Length),
            (int)U32(shdr, o + 36), key > 127 ? 60 : key, (sbyte)shdr[o + 41]);
    }

    static (string Id, long Size) ChunkHead(Stream file, long at)
    {
        byte[] head = Bytes(file, at, 8);
        return (Encoding.ASCII.GetString(head, 0, 4), BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)));
    }

    static byte[] Whole(Stream file, (long Offset, long Size) chunk) => Bytes(file, chunk.Offset, (int)chunk.Size);

    static byte[] Bytes(Stream file, long offset, int count)
    {
        var bytes = new byte[count];
        file.Position = offset;
        file.ReadExactly(bytes);
        return bytes;
    }

    static int U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

    static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));

    static string Text(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.IndexOf((byte)0);
        return Encoding.ASCII.GetString(length < 0 ? bytes : bytes[..length]).TrimEnd();
    }
}
