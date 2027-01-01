using System.Diagnostics;
using Xunit.Abstractions;

namespace StashTagger.Tests;

public class DetectionTests(ITestOutputHelper output)
{
    [PictureTheory]
    [InlineData("inventory_popup_1.png")] // popup over the first two rows
    [InlineData("inventory_popup_2.png")] // over the first row
    public void APopupOverTheTopRowsDoesNotShiftTheInventory(string picture)
    {
        var grid = Assert.Single(GridDetector.Detect(TestData.Image(picture)), g => g.Detected);
        Assert.Equal(GridKind.Inventory, grid.Kind);
        Assert.InRange(grid.X, 1323, 1327);
        Assert.InRange(grid.Y, 613, 617);
    }

    // Panel crops of 1.png and where the grid origin sits inside each crop.
    private static readonly Rectangle StashCrop = new(6, 140, 680, 700), InventoryCrop = new(1316, 606, 676, 292);

    [PictureTheory]
    [InlineData("1.png", 1.0)]
    [InlineData("1_1440.png", 1.28)]
    [InlineData("2.png", 1.0)]
    [InlineData("3.png", 1.0)]
    public void RealCaptures(string file, double k)
    {
        var grids = GridDetector.Detect(TestData.Image(file));
        GridAssert.At(grids, GridKind.Stash, 18 * k, 168.7 * k);
        GridAssert.At(grids, GridKind.Inventory, 1324.5 * k, 615 * k);
        Assert.Equal(2, grids.Count);
    }

    /// <summary>Synthetic layouts: real panels pasted elsewhere. No real screenshot of another layout exists yet.</summary>
    [PictureTheory]
    [InlineData(6, 140, 1316, 606)]    // as captured
    [InlineData(6, 60, 1316, 780)]     // stash higher, inventory lower
    [InlineData(6, 220, 1200, 500)]
    [InlineData(620, 140, 1316, 606)]  // stash pushed right by another panel
    [InlineData(520, 300, 1290, 100)]
    [InlineData(1300, 380, 20, 30)]    // swapped sides
    [InlineData(6, 140, -1, -1)]       // no inventory
    [InlineData(-1, -1, 1316, 606)]    // no stash
    public void MovedPanels(int stashX, int stashY, int inventoryX, int inventoryY)
    {
        using var source = new Bitmap(TestData.PathOf("1.png"));
        using var canvas = new Bitmap(2000, 1125);
        using (var g = Graphics.FromImage(canvas))
        {
            // Busy background that isn't flat, cut from the middle of the real capture.
            g.DrawImage(source, new Rectangle(0, 0, 2000, 1125), new Rectangle(720, 300, 560, 600), GraphicsUnit.Pixel);
            if (stashX >= 0) g.DrawImage(source, new Rectangle(new Point(stashX, stashY), StashCrop.Size), StashCrop, GraphicsUnit.Pixel);
            if (inventoryX >= 0) g.DrawImage(source, new Rectangle(new Point(inventoryX, inventoryY), InventoryCrop.Size), InventoryCrop, GraphicsUnit.Pixel);
        }
        var grids = GridDetector.Detect(PixelImage.FromBitmap(canvas));

        if (stashX >= 0) GridAssert.At(grids, GridKind.Stash, stashX + 18 - StashCrop.X, stashY + 168.7 - StashCrop.Y);
        else Assert.DoesNotContain(grids, g => g.Kind != GridKind.Inventory && g.Detected);
        if (inventoryX >= 0) GridAssert.At(grids, GridKind.Inventory, inventoryX + 1324.5 - InventoryCrop.X, inventoryY + 615 - InventoryCrop.Y);
        else Assert.DoesNotContain(grids, g => g.Kind == GridKind.Inventory && g.Detected);
    }

    /// <summary>SYNTHETIC quad tab: half-size slots drawn over the stash area. There is no real quad screenshot.</summary>
    [Theory]
    [InlineData(1.0, StashMode.Auto)]
    [InlineData(1.28, StashMode.Auto)]
    [InlineData(1.0, StashMode.Quad)]
    public void SyntheticQuadTab(double k, StashMode mode)
    {
        var (image, items) = SyntheticQuad((int)Math.Round(2000 * k), (int)Math.Round(1125 * k));
        using (image)
        {
            var scans = ScanAnalyzer.Scan(PixelImage.FromBitmap(image), new DetectionOptions(mode));
            var scan = Assert.Single(scans, s => s.Grid.Kind != GridKind.Inventory);
            Assert.Equal(GridKind.Quad, scan.Grid.Kind);
            Assert.True(scan.Grid.Detected);
            Assert.Equal(18 * k, scan.Grid.X, 3.0);
            Assert.Equal(168.7 * k, scan.Grid.Y, 3.0);
            int right = 0, total = 0;
            foreach (var (rect, itemClass) in items)
                for (var c = rect.Left; c < rect.Right; c++)
                    for (var r = rect.Top; r < rect.Bottom; r++, total++)
                        if (Footprint.Choose(scan.Grid, scan, new Point(c, r), itemClass, []) == rect) right++;
            output.WriteLine($"synthetic quad footprints {right}/{total}");
            Assert.Equal(total, right);
        }
    }

    private static (Bitmap, List<(Rectangle, string)>) SyntheticQuad(int w, int h)
    {
        var size = new Size(w, h);
        var grid = Geometry.Default(GridKind.Quad, size);
        var bitmap = new Bitmap(w, h);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.FromArgb(90, 75, 55));
        g.FillRectangle(new SolidBrush(Color.FromArgb(6, 6, 6)), grid.Bounds);
        var items = new List<(Rectangle, string)>
        {
            (new(0, 0, 2, 3), "Body Armours"), (new(2, 0, 2, 3), "Body Armours"), (new(4, 0, 2, 2), "Helmets"),
            (new(10, 5, 1, 1), "Rings"), (new(11, 5, 1, 1), "Rings"), (new(6, 8, 2, 4), "Two Hand Swords"),
            (new(20, 20, 2, 2), "Boots"), (new(23, 23, 1, 1), "Amulets"), (new(0, 22, 2, 1), "Belts"),
        };
        foreach (var (r, _) in items)
            g.FillRectangle(new SolidBrush(Color.FromArgb(3, 3, 28)), grid.CellRect(r.X, r.Y, r.Width, r.Height));
        using var line = new Pen(Color.FromArgb(37, 37, 29), (float)Math.Max(1, 1.5 * h / 1125));
        for (var i = 0; i <= 24; i++)
        {
            var x = (float)(grid.X + i * grid.Pitch);
            var y = (float)(grid.Y + i * grid.Pitch);
            g.DrawLine(line, x, (float)grid.Y, x, grid.Bounds.Bottom);
            g.DrawLine(line, (float)grid.X, y, grid.Bounds.Right, y);
        }
        // "Art": a blob filling most of each item, crossing its inner lines but not its border.
        foreach (var (r, _) in items)
            g.FillEllipse(new SolidBrush(Color.FromArgb(150, 130, 100)),
                RectangleF.Inflate(grid.CellRect(r.X, r.Y, r.Width, r.Height), (float)(-grid.Pitch * 0.18), (float)(-grid.Pitch * 0.18)));
        return (bitmap, items);
    }

    [PictureFact]
    public void ScanIsQuick()
    {
        var image = TestData.Image("1_1440.png");
        ScanAnalyzer.Scan(image);
        var watch = Stopwatch.StartNew();
        ScanAnalyzer.Scan(image);
        output.WriteLine($"scan at 2560x1440: {watch.ElapsedMilliseconds} ms");
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }
}
