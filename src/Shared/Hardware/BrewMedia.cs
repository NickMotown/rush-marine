using Core.Armv7;

namespace Core.Games.ClassicBrew;

/// <summary>
/// The phone's IMedia (the SDK's <c>AEEIMedia.h</c>): each media object keeps the data it was
/// handed, its notify callback, its tick time, its volume and whether it plays. Rush Marine's music starts so
/// (0x16588-0x16654). A medium that plays reads its data as a song (<see cref="BrewMidi"/>) and follows the media's
/// clock (<see cref="BrewRuntime.MediaTimeMs"/>): Play's events are owed to its callback, MM_STATUS_START once it started,
/// MM_STATUS_TICK_UPDATE every tick time, MM_STATUS_DONE at the song's end, where it is ready again
/// (<see cref="Peek"/>, <see cref="Take"/>; the runtime sends them, docs/invented-values.md, "The runtime"). The
/// applet's callback (0x3B0C) reads them: docs/findings/rushmarine-2026-12.md, "The medium's callback".
/// </summary>
public sealed class BrewMedia
{
    static Core.Log.Logger Log => Core.Log.Log.For("brew");

    /// <summary>AEEIMedia.h's table after IQI's three: RegisterNotify, SetMediaParm, GetMediaParm, Play, Record,
    /// Stop, Seek, Pause, Resume, GetTotalTime, GetState.</summary>
    public const int RegisterNotify = 3, SetMediaParm = 4, Play = 6, Stop = 8, Seek = 9, Pause = 10, Resume = 11, GetTotalTime = 12,
        GetState = 13;

    /// <summary>AEEIMedia.h's states (MM_STATE_BASE 1): no data yet, data held, playing, playing but paused.</summary>
    public const uint StateIdle = 1, StateReady = 2, StatePlay = 3, StatePlayPause = 5;

    /// <summary>AEEIMedia.h's parameters (MM_PARM_BASE 1) the game sets.</summary>
    public const int ParmMediaData = 1, ParmVolume = 4, ParmTickTime = 9;

    /// <summary>AEEError.h's SUCCESS.</summary>
    public const uint Success = 0;

    /// <summary>AEEIMedia.h's MM_CMD_PLAY (MM_CMD_BASE 1, + 3), the command Play's events name.</summary>
    public const uint CmdPlay = 4;

    /// <summary>AEEIMedia.h's statuses of a playback (MM_STATUS_BASE 1): started, completed, a tick update.</summary>
    public const uint StatusStart = 1, StatusDone = 2, StatusTickUpdate = 5;

    /// <summary>AEEIMedia.h's MM_PARM_TICK_TIME before any is set: 1000 ms.</summary>
    public const int DefaultTickTime = 1000;

    /// <summary>An event a playing medium owes: when on the media's clock, the medium, its callback and user data
    /// (a callback of 0: nobody is told), and the status.</summary>
    public readonly record struct Notice(long At, uint Obj, uint Notify, uint User, uint Status);

    /// <summary>One media object: the AEEMediaData it was handed (class, pointer, size), its callback and user data,
    /// its tick time and volume, and whether it plays or is paused.</summary>
    public sealed class Medium
    {
        public uint DataClass { get; set; }
        public uint Data { get; set; }
        public uint DataSize { get; set; }
        public uint Notify { get; set; }
        public uint NotifyUser { get; set; }
        public int TickTime { get; set; } = DefaultTickTime;
        public int Volume { get; set; }
        public bool Playing { get; set; }
        public bool Paused { get; set; }
        public int Plays { get; set; }

        /// <summary>The song it plays, read from its data when Play started it; null before.</summary>
        public BrewMidi.Song? Song { get; set; }

        /// <summary>The song's length in milliseconds of the media's clock.</summary>
        public long LengthMs { get; set; }

        /// <summary>The clock at the song's start: moved forward by a pause's length when it resumes.</summary>
        public long StartedAt { get; set; }

        /// <summary>The clock when it was paused.</summary>
        public long PausedAt { get; set; }

        /// <summary>Whether MM_STATUS_START is still owed for this Play.</summary>
        public bool StartOwed { get; set; }

        /// <summary>The song's position, in milliseconds, of the next MM_STATUS_TICK_UPDATE.</summary>
        public long NextTick { get; set; }

        /// <summary>The song's position in milliseconds at the clock's <paramref name="now"/>: a paused one stands
        /// where it was paused.</summary>
        public long Position(long now) => (Paused ? PausedAt : now) - StartedAt;
    }

    readonly Dictionary<uint, Medium> _media = new();

    /// <summary>The media objects, by address.</summary>
    public IReadOnlyDictionary<uint, Medium> Media => _media;

    /// <summary>A new media object of the class at <paramref name="obj"/>.</summary>
    public void Add(uint obj) => _media[obj] = new Medium();

    /// <summary>Forgets the media object at <paramref name="obj"/>, released to its last reference; nothing for
    /// another object.</summary>
    public void Remove(uint obj) => _media.Remove(obj);

    /// <summary>Answers slot <paramref name="slot"/> called on the media object in r0; false for a slot not read
    /// yet, which the runtime names as an unanswered call.</summary>
    /// <param name="now">The media's clock (<see cref="BrewRuntime.MediaTimeMs"/>), in milliseconds.</param>
    public bool Answer(int slot, ArmCpu cpu, long now)
    {
        uint obj = cpu.R[0];
        if (!_media.TryGetValue(obj, out var medium)) throw new BrewRefusal($"IMedia[{slot}] on 0x{obj:x8}, no media object of the runtime's");
        switch (slot)
        {
            case RegisterNotify:
                (medium.Notify, medium.NotifyUser) = (cpu.R[1], cpu.R[2]);
                Log.Debug("brew:media-notify", new { obj = $"0x{obj:x8}", notify = $"0x{cpu.R[1]:x8}", user = $"0x{cpu.R[2]:x8}" });
                break;
            case SetMediaParm:
                if (!Set(obj, medium, (int)cpu.R[1], cpu.R[2], cpu.Mem)) return false;
                break;
            // GetTotalTime's answer comes only through the callback (MM_CMD_GETTOTALTIME); Rush Marine asks it before
            // it registers one (0x16604), and none is sent (docs/invented-values.md, "The runtime": its callback
            // would tear the medium down, 0x3B68)
            case GetTotalTime when medium.Notify == 0:
                break;
            case Play:
                medium.Plays++;
                // a medium already playing goes on: the applet asks Play only of one that does not play (0x18DC0)
                if (!medium.Playing) Start(obj, medium, cpu.Mem, now);
                Log.Info("brew:media-play", new { obj = $"0x{obj:x8}", data = $"0x{medium.Data:x8}", size = medium.DataSize, plays = medium.Plays, lengthMs = medium.LengthMs, at = now });
                break;
            case Stop:
                (medium.Playing, medium.Paused, medium.StartOwed) = (false, false, false);
                Log.Debug("brew:media-stop", new { obj = $"0x{obj:x8}", at = now });
                break;
            case Pause:
                if (medium.Playing && !medium.Paused) (medium.Paused, medium.PausedAt) = (true, now);
                break;
            case Resume:
                if (medium.Paused) (medium.Paused, medium.StartedAt) = (false, medium.StartedAt + now - medium.PausedAt);
                break;
            // the state, and FALSE for "changing": a silent medium takes each state at the call itself; Rush Marine
            // reads the flag through 0x1964 and waits while it is set (0x16474)
            case GetState:
                if (cpu.R[1] != 0) cpu.Mem.Write8(cpu.R[1], 0);
                cpu.R[0] = medium.Playing ? (medium.Paused ? StatePlayPause : StatePlay) : medium.DataSize != 0 || medium.Data != 0 ? StateReady : StateIdle;
                return true;
            default:
                return false;
        }
        cpu.R[0] = Success;
        return true;
    }

    // Play on a medium that does not play: its data read as a song, from its start at the clock's now
    static void Start(uint obj, Medium medium, ArmMemory mem, long now)
    {
        if (medium.Data == 0 || medium.DataSize == 0) throw new BrewRefusal($"IMedia_Play on 0x{obj:x8}, which was handed no media data");
        BrewMidi.Song song;
        try
        {
            song = BrewMidi.Read(mem.ReadBytes(medium.Data, (int)medium.DataSize));
        }
        catch (InvalidDataException e)
        {
            throw new BrewRefusal($"IMedia_Play on 0x{obj:x8}: its {medium.DataSize} bytes at 0x{medium.Data:x8} are no song the runtime reads ({e.Message})");
        }
        medium.Song = song;
        medium.LengthMs = song.Microseconds(song.Length) / 1000;
        (medium.Playing, medium.Paused, medium.StartOwed) = (true, false, true);
        (medium.StartedAt, medium.NextTick) = (now, medium.TickTime);
    }

    /// <summary>The first event a playing medium owes at or before <paramref name="until"/> on the media's clock,
    /// left owed; null when none. Two at one time come in the media's address order.</summary>
    public Notice? Peek(long until)
    {
        Notice? first = null;
        foreach (var (obj, medium) in _media)
        {
            if (!medium.Playing || medium.Paused) continue;
            long at = medium.StartedAt;
            uint status = StatusStart;
            if (!medium.StartOwed)
            {
                long end = medium.StartedAt + medium.LengthMs;
                long tick = medium.TickTime > 0 ? medium.StartedAt + medium.NextTick : long.MaxValue;
                (at, status) = tick < end ? (tick, StatusTickUpdate) : (end, StatusDone);
            }
            if (at > until) continue;
            if (first is null || at < first.Value.At || (at == first.Value.At && obj < first.Value.Obj))
                first = new Notice(at, obj, medium.Notify, medium.NotifyUser, status);
        }
        return first;
    }

    /// <summary>Takes <paramref name="notice"/> (from <see cref="Peek"/>) as sent: the start no longer owed, the next
    /// tick update a tick time later, or, at the song's end, the medium ready again.</summary>
    public void Take(Notice notice)
    {
        var medium = _media[notice.Obj];
        switch (notice.Status)
        {
            case StatusStart:
                medium.StartOwed = false;
                break;
            case StatusTickUpdate:
                medium.NextTick += medium.TickTime;
                break;
            case StatusDone:
                medium.Playing = false;
                Log.Info("brew:media-done", new { obj = $"0x{notice.Obj:x8}", at = notice.At, lengthMs = medium.LengthMs, told = notice.Notify != 0 });
                break;
            default:
                throw new ArgumentException($"a media notice of status {notice.Status}");
        }
    }

    // SetMediaParm: the media data (p1 an AEEMediaData: class, pointer, size), the volume, the tick time
    static bool Set(uint obj, Medium medium, int parm, uint p1, ArmMemory mem)
    {
        switch (parm)
        {
            case ParmMediaData:
                (medium.DataClass, medium.Data, medium.DataSize) = (mem.Read32(p1), mem.Read32(p1 + 4), mem.Read32(p1 + 8));
                Log.Info("brew:media-data", new { obj = $"0x{obj:x8}", dataClass = $"0x{medium.DataClass:x8}", data = $"0x{medium.Data:x8}", size = medium.DataSize });
                return true;
            case ParmVolume:
                medium.Volume = (int)p1;
                return true;
            case ParmTickTime:
                medium.TickTime = (int)p1;
                return true;
            default:
                return false;
        }
    }
}
