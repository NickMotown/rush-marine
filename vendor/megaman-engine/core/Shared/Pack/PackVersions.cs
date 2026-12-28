using System.Reflection;

namespace Core.Pack;

/// <summary>Reads the per-game pack versions: one file a game, its first line the number, the lines after it the
/// history, embedded as the resource <c>pack-version-&lt;game&gt;</c> by the assembly that reads it: a game
/// of the main repository has its file in the folder of the library that embeds it (mme-classic-nes's tools/extract/pack-version.ts reads the
/// same files): core/Pack/Versions/&lt;name&gt;.txt for Core's (the bestiary, the official logos, the title),
/// repos/mme-classic-nes/src/Shared/PackVersions/mm&lt;N&gt;.txt for MM1-MM6's, embedded by the NES layer (
/// <c>PackManifest.CurrentVersion</c>, which reads them with <see cref="Load"/>); the kit's own, the sound levels'
/// measure, is core/Shared/PackVersions/levels.txt; a game of a part repository has it in its own library,
/// repos/&lt;part&gt;/src/&lt;Library&gt;/PackVersions/&lt;game&gt;.txt (.claude/rules/repos.md). Each is read by
/// <see cref="Embedded"/>.</summary>
public static class PackVersions
{
    const string Prefix = "pack-version-";

    /// <summary>Every pack version <paramref name="assembly"/> embeds, by game; none is an error naming its project.</summary>
    public static IReadOnlyDictionary<string, int> Load(Assembly assembly)
    {
        var versions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
            versions[resource[Prefix.Length..]] = Parse(resource, Read(assembly, resource));
        if (versions.Count == 0)
            throw new InvalidDataException($"no pack versions embedded in {assembly.GetName().Name}: its project must embed its <game>.txt version files");
        return versions;
    }

    /// <summary>The pack version <paramref name="assembly"/> embeds for <paramref name="game"/>: a part's library reads
    /// its own games' versions here, so it carries them wherever it is built.</summary>
    public static int Embedded(Assembly assembly, string game)
    {
        var resource = Prefix + game;
        if (!assembly.GetManifestResourceNames().Contains(resource, StringComparer.Ordinal))
            throw new InvalidDataException($"no pack version for game '{game}' in {assembly.GetName().Name}: its project must embed PackVersions/{game}.txt as {resource}");
        return Parse(resource, Read(assembly, resource));
    }

    internal static int Parse(string name, string text)
    {
        var first = text.Split('\n', 2)[0].Trim();
        return int.TryParse(first, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v
            : throw new InvalidDataException($"{name}: the first line must be the pack version (a positive integer), not '{first}'");
    }

    static string Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"pack version resource '{resource}' listed but not readable");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
