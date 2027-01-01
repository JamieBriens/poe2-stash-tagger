namespace StashTagger.Tests;

public class FilterTests
{
    private static Decision? Score(string text) => FilterEngine.Evaluate(ItemParser.Parse(text)!, TestData.Filters);

    private static string Item(string itemClass, string rarity, params string[] mods) =>
        $"Item Class: {itemClass}\nRarity: {rarity}\nName\nBase\n--------\nItem Level: 75\n--------\n{string.Join('\n', mods)}\n";

    [Fact]
    public void LifeArmourAndOneResistanceIsNotEnough()
    {
        var score = Score(TestData.Text("fixtureA.txt"))!;
        Assert.Equal(Verdict.Disenchant, score.Verdict);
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
    [InlineData("Waystones", "Rare")]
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
