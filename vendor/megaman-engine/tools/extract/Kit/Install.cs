namespace Extract;

/// <summary>
/// What one game needs from the player's games folder for <c>extract all</c> (design-installer.md §3), stated
/// once by the game's own extractor (<see cref="Extractor.Install"/>): the player's name of the game, each file it reads
/// and how the extractor is given it. A game whose extractor states none is not installed by <c>extract all</c>.
/// </summary>
public sealed class Installable
{
    /// <summary>The game as the player names it: "Mega Man 3".</summary>
    public required string Title { get; init; }

    /// <summary>The files, each recognised by its hash (or, where no hash pins it, by its name).</summary>
    public IReadOnlyList<Wanted> Files { get; init; } = [];

    /// <summary>The pack version the extractor writes (its manifest's <c>packVersion</c>): a pack holding it is up to
    /// date. Null: the pack carries no version, and is made again on every run.</summary>
    public int? Version { get; init; }

    /// <summary>More the extractor checks in a pack of the right version before calling it up to date (the stages the
    /// select offers, for one); null: the version alone.</summary>
    public Func<string, bool>? Current { get; init; }

    /// <summary>Another game's pack this one is made from (its <c>--from</c>), made first in the same run; then
    /// <see cref="Files"/> is empty.</summary>
    public string? FromPack { get; init; }

    /// <summary>Another game's pack the extractor is given beside its <see cref="Files"/>, as the option of that game's
    /// name (<c>--mm10</c>), made first in the same run; null: none.</summary>
    public string? WithPack { get; init; }

    /// <summary>The folder beside the packs folder its output goes into (<c>skins</c>), where the player may have put
    /// folders of his own: one that carries no manifest version is his, and no run replaces it. Null: the packs
    /// folder.</summary>
    public string? Beside { get; init; }

    /// <summary>The folder it is made into, for the packs folder <paramref name="packs"/>.</summary>
    public string Root(string packs) => Beside is { } beside ? Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(packs)) ?? packs, beside) : packs;
}

/// <summary>One file a game needs: how it is recognised, what the player is told when it is missing, and what the
/// extractor is given (<c>--from</c> or the option <see cref="Option"/>; the file, its folder, or a folder of copies).</summary>
public sealed partial class Wanted
{
    /// <summary>What to add, in the player's words: "your Mega Man 3 (USA) ROM".</summary>
    public required string Words { get; init; }

    /// <summary>The hash that recognises the file, with <see cref="Key"/>; null: <see cref="Name"/> does.</summary>
    public HashKind? Hash { get; init; }

    /// <summary>The value <see cref="Hash"/> gives for the file.</summary>
    public string? Key { get; init; }

    /// <summary>The file's name, matched in any case, for a file no hash pins (said where it is declared).</summary>
    public string? Name { get; init; }

    /// <summary>A bigger file is never read for it.</summary>
    public long MaxBytes { get; init; } = 8L << 20;

    /// <summary>The exact sizes a copy of it has (a header kept or stripped: two), from the reference it is pinned by:
    /// only a file of one of them is read, and, unless <see cref="Folder"/> or <see cref="AnyName"/>, only one whose
    /// name says Mega Man (Core.Finding.GameNames). Empty: not stated yet, any file up to <see cref="MaxBytes"/> is read,
    /// whatever its name.</summary>
    public IReadOnlyList<long> Sizes { get; init; } = [];

    /// <summary>Found by its size alone, whatever its name, as a game's own folder's files are: a file no Mega Man name
    /// carries (a sound chip's ROM).</summary>
    public bool AnyName { get; init; }

    /// <summary>The version's name, as the reference list of every version names it (mme-emu's catalog/versions.tsv,
    /// ), without extension: what the installer lists a copy of it as. Null: a file no reference
    /// holds (a PC game's exe, a sound chip's ROM), listed as its game's title.</summary>
    public string? Version { get; init; }

    /// <summary>The extensions a copy of it usually carries (".nes"): a file with one of them that no game recognises
    /// is reported as unknown. Empty: none is.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>The extractor's option it is given as (without the dashes); null: <c>--from</c>.</summary>
    public string? Option { get; init; }

    /// <summary>The folder holding the file is given (the extractor reads its neighbours: a DOS install).</summary>
    public bool Folder { get; init; }

    /// <summary>A copy of it under <see cref="StageAs"/> goes into a folder of the run's own, which is given: for an
    /// extractor that finds files by name, or several in one folder. A file found inside a zip is copied out so too.</summary>
    public bool Stage { get; init; }

    /// <summary>The copy's name when <see cref="Stage"/>d (or copied out of a zip); null: the file's own.</summary>
    public string? StageAs { get; init; }

    /// <summary>The extractor reads it inside its zip as well: the zip itself is given.</summary>
    public bool Zipped { get; init; }

    /// <summary>The game installs without it.</summary>
    public bool Optional { get; init; }
}

/// <summary>A way of recognising a file from its bytes: <see cref="Name"/> identifies <see cref="Of"/> (two kinds of
/// one name are one function; the scan's record between runs keeps its values under it, so a function that changes
/// takes a new name), <see cref="Head"/> refuses a file from its first 64 bytes without reading the rest.</summary>
public sealed record HashKind(string Name, Func<byte[], string?> Of, Func<byte[], bool>? Head = null)
{
    public static readonly HashKind Md5 = new("md5", PlayerFiles.Md5);
    public static readonly HashKind Sha1 = new("sha1", PlayerFiles.Sha1);
    public static readonly HashKind Sha256 = new("sha256", PlayerFiles.Sha256);
}
