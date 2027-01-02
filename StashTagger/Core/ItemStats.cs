using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

/// <summary>The values filters compare against, worked out from one item's text.</summary>
public sealed class ItemStats
{
    // Several matching lines add up; a line with two captures is a damage range and counts as its average.
    private static readonly (string Name, Regex Pattern)[] Lines = new (string, string)[]
    {
        ("Maximum Life", @"^\+(\d+) to maximum Life$"),
        ("Maximum Mana", @"^\+(\d+) to maximum Mana$"),
        ("Added Energy Shield", @"^\+(\d+) to maximum Energy Shield$"),
        ("Fire Resistance", @"^\+(\d+)% to Fire Resistance$"),
        ("Cold Resistance", @"^\+(\d+)% to Cold Resistance$"),
        ("Lightning Resistance", @"^\+(\d+)% to Lightning Resistance$"),
        ("Chaos Resistance", @"^\+(\d+)% to Chaos Resistance$"),
        ("All Elemental Resistances", @"^\+(\d+)% to all Elemental Resistances$"),
        ("Maximum Resistances", @"^\+(\d+)% to all Maximum (?:Elemental )?Resistances$"),
        ("Movement Speed", @"^(\d+)% increased Movement Speed$"),
        ("Spirit", @"^\+(\d+) to Spirit$"),
        ("Rarity of Items", @"^(\d+)% increased Rarity of Items found$"),
        ("Attributes", @"^\+(\d+) to (?:Strength|Dexterity|Intelligence|all Attributes|Strength and \w+|Dexterity and Intelligence)$"),
        ("Levels to any Skills", @"^\+(\d+) to Level of all .*Skills$"),
        ("Levels to Spell Skills", @"^\+(\d+) to Level of all .*Spell Skills$"),
        ("Levels to Melee Skills", @"^\+(\d+) to Level of all .*Melee Skills$"),
        ("Levels to Projectile Skills", @"^\+(\d+) to Level of all .*Projectile Skills$"),
        ("Added Physical Damage", @"^Adds (\d+) to (\d+) Physical Damage to Attacks$"),
        ("Added Elemental Damage", @"^Adds (\d+) to (\d+) (?:Fire|Cold|Lightning) Damage to Attacks$"),
        ("Attack Speed", @"^(\d+)% increased Attack Speed$"),
        ("Cast Speed", @"^(\d+)% increased Cast Speed$"),
        ("Critical Hit Chance", @"^(\d+)% increased Critical Hit Chance(?: for Attacks)?$"),
        ("Critical Damage Bonus", @"^(\d+)% increased Critical Damage Bonus$"),
        ("Spell Damage", @"^(\d+)% increased Spell Damage$"),
        ("Light Radius", @"^(\d+)% increased Light Radius$"),
        ("Increased Fire Damage", @"^(\d+)% increased Fire Damage$"),
        ("Added Fire Damage", @"^Adds (\d+) to (\d+) Fire Damage to Attacks$"),
        ("Damage as Extra Fire", @"^Gain (\d+)% of Damage as Extra Fire Damage$"),
        ("Levels to Fire Skills", @"^\+(\d+) to Level of all Fire (?:Spell )?Skills$"),
        ("Increased Cold Damage", @"^(\d+)% increased Cold Damage$"),
        ("Added Cold Damage", @"^Adds (\d+) to (\d+) Cold Damage to Attacks$"),
        ("Damage as Extra Cold", @"^Gain (\d+)% of Damage as Extra Cold Damage$"),
        ("Levels to Cold Skills", @"^\+(\d+) to Level of all Cold (?:Spell )?Skills$"),
        ("Increased Lightning Damage", @"^(\d+)% increased Lightning Damage$"),
        ("Added Lightning Damage", @"^Adds (\d+) to (\d+) Lightning Damage to Attacks$"),
        ("Damage as Extra Lightning", @"^Gain (\d+)% of Damage as Extra Lightning Damage$"),
        ("Levels to Lightning Skills", @"^\+(\d+) to Level of all Lightning (?:Spell )?Skills$"),
        ("Increased Chaos Damage", @"^(\d+)% increased Chaos Damage$"),
        ("Damage as Extra Chaos", @"^Gain (\d+)% of Damage as Extra Chaos Damage$"),
        ("Levels to Chaos Skills", @"^\+(\d+) to Level of all Chaos (?:Spell )?Skills$"),
        ("Minion Damage", @"^Minions deal (\d+)% increased Damage$"),
        ("Minion Life", @"^Minions have (\d+)% increased maximum Life$"),
        ("Levels to Minion Skills", @"^\+(\d+) to Level of all Minion Skills$"),
    }.Select(x => (x.Item1, new Regex(x.Item2, RegexOptions.IgnoreCase))).ToArray();

    private static readonly string[] Computed =
    [
        "Total Resistances", "Armour", "Evasion", "Energy Shield", "Physical DPS", "Elemental DPS", "Total DPS",
        "Quality", "Rune Sockets", "Open Prefixes and Suffixes", "Open Affixes", AffixScore.Name,
    ];

    /// <summary>The ready-made stats, for the editor's list.</summary>
    public static IReadOnlyList<string> Names { get; } = Lines.Select(l => l.Name).Concat(Computed).Order().ToList();

    private static readonly ConcurrentDictionary<string, Regex> Custom = new();
    private readonly Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly ParsedItem _item;

    public ItemStats(ParsedItem item)
    {
        _item = item;
        var rolled = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); // without what the base or a rune gives
        foreach (var mod in item.Mods)
            foreach (var (name, pattern) in Lines)
                if (Read(pattern, mod.Text) is { } v)
                {
                    Add(name, v);
                    if (mod.Kind is not (ModKind.Implicit or ModKind.Rune or ModKind.Enchant)) rolled[name] = rolled.GetValueOrDefault(name) + v;
                }

        double Get(string n) => _values.GetValueOrDefault(n);
        Add("Total Resistances", Get("Fire Resistance") + Get("Cold Resistance") + Get("Lightning Resistance")
                                 + 3 * Get("All Elemental Resistances") + Get("Chaos Resistance"));
        Add("Armour", Property("Armour"));
        Add("Evasion", Math.Max(Property("Evasion Rating"), Property("Evasion")));
        Add("Energy Shield", Property("Energy Shield"));
        // The item's own total already includes a spirit mod on it.
        if (Property("Spirit") > Get("Spirit")) _values["Spirit"] = Property("Spirit");
        var speed = Property("Attacks per Second");
        var physical = Damage("Physical Damage") * speed;
        var elemental = new[] { "Elemental Damage", "Fire Damage", "Cold Damage", "Lightning Damage" }.Sum(Damage) * speed;
        Add("Physical DPS", physical);
        Add("Elemental DPS", elemental);
        Add("Total DPS", physical + elemental + Damage("Chaos Damage") * speed);
        Add("Quality", Property("Quality"));
        if (item.Properties.TryGetValue("Sockets", out var sockets)) Add("Rune Sockets", sockets.Count(c => c == 'S'));
        if (item is { Unidentified: false, Corrupted: false, Mirrored: false, Rarity: "Rare" or "Magic" })
        {
            // Without the prefix and suffix headings an affix with two lines counts twice, so there may be more room than this.
            var most = item.Rarity == "Magic" ? 2 : item.ItemClass.Equals("Jewels", StringComparison.OrdinalIgnoreCase) ? 4 : 6;
            var used = item.AffixTypesKnown ? item.Affixes(ModKind.Prefix) + item.Affixes(ModKind.Suffix) : item.Mods.Count(m => m.Kind == ModKind.Explicit);
            Add("Open Affixes", Math.Max(0, most - used));
        }
        if (item is { Unidentified: false, Rarity: "Rare" or "Magic" })
        {
            foreach (var total in new[] { "Armour", "Evasion", "Energy Shield", "Physical DPS", "Elemental DPS" })
                if (_values.TryGetValue(total, out var t)) rolled[total] = t;
            // A sceptre has its spirit from the start; anywhere else it is an affix.
            Add(AffixScore.Name, AffixScore.Total(item.ItemClass, rolled));
        }
        // Only known when the copied text says which mods are prefixes and suffixes.
        if (item is { Rarity: "Rare", AffixTypesKnown: true, Corrupted: false })
            Add("Open Prefixes and Suffixes", Math.Max(0, 3 - item.Affixes(ModKind.Prefix)) + Math.Max(0, 3 - item.Affixes(ModKind.Suffix)));
    }

    /// <summary>What the item has, for showing next to a filter.</summary>
    public IEnumerable<KeyValuePair<string, double>> All => _values.OrderBy(v => v.Key);

    /// <summary>Null when the item doesn't have it.</summary>
    public double? Value(string stat)
    {
        stat = stat.Trim();
        if (_values.TryGetValue(stat, out var known)) return known;
        if (stat.Length == 0 || Names.Contains(stat, StringComparer.OrdinalIgnoreCase)) return null;
        var pattern = Custom.GetOrAdd(stat, Template);
        var found = _item.Mods.Select(m => Read(pattern, m.Text)).Where(v => v != null).ToList();
        return found.Count == 0 ? null : found.Sum();
    }

    /// <summary>"#% increased Light Radius" matches that whole line; text without a # matches any line containing it.</summary>
    private static Regex Template(string text) => new(text.Contains('#')
        ? "^" + string.Join(@"([+-]?\d+(?:\.\d+)?)", text.Split('#').Select(Regex.Escape)) + "$"
        : Regex.Escape(text), RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));

    /// <summary>Null if the line doesn't match, 1 if it does but has no number.</summary>
    private static double? Read(Regex pattern, string line)
    {
        Match match;
        try { match = pattern.Match(line); }
        catch (RegexMatchTimeoutException) { return null; } // a silly pattern in a shared set
        if (!match.Success) return null;
        var numbers = match.Groups.Values.Skip(1).Where(g => g.Success).Select(g => Number(g.Value)).ToList();
        return numbers.Count == 0 ? 1 : numbers.Average();
    }

    private void Add(string name, double value)
    {
        if (value != 0) _values[name] = _values.GetValueOrDefault(name) + value;
    }

    private static double Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private double Property(string key) =>
        _item.Properties.TryGetValue(key, out var text) && Regex.Match(text, @"\d+(\.\d+)?") is { Success: true } m ? Number(m.Value) : 0;

    private double Damage(string key) => _item.Properties.TryGetValue(key, out var text)
        ? Regex.Matches(text, @"(\d+)-(\d+)").Sum(m => (Number(m.Groups[1].Value) + Number(m.Groups[2].Value)) / 2) : 0;
}
