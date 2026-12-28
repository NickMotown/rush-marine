using Core.Pack;

namespace Extract.ClassicBrew;

/// <summary>
/// The rushmarine pack from the player's own copy of Mega Man: Rush Marine's 1.0.7 BREW build:
/// the two files the run loads (Core.ClassicBrew's <c>RushMarineGame.ModFile</c> and <c>BarFile</c>), copied
/// unchanged, and a manifest naming them with their SHA-256. Each file is pinned by its hash, so a copy of another build
/// (1.1.11's 128 × 160, whose code the run does not read) is refused with the remedy. The <c>.sig</c> (the carrier's
/// signature) and the download's <c>progress.bin</c> (29 zero bytes) stay out: the run keeps the applet's save in the
/// user folder's <c>saves/rushmarine/</c>. The sizes and hashes: docs/findings/rushmarine-2026-12.md, "The copies".
/// With the free General MIDI sound bank the music is played on (GeneralUser GS, fetched by
/// scripts/fetch-soundbank.sh and given as the soundbank option), the pack holds it too, unchanged, as
/// <see cref="SoundBankFile"/>; without it the pack is made and the game plays silent.
/// </summary>
public sealed class RushMarineExtractor : Extractor
{
    /// <summary>The program, as the download names it and the run loads it.</summary>
    public const string ModFile = "mmassault.mod";

    /// <summary>Its resource file, beside it.</summary>
    public const string BarFile = "mmassaultqcif.bar";

    /// <summary>1.0.7's <c>mmassault.mod</c>, measured from the maintainer's
    /// data/games/classic-brew/rushmarine/source/v.1.0.7-lgax8600-176x220/277501/: no reference list holds a phone game.</summary>
    public const string ModSha256 = "682fdc7608fdc9846a95119e9ede4ce3d33227384b6e59908deb713d17496302";
    const long ModSize = 506032;

    /// <summary>1.0.7's <c>mmassaultqcif.bar</c>, measured from the same folder.</summary>
    public const string BarSha256 = "d91026640c939dac6fa3d02e40dd56845729c01c8f14f0c569e6322f0c5df844";
    const long BarSize = 215704;

    /// <summary>No file of the game is near this size: a bigger one is never read for one.</summary>
    const long MaxFile = 1L << 20;

    /// <summary>The sound bank in the pack (Core.ClassicBrew's <c>RushMarineGame.SoundBankFile</c>).</summary>
    public const string SoundBankFile = "soundbank.sf2";

    /// <summary>GeneralUser GS 2.0.3's <c>GeneralUser-GS.sf2</c> at the commit scripts/fetch-soundbank.sh pins
    /// (github.com/mrbumpy409/GeneralUser-GS, 684543d5), measured from that download on 2026-12-23.</summary>
    public const string SoundBankSha256 = "9575028c7a1f589f5770fccc8cff2734566af40cd26ed836944e9a5152688cfe";
    const long SoundBankSize = 32319396;
    const long MaxSoundBank = 40L << 20;

    const string SoundBankWords = "the free General MIDI sound bank GeneralUser GS 2.0.3 (GeneralUser-GS.sf2, which repos/mme-classic-brew/scripts/fetch-soundbank.sh fetches)";

    public override IReadOnlyList<string> Options => ["soundbank"];

    static int PackVersion => PackVersions.Embedded(typeof(RushMarineExtractor).Assembly, "rushmarine");

    public override string Game => "rushmarine";

    public override string From => "the folder of your Mega Man: Rush Marine 1.0.7 (BREW, 176x220) holding mmassault.mod and mmassaultqcif.bar";

    /// <summary>extract all: the .mod by its SHA-256, its folder as --from; the .bar is read
    /// beside it.</summary>
    public override Installable Install => new()
    {
        Title = "Mega Man: Rush Marine",
        Version = PackVersion,
        Files =
        [
            new Wanted { Words = "your copy of Mega Man: Rush Marine 1.0.7 for BREW (the folder holding its mmassault.mod and mmassaultqcif.bar)", Hash = HashKind.Sha256, Key = ModSha256, MaxBytes = MaxFile, Sizes = [ModSize], Folder = true },
            new Wanted { Words = SoundBankWords, Hash = HashKind.Sha256, Key = SoundBankSha256, MaxBytes = MaxSoundBank, Sizes = [SoundBankSize], AnyName = true, Option = "soundbank", Optional = true },
        ],
    };

    public override void Write(ExtractRun run)
    {
        string folder = run.FromFolder;
        // both found before either is read: a missing one is named as missing, never as another build's
        string mod = PlayerFiles.Find(folder, ModFile, From), bar = PlayerFiles.Find(folder, BarFile, From);
        Checked(mod, ModSha256, "1.0.7's", From);
        Checked(bar, BarSha256, "1.0.7's", From);
        long modBytes = run.Copy(mod, ModFile);
        long barBytes = run.Copy(bar, BarFile);
        run.Progress($"{ModFile}: {modBytes} bytes; {BarFile}: {barBytes} bytes");
        var files = new JsonFields { (ModFile, ModSha256), (BarFile, BarSha256) };
        long bankBytes = 0;
        if (run.Options.TryGetValue("soundbank", out var soundBank))
        {
            if (!File.Exists(soundBank)) throw new ExtractException($"no file {soundBank}: the soundbank option names {SoundBankWords}");
            if (new FileInfo(soundBank).Length != SoundBankSize) throw new ExtractException($"{soundBank} is {new FileInfo(soundBank).Length} bytes, not the {SoundBankSize} of {SoundBankWords}");
            Checked(soundBank, SoundBankSha256, "GeneralUser GS 2.0.3's", SoundBankWords);
            bankBytes = run.Copy(soundBank, SoundBankFile);
            files.Add((SoundBankFile, SoundBankSha256));
            run.Progress($"{SoundBankFile}: {bankBytes} bytes");
        }
        else run.Progress($"no sound bank given: the game plays silent until the pack is made with {SoundBankWords}");
        int version = PackVersion;
        var manifest = new JsonFields
        {
            ("game", Game),
            ("packVersion", version),
            ("build", "1.0.7"),
            ("builtAt", run.BuiltAt),
            ("files", files),
        };
        run.WriteText("manifest.json", ManifestJson.Write(manifest));
        run.Progress($"rushmarine pack v{version}: {files.Count} files, {modBytes + barBytes + bankBytes} bytes");
    }

    // refuses a file whose bytes are not the pinned ones
    static void Checked(string path, string sha256, string whose, string wanted)
    {
        string found = PlayerFiles.Sha256(File.ReadAllBytes(path));
        if (found != sha256)
            throw new ExtractException($"{path} has SHA-256 {found}, not {whose} ({sha256}): give {wanted}");
    }
}
