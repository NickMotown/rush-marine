namespace Extract;

/// <summary>
/// The extract command, one implementation for main's <c>cli extract</c> and each part's own
/// <c>tools/extract/Run</c>: <c>&lt;game&gt; --from &lt;folder or file&gt; --to &lt;packs folder&gt;</c>, then the
/// extractor's own options (<c>--patches D</c>). The pack is made in &lt;packs&gt;/&lt;game&gt;, written aside and swapped
/// in (<see cref="Extraction"/>). Progress on stderr; exit 1 with the extractor's message, which names the remedy; exit
/// 2 on a usage error or a game none of <paramref name="all"/> extracts (the list says which do).
/// <c>all</c> and <c>stale</c>, which need the scan of the player's games folders, are ExtractCli.All.cs's: a part that
/// builds alone with this file and not that one has the one game's command and no other.
/// </summary>
public static partial class ExtractCli
{
    /// <param name="all">The extractors this host carries.</param>
    /// <param name="args">The command's arguments, the game first.</param>
    /// <param name="host">How the usage line names the command (<c>cli extract</c>).</param>
    public static int Run(IReadOnlyList<Extractor> all, string[] args, string host)
    {
        string games = string.Join(" ", all.Select(e => e.Game));
        string usage = $"usage: {host} <game> --from <folder or file> --to <packs folder>   (<game>: {games})";
        MoreUsage(host, ref usage);
        if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
            return Refuse(usage);
        int? other = null;
        Several(all, args, host, ref other);
        if (other is { } exit) return exit;
        string game = args[0];
        Extractor? extractor = all.FirstOrDefault(e => e.Game == game);
        if (extractor is null)
            return Refuse($"extract: no C# extractor for '{game}' here (these have one: {games})");
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
                return Refuse($"extract: '{args[i]}' is not an option followed by its value\n{usage}");
            options[args[i][2..]] = args[i + 1];
        }
        if (!options.Remove("from", out string? from))
            return Refuse($"extract: --from is missing\n{usage}");
        if (!options.Remove("to", out string? to))
            return Refuse($"extract: --to is missing\n{usage}");
        var started = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            string pack = Extraction.Run(extractor, from, to, line => Console.Error.WriteLine($"[{game}] {line}"), options: options);
            Console.WriteLine($"{pack}: {game} extracted in {started.ElapsedMilliseconds} ms");
            return 0;
        }
        catch (ExtractException e)
        {
            Console.Error.WriteLine($"[{game}] failed: {e.Message}");
            return 1;
        }
    }

    /// <summary>The lines of <c>all</c> and <c>stale</c> in the usage, where this build holds them.</summary>
    static partial void MoreUsage(string host, ref string usage);

    /// <summary><c>all</c> or <c>stale</c>, where this build holds them: <paramref name="exit"/> set to its status; left
    /// null for any other word.</summary>
    static partial void Several(IReadOnlyList<Extractor> all, string[] args, string host, ref int? exit);

    static int Refuse(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
