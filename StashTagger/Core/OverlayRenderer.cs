using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace StashTagger.Core;

public sealed record DrawnTag(RectangleF Area, Verdict Verdict, bool Red, string Price = "", bool Shop = false)
{
    /// <summary>What a shop or a reward window has isn't yours to sell or disenchant.</summary>
    public string Word => Shop && Verdict is (Verdict.Disenchant or Verdict.Vendor) ? "Skip" : Verdict.ToString();
}

public sealed record Scene(Size Size, IReadOnlyList<DrawnTag> Tags, string Status, PointF StatusAt)
{
    public IReadOnlyList<Reward> Rewards { get; init; } = [];
    /// <summary>What the currency tab is worth.</summary>
    public string Total { get; init; } = "";
}

/// <summary>Draws a scene into a premultiplied-alpha bitmap the size of the game client area.</summary>
public static class OverlayRenderer
{
    public static Bitmap Render(Scene scene)
    {
        var bitmap = new Bitmap(scene.Size.Width, scene.Size.Height, PixelFormat.Format32bppPArgb);
        var scale = scene.Size.Height / (float)Geometry.ReferenceHeight;
        using var g = Graphics.FromImage(bitmap);
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var line = Math.Max(1, (int)Math.Round(1.5 * scale));
        foreach (var tag in scene.Tags)
        {
            var area = Rectangle.Inflate(Rectangle.Round(tag.Area), -1, -1);
            g.SmoothingMode = SmoothingMode.None;
            g.CompositingMode = CompositingMode.SourceCopy;
            Fill(g, FillColors.Fill(tag.Verdict, tag.Red), area);
            Fill(g, Color.Black, area, line * 2);
            Fill(g, FillColors.Of(tag.Verdict), Rectangle.Inflate(area, -line, -line), line);
            g.CompositingMode = CompositingMode.SourceOver;
            DrawWord(g, tag, area, line, scale);
            DrawPrice(g, tag, area, line, scale);
        }
        foreach (var reward in scene.Rewards) DrawReward(g, reward, scene.Size.Height);
        DrawTotal(g, scene, scale);
        DrawStatus(g, scene, scale);
        return bitmap;
    }

    /// <summary>
    /// The picture without our own labels: their colour is taken off again, and their words and frames become unknown.
    /// So labels can stay up while a picture is taken, and what is under them can still be seen.
    /// </summary>
    public static PixelImage Undo(PixelImage image, Scene scene)
    {
        var pixels = (int[])image.Pixels.Clone();
        using var drawn = Render(scene);
        var ours = PixelImage.FromBitmap(drawn);
        var fill = (int)Math.Round(FillColors.Alpha * 255);
        foreach (var tag in scene.Tags)
        {
            var area = Rectangle.Intersect(Rectangle.Inflate(Rectangle.Round(tag.Area), 1, 1), new Rectangle(0, 0, Math.Min(image.Width, ours.Width), Math.Min(image.Height, ours.Height)));
            var colour = FillColors.Fill(tag.Verdict, tag.Red);
            int Without(int shown, int c) => Math.Clamp((int)Math.Round((shown - c * fill / 255.0) * 255 / (255 - fill)), 0, 255);
            for (var y = area.Top; y < area.Bottom; y++)
                for (var x = area.Left; x < area.Right; x++)
                {
                    var i = y * image.Width + x;
                    var over = ours.Pixels[y * ours.Width + x] >>> 24;
                    if (over == 0) continue;
                    var (r, g, b) = image.Rgb(x, y);
                    pixels[i] = over == fill ? Color.FromArgb(Without(r, colour.R), Without(g, colour.G), Without(b, colour.B)).ToArgb() : 0;
                }
        }
        return new PixelImage(image.Width, image.Height, pixels);
    }

    private static void Fill(Graphics g, Color colour, Rectangle r)
    {
        using var brush = new SolidBrush(colour);
        g.FillRectangle(brush, r);
    }

    /// <summary>A frame of the given width just inside the rectangle.</summary>
    private static void Fill(Graphics g, Color colour, Rectangle r, int width)
    {
        Fill(g, colour, new Rectangle(r.Left, r.Top, r.Width, width));
        Fill(g, colour, new Rectangle(r.Left, r.Bottom - width, r.Width, width));
        Fill(g, colour, new Rectangle(r.Left, r.Top, width, r.Height));
        Fill(g, colour, new Rectangle(r.Right - width, r.Top, width, r.Height));
    }

    /// <summary>The word to show and its font size in pixels: as big as fits, shortened only if it would be too small to read.</summary>
    public static (string Word, float Size) Label(string name, float width, float scale)
    {
        var (full, small) = (Math.Max(9, 13 * scale), Math.Max(7, 9 * scale));
        var fits = Fit(name, width, full);
        if (fits >= small) return (name, fits);
        var brief = name switch { "Market" => "Mkt", "Check" => "Chk", "Craft" => "Cft", "Disenchant" => "Dis", "Vendor" => "Ven", "Stash" => "Tab", "Value" => "Val", _ => name };
        return (brief, Fit(brief, width, full));
    }

    private static float Fit(string word, float width, float most)
    {
        using var font = WordFont(100);
        return Math.Min(most, 100 * width / Measure.Value!.MeasureString(word, font, PointF.Empty, StringFormat.GenericTypographic).Width);
    }

    private static readonly ThreadLocal<Graphics> Measure = new(() => Graphics.FromImage(new Bitmap(1, 1)));

    private static Font WordFont(float size) => new("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);

    private static void DrawWord(Graphics g, DrawnTag tag, Rectangle area, int line, float scale)
    {
        var inside = Rectangle.Inflate(area, -line * 2, -line * 2);
        var (word, size) = Label(tag.Word, inside.Width - 2, scale);
        var strip = inside with { Height = Math.Min(inside.Height, (int)Math.Ceiling(size * 1.3f)) };
        Fill(g, Color.FromArgb(225, 0, 0, 0), strip);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var font = WordFont(size);
        // The plain colour is hard to read at this size on black, so the word is a lighter shade of it.
        var c = FillColors.Of(tag.Verdict);
        using var brush = new SolidBrush(Color.FromArgb((c.R + 255) / 2, (c.G + 255) / 2, (c.B + 255) / 2));
        var wide = g.MeasureString(word, font, PointF.Empty, StringFormat.GenericTypographic);
        g.DrawString(word, font, brush, strip.Left + (strip.Width - wide.Width) / 2, strip.Top + (strip.Height - wide.Height) / 2, StringFormat.GenericTypographic);
    }

    /// <summary>Bottom left corner, on a strip only as wide as the text.</summary>
    private static void DrawPrice(Graphics g, DrawnTag tag, Rectangle area, int line, float scale)
    {
        if (tag.Price.Length == 0) return;
        var inside = Rectangle.Inflate(area, -line * 2, -line * 2);
        var size = Fit(tag.Price, inside.Width - 4, Math.Max(9, 13 * scale));
        using var font = WordFont(size);
        var wide = g.MeasureString(tag.Price, font, PointF.Empty, StringFormat.GenericTypographic);
        var height = (int)Math.Ceiling(size * 1.3f);
        var strip = new Rectangle(inside.Left, inside.Bottom - height, Math.Min(inside.Width, (int)Math.Ceiling(wide.Width) + 4), height);
        g.SmoothingMode = SmoothingMode.None;
        Fill(g, Color.FromArgb(225, 0, 0, 0), strip);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(tag.Price, font, Brushes.White, strip.Left + 2, strip.Top + (strip.Height - wide.Height) / 2, StringFormat.GenericTypographic);
    }

    /// <summary>Just the value, like a tag sticking out of the panel: clear of the runes and the names, which are what one chooses by.</summary>
    private static void DrawReward(Graphics g, Reward reward, int height)
    {
        using var font = WordFont(Math.Max(11, 0.0165f * height));
        var wide = g.MeasureString(reward.Shown, font, PointF.Empty, StringFormat.GenericTypographic);
        var (pad, high) = (0.006f * height, 0.029f * height);
        var tag = Rectangle.Round(new RectangleF(RewardPanel.PanelRight * height, reward.At.Y + reward.At.Height / 2 - high / 2, wide.Width + pad * 2, high));
        g.SmoothingMode = SmoothingMode.None;
        Fill(g, Color.FromArgb(235, 0, 0, 0), tag);
        Fill(g, reward.Best ? Color.Gold : Color.FromArgb(110, 110, 110), tag, Math.Max(1, height / 700));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(reward.Shown, font, reward.Best ? Brushes.Gold : Brushes.White, tag.Left + pad, tag.Top + (tag.Height - wide.Height) / 2, StringFormat.GenericTypographic);
    }

    /// <summary>In the strip under the stash, where the game shows nothing.</summary>
    private static void DrawTotal(Graphics g, Scene scene, float scale)
    {
        if (scene.Total.Length == 0) return;
        using var font = WordFont(Math.Max(11, 19 * scale));
        var wide = g.MeasureString(scene.Total, font, PointF.Empty, StringFormat.GenericTypographic);
        var tag = Rectangle.Round(new RectangleF(scene.StatusAt.X, scene.StatusAt.Y, wide.Width + 20 * scale, 34 * scale));
        g.SmoothingMode = SmoothingMode.None;
        Fill(g, Color.FromArgb(235, 0, 0, 0), tag);
        Fill(g, Color.Gold, tag, Math.Max(1, (int)Math.Round(1.5 * scale)));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.DrawString(scene.Total, font, Brushes.Gold, tag.Left + 10 * scale, tag.Top + (tag.Height - wide.Height) / 2, StringFormat.GenericTypographic);
    }

    private static void DrawStatus(Graphics g, Scene scene, float scale)
    {
        if (scene.Status.Length == 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var font = new Font("Segoe UI", Math.Max(9, 15 * scale), FontStyle.Regular, GraphicsUnit.Pixel);
        var size = g.MeasureString(scene.Status, font);
        var at = new PointF(
            Math.Clamp(scene.StatusAt.X, 0, Math.Max(0, scene.Size.Width - size.Width)),
            Math.Clamp(scene.StatusAt.Y, 0, Math.Max(0, scene.Size.Height - size.Height)));
        using var back = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
        g.FillRectangle(back, new RectangleF(at, size));
        g.DrawString(scene.Status, font, Brushes.White, at);
    }
}
