using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace StashTagger.Core;

/// <summary>Market: even the cheapest sells for enough. Check: only the cheapest few don't. Little: not worth selling.</summary>
public enum Worth { Market, Check, Little }

/// <summary>How searches are made. Kept between runs.</summary>
public sealed class TradeOptions
{
    public string League { get; set; } = "Conquerors of Wraeclast";
    /// <summary>The site's word for who to show: securable, available, online or any.</summary>
    public string Sellers { get; set; } = "securable";
    public double MinPercent { get; set; } = 80;
    public bool UseMax { get; set; }
    public double MaxPercent { get; set; } = 110;
    /// <summary>All but one of the picked stats is enough.</summary>
    public bool Loose { get; set; }
    public int MostStats { get; set; } = 4;
    public bool CombineResistances { get; set; } = true;
    /// <summary>Armour and jewellery by their own mods, one by one, as the game's price check does, instead of by totals.</summary>
    public bool OwnMods { get; set; }
    /// <summary>What is left from longer ago is often a price nobody can buy at, so listings of the last days go first.</summary>
    public bool RecentFirst { get; set; } = true;
    public bool SearchAtOnce { get; set; } = true;
    /// <summary>Which labels get a price: all, worth (Market and Check) or off. Version 18 saved another default as "prices", so that is not read.</summary>
    public string AutoPrices { get; set; } = "off";

    /// <summary>Once a price is known it decides the label, instead of the filters.</summary>
    public bool PriceDecides { get; set; } = true;
    /// <summary>Worth putting on the market from this much.</summary>
    public double MarketFrom { get; set; } = 1;
    public string MarketCurrency { get; set; } = "exalted";

    /// <summary>The currencies a minimum can be in, by the site's names, most valuable first.</summary>
    public static readonly (string Id, string Name)[] Coins =
        [("divine", "Divine"), ("chaos", "Chaos"), ("exalted", "Exalted"), ("regal", "Regal"), ("aug", "Augmentation"), ("transmute", "Transmutation")];

    // No exchange rates are known. In January 2027 a chaos was worth a little over 20 exalted, so up to this many of one
    // currency are taken to be worth less than one of a better currency. Past that, the order the site lists them in decides.
    private const int StepUp = 20;

    private bool? Enough(Listing l)
    {
        if (l.Currency == "mirror") return true;
        int Rank(string id) => Array.FindIndex(Coins, c => c.Id == id);
        var (mine, its) = (Rank(MarketCurrency), Rank(l.Currency));
        if (mine < 0 || its < 0) return null;
        return its == mine ? l.Amount >= MarketFrom
            : its < mine ? (MarketFrom <= StepUp * l.Amount ? true : null)
            : l.Amount <= StepUp * MarketFrom ? false : null;
    }

    /// <summary>
    /// What the prices say, or null when they don't settle it. The site sorts by value, so a listing that can't be
    /// judged itself is worth enough if one before it is, and too little if one after it is.
    /// </summary>
    /// <param name="atLeast">The listings are plainer than the item, so a low price says nothing.</param>
    public Worth? Judge(IReadOnlyList<Listing> listings, bool atLeast = false)
    {
        if (!PriceDecides || listings.Count == 0) return null;
        var each = listings.Select(Enough).ToList();
        bool? At(int i) => each[i] ?? (each.Take(i).Contains(true) ? true : each.Skip(i + 1).Contains(false) ? false : null);
        if (At(0) == true) return Worth.Market;
        // The cheapest can be bait, so a low price only counts when it isn't the only one.
        if (atLeast || listings.Count < 3) return null;
        return At(listings.Count / 2) switch { true => Worth.Check, false => Worth.Little, _ => null };
    }

    /// <summary>
    /// The cheapest. The usual price too where the cheapest is too low to sell for and that isn't, or the label would seem to
    /// contradict it, and where it is in a better currency: then the cheapest is likely a bargain or bait.
    /// </summary>
    public string Shown(IReadOnlyList<Listing> listings, Worth? worth)
    {
        int Rank(Listing l) => l.Currency == "mirror" ? -1 : Array.FindIndex(Coins, c => c.Id == l.Currency) is var i and >= 0 ? i : int.MaxValue;
        var (cheapest, usual) = (listings[0], listings[listings.Count / 2]);
        return worth == Worth.Check || (listings.Count >= 3 && worth == Worth.Market && Rank(usual) < Rank(cheapest)) ? $"{cheapest.Price} ~{usual.Price}" : cheapest.Price;
    }

    public bool Wants(Verdict verdict) => AutoPrices == "all" || (AutoPrices != "off" && verdict is (Verdict.Market or Verdict.Check));

    public static readonly (string Name, double Min, bool UseMax, double Max, bool Loose, bool OwnMods)[] Modes =
        [("Like the game", 80, true, 120, false, true), ("Similar", 80, false, 110, false, false), ("Close match", 90, true, 110, false, false), ("Loose", 80, false, 110, true, false)];

    public void Use(string mode)
    {
        foreach (var m in Modes)
            if (m.Name == mode) (MinPercent, UseMax, MaxPercent, Loose, OwnMods) = (m.Min, m.UseMax, m.Max, m.Loose, m.OwnMods);
    }

    public string? Mode => Modes.Where(m => m.Min == MinPercent && m.UseMax == UseMax && m.Loose == Loose && m.OwnMods == OwnMods && (!UseMax || m.Max == MaxPercent))
        .Select(m => m.Name).FirstOrDefault();

    /// <summary>What someone who never changed anything gets.</summary>
    public static TradeOptions Fresh()
    {
        var options = new TradeOptions();
        options.Use("Like the game");
        return options;
    }

    public static TradeOptions Load(string file)
    {
        try
        {
            var options = JsonSerializer.Deserialize<TradeOptions>(File.ReadAllText(file), JsonFiles.Options) ?? Fresh();
            if (options is { MinPercent: 85, UseMax: false, Loose: false }) options.Use("Like the game"); // the default up to 1.2.1
            options.League ??= "";
            options.Sellers ??= "securable";
            options.AutoPrices ??= "off";
            if (Array.FindIndex(Coins, c => c.Id == options.MarketCurrency) < 0) options.MarketCurrency = "exalted";
            if (!(options.MarketFrom > 0)) options.MarketFrom = 1;
            return options;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Fresh(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, JsonFiles.Options));
    }
}

/// <summary>One stat that can be searched for. Ids: any of them will do. Property: an equipment filter instead of a mod.</summary>
public sealed class TradeStat
{
    public required string Name { get; init; }
    public IReadOnlyList<string> Ids { get; init; } = [];
    public string? Property { get; init; }
    /// <summary>Null when only having the mod matters.</summary>
    public double? Value { get; init; }
    public bool Implicit { get; init; }
    public IReadOnlyList<ModLine> Mods { get; init; } = [];
    public bool Picked { get; set; }
    /// <summary>How far past the filters' minimum it is; 0 when no filter asks for it.</summary>
    public double Worth { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
}

/// <summary>
/// Works out a search for an item, and the link that opens it on the official trade site.
/// </summary>
public static class Trade
{
    private sealed record Entry(string[]? E, string[]? I, string? W, string? A, int N);

    private static readonly Dictionary<string, Entry> Known = LoadKnown();

    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Amulets"] = "accessory.amulet", ["Belts"] = "accessory.belt", ["Rings"] = "accessory.ring",
        ["Body Armours"] = "armour.chest", ["Boots"] = "armour.boots", ["Gloves"] = "armour.gloves", ["Helmets"] = "armour.helmet",
        ["Quivers"] = "armour.quiver", ["Foci"] = "armour.focus", ["Bucklers"] = "armour.buckler",
        ["Bows"] = "weapon.bow", ["Crossbows"] = "weapon.crossbow", ["Claws"] = "weapon.claw", ["Daggers"] = "weapon.dagger",
        ["One Hand Axes"] = "weapon.oneaxe", ["One Hand Maces"] = "weapon.onemace", ["One Hand Swords"] = "weapon.onesword",
        ["Two Hand Axes"] = "weapon.twoaxe", ["Two Hand Maces"] = "weapon.twomace", ["Two Hand Swords"] = "weapon.twosword",
        ["Sceptres"] = "weapon.sceptre", ["Staves"] = "weapon.staff", ["Quarterstaves"] = "weapon.warstaff", ["Wands"] = "weapon.wand",
        ["Spears"] = "weapon.spear", ["Flails"] = "weapon.flail", ["Talismans"] = "weapon.talisman", ["Traps"] = "weapon.trap", ["Trap Tools"] = "weapon.trap",
        ["Fishing Rods"] = "weapon.rod", ["Jewels"] = "jewel", ["Charms"] = "flask.charm", ["Relics"] = "sanctum.relic",
        ["Waystones"] = "map.waystone", ["Tablet"] = "map.tablet",
    };

    /// <summary>The bases the standard filters name: enough to find those in a magic item's name.</summary>
    private static readonly Lazy<string[]> KnownBases = new(() => FilterStore.BuiltIn().Filters.SelectMany(f => f.Bases).Distinct().ToArray());

    private static readonly string[] ArmourClasses = ["Body Armours", "Boots", "Gloves", "Helmets", "Shields", "Bucklers", "Foci"];

    // Rolls that rarely sell an item; only searched for when a filter asks.
    private static readonly string[] Dull = ["stun threshold", "light radius", "attribute requirements", "thorns", "life regeneration", "mana regeneration", "accuracy", "Physical DPS", "Elemental DPS"];

    private static readonly (string Name, string Id, Regex Line)[] Totals =
    [
        ("Total life", "pseudo.pseudo_total_life", new(@"^\+(\d+) to maximum Life$", RegexOptions.IgnoreCase)),
        ("Total mana", "pseudo.pseudo_total_mana", new(@"^\+(\d+) to maximum Mana$", RegexOptions.IgnoreCase)),
    ];

    private static readonly Regex Resistance = new(@"^\+(\d+)% to (all Elemental Resistances|(?:Fire|Cold|Lightning|Chaos) Resistance)$", RegexOptions.IgnoreCase);

    private static Dictionary<string, Entry> LoadKnown()
    {
        using var stream = typeof(Trade).Assembly.GetManifestResourceStream("trade-stats.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Entry>>(stream, JsonFiles.Options)!;
    }

    private static bool IsWeapon(ParsedItem item) => Categories.TryGetValue(item.ItemClass, out var c) && c.StartsWith("weapon.");

    /// <summary>Everything on the item that can be searched for, with the ones worth searching for picked.</summary>
    public static List<TradeStat> Stats(ParsedItem item, FilterSet filters, TradeOptions options)
    {
        var armour = ArmourClasses.Contains(item.ItemClass, StringComparer.OrdinalIgnoreCase);
        var weapon = IsWeapon(item);
        var all = new ItemStats(item);
        var rows = new List<TradeStat>();
        void Property(string name, string id, string stat)
        {
            if (all.Value(stat) is { } v and > 0) rows.Add(new TradeStat { Name = name, Property = id, Value = Math.Round(v, 1) });
        }
        if (armour)
        {
            Property("Armour", "ar", "Armour");
            Property("Evasion", "ev", "Evasion");
            Property("Energy Shield", "es", "Energy Shield");
        }
        if (weapon)
        {
            Property("Total DPS", "dps", "Total DPS");
            Property("Physical DPS", "pdps", "Physical DPS");
            Property("Elemental DPS", "edps", "Elemental DPS");
        }

        var mods = item.Mods.Where(m => m.Kind is not (ModKind.Rune or ModKind.Enchant)).ToList(); // the buyer can change those
        var own = options.OwnMods && !weapon; // a weapon is its DPS, however it gets there
        if (!own) foreach (var (name, id, line) in Totals)
        {
            var these = mods.Where(m => line.IsMatch(m.Text)).ToList();
            if (these.Count > 0) rows.Add(new TradeStat { Name = name, Ids = [id], Value = these.Sum(m => m.Values[0]), Mods = these });
            mods.RemoveAll(these.Contains);
        }
        if (!own && options.CombineResistances && mods.Where(m => Resistance.IsMatch(m.Text)).ToList() is { Count: > 0 } resistances)
        {
            rows.Add(new TradeStat
            {
                Name = "Total resistances", Ids = ["pseudo.pseudo_total_resistance"], Mods = resistances,
                Value = resistances.Sum(m => m.Values[0] * (m.Text.Contains("all Elemental", StringComparison.OrdinalIgnoreCase) ? 3 : 1)),
            });
            mods.RemoveAll(resistances.Contains);
        }
        foreach (var mod in mods)
        {
            // Already counted in the totals at the top of the item.
            if (armour && !own && Defence.IsMatch(mod.Text)) continue;
            if (weapon && Regex.IsMatch(mod.Text, @"^(\d+% increased (Physical Damage|Attack Speed)|Adds \d+ to \d+ \w+ Damage)$", RegexOptions.IgnoreCase)) continue;
            if (Find(mod, item.ItemClass) is { } row) rows.Add(row);
        }
        if (own) Merge(rows);
        Pick(rows, item, all, filters, options);
        return rows;
    }

    private static readonly Regex Defence = new(@"^(?!.*Recharge)(\d+% increased|\+\d+ to (maximum )?)\s?(Armour|Evasion|Energy Shield)[\w ,]*$", RegexOptions.IgnoreCase);

    /// <summary>The site adds up two rolls of the same stat, such as a plain and a hybrid one.</summary>
    private static void Merge(List<TradeStat> rows)
    {
        foreach (var same in rows.Where(r => r.Property == null && r.Value != null).GroupBy(r => string.Join(",", r.Ids)).Where(g => g.Count() > 1).ToList())
        {
            var (first, sum) = (same.First(), same.Sum(r => r.Value!.Value));
            var mods = same.SelectMany(r => r.Mods).ToList();
            var name = mods.All(m => m.Values.Count == 1) ? new Regex(@"\d+(\.\d+)?").Replace(first.Name, sum.ToString("0.##", CultureInfo.InvariantCulture), 1) : first.Name;
            rows[rows.IndexOf(first)] = new TradeStat { Name = name, Ids = first.Ids, Value = sum, Implicit = first.Implicit, Mods = mods };
            foreach (var r in same.Skip(1)) rows.Remove(r);
        }
    }

    private static TradeStat? Find(ModLine mod, string itemClass)
    {
        var category = Categories.GetValueOrDefault(itemClass) ?? "";
        var weapon = category.StartsWith("weapon.");
        var armour = ArmourClasses.Contains(itemClass, StringComparer.OrdinalIgnoreCase);
        var exact = mod.Text.ToLowerInvariant();
        var template = Regex.Replace(exact, @"[+-]?\d+(?:\.\d+)?", "#");
        if (!Known.TryGetValue(exact, out var entry) && !Known.TryGetValue(template, out entry)) return null;
        var isImplicit = mod.Kind == ModKind.Implicit;
        var local = weapon ? entry.W : armour ? entry.A : null;
        var ids = isImplicit ? entry.I : local != null ? [local] : entry.E;
        if (ids is not { Length: > 0 }) return null;
        // Rarity of items has one id on gear and another on waystones. Asking for either makes the search too complex for the site.
        if (ids.Length > 1 && !category.StartsWith("map.") && Known.TryGetValue(template + " in map", out var maps) && ids.Except(maps.E ?? []).ToArray() is { Length: > 0 } gear) ids = gear;
        double? value = entry.N == 1 || mod.Values.Count == 0 ? null : mod.Values.Average();
        return new TradeStat { Name = mod.Text, Ids = ids, Value = value, Implicit = isImplicit, Mods = [mod] };
    }

    /// <summary>Picks the stats this item's filters ask for, strongest first.</summary>
    private static void Pick(List<TradeStat> rows, ParsedItem item, ItemStats all, FilterSet filters, TradeOptions options)
    {
        if (item.Rarity is "Rare" or "Magic")
        {
            var asked = filters.Filters.Where(f => f.Enabled && f.Action is (Verdict.Market or Verdict.Check or Verdict.Craft)
                                                  && (f.Classes.Count == 0 || f.Classes.Contains(item.ItemClass, StringComparer.OrdinalIgnoreCase)))
                .SelectMany(f => f.StatGroups).Where(g => g.Match != StatMatch.None).SelectMany(g => g.Stats)
                .Where(s => all.Value(s.Stat) is { } v && !(v < s.Min) && !(v > s.Max)).ToList();
            foreach (var row in rows.Where(r => !r.Implicit))
            {
                var alone = new ParsedItem { ItemClass = item.ItemClass, Rarity = item.Rarity };
                alone.Mods.AddRange(row.Mods);
                var own = new ItemStats(alone);
                foreach (var s in asked.Where(s => !s.Stat.Trim().StartsWith("Open ", StringComparison.OrdinalIgnoreCase))) // about the whole item
                {
                    if (s.Stat.Trim().Equals(AffixScore.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Worth = Math.Max(row.Worth, row.Property != null ? AffixScore.Of(item.ItemClass, row.Name, row.Value ?? 0) : own.Value(AffixScore.Name) ?? 0);
                        continue;
                    }
                    var gives = row.Property != null ? row.Name.Equals(s.Stat.Trim(), StringComparison.OrdinalIgnoreCase) : own.Value(s.Stat) != null;
                    if (gives) row.Worth = Math.Max(row.Worth, s.Min is > 0 ? all.Value(s.Stat)!.Value / s.Min.Value : 1);
                }
            }
            var candidates = rows;
            if (options.OwnMods && !IsWeapon(item))
            {
                // The totals at the top stay unpicked; what the filters think of them goes to the mods behind them.
                foreach (var row in rows.Where(r => r.Property == null && r.Mods.Any(m => Defence.IsMatch(m.Text))))
                    row.Worth = Math.Max(row.Worth, rows.Where(r => r.Property != null && row.Name.Contains(r.Name, StringComparison.OrdinalIgnoreCase)).Select(r => r.Worth).DefaultIfEmpty(0).Max());
                candidates = rows.Where(r => r.Property == null).ToList();
            }
            var best = candidates.Where(r => r.Worth > 0).OrderByDescending(r => r.Worth).ToList();
            // With room left, the item's other mods too, as the game's own price check does: without them
            // the cheapest found would be something plainer.
            best.AddRange(candidates.Where(r => r.Worth <= 0 && !r.Implicit && !Dull.Any(d => r.Name.Contains(d, StringComparison.OrdinalIgnoreCase))));
            // The game compares every mod. One left out, and plainer items set the price.
            var most = options.OwnMods && !IsWeapon(item) ? Math.Max(12, options.MostStats) : Math.Max(1, options.MostStats);
            // The site calls a search too complex when one of its stats has several ids and there are more than five.
            if (best.Take(most).Any(r => r.Ids.Count > 1)) most = Math.Min(most, 5);
            foreach (var row in best.Take(most)) row.Picked = true;
        }
        SetRanges(rows, options);
    }

    public static void SetRanges(IEnumerable<TradeStat> rows, TradeOptions options)
    {
        foreach (var row in rows)
        {
            row.Min = row.Value is { } v ? Part(v, options.MinPercent, false) : null;
            row.Max = options.UseMax && row.Value is { } w ? Part(w, options.MaxPercent, true) : null;
        }
    }

    /// <summary>Small whole numbers, like skill levels, stay as they are: 85% of +3 means nothing.</summary>
    private static double Part(double value, double percent, bool up)
    {
        if (value <= 5 && value == Math.Floor(value)) return value;
        var part = value * percent / 100;
        return value <= 10 && value != Math.Floor(value) ? Math.Round(part, 1) : up ? Math.Ceiling(part) : Math.Floor(part);
    }

    /// <summary>How many of the picked stats an item must have.</summary>
    public static int Needed(int picked, TradeOptions options) => options.Loose ? Math.Max(1, picked - 1) : picked;

    /// <summary>
    /// The searches to try one after another until enough is found: what was listed lately, then from any time, and with
    /// fewer stats if the item is one of a kind. What the last one finds is plainer, so the item is worth at least that.
    /// Two or more fractured mods are what such an item sells for, so those go by themselves as soon as too few are just like it.
    /// </summary>
    public static (string First, IReadOnlyList<string> Wider, string? Plainer) Queries(ParsedItem item, IReadOnlyList<TradeStat> rows, TradeOptions options)
    {
        var kept = options.OwnMods && item.Rarity == "Rare" && !IsWeapon(item) ? item.Mods.Where(m => m.Fractured).Select(m => Find(m, item.ItemClass)).OfType<TradeStat>().ToList() : [];
        if (kept.Count > 1 && rows.Count(r => r.Picked) > kept.Count)
        {
            var fixedOnes = kept.Select(k => new TradeStat
            {
                Name = k.Name, Value = k.Value, Picked = true, Min = k.Value is { } v ? Part(v, options.MinPercent, false) : null,
                Ids = [.. k.Ids.Select(id => id.Replace("explicit.", "fractured."))],
            }).ToList();
            return (Query(item, rows, options, options.RecentFirst), [Query(item, fixedOnes, options)], null);
        }
        var any = Query(item, rows, options);
        var best = rows.Where(r => r.Picked).OrderByDescending(r => r.Worth).Take(4).ToList();
        var plainer = options.OwnMods && rows.Count(r => r.Picked) > best.Count ? Query(item, best, options, options.RecentFirst) : null;
        return options.RecentFirst ? (Query(item, rows, options, true), [any], plainer) : (any, [], plainer);
    }

    public static string Query(ParsedItem item, IReadOnlyList<TradeStat> rows, TradeOptions options, bool recent = false)
    {
        var query = new JsonObject { ["status"] = new JsonObject { ["option"] = options.Sellers } };
        var type = new JsonObject();
        var equipment = new JsonObject();
        if (item.Rarity == "Unique")
        {
            if (!item.Unidentified) query["name"] = item.Name;
            query["type"] = item.Base;
            type["rarity"] = Option("unique");
        }
        else
        {
            type["rarity"] = Option("nonunique");
            var category = Category(item);
            if (category != null) type["category"] = Option(category);
            if (item.Rarity == "Normal" && !rows.Any(r => r.Picked))
            {
                // A plain base sells for what can still be made of it, so only the same kind counts.
                type["rarity"] = Option("normal");
                if (item.ItemLevel is { } level and >= 65) type["ilvl"] = new JsonObject { ["min"] = level >= 82 ? 82 : level >= 75 ? 75 : 65 };
            }
            // What a charm does is its base. Anything else goes by base only when there are no stats to go by.
            if ((category is null or "flask.charm" || !rows.Any(r => r.Picked)) && BaseName(item) is { } name) query["type"] = name;
        }

        var picked = rows.Where(r => r.Picked).ToList();
        foreach (var row in picked.Where(r => r.Property != null)) equipment[row.Property!] = Range(row) ?? new JsonObject();
        var mods = picked.Where(r => r.Property == null).ToList();
        var groups = new JsonArray();
        if (options.Loose && mods.Count > 1)
            groups.Add(Group("count", Needed(mods.Count, options), mods.SelectMany(r => r.Ids.Select(id => (id, r)))));
        else
        {
            groups.Add(Group("and", null, mods.Where(r => r.Ids.Count == 1).Select(r => (r.Ids[0], r))));
            foreach (var row in mods.Where(r => r.Ids.Count > 1)) groups.Add(Group("count", 1, row.Ids.Select(id => (id, row))));
        }
        query["stats"] = groups;
        var filters = new JsonObject();
        if (type.Count > 0) filters["type_filters"] = new JsonObject { ["filters"] = type };
        if (equipment.Count > 0) filters["equipment_filters"] = new JsonObject { ["filters"] = equipment };
        if (options.OwnMods && !item.Corrupted)
            filters["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["corrupted"] = Option("false") } };
        if (recent) filters["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["indexed"] = Option("3days") } };
        query["filters"] = filters;
        return new JsonObject { ["query"] = query, ["sort"] = new JsonObject { ["price"] = "asc" } }.ToJsonString();
    }

    public static string Link(ParsedItem item, IReadOnlyList<TradeStat> rows, TradeOptions options) =>
        $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(options.League.Trim())}?q={Uri.EscapeDataString(Query(item, rows, options))}";

    /// <summary>The base as the site knows it. A magic item's is mixed into its name; null if it can't be told apart.</summary>
    public static string? BaseName(ParsedItem item)
    {
        var name = item.Base.StartsWith("Superior ") ? item.Base["Superior ".Length..] : item.Base;
        if (item.Rarity != "Magic" || item.Unidentified) return name.Length > 0 ? name : null;
        if (Regex.Match(name, @"\b\w+ Charm\b") is { Success: true } charm) return charm.Value;
        if (!item.AffixTypesKnown)
            return KnownBases.Value.Where(b => $" {name} ".Contains($" {b} ", StringComparison.OrdinalIgnoreCase)).MaxBy(b => b.Length);
        foreach (var affix in item.Mods.Select(m => m.AffixName).OfType<string>().Where(a => a.Length > 0))
        {
            if (name.StartsWith(affix + " ")) name = name[(affix.Length + 1)..];
            if (name.EndsWith(" " + affix)) name = name[..^(affix.Length + 1)];
        }
        return name.Length > 0 ? name : null;
    }

    /// <summary>Is there anything to tell it from every other item of its kind?</summary>
    public static bool Searchable(ParsedItem item, IEnumerable<TradeStat> rows) =>
        item.Rarity == "Unique" || rows.Any(r => r.Picked) || (!item.Unidentified && BaseName(item) != null);

    /// <summary>The search a result came from, on the site.</summary>
    public static string Link(string id, TradeOptions options) =>
        $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(options.League.Trim())}/{Uri.EscapeDataString(id)}";

    private static string? Category(ParsedItem item) =>
        Categories.TryGetValue(item.ItemClass, out var c) ? c
        : !item.ItemClass.Equals("Shields", StringComparison.OrdinalIgnoreCase) ? null
        : item.Base.Contains("Tower Shield") ? "armour.towershield" : item.Base.Contains("Crest Shield") ? "armour.crestshield"
        : item.Base.Contains("Targe") ? "armour.targe" : null;

    private static JsonObject Option(string value) => new() { ["option"] = value };

    private static JsonObject? Range(TradeStat row)
    {
        var range = new JsonObject();
        if (row.Min is { } min) range["min"] = min;
        if (row.Max is { } max) range["max"] = max;
        return range.Count > 0 ? range : null;
    }

    private static JsonObject Group(string type, int? least, IEnumerable<(string Id, TradeStat Row)> stats)
    {
        var filters = new JsonArray();
        foreach (var (id, row) in stats)
        {
            var filter = new JsonObject { ["id"] = id };
            if (Range(row) is { } range) filter["value"] = range;
            filters.Add(filter);
        }
        var group = new JsonObject { ["type"] = type, ["filters"] = filters };
        if (least is { } n) group["value"] = new JsonObject { ["min"] = n };
        return group;
    }
}
