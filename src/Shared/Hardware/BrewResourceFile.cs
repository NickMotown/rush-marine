using System.Buffers.Binary;
using System.Text;

namespace Core.Games.ClassicBrew;

/// <summary>One resource of a <see cref="BrewResourceFile"/>: its type, its id, and where its bytes lie in the file.</summary>
public sealed record BrewResource(ushort Type, uint Id, int Offset, int Length);

/// <summary>
/// A BREW resource container, the layout of both an applet's <c>.mif</c> (its name, author, version, icons, class id)
/// and its <c>.bar</c> (the game's pictures, songs, sounds and text). Read from Rush Marine's own files
/// (docs/findings/rushmarine-2026-12.md, "The resource container"): every field below is
/// checked against the file's size and offsets on the player's four copies, never taken from a header we were given.
/// </summary>
public sealed class BrewResourceFile
{
    /// <summary>The first halfword of every container read (both <c>.mif</c> files, both <c>.bar</c> files).</summary>
    public const ushort Magic = 0x0011;

    /// <summary>A UTF-16 string, little-endian, after a BOM (<c>FF FE</c>): the MIF's name, author, version.</summary>
    public const ushort TypeString = 0x0001;

    /// <summary>A picture: a halfword giving the length of itself and the MIME type that follows (NUL-ended), then
    /// the picture's own bytes (every one read is <c>image/png</c>).</summary>
    public const ushort TypeImage = 0x0006;

    /// <summary>Raw bytes: the MIF's applet records, and the game's text, MIDI songs and QCELP sounds.</summary>
    public const ushort TypeRaw = 0x5000;

    const int HeaderSize = 0x20, TypeEntrySize = 8;

    readonly byte[] _bytes;

    /// <summary>Every resource, in the file's order (its types in turn, each type's ids ascending).</summary>
    public IReadOnlyList<BrewResource> Resources { get; }

    BrewResourceFile(byte[] bytes, IReadOnlyList<BrewResource> resources)
    {
        _bytes = bytes;
        Resources = resources;
    }

    /// <summary>Reads a container from its file.</summary>
    public static BrewResourceFile Load(string path) => Parse(File.ReadAllBytes(path), path);

    /// <summary>Reads a container from its bytes; <paramref name="name"/> names it in an error.</summary>
    public static BrewResourceFile Parse(byte[] bytes, string name = "the container")
    {
        // Header: u16 magic, u16 1, u16 1, u16 types; u32 type table, its size; u32 offset table, resources;
        // u32 data start, data size (all little-endian, ARM's order)
        if (bytes.Length < HeaderSize) throw Bad(name, $"{bytes.Length} bytes, shorter than the {HeaderSize}-byte header");
        var span = bytes.AsSpan();
        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(span);
        if (magic != Magic) throw Bad(name, $"starts with {magic:X4}, not {Magic:X4}");
        int types = BinaryPrimitives.ReadUInt16LittleEndian(span[6..]);
        uint typeOff = U32(span, 0x08), typeSize = U32(span, 0x0C), resOff = U32(span, 0x10), count = U32(span, 0x14);
        uint dataOff = U32(span, 0x18), dataSize = U32(span, 0x1C);
        if (typeSize != (uint)types * TypeEntrySize) throw Bad(name, $"type table of {typeSize} bytes for {types} types");
        if (resOff != typeOff + typeSize) throw Bad(name, $"offset table at {resOff:X} does not follow the type table at {typeOff:X}");
        if ((ulong)dataOff + dataSize != (ulong)bytes.Length) throw Bad(name, $"data {dataOff:X}+{dataSize:X} does not end the file ({bytes.Length:X})");
        if ((ulong)resOff + 4 * ((ulong)count + 1) > dataOff) throw Bad(name, $"{count} offsets at {resOff:X} run into the data at {dataOff:X}");

        // count + 1 absolute offsets: resource k spans [offsets[k], offsets[k + 1])
        var offsets = new uint[count + 1];
        for (int k = 0; k <= count; k++) offsets[k] = U32(span, (int)resOff + 4 * k);
        if (offsets[0] != dataOff || offsets[count] != bytes.Length) throw Bad(name, "the offsets do not span the data");
        for (int k = 0; k < count; k++)
            if (offsets[k] > offsets[k + 1]) throw Bad(name, $"offset {k + 1} ({offsets[k + 1]:X}) is below offset {k} ({offsets[k]:X})");

        // Type table: u16 type, u32 first id, u16 first index; a type's resources run to the next type's first index
        var entries = new (ushort Type, uint FirstId, int FirstIndex)[types];
        for (int t = 0; t < types; t++)
        {
            int at = (int)typeOff + TypeEntrySize * t;
            entries[t] = (BinaryPrimitives.ReadUInt16LittleEndian(span[at..]), U32(span, at + 2), BinaryPrimitives.ReadUInt16LittleEndian(span[(at + 6)..]));
        }
        var resources = new List<BrewResource>((int)count);
        for (int t = 0; t < types; t++)
        {
            int end = t + 1 < types ? entries[t + 1].FirstIndex : (int)count;
            if (entries[t].FirstIndex != resources.Count || end < entries[t].FirstIndex)
                throw Bad(name, $"type {entries[t].Type:X4} starts at resource {entries[t].FirstIndex}, not {resources.Count}");
            for (int k = entries[t].FirstIndex; k < end; k++)
                resources.Add(new BrewResource(entries[t].Type, entries[t].FirstId + (uint)(k - entries[t].FirstIndex),
                    (int)offsets[k], (int)(offsets[k + 1] - offsets[k])));
        }
        if (resources.Count != count) throw Bad(name, $"the types cover {resources.Count} of {count} resources");
        return new BrewResourceFile(bytes, resources);
    }

    /// <summary>A resource's bytes, as stored.</summary>
    public ReadOnlySpan<byte> Bytes(BrewResource resource) => _bytes.AsSpan(resource.Offset, resource.Length);

    /// <summary>The resource of a type and id; throws when the file has none.</summary>
    public BrewResource Find(ushort type, uint id)
    {
        foreach (var r in Resources)
            if (r.Type == type && r.Id == id) return r;
        throw new KeyNotFoundException($"no resource of type {type:X4} and id {id:X} in the container");
    }

    /// <summary>A <see cref="TypeString"/> resource's text, without its BOM and its closing NUL, if any.</summary>
    public string Text(BrewResource resource)
    {
        var b = Bytes(resource);
        if (resource.Type != TypeString || b.Length < 2 || b[0] != 0xFF || b[1] != 0xFE)
            throw new InvalidDataException($"resource {resource.Id:X} is not a UTF-16 string");
        return Encoding.Unicode.GetString(b[2..]).TrimEnd('\0');
    }

    /// <summary>A <see cref="TypeImage"/> resource's MIME type and picture bytes.</summary>
    public (string Mime, byte[] Data) Image(BrewResource resource)
    {
        var b = Bytes(resource);
        if (resource.Type != TypeImage || b.Length < 2) throw new InvalidDataException($"resource {resource.Id:X} is not a picture");
        int head = BinaryPrimitives.ReadUInt16LittleEndian(b);
        if (head < 3 || head > b.Length || b[head - 1] != 0) throw new InvalidDataException($"picture {resource.Id:X}: a {head}-byte MIME header");
        return (Encoding.ASCII.GetString(b[2..(head - 1)]), b[head..].ToArray());
    }

    static uint U32(ReadOnlySpan<byte> span, int at) => BinaryPrimitives.ReadUInt32LittleEndian(span[at..]);

    static InvalidDataException Bad(string name, string what) => new($"{name} is not a BREW resource container as read so far: {what}");
}
