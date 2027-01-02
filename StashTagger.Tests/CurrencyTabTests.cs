using System.Drawing;
using System.Net.Http;
using System.Windows.Forms;
using StashTagger.Win32;

namespace StashTagger.Tests;

public class CurrencyTabTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Read off the screenshot by eye.
    private const string Truth = "Orb of Transmutation 203, Greater Orb of Transmutation 43, Perfect Orb of Transmutation 20, Orb of Augmentation 212, Greater Orb of Augmentation 81, "
        + "Perfect Orb of Augmentation 6, Regal Orb 110, Greater Regal Orb 8, Exalted Orb 314, Greater Exalted Orb 1, Perfect Exalted Orb 3, Chaos Orb 25, Greater Chaos Orb 4, "
        + "Orb of Alchemy 82, Vaal Orb 31, Orb of Annulment 3, Orb of Chance 15, Divine Orb 8, Lesser Jeweller's Orb 68, Greater Jeweller's Orb 10, Artificer's Orb 56, "
        + "Arcanist's Etcher 15, Armourer's Scrap 67, Blacksmith's Whetstone 66, Glassblower's Bauble 9, Gemcutter's Prism 31, Scroll of Wisdom 81, "
        + "Transmutation Shard 1, Regal Shard 4, Chance Shard 3, Artificer's Shard 3";

    private static PixelImage At(double scale, double down = 0)
    {
        if (scale == 1 && down == 0) return TestData.Image("currency.png");
        using var original = new Bitmap(TestData.PathOf("currency.png"));
        using var drawn = new Bitmap((int)(2000 * scale), (int)(1125 * scale));
        using (var g = Graphics.FromImage(drawn))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(original, 0, (float)(down * scale), drawn.Width, drawn.Height);
        }
        return PixelImage.FromBitmap(drawn);
    }

    [PictureTheory]
    [InlineData(1, 0)]
    [InlineData(1.28, 0)] // 2560 x 1440
    [InlineData(0.96, 0)] // 1920 x 1080
    [InlineData(1.92, 0)] // 3840 x 2160
    [InlineData(1, -38)]  // without groups of tabs
    [InlineData(1.28, 11)]
    [InlineData(1, 0.3)]  // off the whole pixels
    [InlineData(1.28, 0.5)]
    [InlineData(1.92, -0.4)]
    [InlineData(1.5, 0.25)]
    public void EveryStackInTheTabIsRead(double scale, double down) =>
        Assert.Equal(Truth, string.Join(", ", (CurrencyTab.Read(At(scale, down)) ?? []).Select(s => $"{s.Name} {s.Count}")));

    [PictureFact]
    public void NoOtherPictureIsTakenForTheTab()
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(TestData.PathOf("1.png"))!, "*.png").Where(f => Path.GetFileName(f) != "currency.png"))
            Assert.True(CurrencyTab.Read(PixelImage.Load(file)) == null, file);
    }

    /// <summary>Stacks in an ordinary tab, which had no part in making the digits.</summary>
    [PictureFact]
    public void NumbersInAnotherPictureAreReadToo()
    {
        var image = CurrencyTab.Halves(TestData.Image("glow.png"), 1);
        foreach (var (c, r, n) in new[] { (0, 3, 2), (1, 3, 1), (2, 3, 5), (3, 3, 1), (0, 5, 1), (0, 7, 1), (1, 7, 1), (0, 10, 5), (1, 10, 4), (2, 10, 1), (3, 10, 4) })
            Assert.Equal((c, r, n), (c, r, CurrencyTab.Number(image, (int)Math.Round(18.04 + c * 54.682), (int)Math.Round(168.65 + r * 54.682))));
    }

    /// <summary>All sorts of numbers drawn over all sorts of art. Now and then one may not be certain, but a wrong one is the thing to avoid.</summary>
    [PictureTheory]
    [InlineData(1)]
    [InlineData(0.96)]
    [InlineData(1.28)]
    [InlineData(1.92)]
    public void ANumberIsReadRightOrNotAtAll(double scale)
    {
        using var digits = new Bitmap(TestData.PathOf("digits.png"));
        var image = TestData.Image("1.png");
        var random = new Random(5);
        var cells = ScanAnalyzer.Scan(image).Where(s => s.Grid.Pitch > 50).SelectMany(s => from c in Enumerable.Range(0, s.Grid.Cols) from r in Enumerable.Range(0, s.Grid.Rows)
            where s.Cells[c, r] == CellClass.Normal && !StackNumber.Has(image, s.Grid.CellRect(c, r)) select s.Grid.CellRect(c, r)).ToList();
        var drawn = cells.SelectMany(cell => new[] { random.Next(1, 10), random.Next(10, 100), random.Next(100, 1000), random.Next(1000, 5001) }.Select(n => (Cell: cell, Number: n))).ToList();
        var read = drawn.Zip(drawn.AsParallel().AsOrdered().Select(d => With(image, d.Cell, d.Number, digits)).ToArray().Chunk(132).SelectMany(c => There(c, scale)), (d, n) => (d.Number, Read: n)).ToList();
        output.WriteLine($"{read.Count(r => r.Read == r.Number)} right, {read.Count(r => r.Read == 0)} unsure of {read.Count}");
        var wrong = read.Where(r => r.Read != 0 && r.Read != r.Number).ToList();
        Assert.InRange(read.Count, 200, int.MaxValue);
        Assert.True(wrong.Count <= read.Count * 0.005 && read.Count(r => r.Read == r.Number) >= read.Count * 0.9,
            $"{read.Count(r => r.Read == r.Number)} right, {read.Count(r => r.Read == 0)} unsure, {wrong.Count} wrong of {read.Count}: {string.Join(", ", wrong.Take(12))}");
    }

    /// <summary>Reads them from whole screens of that height, as in the game, with 11 x 12 of them on each.</summary>
    private static IEnumerable<int> There(PixelImage[] small, double scale)
    {
        using var screen = new Bitmap(690, 1125);
        for (var n = 0; n < small.Length; n++)
            for (var y = 0; y < 60; y++) for (var x = 0; x < 60; x++) { var (r, g, b) = small[n].Rgb(x, y); screen.SetPixel(n % 11 * 60 + x, 90 + n / 11 * 60 + y, Color.FromArgb(r, g, b)); }
        using var large = new Bitmap((int)(690 * scale), (int)(1125 * scale));
        using (var g = Graphics.FromImage(large))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(screen, 0, 0, large.Width, large.Height);
        }
        var halves = CurrencyTab.Halves(PixelImage.FromBitmap(large), scale);
        return [.. small.Select((_, n) => CurrencyTab.Number(halves, n % 11 * 60, 90 + n / 11 * 60))];
    }

    private static readonly object Drawing = new();

    private static PixelImage With(PixelImage image, RectangleF cell, int number, Bitmap digits)
    {
        const int W = 60;
        var alpha = new double[W, W];
        var x = 5;
        lock (Drawing)
            foreach (var d in number.ToString())
            {
                int first = 12, last = 0;
                for (var i = 0; i < 12; i++) for (var j = 0; j < 16; j++) if (digits.GetPixel((d - '0') * 12 + i, j).R > 50) (first, last) = (Math.Min(first, i), Math.Max(last, i));
                for (var i = first; i <= last; i++) for (var j = 0; j < 16; j++)
                    alpha[x + i - first, 2 + j] = Math.Max(alpha[x + i - first, 2 + j], digits.GetPixel((d - '0') * 12 + i, j).R / 255.0);
                x += last - first + 2;
            }
        var pixels = new int[W * W];
        for (var i = 0; i < W; i++) for (var j = 0; j < W; j++)
        {
            var q = image.Rgb(Math.Min(image.Width - 1, (int)cell.X + i), Math.Min(image.Height - 1, (int)cell.Y + j));
            double near = 0;
            for (var a = Math.Max(0, i - 1); a <= Math.Min(W - 1, i + 1); a++) for (var b = Math.Max(0, j - 1); b <= Math.Min(W - 1, j + 1); b++) near = Math.Max(near, alpha[a, b]);
            int Mix(int v) => (int)(v * (1 - near * 0.7) * (1 - alpha[i, j]) + 252 * alpha[i, j]);
            pixels[j * W + i] = Color.FromArgb(Mix(q.R), Mix(q.G), Mix(q.B)).ToArgb();
        }
        return new PixelImage(W, W, pixels);
    }

    private sealed class Ninja(Func<string, string?> lines) : ITradeSite
    {
        public int Asked;
        public Task<SiteReply> Send(string url, string? json)
        {
            Asked++;
            return Task.FromResult(lines(url) is { } body ? new SiteReply(200, body, _ => null) : new SiteReply(500, "", _ => null));
        }
    }

    private static string Market(params (string Id, string Name, double Divine)[] all) =>
        "{\"core\":{\"primary\":\"divine\",\"rates\":{\"exalted\":300}},\"lines\":[" + string.Join(",", all.Select(a => FormattableString.Invariant($"{{\"id\":\"{a.Id}\",\"primaryValue\":{a.Divine}}}")))
        + "],\"items\":[" + string.Join(",", all.Select(a => $"{{\"id\":\"{a.Id}\",\"name\":\"{a.Name}\"}}")) + "]}";

    private static Stack Of(int count, string name) => new(name, count, default);

    [Fact]
    public async Task TheTotalCountsEveryStackAndSaysWhatItLeftOut()
    {
        var site = new Ninja(_ => Market(("d", "Divine Orb", 1), ("c", "Chaos Orb", 0.05), ("e", "Exalted Orb", 0.0034), ("a", "Artificer's Orb", 0.01), ("s", "Artificer's Shard", 0.02)));
        var values = new CurrencyValues(site, () => new DateTime(2027, 1, 2));
        Assert.Equal("Currency tab: 1,000 ex (3.3 div)", await values.Total([Of(2, "Divine Orb"), Of(20, "Chaos Orb"), Of(100, "Exalted Orb")], "L"));
        Assert.Equal("Currency tab: 1.5 ex", await values.Total([Of(5, "Artificer's Shard")], "L")); // a tenth of the orb each, not the odd trade at twice the orb
        Assert.Equal("Currency tab: 30 ex, without 1 stack it couldn't count", await values.Total([Of(30, "Exalted Orb"), Of(0, "Divine Orb")], "L"));
        Assert.Equal("Currency tab: 30 ex, without 2 stacks it couldn't count", await values.Total([Of(30, "Exalted Orb"), Of(1, ""), Of(1, "Mirror of Kalandra")], "L"));
        Assert.Equal(1, site.Asked); // kept for an hour
        Assert.StartsWith("No values", await new CurrencyValues(new Ninja(_ => null), () => new DateTime(2027, 1, 2)).Total([Of(1, "Divine Orb")], "L"));
    }

    private sealed class Game : IScreenSource, IClipboardSource, ICopySender, IOverlayView, IOneShot
    {
        public int Captures, Copies;
        public Scene? Shown;
        public Action? Elapsed;
        public required PixelImage Screen;
        public PixelImage? Capture() { Captures++; return Screen; }
        public string? ReadText() => null;
        public void SendCopy() => Copies++;
        public void Remove() { }
        public void Show(Scene? scene) => Shown = scene;
        public void Start(int milliseconds, Action elapsed) => Elapsed = elapsed;
        public void Cancel() => Elapsed = null;
    }

    [PictureFact]
    public void OnePressGivesTheTotalAndCopiesNothing()
    {
        var game = new Game { Screen = TestData.Image("currency.png") };
        var on = true;
        var app = new Controller(game, game, game, game, game, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => TestData.Filters, totals: () => on);
        IReadOnlyList<Stack>? counted = null;
        app.TabCounted += s => counted = s;
        var off = new Point(350, 560); // off the currency
        app.Handle(TriggerAction.Tag, off);
        Assert.Equal((1, 0, false, 31), (game.Captures, game.Copies, app.Pending, counted!.Count));
        app.SetTotal(counted, "Currency tab: 5 ex");
        Assert.Equal("Currency tab: 5 ex", game.Shown!.Total);
        app.Clicked(off);
        Assert.Null(game.Shown);
        app.SetTotal(counted, "too late");
        Assert.Null(game.Shown);

        app.Handle(TriggerAction.Tag, off); // a second press works like the first
        Assert.Equal((2, 0), (game.Captures, game.Copies));
        app.Leaving();
        Assert.Null(game.Shown);
        app.Handle(TriggerAction.Tag, off);
        app.Closing(Keys.Escape);
        Assert.Null(game.Shown);

        counted = null;
        app.Handle(TriggerAction.Tag, new Point(65, 224)); // on a stack
        Assert.Null(counted);
        Assert.Equal((0, ""), (game.Copies, app.Total));
        Assert.StartsWith("Move the mouse off", game.Shown!.Status);

        app.Handle(TriggerAction.Tag, new Point(1500, 760)); // the inventory is still the inventory
        Assert.Null(counted);
        app.Dismiss();
        on = false; // switched off
        app.Handle(TriggerAction.Tag, off);
        Assert.Null(counted);
    }

    /// <summary>With STASHTAGGER_TOTAL set to a path: the real values, drawn over the screenshot, to look at.</summary>
    [PictureFact]
    public async Task DrawsTheRealTotal()
    {
        if (Environment.GetEnvironmentVariable("STASHTAGGER_TOTAL") is not { Length: > 0 } path) return;
        using var site = new TradeSite();
        var stacks = CurrencyTab.Read(TestData.Image("currency.png"))!;
        var total = await new CurrencyValues(site, () => DateTime.UtcNow).Total(stacks, TradeOptions.Fresh().League);
        using var picture = new Bitmap(TestData.PathOf("currency.png"));
        using var drawn = OverlayRenderer.Render(new Scene(picture.Size, [], "", new PointF(18, 833)) { Total = total });
        using (var g = Graphics.FromImage(picture)) g.DrawImage(drawn, 0, 0, picture.Width, picture.Height);
        picture.Save(path);
    }
}

public class ExchangeTests
{
    private const string Gem = "Item Class: Support Gems\nRarity: Gem\nRakiata's Flow\n--------\nSupport, Lineage\nCategory: Resistances\n--------\nRequires: +5 Int\n--------\nSupports any skill that deals damage.\n";

    private sealed class Ninja(bool up = true) : ITradeSite
    {
        public readonly List<string> Asked = [];
        public Task<SiteReply> Send(string url, string? json)
        {
            var kind = url.Split("type=")[1];
            Asked.Add(kind);
            (string Name, double Divine)[] all = kind switch
            {
                "LineageSupportGems" => [("Rakiata's Flow", 45), ("Uhtred's Rite", 0.4)], "UncutGems" => [("Uncut Skill Gem (Level 19)", 0.03), ("Uncut Skill Gem (Level 9)", 0.002)],
                "Currency" => [("Chaos Orb", 0.05), ("Regal Orb", 0.01), ("Regal Shard", 0.5)], "Runes" => [("Adept Rune", 0.015)], _ => [("Something Else", 1)],
            };
            return Task.FromResult(!up ? new SiteReply(500, "", _ => null) : new SiteReply(200, "{\"core\":{\"primary\":\"divine\",\"rates\":{\"exalted\":300}},\"lines\":["
                + string.Join(",", all.Select((a, i) => FormattableString.Invariant($"{{\"id\":\"{i}\",\"primaryValue\":{a.Divine}}}"))) + "],\"items\":["
                + string.Join(",", all.Select((a, i) => $"{{\"id\":\"{i}\",\"name\":\"{a.Name}\"}}")) + "]}", _ => null));
        }
    }

    private static string Text(string kind, string name, string more = "") => $"Item Class: {kind}\nRarity: Currency\n{name}\n--------\n{more}\n";

    public static TheoryData<string, string?, string> Items => new()
    {
        { Gem, "45 div", "LineageSupportGems" },
        { Text("Uncut Skill Gems", "Uncut Skill Gem", "Level: 19"), "9 ex", "UncutGems" },
        { Text("Uncut Skill Gems", "Uncut Skill Gem (Level 9)"), "0.6 ex", "UncutGems" },
        { Text("Stackable Currency", "Chaos Orb", "Stack Size: 12/20"), "180 ex", "Currency" },
        { Text("Stackable Currency", "Regal Shard", "Stack Size: 4/10"), "1.2 ex", "Currency" }, // a tenth of the orb each
        { Text("Augment", "Adept Rune", "Stack Size: 1/10"), "4.5 ex", "Runes" },
        { Gem.Replace("Rakiata's Flow", "Martial Tempo"), null, "LineageSupportGems" },
        { Gem.Replace("Rakiata's Flow", "Rakiata's Flaw"), null, "LineageSupportGems" }, // copied text has no misreadings to allow for
    };

    [Theory, MemberData(nameof(Items))]
    public async Task OneListIsEnoughForMostItems(string text, string? shown, string asked)
    {
        var site = new Ninja();
        var (value, status) = await new CurrencyValues(site, () => new DateTime(2027, 1, 2)).Of(ItemParser.Parse(text)!, "L");
        Assert.Equal(shown, value);
        Assert.Equal([asked], site.Asked);
        Assert.Contains(shown ?? "no known value", status);
    }

    [Fact]
    public async Task WithoutAnAnswerItSaysSo() => Assert.Equal("?", (await new CurrencyValues(new Ninja(false), () => new DateTime(2027, 1, 2)).Of(ItemParser.Parse(Gem)!, "L")).Shown);

    private static (Controller App, StashTabTests.Fake Fake, Ninja Site) Start(Func<bool> on, string screen)
    {
        var fake = new StashTabTests.Fake { Screen = TestData.Image(screen) };
        var site = new Ninja();
        var values = new CurrencyValues(site, () => new DateTime(2027, 1, 2));
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => TestData.Filters, totals: on);
        app.Exchanged += async item => { var (shown, status) = await values.Of(item, "L"); app.SetValue(item, shown, status); };
        return (app, fake, site);
    }

    /// <summary>The gems in War Spoils, a window like any other.</summary>
    [PictureTheory]
    [InlineData(TriggerAction.Tag, 380)]
    [InlineData(TriggerAction.TagAndPrice, 435)]
    [InlineData(TriggerAction.Tag, 489)]
    public void AGemInAWindowGetsItsValueExactlyOnItsSlot(TriggerAction press, int y)
    {
        var on = true;
        var (app, fake, site) = Start(() => on, "spoils.png");
        fake.Text = Gem;
        app.Handle(press, new Point(460, y));
        app.ClipboardChanged();
        var tag = Assert.Single(fake.Shown!.Tags);
        Assert.Equal(("Value", "45 div", 1), (tag.Word, tag.Price, fake.Copies));
        Assert.InRange(tag.Area.X, 430, 438);
        Assert.InRange(tag.Area.Y + tag.Area.Height / 2, y - 6, y + 6);
        Assert.Equal("Rakiata's Flow: 45 div on the currency exchange", app.Status);
        if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder && y == 489)
        {
            using var picture = new Bitmap(TestData.PathOf("spoils.png"));
            using (var drawn = OverlayRenderer.Render(fake.Shown)) using (var g = Graphics.FromImage(picture)) g.DrawImage(drawn, 0, 0, 2000, 1125);
            picture.Save(Path.Combine(folder, "value.png"));
        }

        fake.Text = Gem.Replace("Rakiata's Flow", "Martial Tempo"); // not traded there: no label
        app.Clicked(new Point(460, y));
        app.Handle(press, new Point(460, y));
        app.ClipboardChanged();
        Assert.Empty(app.Tags);
        Assert.Equal("Martial Tempo: no known value on the currency exchange", app.Status);

        on = false;
        site.Asked.Clear();
        app.Handle(press, new Point(460, y));
        app.ClipboardChanged();
        Assert.Empty(app.Tags);
        Assert.Empty(site.Asked);
    }

    /// <summary>In the inventory the Stash label stays, with the value if there is one.</summary>
    [PictureTheory]
    [InlineData("Rakiata's Flow", "45 div")]
    [InlineData("Martial Tempo", "")]
    public void InTheInventoryTheStashLabelGetsTheValue(string name, string shown)
    {
        var fake = new StashTabTests.Fake { Screen = TestData.Image("spoils.png"), Text = Gem.Replace("Rakiata's Flow", name) };
        var values = new CurrencyValues(new Ninja(), () => new DateTime(2027, 1, 2));
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => TestData.Filters, null, new IconMemory(null, _ => { }), _ => true, totals: () => true);
        app.Exchanged += async item => { var (value, status) = await values.Of(item, "L"); app.SetValue(item, value, status); };
        app.Handle(TriggerAction.Tag, new Point(1351, 642));
        app.ClipboardChanged();
        var tag = app.Tags.Single(t => t.Cells.Location == new Point(0, 0));
        Assert.Equal((Verdict.Stash, shown), (tag.Verdict, tag.Price));
    }

    /// <summary>In the stash, where a tab may be full of them.</summary>
    [PictureFact]
    public void AGemInTheStashGetsItsValueToo()
    {
        var (app, fake, _) = Start(() => true, "glow.png");
        fake.Text = Gem;
        var at = new Point((int)(18.04 + 54.682 * 0.5), (int)(168.65 + 54.682 * 3.5));
        app.Handle(TriggerAction.Tag, at);
        app.ClipboardChanged();
        Assert.Equal((Verdict.Value, "45 div", new Rectangle(0, 3, 1, 1)), (Assert.Single(app.Tags).Verdict, app.Tags[0].Price, app.Tags[0].Cells));
        app.Clicked(at); // taken out
        Assert.Empty(app.Tags);
    }
}
