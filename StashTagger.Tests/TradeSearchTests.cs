namespace StashTagger.Tests;

public class TradeSearchTests
{
    private const string SearchLimits = "5:10:60,15:60:300,30:300:1800,300:21600:3600";

    /// <summary>A pretend site and clock: waiting moves the clock on at once.</summary>
    private sealed class World : ITradeSite
    {
        public DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public readonly List<(DateTime At, string Url, string? Json)> Sent = [];
        public Func<string, SiteReply>? Answer;
        public readonly TradeSearch Search;
        public World() => Search = new TradeSearch(this, () => Now, time => { Now += time; return Task.CompletedTask; });

        public Task<SiteReply> Send(string url, string? json)
        {
            Sent.Add((Now, url, json));
            return Task.FromResult(Answer?.Invoke(url) ?? (json != null ? Found() : Items()));
        }

        public IEnumerable<DateTime> Searches => Sent.Where(s => s.Json != null).Select(s => s.At);

        public TradeResult? Ask(string query, int turn = 0, Func<bool>? wanted = null, Action<TimeSpan>? waiting = null)
        {
            TradeResult? result = null;
            Search.Ask(new TradeAsk { Query = query, League = "A League", Turn = turn, Wanted = wanted ?? (() => true), Waiting = waiting ?? (_ => { }), Done = r => result = r });
            return result;
        }
    }

    private static SiteReply Reply(int status, string body, params (string Name, string Value)[] headers) =>
        new(status, body, name => headers.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value);

    private static SiteReply Found() => Reply(200, $$"""{"id":"Ab+/=","result":["{{new string('a', 64)}}","../evil"],"total":37}""");

    private static SiteReply Items() => Reply(200, """
        {"result":[null,
          {"listing":{"indexed":"2026-12-30T06:56:51Z","price":{"type":"~b/o","amount":1.5,"currency":"divine"}},
           "item":{"name":"Eagle Road","typeLine":"Shoes","implicitMods":["5% [Fire|Fire Resistance]"],"explicitMods":[{"description":"+28 to [Dexterity]"}]}}]}
        """);

    /// <summary>How many each search finds, in order, and what comes of it.</summary>
    [Theory]
    [InlineData(new[] { 5 }, 1, 5, false)]
    [InlineData(new[] { 2, 7 }, 2, 7, false)]    // too few lately: from any time
    [InlineData(new[] { 0, 1 }, 2, 1, false)]    // something after all
    [InlineData(new[] { 0, 0, 6 }, 3, 6, true)]  // one of a kind: plainer ones
    [InlineData(new[] { 0, 0, 0 }, 3, 0, true)]
    [InlineData(new[] { 2, -1 }, 2, 2, false)]   // refused halfway: what there was
    public void SearchesWiderOnlyWhenTooLittleIsFound(int[] found, int searches, int listings, bool plainer)
    {
        var world = new World();
        var asked = new List<string>();
        var left = 0;
        world.Answer = url =>
        {
            if (!url.Contains("/search/"))
                return Reply(200, "{\"result\":[" + string.Join(",", Enumerable.Repeat("""{"listing":{"price":{"amount":1,"currency":"exalted"}},"item":{"name":"x"}}""", left)) + "]}");
            asked.Add(world.Sent[^1].Json!);
            left = found[asked.Count - 1];
            return left < 0 ? Reply(403, "") : Reply(200, $$"""{"id":"x","result":[{{string.Join(",", Enumerable.Range(0, left).Select(i => $"\"{i:x64}\""))}}],"total":{{left}}}""");
        };
        var results = new List<TradeResult>();
        void Ask() => world.Search.Ask(new TradeAsk { Query = "lately", Wider = ["any"], Plainer = "plain", League = "L", Done = results.Add });
        Ask();
        Assert.Equal(["lately", "any", "plain"], asked.Concat(new[] { "lately", "any", "plain" }.Skip(asked.Count)));
        var result = Assert.Single(results);
        Assert.Equal((searches, listings, plainer), (asked.Count, result.Listings.Count, result.Plainer));
        if (found[^1] < 0) return;
        Ask(); // remembered, all of it
        Assert.Equal((searches, listings, plainer), (asked.Count, results[1].Listings.Count, results[1].Plainer));
    }

    [Fact]
    public void EveryModIsSearchedForAmongTheLatestListingsFirst()
    {
        // The helmet that was labelled 1 alch, as its life was left out; the ranges are those the game filled in.
        var helmet = ItemParser.Parse("Item Class: Helmets\nRarity: Rare\nTest Veil\nDesert Cap\n--------\nEvasion Rating: 435 (augmented)\n--------\nItem Level: 80\n--------\n"
            + "40% increased Evasion Rating\n+45 to maximum Life\n18% increased Rarity of Items found\n+31 to Dexterity\n+34% to Fire Resistance\n")!;
        var options = TradeOptions.Fresh();
        var stats = Trade.Stats(helmet, TestData.Filters, options);
        Assert.Equal([(14, 22), (24, 38), (27, 41), (32, 48), (36, 54)], stats.Where(s => s.Picked).Select(s => (s.Min!.Value, s.Max!.Value)).Order());
        var (first, wider, plainer) = Trade.Queries(helmet, stats, options);
        Assert.Contains("\"indexed\":{\"option\":\"3days\"}", first);
        Assert.DoesNotContain("3days", Assert.Single(wider));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(first, "stat_3299347043").Count); // life
        int Mods(string query) => System.Text.RegularExpressions.Regex.Matches(query, "\"min\":(14|24|27|32|36)\\b").Count;
        Assert.True(Mods(plainer!) < Mods(first));
        options.RecentFirst = false;
        Assert.Equal((wider[0], 0), (Trade.Queries(helmet, stats, options).First, Trade.Queries(helmet, stats, options).Wider.Count));
    }

    private const string Fractured = "Item Class: Helmets\nRarity: Rare\nTest Guardian\nMasked Greathelm\n--------\nArmour: 581 (augmented)\n--------\nItem Level: 79\n--------\n"
        + "+138 to maximum Life (fractured)\n+40% of Armour also applies to Elemental Damage (fractured)\n42% increased Armour\n+37 to maximum Mana\n+29% to Cold Resistance\n"
        + "+40% to Lightning Resistance\n17% increased Rarity of Items found (desecrated)\n--------\nFractured Item\n";

    [Fact]
    public void AnItemWithFracturedModsIsComparedByThose()
    {
        var helmet = ItemParser.Parse(Fractured)!;
        Assert.Equal(2, helmet.Mods.Count(m => m.Fractured));
        var options = TradeOptions.Fresh();
        var stats = Trade.Stats(helmet, TestData.Filters, options);
        Assert.Equal(7, stats.Count(s => s.Picked));
        Assert.All(stats, s => Assert.True(s.Ids.Count <= 1)); // either of two ids is what the site finds too complex
        var (first, wider, plainer) = Trade.Queries(helmet, stats, options);
        Assert.Contains("explicit.stat_3917489142", first); // rarity on gear
        Assert.DoesNotContain("stat_2306002879", first);    // and on waystones
        Assert.DoesNotContain("fractured.", first);
        var alike = Assert.Single(wider);
        Assert.Null(plainer);
        Assert.Contains("""{"id":"fractured.stat_3299347043","value":{"min":110}}""", alike);
        Assert.Contains("""{"id":"fractured.stat_3362812763","value":{"min":32}}""", alike);
        Assert.DoesNotContain("explicit.", alike);

        var one = ItemParser.Parse(Fractured.Replace("Damage (fractured)", "Damage"))!;
        Assert.DoesNotContain("fractured.", string.Concat(Trade.Queries(one, Trade.Stats(one, TestData.Filters, options), options).Wider));
    }

    [Theory]
    [InlineData("alike", null, 2, null)]
    [InlineData("any", "plain", 2, true)]
    [InlineData(null, null, 1, null)] // nothing shorter to try: says what is wrong
    public void ASearchTooComplexForTheSiteIsMadeShorter(string? wider, string? plain, int searches, bool? plainer)
    {
        var world = new World();
        world.Answer = url => !url.Contains("/search/") ? Items()
            : world.Searches.Count() == 1 ? Reply(400, """{"error":{"code":2,"message":"Query is too complex. Please reduce the amount of filters used."}}""") : Found();
        var results = new List<TradeResult>();
        world.Search.Ask(new TradeAsk { Query = "long", Wider = wider == null ? [] : [wider], Plainer = plain, League = "L", Done = results.Add });
        var result = Assert.Single(results);
        Assert.Equal((searches, searches == 1, plainer == true), (world.Searches.Count(), result.Problem != null, result.Plainer));
        if (searches == 2) Assert.Equal(plain ?? wider, world.Sent.Last(s => s.Json != null).Json);
    }

    [Theory]
    [InlineData("30 exalted,5 chaos,15 chaos,1 divine,1 divine,1 divine,1 divine,2 divine", "30 ex ~1 div")]
    [InlineData("1 divine,2 divine,3 divine", "1 div")]
    [InlineData("2 exalted,1 divine", "2 ex")] // too few to say what is usual
    [InlineData("2 exalted,3 exalted,40 exalted", "2 ex")]
    public void TheUsualPriceShowsWhenItIsInABetterCurrency(string listed, string label)
    {
        var listings = listed.Split(',').Select(l => l.Split(' ')).Select(l => new Listing(double.Parse(l[0]), l[1], "x", [], null)).ToList();
        var options = TradeOptions.Fresh();
        Assert.Equal(label, options.Shown(listings, options.Judge(listings)));
    }

    [Fact]
    public void PlainerListingsCanOnlyMakeAnItemWorthMore()
    {
        Listing L(double amount, string coin) => new(amount, coin, "x", [], null);
        var options = TradeOptions.Fresh();
        Listing[] cheap = [L(0.2, "exalted"), L(0.2, "exalted"), L(0.5, "exalted")], dear = [L(3, "divine")];
        Assert.Equal((Worth.Little, null), (options.Judge(cheap), options.Judge(cheap, atLeast: true)));
        Assert.Equal(Worth.Market, options.Judge(dear, atLeast: true));
    }

    [Fact]
    public void ReadsTheListings()
    {
        var world = new World();
        var result = world.Ask("{}")!;
        Assert.Equal((null, 37, "Ab+/="), (result.Problem, result.Total, result.Id));
        var one = Assert.Single(result.Listings);
        Assert.Equal(("1.5 div", "Eagle Road"), (one.Price, one.Name));
        Assert.Equal(["5% Fire Resistance", "+28 to Dexterity"], one.Mods);
        Assert.Equal("https://www.pathofexile.com/api/trade2/search/poe2/A%20League", world.Sent[0].Url);
        Assert.EndsWith($"/fetch/{new string('a', 64)}?query=Ab%2B%2F%3D", world.Sent[1].Url); // only real result ids are passed on
    }

    [Fact]
    public void NeverUsesMoreThanHalfOfAnyLimitHoweverFastItIsPressed()
    {
        var world = new World();
        for (var i = 0; i < 400; i++) Assert.NotNull(world.Ask($"{{{i}}}"));
        var times = world.Searches.ToList();
        Assert.Equal(400, times.Count);
        foreach (var limit in SearchLimits.Split(',').Select(l => l.Split(':').Select(int.Parse).ToArray()))
            foreach (var start in times)
                Assert.True(times.Count(t => t >= start && t < start.AddSeconds(limit[1])) <= limit[0] / 2);
    }

    [Fact]
    public void SearchesMadeElsewhereCountAndNewLimitsAreFollowed()
    {
        var now = new DateTime(2027, 1, 1);
        var budget = new RateBudget(() => now, SearchLimits);
        SiteReply Says(string limit, string state) => Reply(200, "", ("X-Rate-Limit-Rules", "Ip"), ("X-Rate-Limit-Ip", limit), ("X-Rate-Limit-Ip-State", state));
        budget.Sent();
        budget.Learn(Says(SearchLimits, "1:10:0,7:60:0,7:300:0,7:21600:0").Header); // six from a browser
        Assert.InRange(budget.Wait().TotalSeconds, 60, 61);
        now = now.AddSeconds(62);
        Assert.Equal(TimeSpan.Zero, budget.Wait());
        budget.Sent();
        budget.Learn(Says("2:20:60", "1:20:0").Header); // stricter than we knew
        Assert.InRange(budget.Wait().TotalSeconds, 20, 21);
        budget.Learn(Says("2:20:60", "3:20:60").Header); // already shut out
        Assert.InRange(budget.Wait().TotalSeconds, 60, 61);
    }

    [Theory]
    [InlineData(429, 605)]
    [InlineData(403, 1800)]
    [InlineData(503, 300)]
    public void ARefusalStopsEverythingForAWhile(int status, int seconds)
    {
        var world = new World { Answer = _ => Reply(status, "<html>", ("Retry-After", "600")) };
        Assert.NotNull(world.Ask("{1}")!.Problem);
        Assert.NotNull(world.Ask("{2}")!.Problem);
        Assert.Single(world.Sent);
        world.Answer = null;
        world.Now = world.Now.AddSeconds(seconds - 1);
        Assert.NotNull(world.Ask("{3}")!.Problem);
        world.Now = world.Now.AddSeconds(2);
        Assert.Null(world.Ask("{4}")!.Problem);
    }

    [Fact]
    public void ABadSearchIsExplainedAndDoesNotStopTheNext()
    {
        var world = new World { Answer = _ => Reply(400, """{"error":{"code":2,"message":"Unknown league"}}""") };
        Assert.Contains("Unknown league", world.Ask("{1}")!.Problem);
        world.Answer = null;
        Assert.Null(world.Ask("{2}")!.Problem);
    }

    [Fact]
    public void TheSameSearchIsRememberedForTenMinutes()
    {
        var world = new World();
        world.Ask("{1}");
        world.Ask("{1}");
        Assert.Single(world.Searches);
        world.Now = world.Now.AddMinutes(11);
        world.Ask("{1}");
        Assert.Equal(2, world.Searches.Count());
    }

    [Fact]
    public void BetterItemsGoFirstThenInOrder()
    {
        var gate = new TaskCompletionSource();
        var world = new World();
        var search = new TradeSearch(world, () => world.Now, _ => gate.Task);
        var done = new List<string>();
        void Ask(string name, int turn) => search.Ask(new TradeAsk { Query = $"{{{name}}}", League = "L", Turn = turn, Done = _ => done.Add(name) });
        foreach (var name in new[] { "a", "b" }) Ask(name, 2); // these two go straight out; the rest have to wait
        Ask("vendor1", 2); Ask("vendor2", 2); Ask("check1", 1); Ask("window", 0); Ask("check2", 1);
        world.Now = world.Now.AddHours(1);
        world.Answer = url => { world.Now = world.Now.AddHours(1); return url.Contains("/search/") ? Found() : Items(); };
        gate.SetResult();
        SpinWait.SpinUntil(() => done.Count == 7, 5000);
        Assert.Equal(["a", "b", "window", "check1", "check2", "vendor1", "vendor2"], done);
    }

    [Fact]
    public void AnItemThatIsGoneIsNotSearchedAndWaitingIsReported()
    {
        var world = new World();
        Assert.Null(world.Ask("{1}", wanted: () => false));
        Assert.Empty(world.Sent);
        TimeSpan? told = null;
        for (var i = 2; i < 5; i++) world.Ask($"{{{i}}}", waiting: t => told ??= t);
        Assert.InRange(told!.Value.TotalSeconds, 9, 11);
    }

    [Theory]
    [InlineData(1, "exalted", "2 exalted", Worth.Market)]
    [InlineData(1, "exalted", "1 chaos", Worth.Market)]                    // better currencies are implied
    [InlineData(1, "exalted", "1 divine", Worth.Market)]
    [InlineData(1, "exalted", "1 mirror", Worth.Market)]
    [InlineData(1, "exalted", "1 regal", null)]                            // one cheap listing could be bait
    [InlineData(1, "exalted", "1 regal,1 regal,1 regal", Worth.Little)]
    [InlineData(1, "exalted", "1 transmute,1 aug,1 regal", Worth.Little)]
    [InlineData(1, "exalted", "1 regal,1 exalted,1 exalted", Worth.Check)] // only the cheapest is low
    [InlineData(1, "regal", "1 regal,1 regal,1 regal", Worth.Market)]
    [InlineData(1, "regal", "1 aug,1 aug,1 aug", Worth.Little)]
    [InlineData(1, "chaos", "5 exalted,5 exalted,6 exalted", Worth.Little)]
    [InlineData(1, "chaos", "50 exalted,2 chaos,3 chaos", Worth.Check)]    // 50 exalted alone can't be judged
    [InlineData(1, "chaos", "2 chaos,50 exalted,3 chaos", Worth.Market)]
    [InlineData(1, "divine", "9 chaos,9 chaos,9 chaos", Worth.Little)]
    [InlineData(150, "exalted", "1 chaos", null)]                          // not implied: 150 is worth several chaos
    [InlineData(150, "exalted", "1 chaos,2 chaos,3 chaos,149 exalted", Worth.Little)] // the site's order settles it
    [InlineData(1, "exalted", "1 annul", null)]
    [InlineData(1, "exalted", "", null)]
    public void ThePricesDecideOnlyWhenTheySettleIt(double from, string currency, string listed, Worth? expected)
    {
        var listings = listed.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' '))
            .Select(l => new Listing(double.Parse(l[0], System.Globalization.CultureInfo.InvariantCulture), l[1], "", [], null)).ToList();
        var options = new TradeOptions { MarketFrom = from, MarketCurrency = currency };
        Assert.Equal(expected, options.Judge(listings));
        options.PriceDecides = false;
        Assert.Null(options.Judge(listings));
    }

    [Theory]
    [InlineData("worth", true, true, false)]
    [InlineData("all", true, true, true)]
    [InlineData("off", false, false, false)]
    public void OnlyTheChosenLabelsArePriced(string prices, bool market, bool check, bool vendor)
    {
        var o = new TradeOptions { AutoPrices = prices };
        Assert.Equal((market, check, vendor), (o.Wants(Verdict.Market), o.Wants(Verdict.Check), o.Wants(Verdict.Vendor)));
    }

    [Fact]
    public void ARestartKeepsTheCountsAndAnyPause()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var before = new RateBudget(() => now, SearchLimits);
        before.Sent();
        before.Sent();
        var wait = before.Wait();
        Assert.True(wait > TimeSpan.Zero);
        var saved = System.Text.Json.JsonSerializer.Serialize(before.Remember());
        var after = new RateBudget(() => now, SearchLimits);
        after.Recall(System.Text.Json.JsonSerializer.Deserialize<RateBudget.Memory>(saved));
        Assert.Equal(wait, after.Wait());
        after.Close(TimeSpan.FromHours(2));
        var third = new RateBudget(() => now, SearchLimits);
        third.Recall(after.Remember());
        Assert.Equal(TimeSpan.FromHours(2), third.Wait());
        now = now.AddHours(-5); // the clock was put back: never stuck for longer than a day
        var fourth = new RateBudget(() => now, SearchLimits);
        fourth.Recall(after.Remember());
        Assert.True(fourth.Wait() <= TimeSpan.FromDays(1));
    }

    [Fact]
    public void ABlockOutlivesARestartAndABrokenFileIsIgnored()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        var site = new Counted(() => { calls++; return new SiteReply(429, "", n => n == "Retry-After" ? "600" : null); });
        string? saved = null;
        TradeResult? result = null;
        TradeSearch Start()
        {
            var search = new TradeSearch(site, () => now, _ => Task.CompletedTask);
            search.KeepIn(saved, text => saved = text);
            return search;
        }
        void Ask(TradeSearch search) => search.Ask(new TradeAsk { Query = "{}", League = "x", Done = r => result = r });
        Ask(Start());
        Assert.NotNull(result!.Problem);
        Ask(Start());
        Assert.Equal(1, calls); // still paused, so nothing was sent
        now = now.AddMinutes(11);
        Ask(Start());
        Assert.Equal(2, calls);
        foreach (var bad in new[] { "", "nonsense", "null", "{\"Search\":{\"Windows\":[null]}}" }) { saved = bad; Start(); }
    }

    private sealed class Counted(Func<SiteReply> reply) : ITradeSite
    {
        public Task<SiteReply> Send(string url, string? json) => Task.FromResult(reply());
    }
}
