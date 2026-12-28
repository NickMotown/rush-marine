using System.Buffers.Binary;
using System.Text;

namespace Core.Games.ClassicBrew;

/// <summary>
/// A QCP file (RFC 3625, section 3: <c>RIFF</c> of form <c>QLCM</c>, then the chunks <c>fmt </c>, <c>vrat</c> and
/// <c>data</c>), the container of the game's seven QCELP-13K sounds (docs/findings/rushmarine-2026-12.md, "The
/// sounds"). Only QCELP-13K's two codec GUIDs are read; the optional chunks (<c>labl</c>,
/// <c>offs</c>, <c>cnfg</c>, <c>text</c>) are skipped. Anything else is refused, naming it.
/// </summary>
public sealed class BrewQlcm
{
    /// <summary>QCELP-13K's two codec GUIDs (RFC 3625, section 3, <c>codec-guid</c>).</summary>
    public static readonly Guid Qcelp13K = new("5E7F6D41-B115-11D0-BA91-00805FB4B97E"), Qcelp13KAlternate = new("5E7F6D42-B115-11D0-BA91-00805FB4B97E");

    /// <summary>One packet: its rate octet (4 Rate 1, 3 Rate 1/2, 2 Rate 1/4, 1 Rate 1/8, 0 blank, as the rate map
    /// names them) and the bytes after it.</summary>
    public sealed record Packet(int Rate, byte[] Payload);

    // the fmt chunk's fields up to its five reserved words (RFC 3625, section 3, "codec-info"): major, minor, the GUID,
    // the version, the 80-byte name, five u16, num-rates, eight rate-map entries, five reserved u32
    const int FmtLength = 2 + 16 + 2 + 80 + 5 * 2 + 4 + 8 * 2 + 5 * 4;

    public Guid Codec { get; }
    public int CodecVersion { get; }
    public string CodecName { get; }
    public int AverageBitsPerSecond { get; }

    /// <summary>The largest packet, in bytes, its rate octet included.</summary>
    public int PacketSize { get; }

    /// <summary>Samples a packet decodes to.</summary>
    public int BlockSize { get; }
    public int SampleRate { get; }
    public int SampleSize { get; }

    /// <summary>The rate map: each rate octet the file uses and the bytes that follow it.</summary>
    public IReadOnlyDictionary<int, int> RateSizes { get; }

    /// <summary>vrat's flag: 0 for packets of <see cref="PacketSize"/> bytes each, else each packet's size follows from
    /// its rate octet.</summary>
    public uint VariableRate { get; }

    /// <summary>The packets, as many as vrat's <c>size-in-packets</c> says.</summary>
    public IReadOnlyList<Packet> Packets { get; }

    BrewQlcm(Guid codec, int version, string name, int bps, int packetSize, int blockSize, int sampleRate, int sampleSize,
        IReadOnlyDictionary<int, int> rateSizes, uint variableRate, IReadOnlyList<Packet> packets)
    {
        (Codec, CodecVersion, CodecName, AverageBitsPerSecond) = (codec, version, name, bps);
        (PacketSize, BlockSize, SampleRate, SampleSize) = (packetSize, blockSize, sampleRate, sampleSize);
        (RateSizes, VariableRate, Packets) = (rateSizes, variableRate, packets);
    }

    public static BrewQlcm Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file.Slice(8, 4).SequenceEqual("QLCM"u8))
            throw new InvalidDataException("not a QCP file: its RIFF header of form QLCM is missing");
        long riffEnd = 8 + (long)BinaryPrimitives.ReadUInt32LittleEndian(file[4..]);
        if (riffEnd > file.Length) throw new InvalidDataException($"a RIFF size of {riffEnd - 8} bytes, past the file's {file.Length}");

        int fmt = -1, fmtSize = 0, vrat = -1, vratSize = 0, data = -1, dataSize = 0;
        for (int at = 12; at < riffEnd;)
        {
            if (at + 8 > riffEnd) throw new InvalidDataException($"a chunk header cut by the file's end at 0x{at:x}");
            var id = file.Slice(at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            if (at + 8 + size > riffEnd) throw new InvalidDataException($"chunk '{Encoding.ASCII.GetString(id)}' of {size} bytes past the file's end");
            if (id.SequenceEqual("fmt "u8)) (fmt, fmtSize) = (at + 8, (int)size);
            else if (id.SequenceEqual("vrat"u8)) (vrat, vratSize) = (at + 8, (int)size);
            else if (id.SequenceEqual("data"u8)) (data, dataSize) = (at + 8, (int)size);
            // a chunk of odd size is followed by one pad byte (RFC 3625, section 3, "pad")
            at += 8 + (int)size + (int)(size & 1);
        }
        if (fmt < 0) throw new InvalidDataException("a QCP file with no 'fmt ' chunk");
        if (vrat < 0) throw new InvalidDataException("a QCP file with no 'vrat' chunk");
        if (data < 0) throw new InvalidDataException("a QCP file with no 'data' chunk");
        if (fmtSize < FmtLength) throw new InvalidDataException($"a 'fmt ' chunk of {fmtSize} bytes, under the {FmtLength} it must hold");
        if (vratSize < 8) throw new InvalidDataException($"a 'vrat' chunk of {vratSize} bytes, under the 8 it must hold");

        var f = file.Slice(fmt, fmtSize);
        if (f[0] != 1) throw new InvalidDataException($"a QCP file of major version {f[0]}: only 1 (QCELP-13K and EVRC) is read");
        var codec = new Guid(f.Slice(2, 16));
        if (codec != Qcelp13K && codec != Qcelp13KAlternate) throw new InvalidDataException($"codec {codec}: only QCELP-13K is decoded");
        int version = BinaryPrimitives.ReadUInt16LittleEndian(f[18..]);
        var nameBytes = f.Slice(20, 80);
        int nul = nameBytes.IndexOf((byte)0);
        string name = Encoding.ASCII.GetString(nul < 0 ? nameBytes : nameBytes[..nul]);
        int bps = BinaryPrimitives.ReadUInt16LittleEndian(f[100..]);
        int packetSize = BinaryPrimitives.ReadUInt16LittleEndian(f[102..]);
        int blockSize = BinaryPrimitives.ReadUInt16LittleEndian(f[104..]);
        int sampleRate = BinaryPrimitives.ReadUInt16LittleEndian(f[106..]);
        int sampleSize = BinaryPrimitives.ReadUInt16LittleEndian(f[108..]);
        uint numRates = BinaryPrimitives.ReadUInt32LittleEndian(f[110..]);
        if (numRates > 8) throw new InvalidDataException($"a rate map of {numRates} entries, over the 8 it holds");
        var rateSizes = new SortedDictionary<int, int>();
        for (int k = 0; k < numRates; k++)
        {
            // each entry: the size that follows the rate octet, then the rate octet (RFC 3625, "rate-map-entry")
            int entrySize = f[114 + 2 * k], entryRate = f[115 + 2 * k];
            if (!rateSizes.TryAdd(entryRate, entrySize)) throw new InvalidDataException($"rate {entryRate} twice in the rate map");
        }

        uint variableRate = BinaryPrimitives.ReadUInt32LittleEndian(file[vrat..]);
        long count = BinaryPrimitives.ReadUInt32LittleEndian(file[(vrat + 4)..]);
        if (variableRate >= 0xFFFF0000) throw new InvalidDataException($"a vrat flag of 0x{variableRate:x8}: its special meanings are not read");

        var body = file.Slice(data, dataSize);
        var packets = new List<Packet>();
        int p = 0;
        while (p < body.Length)
        {
            int rate = body[p], size;
            if (variableRate == 0) size = packetSize - 1;
            else if (!rateSizes.TryGetValue(rate, out size)) throw new InvalidDataException($"packet {packets.Count}: rate octet {rate} at 0x{data + p:x}, not in the rate map");
            if (size < 0 || p + 1 + size > body.Length) throw new InvalidDataException($"packet {packets.Count}: {size} bytes past the data's end");
            packets.Add(new Packet(rate, body.Slice(p + 1, size).ToArray()));
            p += 1 + size;
        }
        if (packets.Count != count) throw new InvalidDataException($"{packets.Count} packets in the data, where vrat says {count}");
        return new BrewQlcm(codec, version, name, bps, packetSize, blockSize, sampleRate, sampleSize, rateSizes, variableRate, packets);
    }
}
