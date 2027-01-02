using System.Text.Json.Nodes;
using StashTagger.UI;

namespace StashTagger.Tests;

public class TradeTests
{
    private static ParsedItem Item(string itemClass, string rarity, params string[] mods) => ItemParser.Parse(
        $"Item Class: {itemClass}\nRarity: {rarity}\nSome Name\nSome Base\n--------\nItem Level: 75\n--------\n{string.Join('\n', mods)}\n")!;

    private static ParsedItem Boots() => Item("Boots", "Rare", "30% increased Movement Speed", "+120 to maximum Life",
        "+35% to Fire Resistance", "+36% to Cold Resistance", "+100 to Stun Threshold", "10% increased Light Radius");

    private static JsonNode Body(ParsedItem item, TradeOptions? options = null)
    {
        options ??= new TradeOptions();
        return JsonNode.Parse(Trade.Query(item, Trade.Stats(item, TestData.Filters, options), options))!["query"]!;
    }

    [Fact]
    public void SearchesForWhatTheFiltersWantAndLeavesOutTheRest()
    {
        var stats = Trade.Stats(Boots(), TestData.Filters, new TradeOptions());
        string Names(bool picked) => string.Join("; ", stats.Where(s => s.Picked == picked).Select(s => s.Name).Order());
        Assert.Contains("30% increased Movement Speed", Names(true));
        Assert.Contains("Total life", Names(true));
        Assert.Contains("Total resistances", Names(true));
        Assert.Contains("Stun Threshold", Names(false));
        Assert.Contains("Light Radius", Names(false));
        var life = stats.Single(s => s.Name == "Total life");
        Assert.Equal((120d, 96d, null), (life.Value, life.Min, life.Max));
        Assert.Equal(71, stats.Single(s => s.Name == "Total resistances").Value);
    }

    [Fact]
    public void LightRadiusIsSearchedWhenAFilterAsksForIt()
    {
        var set = new FilterSet { Name = "Mine", Filters = [new Filter { Name = "Light", Enabled = true, Action = Verdict.Check,
            StatGroups = [new StatGroup { Match = StatMatch.AtLeast, Count = 1, Stats = [new StatFilter { Stat = "Light Radius", Min = 5 }] }] }] };
        Assert.Contains("10% increased Light Radius", Trade.Stats(Boots(), set, new TradeOptions()).Where(s => s.Picked).Select(s => s.Name));
        Assert.Equal(["10% increased Light Radius"], Trade.Stats(Boots(), set, new TradeOptions { MostStats = 1 }).Where(s => s.Picked).Select(s => s.Name)); // before the rest
        set.Filters[0].Enabled = false;
        Assert.DoesNotContain(Trade.Stats(Boots(), set, new TradeOptions()), s => s.Picked && s.Name.Contains("Light Radius"));
    }

    [Fact]
    public void ModesSetTheRangeAndHowManyAreNeeded()
    {
        var options = new TradeOptions();
        Assert.Equal("Similar", options.Mode);
        Assert.Equal("and", (string?)Body(Boots(), options)["stats"]![0]!["type"]);

        options.Use("Close match");
        var life = Trade.Stats(Boots(), TestData.Filters, options).Single(s => s.Name == "Total life");
        Assert.Equal((108d, 132d), (life.Min, life.Max));

        options.Use("Loose");
        var group = Body(Boots(), options)["stats"]![0]!;
        Assert.Equal("count", (string?)group["type"]);
        Assert.Equal(group["filters"]!.AsArray().Count - 1, (int)group["value"]!["min"]!);
    }

    [Fact]
    public void SkillLevelsAreNotRoundedAway()
    {
        var item = Item("Amulets", "Rare", "+3 to Level of all Fire Spell Skills");
        Assert.Equal(3, Trade.Stats(item, TestData.Filters, new TradeOptions()).Single().Min);
    }

    [Fact]
    public void ResistancesCanStaySeparateAndWeaponsUseTheirOwnIds()
    {
        var options = new TradeOptions { CombineResistances = false };
        Assert.Equal(["explicit.stat_3372524247"], Trade.Stats(Boots(), TestData.Filters, options).Single(s => s.Name == "+35% to Fire Resistance").Ids);
        string[] Accuracy(string itemClass) => Trade.Stats(Item(itemClass, "Rare", "+200 to Accuracy Rating"), TestData.Filters, options).Single().Ids.ToArray();
        Assert.Equal(["explicit.stat_691932474"], Accuracy("Bows"));
        Assert.Contains("explicit.stat_803737631", Accuracy("Rings"));
    }

    [Fact]
    public void ArmourUsesTheItemsTotals()
    {
        var stats = Trade.Stats(ItemParser.Parse(TestData.Text("fixtureA.txt"))!, TestData.Filters, new TradeOptions());
        Assert.Equal(459, stats.Single(s => s.Property == "ar").Value);
        Assert.Equal(128, stats.Single(s => s.Property == "es").Value);
        Assert.DoesNotContain(stats, s => s.Name.Contains("increased Armour"));
        Assert.Contains(stats, s => s.Implicit && !s.Picked);
    }

    [Theory]
    [InlineData("Normal", "Silver Charm", "Silver Charm")]
    [InlineData("Normal", "Superior Silver Charm", "Silver Charm")]
    [InlineData("Magic", "Surgeon's Silver Charm of the Foliage", "Silver Charm")]
    public void ACharmIsSearchedByItsBase(string rarity, string name, string expected)
    {
        var item = ItemParser.Parse($"Item Class: Charms\nRarity: {rarity}\n{name}\n--------\nItem Level: 75\n")!;
        var q = Body(item);
        Assert.Equal((expected, "flask.charm"), ((string?)q["type"], (string?)q["filters"]!["type_filters"]!["filters"]!["category"]!["option"]));
        Assert.True(Trade.Searchable(item, []));
    }

    [Fact]
    public void AMagicItemsBaseIsFoundFromItsAffixNames()
    {
        var quiver = ItemParser.Parse(TestData.Text("fixtureB.txt"))!; // Gleaming Volant Quiver of Vanquishing
        Assert.Equal("Volant Quiver", Trade.BaseName(quiver));
        Assert.Null(Body(quiver)["type"]); // it has stats to go by
        var plain = ItemParser.Parse("Item Class: Quivers\nRarity: Magic\nGleaming Volant Quiver\n--------\nItem Level: 75\n")!;
        Assert.False(Trade.Searchable(plain, [])); // can't tell where the base starts
    }

    [Fact]
    public void ARareWithNothingWorthPickingGoesByItsBase() =>
        Assert.Equal("Some Base", (string?)Body(Item("Boots", "Rare", "+20 to Stun Threshold"))["type"]);

    [Fact]
    public void AUniqueIsSearchedByName()
    {
        var q = Body(Item("Rings", "Unique", "+20 to Strength"));
        Assert.Equal(("Some Name", "Some Base"), ((string?)q["name"], (string?)q["type"]));
        Assert.Empty(q["stats"]![0]!["filters"]!.AsArray());
    }

    [Fact]
    public void TheLinkIsTheOfficialSiteAndReadsBackWhole()
    {
        var options = new TradeOptions { League = "A/B & C?" };
        var stats = Trade.Stats(Boots(), TestData.Filters, options);
        var uri = new Uri(Trade.Link(Boots(), stats, options));
        Assert.Equal(("https", "www.pathofexile.com"), (uri.Scheme, uri.Host));
        Assert.Equal("/trade2/search/poe2/A%2FB%20%26%20C%3F", uri.AbsolutePath);
        var q = JsonNode.Parse(Uri.UnescapeDataString(uri.Query["?q=".Length..]))!["query"]!;
        Assert.Equal("armour.boots", (string?)q["filters"]!["type_filters"]!["filters"]!["category"]!["option"]);
        Assert.Equal("securable", (string?)q["status"]!["option"]);
        Assert.True(uri.AbsoluteUri.Length < 2000);
    }

    [Fact]
    public void OptionsAreKeptAndABrokenFileIsIgnored()
    {
        var folder = Directory.CreateTempSubdirectory("stashtagger-test-").FullName;
        try
        {
            var file = Path.Combine(folder, "deep", "market.json");
            Assert.Equal("Like the game", TradeOptions.Load(file).Mode);
            new TradeOptions { League = "Mine", MinPercent = 70 }.Save(file);
            Assert.Equal(("Mine", 70d), (TradeOptions.Load(file).League, TradeOptions.Load(file).MinPercent));
            File.WriteAllText(file, "{ nope");
            Assert.Equal(80, TradeOptions.Load(file).MinPercent);
            File.WriteAllText(file, """{ "mode": "Similar", "minPercent": 85 }"""); // saved by 1.2.1
            Assert.Equal("Like the game", TradeOptions.Load(file).Mode);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheWindowOpensAndSearches()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var asks = new List<TradeAsk>();
                var window = new TradeWindow(Boots(), new TradeOptions(), () => TestData.Filters, asks.Add, _ => { }, () => { })
                {
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false,
                };
                window.Show();
                window.Search();
                Assert.True(asks.Single().Turn == 0 && asks[0].Wanted());
                asks[0].Waiting(TimeSpan.FromSeconds(9));
                asks[0].Done(new TradeResult(Enumerable.Range(1, 10).Select(i => new Listing(i * 5, i < 7 ? "exalted" : "divine", "Eagle Road",
                    ["30% increased Movement Speed", $"+{100 + i} to maximum Life", "+38% to Fire Resistance", "+28 to Dexterity"], DateTimeOffset.UtcNow.AddHours(-i * i))).ToList(), 214, "abc"));
                if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder) window.SavePicture(Path.Combine(folder, "market.png"));
                window.OpenOptions();
                if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } there) window.SavePicture(Path.Combine(there, "options.png"));
                window.ShowItem(ItemParser.Parse(TestData.Text("fixtureB.txt"))!);
                window.Search();
                Assert.NotEqual(asks[0].Query, asks[1].Query);
                Assert.False(asks[0].Wanted()); // a late answer is for the item before
                window.Close();
                Assert.False(asks[1].Wanted());
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
