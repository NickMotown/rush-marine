using Godot;

namespace Game;

/// <summary>
/// The --shot wait for the frame of its tick: a window that draws nothing (asleep display, locked screen,
/// a hidden or occluded window) never sends <c>FramePostDraw</c>, so the wait logs <c>shot:waiting</c> every 15 s and
/// fails the shot after 2 minutes. One wait for every player that shoots (the main app's <c>Main</c>, mme-x-ios's
/// <c>MmxIosPlayer</c>: the latter's shots once sat silent for minutes); in the shell library since an earlier change. Its
/// lines carry <c>windowVisible</c>, the caller's reading of whether the window is on screen (the main app's
/// <c>BackgroundRun.WindowVisible</c>, macOS only; null when the caller has none).
/// </summary>
public sealed class ShotFrameWait(Func<bool?> windowVisible)
{
    const ulong LogMs = 15_000;
    public const ulong DeadlineMs = 120_000;
    ulong? _since;      // when the shot began waiting (ms), null when none waits
    ulong _logged;      // the last wait line

    public bool Waiting => _since is not null;

    public void Begin()
    {
        var now = Time.GetTicksMsec();
        _since = now;
        _logged = now;
    }

    /// <summary>The frame came: the milliseconds waited, or null when the deadline already failed the shot.</summary>
    public ulong? Done()
    {
        if (_since is not { } since) return null;
        _since = null;
        return Time.GetTicksMsec() - since;
    }

    /// <summary>Once a frame while waiting: a line every 15 s, and true when the deadline has just failed the shot.</summary>
    public bool Check(Core.Log.Logger log, string? path)
    {
        if (_since is not { } since) return false;
        var now = Time.GetTicksMsec();
        if (now - since >= DeadlineMs)
        {
            _since = null;
            log.Error("shot:failed", new { path, waitedMs = now - since, windowVisible = windowVisible(), why = "no frame drawn: the window draws nothing (display asleep, screen locked, window hidden or off-screen)" });
            return true;
        }
        if (now - _logged < LogMs) return false;
        _logged = now;
        log.Warn("shot:waiting", new { waitedMs = now - since, deadlineMs = DeadlineMs, windowVisible = windowVisible(), framesDrawn = Engine.GetFramesDrawn(), processFrames = Engine.GetProcessFrames(), fps = Engine.GetFramesPerSecond(), why = "FramePostDraw has not come: is the window drawn?" });
        return false;
    }
}
