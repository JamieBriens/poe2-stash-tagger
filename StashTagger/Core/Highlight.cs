namespace StashTagger.Core;

/// <summary>The green the game paints under the item being pointed at, measured straight from the picture, without needing a grid.</summary>
public static class Highlight
{
    public static bool IsPaint(int r, int g, int b) => r <= 7 && b <= 9 && g is >= 25 and <= 34;

    /// <returns>Where it is, a whole number of slots wide and high; null when there is none at the mouse or its shape isn't clear.</returns>
    public static (RectangleF Area, Size Slots)? Box(PixelImage image, Point at, double pitch)
    {
        const int Step = 2, Gap = 4; // art and the lines between slots interrupt it a little
        int left = Math.Max(0, (int)(at.X - 2.3 * pitch)), top = Math.Max(0, (int)(at.Y - 4.3 * pitch));
        int w = (Math.Min(image.Width, (int)(at.X + 2.3 * pitch)) - left) / Step, h = (Math.Min(image.Height, (int)(at.Y + 4.3 * pitch)) - top) / Step;
        if (w <= 0 || h <= 0) return null;
        bool Green(int x, int y)
        {
            var (px, py) = (left + x * Step, top + y * Step);
            if (!image.Known(px, py)) return false;
            var (r, g, b) = image.Rgb(px, py);
            return IsPaint(r, g, b);
        }
        // From the green nearest to the mouse, as far as it hangs together.
        var (mx, my) = ((at.X - left) / Step, (at.Y - top) / Step);
        (int X, int Y)? start = null;
        var near = (int)(pitch / Step);
        for (int y = Math.Max(0, my - near), best = near * near + 1; y < Math.Min(h, my + near); y++)
            for (var x = Math.Max(0, mx - near); x < Math.Min(w, mx + near); x++)
                if ((x - mx) * (x - mx) + (y - my) * (y - my) is var d && d < best && Green(x, y)) (best, start) = (d, (x, y));
        if (start is not { } s) return null;
        var seen = new bool[w, h];
        var next = new Stack<(int X, int Y)>([s]);
        seen[s.X, s.Y] = true;
        int x0 = s.X, x1 = s.X, y0 = s.Y, y1 = s.Y;
        while (next.TryPop(out var p))
        {
            (x0, x1, y0, y1) = (Math.Min(x0, p.X), Math.Max(x1, p.X), Math.Min(y0, p.Y), Math.Max(y1, p.Y));
            for (var y = Math.Max(0, p.Y - Gap); y <= Math.Min(h - 1, p.Y + Gap); y++)
                for (var x = Math.Max(0, p.X - Gap); x <= Math.Min(w - 1, p.X + Gap); x++)
                    if (!seen[x, y] && Green(x, y))
                    {
                        seen[x, y] = true;
                        next.Push((x, y));
                    }
        }
        double wide = (x1 - x0 + 1) * Step, high = (y1 - y0 + 1) * Step;
        int cols = (int)Math.Round(wide / pitch), rows = (int)Math.Round(high / pitch);
        if (cols is < 1 or > 2 || rows is < 1 or > 4 || Math.Abs(wide - cols * pitch) > 0.15 * pitch || Math.Abs(high - rows * pitch) > 0.15 * pitch) return null;
        var area = new RectangleF((float)(left + x0 * Step + wide / 2 - cols * pitch / 2), (float)(top + y0 * Step + high / 2 - rows * pitch / 2), (float)(cols * pitch), (float)(rows * pitch));
        return area.Contains(at) ? (area, new Size(cols, rows)) : null;
    }
}
