using System.Drawing;
using System.Net.Http;
using System.Windows.Forms;
using StashTagger.Win32;

namespace StashTagger.Tests;

public class RewardTests
{
    private sealed class Words(params TextLine[] lines) : ITextReader
    {
        public IReadOnlyList<TextLine> Read(PixelImage image, Rectangle area, int enlarge) => [.. lines.Where(l => area.Contains(Rectangle.Round(l.At)))];
    }

    private static TextLine Line(string text, float y) => new(text, new RectangleF(370, y, 188, 18));
    private static readonly ITextReader Three = new Words(new("eana", new RectangleF(61, 260, 40, 18)), Line("IX Greater Exalted Orb \\", 220), Line("lx Greater Chaos Orb", 170), Line("3x Greater Regal 0rb", 269));

    /// <summary>The panel as far as the quick look goes: light rows on something darker.</summary>
    private static PixelImage Panel()
    {
        using var bitmap = new Bitmap(2000, 1125);
        using var g = Graphics.FromImage(bitmap);
        using var dark = new SolidBrush(Color.FromArgb(106, 98, 76));
        using var light = new SolidBrush(Color.FromArgb(190, 180, 160));
        g.FillRectangle(dark, 0, 0, 2000, 1125);
        for (var i = 0; i < 3; i++) g.FillRectangle(light, 53, 159 + 49 * i, 513, 40);
        return PixelImage.FromBitmap(bitmap);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnePressShowsTheRewardsAndCopiesNothing(bool both)
    {
        var game = new Game { Screen = Panel() };
        var app = new Controller(game, game, game, game, game, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = both }, () => TestData.Filters, reader: () => Three);
        IReadOnlyList<Reward>? found = null;
        app.RewardsFound += r => found = r;
        app.Handle(TriggerAction.Tag, new Point(900, 600));
        Assert.Equal((1, 0, false), (game.Captures, game.Copies, app.Pending));
        Assert.Equal([(1, "Greater Chaos Orb"), (1, "Greater Exalted Orb \\"), (3, "Greater Regal 0rb")], found!.Select(r => (r.Count, r.Name)));
        Assert.Equal(3, game.Shown!.Rewards.Count);
        app.SetRewards(found!, [.. found!.Select(r => r with { Shown = "5 ex" })]);
        Assert.All(game.Shown!.Rewards, r => Assert.Equal("5 ex", r.Shown));

        app.Clicked(new Point(800, 300)); // another rune chosen: another list
        Assert.Null(game.Shown);
        app.SetRewards(found!, found!); // an answer that comes too late
        Assert.Empty(app.Rewards);

        app.Handle(TriggerAction.Tag, new Point(900, 600));
        game.Elapsed!(); // nobody did anything for a while
        Assert.Null(game.Shown);
        app.Handle(TriggerAction.Tag, new Point(900, 600));
        app.Closing(Keys.Escape);
        Assert.Null(game.Shown);
        app.Handle(TriggerAction.Tag, new Point(900, 600));
        var captures = game.Captures;
        app.Leaving(); // walked away with the keys
        Assert.Equal((true, captures), (game.Shown == null, game.Captures));
    }

    [Fact]
    public void SwitchedOffOrWithoutWordsItIsAPressLikeAnyOther()
    {
        foreach (var reader in new Func<ITextReader?>[] { () => null, () => new Words(), () => new Words(Line("Travel to the Origin Tower", 170)) })
        {
            var game = new Game { Screen = Panel() };
            var app = new Controller(game, game, game, game, game, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => TestData.Filters, reader: reader);
            app.Handle(TriggerAction.Tag, new Point(900, 600));
            Assert.Equal((1, 1, 0), (game.Captures, game.Copies, app.Rewards.Count));
        }
    }

    /// <summary>What the reader made of real names with a number in front, and what it should be.</summary>
    [Theory]
    [InlineData("1x Chaos Orb", "1x Chaos Orb", 1)]
    [InlineData("'Ix Chaos Orb", "LX Chaos Orb", 0)]  // only one of them is a number
    [InlineData("3.x Chaos Orb", "'3x Chaos Orb", 3)]
    [InlineData("2K Chaos Orb", "2k' Chaos Orb", 2)]
    [InlineData("IxChaos Orb", "1x Chaos Orb", 1)]
    [InlineData("1x Chaos Orb", "2x Chaos Orb", 2)]   // closer, twice the same
    [InlineData("xx Chaos Orb", "Chaos Orb", 0)]
    [InlineData("10x Chaos Orb", "IOx Chaos Orb", 10)]
    public void TheNumberIsOnlyTakenWhenReadTwice(string first, string closer, int count)
    {
        var reader = new Twice(Line(first, 170), Line(closer, 170));
        var row = Assert.Single(RewardPanel.Read(Panel(), reader));
        Assert.Equal((count, "Chaos Orb"), (row.Count, row.Name));
    }

    private sealed class Twice(TextLine first, TextLine closer) : ITextReader
    {
        public IReadOnlyList<TextLine> Read(PixelImage image, Rectangle area, int enlarge) => [enlarge == 1 ? first : closer];
    }

    [Fact]
    public async Task WithoutANumberTheValueIsForOneAndASecondReadingOfTheNameCounts()
    {
        var last = (await Fill(new CurrencyValues(new Ninja(Market), () => DateTime.UtcNow), Of(0, "Greater Chaos Orb"), Of(2, "Gr*** Ex Orb") with { Again = "Greater Exalted Orb" }))[^1];
        Assert.Equal(["60 ex each", "12 ex"], last.Select(r => r.Shown));
    }

    [Theory]
    [InlineData(Keys.W, true)]
    [InlineData(Keys.Space, true)]
    [InlineData(Keys.D1, true)]
    [InlineData(Keys.LMenu, false)] // Alt + side button is a press of ours
    [InlineData(Keys.LShiftKey, false)]
    [InlineData(Keys.LWin, false)]
    [InlineData(Keys.PrintScreen, false)]
    [InlineData(Keys.VolumeUp, false)]
    public void KeysThatCanWalkAwayClearTheValues(Keys key, bool clears) => Assert.Equal(clears, InputCodes.MayLeave((int)key));

    private sealed class Ninja(Func<string, (int, string)> answer) : ITradeSite
    {
        public readonly List<string> Asked = [];
        public Task<SiteReply> Send(string url, string? json)
        {
            Asked.Add(url);
            var (status, body) = answer(url);
            return Task.FromResult(new SiteReply(status, body, _ => null));
        }
    }

    private static string Page(params (string Id, string Name, double Divine)[] lines) => "{\"core\":{\"items\":[],\"rates\":{\"exalted\":300},\"primary\":\"divine\"},\"items\":["
        + string.Join(",", lines.Select(l => $"{{\"id\":\"{l.Id}\",\"name\":\"{l.Name}\"}}")) + "],\"lines\":["
        + string.Join(",", lines.Select(l => FormattableString.Invariant($"{{\"id\":\"{l.Id}\",\"primaryValue\":{l.Divine}}}"))) + "]}";

    private static (int, string) Market(string url) => (200, url.EndsWith("type=Currency")
        ? Page(("c", "Chaos Orb", 0.05), ("gc", "Greater Chaos Orb", 0.2), ("ge", "Greater Exalted Orb", 0.02), ("gr", "Greater Regal Orb", 0.01), ("t", "Orb of Transmutation", 0.0001), ("g11", "Uncut Skill Gem (Level 11)", 0.0135), ("g12", "Uncut Skill Gem (Level 12)", 0.01), ("g13", "Uncut Skill Gem (Level 13)", 2))
        : url.EndsWith("type=Runes") ? Page(("r", "Lesser Iron Rune", 1.5)) : Page());

    private static Reward Of(int count, string name) => new(count, name, default);

    private static async Task<List<IReadOnlyList<Reward>>> Fill(CurrencyValues values, params Reward[] rewards)
    {
        var steps = new List<IReadOnlyList<Reward>>();
        await values.Fill(rewards, "A League", steps.Add);
        return steps;
    }

    [Fact]
    public async Task ValuesAreAskedForOnceAnHourAndOnlyAsFarAsNeeded()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        var ninja = new Ninja(Market);
        var values = new CurrencyValues(ninja, () => now);
        var last = (await Fill(values, Of(1, "Greater Chaos Orb"), Of(2, "Greater Exalted Orb \\"), Of(3, "Greater Regal 0rb")))[^1];
        Assert.Equal([("60 ex", true), ("12 ex", false), ("9 ex", false)], last.Select(r => (r.Shown, r.Best)));
        Assert.Equal("https://poe.ninja/poe2/api/economy/exchange/current/overview?league=A%20League&type=Currency", Assert.Single(ninja.Asked));
        now = now.AddMinutes(59);
        await Fill(values, Of(1, "Chaos Orb"));
        Assert.Single(ninja.Asked);
        now = now.AddMinutes(2);
        await Fill(values, Of(1, "Chaos Orb"));
        Assert.Equal(2, ninja.Asked.Count);
        // Another kind: only that is asked for as well.
        Assert.Equal("1.5 div", (await Fill(values, Of(1, "Lesser Iron Rune")))[^1][0].Shown);
        Assert.EndsWith("type=Runes", ninja.Asked[^1]);
    }

    [Fact]
    public async Task ARestartDoesNotAskAgain()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        string? kept = null;
        var (ninja, down) = (new Ninja(Market), new Ninja(_ => (429, "")));
        async Task<string> Start(Ninja site)
        {
            var values = new CurrencyValues(site, () => now);
            values.KeepIn(kept, text => kept = text);
            return (await Fill(values, Of(1, "Greater Chaos Orb")))[^1][0].Shown;
        }
        Assert.Equal(("60 ex", "60 ex", 1), (await Start(ninja), await Start(ninja), ninja.Asked.Count));
        now = now.AddMinutes(61);
        Assert.Equal(("?", "?", 1), (await Start(down), await Start(down), down.Asked.Count)); // nor while paused
        now = now.AddMinutes(6);
        Assert.Equal(("60 ex", 2), (await Start(ninja), ninja.Asked.Count));
        kept = "broken";
        Assert.Equal(("60 ex", 3), (await Start(ninja), ninja.Asked.Count));
    }

    [Theory]
    [InlineData("Uncut Skill Gem (Level 12)", "3 ex")]
    [InlineData("Uncut Skill Gem (Levell2)", "3 ex")]
    [InlineData("Uncut Skill Gem (Level 14)", "-")] // not taken for 13
    [InlineData("Greater Chaos 0rb", "60 ex")]
    [InlineData("Uncut Skill Gem (Level n)", "4.1 ex")]
    [InlineData("Rare Belt", "-")]
    [InlineData("Orb of Transmutation", "<0.1 ex")]
    public async Task ANameIsNeverTakenForAnother(string read, string shown) =>
        Assert.Equal(shown, (await Fill(new CurrencyValues(new Ninja(Market), () => DateTime.UtcNow), Of(1, read)))[^1][0].Shown);

    [Fact]
    public async Task WithoutAnAnswerItSaysSoAndDoesNotKeepAsking()
    {
        foreach (var answer in new Func<string, (int, string)>[] { _ => (500, ""), _ => (200, "<html>"), _ => (200, "{}"), _ => throw new HttpRequestException() })
        {
            var ninja = new Ninja(answer);
            var values = new CurrencyValues(ninja, () => DateTime.UtcNow);
            Assert.Equal("?", (await Fill(values, Of(1, "Chaos Orb")))[^1][0].Shown);
            await Fill(values, Of(1, "Chaos Orb"));
            Assert.Single(ninja.Asked);
        }
    }

    [PictureTheory]
    [InlineData("rewards.png", "1 Greater Chaos Orb, 1 Greater Exalted Orb, 1 Greater Regal Orb")]
    [InlineData("rewards-short.png", "1 Chilling Flux, 1 Lesser Adept Rune, 1 Lesser Glacial Rune, 2 Armourer's Scrap")] // the first takes two lines
    public void TheRealPanelIsReadAtAnySize(string file, string rewards)
    {
        using var full = new Bitmap(TestData.PathOf(file));
        foreach (var height in new[] { 720, 900, 1080, 1125, 1440, 2160 })
        {
            using var sized = new Bitmap(full, new Size(height * 16 / 9, height));
            var image = PixelImage.FromBitmap(sized);
            Assert.True(RewardPanel.Likely(image), $"{height}");
            var rows = RewardPanel.Read(image, new WindowsText());
            // At 720 a number may be too small to be certain of: the value is then shown for one.
            var expected = rewards.Split(", ");
            Assert.Equal((height, rewards), (height, string.Join(", ", rows.Select((r, i) => $"{(r.Count == 0 && height == 720 ? expected[i].Split(' ')[0] : r.Count)} {r.Name.TrimEnd('.', ' ')}"))));
        }
    }

    /// <summary>Only when asked for: uses the network and leaves a picture to look at.</summary>
    [PictureFact]
    public async Task DrawsTheRealValues()
    {
        if (Environment.GetEnvironmentVariable("STASHTAGGER_REWARDS") is not { } file) return;
        var image = PixelImage.Load(TestData.PathOf("rewards-short.png"));
        var game = new Game { Screen = image };
        var app = new Controller(game, game, game, game, game, () => new Size(image.Width, image.Height), new Settings(), () => TestData.Filters, reader: () => new WindowsText());
        IReadOnlyList<Reward> found = [];
        app.RewardsFound += r => found = r;
        app.Handle(TriggerAction.Tag, new Point(900, 600));
        using var site = new TradeSite();
        await new CurrencyValues(site, () => DateTime.UtcNow).Fill(found, TradeOptions.Fresh().League, v => app.SetRewards(found, v));
        using var picture = new Bitmap(TestData.PathOf("rewards-short.png"));
        using (var g = Graphics.FromImage(picture)) using (var over = OverlayRenderer.Render(game.Shown!)) g.DrawImageUnscaled(over, 0, 0);
        picture.Save(file);
    }

    [PictureFact]
    public void OtherWindowsAreNotThePanel()
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(TestData.PathOf("1.png"))!, "*.png").Where(f => !Path.GetFileName(f).StartsWith("rewards")))
        {
            var image = PixelImage.Load(file);
            if (image.Height > 700 && RewardPanel.Likely(image)) Assert.True(RewardPanel.Read(image, new WindowsText()).Count == 0, file);
        }
    }
}
