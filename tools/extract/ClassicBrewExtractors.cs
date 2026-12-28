namespace Extract.ClassicBrew;

/// <summary>This part's extractors, the list megaman-engine's tools/app-cli takes them from.</summary>
public static class ClassicBrewExtractors
{
    public static IReadOnlyList<Extractor> All { get; } = [new RushMarineExtractor()];
}
