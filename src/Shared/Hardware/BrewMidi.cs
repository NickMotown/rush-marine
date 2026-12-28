using System.Buffers.Binary;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The game's songs, read as the phone's IMedia reads the data it is handed (AEECLSID_MEDIAMIDI;
/// docs/findings/rushmarine-2026-12.md, "The songs"): Standard MIDI Files of format 0 or 1, ticks a quarter note,
/// running status (cancelled by a meta event or a SysEx, as the file format says), tempo metas. Every track's events
/// are merged in time; a SysEx is counted and skipped. Anything else is refused, naming it.
/// </summary>
public static class BrewMidi
{
    /// <summary>A channel event: its tick from the song's start, its track, its status byte and data bytes (the
    /// second 0 for program change and channel pressure). A note-on of velocity 0 is kept as the file has it.</summary>
    public sealed record Event(long Tick, int Track, byte Status, byte Data1, byte Data2)
    {
        public int Channel => Status & 0x0F;
        public int Kind => Status & 0xF0;
    }

    /// <summary>A tempo meta: from its tick on, a quarter note lasts this many microseconds.</summary>
    public sealed record Tempo(long Tick, int MicrosPerQuarter);

    /// <summary>The file format's tempo before any tempo meta: 120 quarter notes a minute.</summary>
    public const int DefaultMicrosPerQuarter = 500_000;

    public const int NoteOff = 0x80, NoteOn = 0x90, PolyPressure = 0xA0, Control = 0xB0, Program = 0xC0, ChannelPressure = 0xD0,
        PitchBend = 0xE0;

    const byte MetaTempo = 0x51, MetaEnd = 0x2F;

    /// <summary>A song: its format, ticks a quarter note, its channel events in time order (ties kept in track,
    /// then file order), its tempo changes in time order, its length (the latest end-of-track tick) and the count of
    /// SysEx messages skipped.</summary>
    public sealed record Song(int Format, int Division, IReadOnlyList<Event> Events, IReadOnlyList<Tempo> Tempos, long Length, int SysEx)
    {
        /// <summary>Microseconds from the song's start to <paramref name="tick"/>, through the tempo changes.</summary>
        public long Microseconds(long tick)
        {
            long micros = 0, at = 0;
            int tempo = DefaultMicrosPerQuarter;
            foreach (var change in Tempos)
            {
                if (change.Tick >= tick) break;
                micros += (change.Tick - at) * tempo / Division;
                (at, tempo) = (change.Tick, change.MicrosPerQuarter);
            }
            return micros + (tick - at) * tempo / Division;
        }
    }

    public static Song Read(ReadOnlySpan<byte> smf)
    {
        if (smf.Length < 14 || !smf[..4].SequenceEqual("MThd"u8)) throw new InvalidDataException("not a Standard MIDI File: its MThd header is missing");
        int headerLength = BinaryPrimitives.ReadInt32BigEndian(smf[4..]);
        if (headerLength < 6) throw new InvalidDataException($"an MThd header of {headerLength} bytes, under the 6 it must hold");
        int format = BinaryPrimitives.ReadUInt16BigEndian(smf[8..]);
        int tracks = BinaryPrimitives.ReadUInt16BigEndian(smf[10..]);
        int division = BinaryPrimitives.ReadInt16BigEndian(smf[12..]);
        if (format > 1) throw new InvalidDataException($"a MIDI file of format {format}: only formats 0 and 1 are read");
        if (format == 0 && tracks != 1) throw new InvalidDataException($"a format 0 MIDI file with {tracks} tracks, not 1");
        if (division <= 0) throw new InvalidDataException($"a MIDI division of 0x{division & 0xFFFF:x4}: SMPTE time is not read, only ticks a quarter note");

        var events = new List<(Event Event, long Order)>();
        var tempos = new List<(Tempo Tempo, long Order)>();
        long length = 0, order = 0;
        int sysEx = 0, at = 8 + headerLength;
        for (int track = 0; track < tracks; track++)
        {
            if (at + 8 > smf.Length || !smf.Slice(at, 4).SequenceEqual("MTrk"u8)) throw new InvalidDataException($"track {track}: no MTrk chunk at 0x{at:x}");
            int size = BinaryPrimitives.ReadInt32BigEndian(smf[(at + 4)..]);
            int end = at + 8 + size;
            if (size < 0 || end > smf.Length) throw new InvalidDataException($"track {track}: {size} bytes past the file's end");
            int p = at + 8;
            long tick = 0;
            byte running = 0;
            bool ended = false;
            while (p < end)
            {
                if (ended) throw new InvalidDataException($"track {track}: events after its end-of-track at 0x{p:x}");
                tick += Quantity(smf, ref p, end, track);
                if (p >= end) throw new InvalidDataException($"track {track}: a delta time with no event at 0x{p:x}");
                byte status = smf[p];
                if (status == 0xFF)
                {
                    if (p + 1 >= end) throw new InvalidDataException($"track {track}: a meta event cut at 0x{p:x}");
                    byte type = smf[p + 1];
                    p += 2;
                    int metaLength = (int)Quantity(smf, ref p, end, track);
                    if (p + metaLength > end) throw new InvalidDataException($"track {track}: meta 0x{type:x2} of {metaLength} bytes past the track's end");
                    if (type == MetaTempo)
                    {
                        if (metaLength != 3) throw new InvalidDataException($"track {track}: a tempo meta of {metaLength} bytes, not 3");
                        tempos.Add((new Tempo(tick, (smf[p] << 16) | (smf[p + 1] << 8) | smf[p + 2]), order++));
                    }
                    else if (type == MetaEnd) ended = true;
                    p += metaLength;
                    running = 0;
                    continue;
                }
                if (status is 0xF0 or 0xF7)
                {
                    p++;
                    int sysExLength = (int)Quantity(smf, ref p, end, track);
                    if (p + sysExLength > end) throw new InvalidDataException($"track {track}: a SysEx of {sysExLength} bytes past the track's end");
                    p += sysExLength;
                    sysEx++;
                    running = 0;
                    continue;
                }
                if (status >= 0xF0) throw new InvalidDataException($"track {track}: status 0x{status:x2} at 0x{p:x}, a system message a MIDI file cannot hold");
                if (status >= 0x80) (running, p) = (status, p + 1);
                else if (running == 0) throw new InvalidDataException($"track {track}: data byte 0x{status:x2} at 0x{p:x} with no running status");
                int kind = running & 0xF0, data = kind is Program or ChannelPressure ? 1 : 2;
                if (p + data > end) throw new InvalidDataException($"track {track}: event 0x{running:x2} cut by the track's end");
                byte d1 = smf[p], d2 = data == 2 ? smf[p + 1] : (byte)0;
                if ((d1 | d2) >= 0x80) throw new InvalidDataException($"track {track}: event 0x{running:x2} at 0x{p:x} with a data byte over 0x7F");
                events.Add((new Event(tick, track, running, d1, d2), order++));
                p += data;
            }
            if (!ended) throw new InvalidDataException($"track {track}: no end-of-track meta");
            length = Math.Max(length, tick);
            at = end;
        }
        // in time; at one tick, by track, then as the file has them (the order counter)
        events.Sort((a, b) => (a.Event.Tick, a.Event.Track, a.Order).CompareTo((b.Event.Tick, b.Event.Track, b.Order)));
        tempos.Sort((a, b) => (a.Tempo.Tick, a.Order).CompareTo((b.Tempo.Tick, b.Order)));
        return new Song(format, division, events.Select(e => e.Event).ToArray(), tempos.Select(t => t.Tempo).ToArray(), length, sysEx);
    }

    // a variable-length quantity: seven bits a byte, the high bit set on every byte but the last, at most four bytes
    static long Quantity(ReadOnlySpan<byte> smf, ref int p, int end, int track)
    {
        long value = 0;
        for (int k = 0; k < 4; k++)
        {
            if (p >= end) throw new InvalidDataException($"track {track}: a variable-length number cut by the track's end");
            byte b = smf[p++];
            value = (value << 7) | (uint)(b & 0x7F);
            if ((b & 0x80) == 0) return value;
        }
        throw new InvalidDataException($"track {track}: a variable-length number over four bytes at 0x{p - 4:x}");
    }
}
