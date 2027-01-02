namespace StashTagger.Tests;

public class FilterTests
{
    private static Decision? Score(string text) => FilterEngine.Evaluate(ItemParser.Parse(text)!, TestData.Filters);

    private static string Item(string itemClass, string rarity, params string[] mods) =>
        $"Item Class: {itemClass}\nRarity: {rarity}\nName\nBase\n--------\nItem Level: 75\n--------\n{string.Join('\n', mods)}\n";

    [Fact]
    public void TwoNearlyTopAffixesAreWorthALook()
    {
        var score = Score(TestData.Text("fixtureA.txt"))!;
        Assert.Equal(Verdict.Check, score.Verdict);
        Assert.NotEmpty(score.Reason);
    }

    [Fact]
    public void QuiverFixtureIsGold() => Assert.Equal(Verdict.Vendor, Score(TestData.Text("fixtureB.txt"))!.Verdict);

    [Fact]
    public void GoodBootsSell() => Assert.Equal(Verdict.Market, Score(Item("Boots", "Rare",
        "30% increased Movement Speed", "+120 to maximum Life", "+35% to Fire Resistance", "+36% to Cold Resistance"))!.Verdict);

    [Fact]
    public void JunkRareIsDisenchant() => Assert.Equal(Verdict.Disenchant, Score(Item("Boots", "Rare",
        "+20 to Stun Threshold", "+12 to maximum Mana", "5% increased Light Radius"))!.Verdict);

    [Theory]
    [InlineData("Rings", "Unique")]
    [InlineData("Jewels", "Rare")]
    public void UniqueAndUnsupportedAreCheck(string itemClass, string rarity) =>
        Assert.Equal(Verdict.Check, Score(Item(itemClass, rarity, "+1 to Strength"))!.Verdict);

    [Fact]
    public void UnidentifiedIsCheck() =>
        Assert.Equal(Verdict.Check, Score(Item("Boots", "Rare") + "--------\nUnidentified\n")!.Verdict);

    [Theory]
    [InlineData("Stackable Currency", "Currency")]
    [InlineData("Skill Gems", "Gem")]
    [InlineData("Map Fragments", "Normal")]
    public void NonGearHasNoTag(string itemClass, string rarity) => Assert.Null(Score(Item(itemClass, rarity, "+1")));

    private static bool Hit(string text, Filter f)
    {
        var item = ItemParser.Parse(text)!;
        return FilterEngine.Matches(f, item, new ItemStats(item));
    }

    private static StatGroup Of(StatMatch match, int count, params (string Stat, double? Min, double? Max)[] stats) =>
        new() { Match = match, Count = count, Stats = stats.Select(s => new StatFilter { Stat = s.Stat, Min = s.Min, Max = s.Max }).ToList() };

    private static readonly string Ring = Item("Rings", "Rare", "+80 to maximum Life", "+30% to Fire Resistance", "+20% to Cold Resistance", "7% increased Light Radius");

    [Theory]
    [InlineData(StatMatch.All, 1, 80, true)]
    [InlineData(StatMatch.All, 1, 81, false)]
    [InlineData(StatMatch.AtLeast, 1, 81, true)]
    [InlineData(StatMatch.AtLeast, 2, 81, false)]
    [InlineData(StatMatch.None, 1, 80, false)]
    public void StatGroups(StatMatch match, int count, double life, bool expected) =>
        Assert.Equal(expected, Hit(Ring, new Filter { StatGroups = [Of(match, count, ("Maximum Life", life, null), ("Total Resistances", 50, 50))] }));

    [Theory]
    [InlineData("#% increased Light Radius", 7, true)]
    [InlineData("#% increased Light Radius", 8, false)]
    [InlineData("light radius", 1, true)]
    [InlineData("+#% to (Fire Resistance", 1, false)] // brackets are just text
    public void AnyModCanBeTyped(string stat, double min, bool expected) =>
        Assert.Equal(expected, Hit(Ring, new Filter { StatGroups = [Of(StatMatch.All, 1, (stat, min, null))] }));

    [Fact]
    public void ABlankFilterCatchesNothing()
    {
        Assert.False(Hit(Ring, new Filter()));
        Assert.False(Hit(Ring, new Filter { StatGroups = [new StatGroup { Match = StatMatch.None, Stats = [new StatFilter()] }] }));
        Assert.True(Hit(Ring, new Filter { Rarities = ["Rare"] }));
    }

    [Fact]
    public void OpenAffixesAreKnownOnlyFromDetailedText()
    {
        var detailed = Item("Boots", "Rare", "{ Prefix Modifier \"a\" (Tier: 1) }", "+130 to maximum Life");
        Assert.Equal(5, new ItemStats(ItemParser.Parse(detailed)!).Value("Open Prefixes and Suffixes"));
        Assert.Null(new ItemStats(ItemParser.Parse(Ring)!).Value("Open Prefixes and Suffixes"));
        Assert.Null(new ItemStats(ItemParser.Parse(detailed + "--------\nCorrupted\n")!).Value("Open Prefixes and Suffixes"));
    }

    [Theory]
    [InlineData("12% increased Light Radius", true)]
    [InlineData("25% increased Fire Damage", true)]
    [InlineData("+30 to Strength", false)]
    public void ABuildFilterNeedsGeneralStatsAndABuildStat(string extra, bool expected)
    {
        var set = FilterStore.BuiltIn("build-filters.json");
        var two = FilterEngine.Evaluate(ItemParser.Parse(Item("Rings", "Rare", "+80 to maximum Life", "+30% to Fire Resistance", extra))!, set)!;
        Assert.Equal(expected, two.Reason == "Build: fire and light radius");
        var one = FilterEngine.Evaluate(ItemParser.Parse(Item("Rings", "Rare", "+80 to maximum Life", extra))!, set)!;
        Assert.Equal(Verdict.Disenchant, one.Verdict);
    }

    [Fact]
    public void TheBuiltInSetOnlyUsesKnownStatsAndTypes()
    {
        foreach (var f in TestData.Filters.Filters.Concat(FilterStore.BuiltIn("build-filters.json").Filters))
        {
            Assert.All(f.Classes, c => Assert.Contains(c, Footprint.Gear));
            Assert.All(f.StatGroups.SelectMany(g => g.Stats), s => Assert.Contains(s.Stat, ItemStats.Names));
        }
    }
}

public class JudgementTests
{
    private static Decision Judge(string text) => FilterEngine.Evaluate(ItemParser.Parse(text)!, TestData.Filters)!;

    private static string Item(string itemClass, string rarity, string name, int level, params string[] mods) =>
        $"Item Class: {itemClass}\nRarity: {rarity}\n{name}\n--------\nItem Level: {level}\n{(mods.Length > 0 ? "--------\n" + string.Join('\n', mods) + "\n" : "")}";

    [Theory]
    [InlineData("Rings", "Normal", "Sapphire Ring", 80, Verdict.Craft)]
    [InlineData("Rings", "Magic", "Beryl Topaz Ring of the Whelpling", 76, Verdict.Craft)]
    [InlineData("Rings", "Normal", "Sapphire Ring", 40, Verdict.Vendor)]
    [InlineData("Rings", "Normal", "Iron Ring", 82, Verdict.Vendor)]
    [InlineData("Amulets", "Normal", "Solar Amulet", 82, Verdict.Craft)]
    [InlineData("Belts", "Normal", "Heavy Belt", 20, Verdict.Craft)]
    [InlineData("Belts", "Normal", "Linen Belt", 82, Verdict.Vendor)]
    [InlineData("Rings", "Normal", "Kinetic Ring", 60, Verdict.Check)]
    public void PlainBases(string itemClass, string rarity, string name, int level, Verdict expected) =>
        Assert.Equal(expected, Judge(Item(itemClass, rarity, name, level)).Verdict);

    [Fact]
    public void OneOrTwoGreatAffixesAreNotDisenchanted()
    {
        Assert.Equal(Verdict.Check, Judge(Item("Amulets", "Rare", "Doom Charm\nJade Amulet", 80, "+48 to Spirit", "+12 to Strength")).Verdict);
        Assert.Equal(Verdict.Check, Judge(Item("Boots", "Rare", "Doom Pace\nBase", 80, "35% increased Movement Speed", "+10 to Strength")).Verdict);
        Assert.Equal(Verdict.Check, Judge(Item("Rings", "Rare", "Doom Loop\nIron Ring", 80, "+44% to Fire Resistance", "+41% to Cold Resistance", "+9 to Strength")).Verdict);
        Assert.Equal(Verdict.Market, Judge(Item("Rings", "Rare", "Doom Loop\nIron Ring", 80,
            "+44% to Fire Resistance", "+41% to Cold Resistance", "24% increased Rarity of Items found", "+110 to maximum Life")).Verdict);
    }

    [Fact]
    public void AGoodStartWithRoomIsForCraftingAndAFullOneIsNot()
    {
        string[] start = ["+38% to Fire Resistance", "+30% to Cold Resistance", "+9 to Strength"];
        Assert.Equal(Verdict.Craft, Judge(Item("Rings", "Rare", "Doom Loop\nIron Ring", 80, start)).Verdict);
        string[] full = [.. start, "5% increased Light Radius", "+10 to Accuracy Rating", "3 Life Regeneration per second"];
        Assert.Equal(Verdict.Disenchant, Judge(Item("Rings", "Rare", "Doom Loop\nIron Ring", 80, full)).Verdict);
        Assert.Equal(Verdict.Disenchant, Judge(Item("Rings", "Rare", "Doom Loop\nIron Ring", 80, start) + "--------\nCorrupted\n").Verdict);
    }

    [Theory]
    [InlineData(CraftLimit.Nothing, Verdict.Vendor, Verdict.Vendor, Verdict.Disenchant)]
    [InlineData(CraftLimit.Normal, Verdict.Craft, Verdict.Vendor, Verdict.Disenchant)]
    [InlineData(CraftLimit.Magic, Verdict.Craft, Verdict.Craft, Verdict.Disenchant)]
    [InlineData(CraftLimit.Any, Verdict.Craft, Verdict.Craft, Verdict.Craft)]
    public void OnlyItemsUpToTheChosenRarityAreForCrafting(CraftLimit upTo, Verdict white, Verdict blue, Verdict yellow)
    {
        var set = FilterStore.BuiltIn();
        set.CraftUpTo = upTo;
        var items = new[]
        {
            Item("Rings", "Normal", "Sapphire Ring", 80), Item("Rings", "Magic", "Beryl Topaz Ring of the Whelpling", 76),
            Item("Rings", "Rare", "Doom Loop\nIron Ring", 80, "+38% to Fire Resistance", "+30% to Cold Resistance", "+9 to Strength"),
        }.Select(t => ItemParser.Parse(t)!).ToList();
        var got = items.Select(i => FilterEngine.Evaluate(i, set)!.Verdict).ToList();
        foreach (var (want, have) in new[] { white, blue, yellow }.Zip(got))
            if (want == Verdict.Craft) Assert.Equal(want, have); else Assert.NotEqual(Verdict.Craft, have);
        Assert.Equal(yellow, got[2]);
        // Nor once a price says it is worth little.
        Assert.Equal(upTo >= CraftLimit.Normal, FilterEngine.Priced(items[0], set, Worth.Little) == Verdict.Craft);
        Assert.Equal(upTo >= CraftLimit.Magic, FilterEngine.Priced(items[1], set, Worth.Little) == Verdict.Craft);
    }

    [Fact]
    public void AOneHandedWeaponIsntHeldToTheSameDamageAsATwoHandedOne()
    {
        string Weapon(string c) => $"Item Class: {c}\nRarity: Rare\nDoom\nBase\n--------\nPhysical Damage: 120-200\nAttacks per Second: 1.60\n--------\nItem Level: 80\n--------\n150% increased Physical Damage\n";
        Assert.Equal(Verdict.Check, Judge(Weapon("One Hand Maces")).Verdict);
        Assert.NotEqual(Verdict.Check, Judge(Weapon("Two Hand Maces")).Verdict);
    }

    [Theory]
    [InlineData("Helmets", "S S", Verdict.Check)]
    [InlineData("Helmets", "S", Verdict.Vendor)]
    [InlineData("Body Armours", "S S", Verdict.Vendor)]
    [InlineData("Body Armours", "S S S", Verdict.Check)]
    public void MoreSocketsThanUsual(string itemClass, string sockets, Verdict expected) =>
        Assert.Equal(expected, Judge($"Item Class: {itemClass}\nRarity: Normal\nBase\n--------\nSockets: {sockets}\n--------\nItem Level: 70\n").Verdict);

    [Fact]
    public void ThingsWithAffixesThatArentWornNeedAFilterOfTheirOwn()
    {
        var map = Item("Waystones", "Rare", "Doom\nWaystone (Tier 15)", 80, "20% increased Pack Size");
        Assert.Equal(Verdict.Check, Judge(map).Verdict);
        // Somebody's own set from before: still no label, rather than Disenchant.
        Assert.Null(FilterEngine.Evaluate(ItemParser.Parse(map)!, FilterStore.BuiltIn("build-filters.json")));
    }

    [Fact]
    public void ACheapBaseStaysForCrafting()
    {
        var ring = ItemParser.Parse(Item("Rings", "Normal", "Ruby Ring", 80))!;
        Assert.Equal(Verdict.Craft, FilterEngine.Priced(ring, TestData.Filters, Worth.Little));
        Assert.Equal(Verdict.Market, FilterEngine.Priced(ring, TestData.Filters, Worth.Market));
    }

    [Fact]
    public void ABaseIsSearchedForByNameAndLevel()
    {
        var options = new TradeOptions();
        var ring = ItemParser.Parse(Item("Rings", "Normal", "Ruby Ring", 83))!;
        var query = Trade.Query(ring, Trade.Stats(ring, TestData.Filters, options), options);
        Assert.Contains("\"type\":\"Ruby Ring\"", query);
        Assert.Contains("\"ilvl\":{\"min\":82}", query);
        Assert.Equal("Topaz Ring", Trade.BaseName(ItemParser.Parse(Item("Rings", "Magic", "Beryl Topaz Ring of the Whelpling", 76))!));
    }

    /// <summary>A real one: the user thought Craft was wrong for it.</summary>
    [Fact]
    public void AMiddlingSpearWithAFreePrefixIsNotForCrafting() => Assert.Equal(Verdict.Disenchant, Judge("""
        Item Class: Spears
        Rarity: Rare
        Rift Edge
        Grand Spear
        --------
        Quality: +13% (augmented)
        Physical Damage: 97-146 (augmented)
        Cold Damage: 35-56 (augmented)
        Critical Hit Chance: 7.85% (augmented)
        Attacks per Second: 1.67 (augmented)
        --------
        Item Level: 80
        --------
        { Implicit Modifier }
        25% increased Melee Strike Range with this weapon
        --------
        { Prefix Modifier "a" (Tier: 4) }
        54% increased Physical Damage
        +99 to Accuracy Rating
        { Prefix Modifier "b" (Tier: 4) }
        Adds 35 to 56 Cold Damage
        { Suffix Modifier "c" (Tier: 4) }
        19% increased Attack Speed
        { Suffix Modifier "d" (Tier: 4) }
        Causes 75% increased Stun Buildup
        { Suffix Modifier "e" (Tier: 4) }
        57% increased Critical Hit Chance
        """).Verdict);

    [Fact]
    public void AllFourModsAreSearchedForLikeTheGamesPriceCheck()
    {
        var gloves = ItemParser.Parse("Item Class: Gloves\nRarity: Rare\nBehemoth Claw\nSirenscale Gloves\n--------\nEnergy Shield: 108 (augmented)\n--------\nItem Level: 80\n--------\n"
            + "100% increased Energy Shield\n+59 to maximum Life\n+35% to Fire Resistance\n18% increased Energy Shield Recharge Rate\n")!;
        var picked = Trade.Stats(gloves, TestData.Filters, new TradeOptions()).Where(s => s.Picked).ToList();
        Assert.Equal(["Energy Shield", "Total life", "Total resistances", "18% increased Energy Shield Recharge Rate"], picked.Select(s => s.Name));
        Assert.Equal([86, 47, 28, 14], picked.Select(s => s.Min));

        // The ranges the game's own price check filled in for these gloves.
        var options = TradeOptions.Fresh();
        var stats = Trade.Stats(gloves, TestData.Filters, options);
        Assert.Equal([("+35% to Fire Resistance", 28, 42), ("+59 to maximum Life", 47, 71), ("100% increased Energy Shield", 80, 120), ("18% increased Energy Shield Recharge Rate", 14, 22)],
            stats.Where(s => s.Picked).Select(s => (s.Name, s.Min!.Value, s.Max!.Value)).OrderBy(s => s.Name, StringComparer.Ordinal));
        Assert.Contains("\"corrupted\":{\"option\":\"false\"}", Trade.Query(gloves, stats, options));
    }

    [Fact]
    public void TwoRollsOfOneStatAreSearchedForAsTheirSum()
    {
        var gloves = ItemParser.Parse("Item Class: Gloves\nRarity: Rare\nDoom Grip\nSirenscale Gloves\n--------\nEnergy Shield: 116 (augmented)\n--------\nItem Level: 82\n--------\n"
            + "{ Prefix Modifier \"a\" (Tier: 1) }\n40% increased Energy Shield\n+49 to maximum Life\n{ Prefix Modifier \"b\" (Tier: 3) }\n74% increased Energy Shield\n")!;
        var es = Trade.Stats(gloves, TestData.Filters, TradeOptions.Fresh()).Single(s => s.Picked && s.Name.Contains("Energy Shield"));
        Assert.Equal(("114% increased Energy Shield", 114d), (es.Name, es.Value));
    }
}
