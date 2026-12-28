using System.Globalization;

namespace Extract;

/// <summary>
/// Runs one extractor: the pack is written into a fresh folder beside the target (<c>&lt;game&gt;.new</c>),
/// and only once the extractor returned is the old pack moved aside (<c>&lt;game&gt;.old</c>), the fresh one moved in
/// and the old one removed. A failed run leaves the old pack as it was.
/// </summary>
public static class Extraction
{
    /// <summary>How often a move the platform refuses is tried again, and the pause between tries: on Windows a pack
    /// open in a running game, or in an antivirus's scan, cannot be moved.</summary>
    const int MoveTries = 5;
    static readonly TimeSpan MovePause = TimeSpan.FromMilliseconds(400);

    /// <summary>Extracts <paramref name="extractor"/>'s game from <paramref name="from"/> into
    /// <c>&lt;packs&gt;/&lt;game&gt;</c> and returns that folder. <paramref name="builtAt"/> fixes the manifest's time
    /// stamp (the tests); by default it is now, in UTC. <paramref name="options"/>: the extractor's own options, by name
    /// without the dashes.</summary>
    public static string Run(Extractor extractor, string from, string packs, Action<string> progress, string? builtAt = null,
        IReadOnlyDictionary<string, string>? options = null)
    {
        string game = extractor.Game;
        var given = options ?? new Dictionary<string, string>();
        foreach (string name in given.Keys.Order(StringComparer.Ordinal))
            if (!extractor.Options.Contains(name))
                throw new ExtractException($"{game}: no option --{name} (its options: {(extractor.Options.Count == 0 ? "none" : string.Join(", ", extractor.Options.Select(o => "--" + o)))})");
        if (!File.Exists(from) && !Directory.Exists(from))
            throw new ExtractException($"{game}: no {from}: give {extractor.From}");
        string root = Path.GetFullPath(packs);
        Directory.CreateDirectory(root);
        string target = Path.Combine(root, game);
        string fresh = target + ".new";
        Recover(target, progress);
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        Directory.CreateDirectory(fresh);
        string stamp = builtAt ?? DateTime.UtcNow.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture);
        progress($"{game}: {from} -> {fresh}");
        try
        {
            extractor.Write(new ExtractRun(Path.GetFullPath(from), fresh, stamp, progress, given));
        }
        catch
        {
            // the half-written fresh folder is ours alone; the old pack was never touched
            Directory.Delete(fresh, recursive: true);
            throw;
        }
        Swap(fresh, target, progress);
        progress($"{game}: pack in {target}");
        return target;
    }

    /// <summary>A run stopped between its two moves (<see cref="Swap"/>) left no pack: the old one goes back before
    /// anything else. Returns whether it did.</summary>
    public static bool Recover(string target, Action<string> progress)
    {
        string old = target + ".old";
        if (Directory.Exists(target) || !Directory.Exists(old)) return false;
        Directory.Move(old, target);
        progress($"{Path.GetFileName(target)}: {old} back in place (an earlier run stopped while swapping)");
        return true;
    }

    static readonly Lock Swapping = new();

    /// <summary>Runs <paramref name="stop"/>, which ends this process, while no pack is being swapped in: a run asked to
    /// stop leaves each pack whole, the old one or the new.</summary>
    public static void StopBetweenSwaps(Action stop)
    {
        lock (Swapping) stop();
    }

    /// <summary>The fresh folder in place of the target, through <c>&lt;target&gt;.old</c>: a failure to move the
    /// fresh one in moves the old one back.</summary>
    internal static void Swap(string fresh, string target, Action<string> progress)
    {
        lock (Swapping) SwapIn(fresh, target, progress);
    }

    static void SwapIn(string fresh, string target, Action<string> progress)
    {
        string old = target + ".old";
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        bool hadOld = Directory.Exists(target);
        if (hadOld) Move(target, old, target, progress);
        try
        {
            Move(fresh, target, target, progress);
        }
        catch
        {
            if (hadOld) Directory.Move(old, target);
            throw;
        }
        if (!hadOld) return;
        try
        {
            Directory.Delete(old, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the new pack is in place; the old one is only left over, and the next run removes it
            progress($"warning: the old pack {old} could not be removed ({e.Message}); the next extraction removes it");
        }
    }

    static void Move(string source, string destination, string pack, Action<string> progress)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < MoveTries)
            {
                progress($"{source} -> {destination}: {e.Message}; try {attempt + 1} of {MoveTries} in {MovePause.TotalMilliseconds} ms");
                Thread.Sleep(MovePause);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ExtractException($"{pack} is in use ({e.Message}): close the game, or whatever has the pack open, and extract again");
            }
        }
    }
}
