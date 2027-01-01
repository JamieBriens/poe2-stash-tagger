using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace StashTagger.Core;

public sealed record DrawnTag(RectangleF Area, Verdict Verdict, bool Red, string Price = "");

public sealed record Scene(Size Size, IReadOnlyList<DrawnTag> Tags, string Status, PointF StatusAt);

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
        DrawStatus(g, scene, scale);
        return bitmap;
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
    public static (string Word, float Size) Label(Verdict verdict, float width, float scale)
    {
        var (full, small) = (Math.Max(9, 13 * scale), Math.Max(7, 9 * scale));
        var fits = Fit(verdict.ToString(), width, full);
        if (fits >= small) return (verdict.ToString(), fits);
        var brief = verdict switch { Verdict.Market => "Mkt", Verdict.Check => "Chk", Verdict.Disenchant => "Dis", _ => "Ven" };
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
        var (word, size) = Label(tag.Verdict, inside.Width - 2, scale);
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
