namespace StashTagger.Core;

/// <summary>
/// Where the picture has thin one-way lines, with running sums so that the coverage of any segment is
/// one subtraction. Grid lines stand out in the green channel on empty, blue and red slots alike.
/// </summary>
internal sealed class LineMap
{
    private readonly int[] _vertical;   // [y * Width + x], summed down each column
    private readonly int[] _horizontal; // [y * (Width + 1) + x], summed along each row
    public int Width { get; }
    public int Height { get; }

    private LineMap(int width, int height, int[] vertical, int[] horizontal) =>
        (Width, Height, _vertical, _horizontal) = (width, height, vertical, horizontal);

    /// <summary>Line pixels within each of the given tolerances (pixels across the line).</summary>
    public static LineMap[] Build(PixelImage image, params int[] tolerances)
    {
        int w = image.Width, h = image.Height;
        var green = new byte[w * h];
        for (var i = 0; i < green.Length; i++) green[i] = (byte)(image.Pixels[i] >> 8);

        var d = Math.Max(2, (int)Math.Round(3 * h / Geometry.ReferenceHeight));
        var v = new bool[w * h];
        var hz = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                int c = green[i];
                if (c is < 10 or > 110) continue;
                v[i] = x >= d && x < w - d && c - green[i - d] >= 6 && c - green[i + d] >= 6;
                hz[i] = y >= d && y < h - d && c - green[i - d * w] >= 6 && c - green[i + d * w] >= 6;
            }
        });
        return tolerances.Select(t => Sum(w, h, v, hz, t)).ToArray();
    }

    private static LineMap Sum(int w, int h, bool[] v, bool[] hz, int tolerance)
    {
        var vs = new int[(h + 1) * w];
        var hs = new int[h * (w + 1)];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var onV = false;
                for (var dx = Math.Max(0, x - tolerance); !onV && dx <= Math.Min(w - 1, x + tolerance); dx++) onV = v[y * w + dx];
                var onH = false;
                for (var dy = Math.Max(0, y - tolerance); !onH && dy <= Math.Min(h - 1, y + tolerance); dy++) onH = hz[dy * w + x];
                vs[(y + 1) * w + x] = vs[y * w + x] + (onV ? 1 : 0);
                hs[y * (w + 1) + x + 1] = hs[y * (w + 1) + x] + (onH ? 1 : 0);
            }
        return new LineMap(w, h, vs, hs);
    }

    /// <summary>Line pixels in column x between y0 (inclusive) and y1 (exclusive).</summary>
    public int Vertical(int x, int y0, int y1)
    {
        if (x < 0 || x >= Width) return 0;
        y0 = Math.Clamp(y0, 0, Height);
        y1 = Math.Clamp(y1, 0, Height);
        return _vertical[y1 * Width + x] - _vertical[y0 * Width + x];
    }

    public int Horizontal(int y, int x0, int x1)
    {
        if (y < 0 || y >= Height) return 0;
        x0 = Math.Clamp(x0, 0, Width);
        x1 = Math.Clamp(x1, 0, Width);
        return _horizontal[y * (Width + 1) + x1] - _horizontal[y * (Width + 1) + x0];
    }

    /// <summary>Adds the running sums of row y into an accumulator of length Width + 1.</summary>
    public void AddRow(int y, int[] into)
    {
        if (y < 0 || y >= Height) return;
        var row = _horizontal.AsSpan(y * (Width + 1), Width + 1);
        for (var x = 0; x < row.Length; x++) into[x] += row[x];
    }
}
