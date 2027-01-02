using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace StashTagger.Core;

/// <summary>What the mouse is on, going only by what earlier presses found.</summary>
public enum HintKind { Item, Labelled, Stash }

public sealed record KeyHint(string[] Keys, string Text);

/// <summary>The small list of keys to the left of the mouse, like the game's own on the right.</summary>
public static class KeyHints
{
    public static IReadOnlyList<KeyHint> For(HintKind kind, string tagKey, string clearKey)
    {
        var (tag, clear) = (Short(tagKey), new KeyHint([Short(clearKey)], "Clear all"));
        return kind switch
        {
            HintKind.Item => [new([tag], "Label"), new(["Alt", tag], "Label + price"), new(["Ctrl", tag], "Market")],
            HintKind.Labelled => [new(["Alt", tag], "Price"), new(["Ctrl", tag], "Market"), clear],
            _ => [clear],
        };
    }

    /// <summary>Mouse buttons by the number players know them by.</summary>
    private static string Short(string key) => key.Trim().ToLowerInvariant() switch { "xbutton1" => "M4", "xbutton2" => "M5", "middle" => "M3", _ => key.Trim() };

    /// <summary>Left of the mouse and a little under it; where there is no room on the left, under the mouse instead.</summary>
    public static Point Place(Size box, Point mouse, Size client, float scale)
    {
        int gap = (int)Math.Round(26 * scale), down = (int)Math.Round(28 * scale);
        var x = mouse.X - gap - box.Width;
        var y = mouse.Y + down;
        if (x < 0) (x, y) = (0, mouse.Y + 2 * down);
        if (y + box.Height > client.Height) y = mouse.Y - down - box.Height;
        return new Point(x, Math.Max(0, y));
    }

    public static Bitmap Render(IReadOnlyList<KeyHint> hints, float scale)
    {
        using var keys = new Font("Segoe UI", Math.Max(8, 11 * scale), FontStyle.Bold, GraphicsUnit.Pixel);
        using var words = new Font("Segoe UI", Math.Max(9, 14 * scale), FontStyle.Regular, GraphicsUnit.Pixel);
        int pad = (int)Math.Ceiling(6 * scale), gap = (int)Math.Ceiling(4 * scale), row = (int)Math.Ceiling(23 * scale);
        using var measure = Graphics.FromImage(new Bitmap(1, 1));
        int Wide(string s, Font f) => (int)Math.Ceiling(measure.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width);
        int Cap(string key) => Wide(key, keys) + 2 * pad;
        int Row(KeyHint h) => h.Keys.Sum(k => Cap(k) + gap) + gap + Wide(h.Text, words);

        var bitmap = new Bitmap(hints.Max(Row) + 2 * pad, hints.Count * row + pad, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.PixelOffsetMode = PixelOffsetMode.Half; // or the edges come out faint
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var back = new SolidBrush(Color.FromArgb(185, 0, 0, 0));
        using var cap = new SolidBrush(Color.FromArgb(235, 38, 36, 32));
        using var edge = new Pen(Color.FromArgb(255, 122, 110, 84), Math.Max(1, scale));
        using var text = new SolidBrush(Color.FromArgb(255, 214, 205, 184));
        g.FillRectangle(back, 0, 0, bitmap.Width, bitmap.Height);
        void Write(string s, Font f, int x, int y) =>
            g.DrawString(s, f, text, x, y + (row - g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Height) / 2, StringFormat.GenericTypographic);
        for (var i = 0; i < hints.Count; i++)
        {
            var (x, y) = (bitmap.Width - pad - Row(hints[i]), pad / 2 + i * row); // against the mouse's side
            foreach (var key in hints[i].Keys)
            {
                var box = new Rectangle(x, y + gap / 2, Cap(key), row - gap);
                g.FillRectangle(cap, box);
                g.DrawRectangle(edge, box);
                Write(key, keys, x + pad, y);
                x += box.Width + gap;
            }
            Write(hints[i].Text, words, x + gap, y);
        }
        return bitmap;
    }
}
