using System.Security.Cryptography;

namespace Extract;

/// <summary>
/// The player's own files: found by name in any case, as DOS and Windows find them (a copy on a Mac or a Linux
/// disk is often lower-case, and a case-sensitive disk would miss it), and recognised by their hash.
/// </summary>
public static class PlayerFiles
{
    /// <summary>The file of <paramref name="folder"/> named <paramref name="name"/> in any case. None is an
    /// <see cref="ExtractException"/> naming <paramref name="remedy"/>; two that differ only by case (a case-sensitive
    /// disk) is one too, since nothing says which is the game's.</summary>
    public static string Find(string folder, string name, string remedy)
    {
        if (!Directory.Exists(folder)) throw new ExtractException($"no folder {folder}: give {remedy}");
        var matches = Directory.EnumerateFiles(folder)
            .Where(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ExtractException($"{name} is not in {folder}: give {remedy}"),
            _ => throw new ExtractException($"{folder} holds {string.Join(" and ", matches.Select(m => Path.GetFileName(m)))}, which differ only by case: keep the game's own"),
        };
    }

    /// <summary>The file at <paramref name="relative"/> under <paramref name="folder"/> ('/' or '\' between its
    /// folders, as a game's own lists write it), each folder and the file found in any case (<see cref="Find"/>).</summary>
    public static string FindRelative(string folder, string relative, string remedy)
    {
        string[] parts = relative.Split('/', '\\');
        string path = folder;
        foreach (string part in parts[..^1])
        {
            List<string> matches = Directory.Exists(path)
                ? Directory.EnumerateDirectories(path).Where(d => string.Equals(Path.GetFileName(d), part, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList()
                : [];
            path = matches.Count switch
            {
                1 => matches[0],
                0 => throw new ExtractException($"{relative} is not in {folder}: give {remedy}"),
                _ => throw new ExtractException($"{path} holds {string.Join(" and ", matches.Select(m => Path.GetFileName(m)))}, which differ only by case: keep the game's own"),
            };
        }
        return Find(path, parts[^1], remedy);
    }

    /// <summary>The file whose <paramref name="hash"/> is <paramref name="want"/>: <paramref name="from"/> itself when
    /// it names a file, else the first such file of the folder (in ordinal order; any two are the same bytes), whatever
    /// its name, so a dump renamed by the player is still recognised. Files over <paramref name="maxBytes"/> are not
    /// read. None is null: the caller says what was looked for.</summary>
    public static string? ByHash(string from, Func<byte[], string> hash, string want, long maxBytes)
    {
        if (File.Exists(from)) return hash(File.ReadAllBytes(from)) == want ? from : null;
        if (!Directory.Exists(from)) return null;
        foreach (string file in Directory.EnumerateFiles(from).Order(StringComparer.Ordinal))
            if (new FileInfo(file).Length <= maxBytes && hash(File.ReadAllBytes(file)) == want) return file;
        return null;
    }

    /// <summary>The SHA-256 of <paramref name="bytes"/>, lower-case hex.</summary>
    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The MD5 of <paramref name="bytes"/>, lower-case hex (the dumps the NES games pin: mme-classic-nes's
    /// scripts/roms.sh, the bible's mmN/rom.md headers).</summary>
    public static string Md5(byte[] bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));

    /// <summary>The SHA-1 of <paramref name="bytes"/>, lower-case hex (the dumps the Game Boy games pin).</summary>
    public static string Sha1(byte[] bytes) => Convert.ToHexStringLower(SHA1.HashData(bytes));
}
