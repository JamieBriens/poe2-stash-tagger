namespace StashTagger.Tests;

public class GeometryTests
{
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3840, 2160)]
    [InlineData(3440, 1440)]
    public void DefaultsScaleWithHeightAndAnchorToEdges(int w, int h)
    {
        var size = new Size(w, h);
        var s = h / 1125.0;
        var stash = Geometry.Default(GridKind.Stash, size);
        var inventory = Geometry.Default(GridKind.Inventory, size);
        var quad = Geometry.Default(GridKind.Quad, size);

        Assert.Equal(18 * s, stash.X, 0.5 * s);
        Assert.Equal(169 * s, stash.Y, 0.5 * s);
        Assert.Equal(stash.Width, quad.Width, 0.001);
        Assert.Equal(24, quad.Cols);
        Assert.Equal(w - 18 * s, inventory.X + inventory.Width, 2 * s);
        Assert.True(inventory.Y + inventory.Height <= h && stash.Bounds.Right < inventory.X);
        Assert.Equal(new Point(11, 11), stash.CellAt(new Point((int)(stash.X + 11.5 * stash.Pitch), (int)(stash.Y + 11.5 * stash.Pitch))));
        Assert.Null(stash.CellAt(new Point(w / 2, h / 2)));
    }

    /// <summary>The same panels rendered at other resolutions (synthetic: scaled and re-laid out from 1.webp).</summary>
    [PictureTheory]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    [InlineData(3440, 1440)]
    public void DetectsGridsAtOtherResolutions(int w, int h)
    {
        using var source = new Bitmap(TestData.PathOf("1.png"));
        var k = h / 1125f;
        using var canvas = new Bitmap(w, h);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.FromArgb(90, 75, 55));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new RectangleF(0, 0, 700 * k, h), new RectangleF(0, 0, 700, 1125), GraphicsUnit.Pixel);
            g.DrawImage(source, new RectangleF(w - 700 * k, 0, 700 * k, h), new RectangleF(1300, 0, 700, 1125), GraphicsUnit.Pixel);
        }
        var grids = GridDetector.Detect(PixelImage.FromBitmap(canvas));
        var size = new Size(w, h);
        GridAssert.At(grids, GridKind.Stash, Geometry.Default(GridKind.Stash, size).X, Geometry.Default(GridKind.Stash, size).Y);
        GridAssert.At(grids, GridKind.Inventory, Geometry.Default(GridKind.Inventory, size).X, Geometry.Default(GridKind.Inventory, size).Y);
    }
}
