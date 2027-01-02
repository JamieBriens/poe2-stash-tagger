namespace StashTagger.Tests;

/// <summary>Grids that are neither stash nor inventory: ritual, expedition, merchants.</summary>
public class WindowTests
{
    private static readonly Size Screen = new(2000, 1125);

    /// <summary>A plain window: a noisy background with a grid of slots on it, some with an item in them.</summary>
    internal static PixelImage Draw(double x, double y, int cols, int rows, double pitch, params Rectangle[] items)
    {
        var random = new Random(5);
        var pixels = new int[Screen.Width * Screen.Height];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = Rgb(60 + random.Next(3), 52 + random.Next(3), 45 + random.Next(3));
        void Set(int px, int py, int colour)
        {
            if (px >= 0 && py >= 0 && px < Screen.Width && py < Screen.Height) pixels[py * Screen.Width + px] = colour;
        }
        for (var py = (int)y; py <= (int)(y + rows * pitch); py++)
            for (var px = (int)x; px <= (int)(x + cols * pitch); px++) Set(px, py, Rgb(6, 6, 6));
        foreach (var r in items)
            for (var py = (int)(y + r.Top * pitch); py < (int)(y + r.Bottom * pitch); py++)
                for (var px = (int)(x + r.Left * pitch); px < (int)(x + r.Right * pitch); px++) Set(px, py, Rgb(3, 3, 28));
        for (var k = 0; k <= cols; k++)
            for (var py = (int)y; py <= (int)(y + rows * pitch); py++) Set((int)Math.Round(x + k * pitch), py, Rgb(36, 34, 30));
        for (var k = 0; k <= rows; k++)
            for (var px = (int)x; px <= (int)(x + cols * pitch); px++) Set(px, (int)Math.Round(y + k * pitch), Rgb(36, 34, 30));
        return new PixelImage(Screen.Width, Screen.Height, pixels);
    }

    private static int Rgb(int r, int g, int b) => 255 << 24 | r << 16 | g << 8 | b;

    [Theory]
    [InlineData(300, 250, 12, 10, 54.68)]
    [InlineData(703.4, 190.2, 5, 4, 54.68)]
    [InlineData(640, 420, 3, 3, 54.68)]
    public void AGridOfAnySizeIsFoundFromAnySlot(double x, double y, int cols, int rows, double pitch)
    {
        var image = Draw(x, y, cols, rows, pitch, new Rectangle(0, 0, 2, 2), new Rectangle(2, 0, 1, 3));
        foreach (var (c, r) in new[] { (0, 0), (cols - 1, rows - 1), (cols / 2, rows / 2) })
        {
            var at = new Point((int)(x + (c + 0.4) * pitch), (int)(y + (r + 0.6) * pitch));
            var grid = Assert.Single(GridDetector.Detect(image, null, at), g => g.Detected && g.CellAt(at) != null);
            if (grid.Kind != GridKind.Window) continue; // near enough a whole stash tab: just as good
            Assert.Equal(new Size(cols, rows), grid.Slots);
            Assert.Equal(x, grid.X, 2.0);
            Assert.Equal(y, grid.Y, 2.0);
        }
    }

    [Fact]
    public void NothingIsFoundWhereThereIsNoGrid()
    {
        var image = Draw(300, 250, 6, 6, 54.68);
        Assert.DoesNotContain(GridDetector.Detect(image, null, new Point(1500, 300)), g => g.Kind == GridKind.Window);
    }

    /// <summary>
    /// The world and item popups have lines too. Finding a grid there by mistake does no harm, as a label needs an
    /// item to be copied, but it would get in the way of clicking off the items to look again.
    /// </summary>
    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("2.png")]
    [InlineData("3.png")]
    [InlineData("6.png")]
    [InlineData("10.png")]
    public void TheRestOfTheScreenIsNoGrid(string file)
    {
        var image = TestData.Image(file);
        var points = from x in Enumerable.Range(0, 11) from y in Enumerable.Range(0, 12) select new Point(700 + x * 60, 20 + y * 60);
        var found = GridDetector.Windows(image, GridDetector.Detect(image), points).Select(g => $"{g.Slots} at {g.X:0},{g.Y:0} {g.Confidence:0.00}").ToList();
        Assert.True(found.Count <= 6, string.Join("\n", found));
    }

    /// <summary>Part of a real stash tab, put somewhere else on the screen like a league window.</summary>
    [PictureTheory]
    [InlineData("1.png", 0, 0, 7, 5)]
    [InlineData("1.png", 4, 3, 8, 9)]
    [InlineData("2.png", 2, 2, 6, 6)]
    public void RealSlotsAreFoundAnywhere(string file, int col, int row, int cols, int rows)
    {
        var from = TestData.Image(file);
        var stash = ScanAnalyzer.Scan(from).Single(s => s.Grid.Kind == GridKind.Stash);
        var area = stash.Grid.CellRect(col, row, cols, rows);
        var (dx, dy) = (760 - (int)area.X, 200 - (int)area.Y);
        var pixels = from.Pixels.ToArray();
        for (var y = (int)area.Top; y <= (int)area.Bottom; y++)
            for (var x = (int)area.Left; x <= (int)area.Right; x++) pixels[(y + dy) * from.Width + x + dx] = from.Pixels[y * from.Width + x];
        var image = new PixelImage(from.Width, from.Height, pixels);
        var others = GridDetector.Detect(image);
        var wrong = new List<string>();
        Parallel.For(0, cols * rows, n =>
        {
            var (c, r) = (n % cols, n / cols);
            var at = new Point((int)(area.X + dx + (c + 0.5) * stash.Grid.Pitch), (int)(area.Y + dy + (r + 0.5) * stash.Grid.Pitch));
            var found = GridDetector.Windows(image, others, [at]).SingleOrDefault();
            var rect = found?.CellAt(at) is { } cell ? found.CellRect(cell.X, cell.Y) : default;
            var good = Math.Abs(area.X + dx + c * stash.Grid.Pitch - rect.X) < 2 && Math.Abs(area.Y + dy + r * stash.Grid.Pitch - rect.Y) < 2;
            if (!good) lock (wrong) wrong.Add($"{c},{r} {found?.Confidence:0.00} {found?.Slots} {rect.X:0},{rect.Y:0}");
        });
        Assert.True(wrong.Count <= cols * rows / 20, string.Join("\n", wrong.Order()));
    }

    private const string Junk = "Item Class: Helmets\nRarity: Rare\nDoom Veil\nBase\n--------\nItem Level: 70\n--------\n+9 to Strength\n+12 to maximum Mana\n5% increased Light Radius\n+20 to Accuracy Rating\n";
    private static readonly string Good = Junk.Replace("Doom Veil", "Good Veil").Replace("+9 to Strength", "+44% to Fire Resistance").Replace("+12 to maximum Mana", "+43% to Cold Resistance");

    private static (Controller App, StashTabTests.Fake Fake, Func<int, int, Point> At) Ritual(bool both)
    {
        var fake = new StashTabTests.Fake { Screen = Draw(760, 200, 7, 6, 54.68, new Rectangle(1, 1, 2, 2), new Rectangle(4, 2, 2, 2)) };
        return (new Controller(fake, fake, fake, fake, fake, () => Screen, new Settings { ScanWithFirstItem = both }, () => TestData.Filters), fake,
            (c, r) => new Point((int)(760 + (c + 0.5) * 54.68), (int)(200 + (r + 0.5) * 54.68)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ItemsInAWindowGetLabelsOnTheirOwnSlots(bool both)
    {
        var (app, fake, at) = Ritual(both);
        void Press(int c, int r, string text)
        {
            fake.Text = text;
            app.Handle(TriggerAction.Tag, at(c, r));
            app.ClipboardChanged();
        }
        if (!both)
        {
            app.Handle(TriggerAction.Tag, at(1, 1));
            Assert.Equal((1, 0), (fake.Captures, fake.Copies)); // strictly one read per press
        }
        Press(1, 1, Junk);
        Press(4, 2, Good);
        Assert.Equal(["Skip", "Check"], fake.Shown!.Tags.Select(t => t.Word));
        Assert.Equal(new[] { 2, 2 }, app.Tags.Select(t => t.Cells.Width));
        Assert.Equal(760 + 54.68, fake.Shown.Tags[0].Area.X, 2.0);
        Assert.Equal(200 + 54.68 * 2, fake.Shown.Tags[1].Area.Y, 2.0);

        app.Clicked(at(1, 1)); // bought
        Assert.Single(app.Tags);
        app.Clicked(new Point(1000, 900)); // rerolled
        Assert.Empty(app.Tags);
        Press(4, 2, Good);
        if (!both) Press(4, 2, Good); // the first press was the picture again
        Assert.Single(app.Tags);
        app.Closing(Keys.Escape);
        Assert.Empty(app.Tags);
    }

    [Fact]
    public void AWindowThatIsntThereIsLookedForAgain()
    {
        var (app, fake, at) = Ritual(false);
        app.Handle(TriggerAction.Tag, at(6, 5));
        app.Handle(TriggerAction.Tag, at(6, 5));
        fake.Elapsed!(); // nothing was copied
        app.Handle(TriggerAction.Tag, at(6, 5));
        Assert.Equal((2, 1), (fake.Captures, fake.Copies));
    }
}
