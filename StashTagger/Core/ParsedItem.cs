namespace StashTagger.Core;

public enum ModKind { Explicit, Prefix, Suffix, Implicit, Rune, Enchant, Unique }

public sealed record RollRange(double Min, double Max);

/// <summary>One stat line. Text has the roll ranges stripped.</summary>
public sealed record ModLine(string Text, ModKind Kind, int? Tier, string? AffixName,
    IReadOnlyList<double> Values, IReadOnlyList<RollRange> Ranges, int Group)
{
    /// <summary>Stays on the item whatever is done to it, which is often what it sells for.</summary>
    public bool Fractured { get; init; }
}

public sealed class ParsedItem
{
    public string ItemClass { get; set; } = "";
    public string Rarity { get; set; } = "";
    public string Name { get; set; } = "";
    public string Base { get; set; } = "";
    public int? ItemLevel { get; set; }
    public string Requirements { get; set; } = "";
    public Dictionary<string, string> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ModLine> Mods { get; } = [];
    public bool Corrupted { get; set; }
    public bool Unidentified { get; set; }
    public bool Mirrored { get; set; }

    /// <summary>True when the text came with prefix/suffix headers (Ctrl+Alt+C).</summary>
    public bool AffixTypesKnown { get; set; }

    public bool SameAs(ParsedItem other) =>
        (ItemClass, Rarity, Name, Base, ItemLevel, Corrupted, Unidentified) == (other.ItemClass, other.Rarity, other.Name, other.Base, other.ItemLevel, other.Corrupted, other.Unidentified)
        && Mods.Select(m => m.Text).Order(StringComparer.Ordinal).SequenceEqual(other.Mods.Select(m => m.Text).Order(StringComparer.Ordinal));

    public int Affixes(ModKind kind) => Mods.Where(m => m.Kind == kind).Select(m => m.Group).Distinct().Count();
}
