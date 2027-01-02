namespace StashTagger.Tests;

public class KeyHintTests
{
    private static string Text(HintKind kind) => string.Join("; ", KeyHints.For(kind, "XButton1", "F8").Select(h => $"{string.Join("+", h.Keys)} {h.Text}"));

    [Fact]
    public void EachKindShowsTheKeysThatDoSomethingThere()
    {
        Assert.Equal("M4 Label; Alt+M4 Label + price; Ctrl+M4 Market", Text(HintKind.Item));
        Assert.Equal("Alt+M4 Price; Ctrl+M4 Market; F8 Clear all", Text(HintKind.Labelled));
        Assert.Equal("F8 Clear all", Text(HintKind.Stash));
        Assert.Equal("F2", KeyHints.For(HintKind.Item, "F2", "F8")[0].Keys[0]); // the user's own key
    }

    [Theory]
    [InlineData(1000, 500)]
    [InlineData(10, 500)] // no room on the left
    [InlineData(1000, 1120)] // nor below
    [InlineData(10, 1120)]
    [InlineData(1999, 0)]
    public void StaysOnTheScreenAndOffTheMouse(int x, int y)
    {
        var box = new Rectangle(KeyHints.Place(new Size(180, 80), new Point(x, y), new Size(2000, 1125), 1), new Size(180, 80));
        Assert.True(new Rectangle(0, 0, 2000, 1125).Contains(box), box.ToString());
        Assert.False(box.Contains(x, y));
        if (x >= 1000) Assert.True(box.Right < x);
    }

    [PictureFact]
    public void OnlyOverWhatIsKnownAndNothingIsRead()
    {
        var fake = new StashTabTests.Fake { Screen = TestData.Image("1.png") };
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings(), () => TestData.Plain);
        var scan = ScanAnalyzer.Scan(fake.Screen).Single(s => s.Grid.Kind == GridKind.Stash);
        Point Middle(Point c) { var r = scan.Grid.CellRect(c.X, c.Y); return new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)); }
        var cells = (from c in Enumerable.Range(0, 12) from r in Enumerable.Range(0, 12) select new Point(c, r)).ToList();
        var item = Middle(cells.First(c => scan.Cells[c.X, c.Y] is not (CellClass.Empty or CellClass.Hidden)));
        var empty = Middle(cells.First(c => scan.Cells[c.X, c.Y] == CellClass.Empty));

        Assert.Null(app.Under(item)); // nothing has been read yet
        app.Handle(TriggerAction.Scan, default);
        var (captures, copies) = (fake.Captures, fake.Copies);
        Assert.Equal(HintKind.Item, app.Under(item));
        Assert.Null(app.Under(empty));
        Assert.Null(app.Under(new Point(1000, 500))); // the world between the panels
        Assert.Equal((captures, copies), (fake.Captures, fake.Copies));

        app.Handle(TriggerAction.Tag, item);
        fake.Text = TestData.Text("fixtureA.txt").Replace("Body Armours", "Some New Thing");
        app.ClipboardChanged();
        app.Dismiss(); // closed
        Assert.Null(app.Under(item));
    }

    [PictureFact]
    public void ALabelledItemSaysSoAndTheGamesMarketHidesIt()
    {
        var fake = new StashTabTests.Fake { Screen = TestData.Image("merchant.png") };
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings(), () => TestData.Plain);
        app.Handle(TriggerAction.Scan, default);
        var mace = new Point(290, 520);
        app.Handle(TriggerAction.Tag, mace);
        fake.Text = TestData.Text("fixtureA.txt").Replace("Body Armours", "Sceptres");
        app.ClipboardChanged();
        Assert.Single(app.Tags);
        Assert.Equal(HintKind.Labelled, app.Under(mace));
        app.Clicked(mace, true);
        Assert.Null(app.Under(mace));
    }

    [Fact]
    public void Draw()
    {
        foreach (var scale in new[] { 0.6f, 1, 1.28f, 2 })
            foreach (var kind in Enum.GetValues<HintKind>())
            {
                using var b = KeyHints.Render(KeyHints.For(kind, "XButton1", "F8"), scale);
                Assert.InRange(b.Width, 20, (int)(260 * scale) + 20);
                Assert.Equal(185, b.GetPixel(0, 0).A);
                if (Environment.GetEnvironmentVariable("HINTS") is { } folder && scale == 1.28f) b.Save(Path.Combine(folder, kind + ".png"));
            }
    }
}
