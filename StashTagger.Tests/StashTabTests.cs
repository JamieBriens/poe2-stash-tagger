namespace StashTagger.Tests;

public class StashTabTests
{
    private static ParsedItem Item(string itemClass, string name) =>
        ItemParser.Parse($"Item Class: {itemClass}\nRarity: Currency\n{name}\n--------\nStack Size: 3/20\n")!;

    [Theory]
    [InlineData("Stackable Currency", "Exalted Orb", "Currency")]
    [InlineData("Stackable Currency", "Greater Essence of Flames", "Essences")]
    [InlineData("Omen", "Omen of Whittling", "Ritual")]
    [InlineData("Stackable Currency", "Esh's Catalyst", "Breach")]
    [InlineData("Stackable Currency", "Distilled Ire", "Delirium")]
    [InlineData("Stackable Currency", "Sun Artifact", "Expedition")]
    [InlineData("Augment", "Iron Rune", "Runes and soul cores")]
    [InlineData("Rings", "Ruby Ring", null)]
    public void KindsAreToldApart(string itemClass, string name, string? kind)
    {
        var item = Item(itemClass, name);
        if (kind == null) item.Rarity = "Normal";
        Assert.Equal(kind, StashTabs.KindOf(item));
        if (kind != null) Assert.Contains(kind, StashTabs.Kinds);
    }

    /// <summary>An inventory with a round icon in some slots, each colour its own kind of orb.</summary>
    private static PixelImage Inventory(params (int Col, int Row, Color Colour)[] icons)
    {
        var grid = Geometry.Default(GridKind.Inventory, new Size(2000, 1125));
        var image = WindowTests.Draw(grid.X, grid.Y, 12, 5, grid.Pitch, icons.Select(i => new Rectangle(i.Col, i.Row, 1, 1)).ToArray());
        foreach (var (col, row, colour) in icons)
        {
            var cell = grid.CellRect(col, row);
            for (var y = -20; y <= 20; y++)
                for (var x = -20; x <= 20; x++)
                    if (x * x + y * y < 400)
                    {
                        var shade = 1 - (x + y + 40) / 160.0;
                        image.Pixels[((int)(cell.Y + cell.Height / 2) + y) * 2000 + (int)(cell.X + cell.Width / 2) + x] =
                            Color.FromArgb((int)(colour.R * shade), (int)(colour.G * shade), (int)(colour.B * shade)).ToArgb();
                    }
        }
        return image;
    }

    internal sealed class Fake : IScreenSource, IClipboardSource, ICopySender, IOverlayView, IOneShot
    {
        public PixelImage? Screen;
        public string? Text;
        public int Copies, Captures;
        public PixelImage? Capture() { Captures++; return Screen; }
        public string? ReadText() => Text;
        public void SendCopy() => Copies++;
        public void Remove() { }
        public Scene? Shown;
        public Action? Elapsed;
        public void Show(Scene? scene) => Shown = scene;
        public void Start(int milliseconds, Action elapsed) => Elapsed = elapsed;
        public void Cancel() { }
    }

    private static Point At(int col, int row)
    {
        var c = Geometry.Default(GridKind.Inventory, new Size(2000, 1125)).CellRect(col, row);
        return new Point((int)(c.X + c.Width / 2), (int)(c.Y + c.Height / 2));
    }

    [Fact]
    public void ReadOnceThenKnownInEveryPicture()
    {
        Color gold = Color.Gold, teal = Color.Teal;
        var fake = new Fake { Screen = Inventory((0, 0, gold), (4, 2, gold), (7, 1, teal)) };
        string? kept = null;
        var on = true;
        Controller App() => new(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings(), () => TestData.Filters,
            null, new IconMemory(kept, t => kept = t), _ => on);
        var app = App();
        app.Handle(TriggerAction.Tag, At(0, 0)); // the picture
        Assert.Empty(app.Tags);
        app.Handle(TriggerAction.Tag, At(0, 0)); // the item
        fake.Text = "Item Class: Stackable Currency\nRarity: Currency\nExalted Orb\n--------\nStack Size: 3/20\n";
        app.ClipboardChanged();
        Assert.Equal([new(0, 0), new(4, 2)], app.Tags.Select(t => t.Cells.Location).OrderBy(p => p.X));
        Assert.All(app.Tags, t => Assert.Equal(Verdict.Stash, t.Verdict));

        // Another day, other slots: one press, one picture, nothing copied.
        fake.Screen = Inventory((2, 3, gold), (7, 1, teal), (9, 4, gold));
        (fake.Copies, fake.Captures) = (0, 0);
        app = App();
        app.Handle(TriggerAction.Tag, At(11, 0));
        Assert.Equal([new(2, 3), new(9, 4)], app.Tags.Select(t => t.Cells.Location).OrderBy(p => p.X));
        Assert.Equal((0, 1), (fake.Copies, fake.Captures));

        on = false;
        app = App();
        app.Handle(TriggerAction.Tag, At(11, 0));
        Assert.Empty(app.Tags);
    }

    /// <summary>The same slot in two pictures has to look the same, and two different items mustn't.</summary>
    [PictureFact]
    public void RealIconsAreToldApart()
    {
        List<(Point Cell, byte[] Print)> Prints(string file)
        {
            var image = TestData.Image(file);
            var scan = ScanAnalyzer.Scan(image).Single(s => s.Grid.Kind == GridKind.Stash);
            return TestData.Truth.Where(i => i.W == 1 && i.H == 1 && scan.Cells[i.Col, i.Row] == CellClass.Normal)
                .Select(i => (new Point(i.Col, i.Row), IconPrint.Take(image, scan.Grid.CellRect(i.Col, i.Row)))).ToList();
        }
        var (one, two) = (Prints("1.png"), Prints("2.png"));
        Assert.NotEmpty(one);
        foreach (var a in one)
            foreach (var b in two)
            {
                var apart = IconPrint.Difference(a.Print, b.Print);
                // Measured: the same slot 0.01 to 0.15, and these two are the same jewel; anything else 0.57 or more.
                if (a.Cell == b.Cell || a.Cell is { X: 0 or 1, Y: 10 } && b.Cell is { X: 0 or 1, Y: 10 }) Assert.InRange(apart, 0, 0.16);
                else Assert.InRange(apart, 0.4, 2);
            }
    }

    private static Controller App(Fake fake, Func<string, bool> hasTab) =>
        new(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings(), () => TestData.Filters, null, new IconMemory(), hasTab);

    private static void Number(PixelImage image, int col, int row, string number)
    {
        var cell = Geometry.Default(GridKind.Inventory, new Size(2000, 1125)).CellRect(col, row);
        using var drawn = new Bitmap(50, 30);
        using (var g = Graphics.FromImage(drawn))
        using (var font = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(number, font, Brushes.White, 0, 0, StringFormat.GenericTypographic);
        }
        var lit = (from x in Enumerable.Range(0, 50) from y in Enumerable.Range(0, 30) where drawn.GetPixel(x, y).G > 60 select new Point(x, y)).ToList();
        foreach (var p in lit)
            image.Pixels[((int)Math.Round(cell.Y) + 5 + p.Y - lit.Min(q => q.Y)) * 2000 + (int)Math.Round(cell.X) + 6 + p.X - lit.Min(q => q.X)] = drawn.GetPixel(p.X, p.Y).ToArgb();
    }

    [Fact]
    public void TheInventoryKeyLabelsEveryStackWithoutReadingAny()
    {
        var image = Inventory([.. Enumerable.Range(0, 10).Select(i => (i, 1, Color.FromArgb(200, 20 * i, 250 - 20 * i))), (3, 3, Color.Gold)]);
        for (var i = 0; i < 10; i++) Number(image, i, 1, i == 0 ? "10" : $"{i}{i}".Substring(i % 2));
        var fake = new Fake { Screen = image };
        var app = App(fake, _ => true);
        app.InventoryKey();
        Assert.Equal(Enumerable.Range(0, 10), app.Tags.Select(t => t.Cells.X).Order()); // not the one without a number
        Assert.All(app.Tags, t => Assert.Equal(1, t.Cells.Y));
        Assert.Equal((1, 0), (fake.Captures, fake.Copies));

        app.InventoryKey(); // a letter in the chat: all as it was
        Assert.Equal(10, app.Tags.Count);
        fake.Screen = PixelImage.FromBitmap(new Bitmap(2000, 1125)); // and this closed it
        app.InventoryKey();
        Assert.Empty(app.Tags);
        Assert.Null(fake.Shown);
    }

    [Fact]
    public void AStackOfAKindWithoutATabLosesItsLabelOnceRead()
    {
        var image = Inventory((2, 1, Color.Gold), (6, 1, Color.Gold), (8, 1, Color.Teal));
        foreach (var c in new[] { 2, 6, 8 }) Number(image, c, 1, "3");
        var fake = new Fake { Screen = image, Text = "Item Class: Omen\nRarity: Currency\nOmen of Whittling\n--------\nStack Size: 3/10\n" };
        var app = App(fake, kind => kind != "Ritual");
        app.InventoryKey();
        Assert.Equal(3, app.Tags.Count);
        app.Handle(TriggerAction.Tag, At(2, 1));
        app.ClipboardChanged();
        app.Closing(Keys.Escape);
        app.InventoryKey();
        Assert.Equal(8, Assert.Single(app.Tags).Cells.X);

        var off = App(fake, _ => false);
        fake.Captures = 0;
        off.InventoryKey();
        Assert.Equal((0, 0), (off.Tags.Count, fake.Captures)); // switched off: not even a picture
    }

    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("2.png")]
    [InlineData("3.png")]
    [InlineData("1_1440.png")]
    [InlineData("inventory_popup_1.png")]
    [InlineData("inventory_popup_2.png")]
    public void OnARealPictureOnlyTheScrollHasANumberAndItStays(string file)
    {
        var image = TestData.Image(file);
        foreach (var scan in ScanAnalyzer.Scan(image))
            for (var c = 0; c < scan.Grid.Cols; c++)
                for (var r = 0; r < scan.Grid.Rows; r++)
                {
                    if (scan.Cells[c, r] is not (CellClass.Normal or CellClass.Hover)) continue;
                    var scroll = scan.Grid.Kind == GridKind.Inventory && c == 11 && (r == 3 || r == 0 && file.StartsWith("inventory"));
                    Assert.True(scroll == StackNumber.Has(image, scan.Grid.CellRect(c, r)), $"{scan.Grid.Kind} {c},{r}: {!scroll}");
                }
        var app = new Fake { Screen = image };
        var size = new Size(image.Width, image.Height);
        var controller = new Controller(app, app, app, app, app, () => size, new Settings(), () => TestData.Filters, null, new IconMemory(), _ => true);
        controller.InventoryKey();
        Assert.True(controller.Tags.Count == 0, string.Join(" ", controller.Tags.Select(t => t.Cells)));
    }

    [PictureTheory]
    [InlineData("stacks.png", 1, "0,3 0,4 1,0 2,2 2,4 3,4 4,0")]
    [InlineData("stacks.png", 1.28, "0,3 0,4 1,0 2,2 2,4 3,4 4,0")] // 2560 x 1440
    [InlineData("gems.png", 1, "0,2 4,3")] // a gem without a number, and six waystones with a red numeral
    [InlineData("gems.png", 1.28, "0,2 4,3")]
    [InlineData("stacks.png", 1, "0,3 0,4 1,0 2,2 2,4 3,4 4,0", true)] // with a window open that greys them out
    [InlineData("stacks.png", 1.28, "0,3 0,4 1,0 2,2 2,4 3,4 4,0", true)]
    [InlineData("gems.png", 1, "0,2 4,3", true)]
    [InlineData("gems.png", 1.28, "0,2 4,3", true)]
    public void GemsRunesAndOrbsAreLabelled(string file, double scale, string expected, bool grey = false)
    {
        var image = Scaled(file, scale);
        if (grey) image = Greyed(image, file == "gems.png");
        var fake = new Fake { Screen = image };
        string Labels(Func<string, bool> hasTab)
        {
            var app = new Controller(fake, fake, fake, fake, fake, () => new Size(image.Width, image.Height), new Settings(), () => TestData.Filters, null, new IconMemory(), hasTab);
            app.InventoryKey();
            return string.Join(" ", app.Tags.Select(t => $"{t.Cells.X},{t.Cells.Y}").Order(StringComparer.Ordinal));
        }
        Assert.Equal(expected, Labels(_ => true));
        if (file == "gems.png") Assert.Equal("4,3", Labels(kind => kind != "Gems")); // no tab for gems
    }

    private static PixelImage Scaled(string file, double scale)
    {
        if (scale == 1) return TestData.Image(file);
        using var large = new Bitmap(TestData.PathOf(file));
        using var scaled = new Bitmap((int)(large.Width * scale), (int)(large.Height * scale));
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(large, 0, 0, scaled.Width, scaled.Height);
        }
        return PixelImage.FromBitmap(scaled);
    }

    /// <summary>The inventory's slots as the game shows what a window won't take: grey and at 0.6 of the light. Waystones stay as they are in the Disenchant window.</summary>
    private static PixelImage Greyed(PixelImage image, bool waystones = false)
    {
        var pixels = image.Pixels.ToArray();
        var scan = ScanAnalyzer.Scan(image).First(s => s.Grid.Kind == GridKind.Inventory);
        var grid = scan.Grid;
        for (var c = 0; c < grid.Cols; c++) for (var r = 0; r < grid.Rows; r++)
        {
            if (scan.Cells[c, r] == CellClass.Hidden) continue; // a popup, or a label of ours in the screenshot: the game doesn't grey those
            var cell = Rectangle.Round(grid.CellRect(c, r));
            int red = 0, all = 0;
            for (var y = cell.Top + 3; y < cell.Bottom - 3; y++) for (var x = cell.Left + 3; x < cell.Right - 3; x++) { var q = image.Rgb(x, y); all++; if (q.R > 120 && q.R > 2 * q.G) red++; }
            if (waystones && red > all * 0.05) continue;
            for (var y = cell.Top + 3; y < cell.Bottom - 3; y++) for (var x = cell.Left + 3; x < cell.Right - 3; x++)
            {
                var q = image.Rgb(x, y);
                if (Math.Max(q.R, Math.Max(q.G, q.B)) <= 40) continue;
                var l = (int)(0.6 * (0.25 * q.R + 0.6 * q.G + 0.15 * q.B));
                pixels[y * image.Width + x] = Color.FromArgb(l, l, l).ToArgb();
            }
        }
        return new PixelImage(image.Width, image.Height, pixels);
    }

    /// <summary>The Disenchant window greys out currency and gems. Here two stacks and a gem had been missed; the rest carry labels already.</summary>
    [PictureTheory]
    [InlineData(1)]
    [InlineData(1.28)]
    public void GreyedOutStacksAndGemsAreSeen(double scale)
    {
        var image = Scaled("dimmed.png", scale);
        var scan = ScanAnalyzer.Scan(image).First(s => s.Grid.Kind == GridKind.Inventory);
        StackSign At(int c, int r) => scan.Stacks![c, r];
        Assert.Equal((StackSign.Number, StackSign.Number, StackSign.Gem), (At(0, 0), At(7, 0), At(6, 3)));
        Assert.Equal(StackSign.None, At(11, 4)); // a book
        for (var c = 1; c < 7; c++) Assert.Equal(StackSign.None, At(c, 0)); // waystones
    }

    /// <summary>A rune that glows over its whole slot, and beside it a popup that does cover slots.</summary>
    [PictureTheory]
    [InlineData(1, false)]
    [InlineData(1.28, false)]
    [InlineData(1, true)]
    public void ARuneThatFillsItsSlotIsLabelledAndThePopupIsNot(double scale, bool grey)
    {
        var image = Scaled("glow.png", scale);
        if (grey) image = Greyed(image, true);
        var app = new Fake { Screen = image };
        var controller = new Controller(app, app, app, app, app, () => new Size(image.Width, image.Height), new Settings(), () => TestData.Filters, null, new IconMemory(), _ => true);
        controller.InventoryKey();
        Assert.Equal("7,4", string.Join(" ", controller.Tags.Select(t => $"{t.Cells.X},{t.Cells.Y}")));
    }

    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("2.png")]
    [InlineData("3.png")]
    [InlineData("1_1440.png")]
    public void GreyedOutTheScrollIsStillKnownAndNoGearIsTakenForAStack(string file)
    {
        var image = Greyed(TestData.Image(file));
        var app = new Fake { Screen = image };
        var controller = new Controller(app, app, app, app, app, () => new Size(image.Width, image.Height), new Settings(), () => TestData.Filters, null, new IconMemory(), _ => true);
        controller.InventoryKey();
        Assert.True(controller.Tags.Count == 0, string.Join(" ", controller.Tags.Select(t => t.Cells)));
    }

    /// <summary>The game's own digits, drawn over every bit of art in the pictures.</summary>
    [PictureFact]
    public void ANumberIsFoundOnAnyArt()
    {
        using var digits = new Bitmap(TestData.PathOf("digits.png"));
        using var letters = new Bitmap(TestData.PathOf("numerals.png"));
        int total = 0, found = 0, gems = 0, known = 0, dim = 0, dimmed = 0;
        foreach (var file in new[] { "1.png", "inventory.png", "stacks.png" })
        {
            var image = TestData.Image(file);
            foreach (var s in ScanAnalyzer.Scan(image).Where(s => s.Grid.Pitch > 50))
                for (var c = 0; c < s.Grid.Cols; c++)
                    for (var r = 0; r < s.Grid.Rows; r++)
                    {
                        var cell = s.Grid.CellRect(c, r);
                        if (s.Cells[c, r] is not (CellClass.Normal or CellClass.Red) || StackNumber.Has(image, cell)) continue;
                        var at = cell with { X = cell.X - (int)cell.X, Y = cell.Y - (int)cell.Y };
                        foreach (var n in new[] { "0", "1", "2", "00", "000", "01", "10", "21", "202" }) // I V X II III IV VI XV XIX
                        {
                            gems++;
                            if (StackNumber.Numeral(With(image, cell, n, letters, 0.7, 51 - n.Sum(l => l == '0' ? 5 : 11), 33, gap: 2), at)) known++;
                        }
                        foreach (var n in new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "20" })
                        {
                            total++;
                            var with = With(image, cell, n, digits, 0.7, 3, 2);
                            if (StackNumber.Has(with, at)) found++;
                            var grey = new PixelImage(with.Width, with.Height, [.. with.Pixels.Select(v => { var q = Color.FromArgb(v); var l = (int)(0.6 * (0.25 * q.R + 0.6 * q.G + 0.15 * q.B)); return Color.FromArgb(l, l, l).ToArgb(); })]);
                            dim++;
                            if (StackNumber.Has(grey, at)) dimmed++;
                        }
                    }
        }
        Assert.InRange(total, 1000, int.MaxValue);
        Assert.InRange(found, total * 0.98, total);
        Assert.True(dimmed >= dim * 0.97, $"{dimmed} of {dim} greyed out");
        Assert.True(known >= gems * 0.98, $"{known} of {gems} numerals");
    }

    private static PixelImage With(PixelImage image, RectangleF cell, string number, Bitmap digits, double shadow, int x, int y, int gap = 0)
    {
        const int W = 60;
        var alpha = new double[W, W];
        foreach (var d in number)
        {
            var last = 0;
            for (var i = 0; i < 12; i++) for (var j = 0; j < 16; j++)
            {
                var a = digits.GetPixel((d - '0') * 12 + i, j).R / 255.0;
                if (x + i >= W || y + j >= W) continue;
                if (a > 0.2) last = Math.Max(last, i);
                alpha[x + i, y + j] = Math.Max(alpha[x + i, y + j], a);
            }
            x += last + 1 + gap;
        }
        var pixels = new int[W * W];
        for (var i = 0; i < W; i++) for (var j = 0; j < W; j++)
        {
            var q = image.Rgb(Math.Min(image.Width - 1, (int)cell.X + i), Math.Min(image.Height - 1, (int)cell.Y + j));
            double near = 0;
            for (var a = Math.Max(0, i - 1); a <= Math.Min(W - 1, i + 1); a++) for (var b = Math.Max(0, j - 1); b <= Math.Min(W - 1, j + 1); b++) near = Math.Max(near, alpha[a, b]);
            int Mix(int v) => (int)(v * (1 - near * shadow) * (1 - alpha[i, j]) + 252 * alpha[i, j]);
            pixels[j * W + i] = Color.FromArgb(Mix(q.R), Mix(q.G), Mix(q.B)).ToArgb();
        }
        return new PixelImage(W, W, pixels);
    }

    [PictureFact]
    public void AStackOfFourIsLabelledAndOnlyThatOne()
    {
        var fake = new Fake { Screen = TestData.Image("four.png") };
        var app = new Controller(fake, fake, fake, fake, fake, () => new Size(2000, 1125), new Settings(), () => TestData.Filters, null, new IconMemory(), _ => true);
        Assert.True(app.MayHaveOpened);
        app.InventoryKey();
        Assert.Equal(new Rectangle(0, 1, 1, 1), Assert.Single(app.Tags).Cells);
        Assert.False(app.MayHaveOpened); // further clicks take no pictures
        app.Dismiss();
        Assert.True(app.MayHaveOpened);
    }

    [Fact]
    public void TheGamesLogTellsTownsFromMaps()
    {
        var file = Path.GetTempFileName();
        try
        {
            var log = new GameLog();
            string Area(string name) => $"2027/01/02 10:22:03 6187937 2caa061b [DEBUG Client 652] Generating level 65 area \"{name}\" with seed 1\n";
            Assert.False(log.InTown(null));
            Assert.False(log.InTown(file));
            File.AppendAllText(file, Area("HideoutShoreline"));
            Assert.True(log.InTown(file));
            File.AppendAllText(file, Area("MapBirdColony"));
            Assert.False(log.InTown(file));
            File.AppendAllText(file, "2027/01/02 10:22:04 1 2 [INFO Client 652] #Someone: [DEBUG Client 652] Generating level 65 area \"HideoutShoreline\"\n"); // said in chat
            Assert.False(log.InTown(file));
            File.AppendAllText(file, Area("G_Endgame_Town")[..40]); // half written
            Assert.False(log.InTown(file));
            File.AppendAllText(file, Area("G_Endgame_Town")[40..]);
            Assert.True(log.InTown(file));
            File.WriteAllText(file, Area("G1_4")); // started afresh
            Assert.False(log.InTown(file));
        }
        finally { File.Delete(file); }
    }
}
