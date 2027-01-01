namespace StashTagger.Tests;

public class AppTests
{
    private const int Tag = (int)Keys.XButton1, Scan = (int)Keys.F7;

    private static TriggerState State() =>
        new(new Dictionary<int, TriggerAction> { [Tag] = TriggerAction.Tag, [Scan] = TriggerAction.Scan });

    [Fact]
    public void RepeatsAreIgnoredUntilRelease()
    {
        var state = State();
        Assert.Equal((true, TriggerAction.Tag), state.Down(Tag, false, true));
        Assert.Equal((true, null), state.Down(Tag, false, true));
        Assert.Equal((true, null), state.Down(Tag, false, true));
        Assert.True(state.Up(Tag, false));
        Assert.Equal((true, TriggerAction.Tag), state.Down(Tag, false, true));
    }

    [Fact]
    public void OtherWindowsAndInjectedEventsPassThrough()
    {
        var state = State();
        Assert.Equal((false, null), state.Down(Tag, false, false));
        Assert.Equal((false, null), state.Down(Tag, false, true)); // still held from outside the game
        Assert.False(state.Up(Tag, false));
        Assert.Equal((false, null), state.Down(Tag, true, true));
        Assert.Equal((false, null), state.Down((int)Keys.A, false, true));
        state.Down(Scan, false, true);
        Assert.False(state.Up(Scan, true));
        Assert.True(state.Up(Scan, false)); // swallowed press: release swallowed even after focus moved
    }

    private sealed class Fake : IScreenSource, IClipboardSource, ICopySender, IOverlayView, IOneShot
    {
        public int Captures, Reads, Copies;
        public string? Clipboard;
        public Action? Elapsed;
        public Scene? Shown;
        public List<string> Log = [];

        public PixelImage? Screen;
        public PixelImage? Capture() { Captures++; Log.Add("capture"); return Screen ?? TestData.Image("1.png"); }
        public string? ReadText() { Reads++; return Clipboard; }
        public void SendCopy() => Copies++;
        public void Remove() => Log.Add("remove");
        public void Show(Scene? scene) => Shown = scene;
        public void Start(int milliseconds, Action elapsed) => Elapsed = elapsed;
        public void Cancel() => Elapsed = null;
    }

    private static (Controller, Fake) App(bool scanned = true)
    {
        var fake = new Fake();
        var rules = TestData.Filters;
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => rules);
        if (scanned) app.Handle(TriggerAction.Scan, default);
        fake.Captures = 0;
        fake.Log.Clear();
        return (app, fake);
    }

    private static (Controller, Fake) Fresh(bool both, PixelImage? screen = null)
    {
        var (fake, rules) = (new Fake { Screen = screen }, TestData.Filters);
        return (new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125),
            new Settings { ScanWithFirstItem = both }, () => rules), fake);
    }

    [PictureFact]
    public void TheFirstClickOnATabScansAndColoursTheItem()
    {
        var (app, fake) = Fresh(true, TestData.Image("2.png")); // popup open, as it is in play
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(3, 2));
        app.ClipboardChanged();
        Assert.Equal((1, 1, 1), (fake.Captures, fake.Copies, fake.Reads));
        Assert.Equal(new Rectangle(2, 0, 2, 3), Assert.Single(app.Tags).Cells);

        app.Handle(TriggerAction.Tag, CellCentre(0, 7));
        app.ClipboardChanged();
        Assert.Equal((1, 2, 2), (fake.Captures, fake.Copies, fake.Reads)); // later presses never read the screen
    }

    private static string Text(string itemClass, string name) =>
        $"Item Class: {itemClass}\nRarity: Rare\nTest Item\n{name}\n--------\nItem Level: 75\n--------\n+10 to maximum Life\n";

    [PictureFact]
    public void AnItemHiddenInTheFirstPictureIsLookedAtAgain()
    {
        var (app, fake) = Fresh(true, TestData.Image("2.png")); // its popup hides the quiver
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(3, 2));
        app.ClipboardChanged();

        // Now pointing at the quiver, near its corner, with our own label still on the screen.
        using var screen = new Bitmap(TestData.PathOf("3.png"));
        using (var overlay = OverlayRenderer.Render(fake.Shown!))
        using (var g = Graphics.FromImage(screen))
            g.DrawImage(overlay, new Rectangle(Point.Empty, screen.Size));
        fake.Screen = PixelImage.FromBitmap(screen);
        fake.Log.Clear();
        fake.Clipboard = Text("Quivers", "Volant Quiver");
        app.Handle(TriggerAction.Tag, CellCentre(5, 2));
        app.ClipboardChanged();
        Assert.Equal((2, 2, 2), (fake.Captures, fake.Copies, fake.Reads));
        Assert.DoesNotContain("remove", fake.Log); // no blink
        Assert.Equal([new Rectangle(2, 0, 2, 3), new Rectangle(4, 0, 2, 3)], app.Tags.Select(t => t.Cells));
    }

    [PictureFact]
    public void TextFromAnotherItemIsRefused()
    {
        var (app, fake) = App();
        fake.Clipboard = Text("Daggers", "Some Dagger"); // 1x3, but the cursor is on a 2x3 body armour
        app.Handle(TriggerAction.Tag, CellCentre(3, 1));
        app.ClipboardChanged();
        Assert.Empty(app.Tags);
        Assert.Contains("click it again", app.Status);
    }

    [Fact]
    public void ShiftOpensTheFiltersInsteadOfReading()
    {
        var state = new TriggerState(new Dictionary<int, TriggerAction> { [5] = TriggerAction.Tag, [119] = TriggerAction.Clear });
        Assert.Equal((true, TriggerAction.OpenFilters), state.Down(5, false, true, shift: true));
        Assert.True(state.Up(5, false));
        Assert.Equal((true, TriggerAction.Tag), state.Down(5, false, true));
        Assert.Equal((true, TriggerAction.Clear), state.Down(119, false, true, shift: true));
        Assert.Equal((false, null), new TriggerState(new Dictionary<int, TriggerAction> { [5] = TriggerAction.Tag }).Down(5, false, false, shift: true));
    }

    [PictureFact]
    public void ChangedFiltersRelabelWithoutReadingAgain()
    {
        var fake = new Fake { Clipboard = TestData.Text("fixtureA.txt") };
        var set = TestData.Filters;
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings { ScanWithFirstItem = true }, () => set);
        app.Handle(TriggerAction.Tag, CellCentre(3, 1));
        app.ClipboardChanged();
        Assert.Equal(Verdict.Disenchant, Assert.Single(app.Tags).Verdict);
        var before = (fake.Captures, fake.Copies, fake.Reads);
        set = new FilterSet { Filters = [new Filter { Action = Verdict.Market, Classes = ["Body Armours"] }] };
        app.FiltersChanged();
        Assert.Equal(Verdict.Market, Assert.Single(app.Tags).Verdict);
        Assert.Equal(before, (fake.Captures, fake.Copies, fake.Reads));
    }

    [PictureFact]
    public void StrictModeScansFirstAndCopiesOnTheNextPress()
    {
        var (app, fake) = Fresh(false);
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        Assert.Equal((1, 0), (fake.Captures, fake.Copies));
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        Assert.Equal((1, 1), (fake.Captures, fake.Copies));
    }

    [PictureFact]
    public void AFirstClickOnTheGroundOnlyScans()
    {
        var (app, fake) = Fresh(true);
        app.Handle(TriggerAction.Tag, new Point(1000, 500));
        Assert.Equal((1, 0, false), (fake.Captures, fake.Copies, app.Pending));
    }

    [Fact]
    public void WithNoGridOnScreenNothingIsColoured()
    {
        var (app, fake) = Fresh(true, PixelImage.FromBitmap(new Bitmap(2000, 1125)));
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Equal((0, false, 0), (app.Tags.Count, app.Pending, fake.Reads));
    }

    [PictureTheory]
    [InlineData(346, 150)]  // stash tab
    [InlineData(655, 71)]   // close button
    [InlineData(1000, 500)] // game world
    public void OrdinaryClicksNeverReadAnything(int x, int y)
    {
        var (app, fake) = App();
        app.Clicked(new Point(x, y));
        fake.Elapsed?.Invoke();
        Assert.Equal((0, 0, 0), (fake.Captures, fake.Reads, fake.Copies));
    }

    [PictureFact]
    public void ClickingALabelledItemDropsOnlyItsLabelAndReadsNothing()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Single(app.Tags);
        var (reads, captures, copies) = (fake.Reads, fake.Captures, fake.Copies);
        app.Clicked(new Point(1000, 500)); // not on it
        Assert.Single(app.Tags);
        app.Clicked(CellCentre(app.Tags[0].Cells.Right - 1, app.Tags[0].Cells.Bottom - 1));
        Assert.Empty(app.Tags);
        Assert.Equal((reads, captures, copies), (fake.Reads, fake.Captures, fake.Copies));
    }

    [PictureFact]
    public void APriceGoesOnTheLabelItWasFoundForAndReadsNothing()
    {
        var (app, fake) = App();
        Tag? made = null;
        app.Labelled += tag => made = tag;
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        var (reads, captures, copies) = (fake.Reads, fake.Captures, fake.Copies);
        app.SetPrice(made!.Item, "5 ex");
        Assert.Equal(("5 ex", Verdict.Disenchant), (fake.Shown!.Tags.Single().Price, app.Tags[0].Verdict));
        if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder)
            using (var picture = OverlayRenderer.Render(fake.Shown)) picture.Save(Path.Combine(folder, "price.png"));
        app.SetPrice(made.Item, "9 ex", Worth.Market);
        app.FiltersChanged(); // worth selling whatever the filters say
        Assert.Equal(Verdict.Market, app.Tags[0].Verdict);
        app.SetPrice(made.Item, "1 regal", Worth.Little);
        Assert.Equal(Verdict.Disenchant, app.Tags[0].Verdict);
        app.Clicked(CellCentre(app.Tags[0].Cells.X, app.Tags[0].Cells.Y));
        Assert.False(app.Shows(made.Item));
        app.SetPrice(made.Item, "6 ex"); // gone: nothing to put it on
        Assert.Empty(app.Tags);
        Assert.Equal((reads, captures, copies), (fake.Reads, fake.Captures, fake.Copies));
    }

    private sealed class Site(Func<string?, SiteReply> answer) : ITradeSite
    {
        public int Sent;
        public Task<SiteReply> Send(string url, string? json) { Sent++; return Task.FromResult(answer(json)); }
    }

    private static (Controller App, Fake Fake, Site Site) Priced(string price, TradeOptions options)
    {
        var id = new string('a', 64);
        var site = new Site(json => new SiteReply(200, json != null ? $$"""{"id":"x","result":["{{id}}"],"total":1}"""
            : "{\"result\":[{\"listing\":{\"price\":{" + price + "}},\"item\":{\"name\":\"n\"}}]}", _ => null));
        var (app, fake) = App();
        LabelPrices.Start(app, new TradeSearch(site, () => DateTime.UtcNow, Task.Delay), () => TestData.Filters, options);
        return (app, fake, site);
    }

    [PictureTheory]
    [InlineData("\"amount\":3,\"currency\":\"divine\"", "3 div", Verdict.Market)]
    [InlineData("\"amount\":1,\"currency\":\"regal\"", "1 regal", Verdict.Disenchant)]
    public void APressEndsInAPriceOnTheLabelEvenWithVersion18sSettings(string price, string shown, Verdict verdict)
    {
        var file = Path.GetTempFileName();
        File.WriteAllText(file, """{ "league": "L", "prices": "worth", "mode": "Similar" }""");
        var (app, fake, site) = Priced(price, TradeOptions.Load(file));
        File.Delete(file);
        fake.Clipboard = TestData.Text("fixtureA.txt"); // the filters say Disenchant
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        var tag = Assert.Single(fake.Shown!.Tags);
        Assert.Equal((shown, verdict, 2), (tag.Price, tag.Verdict, site.Sent));
    }

    [PictureFact]
    public void OneLowListingAmongEnoughGoodOnesShowsBothPrices()
    {
        var ids = Enumerable.Range(0, 10).Select(i => new string((char)('0' + i), 64)).ToList();
        string One(string coin) => "{\"listing\":{\"price\":{\"amount\":1,\"currency\":\"" + coin + "\"}},\"item\":{}}";
        var site = new Site(json => new SiteReply(200, json != null ? "{\"id\":\"x\",\"result\":[\"" + string.Join("\",\"", ids) + "\"]}"
            : "{\"result\":[" + One("regal") + string.Concat(Enumerable.Repeat("," + One("exalted"), 9)) + "]}", _ => null));
        var (app, fake) = App();
        LabelPrices.Start(app, new TradeSearch(site, () => DateTime.UtcNow, Task.Delay), () => TestData.Filters, new TradeOptions { MarketFrom = 1, MarketCurrency = "exalted" });
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        var tag = Assert.Single(fake.Shown!.Tags);
        Assert.Equal(("1 regal ~1 ex", Verdict.Check), (tag.Price, tag.Verdict));
        if (Environment.GetEnvironmentVariable("STASHTAGGER_PICTURES") is { } folder)
            using (var picture = OverlayRenderer.Render(fake.Shown)) picture.Save(Path.Combine(folder, "both.png"));
    }

    [PictureFact]
    public void ARefusedItemGetsAFreshPictureOnTheNextPress()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureB.txt").Replace("Quivers", "Body Armours").Replace("Gleaming Volant Quiver of Vanquishing", "Wrong Item");
        foreach (var cell in from c in Enumerable.Range(0, 12) from r in Enumerable.Range(0, 12) select new Point(c, r))
        {
            app.Handle(TriggerAction.Tag, CellCentre(cell.X, cell.Y));
            app.ClipboardChanged();
            if (!app.Status.Contains("doesn't fit")) continue;
            var before = fake.Captures;
            app.Handle(TriggerAction.Tag, CellCentre(cell.X, cell.Y));
            Assert.Equal(before + 1, fake.Captures);
            return;
        }
        Assert.Fail("nothing was refused");
    }

    [PictureFact]
    public void APressAfterAClickLooksAgainOnceBecauseItemsMayHaveMoved()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        var before = fake.Captures;
        app.Clicked(new Point(1000, 500)); // itself reads nothing
        Assert.Equal(before, fake.Captures);
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Equal((before + 1, 1), (fake.Captures, app.Tags.Count));
    }

    [PictureFact]
    public void StashLabelsGoWhenAPressInTheInventoryShowsTheStashClosed()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Equal(GridKind.Stash, Assert.Single(app.Tags).Grid);
        fake.Screen = TestData.Image("inventory_popup_2.png"); // only the inventory is open
        app.Clicked(new Point(1000, 500));
        app.Handle(TriggerAction.Tag, new Point(1352, 752));
        Assert.Empty(app.Tags);
        Assert.Null(fake.Shown?.Tags.FirstOrDefault());
    }

    [PictureFact]
    public void LabelsHideAtTheMarketAndReturnWithTheirPrices()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        var (reads, captures, copies) = (fake.Reads, fake.Captures, fake.Copies);

        app.Clicked(CellCentre(2, 0), true);
        Assert.Null(fake.Shown);
        app.SetPrice(app.Tags[0].Item, "5 ex"); // arrives while it is open
        app.Clicked(new Point(346, 150)); // would be a stash tab
        app.Clicked(CellCentre(2, 0));
        app.Closing(Keys.Space); // typing a search
        app.Closing(Keys.Left);
        Assert.Null(fake.Shown);

        app.Closing(Keys.Escape);
        Assert.Equal("5 ex", Assert.Single(fake.Shown!.Tags).Price);
        Assert.Equal((reads, captures, copies), (fake.Reads, fake.Captures, fake.Copies));
        app.Closing(Keys.Escape); // now it closes the stash
        Assert.Empty(app.Tags);
    }

    [PictureFact]
    public void ASidePressBringsLabelsBackIfTheMarketWasClosedAnotherWay()
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        app.Clicked(CellCentre(2, 0), true);
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Single(fake.Shown!.Tags);
    }

    [PictureFact]
    public void AnItemThatCannotBeLookedUpSaysSoAndIsNotSearched()
    {
        var (app, fake, site) = Priced("", new TradeOptions());
        fake.Clipboard = "Item Class: Body Armours\nRarity: Rare\nDeath Mantle\n--------\nItem Level: 75\n--------\nUnidentified\n";
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Equal(("unid", 0), (Assert.Single(fake.Shown!.Tags).Price, site.Sent));
    }

    [Fact]
    public void CtrlPressLooksTheItemUpWithOneCopyAndNoScreenRead()
    {
        Assert.Equal((true, TriggerAction.LookUp), State().Down(Tag, false, true, ctrl: true));
        Assert.Equal((true, TriggerAction.Scan), State().Down(Scan, false, true, ctrl: true));
        var (app, fake) = App(false);
        ParsedItem? found = null;
        app.LookedUp += item => found = item;
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.LookUp, CellCentre(2, 0));
        app.Handle(TriggerAction.LookUp, CellCentre(2, 0)); // still waiting: ignored
        app.ClipboardChanged();
        app.ClipboardChanged();
        Assert.Equal("Viper Sanctuary", found?.Name);
        Assert.Equal((1, 1, 0, 0), (fake.Copies, fake.Reads, fake.Captures, app.Tags.Count));

        found = null;
        app.Handle(TriggerAction.LookUp, CellCentre(2, 0));
        fake.Elapsed!.Invoke();
        app.ClipboardChanged(); // too late: someone else's copy
        Assert.Null(found);
        Assert.False(app.Pending);
    }

    [PictureFact]
    public void AfterATabClickTheNextPressScans()
    {
        var (app, fake) = App();
        app.Clicked(new Point(346, 150));
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        Assert.Equal((1, 1), (fake.Captures, fake.Copies));
    }

    private static Point CellCentre(int col, int row)
    {
        var grid = Geometry.Default(GridKind.Stash, new Size(2000, 1125));
        return Point.Round(new PointF((float)(grid.X + (col + .5) * grid.Pitch), (float)(grid.Y + (row + .5) * grid.Pitch)));
    }

    [PictureFact]
    public void ScanReadsTheScreenOnceAfterRemovingTheOverlay()
    {
        var (app, fake) = App();
        app.Handle(TriggerAction.Scan, default);
        Assert.Equal((1, 0, 0), (fake.Captures, fake.Reads, fake.Copies));
        Assert.Equal(["remove", "capture"], fake.Log);
    }

    [PictureFact]
    public void OneTagPressIsOneCopyAndOneRead()
    {
        var (app, fake) = App();
        app.ClipboardChanged(); // nothing pending: not read
        Assert.Equal(0, fake.Reads);

        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.Handle(TriggerAction.Tag, CellCentre(4, 0)); // dropped while pending
        app.Handle(TriggerAction.Scan, default);
        Assert.Equal((0, 0, 1), (fake.Captures, fake.Reads, fake.Copies));

        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.ClipboardChanged();
        app.ClipboardChanged();
        Assert.Equal(1, fake.Reads);
        Assert.Equal(Verdict.Disenchant, Assert.Single(app.Tags).Verdict);
    }

    [PictureFact]
    public void TagAfterScanTakesTheFootprintAndSlotColour()
    {
        var (app, fake) = App();
        app.Handle(TriggerAction.Scan, default);
        app.Handle(TriggerAction.Tag, CellCentre(5, 2));
        fake.Clipboard = TestData.Text("fixtureB.txt");
        app.ClipboardChanged();
        var tag = Assert.Single(app.Tags);
        Assert.Equal(new Rectangle(4, 0, 2, 3), tag.Cells);
        Assert.True(tag.Red);

        app.Handle(TriggerAction.Tag, CellCentre(4, 0)); // again: replaced
        app.ClipboardChanged();
        Assert.Single(app.Tags);

        app.Handle(TriggerAction.Tag, CellCentre(4, 0));
        fake.Elapsed!(); // nothing copied: the tag there goes, without a read
        Assert.Empty(app.Tags);
        Assert.Equal(2, fake.Reads);
        app.ClipboardChanged(); // late notification
        Assert.Equal(2, fake.Reads);
    }

    [PictureFact]
    public void OutsideTheGridsNothingIsCopiedAndClearClears()
    {
        var (app, fake) = App();
        app.Handle(TriggerAction.Tag, new Point(1000, 500));
        Assert.Equal((0, false), (fake.Copies, app.Pending));
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.ClipboardChanged();
        app.Handle(TriggerAction.Clear, default);
        Assert.Empty(app.Tags);
    }

    [PictureTheory]
    [InlineData(1000, 500, 1)] // between the panels: scan
    [InlineData(690, 500, 0)]  // just past the stash edge: ignored
    public void TagButtonAwayFromItemsScansWithOneReadAndNoCopy(int x, int y, int captures)
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        app.Handle(TriggerAction.Tag, new Point(x, y));
        Assert.Equal((captures, 1, 1), (fake.Captures, fake.Reads, fake.Copies));
        Assert.Equal(1 - captures, app.Tags.Count);
    }

    [PictureTheory]
    [InlineData(346, 150, 0)]   // sub-tab "2"
    [InlineData(655, 71, 0)]    // stash close button
    [InlineData(1965, 71, 0)]   // inventory close button
    [InlineData(1000, 500, 1)]  // the game world
    [InlineData(1653, 170, 1)]  // equipped helmet
    [InlineData(180, 250, 0)]   // the labelled item itself
    public void OnlyClicksOnTabsCloseButtonsAndTheItemClearTheTag(int x, int y, int left)
    {
        var (app, fake) = App();
        fake.Clipboard = TestData.Text("fixtureA.txt");
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.ClipboardChanged();
        Assert.Single(app.Tags);
        app.Clicked(new Point(x, y));
        Assert.Equal(left, app.Tags.Count);
    }

    [PictureFact]
    public void DismissDropsAPendingTagWithoutReading()
    {
        var (app, fake) = App();
        app.Handle(TriggerAction.Tag, CellCentre(2, 0));
        app.Dismiss();
        app.ClipboardChanged();
        Assert.Empty(app.Tags);
        Assert.Equal(0, fake.Reads);
    }

    [Fact]
    public void CopyChordLeavesHeldModifiersAlone()
    {
        var plain = CopyChord.Build("Ctrl+Alt+C", _ => false);
        Assert.Equal(6, plain.Count);
        Assert.All(plain.GroupBy(s => s.Key), g => Assert.Equal([true, false], g.Select(s => s.Down)));

        var held = CopyChord.Build("Ctrl+Alt+C", k => k is Keys.ControlKey or Keys.ShiftKey);
        Assert.DoesNotContain(held, s => s.Key == Keys.ControlKey);
        Assert.Equal(new KeyStroke(Keys.ShiftKey, false), held[0]);
        Assert.DoesNotContain(held, s => s.Key == Keys.ShiftKey && s.Down);
    }

    [Fact]
    public void ShippedSettingsParse()
    {
        var s = Settings.Parse(TestData.Text("settings.json"));
        Assert.Equal((int)Keys.XButton1, InputCodes.Parse(s.TagKey));
        Assert.Equal((int)Keys.F9, InputCodes.Parse(s.ToggleQuadKey));
    }
}
