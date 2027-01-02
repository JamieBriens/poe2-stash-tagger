namespace StashTagger.Core;

/// <summary>
/// One number for how good an item's affixes are, so that two excellent ones and a fair one count for as much as four
/// decent ones. Each wanted affix gives its weight when it reaches the "great" value below, much less under it, and
/// up to 1.6 times as much above it. The values are this app's own judgement, not market data.
/// </summary>
public static class AffixScore
{
    public const string Name = "Affix Score";
    private const double Most = 1.6;

    private static readonly string[] OneHand = ["One Hand Maces", "One Hand Swords", "One Hand Axes", "Spears", "Flails", "Daggers", "Claws"];
    private static readonly string[] TwoHand = ["Two Hand Maces", "Two Hand Swords", "Two Hand Axes", "Crossbows", "Quarterstaves", "Talismans"];

    private static (string Stat, double Great, double Weight)[] Resistances(double scale = 1) =>
    [
        ("Fire Resistance", 35, scale), ("Cold Resistance", 35, scale), ("Lightning Resistance", 35, scale), ("Chaos Resistance", 20, 1.2 * scale),
        ("All Elemental Resistances", 14, 1.2 * scale),
    ];

    private static (string, double, double)[] Armour(double life, double ar, double ev, double es) =>
        [("Maximum Life", life, 1.1), ("Armour", ar, 0.9), ("Evasion", ev, 1), ("Energy Shield", es, 1.4), ("Attributes", 30, 0.4), .. Resistances()];

    private static readonly (string, double, double)[] Attacks =
    [
        ("Added Physical Damage", 13, 1.2), ("Added Elemental Damage", 30, 0.9), ("Attack Speed", 12, 1.3),
        ("Critical Hit Chance", 28, 1), ("Critical Damage Bonus", 28, 1.2),
    ];

    private static readonly (string, double, double)[] Spells =
    [
        ("Spell Damage", 90, 1.1), ("Cast Speed", 24, 1.2), ("Critical Damage Bonus", 30, 1.1), ("Levels to any Skills", 4, 1.6), ("Maximum Mana", 120, 0.4),
        ("Damage as Extra Fire", 25, 1), ("Damage as Extra Cold", 25, 1), ("Damage as Extra Lightning", 25, 1), ("Damage as Extra Chaos", 25, 1),
        ("Increased Fire Damage", 90, 1), ("Increased Cold Damage", 90, 1), ("Increased Lightning Damage", 90, 1), ("Increased Chaos Damage", 90, 1),
    ];

    private static readonly Dictionary<string, (string Stat, double Great, double Weight)[]> Wanted = Build();

    private static Dictionary<string, (string, double, double)[]> Build()
    {
        var all = new Dictionary<string, (string, double, double)[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Boots"] = [("Movement Speed", 30, 1.6), ("Rarity of Items", 18, 1), .. Armour(110, 300, 280, 140)],
            ["Gloves"] = [("Rarity of Items", 18, 1), ("Levels to any Skills", 2, 1.5), .. Attacks, .. Armour(110, 300, 280, 140)],
            ["Helmets"] = [("Rarity of Items", 18, 1), ("Levels to any Skills", 2, 1.5), ("Critical Hit Chance", 28, 0.9), .. Armour(120, 400, 360, 180)],
            ["Body Armours"] = [("Spirit", 50, 1.6), .. Armour(190, 900, 800, 400)],
            ["Shields"] = [("Maximum Resistances", 2, 1.5), ("Levels to any Skills", 2, 1.2), .. Armour(130, 600, 500, 230)],
            ["Bucklers"] = Armour(120, 400, 330, 150),
            ["Foci"] = [.. Spells.Where(s => s.Item1 != "Maximum Mana"), .. Armour(120, 400, 330, 190)],
            ["Rings"] = [("Maximum Life", 90, 1), ("Rarity of Items", 18, 1.3), ("Attributes", 28, 0.5), ("Maximum Mana", 120, 0.6), ("Cast Speed", 18, 1.1), ("Spell Damage", 25, 1), .. Attacks, .. Resistances()],
            ["Amulets"] = [("Maximum Life", 95, 1), ("Spirit", 40, 1.6), ("Levels to any Skills", 2, 1.5), ("Rarity of Items", 18, 1.3), ("Attributes", 28, 0.5),
                ("Cast Speed", 20, 1.1), ("Spell Damage", 25, 0.9), ("Maximum Mana", 120, 0.6), .. Attacks, .. Resistances()],
            ["Belts"] = [("Maximum Life", 120, 1.2), ("Attributes", 28, 0.4), .. Resistances()],
            ["Quivers"] = [("Levels to any Skills", 2, 1.6), .. Attacks],
            ["Sceptres"] = [("Spirit", 150, 1.5), ("Levels to Minion Skills", 3, 1.5), ("Minion Damage", 60, 1), ("Minion Life", 40, 1), ("Maximum Mana", 120, 0.4)],
            ["Wands"] = Spells,
            ["Staves"] = Spells.Select(s => (s.Item1, s.Item2 * (s.Item1 is "Cast Speed" or "Critical Damage Bonus" ? 1.4 : 1.6), s.Item3)).ToArray(),
            // The whole of a weapon is its damage, so that alone has to be enough.
            ["Bows"] = [("Physical DPS", 330, 3), ("Elemental DPS", 360, 2.6), ("Levels to any Skills", 4, 1.2)],
        };
        foreach (var c in OneHand) all[c] = [("Physical DPS", 300, 3), ("Elemental DPS", 330, 2.6), ("Levels to any Skills", 4, 1.2)];
        foreach (var c in TwoHand) all[c] = [("Physical DPS", 450, 3), ("Elemental DPS", 480, 2.6), ("Levels to any Skills", 5, 1.2)];
        return all;
    }

    /// <summary>What one stat adds on an item of this class.</summary>
    public static double Of(string itemClass, string stat, double value)
    {
        if (!Wanted.TryGetValue(itemClass, out var wanted)) return 0;
        foreach (var (name, great, weight) in wanted)
            if (name.Equals(stat, StringComparison.OrdinalIgnoreCase)) return weight * Math.Min(Most, value / great * (value / great));
        return 0;
    }

    public static double Total(string itemClass, IReadOnlyDictionary<string, double> stats) => Math.Round(stats.Sum(s => Of(itemClass, s.Key, s.Value)), 2);
}
