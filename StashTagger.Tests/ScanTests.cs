using Xunit.Abstractions;

namespace StashTagger.Tests;

public class ScanTests(ITestOutputHelper output)
{
    [Fact]
    public void AnUnknownTypeInASlotRememberedAsEmptyIsNotGuessed()
    {
        var grid = Geometry.Default(GridKind.Inventory, new Size(2000, 1125));
        var empty = new GridScan(grid, new CellClass[12, 5], new double[13, 5], new double[12, 6]);
        Assert.Null(Footprint.Choose(grid, empty, new Point(6, 1), "Some New Type", []));
        Assert.Equal(new Size(2, 2), Footprint.Choose(grid, empty, new Point(6, 1), "Boots", [])!.Value.Size);
    }

    [Fact]
    public void AnEdgeOnlyEverSeenThroughAPopupDoesNotRefuseAnItem()
    {
        var grid = Geometry.Default(GridKind.Stash, new Size(2000, 1125)) with { Detected = true };
        GridScan Picture(Func<int, int, CellClass> cell)
        {
            var cells = new CellClass[12, 12];
            for (var c = 0; c < 12; c++) for (var r = 0; r < 12; r++) cells[c, r] = cell(c, r);
            var (v, h) = (new double[13, 12], new double[12, 13]);
            for (var k = 1; k < 12; k++)
                for (var r = 0; r < 12; r++)
                    if (cells[k - 1, r] == CellClass.Hidden || cells[k, r] == CellClass.Hidden) v[k, r] = 1; // popup over it
            return new GridScan(grid, cells, v, h);
        }
        // A popup hides everything; then the armour (columns 4-5) shows; then it has a label and the staff beside it shows.
        var first = Picture((c, r) => r < 4 ? CellClass.Hidden : CellClass.Empty);
        var second = Picture((c, r) => r > 3 ? CellClass.Empty : c is 4 or 5 ? (r < 3 ? CellClass.Hover : CellClass.Empty) : CellClass.Hidden);
        var third = Picture((c, r) => r > 3 ? CellClass.Empty : c == 6 ? CellClass.Hover : c is 4 or 5 && r < 3 ? CellClass.Hidden : CellClass.Empty);
        var scan = first.Merge(second).Merge(third);
        var staff = Footprint.Choose(grid, scan, new Point(6, 1), "Staves", [new Rectangle(4, 0, 2, 3)]);
        Assert.Equal(new Rectangle(6, 0, 1, 4), staff);
        Assert.True(Footprint.Plausible(scan, staff!.Value));
    }

    // 6.png is a real quad tab without a sub-tab row. The items the overlay had already coloured in the
    // screenshot (the bows among them) were recovered by undoing its fill.
    [PictureTheory]
    [InlineData("Bows", 3, 12, 2, 4)]
    [InlineData("Bows", 3, 16, 2, 4)]
    [InlineData("Two Hand Swords", 1, 16, 2, 4)]
    [InlineData("Two Hand Swords", 1, 20, 2, 4)]
    [InlineData("Spears", 0, 20, 1, 4)]
    [InlineData("Helmets", 5, 18, 2, 2)]
    [InlineData("Bucklers", 0, 3, 2, 2)]
    [InlineData("Bucklers", 2, 3, 2, 2)]
    [InlineData("Body Armours", 7, 0, 2, 3)]
    [InlineData("Body Armours", 9, 0, 2, 3)]
    [InlineData("Body Armours", 7, 3, 2, 3)]
    public void RealQuadTab(string itemClass, int col, int row, int w, int h)
    {
        var scan = ScanAnalyzer.Scan(TestData.Image("6.png")).Single(s => s.Grid.Kind == GridKind.Quad);
        Assert.InRange(scan.Grid.Y, 131, 133);
        var wrong = new List<string>();
        for (var c = col; c < col + w; c++)
            for (var r = row; r < row + h; r++)
                if (Footprint.Choose(scan.Grid, scan, new Point(c, r), itemClass, []) is var got && got != new Rectangle(col, row, w, h))
                    wrong.Add($"({c},{r}) got {got}");
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [PictureTheory] // the first click may be on an item, so its popup can be over the tab
    [InlineData("6_popup_top.png")]
    [InlineData("6_popup_low.png")]
    public void QuadTabIsRecognisedUnderAPopup(string file)
    {
        var stash = ScanAnalyzer.Scan(TestData.Image(file)).Single(s => s.Grid.Kind != GridKind.Inventory);
        Assert.Equal((GridKind.Quad, true), (stash.Grid.Kind, stash.Grid.Detected));
        Assert.InRange(stash.Grid.X, 17, 19);
        Assert.InRange(stash.Grid.Y, 131, 133);
    }

    [Theory]
    [InlineData("Carved Targe", 2, 3)]
    [InlineData("Aged Tower Shield", 2, 4)]
    [InlineData("Glowing Aged Tower Shield of the Whelpling", 2, 4)] // magic: affixes around the base
    [InlineData("Bone Wand", 1, 3)]
    public void SizeComesFromTheBaseName(string name, int w, int h) => Assert.Equal(new Size(w, h), ItemSizes.Find(name));

    [PictureFact]
    public void ANamedShieldIsNeverTheOtherSize()
    {
        var scan = ScanAnalyzer.Scan(TestData.Image("6.png")).Single(s => s.Grid.Kind == GridKind.Quad);
        for (var c = 0; c < 2; c++)
            for (var r = 0; r < 3; r++)
                Assert.Equal(new Rectangle(0, 0, 2, 3), Footprint.Choose(scan.Grid, scan, new Point(c, r), "Shields", [], null, "Carved Targe"));
        Assert.Null(ItemSizes.Find("Some Future Shield"));
    }

    [PictureTheory]
    [InlineData("2.png", 2, 0, "Body Armours")]
    [InlineData("3.png", 4, 0, "Quivers")]
    public void TheGamesHighlightGivesTheExactShape(string file, int col, int row, string itemClass)
    {
        var scan = Stash(file);
        for (var c = col; c < col + 2; c++)
            for (var r = row; r < row + 3; r++)
                Assert.Equal(new Rectangle(col, row, 2, 3), Footprint.Choose(scan.Grid, scan, new Point(c, r), itemClass, []));
    }

    [PictureFact]
    public void ATrapUnderACloakIsTwoByTwo()
    {
        var scan = Stash("10.png");
        for (var c = 8; c < 10; c++)
            for (var r = 3; r < 5; r++)
                Assert.Equal(new Rectangle(8, 3, 2, 2), Footprint.Choose(scan.Grid, scan, new Point(c, r), "Traps", []));
        Assert.Equal(new Rectangle(8, 0, 2, 3), Footprint.Choose(scan.Grid, scan, new Point(8, 1), "Body Armours", []));
    }

    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("1_1440.png")]
    public void EveryRealItemIsPlausible(string file)
    {
        var scan = Stash(file);
        foreach (var item in TestData.Truth) Assert.True(Footprint.Plausible(scan, item.Rect), item.ToString());
    }

    [PictureFact]
    public void AWrongEarlierTagNeverPushesTheNextOneOntoEmptySlots()
    {
        var scan = ScanAnalyzer.Scan(TestData.Image("6.png")).Single(s => s.Grid.Kind == GridKind.Quad);
        var got = Footprint.Choose(scan.Grid, scan, new Point(3, 12), "Bows", [new Rectangle(3, 13, 2, 3)]);
        Assert.Equal(new Rectangle(3, 12, 2, 4), got);
    }

    [PictureTheory]
    [InlineData("1.png", false)]
    [InlineData("1_1440.png", false)]
    [InlineData("2.png", true)]
    [InlineData("3.png", true)]
    public void SlotsUnderAPopupAreHiddenNotEmpty(string name, bool popup)
    {
        var scans = ScanAnalyzer.Scan(TestData.Image(name));
        Assert.Equal(popup, scans.Sum(s => s.Hidden) >= 6);
        if (!popup) Assert.Equal(0, scans.Sum(s => s.Hidden));
        var stash = scans.First(s => s.Grid.Kind == GridKind.Stash);
        foreach (var item in TestData.Truth)
            for (var c = item.Col; c < item.Col + item.W; c++)
                for (var r = item.Row; r < item.Row + item.H; r++)
                    Assert.True(stash.Cells[c, r] != CellClass.Empty, $"{name} {c},{r} read as empty");
    }

    [PictureTheory]
    [InlineData(0, 0)]
    [InlineData(.3, .3)]
    [InlineData(-.3, .3)]
    [InlineData(.3, -.3)]
    [InlineData(-.3, -.3)]
    public void ItemsUnderAPopupArePlacedByTheCursor(double dx, double dy)
    {
        foreach (var name in new[] { "2.png", "3.png" })
        {
            var stash = ScanAnalyzer.Scan(TestData.Image(name)).First(s => s.Grid.Kind == GridKind.Stash);
            // Classes with several sizes can't be told apart while partly covered.
            foreach (var item in TestData.Truth.Where(i => Footprint.SizesFor(i.Class).Count == 1))
            {
                var at = new PointF((float)(item.Col + item.W / 2.0 + dx), (float)(item.Row + item.H / 2.0 + dy));
                var got = Footprint.Choose(stash.Grid, stash, new Point((int)at.X, (int)at.Y), item.Class, [], at);
                Assert.True(new Rectangle(item.Col, item.Row, item.W, item.H) == got, $"{name} {item} at {at}: {got}");
            }
        }
    }

    private static GridScan Stash(string file) =>
        ScanAnalyzer.Scan(TestData.Image(file)).Single(s => s.Grid.Kind == GridKind.Stash);

    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("1_1440.png")]
    public void EveryCellClass(string file)
    {
        var scan = Stash(file);
        var expected = new CellClass[12, 12];
        foreach (var item in TestData.Truth)
            for (var c = item.Col; c < item.Col + item.W; c++)
                for (var r = item.Row; r < item.Row + item.H; r++)
                    expected[c, r] = item.Red ? CellClass.Red : CellClass.Normal;
        var wrong = new List<string>();
        for (var c = 0; c < 12; c++)
            for (var r = 0; r < 12; r++)
                if (scan.Cells[c, r] != expected[c, r]) wrong.Add($"({c},{r}) {scan.Cells[c, r]} not {expected[c, r]}");
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [PictureTheory]
    [InlineData("1.png")]
    [InlineData("1_1440.png")]
    public void EveryCursorCellFindsItsItem(string file)
    {
        var scan = Stash(file);
        int right = 0, total = 0;
        var wrong = new List<string>();
        foreach (var item in TestData.Truth)
            for (var c = item.Col; c < item.Col + item.W; c++)
                for (var r = item.Row; r < item.Row + item.H; r++, total++)
                {
                    var got = Footprint.Choose(scan.Grid, scan, new Point(c, r), item.Class, []);
                    if (got == item.Rect) right++;
                    else wrong.Add($"{item.Class} {item.Rect} from ({c},{r}) got {got}");
                }
        output.WriteLine($"{file}: {right}/{total}");
        Assert.True(right == total, $"{right}/{total}: " + string.Join("; ", wrong));
    }

    [Fact]
    public void WithoutAScanThePlacementIsCentred()
    {
        var grid = Geometry.Default(GridKind.Stash, new Size(2000, 1125));
        Assert.Equal(new Rectangle(4, 4, 2, 3), Footprint.Choose(grid, null, new Point(5, 5), "Body Armours", []));
        Assert.Equal(new Rectangle(0, 0, 2, 2), Footprint.Choose(grid, null, new Point(0, 0), "Boots", []));
        Assert.Null(Footprint.Choose(grid, null, new Point(0, 0), "Rings", [new Rectangle(0, 0, 1, 1)]));
    }
}
