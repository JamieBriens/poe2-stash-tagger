using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StashTagger.Core;

public enum StatMatch { All, AtLeast, None }

/// <summary>A stat from <see cref="ItemStats.Names"/>, or any mod line with # for its number. No min or max: it only has to be there.</summary>
public sealed class StatFilter
{
    public string Stat { get; set; } = "";
    public double? Min { get; set; }
    public double? Max { get; set; }
}

public sealed class StatGroup
{
    public StatMatch Match { get; set; } = StatMatch.All;
    /// <summary>For AtLeast.</summary>
    public int Count { get; set; } = 1;
    public List<StatFilter> Stats { get; set; } = [];
}

/// <summary>Every condition that is set must hold. Empty lists and nulls mean "any".</summary>
public sealed class Filter
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Verdict Action { get; set; }
    public List<string> Classes { get; set; } = [];
    /// <summary>Base types, such as Sapphire Ring. Also found inside a magic item's name.</summary>
    public List<string> Bases { get; set; } = [];
    public List<string> Rarities { get; set; } = [];
    public int? MinItemLevel { get; set; }
    public int? MaxItemLevel { get; set; }
    public bool? Corrupted { get; set; }
    public bool? Identified { get; set; }
    public List<StatGroup> StatGroups { get; set; } = [];
}

/// <summary>The rarest item that may be called a start for crafting, whatever the filters say.</summary>
public enum CraftLimit { Nothing, Normal, Magic, Any }

public sealed class FilterSet
{
    public string Name { get; set; } = "";
    /// <summary>For items no filter matches.</summary>
    public Verdict Otherwise { get; set; } = Verdict.Check;
    public List<Filter> Filters { get; set; } = [];

    /// <summary>The user's own choice for all sets, so it isn't shared with one.</summary>
    [JsonIgnore] public CraftLimit CraftUpTo { get; set; } = CraftLimit.Any;
    [JsonIgnore] public bool BuiltIn { get; set; }
    [JsonIgnore] public string? File { get; set; }

    /// <summary>Throws on a broken file, so the caller can say what is wrong.</summary>
    public static FilterSet Parse(string json)
    {
        var set = JsonSerializer.Deserialize<FilterSet>(json, JsonFiles.Options) ?? throw new JsonException("the file is empty");
        // "null" written by hand where a list belongs
        if (set.Filters?.Any(f => f != null && (!FilterEngine.Order.Contains(f.Action) || f.StatGroups?.Any(g => g != null && !Enum.IsDefined(g.Match)) == true)) == true
            || !FilterEngine.Order.Contains(set.Otherwise)) throw new JsonException("it has an unknown action or match type");
        set.Name ??= "";
        set.Filters = set.Filters?.Where(f => f != null).ToList() ?? [];
        foreach (var f in set.Filters)
        {
            f.Name ??= "";
            f.Classes ??= [];
            f.Rarities ??= [];
            f.Bases = f.Bases?.Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()).ToList() ?? [];
            f.StatGroups = f.StatGroups?.Where(g => g != null).ToList() ?? [];
            foreach (var g in f.StatGroups) g.Stats = g.Stats?.Where(s => s?.Stat != null).ToList() ?? [];
        }
        return set;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonFiles.Options);

    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, JsonFiles.Options), JsonFiles.Options)!;
}

public static class JsonFiles
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };
}

public sealed record Decision(Verdict Verdict, string Reason);

public static class FilterEngine
{
    /// <summary>The order the actions are tried in; the first filter that matches decides.</summary>
    public static readonly Verdict[] Order = [Verdict.Market, Verdict.Check, Verdict.Craft, Verdict.Disenchant, Verdict.Vendor];

    public static readonly string[] Rarities = ["Normal", "Magic", "Rare", "Unique"];

    // Item classes containing any of these never get a label.
    private static readonly string[] NotGear =
        ["Currency", "Gem", "Socketable", "Augment", "Rune", "Omen", "Quest", "Fragment"];

    // These have affixes and sell, but aren't gear: only a filter that names their type labels them.
    private static readonly string[] NotWorn = ["Waystone", "Map", "Tablet", "Logbook"];

    /// <summary>Null for things that get no label at all (currency, gems, waystones...).</summary>
    public static Decision? Evaluate(ParsedItem item, FilterSet set)
    {
        if (item.Rarity is "Currency" or "Gem" or "Quest"
            || NotGear.Any(c => item.ItemClass.Contains(c, StringComparison.OrdinalIgnoreCase))) return null;
        var stats = new ItemStats(item);
        var named = NotWorn.Any(c => item.ItemClass.Contains(c, StringComparison.OrdinalIgnoreCase));
        foreach (var action in Order.Where(a => a != Verdict.Craft || ForCrafting(item, set.CraftUpTo)))
            if (set.Filters.FirstOrDefault(f => f.Enabled && f.Action == action && (!named || f.Classes.Count > 0) && Matches(f, item, stats)) is { } hit)
                return new Decision(action, hit.Name);
        return named ? null : new Decision(set.Otherwise, "no filter matched");
    }

    public static bool ForCrafting(ParsedItem item, CraftLimit upTo) => upTo switch
    {
        CraftLimit.Nothing => false,
        CraftLimit.Normal => item.Rarity == "Normal",
        CraftLimit.Magic => item.Rarity is "Normal" or "Magic",
        _ => true,
    };

    /// <summary>The label once the price is known. An item worth little goes where the filters send things not worth selling.</summary>
    public static Verdict Priced(ParsedItem item, FilterSet set, Worth worth)
    {
        if (worth != Worth.Little) return worth == Worth.Market ? Verdict.Market : Verdict.Check;
        var rest = new FilterSet
        {
            CraftUpTo = set.CraftUpTo,
            Filters = set.Filters.Where(f => f.Action is Verdict.Disenchant or Verdict.Vendor
                // A base is cheap by nature; a rare the market doesn't want is no longer a good start.
                || f.Action == Verdict.Craft && item.Rarity is ("Normal" or "Magic")).ToList(),
            Otherwise = set.Otherwise is Verdict.Disenchant or Verdict.Vendor ? set.Otherwise
                : item.Rarity is "Rare" or "Unique" ? Verdict.Disenchant : Verdict.Vendor,
        };
        return Evaluate(item, rest)?.Verdict ?? rest.Otherwise;
    }

    /// <summary>Whole words, so that Ring isn't found in Spring; a magic item's name has its base in the middle.</summary>
    private static bool HasBase(ParsedItem item, string name) => $" {item.Base} ".Contains($" {name.Trim()} ", StringComparison.OrdinalIgnoreCase);

    public static bool Matches(Filter f, ParsedItem item, ItemStats stats)
    {
        var groups = f.StatGroups.Select(g => (Group: g, Stats: g.Stats.Where(s => !string.IsNullOrWhiteSpace(s.Stat)).ToList()))
            .Where(g => g.Stats.Count > 0).ToList();
        // A filter with nothing filled in yet would catch every item, so it catches none.
        if (groups.Count == 0 && f.Classes.Count == 0 && f.Bases.Count == 0 && f.Rarities.Count == 0 && f.MinItemLevel == null
            && f.MaxItemLevel == null && f.Corrupted == null && f.Identified == null) return false;

        if (f.Classes.Count > 0 && !f.Classes.Contains(item.ItemClass, StringComparer.OrdinalIgnoreCase)) return false;
        if (f.Bases.Count > 0 && !f.Bases.Any(b => HasBase(item, b))) return false;
        if (f.Rarities.Count > 0 && !f.Rarities.Contains(item.Rarity, StringComparer.OrdinalIgnoreCase)) return false;
        if (f.MinItemLevel is { } low && !(item.ItemLevel >= low)) return false;
        if (f.MaxItemLevel is { } high && !(item.ItemLevel <= high)) return false;
        if (f.Corrupted is { } corrupted && corrupted != item.Corrupted) return false;
        if (f.Identified is { } identified && identified == item.Unidentified) return false;
        return groups.All(g =>
        {
            var hits = g.Stats.Count(s => stats.Value(s.Stat) is { } v && !(v < s.Min) && !(v > s.Max));
            return g.Group.Match switch
            {
                StatMatch.All => hits == g.Stats.Count,
                StatMatch.None => hits == 0,
                _ => hits >= g.Group.Count,
            };
        });
    }
}
