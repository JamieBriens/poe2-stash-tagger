namespace StashTagger.Tests;

public class RendererTests
{
    [Theory]
    [InlineData(Verdict.Market)]
    [InlineData(Verdict.Check)]
    [InlineData(Verdict.Disenchant)]
    [InlineData(Verdict.Vendor)]
    public void RedAndBlueSlotsCompositeTheSame(Verdict verdict)
    {
        var size = new Size(2000, 1125);
        using var overlay = OverlayRenderer.Render(new Scene(size,
        [
            new DrawnTag(new RectangleF(100, 100, 110, 110), verdict, false),
            new DrawnTag(new RectangleF(300, 100, 110, 110), verdict, true),
        ], "", PointF.Empty));
        var blue = Over(FillColors.NormalSlot, overlay, 160, 170);
        var red = Over(FillColors.RedSlot, overlay, 360, 170);
        Assert.InRange(Math.Abs(blue.R - red.R), 0, 2);
        Assert.InRange(Math.Abs(blue.G - red.G), 0, 2);
        Assert.InRange(Math.Abs(blue.B - red.B), 0, 2);
    }

    private static Color Over(Color background, Bitmap overlay, int x, int y)
    {
        using var canvas = new Bitmap(overlay.Width, overlay.Height);
        canvas.SetResolution(overlay.HorizontalResolution, overlay.VerticalResolution);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(background);
            g.DrawImage(overlay, new Rectangle(0, 0, overlay.Width, overlay.Height));
        }
        return canvas.GetPixel(x, y);
    }

    [Theory]
    [InlineData(1125, 54.68)]
    [InlineData(1125, 27.34)]
    [InlineData(1440, 70)]
    [InlineData(1440, 35)]
    [InlineData(1080, 26.2)]
    public void WordsFitTheNarrowestSlot(int height, double pitch)
    {
        var scale = height / 1125f;
        foreach (var verdict in FilterEngine.Order)
        {
            var (word, size) = OverlayRenderer.Label(verdict.ToString(), (float)pitch - 10 * scale, scale);
            Assert.Equal(verdict.ToString()[0], word[0]);
            Assert.True(size >= 7, $"{word} {size}");
        }
    }
}
