using Core.Log;

namespace Core.Sim;

/// <summary>
/// How many simulation ticks a drawn frame steps. On a screen that refreshes at the game's 60 Hz with vsync
/// (and headless, where every frame is one 1/60 s step) the frames are the clock: exactly one tick per frame, read,
/// stepped and drawn in that frame, as an emulator steps one NES frame per vblank. On any other screen the frame's
/// duration accumulates and a tick steps each time 1/60 s has passed — at most one per frame, so a slow frame slows the
/// game instead of skipping simulation (code.md: max one step per frame). The ticks themselves are unchanged: the sim
/// still steps once per tick from a mask, and replays don't depend on this.
/// </summary>
public sealed class FrameTicks
{
    public const int TicksPerSecond = 60;
    const long Second = 1_000_000;              // the accumulator counts µs × 60: one tick is exactly one Second

    const int Settle = 30;                      // frames in a row before the frames are logged fast, or back

    static Logger Log => Core.Log.Log.For("ticks");

    long _owed;
    int _run;                                   // locked frames in a row on the other side of half a tick
    bool _fast;

    /// <summary>One tick per frame (the frames are vsynced at ~60 Hz, or headless).</summary>
    public bool Locked { get; }

    /// <summary>Locked frames shorter than half a tick step by the clock: macOS stops vsyncing a window that is
    /// unfocused or hidden, the frames then come at ~145 a second, and one tick each ran the game and its music 2.4× fast.
    /// Off headless, where every frame is one fixed 1/60 s step.</summary>
    public bool Guarded { get; }

    public FrameTicks(bool locked, bool guarded = false) => (Locked, Guarded) = (locked, guarded);

    /// <summary>A screen refreshing within 1 Hz of 60 under vsync locks the ticks to the frames: 59.94 Hz runs the game
    /// 0.1 % slow, as an emulator does there; 120 Hz or 50 Hz does not lock.</summary>
    public static bool Locks(double refreshHz, bool vsync) => vsync && Math.Abs(refreshHz - TicksPerSecond) < 1;

    /// <summary>The ticks to step in a frame that lasted <paramref name="deltaSeconds"/>: 0 or 1.</summary>
    public int Steps(double deltaSeconds)
    {
        if (Locked && !(Guarded && Fast(deltaSeconds))) { _owed = 0; return 1; }
        _owed += (long)Math.Round(Math.Max(0, deltaSeconds) * Second) * TicksPerSecond;
        if (_owed < Second) return 0;
        // a frame that lasted over a tick steps one: the rest is dropped, the game slows rather than skips
        _owed = Math.Min(_owed - Second, Second - 1);
        return 1;
    }

    /// <summary>Whether this locked frame lasted under half a tick; the change is logged once it has held <see cref="Settle"/> frames.</summary>
    bool Fast(double deltaSeconds)
    {
        var shortFrame = deltaSeconds * TicksPerSecond < 0.5;
        _run = shortFrame != _fast ? _run + 1 : 0;
        if (_run >= Settle)
        {
            _fast = shortFrame;
            _run = 0;
            Log.Info(_fast ? "ticks:frames_fast" : "ticks:frames_back", new { deltaMs = Math.Round(deltaSeconds * 1000, 2) });
        }
        return shortFrame;
    }
}
