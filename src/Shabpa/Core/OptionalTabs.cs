namespace Shabpa.Core;

/// <summary>The tabs the person may switch off in Settings. Off means the tab is gone from the list and what it ran in the background is stopped. Home, Settings, Updates and Donate always stay.
/// The donation link must remain available even when an older settings file lists it as hidden.</summary>
public static class OptionalTabs
{
    public static readonly IReadOnlyList<(string Key,string Fa,string En)> All =
        FeatureCatalog.Optional.Select(m=>(m.Key,m.Fa,m.En)).ToArray();

    public static bool Contains(string key) => All.Any(t => t.Key == key);

    /// <summary>Keeps only real, switchable keys, each once (a hand-edited or old settings file cannot hide Home, Settings or Donate).</summary>
    public static List<string> Clean(IEnumerable<string>? keys) => [.. (keys ?? []).Where(Contains).Distinct()];
}
