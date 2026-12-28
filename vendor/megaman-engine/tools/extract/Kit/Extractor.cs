using System.Text;

namespace Extract;

/// <summary>
/// One game's extractor: it reads the player's own files and writes the game's pack into the fresh folder
/// <see cref="Extraction.Run"/> hands it. It never writes elsewhere and never swaps anything in: the kit does that once
/// the extractor has returned. A part holds its games' extractors (<c>repos/&lt;part&gt;/tools/extract/</c>).
/// </summary>
public abstract partial class Extractor
{
    /// <summary>The game's id, the pack's folder name (<c>packs/&lt;game&gt;</c>).</summary>
    public abstract string Game { get; }

    /// <summary>What <c>--from</c> names, in the player's words: the remedy every "not found" message gives.</summary>
    public abstract string From { get; }

    /// <summary>The options besides <c>--from</c> and <c>--to</c> this extractor reads (<see cref="ExtractRun.Options"/>),
    /// by name without the dashes: another is refused.</summary>
    public virtual IReadOnlyList<string> Options => [];

    /// <summary>Reads <see cref="ExtractRun.From"/> and writes the pack into <see cref="ExtractRun.Pack"/>; a file it
    /// does not recognise is an <see cref="ExtractException"/> naming the remedy.</summary>
    public abstract void Write(ExtractRun run);

    /// <summary>What <c>extract all</c> looks for in the player's games folder, stated here once; null: the
    /// game is not installed by <c>extract all</c> (made from a developer's work files, not the player's).</summary>
    public virtual Installable? Install => null;
}

/// <summary>One run of an extractor: where the player's files are, the fresh folder to write, the manifest's time
/// stamp, and the progress lines.</summary>
public sealed class ExtractRun(string from, string pack, string builtAt, Action<string> progress, IReadOnlyDictionary<string, string> options)
{
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The player's folder or file, as an absolute path.</summary>
    public string From { get; } = from;

    /// <summary>The fresh folder the pack is written into, swapped in by the kit once the extractor returns.</summary>
    public string Pack { get; } = pack;

    /// <summary>The manifest's <c>builtAt</c>: UTC, <c>yyyy-MM-ddTHH:mm:ssZ</c>, as the Python extractors wrote it.</summary>
    public string BuiltAt { get; } = builtAt;

    /// <summary>The options given, by name without the dashes; only those <see cref="Extractor.Options"/> names.</summary>
    public IReadOnlyDictionary<string, string> Options { get; } = options;

    /// <summary>A folder to read from: <see cref="From"/> itself, or the folder holding it when it names a file.</summary>
    public string FromFolder => File.Exists(From) ? Path.GetDirectoryName(From)! : From;

    public void Progress(string line) => progress(line);

    /// <summary>Copies the player's file <paramref name="source"/> unchanged into the pack as <paramref name="name"/>
    /// (a relative path, '/' between its folders, which are made); returns its size.</summary>
    public long Copy(string source, string name)
    {
        string destination = Path.Combine(Pack, name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: true);
        return new FileInfo(destination).Length;
    }

    /// <summary>Writes <paramref name="text"/> into the pack as <paramref name="name"/> (its folders made), UTF-8
    /// without a BOM, the line ends as given (never the platform's).</summary>
    public void WriteText(string name, string text) => File.WriteAllText(Destination(name), text, Utf8);

    /// <summary>Writes <paramref name="bytes"/> into the pack as <paramref name="name"/> (a relative path, '/' between
    /// its folders, which are made).</summary>
    public void WriteBytes(string name, byte[] bytes) => File.WriteAllBytes(Destination(name), bytes);

    string Destination(string name)
    {
        string destination = Path.Combine(Pack, name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        return destination;
    }
}

/// <summary>An extraction that cannot go on: the message names what is wrong and the remedy, and is all the player
/// sees (the command prints it and exits 1).</summary>
public sealed class ExtractException(string message) : Exception(message);
