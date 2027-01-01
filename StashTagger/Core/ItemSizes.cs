using System.Text.Json;

namespace StashTagger.Core;

/// <summary>
/// Exact sizes by base item name, for the few item classes that come in more than one size.
/// Built into the app by tools/make_sizes.py from the RePoE data.
/// </summary>
public static class ItemSizes
{
    private static readonly Lazy<Dictionary<string, Size>> Known = new(() =>
    {
        using var stream = typeof(ItemSizes).Assembly.GetManifestResourceStream("item-sizes.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, int[]>>(stream)!
            .ToDictionary(x => x.Key, x => new Size(x.Value[0], x.Value[1]));
    });

    /// <summary>Magic names wrap the base name in affixes, so the longest base found inside the name wins.</summary>
    public static Size? Find(string? name) => string.IsNullOrEmpty(name) ? null
        : Known.Value.TryGetValue(name, out var exact) ? exact
        : Known.Value.Where(x => name.Contains(x.Key, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Key.Length).Select(x => (Size?)x.Value).FirstOrDefault();
}
